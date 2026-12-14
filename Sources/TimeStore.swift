import Foundation
import Observation

enum TimeSub: String, CaseIterable, Identifiable {
    case pomodoro, timer, stopwatch, clocks

    var id: String { rawValue }

    var title: String {
        switch self {
        case .pomodoro: "Pomodoro"
        case .timer: String(localized: "Таймер")
        case .stopwatch: String(localized: "Секундомер")
        case .clocks: String(localized: "Часы")
        }
    }
}

/// Обратный отсчёт. Идёт (`endAt`), стоит на паузе (`pausedRemaining`) или закончился (`finishedAt`).
struct Countdown: Codable, Equatable, Sendable {
    var total: TimeInterval
    var label: String
    var endAt: Date?
    var pausedRemaining: TimeInterval?
    var finishedAt: Date?
    /// Откуда запущен: «pomodoro» или «timer». nil у таймеров из прежних версий и из команды `visor`.
    var kind: String?
    /// Круги: сколько прошло за каждый, по порядку.
    var laps: [TimeInterval]?
}

struct ZoneInfo: Identifiable, Hashable, Sendable {
    let id: String
    let name: String
}

enum TimeFormat {
    /// 18:42 или 1:05:00.
    static func clock(_ seconds: TimeInterval) -> String {
        let total = max(0, Int(seconds.rounded(.up)))
        let hours = total / 3600, minutes = total % 3600 / 60, secs = total % 60
        return hours > 0 ? String(format: "%d:%02d:%02d", hours, minutes, secs) : String(format: "%02d:%02d", minutes, secs)
    }

    /// Для таблетки: без ведущего нуля у минут (3:10, а не 03:10), чтобы цифры не спорили с местом.
    static func short(_ seconds: TimeInterval) -> String {
        let text = clock(seconds)
        return text.count == 5 && text.hasPrefix("0") ? String(text.dropFirst()) : text
    }

    /// 01:23.4 для секундомера.
    static func stopwatch(_ seconds: TimeInterval) -> String {
        let tenths = Int(seconds * 10) % 10
        let whole = Int(seconds)
        return String(format: "%02d:%02d.%d", whole / 60, whole % 60, tenths)
    }
}

/// Таймер, Pomodoro, секундомер и мировые часы. Таймер переживает перезапуск приложения.
@MainActor @Observable
final class TimeStore {
    static let shared = TimeStore(defaults: .standard)

    var sub: TimeSub = .pomodoro
    private(set) var countdown: Countdown?
    private(set) var swAccumulated: TimeInterval = 0
    private(set) var swStartedAt: Date?
    private(set) var laps: [TimeInterval] = []
    private(set) var zones: [String]

    /// Через подмену часов тесты проверяют время без ожидания.
    @ObservationIgnored var clock: () -> Date = { Date() }
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private var endTask: Task<Void, Never>?
    /// Время вышло: остров раскрывается с кнопкой «Выключить». Задаёт IslandController.
    @ObservationIgnored var onFinish: (() -> Void)?
    @ObservationIgnored private var clearTask: Task<Void, Never>?

    /// Закончившийся таймер остаётся на виду две минуты, как «готово» у агента.
    static let finishedLifetime: TimeInterval = 120
    /// За столько секунд до конца кольцо становится янтарным: последние 5% времени,
    /// у таймеров от часа — последние 1,5%.
    nonisolated static func warnBefore(total: TimeInterval) -> TimeInterval {
        total * (total >= 3600 ? 0.015 : 0.05)
    }

    static let catalog: [ZoneInfo] = [
        ZoneInfo(id: "Asia/Almaty", name: String(localized: "Алматы")), ZoneInfo(id: "Europe/Moscow", name: String(localized: "Москва")),
        ZoneInfo(id: "Europe/London", name: String(localized: "Лондон")), ZoneInfo(id: "Europe/Paris", name: String(localized: "Париж")),
        ZoneInfo(id: "Europe/Istanbul", name: String(localized: "Стамбул")), ZoneInfo(id: "Asia/Dubai", name: String(localized: "Дубай")),
        ZoneInfo(id: "Asia/Shanghai", name: String(localized: "Пекин")), ZoneInfo(id: "Asia/Tokyo", name: String(localized: "Токио")),
        ZoneInfo(id: "Asia/Seoul", name: String(localized: "Сеул")), ZoneInfo(id: "Australia/Sydney", name: String(localized: "Сидней")),
        ZoneInfo(id: "America/New_York", name: String(localized: "Нью-Йорк")), ZoneInfo(id: "America/Los_Angeles", name: String(localized: "Лос-Анджелес")),
    ]

    private enum Key {
        static let countdown = "time.countdown"
        static let zones = "time.zones"
    }

    init(defaults: UserDefaults, clock: @escaping () -> Date = { Date() }) {
        self.defaults = defaults
        self.clock = clock
        zones = defaults.stringArray(forKey: Key.zones) ?? ["Asia/Almaty", "Europe/London", "America/New_York", "Asia/Tokyo"]
        restore()
    }

    // MARK: Обратный отсчёт

    var isRunning: Bool { countdown?.endAt != nil }
    var isPaused: Bool { countdown?.pausedRemaining != nil }
    var isFinished: Bool { countdown?.finishedAt != nil }

    func remaining(at date: Date) -> TimeInterval {
        guard let countdown else { return 0 }
        if countdown.finishedAt != nil { return 0 }
        if let end = countdown.endAt { return max(0, end.timeIntervalSince(date)) }
        return countdown.pausedRemaining ?? countdown.total
    }

    func start(seconds: TimeInterval, label: String, kind: TimeSub? = nil) {
        guard seconds > 0 else { return }
        SoundEngine.shared.stopAlarm()
        clearTask?.cancel()
        countdown = Countdown(total: seconds, label: label, endAt: clock().addingTimeInterval(seconds), kind: kind?.rawValue)
        schedule()
        saveCountdown()
    }

    /// «Повторить»: тот же таймер с начала.
    func again() {
        guard let current = countdown else { return }
        start(seconds: current.total, label: current.label, kind: current.kind.flatMap(TimeSub.init(rawValue:)))
    }

    /// Круг: сколько прошло с прошлого круга (или со старта). Таймер идёт дальше.
    func lap() {
        guard var current = countdown, current.finishedAt == nil else { return }
        let passed = current.total - remaining(at: clock())
        let done = (current.laps ?? []).reduce(0, +)
        guard passed - done >= 0.5 else { return }
        current.laps = (current.laps ?? []) + [passed - done]
        countdown = current
        saveCountdown()
    }

    /// Подвкладка, где живёт этот таймер: по тому, откуда запущен, а у прежних по названию.
    nonisolated static func sub(for countdown: Countdown) -> TimeSub {
        if let kind = countdown.kind.flatMap(TimeSub.init(rawValue:)), kind == .timer || kind == .pomodoro { return kind }
        return countdown.label == String(localized: "Таймер") ? .timer : .pomodoro
    }

    func pause() {
        guard var current = countdown, current.endAt != nil else { return }
        current.pausedRemaining = remaining(at: clock())
        current.endAt = nil
        countdown = current
        endTask?.cancel()
        saveCountdown()
    }

    func resume() {
        guard var current = countdown, let left = current.pausedRemaining else { return }
        current.endAt = clock().addingTimeInterval(left)
        current.pausedRemaining = nil
        countdown = current
        schedule()
        saveCountdown()
    }

    func reset() {
        SoundEngine.shared.stopAlarm()
        endTask?.cancel()
        clearTask?.cancel()
        countdown = nil
        saveCountdown()
    }

    private func schedule() {
        endTask?.cancel()
        guard let end = countdown?.endAt else { return }
        let delay = max(0, end.timeIntervalSince(clock()))
        endTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(delay))
            guard !Task.isCancelled else { return }
            self?.finish()
        }
    }

    private func finish() {
        guard var current = countdown, current.endAt != nil else { return }
        let moment = clock()
        current.endAt = nil
        current.finishedAt = moment
        countdown = current
        saveCountdown()
        // Помидор фокуса засчитывается в итоги дня (вечерний итог и недельная карточка).
        if DayStats.isFocusLabel(current.label) { DayStats.shared.addPomodoro(minutes: Int((current.total / 60).rounded())) }
        // Сигнал звенит по кругу и громче, пока его не выключат: «Время вышло» не исчезает само.
        SoundEngine.shared.startAlarm(.timer)
        clearTask?.cancel()
        onFinish?()
    }

    // MARK: Секундомер

    func swElapsed(at date: Date) -> TimeInterval {
        swAccumulated + (swStartedAt.map { date.timeIntervalSince($0) } ?? 0)
    }

    var swRunning: Bool { swStartedAt != nil }

    func swToggle() {
        if let started = swStartedAt {
            swAccumulated += clock().timeIntervalSince(started)
            swStartedAt = nil
        } else {
            swStartedAt = clock()
        }
    }

    func swLap() {
        guard swRunning else { return }
        laps.insert(swElapsed(at: clock()), at: 0)
    }

    func swReset() {
        swAccumulated = 0
        swStartedAt = nil
        laps = []
    }

    // MARK: Часы

    func addZone(_ id: String) {
        guard !zones.contains(id), TimeZone(identifier: id) != nil else { return }
        zones.append(id)
        defaults.set(zones, forKey: Key.zones)
    }

    func removeZone(_ id: String) {
        zones.removeAll { $0 == id }
        defaults.set(zones, forKey: Key.zones)
    }

    static func name(of zone: String) -> String {
        catalog.first { $0.id == zone }?.name ?? zone.split(separator: "/").last.map { $0.replacingOccurrences(of: "_", with: " ") } ?? zone
    }

    // MARK: Хранение

    private func saveCountdown() {
        guard let countdown else {
            defaults.removeObject(forKey: Key.countdown)
            return
        }
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        if let data = try? encoder.encode(countdown) { defaults.set(data, forKey: Key.countdown) }
    }

    /// После перезапуска идущий таймер продолжается. Тот, что закончился, пока приложение было закрыто, молча убирается.
    private func restore() {
        guard let data = defaults.data(forKey: Key.countdown) else { return }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        guard let saved = try? decoder.decode(Countdown.self, from: data) else { return }
        let now = clock()
        if let end = saved.endAt {
            guard end > now else { defaults.removeObject(forKey: Key.countdown); return }
            countdown = saved
            schedule()
        } else if let finished = saved.finishedAt {
            guard now.timeIntervalSince(finished) < Self.finishedLifetime else { defaults.removeObject(forKey: Key.countdown); return }
            countdown = saved
        } else {
            countdown = saved
        }
    }
}

/// Набор времени с клавиатуры на круге таймера. Нажали на минуты или секунды — цифры идут в это поле, две цифры минут
/// сами переводят к секундам. Нажали на круг — время набирается целиком, цифры въезжают справа (1-3-0 — это 1:30,
/// лишние секунды переходят в минуты: 0-9-0 — тоже 1:30). Та же логика, что DialInput в Windows-версии.
struct DialInput: Equatable {
    enum Field: Equatable { case minutes, seconds, whole }

    private(set) var mode: Field?
    private var buffer = ""

    /// Наибольшее время на круге: 99:59.
    static let max = 99 * 60 + 59

    mutating func begin(_ field: Field) {
        mode = field
        buffer = ""
    }

    mutating func end() { mode = nil }

    /// Перейти к другому полю (стрелки, Tab).
    mutating func switchTo(_ field: Field) {
        if mode == .minutes || mode == .seconds { begin(field) }
    }

    mutating func type(_ digit: Character, seconds: Int) -> Int {
        guard let mode, let n = digit.wholeNumberValue, (0...9).contains(n) else { return seconds }
        let m = seconds / 60, s = seconds % 60
        if mode == .whole {
            buffer = String((buffer + String(digit)).drop { $0 == "0" }.suffix(4))
            return whole()
        }
        buffer = String((buffer + String(digit)).suffix(2))
        let value = Int(buffer) ?? 0
        let result = mode == .minutes ? Swift.min(99, value) * 60 + s : m * 60 + Swift.min(59, value)
        if mode == .minutes, buffer.count == 2 { begin(.seconds) }
        return result
    }

    mutating func back(seconds: Int) -> Int {
        guard let mode else { return seconds }
        if !buffer.isEmpty { buffer.removeLast() }
        if mode == .whole { return whole() }
        let m = seconds / 60, s = seconds % 60, n = Int(buffer) ?? 0
        return mode == .minutes ? n * 60 + s : m * 60 + n
    }

    private func whole() -> Int {
        let digits = String(repeating: "0", count: Swift.max(0, 4 - buffer.count)) + buffer
        return Swift.min(Self.max, (Int(digits.prefix(2)) ?? 0) * 60 + (Int(digits.suffix(2)) ?? 0))
    }

    /// Шаг барабана: минуты 0…99 и секунды 0…59 крутятся по кругу, вторая часть не меняется.
    static func roll(_ seconds: Int, minutes: Bool, by delta: Int) -> Int {
        let m = seconds / 60, s = seconds % 60
        return minutes ? ((m + delta) % 100 + 100) % 100 * 60 + s : m * 60 + ((s + delta) % 60 + 60) % 60
    }
}
