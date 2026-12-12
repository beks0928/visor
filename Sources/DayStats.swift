import Foundation

/// Итоги дня: помидоры, минуты фокуса и время на YouTube, TikTok и Instagram во время помидора.
/// Хранятся в настройках Visor последние 60 дней; из них собираются вечерний итог и недельная карточка.
struct DayRecord: Codable, Equatable, Sendable {
    var pomodoros = 0
    var focusMinutes = 0
    var distractedSeconds = 0
}

@MainActor
final class DayStats {
    static let shared = DayStats()
    static let key = "stats.days"

    private(set) var days: [String: DayRecord]
    private let defaults: UserDefaults

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        days = (defaults.data(forKey: Self.key)).flatMap { try? JSONDecoder().decode([String: DayRecord].self, from: $0) } ?? [:]
    }

    /// «2026-12-12» по местному времени.
    nonisolated static func dayKey(_ date: Date, calendar: Calendar = .current) -> String {
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", parts.year ?? 0, parts.month ?? 0, parts.day ?? 0)
    }

    func record(for date: Date = Date()) -> DayRecord { days[Self.dayKey(date)] ?? DayRecord() }

    func addPomodoro(minutes: Int, at date: Date = Date()) {
        update(date) { $0.pomodoros += 1; $0.focusMinutes += minutes }
    }

    func addDistraction(seconds: Int, at date: Date = Date()) {
        update(date) { $0.distractedSeconds += seconds }
    }

    private func update(_ date: Date, _ change: (inout DayRecord) -> Void) {
        let key = Self.dayKey(date)
        var record = days[key] ?? DayRecord()
        change(&record)
        days[key] = record
        // Хранятся последние 60 дней: ключи сортируются как даты.
        if days.count > 60 { for old in days.keys.sorted().prefix(days.count - 60) { days.removeValue(forKey: old) } }
        if let data = try? JSONEncoder().encode(days) { defaults.set(data, forKey: Self.key) }
    }
}
