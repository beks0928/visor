import Foundation
import SwiftUI

/// Ответы агенту с телефона через свой Telegram-бот: запрос разрешения приходит сообщением с кнопками
/// «Разрешить» и «Отклонить», «агент закончил» — сообщением с отчётом. Токен бота от BotFather лежит в связке ключей,
/// номер чата — в настройках. Visor слушает бота сам (длинный опрос getUpdates), пока он запущен и Mac не спит.
/// Этот бот не должен одновременно отвечать кому-то ещё: getUpdates отдаёт каждое сообщение только одному слушателю.
@MainActor @Observable
final class TelegramRelay {
    static let shared = TelegramRelay()
    static let tokenAccount = "telegram-bot-token"

    enum Status: Equatable {
        case off
        case checking
        /// Токен принят, ждём /start от пользователя, чтобы узнать номер чата.
        case waitingStart(bot: String)
        case connected(bot: String)
        case failed(String)
    }

    private(set) var status: Status = .off
    @ObservationIgnored private let defaults = UserDefaults.standard
    @ObservationIgnored private var poller: Task<Void, Never>?
    @ObservationIgnored private var offset = 0
    /// Какое сообщение в Telegram относится к какому запросу: после ответа кнопки убираются.
    @ObservationIgnored private var messages: [UUID: Int] = [:]

    private var chatID: Int? {
        get { defaults.object(forKey: "telegram.chatId") as? Int }
        set { defaults.set(newValue, forKey: "telegram.chatId") }
    }
    private var botName: String? {
        get { defaults.string(forKey: "telegram.bot") }
        set { defaults.set(newValue, forKey: "telegram.bot") }
    }

    // MARK: Правила (проверяются в самопроверке)

    /// Кнопки: «a:<id>» разрешить, «d:<id>» отклонить.
    nonisolated static func callbackData(_ id: UUID, allow: Bool) -> String { (allow ? "a:" : "d:") + id.uuidString }

    nonisolated static func parseCallback(_ data: String) -> (id: UUID, allow: Bool)? {
        let parts = data.split(separator: ":", maxSplits: 1).map(String.init)
        guard parts.count == 2, parts[0] == "a" || parts[0] == "d", let id = UUID(uuidString: parts[1]) else { return nil }
        return (id, parts[0] == "a")
    }

    enum Update: Equatable {
        case message(chat: Int, text: String)
        case callback(id: String, chat: Int, messageID: Int, data: String)
    }

    /// Ответ getUpdates: номер следующего обновления и сами обновления.
    nonisolated static func parseUpdates(_ data: Data) -> (next: Int?, updates: [Update]) {
        guard let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any], root["ok"] as? Bool == true,
              let list = root["result"] as? [[String: Any]] else { return (nil, []) }
        var next: Int?
        var updates: [Update] = []
        for item in list {
            if let id = item["update_id"] as? Int { next = max(next ?? 0, id + 1) }
            if let message = item["message"] as? [String: Any], let chat = (message["chat"] as? [String: Any])?["id"] as? Int {
                updates.append(.message(chat: chat, text: message["text"] as? String ?? ""))
            } else if let query = item["callback_query"] as? [String: Any], let id = query["id"] as? String,
                      let message = query["message"] as? [String: Any], let chat = (message["chat"] as? [String: Any])?["id"] as? Int,
                      let messageID = message["message_id"] as? Int {
                updates.append(.callback(id: id, chat: chat, messageID: messageID, data: query["data"] as? String ?? ""))
            }
        }
        return (next, updates)
    }

    nonisolated static func permissionText(agent: String, project: String, summary: String, russian: Bool) -> String {
        russian ? "\(agent) просит разрешение · \(project)\n\(summary)" : "\(agent) asks for permission · \(project)\n\(summary)"
    }

    nonisolated static func doneText(agent: String, project: String, report: String?, russian: Bool) -> String {
        let head = russian ? "\(agent) закончил · \(project)" : "\(agent) finished · \(project)"
        return report.map { head + "\n" + $0 } ?? head
    }

    // MARK: Подключение

    var tokenSaved: Bool { SecretStore.get(Self.tokenAccount) != nil }

    /// Токен проверяется у Telegram (getMe), потом ждём /start, чтобы узнать, куда писать.
    func connect(token: String) async {
        let token = token.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !token.isEmpty else { return }
        status = .checking
        guard let me = await call(token: token, "getMe", [:]), let user = me["result"] as? [String: Any],
              let name = user["username"] as? String else {
            status = .failed(String(localized: "Telegram не принял токен. Скопируйте его из BotFather целиком."))
            return
        }
        guard SecretStore.set(token, account: Self.tokenAccount) else {
            status = .failed(String(localized: "Не получилось сохранить токен в связке ключей."))
            return
        }
        botName = name
        chatID = nil
        status = .waitingStart(bot: name)
        startPolling()
    }

    func disconnect() {
        poller?.cancel()
        poller = nil
        SecretStore.delete(Self.tokenAccount)
        chatID = nil
        botName = nil
        status = .off
    }

    /// При запуске Visor: если бот уже подключён, слушаем его снова.
    func start() {
        guard !CommandLine.arguments.contains("--snapshot"), poller == nil, let name = botName, SecretStore.get(Self.tokenAccount) != nil else { return }
        status = chatID == nil ? .waitingStart(bot: name) : .connected(bot: name)
        startPolling()
    }

    // MARK: Сообщения

    func permissionRequested(_ permission: AgentPermission, project: String) {
        guard case .connected = status, let chat = chatID else { return }
        let text = Self.permissionText(agent: permission.agent.name, project: project, summary: permission.summary, russian: L10n.russian)
        var body: [String: Any] = ["chat_id": chat, "text": text]
        // Вопросы с вариантами и план отвечаются в острове или в терминале: кнопок у них нет.
        if permission.questions.isEmpty, permission.plan == nil {
            body["reply_markup"] = ["inline_keyboard": [[
                ["text": String(localized: "Разрешить"), "callback_data": Self.callbackData(permission.id, allow: true)],
                ["text": String(localized: "Отклонить"), "callback_data": Self.callbackData(permission.id, allow: false)],
            ]]]
        }
        Task {
            guard let token = SecretStore.get(Self.tokenAccount), let sent = await call(token: token, "sendMessage", body),
                  let message = sent["result"] as? [String: Any], let id = message["message_id"] as? Int else { return }
            messages[permission.id] = id
        }
    }

    func agentFinished(agent: String, project: String, report: String?) {
        guard case .connected = status, let chat = chatID else { return }
        let text = Self.doneText(agent: agent, project: project, report: report, russian: L10n.russian)
        Task {
            guard let token = SecretStore.get(Self.tokenAccount) else { return }
            _ = await call(token: token, "sendMessage", ["chat_id": chat, "text": text])
        }
    }

    // MARK: Опрос

    private func startPolling() {
        poller?.cancel()
        poller = Task { [weak self] in
            while !Task.isCancelled {
                guard let self, let token = SecretStore.get(Self.tokenAccount) else { return }
                guard let data = await self.raw(token: token, "getUpdates", ["timeout": 50, "offset": self.offset], timeout: 60) else {
                    try? await Task.sleep(for: .seconds(5)) // нет сети: пробуем снова чуть позже
                    continue
                }
                let parsed = Self.parseUpdates(data)
                if let next = parsed.next { self.offset = next }
                for update in parsed.updates { await self.handle(update, token: token) }
            }
        }
    }

    private func handle(_ update: Update, token: String) async {
        switch update {
        case .message(let chat, let text):
            // Номер чата узнаётся по первому /start после подключения. Чужие сообщения потом не принимаются.
            guard chatID == nil, text.hasPrefix("/start"), let name = botName else { return }
            chatID = chat
            status = .connected(bot: name)
            _ = await call(token: token, "sendMessage", ["chat_id": chat, "text": String(localized: "Visor подключён. Сюда будут приходить запросы разрешения и сообщения, когда агент закончил.")])
        case .callback(let id, let chat, let messageID, let data):
            guard chat == chatID, let parsed = Self.parseCallback(data) else {
                _ = await call(token: token, "answerCallbackQuery", ["callback_query_id": id])
                return
            }
            let pending = AgentCenter.shared.permissions.contains { $0.id == parsed.id }
            if pending { AgentCenter.shared.decide(parsed.id, parsed.allow ? .allow : .deny) }
            let note = pending ? (parsed.allow ? String(localized: "Разрешено") : String(localized: "Отклонено")) : String(localized: "Уже отвечено")
            _ = await call(token: token, "answerCallbackQuery", ["callback_query_id": id, "text": note])
            // Кнопки убираются, чтобы не нажать второй раз.
            _ = await call(token: token, "editMessageReplyMarkup", ["chat_id": chat, "message_id": messageID, "reply_markup": ["inline_keyboard": [[String: Any]]()]])
            messages.removeValue(forKey: parsed.id)
        }
    }

    // MARK: Сеть

    private func raw(token: String, _ method: String, _ body: [String: Any], timeout: TimeInterval = 15) async -> Data? {
        guard let url = URL(string: "https://api.telegram.org/bot\(token)/\(method)"),
              let payload = try? JSONSerialization.data(withJSONObject: body) else { return nil }
        var request = URLRequest(url: url, timeoutInterval: timeout)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = payload
        guard let (data, response) = try? await URLSession.shared.data(for: request),
              (response as? HTTPURLResponse)?.statusCode == 200 else { return nil }
        return data
    }

    private func call(token: String, _ method: String, _ body: [String: Any]) async -> [String: Any]? {
        guard let data = await raw(token: token, method, body),
              let object = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any], object["ok"] as? Bool == true else { return nil }
        return object
    }
}

/// Строка настроек «Telegram» во вкладке «Агенты».
struct TelegramSettings: View {
    var relay: TelegramRelay = .shared
    @State private var token = ""
    @FocusState private var focused: Bool

    private var subtitle: String {
        switch relay.status {
        case .off: String(localized: "запросы разрешения и «агент закончил» в вашем боте")
        case .checking: String(localized: "проверяю токен…")
        case .waitingStart(let bot): String(localized: "напишите /start боту @\(bot), чтобы Visor узнал ваш чат")
        case .connected(let bot): String(localized: "подключён: @\(bot)")
        case .failed(let text): text
        }
    }

    var body: some View {
        SettingRow(title: "Telegram", subtitle: subtitle) {
            switch relay.status {
            case .connected, .waitingStart:
                Button(String(localized: "Отключить")) { relay.disconnect() }.buttonStyle(VisorButtonStyle())
            default:
                SecureField(String(localized: "Токен бота от BotFather"), text: $token)
                    .textFieldStyle(.plain)
                    .focused($focused)
                    .padding(.horizontal, 10)
                    .frame(width: 210, height: 28)
                    .background(RoundedRectangle(cornerRadius: 9).fill(Palette.hover))
                    .overlay(RoundedRectangle(cornerRadius: 9).stroke(focused ? Palette.accent : Palette.cardBorder))
                Button(String(localized: "Подключить")) {
                    let value = token
                    token = ""
                    Task { await relay.connect(token: value) }
                }
                .buttonStyle(VisorButtonStyle(kind: .primary))
                .disabled(token.trimmingCharacters(in: .whitespaces).isEmpty || relay.status == .checking)
                .hint(String(localized: "Подключить бота"), String(localized: "Нужен отдельный бот: создайте его в @BotFather и вставьте токен. Токен хранится в связке ключей."))
            }
        }
    }
}
