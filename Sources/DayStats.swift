import Foundation

/// Итоги дня: помидоры, минуты фокуса, время на YouTube, TikTok и Instagram во время помидора и время работы агентов.
/// Хранятся в настройках Visor последние 60 дней; из них собираются вечерний итог и недельная карточка.
struct DayRecord: Codable, Equatable, Sendable {
    var pomodoros = 0
    var focusMinutes = 0
    var distractedSeconds = 0
    var agentSeconds = 0

    init(pomodoros: Int = 0, focusMinutes: Int = 0, distractedSeconds: Int = 0, agentSeconds: Int = 0) {
        self.pomodoros = pomodoros
        self.focusMinutes = focusMinutes
        self.distractedSeconds = distractedSeconds
        self.agentSeconds = agentSeconds
    }

    /// Поля, которых нет в старой записи, считаются нулём.
    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        pomodoros = try values.decodeIfPresent(Int.self, forKey: .pomodoros) ?? 0
        focusMinutes = try values.decodeIfPresent(Int.self, forKey: .focusMinutes) ?? 0
        distractedSeconds = try values.decodeIfPresent(Int.self, forKey: .distractedSeconds) ?? 0
        agentSeconds = try values.decodeIfPresent(Int.self, forKey: .agentSeconds) ?? 0
    }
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

    /// Помидор фокуса, а не перерыв: метка «Фокус» на любом языке интерфейса.
    nonisolated static func isFocusLabel(_ label: String) -> Bool {
        let lower = label.lowercased()
        return lower.hasPrefix("фокус") || lower.hasPrefix("focus")
    }

    func record(for date: Date = Date()) -> DayRecord { days[Self.dayKey(date)] ?? DayRecord() }

    /// Итоги последних `count` дней, считая сегодняшний.
    func records(lastDays count: Int, until date: Date = Date(), calendar: Calendar = .current) -> [DayRecord] {
        (0..<count).compactMap { calendar.date(byAdding: .day, value: -$0, to: date) }.map { days[Self.dayKey($0, calendar: calendar)] ?? DayRecord() }
    }

    func addAgentWork(seconds: Int, at date: Date = Date()) {
        guard seconds > 0 else { return }
        update(date) { $0.agentSeconds += seconds }
    }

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
