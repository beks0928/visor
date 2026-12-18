import Foundation
import Observation
import SwiftUI

enum AgentKind: String, CaseIterable, Sendable {
    case claude, codex, gemini, qwen, custom

    var name: String {
        switch self {
        case .claude: "Claude Code"
        case .codex: "Codex"
        case .gemini: "Gemini CLI"
        case .qwen: "Qwen Code"
        case .custom: String(localized: "Другой агент")
        }
    }

    var color: Color {
        switch self {
        case .claude: Color(red: 0.85, green: 0.56, blue: 0.42)
        case .codex: Color(red: 0.50, green: 0.82, blue: 0.76)
        case .gemini: Color(red: 0.55, green: 0.65, blue: 0.98)
        case .qwen: Color(red: 0.72, green: 0.55, blue: 0.95)
        case .custom: Color(white: 0.7)
        }
    }

    /// Названия событий у разных агентов приводятся к общим: Gemini CLI зовёт их BeforeTool, AfterTool, BeforeAgent, AfterAgent.
    static func canonicalEvent(_ name: String) -> String {
        switch name {
        case "BeforeTool": "PreToolUse"
        case "AfterTool": "PostToolUse"
        case "BeforeAgent": "UserPromptSubmit"
        case "AfterAgent": "Stop"
        default: name
        }
    }
}

enum SessionState {
    case working, waiting, done, error

    var agentState: AgentState {
        switch self {
        case .working: .working
        case .waiting: .waiting
        case .done: .done
        case .error: .error
        }
    }

    var title: String {
        switch self {
        case .working: String(localized: "работает")
        case .waiting: String(localized: "ждёт вас")
        case .done: String(localized: "готово")
        case .error: String(localized: "ошибка")
        }
    }
}

/// Карточка, на которую отвечают только в самом приложении Claude.
enum OfferKind {
    /// «Начать в отдельной сессии?»
    case session
    /// Доступ к компьютеру (computer-use): Claude Code не принимает на него ответ хука.
    case access
}

struct AgentSession: Identifiable {
    let id: String
    let agent: AgentKind
    var cwd: String
    var state: SessionState
    var tool: String?
    var updated: Date
    var workingSince: Date?
    /// Название сессии, которое дал ей Claude Code. Известно только у найденных по файлам.
    var name: String?
    /// Найдена по файлу процесса, а не по событиям хуков. Событие хука делает сессию «своей» и снимает отметку.
    var discovered = false
    /// Итог последнего задания: файлы, строки, тесты. Появляется, когда агент закончил.
    var report: AgentReport?
    /// Приложение Claude показало карточку «Начать в отдельной сессии?» с этой задачей и ждёт клика.
    var offer: String?
    var offerKind: OfferKind = .session

    var project: String {
        if let name, !name.isEmpty { return name }
        let folder = (cwd as NSString).lastPathComponent
        return folder.isEmpty ? String(localized: "сессия") : folder
    }
}

/// Один вопрос агента (инструмент AskUserQuestion): короткий заголовок, текст и варианты ответа.
struct AgentQuestion: Equatable, Sendable {
    struct Option: Equatable, Sendable {
        let label: String
        let detail: String
    }

    let question: String
    let header: String
    let options: [Option]
    let multiSelect: Bool
}

struct AgentPermission: Identifiable {
    let id = UUID()
    let sessionKey: String
    let agent: AgentKind
    let tool: String
    let summary: String
    /// Правила, которые агент предлагает запомнить при «Всегда».
    let suggestions: Data?
    let reply: HookReply
    /// Вопросы агента с вариантами (AskUserQuestion). Пусто у обычного разрешения.
    var questions: [AgentQuestion] = []
    /// План, который агент просит принять (ExitPlanMode).
    var plan: String?
    /// Исходные параметры инструмента: ответ на вопрос или план обязан вернуть их целиком.
    var input: Data?
    /// Сколько секунд карточка ждёт ответа в острове. Потом хук отвечает пусто и спрашивает сам агент.
    var waitLimit: TimeInterval = 110
}

enum PermissionDecision {
    case allow, always, deny
}

struct AgentSummary {
    var agent: AgentKind
    var state: AgentState
}

/// Всё, что приложение знает об агентах: сессии, их состояния и ждущие запросы прав.
/// Ничего не разрешается само: ответ уходит агенту только после явного нажатия кнопки.
@MainActor @Observable
final class AgentCenter {
    static let shared = AgentCenter()

    private(set) var sessions: [String: AgentSession] = [:]
    private(set) var permissions: [AgentPermission] = []
    private(set) var installed: [AgentTarget: Bool] = [:]
    /// Подключена ли строка состояния Claude Code, из которой берутся лимиты.
    private(set) var limitsInstalled = false
    private(set) var usage: [AgentKind: PlanUsage] = [:]
    /// Почему не удалось взять лимиты Claude напрямую у Anthropic. nil, если всё в порядке или источник выключен.
    private(set) var claudeUsageError: String?
    private(set) var claudeUsageOn = ClaudeUsage.isEnabled

    /// Остров раскрывается, когда агент ждёт ответа на запрос прав.
    @ObservationIgnored var onNeedsAnswer: (() -> Void)?
    /// Следующее задание для занятой сессии: уходит в её терминал, когда агент закончит.
    private(set) var queuedTasks: [String: String] = [:]

    func queueTask(_ text: String, for key: String) {
        let clean = NextTask.clean(text)
        queuedTasks[key] = clean.isEmpty ? nil : clean
    }

    func cancelTask(for key: String) { queuedTasks[key] = nil }
    @ObservationIgnored private var pruneTimer: Timer?
    @ObservationIgnored private var scanTimer: Timer?
    @ObservationIgnored private var codexTimer: Timer?
    @ObservationIgnored private var claudeTimer: Timer?

    private static let maxPending = 5
    private nonisolated static let answerTimeout: TimeInterval = 110

    /// Сколько карточка ждёт ответа: на 8 секунд меньше, чем ждёт ретранслятор, чтобы пустой ответ успел дойти.
    /// В приложении Claude ретранслятор ждёт до часа: там вопрос виден и в самом приложении, и раньше карточка
    /// пропадала через 110 секунд, на середине ответа, а ответ из острова уже не доходил.
    nonisolated static func waitLimit(relayWait: Int?) -> TimeInterval {
        guard let relayWait else { return answerTimeout }
        return TimeInterval(max(10, relayWait - 8))
    }

    private init() {}

    // MARK: Сводка для острова

    /// «Готово» и «ошибка» горят две минуты и гаснут. «Работает» и «ждёт вас» горят, пока так и есть.
    private static let doneLifetime: TimeInterval = 120

    /// Меняется, когда у какого-то состояния вышел срок. Через него видам сообщается, что пора перечитать сводку.
    private(set) var tick = 0

    private func isLit(_ session: AgentSession) -> Bool {
        switch session.state {
        case .working, .waiting: true
        case .done, .error: Date().timeIntervalSince(session.updated) < Self.doneLifetime
        }
    }

    /// Сессии, которые ещё должны гореть на острове, свежие сверху.
    var litSessions: [AgentSession] {
        _ = tick
        return sessions.values.filter(isLit).sorted { $0.updated > $1.updated }
    }

    private func scheduleExpiry() {
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(Self.doneLifetime + 1))
            self?.tick += 1
        }
    }

    var summary: AgentSummary {
        if let permission = permissions.first { return AgentSummary(agent: permission.agent, state: .waiting) }
        let all = litSessions
        let pick = all.first { $0.state == .waiting } ?? all.first { $0.state == .working } ?? all.first
        guard let pick else { return AgentSummary(agent: .claude, state: .idle) }
        return AgentSummary(agent: pick.agent, state: pick.state.agentState)
    }

    /// Сессия, у которой в приложении Claude ждёт карточка «Начать в отдельной сессии?».
    var offerSession: AgentSession? {
        litSessions.first { $0.offer != nil }
    }

    /// Ответ на карточку даётся только в самом приложении Claude: вывести его вперёд.
    func openOffer() {
        if let app = NSRunningApplication.runningApplications(withBundleIdentifier: Self.claudeAppID).first {
            app.activate(options: [.activateAllWindows])
        } else if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: Self.claudeAppID) {
            NSWorkspace.shared.openApplication(at: url, configuration: NSWorkspace.OpenConfiguration())
        }
    }

    private static let claudeAppID = "com.anthropic.claudefordesktop"

    var orderedSessions: [AgentSession] {
        sessions.values.sorted { $0.updated > $1.updated }
    }

    /// Сессия, о которой говорит правая таблетка острова.
    var focusSession: AgentSession? {
        let lit = litSessions
        return lit.first { $0.state == .waiting }
            ?? lit.first { $0.state == .working }
            ?? lit.first
    }

    // MARK: Запуск

    func start() {
        refreshInstalled()
        // Последние лимиты Claude помнятся между запусками: строка состояния обновляет их, только пока агент работает.
        if let data = UserDefaults.standard.data(forKey: Self.usageKey),
           let saved = try? JSONDecoder().decode(PlanUsage.self, from: data) {
            usage[.claude] = saved
        }
        pruneTimer = Timer.scheduledTimer(withTimeInterval: 60, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.prune() }
        }
        rescanSessions()
        scanTimer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.rescanSessions() }
        }
        refreshCodexLimits()
        codexTimer = Timer.scheduledTimer(withTimeInterval: 600, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refreshCodexLimits() }
        }
        refreshClaudeUsage()
        claudeTimer = Timer.scheduledTimer(withTimeInterval: 300, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refreshClaudeUsage() }
        }
    }

    /// Включает или выключает лимиты Claude по входу `claude`. При включении сразу спрашивает.
    func setClaudeUsage(_ on: Bool) {
        ClaudeUsage.isEnabled = on
        claudeUsageOn = on
        claudeUsageError = nil
        refreshClaudeUsage()
    }

    @ObservationIgnored private var loginWatch: Task<Void, Never>?

    /// Открывает вход в claude и потом сам проверяет каждые 10 секунд, до 3 минут: не нужно ждать опроса раз в 5 минут.
    func loginForClaudeUsage() {
        if !ClaudeUsage.isEnabled { setClaudeUsage(true) }
        ClaudeUsage.openLogin()
        loginWatch?.cancel()
        loginWatch = Task { [weak self] in
            for _ in 0..<18 {
                try? await Task.sleep(for: .seconds(10))
                guard !Task.isCancelled, let self else { return }
                if case .success(let value) = await ClaudeUsage.fetch() {
                    self.claudeUsageError = nil
                    self.setUsage(.claude, value)
                    return
                }
            }
        }
    }

    func refreshClaudeUsage() {
        guard ClaudeUsage.isEnabled, !CommandLine.arguments.contains("--snapshot") else { return }
        Task {
            switch await ClaudeUsage.fetch() {
            case .success(let value):
                claudeUsageError = nil
                setUsage(.claude, value)
            case .failure(let failure):
                claudeUsageError = failure.text
            }
        }
    }

    func refreshInstalled() {
        for target in AgentTarget.allCases { installed[target] = AgentInstaller.isInstalled(target) }
        limitsInstalled = AgentInstaller.isInstalled(.claude, feature: .limits)
    }

    private static let usageKey = "plan.usage.claude"

    /// Лимиты Codex спрашиваются у самого Codex, если он установлен.
    private func refreshCodexLimits() {
        Task {
            guard let fetched = await CodexLimits.fetch() else { return }
            setUsage(.codex, fetched)
        }
    }

    func setUsage(_ agent: AgentKind, _ value: PlanUsage) {
        var value = value
        // Строка состояния Claude Code про модели не знает: лимит Fable из прежнего ответа Anthropic остаётся.
        if value.models == nil { value.models = usage[agent]?.models }
        usage[agent] = value
        if agent == .claude, let data = try? JSONEncoder().encode(value) {
            UserDefaults.standard.set(data, forKey: Self.usageKey)
        }
    }

    /// Агенты, по которым есть лимиты, в порядке показа.
    var usageAgents: [AgentKind] {
        AgentKind.allCases.filter { usage[$0]?.dominantPct() != nil }
    }

    /// Сессии без вестей полчаса убираются: терминал могли закрыть без SessionEnd.
    /// Найденные по файлам сюда не входят: их убирает `rescanSessions`, когда процесс исчез.
    private func prune() {
        let cutoff = Date().addingTimeInterval(-30 * 60)
        for (key, session) in sessions where session.updated < cutoff && session.state != .waiting && !session.discovered {
            sessions.removeValue(forKey: key)
        }
    }

    /// Подхватывает живые сессии Claude Code по файлам процессов: так они видны и после перезапуска Visor,
    /// и когда в сессии давно не было событий. Событий хуков это не заменяет и звуков не играет.
    func rescanSessions(_ entries: [ClaudeSessionEntry]? = nil) {
        let found = entries ?? ClaudeSessionFiles.scan()
        var seen = Set<String>()
        for entry in found {
            let key = "claude:\(entry.sessionID)"
            seen.insert(key)
            if let existing = sessions[key], !existing.discovered {
                if existing.name == nil, !entry.name.isEmpty { sessions[key]?.name = entry.name }
                continue
            }
            var session = sessions[key] ?? AgentSession(id: key, agent: .claude, cwd: entry.cwd, state: .done, tool: nil,
                                                       updated: entry.updated, workingSince: nil)
            session.cwd = entry.cwd
            session.name = entry.name.isEmpty ? nil : entry.name
            session.discovered = true
            let state: SessionState = entry.status == "busy" ? .working : .done
            if session.state != state || sessions[key] == nil {
                session.state = state
                session.updated = entry.updated
                session.workingSince = state == .working ? entry.updated : nil
            }
            sessions[key] = session
        }
        for (key, session) in sessions where session.discovered && !seen.contains(key) {
            sessions.removeValue(forKey: key)
        }
        tick += 1
    }

    // MARK: События

    func handle(_ request: HookRequest) {
        // Строка состояния Claude Code присылает лимиты плана, это не событие сессии.
        if request.agent == "claude-status" {
            if let object = (try? JSONSerialization.jsonObject(with: request.body)) as? [String: Any],
               let parsed = PlanParser.claude(payload: object) {
                setUsage(.claude, parsed)
            }
            request.reply.send(nil)
            return
        }
        guard let object = (try? JSONSerialization.jsonObject(with: request.body)) as? [String: Any] else {
            request.reply.send(nil)
            return
        }
        let agent = AgentKind(rawValue: request.agent) ?? .claude
        let event = AgentKind.canonicalEvent(object["hook_event_name"] as? String ?? "")
        let sessionID = object["session_id"] as? String ?? "default"
        let key = "\(agent.rawValue):\(sessionID)"
        let tool = object["tool_name"] as? String ?? ""
        let input = object["tool_input"] as? [String: Any] ?? [:]
        let now = Date()

        var session = sessions[key] ?? AgentSession(
            id: key, agent: agent, cwd: object["cwd"] as? String ?? "", state: .done, tool: nil, updated: now, workingSince: nil
        )
        if let cwd = object["cwd"] as? String, !cwd.isEmpty { session.cwd = cwd }
        session.discovered = false // события хуков точнее файлов процесса
        session.updated = now
        let before = session.state
        // Время работы агента копится в итогах дня, когда задание закончилось, упало или его прервали.
        if ["Stop", "StopFailure", "Interrupt"].contains(event), let since = session.workingSince {
            DayStats.shared.addAgentWork(seconds: Int(now.timeIntervalSince(since)), at: now)
        }

        switch event {
        case "SessionStart":
            session.state = .done
        case "UserPromptSubmit":
            session.state = .working
            session.workingSince = now
            session.tool = nil
            session.report = nil
            session.offer = nil
            dropPermissions(for: key)
        case "PreToolUse":
            if let offer = Self.sessionOffer(tool: tool, input: input) {
                // Карточку рисует само приложение Claude и ждёт клика. Хука прав на неё нет,
                // поэтому сессия «ждёт вас» уже с этого события, а не «работает».
                session.offer = offer
                session.offerKind = .session
                session.state = .waiting
                session.tool = nil
                sessions[key] = session
                if before != .waiting { SoundEngine.shared.play(.approval) }
                onNeedsAnswer?()
                request.reply.send(nil)
                return
            }
            session.offer = nil
            if !hasPermission(for: key) {
                session.state = .working
                if session.workingSince == nil { session.workingSince = now }
            }
            session.tool = Self.describe(tool: tool, input: input)
        case "PostToolUse":
            // Ответили в терминале или разрешили заранее: карточка в острове больше не нужна.
            session.offer = nil
            dropPermissions(for: key, tool: tool)
            if !hasPermission(for: key) { session.state = .working }
        case "PermissionRequest":
            if let access = Self.appOnlyAccess(tool: tool, input: input) {
                // Доступ к компьютеру Claude Code разрешает только по клику человека в самом приложении:
                // «Разрешить» из острова он молча пропустил бы. Остров показывает, что Claude ждёт, и отпускает хук.
                session.offer = access
                session.offerKind = .access
                session.state = .waiting
                session.tool = nil
                sessions[key] = session
                if before != .waiting { SoundEngine.shared.play(.approval) }
                onNeedsAnswer?()
                request.reply.send(nil)
                return
            }
            session.state = .waiting
            sessions[key] = session
            handlePermission(object: object, key: key, agent: agent, tool: tool, input: input, request: request)
            if before != .waiting { SoundEngine.shared.play(.approval) }
            return
        case "Notification":
            let type = object["notification_type"] as? String ?? ""
            let message = (object["message"] as? String ?? "").lowercased()
            if type != "idle_prompt", !message.contains("waiting for your input") {
                session.state = .waiting
                if before != .waiting { SoundEngine.shared.play(.approval) }
            }
        case "Stop":
            session.state = .done
            session.workingSince = nil
            session.tool = nil
            session.offer = nil
            dropPermissions(for: key)
            if before == .working || before == .waiting {
                SoundEngine.shared.play(.finish)
                // Отчёт считается в фоне: git и журнал могут занять долю секунды. Telegram получает его вместе с итогом.
                let cwd = session.cwd, transcript = object["transcript_path"] as? String
                let finishedAgent = agent.name, finishedProject = session.project
                Task { [weak self] in
                    let report = await AgentReports.make(cwd: cwd, transcriptPath: transcript)
                    TelegramRelay.shared.agentFinished(agent: finishedAgent, project: finishedProject, report: report?.text())
                    guard let self, var current = self.sessions[key], current.state == .done else { return }
                    current.report = report
                    self.sessions[key] = current
                }
            }
            if let task = queuedTasks.removeValue(forKey: key) {
                let finished = session
                // Пауза: агент успевает показать строку ввода, и задание не теряется.
                Task {
                    try? await Task.sleep(for: .milliseconds(1500))
                    let sent = await NextTask.deliver(task, to: finished)
                    if !sent { AgentCenter.shared.queuedTasks[key] = task }
                    AlertCenter.shared.flash(CapsuleAlert(kind: .done, text: sent ? NextTask.sentText(project: finished.project, russian: L10n.russian)
                                                                                    : NextTask.failedText(russian: L10n.russian),
                                                          symbol: sent ? "arrow.turn.down.right" : "exclamationmark.triangle",
                                                          state: sent ? .done : .waiting, blink: false), seconds: 6)
                }
            }
        case "StopFailure":
            session.state = .error
            session.workingSince = nil
            session.offer = nil
            dropPermissions(for: key)
            SoundEngine.shared.play(.error)
        case "Interrupt":
            session.state = .done
            session.workingSince = nil
            session.offer = nil
            dropPermissions(for: key)
        case "SessionEnd":
            dropPermissions(for: key)
            queuedTasks[key] = nil
            sessions.removeValue(forKey: key)
            request.reply.send(nil)
            return
        default:
            break
        }
        sessions[key] = session
        if session.state == .done || session.state == .error { scheduleExpiry() }
        request.reply.send(nil)
    }

    /// Для проверок: состаривает сессию, будто с её последнего события прошло `seconds`.
    func backdateForSnapshot(_ key: String, by seconds: TimeInterval) {
        sessions[key]?.updated = Date().addingTimeInterval(-seconds)
        tick += 1
    }

    // MARK: Запросы прав

    private func handlePermission(object: [String: Any], key: String, agent: AgentKind, tool: String,
                                  input: [String: Any], request: HookRequest) {
        // Вопрос агента и план отвечаются из острова: хук возвращает allow и updatedInput с ответом
        // (так описано в справке по хукам Claude Code). Вопрос без вариантов или пустой план показать нечем:
        // тогда, как и раньше, агент спрашивает в терминале.
        let questions = tool == "AskUserQuestion" ? Self.questions(from: input) : []
        let plan = tool == "ExitPlanMode" ? (input["plan"] as? String).flatMap { $0.isEmpty ? nil : $0 } : nil
        let asksUser = tool == "AskUserQuestion" || tool == "ExitPlanMode"
        guard permissions.count < Self.maxPending, !asksUser || !questions.isEmpty || plan != nil else {
            request.reply.send(nil)
            return
        }
        var suggestions: Data?
        if let list = object["permission_suggestions"], JSONSerialization.isValidJSONObject(list) {
            suggestions = try? JSONSerialization.data(withJSONObject: list)
        }
        var permission = AgentPermission(
            sessionKey: key, agent: agent, tool: tool, summary: Self.describe(tool: tool, input: input),
            suggestions: suggestions, reply: request.reply
        )
        permission.waitLimit = Self.waitLimit(relayWait: request.wait)
        if asksUser {
            permission.questions = questions
            permission.plan = plan
            permission.input = JSONSerialization.isValidJSONObject(input) ? try? JSONSerialization.data(withJSONObject: input) : nil
        }
        permissions.append(permission)
        onNeedsAnswer?()
        TelegramRelay.shared.permissionRequested(permission, project: sessions[key]?.project ?? "")
        SoundEngine.shared.permissionHaptic()

        let id = permission.id
        let limit = permission.waitLimit
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(limit))
            self?.expire(id)
        }
    }

    func decide(_ id: UUID, _ decision: PermissionDecision) {
        guard let permission = permissions.first(where: { $0.id == id }) else { return }
        finish(id, output: Self.hookOutput(for: permission, decision: decision))
    }

    /// Ответ на вопросы агента: «текст вопроса → выбранный вариант».
    func answer(_ id: UUID, answers: [String: String]) {
        guard let permission = permissions.first(where: { $0.id == id }) else { return }
        finish(id, output: Self.answerOutput(input: permission.input, answers: answers))
    }

    func acceptPlan(_ id: UUID) {
        guard let permission = permissions.first(where: { $0.id == id }) else { return }
        finish(id, output: Self.planOutput(input: permission.input))
    }

    /// Ответить в терминале: хук отвечает пусто, и Claude Code сам показывает свой вопрос в окне агента.
    /// `focus`: заодно вывести вперёд окно этого агента.
    func answerInTerminal(_ id: UUID, focus: Bool = false) {
        let session = permissions.first { $0.id == id }.flatMap { sessions[$0.sessionKey] }
        finish(id, output: nil, working: false)
        if focus, let session { Task { await TerminalJump.focus(session) } }
    }

    private func finish(_ id: UUID, output: String?, working: Bool = true) {
        guard let index = permissions.firstIndex(where: { $0.id == id }) else { return }
        let permission = permissions.remove(at: index)
        permission.reply.send(output)
        if working, var session = sessions[permission.sessionKey] {
            session.state = .working
            session.updated = Date()
            sessions[permission.sessionKey] = session
        }
    }

    /// Не дождались ответа: агент сам спросит в терминале.
    private func expire(_ id: UUID) {
        guard let index = permissions.firstIndex(where: { $0.id == id }) else { return }
        permissions.remove(at: index).reply.send(nil)
    }

    private func hasPermission(for key: String) -> Bool {
        permissions.contains { $0.sessionKey == key }
    }

    private func dropPermissions(for key: String, tool: String? = nil) {
        let gone = permissions.filter { $0.sessionKey == key && (tool == nil || $0.tool == tool) }
        guard !gone.isEmpty else { return }
        permissions.removeAll { permission in gone.contains { $0.id == permission.id } }
        gone.forEach { $0.reply.send(nil) }
    }

    /// Ответ в формате хука PermissionRequest: его понимают и Claude Code, и Codex.
    nonisolated static func hookOutput(for permission: AgentPermission, decision: PermissionDecision) -> String? {
        var verdict: [String: Any]
        switch decision {
        case .allow:
            verdict = ["behavior": "allow"]
        case .always:
            verdict = ["behavior": "allow"]
            if permission.agent == .claude, let data = permission.suggestions,
               let rules = try? JSONSerialization.jsonObject(with: data) {
                verdict["updatedPermissions"] = rules
            }
        case .deny:
            verdict = ["behavior": "deny", "message": String(localized: "Отклонено в Visor")]
        }
        let root: [String: Any] = ["hookSpecificOutput": ["hookEventName": "PermissionRequest", "decision": verdict]]
        guard let data = try? JSONSerialization.data(withJSONObject: root, options: [.withoutEscapingSlashes]) else { return nil }
        return String(data: data, encoding: .utf8)
    }

    // MARK: Вопросы и план

    /// Вопросы из параметров AskUserQuestion. Вопрос без текста или без вариантов пропускается.
    nonisolated static func questions(from input: [String: Any]) -> [AgentQuestion] {
        (input["questions"] as? [[String: Any]] ?? []).compactMap { raw in
            guard let text = raw["question"] as? String, !text.isEmpty else { return nil }
            let options = (raw["options"] as? [[String: Any]] ?? []).compactMap { option -> AgentQuestion.Option? in
                guard let label = option["label"] as? String, !label.isEmpty else { return nil }
                return AgentQuestion.Option(label: label, detail: option["description"] as? String ?? "")
            }
            guard !options.isEmpty else { return nil }
            return AgentQuestion(question: text, header: raw["header"] as? String ?? "", options: options,
                                 multiSelect: raw["multiSelect"] as? Bool ?? false)
        }
    }

    /// Несколько выбранных вариантов одного вопроса склеиваются через запятую, как просит справка.
    nonisolated static func joined(_ labels: [String]) -> String { labels.joined(separator: ", ") }

    /// Ответ хука на AskUserQuestion: allow и updatedInput с исходными вопросами и `answers`.
    nonisolated static func answerOutput(input: Data?, answers: [String: String]) -> String? {
        guard let input, var updated = (try? JSONSerialization.jsonObject(with: input)) as? [String: Any], !answers.isEmpty else { return nil }
        updated["answers"] = answers
        return allowOutput(updatedInput: updated)
    }

    /// Ответ хука на ExitPlanMode: план принят, параметры возвращаются как пришли.
    nonisolated static func planOutput(input: Data?) -> String? {
        guard let input, let updated = (try? JSONSerialization.jsonObject(with: input)) as? [String: Any] else { return nil }
        return allowOutput(updatedInput: updated)
    }

    private nonisolated static func allowOutput(updatedInput: [String: Any]) -> String? {
        let verdict: [String: Any] = ["behavior": "allow", "updatedInput": updatedInput]
        let root: [String: Any] = ["hookSpecificOutput": ["hookEventName": "PermissionRequest", "decision": verdict]]
        guard let data = try? JSONSerialization.data(withJSONObject: root, options: [.withoutEscapingSlashes]) else { return nil }
        return String(data: data, encoding: .utf8)
    }

    // MARK: Карточка новой сессии

    /// Карточка «Начать в отдельной сессии?» приложения Claude: его инструмент start_session с initiation "offer".
    /// Возвращает название задачи. Запуск уже выбранной сессии (proposal_id) и запуск без вопроса карточки не показывают.
    nonisolated static func sessionOffer(tool: String, input: [String: Any]) -> String? {
        guard tool.hasPrefix("mcp__ccd_session"), tool.hasSuffix("__start_session"),
              input["initiation"] as? String == "offer" else { return nil }
        let title = oneLine(input["title"] as? String ?? "", limit: 120)
        return title.isEmpty ? String(localized: "Новая задача") : title
    }

    /// Запрос прав на инструмент computer-use. Claude Code не принимает на него ответ хука
    /// («allow rules, hooks and plugins cannot approve it»), отвечают только в приложении Claude.
    /// Возвращает, к чему просят доступ: программы и причину.
    nonisolated static func appOnlyAccess(tool: String, input: [String: Any]) -> String? {
        guard tool.hasPrefix("mcp__computer-use__") else { return nil }
        let apps = (input["apps"] as? [String] ?? []).joined(separator: ", ")
        let reason = oneLine(input["reason"] as? String ?? "", limit: 120)
        switch (apps.isEmpty, reason.isEmpty) {
        case (false, false): return "\(apps): \(reason)"
        case (false, true): return apps
        case (true, false): return reason
        case (true, true): return String(tool.dropFirst("mcp__computer-use__".count))
        }
    }

    // MARK: Описание инструмента

    nonisolated static func describe(tool: String, input: [String: Any]) -> String {
        if let command = input["command"] as? String { return "\(tool) · \(oneLine(command))" }
        if let path = (input["file_path"] as? String) ?? (input["path"] as? String) {
            return "\(tool) · \((path as NSString).lastPathComponent)"
        }
        if let query = input["query"] as? String { return "\(tool) · \(oneLine(query))" }
        return tool.isEmpty ? "—" : tool
    }

    private nonisolated static func oneLine(_ text: String, limit: Int = 70) -> String {
        let flat = text.split(whereSeparator: { $0.isNewline || $0 == "\t" }).joined(separator: " ")
        return flat.count > limit ? String(flat.prefix(limit)) + "…" : flat
    }

    // MARK: Для снимков и проверок

    func clearForSnapshot() {
        sessions = [:]
        permissions = []
        usage = [:]
    }

    /// Заполняет центр примерами. Нужен только режиму `--snapshot`.
    func seedForSnapshot() {
        let now = Date()
        sessions = [
            "claude:a": AgentSession(id: "claude:a", agent: .claude, cwd: "/Users/demo/Visor", state: .working,
                                     tool: "Edit · IslandView.swift", updated: now, workingSince: now.addingTimeInterval(-84)),
            "codex:b": AgentSession(id: "codex:b", agent: .codex, cwd: "/Users/demo/demo-site", state: .done,
                                    tool: nil, updated: now.addingTimeInterval(-300), workingSince: nil),
        ]
        permissions = [
            AgentPermission(sessionKey: "claude:a", agent: .claude, tool: "Bash", summary: "Bash · npm run build",
                            suggestions: nil, reply: HookReply(fd: -1)),
        ]
        usage = [
            .claude: PlanUsage(fiveHour: PlanWindow(usedPct: 42, resetsAt: now.addingTimeInterval(2 * 3600 + 10 * 60)),
                               sevenDay: PlanWindow(usedPct: 18, resetsAt: now.addingTimeInterval(4 * 86400 + 3 * 3600)),
                               updated: now),
            .codex: PlanUsage(fiveHour: PlanWindow(usedPct: 12, resetsAt: now.addingTimeInterval(3600)),
                              sevenDay: PlanWindow(usedPct: 86, resetsAt: now.addingTimeInterval(2 * 86400)),
                              updated: now),
        ]
    }
}
