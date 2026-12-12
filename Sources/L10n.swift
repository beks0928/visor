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

    static let key = "AppleLanguages"
    /// Перенос уже сделан: дальше язык меняется только в настройках.
    static let migratedKey = "language.migrated"
    /// Ключи самого переноса: по ним не судят, пользовались ли Visor раньше.
    nonisolated static let ownKeys: Set<String> = ["AppleLanguages", "language.migrated"]

    /// Какой язык записать при первом запуске версии с английским интерфейсом. Кто уже пользовался Visor, остаётся
    /// на русском (раньше другого не было), даже если macOS на английском. Новая установка следует языку системы.
    /// nil: ничего не записывать.
    nonisolated static func migrationChoice(domain: [String: Any]?, supportExists: Bool, migrated: Bool) -> AppLanguage? {
        guard !migrated else { return nil }
        let settings = domain ?? [:]
        if settings["AppleLanguages"] != nil { return nil } // язык уже выбрали сами
        let usedBefore = settings.keys.contains { !ownKeys.contains($0) } || supportExists
        return usedBefore ? .russian : nil
    }

    /// Вызывается в самом начале запуска, до первой переведённой строки: тогда язык действует уже в этом запуске.
    static func migrateExistingInstall() {
        guard let id = Bundle.main.bundleIdentifier else { return }
        let defaults = UserDefaults.standard
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Visor", isDirectory: true)
        let domain = defaults.persistentDomain(forName: id)
        let migrated = defaults.bool(forKey: migratedKey)
        if let choice = migrationChoice(domain: domain, supportExists: FileManager.default.fileExists(atPath: support.path), migrated: migrated) {
            save(choice)
        }
        if !migrated { defaults.set(true, forKey: migratedKey) }
    }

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
