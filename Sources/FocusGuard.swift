import Foundation

/// Модуль «Фокус» (выключен по умолчанию): пока идёт помидор, мягко напоминает, если открыт YouTube, TikTok или Instagram,
/// а вечером показывает итог дня. Вкладки браузера Visor видит через `SiteWatcher`.
@MainActor
final class FocusGuard {
    static let shared = FocusGuard()

    /// Сайты, о которых напоминаем.
    nonisolated static let distracting: Set<String> = ["YouTube", "TikTok", "Instagram"]
    /// Не чаще одного напоминания в 3 минуты.
    nonisolated static let reminderGap: TimeInterval = 180
    /// С какого часа показывать итог дня.
    nonisolated static let summaryHour = 21

    private var timer: Timer?
    private var lastReminder = Date.distantPast
    private var lastTick = Date()

    // MARK: Правила (проверяются в самопроверке)

    /// Помидор фокуса, а не перерыв: метка «Фокус» на любом языке интерфейса.
    nonisolated static func isFocus(label: String) -> Bool {
        let lower = label.lowercased()
        return lower.hasPrefix("фокус") || lower.hasPrefix("focus")
    }

    /// Какой сайт отвлекает сейчас: видимая вкладка из списка. nil: всё в порядке.
    nonisolated static func distraction(in tabs: [SiteTab]) -> String? {
        tabs.first { $0.active && distracting.contains($0.service) }?.service
    }

    nonisolated static func shouldRemind(now: Date, last: Date) -> Bool { now.timeIntervalSince(last) >= reminderGap }

    nonisolated static func reminderText(site: String, russian: Bool) -> String {
        russian ? "Идёт помидор · отложите \(site)" : "Focus session · set \(site) aside"
    }

    /// «1 помидор», «3 помидора», «5 помидоров».
    nonisolated static func pomodorosWord(_ count: Int, russian: Bool) -> String {
        guard russian else { return count == 1 ? "focus session" : "focus sessions" }
        let tens = count % 100, ones = count % 10
        if (11...14).contains(tens) { return "помидоров" }
        if ones == 1 { return "помидор" }
        if (2...4).contains(ones) { return "помидора" }
        return "помидоров"
    }

    nonisolated static func duration(minutes: Int, russian: Bool) -> String {
        let hours = minutes / 60, rest = minutes % 60
        if hours == 0 { return russian ? "\(rest) мин" : "\(rest) min" }
        if rest == 0 { return russian ? "\(hours) ч" : "\(hours) h" }
        return russian ? "\(hours) ч \(rest) мин" : "\(hours) h \(rest) min"
    }

    /// «Итог дня: 4 помидора, 1 ч 40 мин фокуса, 6 мин в соцсетях». nil: за день не было ни помидоров, ни отвлечений.
    nonisolated static func summaryText(_ record: DayRecord, russian: Bool) -> String? {
        guard record.pomodoros > 0 || record.distractedSeconds > 0 else { return nil }
        let social = (record.distractedSeconds + 59) / 60
        if russian {
            var text = "Итог дня: \(record.pomodoros) \(pomodorosWord(record.pomodoros, russian: true)), \(duration(minutes: record.focusMinutes, russian: true)) фокуса"
            text += social > 0 ? ", \(duration(minutes: social, russian: true)) в соцсетях" : ", без соцсетей"
            return text
        }
        var text = "Today: \(record.pomodoros) \(pomodorosWord(record.pomodoros, russian: false)), \(duration(minutes: record.focusMinutes, russian: false)) focused"
        text += social > 0 ? ", \(duration(minutes: social, russian: false)) on social media" : ", no social media"
        return text
    }

    /// Итог показывается один раз за день, начиная с 21:00.
    nonisolated static func summaryDue(now: Date, lastShownDay: String?, calendar: Calendar = .current) -> Bool {
        calendar.component(.hour, from: now) >= summaryHour && lastShownDay != DayStats.dayKey(now, calendar: calendar)
    }

    // MARK: Слежение

    func sync(enabled: Bool) {
        guard !CommandLine.arguments.contains("--snapshot") else { return }
        if enabled, timer == nil {
            SiteWatcher.shared.start() // вкладки нужны модулю, даже если вкладка «Медиа» выключена
            lastTick = Date()
            timer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { _ in
                Task { @MainActor in FocusGuard.shared.tick() }
            }
        } else if !enabled {
            timer?.invalidate()
            timer = nil
        }
    }

    private func tick() {
        let now = Date()
        let elapsed = Int(min(30, now.timeIntervalSince(lastTick)))
        lastTick = now
        let store = TimeStore.shared
        if store.isRunning, let label = store.countdown?.label, Self.isFocus(label: label),
           let site = Self.distraction(in: SiteWatcher.shared.tabs) {
            DayStats.shared.addDistraction(seconds: elapsed)
            if Self.shouldRemind(now: now, last: lastReminder) {
                lastReminder = now
                AlertCenter.shared.flash(CapsuleAlert(kind: .focus, text: Self.reminderText(site: site, russian: L10n.russian),
                                                      symbol: "timer", state: .waiting, blink: false), seconds: 6)
            }
        }
        let shownKey = "focus.summaryShown"
        if Self.summaryDue(now: now, lastShownDay: UserDefaults.standard.string(forKey: shownKey)) {
            UserDefaults.standard.set(DayStats.dayKey(now), forKey: shownKey)
            if let text = Self.summaryText(DayStats.shared.record(for: now), russian: L10n.russian) {
                AlertCenter.shared.flash(CapsuleAlert(kind: .focus, text: text, symbol: "checkmark.circle", state: .done, blink: false), seconds: 15)
            }
        }
    }
}
