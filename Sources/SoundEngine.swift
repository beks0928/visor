import AppKit
import AVFoundation
import Observation

enum SoundEvent: String, CaseIterable, Identifiable {
    case finish, approval, error, timer

    var id: String { rawValue }

    var title: String {
        switch self {
        case .finish: String(localized: "Агент закончил работу")
        case .approval: String(localized: "Агенту нужен ответ")
        case .error: String(localized: "Ошибка")
        case .timer: String(localized: "Таймер закончился")
        }
    }

    var kindName: String {
        switch self {
        case .finish: String(localized: "Колокольчик")
        case .approval: String(localized: "Два тона")
        case .error: String(localized: "Низкий")
        case .timer: String(localized: "Арфа")
        }
    }
}

/// Звуки событий. Свои звуки синтезируются в коде, файлов в приложении нет.
/// Файл с именем события (finish.wav, approval.mp3, error.m4a) в папке Sounds заменяет встроенный звук.
@MainActor @Observable
final class SoundEngine {
    static let shared = SoundEngine()

    /// Кнопка звука в шапке острова. Выключает и звенящий сигнал часов.
    var isMuted = false { didSet { if isMuted { stopAlarm() } } }
    /// Сигнал часов звенит и ждёт, пока его выключат.
    private(set) var alarmRinging = false
    @ObservationIgnored private var alarmTask: Task<Void, Never>?
    @ObservationIgnored private var alarmPlayer: AVAudioPlayer?
    private(set) var volume: Double
    private(set) var quietHoursEnabled: Bool
    private(set) var quietStart: Int
    private(set) var quietEnd: Int
    private(set) var skipWhenTerminalFocused: Bool
    /// Отклик трекпада, когда агент просит разрешение. По умолчанию выключен.
    private(set) var hapticOnPermission: Bool

    @ObservationIgnored private let defaults = UserDefaults.standard
    @ObservationIgnored private var live: [AVAudioPlayer] = []

    private enum Key {
        static let volume = "sound.volume"
        static let quiet = "sound.quiet.enabled"
        static let quietStart = "sound.quiet.start"
        static let quietEnd = "sound.quiet.end"
        static let skipFocused = "sound.skipTerminalFocused"
        static let haptic = "sound.hapticOnPermission"
    }

    /// Окна, в которых вы и так смотрите на агента.
    private static let focusedApps: Set<String> = [
        "com.apple.Terminal", "com.googlecode.iterm2", "dev.warp.Warp-Stable", "com.mitchellh.ghostty",
        "net.kovidgoyal.kitty", "com.github.wez.wezterm", "org.alacritty",
    ]

    private init() {
        let d = UserDefaults.standard
        volume = d.object(forKey: Key.volume) as? Double ?? 0.6
        quietHoursEnabled = d.bool(forKey: Key.quiet)
        quietStart = d.object(forKey: Key.quietStart) as? Int ?? 8 * 60
        quietEnd = d.object(forKey: Key.quietEnd) as? Int ?? 15 * 60
        skipWhenTerminalFocused = d.bool(forKey: Key.skipFocused)
        hapticOnPermission = d.bool(forKey: Key.haptic)
    }

    func setVolume(_ value: Double) { volume = value; defaults.set(value, forKey: Key.volume) }
    func setQuietHours(_ on: Bool) { quietHoursEnabled = on; defaults.set(on, forKey: Key.quiet) }
    func setQuietStart(_ minutes: Int) { quietStart = minutes; defaults.set(minutes, forKey: Key.quietStart) }
    func setQuietEnd(_ minutes: Int) { quietEnd = minutes; defaults.set(minutes, forKey: Key.quietEnd) }
    func setSkipWhenTerminalFocused(_ on: Bool) { skipWhenTerminalFocused = on; defaults.set(on, forKey: Key.skipFocused) }
    func setHapticOnPermission(_ on: Bool) {
        hapticOnPermission = on
        defaults.set(on, forKey: Key.haptic)
        if on { permissionHaptic() } // включили: сразу понятно, как это ощущается
    }

    /// Когда давать отклик трекпада: настройка включена и сейчас не тихие часы. Кнопка «без звука» на него не действует.
    nonisolated static func shouldTap(enabled: Bool, quietHours: Bool, quietNow: Bool) -> Bool {
        enabled && !(quietHours && quietNow)
    }

    /// Короткий щелчок трекпада: агент просит разрешение. Ощущается, только если палец лежит на трекпаде Force Touch.
    func permissionHaptic() {
        guard Self.shouldTap(enabled: hapticOnPermission, quietHours: quietHoursEnabled, quietNow: isQuietNow()) else { return }
        NSHapticFeedbackManager.defaultPerformer.perform(.generic, performanceTime: .now)
    }

    // MARK: Воспроизведение

    /// `preview` это кнопка «Проверить»: играет всегда, кроме выключенного звука.
    func play(_ event: SoundEvent, preview: Bool = false) {
        guard !isMuted else { return }
        if !preview {
            if quietHoursEnabled, isQuietNow() { return }
            if skipWhenTerminalFocused, let id = NSWorkspace.shared.frontmostApplication?.bundleIdentifier,
               Self.focusedApps.contains(id) { return }
        }
        guard let player = makePlayer(for: event) else { return }
        player.volume = Float(volume)
        player.play()
        live.append(player)
        let keepFor = player.duration + 0.5
        Task { [weak self, weak player] in
            try? await Task.sleep(for: .seconds(keepFor))
            guard let self, let player else { return }
            self.live.removeAll { $0 === player }
        }
    }

    /// Сколько секунд громкость сигнала растёт до максимума.
    nonisolated static let alarmRamp: TimeInterval = 40

    /// Громкость сигнала через `elapsed` секунд: от 60 % громкости из настроек до полной, плавно.
    nonisolated static func alarmLevel(elapsed: TimeInterval, volume: Double) -> Float {
        let base = min(1, max(0.05, volume * 0.6))
        return Float(min(1, base + (1 - base) * max(0, elapsed) / alarmRamp))
    }

    /// Сигнал часов: звучит по кругу с паузой 0,6 с и становится громче, пока его не выключат (`stopAlarm`).
    /// Тихие часы на него не действуют: таймер вы ставили сами. Кнопка «без звука» его выключает.
    func startAlarm(_ event: SoundEvent) {
        stopAlarm()
        guard !isMuted else { return }
        alarmRinging = true
        let started = Date()
        alarmTask = Task { [weak self] in
            while !Task.isCancelled, let self, let player = self.makePlayer(for: event) {
                self.alarmPlayer = player
                player.volume = Self.alarmLevel(elapsed: Date().timeIntervalSince(started), volume: self.volume)
                player.play()
                while !Task.isCancelled, player.isPlaying {
                    try? await Task.sleep(for: .milliseconds(200))
                    player.volume = Self.alarmLevel(elapsed: Date().timeIntervalSince(started), volume: self.volume)
                }
                try? await Task.sleep(for: .milliseconds(600))
            }
        }
    }

    func stopAlarm() {
        alarmTask?.cancel()
        alarmTask = nil
        alarmPlayer?.stop()
        alarmPlayer = nil
        if alarmRinging { alarmRinging = false }
    }

    private func isQuietNow() -> Bool {
        let parts = Calendar.current.dateComponents([.hour, .minute], from: Date())
        let now = (parts.hour ?? 0) * 60 + (parts.minute ?? 0)
        if quietStart <= quietEnd { return now >= quietStart && now < quietEnd }
        return now >= quietStart || now < quietEnd // интервал через полночь
    }

    private func makePlayer(for event: SoundEvent) -> AVAudioPlayer? {
        for ext in ["wav", "aiff", "caf", "m4a", "mp3"] {
            let url = VisorPaths.soundsDir.appendingPathComponent(event.rawValue).appendingPathExtension(ext)
            if FileManager.default.isReadableFile(atPath: url.path), let player = try? AVAudioPlayer(contentsOf: url) {
                return player
            }
        }
        return try? AVAudioPlayer(data: Self.synthesize(event))
    }

    func revealCustomFolder() {
        try? FileManager.default.createDirectory(at: VisorPaths.soundsDir, withIntermediateDirectories: true)
        NSWorkspace.shared.activateFileViewerSelecting([VisorPaths.soundsDir])
    }

    // MARK: Синтез

    private struct Note {
        let frequency: Double
        let duration: Double
        let start: Double
    }

    nonisolated static func synthesize(_ event: SoundEvent) -> Data {
        switch event {
        case .finish: // восходящий колокольчик
            return wav(notes: [Note(frequency: 659.25, duration: 0.5, start: 0),
                               Note(frequency: 880.0, duration: 0.5, start: 0.13),
                               Note(frequency: 1108.7, duration: 0.9, start: 0.26)], triangle: false)
        case .approval: // два одинаковых тона
            return wav(notes: [Note(frequency: 783.99, duration: 0.3, start: 0),
                               Note(frequency: 783.99, duration: 0.4, start: 0.18)], triangle: false)
        case .timer: // арфа: ре-фа♯-ля-ре щипками, последняя нота звенит дольше
            return harp()
        case .error: // нисходящий низкий
            return wav(notes: [Note(frequency: 246.94, duration: 0.4, start: 0),
                               Note(frequency: 185.0, duration: 0.7, start: 0.22)], triangle: true)
        }
    }

    private nonisolated static func wav(notes: [Note], triangle: Bool) -> Data {
        let rate = 44100.0
        let total = (notes.map { $0.start + $0.duration }.max() ?? 0.5) + 0.05
        var samples = [Double](repeating: 0, count: Int(total * rate))
        for note in notes {
            let begin = Int(note.start * rate)
            let count = Int(note.duration * rate)
            for i in 0..<count where begin + i < samples.count {
                let t = Double(i) / rate
                let attack = min(1, t / 0.008)
                let decay = exp(-t * 5.5 / note.duration)
                let phase = 2 * Double.pi * note.frequency * t
                let tone: Double
                if triangle {
                    tone = (2 / Double.pi) * asin(sin(phase))
                } else {
                    tone = sin(phase) + 0.3 * sin(2 * phase) + 0.08 * sin(3 * phase)
                }
                samples[begin + i] += tone * attack * decay
            }
        }
        let peak = max(samples.map { abs($0) }.max() ?? 1, 0.0001)
        return encode(samples.map { $0 / peak * 0.8 }, rate: rate)
    }

    /// Звук таймера «Арфа»: четыре щипка струны (алгоритм Карплуса–Стронга). Громкость выровнена не по пику,
    /// а по самым громким 300 мс (−10 дБ): короткие писки прежнего звука при том же пике казались тихими.
    nonisolated static func harp() -> Data {
        let rate = 44100.0
        let notes: [(frequency: Double, start: Double, duration: Double)] =
            [(587.33, 0, 1.6), (739.99, 0.11, 1.6), (880.0, 0.22, 1.6), (1174.66, 0.33, 2.0)]
        var samples = [Double](repeating: 0, count: Int(2.3 * rate))
        for (index, note) in notes.enumerated() {
            let period = Int(rate / note.frequency)
            // Начальный шум струны: свой для каждой ноты, но одинаковый от запуска к запуску.
            var seed = UInt64(index + 1) &* 0x9E3779B97F4A7C15
            var buffer = (0..<period).map { _ -> Double in
                seed = seed &* 6364136223846793005 &+ 1442695040888963407
                return Double(seed >> 11) / Double(1 << 53) * 2 - 1
            }
            let begin = Int(note.start * rate)
            for i in 0..<Int(note.duration * rate) where begin + i < samples.count {
                let j = i % period
                let attack = min(1, Double(i) / rate / 0.002)
                samples[begin + i] += buffer[j] * attack
                buffer[j] = 0.996 * 0.5 * (buffer[j] + buffer[(j + 1) % period])
            }
        }
        let mean = samples.reduce(0, +) / Double(samples.count)
        samples = samples.map { $0 - mean }
        let tail = Int(0.08 * rate)
        for i in 0..<tail { samples[samples.count - tail + i] *= 1 - Double(i) / Double(tail) }
        // Громкость по самому громкому окну 300 мс и мягкое скругление пиков (tanh) не выше −1 дБ.
        let window = Int(0.3 * rate), target = pow(10, -10.0 / 20), ceiling = pow(10, -1.0 / 20)
        func loudest(_ x: [Double]) -> Double {
            stride(from: 0, to: x.count - window, by: window / 4).map { start in
                (x[start..<start + window].reduce(0) { $0 + $1 * $1 } / Double(window)).squareRoot()
            }.max() ?? 1
        }
        for _ in 0..<4 {
            let gain = target / max(loudest(samples), 0.0001)
            samples = samples.map { ceiling * tanh($0 * gain / ceiling) }
        }
        return encode(samples, rate: rate)
    }

    /// 16-битный моно WAV из отсчётов в диапазоне −1…1.
    private nonisolated static func encode(_ samples: [Double], rate: Double) -> Data {
        var pcm = Data()
        for sample in samples {
            let value = Int16(max(-1, min(1, sample)) * Double(Int16.max))
            withUnsafeBytes(of: value.littleEndian) { pcm.append(contentsOf: $0) }
        }

        var header = Data()
        func put32(_ v: UInt32) { withUnsafeBytes(of: v.littleEndian) { header.append(contentsOf: $0) } }
        func put16(_ v: UInt16) { withUnsafeBytes(of: v.littleEndian) { header.append(contentsOf: $0) } }
        header.append(contentsOf: Array("RIFF".utf8)); put32(UInt32(36 + pcm.count))
        header.append(contentsOf: Array("WAVEfmt ".utf8)); put32(16); put16(1); put16(1)
        put32(UInt32(rate)); put32(UInt32(rate) * 2); put16(2); put16(16)
        header.append(contentsOf: Array("data".utf8)); put32(UInt32(pcm.count))
        return header + pcm
    }
}
