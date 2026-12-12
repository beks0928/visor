import AppKit
import Foundation
import Security

/// Лимиты Claude напрямую у Anthropic: тот же запрос, что делает `/usage` в Claude Code.
/// Строка состояния работает только в `claude` в терминале, а приложение Claude её не вызывает,
/// поэтому без этого источника лимиты не появлялись у тех, кто сидит в приложении.
/// Токен берётся из входа `claude` (связка ключей, «Claude Code-credentials») только для чтения:
/// Visor его не обновляет и никуда, кроме api.anthropic.com, не отправляет.
enum ClaudeUsage {
    static let enabledKey = "limits.claudeOAuth"
    static let endpoint = URL(string: "https://api.anthropic.com/api/oauth/usage")!

    enum Failure: Error, Equatable {
        case notSignedIn, expired, network, rejected(Int)

        var text: String {
            switch self {
            case .notSignedIn: String(localized: "Вход в приложении Claude сюда не подходит: нужен отдельный вход в claude в терминале.")
            case .expired: String(localized: "Вход в claude устарел. Нажмите «Войти» или запустите claude в терминале.")
            case .network: String(localized: "Нет связи с Anthropic, попробую позже.")
            case .rejected(let code): String(localized: "Anthropic ответил \(code). Попробуйте войти заново: claude auth login")
            }
        }
    }

    static var isEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: enabledKey) }
        set { UserDefaults.standard.set(newValue, forKey: enabledKey) }
    }

    /// Токен и срок из JSON, который хранит Claude Code. Срок в миллисекундах.
    nonisolated static func parseCredentials(_ data: Data) -> (token: String, expires: Date?)? {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let oauth = root["claudeAiOauth"] as? [String: Any],
              let token = oauth["accessToken"] as? String, !token.isEmpty else { return nil }
        let expires = (oauth["expiresAt"] as? Double).map { Date(timeIntervalSince1970: $0 / 1000) }
        return (token, expires)
    }

    /// Ответ `/api/oauth/usage`: `five_hour` и `seven_day` с `utilization` (проценты) и `resets_at` (ISO 8601).
    nonisolated static func parse(_ data: Data, now: Date = Date()) -> PlanUsage? {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        let five = window(root["five_hour"], now: now)
        let seven = window(root["seven_day"], now: now)
        guard five != nil || seven != nil else { return nil }
        var usage = PlanUsage(fiveHour: five, sevenDay: seven, updated: now)
        usage.models = models(root, now: now)
        return usage
    }

    /// Недельные лимиты отдельных моделей: `limits` с `kind: weekly_scoped` (там Fable и другие),
    /// а у старых ответов поля `seven_day_opus` и `seven_day_sonnet`. Пустой список: отдельных лимитов нет.
    nonisolated static func models(_ root: [String: Any], now: Date) -> [ModelLimit] {
        var result: [ModelLimit] = []
        for item in root["limits"] as? [[String: Any]] ?? [] where item["kind"] as? String == "weekly_scoped" {
            let scope = item["scope"] as? [String: Any]
            let model = scope?["model"] as? [String: Any]
            guard let name = (model?["display_name"] as? String) ?? (model?["id"] as? String), !name.isEmpty,
                  let pct = (item["percent_precise"] as? Double) ?? (item["percent"] as? Double) ?? (item["percent"] as? Int).map(Double.init),
                  pct >= 0, pct <= 200 else { continue }
            let resets = (item["resets_at"] as? String).flatMap(date) ?? now.addingTimeInterval(7 * 86400)
            result.append(ModelLimit(name: name, window: PlanWindow(usedPct: min(100, pct), resetsAt: resets)))
        }
        for (key, name) in [("seven_day_opus", "Opus"), ("seven_day_sonnet", "Sonnet")] where !result.contains(where: { $0.name == name }) {
            if let window = window(root[key], now: now) { result.append(ModelLimit(name: name, window: window)) }
        }
        return result
    }

    private nonisolated static func window(_ raw: Any?, now: Date) -> PlanWindow? {
        guard let dict = raw as? [String: Any],
              let pct = (dict["utilization"] as? Double) ?? (dict["utilization"] as? Int).map(Double.init),
              pct >= 0, pct <= 200 else { return nil }
        // Пустое окно приходит без времени сброса: оно начнётся с первого запроса.
        let resets = (dict["resets_at"] as? String).flatMap(date) ?? now.addingTimeInterval(5 * 3600)
        return PlanWindow(usedPct: min(100, pct), resetsAt: resets)
    }

    private nonisolated static func date(_ text: String) -> Date? {
        let precise = ISO8601DateFormatter()
        precise.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let value = precise.date(from: text) { return value }
        let plain = ISO8601DateFormatter()
        plain.formatOptions = [.withInternetDateTime]
        if let value = plain.date(from: text) { return value }
        // Microseconds (6 знаков) ISO8601DateFormatter не читает: срезаем до миллисекунд.
        let trimmed = text.replacingOccurrences(of: #"(\.\d{3})\d+"#, with: "$1", options: .regularExpression)
        return precise.date(from: trimmed)
    }

    /// Читает вход `claude` через системную утилиту `security`, как это делает сам Claude Code.
    /// Запись создаёт `security`, поэтому ей macOS отдаёт данные без окна с паролем. Прямое чтение из Visor
    /// спрашивало пароль после каждой перезаписи записи (её обновляют Claude Code и приложение Claude).
    /// Только чтение: Visor эту запись никогда не меняет.
    nonisolated static func readCredentials() -> (token: String, expires: Date?)? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/security")
        process.arguments = ["find-generic-password", "-s", "Claude Code-credentials", "-w"]
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        do { try process.run() } catch { return nil }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { return nil }
        let text = String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
        return parseCredentials(Data(text.utf8))
    }

    /// Открывает Терминал с `claude auth login`: браузер попросит подтвердить вход, это делает сам пользователь.
    /// Через файл .command, чтобы не просить права на управление Терминалом.
    @MainActor static func openLogin() {
        let script = """
        #!/bin/zsh -l
        echo "Вход в claude для лимитов Visor. Подтвердите вход в открывшемся браузере."
        claude auth login && echo "Готово. Окно можно закрыть, Visor подхватит лимиты сам."
        """
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("visor-claude-login.command")
        do {
            try script.write(to: url, atomically: true, encoding: .utf8)
            try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path)
            NSWorkspace.shared.open(url)
        } catch {}
    }

    static func fetch() async -> Result<PlanUsage, Failure> {
        let credentials = await Task.detached { readCredentials() }.value
        guard let credentials else { return .failure(.notSignedIn) }
        if let expires = credentials.expires, expires < Date() { return .failure(.expired) }
        var request = URLRequest(url: endpoint, timeoutInterval: 15)
        request.setValue("Bearer \(credentials.token)", forHTTPHeaderField: "Authorization")
        request.setValue("oauth-2025-04-20", forHTTPHeaderField: "anthropic-beta")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        guard let (data, response) = try? await URLSession.shared.data(for: request),
              let http = response as? HTTPURLResponse else { return .failure(.network) }
        if http.statusCode == 401 { return .failure(.expired) }
        guard http.statusCode == 200 else { return .failure(.rejected(http.statusCode)) }
        guard let usage = parse(data) else { return .failure(.rejected(http.statusCode)) }
        return .success(usage)
    }
}
