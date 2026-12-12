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
