import AppKit
import SwiftUI

/// Недельная карточка для соцсетей: картинка 1080×1350 с итогами 7 дней — сколько работали агенты, сколько помидоров,
/// сколько песен и кого слушали чаще всех. Время агентов и помидоры Visor копит в итогах дня с версии с этой карточкой,
/// песни берутся из истории прослушивания.
struct WeekSummary: Equatable, Sendable {
    var start: Date
    var end: Date
    var agentSeconds: Int
    var pomodoros: Int
    var focusMinutes: Int
    var songs: Int
    var topArtist: String?
}

enum WeeklyCards {
    /// Итоги 7 дней по записям дней и истории песен.
    nonisolated static func summary(days: [DayRecord], songs: [(artist: String, date: Date)], end: Date, calendar: Calendar = .current) -> WeekSummary {
        let start = calendar.date(byAdding: .day, value: -6, to: calendar.startOfDay(for: end)) ?? end
        let recent = songs.filter { $0.date >= start && $0.date <= end }
        let artists = Dictionary(grouping: recent.map(\.artist).filter { !$0.isEmpty }, by: { $0 }).mapValues(\.count)
        let top = artists.max { ($0.value, $1.key) < ($1.value, $0.key) }?.key
        return WeekSummary(start: start, end: end, agentSeconds: days.reduce(0) { $0 + $1.agentSeconds },
                           pomodoros: days.reduce(0) { $0 + $1.pomodoros }, focusMinutes: days.reduce(0) { $0 + $1.focusMinutes },
                           songs: recent.count, topArtist: top)
    }

    /// Русское склонение по числу: 1 песня, 3 песни, 5 песен.
    nonisolated static func word(_ count: Int, _ one: String, _ few: String, _ many: String) -> String {
        let tens = count % 100, ones = count % 10
        if (11...14).contains(tens) { return many }
        if ones == 1 { return one }
        if (2...4).contains(ones) { return few }
        return many
    }

    /// Подписи под цифрами на двух языках.
    nonisolated static func pomodoroCaption(_ week: WeekSummary, russian: Bool) -> String {
        russian ? "\(word(week.pomodoros, "помидор", "помидора", "помидоров")) · \(hours(week.focusMinutes * 60, russian: true)) фокуса"
            : "\(week.pomodoros == 1 ? "focus session" : "focus sessions") · \(hours(week.focusMinutes * 60, russian: false)) focused"
    }

    nonisolated static func songsCaption(_ week: WeekSummary, russian: Bool) -> String {
        russian ? word(week.songs, "песня", "песни", "песен") + (week.topArtist.map { " · чаще всех \($0)" } ?? "")
            : (week.songs == 1 ? "song" : "songs") + (week.topArtist.map { " · most played \($0)" } ?? "")
    }

    /// «12 ч 30 мин» / «12 h 30 min».
    nonisolated static func hours(_ seconds: Int, russian: Bool) -> String {
        let minutes = seconds / 60, h = minutes / 60, m = minutes % 60
        if h == 0 { return russian ? "\(m) мин" : "\(m) min" }
        return m == 0 ? (russian ? "\(h) ч" : "\(h) h") : (russian ? "\(h) ч \(m) мин" : "\(h) h \(m) min")
    }

    /// «6–12 декабря» / «Dec 6–12»; через границу месяца «29 ноября – 5 декабря».
    nonisolated static func range(_ start: Date, _ end: Date, russian: Bool, calendar: Calendar = .current) -> String {
        let format = DateFormatter()
        format.calendar = calendar
        format.timeZone = calendar.timeZone
        format.locale = Locale(identifier: russian ? "ru_RU" : "en_US")
        let sameMonth = calendar.component(.month, from: start) == calendar.component(.month, from: end)
        if russian {
            format.dateFormat = "d MMMM"
            if sameMonth { return "\(calendar.component(.day, from: start))–\(format.string(from: end))" }
            return "\(format.string(from: start)) – \(format.string(from: end))"
        }
        format.dateFormat = "MMM d"
        if sameMonth { return "\(format.string(from: start))–\(calendar.component(.day, from: end))" }
        return "\(format.string(from: start)) – \(format.string(from: end))"
    }

    /// Песни из истории прослушивания: исполнитель и когда звучала.
    @MainActor static func currentSummary(now: Date = Date()) -> WeekSummary {
        summary(days: DayStats.shared.records(lastDays: 7, until: now),
                songs: ListeningHistory.shared.entries.map { ($0.artist, $0.date) }, end: now)
    }

    /// Сохраняет картинку в «Изображения/Visor» и показывает её в Finder. nil: отрисовать не получилось.
    @MainActor @discardableResult
    static func export(_ week: WeekSummary, russian: Bool = L10n.russian) -> URL? {
        let renderer = ImageRenderer(content: WeeklyCardView(week: week, russian: russian).frame(width: 1080, height: 1350))
        renderer.scale = 1
        guard let image = renderer.cgImage,
              let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]) else { return nil }
        let folder = FileManager.default.urls(for: .picturesDirectory, in: .userDomainMask)[0].appendingPathComponent("Visor", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let url = folder.appendingPathComponent("Visor \(DayStats.dayKey(week.end)).png")
        guard (try? png.write(to: url)) != nil else { return nil }
        NSWorkspace.shared.activateFileViewerSelecting([url])
        return url
    }
}

/// Сама картинка. Строгая и тёмная, как остров: крупные цифры, подписи мелко, без теней.
struct WeeklyCardView: View {
    let week: WeekSummary
    let russian: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(russian ? "Неделя в Visor" : "My week in Visor").font(.system(size: 64, weight: .bold))
            Text(WeeklyCards.range(week.start, week.end, russian: russian)).font(.system(size: 34)).foregroundStyle(.white.opacity(0.6)).padding(.top, 10)
            Spacer(minLength: 60)
            VStack(alignment: .leading, spacing: 56) {
                stat(WeeklyCards.hours(week.agentSeconds, russian: russian), russian ? "агенты работали за меня" : "agents worked for me")
                stat("\(week.pomodoros)", WeeklyCards.pomodoroCaption(week, russian: russian))
                stat("\(week.songs)", WeeklyCards.songsCaption(week, russian: russian))
            }
            Spacer(minLength: 60)
            Text("Visor").font(.system(size: 30, weight: .semibold)).foregroundStyle(.white.opacity(0.5))
        }
        .foregroundStyle(.white)
        .padding(90)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(Color(red: 0.07, green: 0.07, blue: 0.08))
    }

    private func stat(_ value: String, _ caption: String) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(value).font(.system(size: 120, weight: .bold, design: .rounded).monospacedDigit()).lineLimit(1).minimumScaleFactor(0.5)
            Text(caption).font(.system(size: 36)).foregroundStyle(.white.opacity(0.7)).lineLimit(2)
        }
    }
}

/// Строка в «Настройки → Основные»: сделать картинку недели.
struct WeeklyCardRow: View {
    @State private var saved: URL?

    var body: some View {
        SettingRow(title: String(localized: "Карточка недели"),
                   subtitle: saved == nil ? String(localized: "картинка с итогами 7 дней для соцсетей") : String(localized: "сохранена в «Изображения/Visor»")) {
            Button(String(localized: "Сделать картинку")) { saved = WeeklyCards.export(WeeklyCards.currentSummary()) }
                .buttonStyle(VisorButtonStyle())
                .hint(String(localized: "Карточка недели"), String(localized: "Часы работы агентов, помидоры и песни за 7 дней. Картинка 1080×1350 откроется в Finder."))
        }
    }
}
