import Observation
import SwiftUI

/// Что показать в острове: громкость или яркость. `level` nil: здесь она не меняется (например, звук монитора по HDMI).
struct EdgeReading: Equatable, Sendable {
    var control: EdgeControl
    var level: Float?
    var muted = false

    var percent: String { level.map { "\(Int(($0 * 100).rounded()))%" } ?? "—" }

    var symbol: String {
        switch control {
        case .volume:
            guard let level else { return "speaker.fill" }
            if muted || level <= 0 { return "speaker.slash.fill" }
            return level < 0.34 ? "speaker.wave.1.fill" : (level < 0.67 ? "speaker.wave.2.fill" : "speaker.wave.3.fill")
        case .brightness:
            return (level ?? 0) < 0.5 ? "sun.min.fill" : "sun.max.fill"
        }
    }
}

/// Уровень, который остров показывает, пока палец ведёт по краю трекпада, и ещё секунду после. Отдельно от событий
/// `AlertCenter`: те выбираются раз в секунду и отставали бы от пальца. Когда уровень уходит, событие снова на месте.
@MainActor @Observable
final class EdgeLevel {
    static let shared = EdgeLevel()
    static let linger = 1.0

    private(set) var reading: EdgeReading?
    /// Меняется только при появлении и уходе уровня: ширина острова следит за ним, а не за каждым процентом.
    private(set) var visible = false

    @ObservationIgnored private var hiding: Task<Void, Never>?

    func show(_ next: EdgeReading) {
        hiding?.cancel()
        hiding = nil
        if reading != next { reading = next }
        setVisible(true)
    }

    /// Палец поднят: уровень остаётся ещё на `after` секунд.
    func finish(after delay: Double = linger) {
        hiding?.cancel()
        hiding = Task { [weak self] in
            try? await Task.sleep(for: .seconds(delay))
            guard !Task.isCancelled else { return }
            self?.clear()
        }
    }

    func clear() {
        hiding?.cancel()
        hiding = nil
        reading = nil
        setVisible(false)
    }

    private func setVisible(_ on: Bool) {
        guard visible != on else { return }
        visible = on
        // Таблетка может быть спрятана в настройках: на время жеста остров становится шире и потом сжимается обратно.
        NotificationCenter.default.post(name: .visorWingsChanged, object: nil)
    }
}

/// Лежачая таблетка уровня: значок, полоска и процент.
struct EdgeLevelPill: View {
    let reading: EdgeReading

    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: reading.symbol).font(.system(size: 10, weight: .semibold)).frame(width: 17)
            if let level = reading.level {
                Capsule().fill(Color.white.opacity(0.18))
                    .frame(width: 54, height: 4)
                    .overlay(alignment: .leading) {
                        Capsule().fill(reading.muted ? Palette.muted : Palette.text).frame(width: 54 * CGFloat(level), height: 4)
                    }
                    .clipShape(Capsule())
                Text(reading.percent)
                    .font(.system(size: 10.5, design: .rounded).monospacedDigit())
                    .frame(width: 30, alignment: .trailing)
            } else {
                Text("не меняется").font(.system(size: 10.5, design: .rounded)).fixedSize()
            }
        }
        .foregroundStyle(reading.muted ? Palette.muted : Palette.text)
        .padding(.horizontal, 8)
        .frame(height: 24)
        .background(Color.white.opacity(0.10), in: Capsule())
        .overlay(Capsule().stroke(Palette.cardBorder))
    }
}

/// Стоячая: плитка заполняется снизу вверх.
struct EdgeLevelChip: View {
    let reading: EdgeReading

    var body: some View {
        StandingChip(text: reading.percent, progress: reading.level.map(Double.init), muted: reading.muted) {
            Image(systemName: reading.symbol).font(.system(size: 11, weight: .semibold))
        }
    }
}

/// Настройки модуля «Трекпад» под его переключателем на странице «+».
struct TrackpadModuleSettings: View {
    var prefs: IslandPrefs = .shared
    var status: TrackpadEdges.Status = TrackpadEdges.shared.status

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            if let problem = TrackpadEdges.problem(status) {
                caption(problem, color: AgentState.waiting.color)
            } else {
                caption(String(localized: "Зажмите \(prefs.edgeKey.title) и ведите пальцем вверх или вниз по краю трекпада."), color: Palette.muted)
            }
            SettingRow(title: String(localized: "Клавиша"), subtitle: prefs.edgeKey == .fn ? nil : String(localized: "левая или правая")) {
                ChoiceChips(options: EdgeKey.allCases.map { ($0, $0.title) }, selection: prefs.edgeKey) { prefs.edgeKey = $0 }.fixedSize()
            }
            SettingRow(title: String(localized: "Правый край")) {
                ChoiceChips(options: [(false, String(localized: "Громкость")), (true, String(localized: "Яркость"))], selection: prefs.edgeSwap) { prefs.edgeSwap = $0 }.fixedSize()
            }
            SettingRow(title: String(localized: "Чувствительность")) {
                ChoiceChips(options: [(0, String(localized: "Слабее")), (1, String(localized: "Обычная")), (2, String(localized: "Сильнее"))],
                            selection: prefs.edgeSensitivity) { prefs.edgeSensitivity = $0 }.fixedSize()
            }
            SettingRow(title: String(localized: "Щелчок на 0 и 100 %"), toggle: Binding(get: { prefs.edgeClick }, set: { prefs.edgeClick = $0 }))
        }
    }

    private func caption(_ text: String, color: Color) -> some View {
        Text(text)
            .font(.system(size: 11.5))
            .foregroundStyle(color)
            .fixedSize(horizontal: false, vertical: true)
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
    }
}
