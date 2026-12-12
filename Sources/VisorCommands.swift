import AppKit
import AppIntents
import SwiftUI

/// Visor снаружи: действия для Быстрых команд и Siri («включи Awake на 2 часа», «запусти Pomodoro», «покажи сообщение»)
/// и команда `visor` для терминала. Терминальная команда открывает адрес `visor://…` с личным ключом из файла,
/// который может прочитать только ваша учётная запись: так сайт в браузере не включит Awake и не покажет текст на острове.
enum VisorCommand: Equatable {
    case notify(String)
    case pomodoro(minutes: Int)
    case awake(hours: Double)

    /// `visor://notify?text=…&key=…`, `visor://pomodoro?minutes=25&key=…`, `visor://awake?hours=2&key=…`.
    nonisolated static func parse(_ url: URL, key: String?) -> VisorCommand? {
        guard url.scheme == "visor", let key, !key.isEmpty,
              let items = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems,
              items.first(where: { $0.name == "key" })?.value == key else { return nil }
        func value(_ name: String) -> String? { items.first { $0.name == name }?.value }
        switch url.host {
        case "notify":
            guard let text = value("text")?.trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty else { return nil }
            return .notify(String(text.prefix(140)))
        case "pomodoro":
            let minutes = value("minutes").flatMap(Int.init) ?? 25
            return (1...240).contains(minutes) ? .pomodoro(minutes: minutes) : nil
        case "awake":
            guard let hours = value("hours").flatMap(Double.init), hours > 0, hours <= 12 else { return nil }
            return .awake(hours: hours)
        default:
            return nil
        }
    }

    /// Секунды для Awake: кратно шагу ползунка (5 минут) и не больше 12 часов.
    nonisolated static func awakeSeconds(hours: Double) -> Int {
        let minutes = max(5, min(720, Int((hours * 60 / 5).rounded()) * 5))
        return minutes * 60
    }

    @MainActor func run() async -> String {
        switch self {
        case .notify(let text):
            AlertCenter.shared.flash(CapsuleAlert(kind: .message, text: text, symbol: "text.bubble", state: .done, blink: false), seconds: 8)
            return String(localized: "Показано на острове")
        case .pomodoro(let minutes):
            TimeStore.shared.start(seconds: TimeInterval(minutes * 60), label: String(localized: "Фокус"))
            return String(localized: "Pomodoro запущен")
        case .awake(let hours):
            await LidAwake.shared.enable(seconds: Self.awakeSeconds(hours: hours))
            return LidAwake.shared.message ?? String(localized: "Awake включён")
        }
    }
}

/// Терминальная команда `visor` и её ключ.
@MainActor
enum VisorCLI {
    static var keyURL: URL { VisorPaths.supportDir.appendingPathComponent("cli-key") }
    static var scriptURL: URL { VisorPaths.supportDir.appendingPathComponent("bin/visor") }
    static var linkURL: URL { FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".local/bin/visor") }

    /// Ключ создаётся один раз, файл доступен только владельцу.
    static func key() -> String {
        if let saved = try? String(contentsOf: keyURL, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines), !saved.isEmpty { return saved }
        let fresh = UUID().uuidString + UUID().uuidString
        try? FileManager.default.createDirectory(at: VisorPaths.supportDir, withIntermediateDirectories: true)
        FileManager.default.createFile(atPath: keyURL.path, contents: Data(fresh.utf8), attributes: [.posixPermissions: 0o600])
        return fresh
    }

    nonisolated static let script = #"""
    #!/bin/sh
    # Команда Visor для терминала. Ставится из «Настройки → Основные».
    #   visor notify "текст"     сообщение на острове
    #   visor pomodoro [минуты]  Pomodoro, по умолчанию 25 минут
    #   visor awake <часы>       Awake (Mac не засыпает с закрытой крышкой)
    key_file="$HOME/Library/Application Support/Visor/cli-key"
    [ -r "$key_file" ] || { echo "Visor ещё не запускался на этом Mac."; exit 1; }
    key=$(cat "$key_file")
    enc() { /usr/bin/python3 -c 'import sys, urllib.parse; print(urllib.parse.quote(sys.argv[1], safe=""))' "$1"; }
    case "$1" in
      notify)   [ -n "$2" ] || { echo "Напишите текст: visor notify \"текст\""; exit 1; }
                url="visor://notify?text=$(enc "$2")&key=$key" ;;
      pomodoro) url="visor://pomodoro?minutes=${2:-25}&key=$key" ;;
      awake)    [ -n "$2" ] || { echo "Сколько часов: visor awake 2"; exit 1; }
                url="visor://awake?hours=${2%h}&key=$key" ;;
      *)        echo "visor notify \"текст\" | visor pomodoro [минуты] | visor awake <часы>"; exit 1 ;;
    esac
    /usr/bin/open -g "$url"
    """#

    static var installed: Bool { FileManager.default.fileExists(atPath: linkURL.path) }

    /// Скрипт в папке Visor и ссылка на него в `~/.local/bin`. false: не получилось записать.
    @discardableResult
    static func install() -> Bool {
        let fm = FileManager.default
        _ = key()
        do {
            try fm.createDirectory(at: scriptURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            try script.write(to: scriptURL, atomically: true, encoding: .utf8)
            try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: scriptURL.path)
            try fm.createDirectory(at: linkURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            if (try? fm.destinationOfSymbolicLink(atPath: linkURL.path)) != nil || fm.fileExists(atPath: linkURL.path) {
                try fm.removeItem(at: linkURL)
            }
            try fm.createSymbolicLink(at: linkURL, withDestinationURL: scriptURL)
            return true
        } catch {
            return false
        }
    }

    /// Адрес из терминала. Без верного ключа ничего не делает.
    static func handle(_ url: URL) {
        guard let command = VisorCommand.parse(url, key: key()) else { return }
        Task { _ = await command.run() }
    }
}

/// Строка в «Настройки → Основные»: поставить команду `visor`.
struct CLIRow: View {
    @State private var installed = VisorCLI.installed
    @State private var failed = false

    var body: some View {
        SettingRow(title: String(localized: "Команда visor в терминале"),
                   subtitle: failed ? String(localized: "не получилось записать в ~/.local/bin")
                       : installed ? "visor notify \"…\" · visor pomodoro 25 · visor awake 2" : String(localized: "сообщения на острове, Pomodoro и Awake из терминала")) {
            Button(installed ? String(localized: "Обновить") : String(localized: "Установить")) {
                failed = !VisorCLI.install()
                installed = VisorCLI.installed
            }
            .buttonStyle(VisorButtonStyle(kind: installed ? .normal : .primary))
            .hint(String(localized: "Команда visor"), String(localized: "Ставит ссылку ~/.local/bin/visor. Если терминал её не находит, добавьте ~/.local/bin в PATH."))
        }
    }
}

// MARK: Быстрые команды

struct StartPomodoroIntent: AppIntent {
    static let title: LocalizedStringResource = "Запустить Pomodoro"
    static let description = IntentDescription("Запускает помидор фокуса на острове Visor.")

    @Parameter(title: "Минуты", default: 25, inclusiveRange: (1, 240))
    var minutes: Int

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        let result = await VisorCommand.pomodoro(minutes: minutes).run()
        return .result(dialog: "\(result)")
    }
}

struct StartAwakeIntent: AppIntent {
    static let title: LocalizedStringResource = "Включить Awake"
    static let description = IntentDescription("Mac не засыпает с закрытой крышкой заданное время. Нужно правило из настроек Awake.")

    @Parameter(title: "Сколько часов", default: 2, inclusiveRange: (0.1, 12))
    var hours: Double

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        let result = await VisorCommand.awake(hours: hours).run()
        return .result(dialog: "\(result)")
    }
}

struct ShowMessageIntent: AppIntent {
    static let title: LocalizedStringResource = "Показать сообщение на острове"
    static let description = IntentDescription("Показывает короткий текст в таблетке у выреза.")

    @Parameter(title: "Текст")
    var text: String

    @MainActor
    func perform() async throws -> some IntentResult {
        _ = await VisorCommand.notify(String(text.prefix(140))).run()
        return .result()
    }
}

struct VisorShortcuts: AppShortcutsProvider {
    static var appShortcuts: [AppShortcut] {
        AppShortcut(intent: StartPomodoroIntent(), phrases: ["Запусти Pomodoro в \(.applicationName)", "Start Pomodoro in \(.applicationName)"],
                    shortTitle: "Pomodoro", systemImageName: "timer")
        AppShortcut(intent: StartAwakeIntent(), phrases: ["Включи Awake в \(.applicationName)", "Turn on Awake in \(.applicationName)"],
                    shortTitle: "Awake", systemImageName: "laptopcomputer")
        AppShortcut(intent: ShowMessageIntent(), phrases: ["Покажи сообщение в \(.applicationName)", "Show a message in \(.applicationName)"],
                    shortTitle: "Message", systemImageName: "text.bubble")
    }
}
