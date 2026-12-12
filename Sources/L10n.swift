import AppKit
import Foundation

/// Язык интерфейса. Строки переводятся через Localizable.xcstrings; этот флаг нужен только там,
/// где по-русски три формы числа (1 песня, 2 песни, 5 песен), а по-английски две.
enum L10n {
    nonisolated static var russian: Bool {
        Bundle.main.preferredLocalizations.first?.hasPrefix("ru") ?? true
    }

    /// Локаль для дат, времени и названий языков: та же, что у интерфейса.
    nonisolated static var locale: Locale { Locale(identifier: russian ? "ru_RU" : "en_US") }
}

/// Язык, выбранный в настройках. Хранится как AppleLanguages в настройках самого Visor,
/// поэтому macOS подхватывает его при следующем запуске; «как в системе» убирает ключ.
enum AppLanguage: String, CaseIterable, Hashable {
    case system, english, russian

    private static let key = "AppleLanguages"

    /// Что сохранено сейчас (может отличаться от языка, с которым Visor запущен).
    static var saved: AppLanguage {
        guard let id = Bundle.main.bundleIdentifier,
              let list = UserDefaults.standard.persistentDomain(forName: id)?[key] as? [String],
              let first = list.first else { return .system }
        if first.hasPrefix("ru") { return .russian }
        if first.hasPrefix("en") { return .english }
        return .system
    }

    /// Язык, с которым Visor запущен: с ним сравниваем выбор, чтобы предложить перезапуск.
    static let atLaunch: AppLanguage = saved

    static func save(_ language: AppLanguage) {
        switch language {
        case .system: UserDefaults.standard.removeObject(forKey: key)
        case .english: UserDefaults.standard.set(["en"], forKey: key)
        case .russian: UserDefaults.standard.set(["ru"], forKey: key)
        }
    }

    var title: String {
        switch self {
        case .system: String(localized: "Как в системе")
        case .english: "English"
        case .russian: "Русский"
        }
    }

    /// Закрывает Visor и открывает его снова, когда старый процесс уже вышел.
    @MainActor static func relaunch() {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        process.arguments = ["-c", "sleep 1; /usr/bin/open \"$0\"", Bundle.main.bundleURL.path]
        try? process.run()
        NSApp.terminate(nil)
    }
}
