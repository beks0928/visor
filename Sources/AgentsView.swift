import SwiftUI

/// Кнопка в стиле острова.
struct VisorButtonStyle: ButtonStyle {
    enum Kind { case normal, primary, danger }
    var kind: Kind = .normal
    /// Крупная кнопка главного действия (например «Выключить», когда время вышло).
    var large = false
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: large ? 15 : 12.5, weight: kind == .primary ? .semibold : .medium))
            .foregroundStyle(foreground)
            .padding(.horizontal, large ? 26 : 13)
            .frame(height: large ? 40 : 28)
            .background(background(pressed: configuration.isPressed), in: Capsule())
            .opacity(isEnabled ? 1 : 0.4)
            .scaleEffect(configuration.isPressed ? 0.97 : 1)
            .animation(.easeOut(duration: 0.1), value: configuration.isPressed)
            .contentShape(Capsule())
    }

    private var foreground: Color {
        switch kind {
        case .normal: Palette.text
        case .primary: .black
        case .danger: AgentState.error.color
        }
    }

    private func background(pressed: Bool) -> Color {
        switch kind {
        case .primary: Palette.accent.opacity(pressed ? 0.8 : 1)
        case .normal: Color.white.opacity(pressed ? 0.26 : 0.16)
        case .danger: AgentState.error.color.opacity(pressed ? 0.34 : 0.22)
        }
    }
}

/// Вкладка «Агенты»: запросы прав, сессии и подключение.
struct AgentsPage: View {
    let model: IslandModel

    var body: some View {
        let center = AgentCenter.shared
        HStack(alignment: .top, spacing: 12) {
            VScroll {
                VStack(spacing: 8) {
                    if let permission = center.permissions.first {
                        if !permission.questions.isEmpty {
                            QuestionCard(permission: permission, more: center.permissions.count - 1).id(permission.id)
                        } else if let plan = permission.plan {
                            PlanCard(permission: permission, plan: plan, more: center.permissions.count - 1)
                        } else {
                        PermissionCard(permission: permission, more: center.permissions.count - 1)
                        }
                    }
                    if let offered = center.offerSession { OfferCard(session: offered) }
                    if center.orderedSessions.isEmpty {
                        EmptyAgents(model: model)
                    } else {
                        ForEach(center.orderedSessions) { SessionRow(session: $0) }
                    }
                }
            }
            .frame(maxWidth: .infinity)
            VScroll {
                VStack(spacing: 10) {
                    ConnectionCard(model: model)
                    LimitsCard(model: model)
                    UsageCard()
                }
            }
            .frame(width: 250)
        }
    }
}

struct PermissionCard: View {
    let permission: AgentPermission
    let more: Int

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Circle().fill(AgentState.waiting.color).frame(width: 9, height: 9)
                Text("\(permission.agent.name) просит разрешение").font(.system(size: 13, weight: .semibold))
                Spacer()
                if more > 0 { Text("ещё \(more)").font(.system(size: 11)).foregroundStyle(Palette.muted) }
            }
            Text(permission.summary)
                .font(.system(size: 12, design: .monospaced))
                .foregroundStyle(Color(white: 0.85))
                .lineLimit(3)
                .frame(maxWidth: .infinity, alignment: .leading)
            HStack(spacing: 8) {
                Button("Запретить") { AgentCenter.shared.decide(permission.id, .deny) }
                    .buttonStyle(VisorButtonStyle(kind: .danger))
                    .hint(String(localized: "Запретить"), String(localized: "Агент не выполнит это действие."), keys: ["N", "⌫"])
                Button("Разрешить") { AgentCenter.shared.decide(permission.id, .allow) }
                    .buttonStyle(VisorButtonStyle(kind: .primary))
                    .hint(String(localized: "Разрешить один раз"), String(localized: "В следующий раз агент спросит снова."), keys: ["Y", "↩"])
                if permission.agent == .claude {
                    Button("Всегда") { AgentCenter.shared.decide(permission.id, .always) }
                        .buttonStyle(VisorButtonStyle())
                        .hint(String(localized: "Разрешать всегда"), String(localized: "Claude Code запомнит правило и больше не спросит про такое действие."), keys: ["A"])
                }
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 16).fill(AgentState.waiting.color.opacity(0.09)))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(AgentState.waiting.color.opacity(0.45)))
    }
}

/// Карточка приложения Claude «Начать в отдельной сессии?». Хук не умеет нажать в ней «New session»
/// или «Do it here», поэтому остров показывает, что Claude ждёт, и выводит приложение вперёд.
/// Так же — запрос доступа к компьютеру: его Claude Code разрешает только по клику в приложении.
struct OfferCard: View {
    let session: AgentSession

    private var header: LocalizedStringKey {
        session.offerKind == .access ? "\(session.agent.name) просит доступ к компьютеру" : "\(session.agent.name) предлагает отдельную сессию"
    }

    private var note: LocalizedStringKey {
        session.offerKind == .access ? "Ответ — только в приложении Claude: доступ к компьютеру Claude Code разрешает лишь по клику там, ответ из острова он не примет."
                                     : "Ответ — в приложении Claude: «New session» или «Do it here»."
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Circle().fill(AgentState.waiting.color).frame(width: 9, height: 9)
                Text(header).font(.system(size: 13, weight: .semibold))
                Spacer()
                Text(session.project).font(.system(size: 11)).foregroundStyle(Palette.muted).lineLimit(1)
            }
            Text(session.offer ?? "")
                .font(.system(size: 13))
                .foregroundStyle(Color(white: 0.85))
                .lineLimit(3)
                .frame(maxWidth: .infinity, alignment: .leading)
            Text(note)
                .font(.system(size: 11.5))
                .foregroundStyle(Palette.muted)
            Button("Открыть Claude") { AgentCenter.shared.openOffer() }
                .buttonStyle(VisorButtonStyle(kind: .primary))
                .hint(String(localized: "Открыть Claude"), String(localized: "Выведет вперёд приложение Claude, где ждёт карточка."), keys: ["↩"])
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 16).fill(AgentState.waiting.color.opacity(0.09)))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(AgentState.waiting.color.opacity(0.45)))
    }
}

/// Вопрос агента с вариантами: ответ уходит агенту прямо из острова. Вопросов бывает до четырёх, они идут по одному.
struct QuestionCard: View {
    let permission: AgentPermission
    let more: Int
    @State private var index = 0
    @State private var answers: [String: String] = [:]
    @State private var picked: Set<String> = []

    private var question: AgentQuestion { permission.questions[min(index, permission.questions.count - 1)] }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Circle().fill(AgentState.waiting.color).frame(width: 9, height: 9)
                Text("\(permission.agent.name) спрашивает").font(.system(size: 13, weight: .semibold))
                if !question.header.isEmpty { Text(question.header).font(.system(size: 11)).foregroundStyle(Palette.muted).lineLimit(1) }
                Spacer()
                if permission.questions.count > 1 {
                    Text("вопрос \(index + 1) из \(permission.questions.count)").font(.system(size: 11)).foregroundStyle(Palette.muted)
                }
                if more > 0 { Text("ещё \(more)").font(.system(size: 11)).foregroundStyle(Palette.muted) }
            }
            Text(question.question)
                .font(.system(size: 12.5))
                .lineLimit(3)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
            VStack(spacing: 4) {
                ForEach(question.options, id: \.label) { option in
                    QuestionOptionRow(option: option, multi: question.multiSelect, on: picked.contains(option.label)) { choose(option) }
                }
            }
            HStack(spacing: 8) {
                Button("В терминале") { AgentCenter.shared.answerInTerminal(permission.id, focus: true) }
                    .buttonStyle(VisorButtonStyle())
                    .hint(String(localized: "Ответить в терминале"), String(localized: "Вопрос появится в окне агента: там можно написать свой вариант."))
                if question.multiSelect {
                    Button("Ответить") { submit(AgentCenter.joined(question.options.map(\.label).filter(picked.contains))) }
                        .buttonStyle(VisorButtonStyle(kind: .primary))
                        .disabled(picked.isEmpty)
                        .hint(String(localized: "Ответить"), String(localized: "Отправить агенту выбранные варианты."))
                }
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 16).fill(AgentState.waiting.color.opacity(0.09)))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(AgentState.waiting.color.opacity(0.45)))
    }

    private func choose(_ option: AgentQuestion.Option) {
        if question.multiSelect {
            if picked.contains(option.label) { picked.remove(option.label) } else { picked.insert(option.label) }
        } else {
            submit(option.label)
        }
    }

    /// Ответ на текущий вопрос: следующий вопрос или отправка всех ответов агенту.
    private func submit(_ value: String) {
        answers[question.question] = value
        picked = []
        if index + 1 < permission.questions.count {
            index += 1
        } else {
            AgentCenter.shared.answer(permission.id, answers: answers)
        }
    }
}

private struct QuestionOptionRow: View {
    let option: AgentQuestion.Option
    let multi: Bool
    let on: Bool
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                if multi {
                    Image(systemName: on ? "checkmark.square.fill" : "square").font(.system(size: 13))
                        .foregroundStyle(on ? Palette.accent : Palette.muted)
                }
                Text(option.label).font(.system(size: 12.5, weight: .medium)).foregroundStyle(Palette.text).lineLimit(1)
                if !option.detail.isEmpty {
                    Text(option.detail).font(.system(size: 11.5)).foregroundStyle(Palette.muted).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10)
            .frame(height: 28)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 9).fill(on ? Palette.selected : (hovering ? Palette.hover : Palette.card)))
            .contentShape(RoundedRectangle(cornerRadius: 9))
        }
        .buttonStyle(PressStyle())
        .onHover { hovering = $0 }
        .hint(option.label, option.detail.isEmpty ? nil : option.detail)
    }
}

/// План агента (ExitPlanMode): принять из острова или уйти отвечать в терминал.
struct PlanCard: View {
    let permission: AgentPermission
    let plan: String
    let more: Int

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Circle().fill(AgentState.waiting.color).frame(width: 9, height: 9)
                Text("\(permission.agent.name) предлагает план").font(.system(size: 13, weight: .semibold))
                Spacer()
                if more > 0 { Text("ещё \(more)").font(.system(size: 11)).foregroundStyle(Palette.muted) }
            }
            ScrollView {
                Text(plan)
                    .font(.system(size: 11.5, design: .monospaced))
                    .foregroundStyle(Color(white: 0.85))
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .textSelection(.enabled)
            }
            .frame(maxHeight: 130)
            HStack(spacing: 8) {
                Button("В терминале") { AgentCenter.shared.answerInTerminal(permission.id, focus: true) }
                    .buttonStyle(VisorButtonStyle())
                    .hint(String(localized: "Ответить в терминале"), String(localized: "Там можно отклонить план или попросить его доработать."))
                Button("Принять план") { AgentCenter.shared.acceptPlan(permission.id) }
                    .buttonStyle(VisorButtonStyle(kind: .primary))
                    .hint(String(localized: "Принять план"), String(localized: "Агент выйдет из режима планирования и начнёт работу."), keys: ["Y", "↩"])
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 16).fill(AgentState.waiting.color.opacity(0.09)))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(AgentState.waiting.color.opacity(0.45)))
    }
}

struct SessionRow: View {
    let session: AgentSession
    /// Окно агента не нашлось: подпись на пару секунд вместо молчания.
    @State private var missing = false
    @State private var editingNext = false

    var body: some View {
        VStack(spacing: 0) {
            mainRow
            if editingNext { NextTaskEditor(session: session) { editingNext = false } }
        }
        .listRow()
    }

    private var mainRow: some View {
        HStack(spacing: 10) {
            Circle().fill(session.state.agentState.color).frame(width: 9, height: 9)
            VStack(alignment: .leading, spacing: 1) {
                Text(session.project).font(.system(size: 13, weight: .medium)).lineLimit(1)
                Text(detail)
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundStyle(Palette.muted)
                    .lineLimit(1)
            }
            Spacer(minLength: 8)
            // Справа: сколько агент работает над текущим заданием, секунды идут сами.
            if session.state == .working, let since = session.workingSince {
                TimelineView(.periodic(from: .now, by: 1)) { context in
                    Text(Self.runTime(since: since, at: context.date))
                        .font(.system(size: 12, weight: .medium, design: .rounded).monospacedDigit())
                        .foregroundStyle(Palette.text)
                }
            }
            if session.state == .done, session.report != nil {
                Button { Task { await AgentReports.openChanges(cwd: session.cwd) } } label: {
                    Image(systemName: "doc.text.magnifyingglass").font(.system(size: 12, weight: .medium)).foregroundStyle(Palette.muted)
                        .frame(width: 26, height: 26).contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .hint(String(localized: "Открыть изменения"), String(localized: "Все изменения в папке сессии одним файлом: что агент добавил и убрал."))
                .accessibilityLabel(String(localized: "Открыть изменения"))
            }
            if session.state == .working || AgentCenter.shared.queuedTasks[session.id] != nil {
                Button {
                    if AgentCenter.shared.queuedTasks[session.id] != nil, !editingNext { AgentCenter.shared.cancelTask(for: session.id) } else { editingNext.toggle() }
                } label: {
                    Image(systemName: AgentCenter.shared.queuedTasks[session.id] != nil ? "text.badge.xmark" : "text.badge.plus")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(AgentCenter.shared.queuedTasks[session.id] != nil ? Palette.text : Palette.muted)
                        .frame(width: 26, height: 26).contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .hint(AgentCenter.shared.queuedTasks[session.id] != nil ? String(localized: "Убрать задание из очереди") : String(localized: "Следующее задание"),
                      String(localized: "Задание уйдёт агенту, когда он закончит. Работает в Terminal и iTerm2."))
            }
            Text(missing ? String(localized: "окно не найдено") : session.agent.name).font(.system(size: 11)).foregroundStyle(Palette.muted)
            Button {
                Task {
                    let found = await TerminalJump.focus(session)
                    guard !found else { return }
                    missing = true
                    try? await Task.sleep(for: .seconds(2))
                    missing = false
                }
            } label: {
                Image(systemName: "terminal").font(.system(size: 12, weight: .medium)).foregroundStyle(Palette.muted)
                    .frame(width: 26, height: 26).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .hint(String(localized: "Перейти к агенту"), String(localized: "Вывести вперёд окно Terminal, iTerm2, Ghostty или Warp с этой сессией."))
            .accessibilityLabel("Перейти к агенту")
        }
        .padding(.horizontal, 12)
        .frame(height: 44)
    }

    /// «4:07», «1:02:15».
    static func runTime(since: Date, at date: Date) -> String {
        let seconds = max(0, Int(date.timeIntervalSince(since)))
        return seconds >= 3600 ? String(format: "%d:%02d:%02d", seconds / 3600, seconds % 3600 / 60, seconds % 60)
            : String(format: "%d:%02d", seconds / 60, seconds % 60)
    }

    private var detail: String {
        if let next = AgentCenter.shared.queuedTasks[session.id] { return (L10n.russian ? "Дальше: " : "Next: ") + next }
        if session.state == .working, let tool = session.tool { return tool }
        if session.state == .done, let report = session.report { return report.text() }
        return session.state.title
    }
}

struct EmptyAgents: View {
    let model: IslandModel

    var body: some View {
        let connected = AgentTarget.allCases.contains { AgentCenter.shared.installed[$0] == true }
        VStack(spacing: 8) {
            Text("Нет активных сессий").font(.system(size: 13, weight: .medium))
            Text(connected
                 ? String(localized: "Запустите агента в терминале: он появится здесь.")
                 : String(localized: "Подключите агента (Claude Code, Codex, Gemini CLI и другие), и его сессии появятся здесь."))
                .font(.system(size: 12))
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
            if !connected {
                Button("Подключить агентов") { model.openSettings(.agents) }
                    .buttonStyle(VisorButtonStyle(kind: .primary))
            }
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 30)
        .background(RoundedRectangle(cornerRadius: 16).fill(Palette.card))
    }
}

enum PlanStyle {
    static func color(_ pct: Double) -> Color {
        pct >= 90 ? AgentState.error.color : pct >= 70 ? AgentState.waiting.color : Palette.accent
    }

    static func reset(_ date: Date, now: Date = Date()) -> String {
        let seconds = Int(date.timeIntervalSince(now))
        if seconds <= 0 { return String(localized: "уже сброшено") }
        let days = seconds / 86400, hours = seconds % 86400 / 3600, minutes = seconds % 3600 / 60
        if days > 0 { return String(localized: "сброс через \(days) д \(hours) ч") }
        if hours > 0 { return String(localized: "сброс через \(hours) ч \(minutes) мин") }
        return String(localized: "сброс через \(max(minutes, 1)) мин")
    }
}

/// Лимиты плана: окно 5 часов и неделя, по каждому агенту, у которого они известны.
struct LimitsCard: View {
    let model: IslandModel

    var body: some View {
        let center = AgentCenter.shared
        VStack(alignment: .leading, spacing: 10) {
            Text("Лимиты плана")
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(Palette.muted)
            if center.usageAgents.isEmpty {
                Text(emptyText(center))
                    .font(.system(size: 12))
                    .foregroundStyle(Palette.muted)
                    .fixedSize(horizontal: false, vertical: true)
                HStack(spacing: 6) {
                    if center.claudeUsageOn {
                        Button("Войти") { center.loginForClaudeUsage() }.buttonStyle(VisorButtonStyle(kind: .primary))
                            .hint(String(localized: "Войти в claude"), String(localized: "Откроется Терминал и браузер. Лимиты появятся сами, как только вход пройдёт."))
                        Button("Проверить") { center.refreshClaudeUsage() }.buttonStyle(VisorButtonStyle())
                    } else {
                        Button("Брать у Anthropic") { center.setClaudeUsage(true) }.buttonStyle(VisorButtonStyle(kind: .primary))
                    }
                    if !center.claudeUsageOn {
                        Button("Настроить") { model.openSettings(.agents) }.buttonStyle(VisorButtonStyle())
                    }
                }
            } else {
                ForEach(center.usageAgents, id: \.self) { agent in
                    VStack(alignment: .leading, spacing: 6) {
                        HStack(spacing: 6) {
                            Circle().fill(agent.color).frame(width: 7, height: 7)
                            Text(agent.name).font(.system(size: 12, weight: .medium))
                            Spacer(minLength: 4)
                            // Старые цифры подписаны: по ним видно, что они могли уже измениться.
                            if let updated = center.usage[agent]?.updated, let age = Self.ageText(updated: updated) {
                                Text(age).font(.system(size: 10)).foregroundStyle(Palette.muted)
                            }
                        }
                        if let window = center.usage[agent]?.fiveHour { LimitRow(title: String(localized: "5 часов"), window: window) }
                        if let window = center.usage[agent]?.sevenDay { LimitRow(title: String(localized: "Неделя"), window: window) }
                        ForEach(center.usage[agent]?.models ?? [], id: \.name) { model in
                            LimitRow(title: model.name, window: model.window)
                        }
                    }
                }
                if let error = center.claudeUsageError {
                    Text(error).font(.system(size: 10.5)).foregroundStyle(Palette.muted)
                        .fixedSize(horizontal: false, vertical: true)
                    // Вход claude живёт 8 часов: когда он устарел, войти заново можно прямо отсюда.
                    Button("Войти заново") { center.loginForClaudeUsage() }.buttonStyle(VisorButtonStyle())
                        .hint(String(localized: "Войти в claude"), String(localized: "Лимиты обновятся сами, как только вход пройдёт."))
                }
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .flatSection()
        // После входа в терминале не ждать 5 минут: проверка при каждом открытии вкладки.
        .onAppear { if AgentCenter.shared.claudeUsageError != nil { AgentCenter.shared.refreshClaudeUsage() } }
    }
}

extension LimitsCard {
    /// «обновлено 25 мин назад» для цифр старше 10 минут. Свежие не подписываются, чтобы не шуметь.
    nonisolated static func ageText(updated: Date, now: Date = Date()) -> String? {
        let minutes = Int(now.timeIntervalSince(updated) / 60)
        guard minutes >= 10 else { return nil }
        if minutes < 60 { return String(localized: "\(minutes) мин назад") }
        let hours = minutes / 60
        if hours < 24 { return String(localized: "\(hours) ч назад") }
        return String(localized: "\(hours / 24) д назад")
    }

    /// Честно говорит, откуда возьмутся лимиты: приложение Claude строку состояния не вызывает.
    func emptyText(_ center: AgentCenter) -> String {
        if center.claudeUsageOn { return center.claudeUsageError ?? String(localized: "Спрашиваю у Anthropic…") }
        return String(localized: "Приложение Claude лимиты не присылает, они приходят только из claude в терминале. Visor может спрашивать их у Anthropic по вашему входу в claude.")
    }
}

struct LimitRow: View {
    let title: String
    let window: PlanWindow

    var body: some View {
        let pct = window.effectivePct()
        VStack(alignment: .leading, spacing: 3) {
            HStack {
                Text(title).font(.system(size: 11.5))
                Spacer()
                Text("\(Int(pct.rounded())) %").font(.system(size: 11.5, design: .rounded).monospacedDigit())
            }
            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.white.opacity(0.16))
                    Capsule().fill(PlanStyle.color(pct)).frame(width: max(4, proxy.size.width * pct / 100))
                }
            }
            .frame(height: 5)
            Text(PlanStyle.reset(window.resetsAt)).font(.system(size: 10)).foregroundStyle(Palette.muted)
        }
    }
}

struct ConnectionCard: View {
    let model: IslandModel

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Подключение")
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(Palette.muted)
            ForEach(AgentPins.shared.pinned) { target in
                let on = AgentCenter.shared.installed[target] == true
                HStack(spacing: 8) {
                    Circle().fill(on ? AgentState.done.color : Color(white: 0.3)).frame(width: 8, height: 8)
                    Text(target.title).font(.system(size: 13))
                    Spacer()
                    Text(on ? String(localized: "хуки установлены") : String(localized: "не подключён"))
                        .font(.system(size: 11))
                        .foregroundStyle(Palette.muted)
                }
            }
            Button("Все агенты") { model.openSettings(.agents) }
                .buttonStyle(VisorButtonStyle())
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .flatSection()
    }
}
