import CoreAudio
import Foundation
import Observation

struct LyricLine: Equatable, Sendable {
    /// Секунды от начала трека; nil у текста без разметки по времени.
    let time: Double?
    let text: String
    /// Когда звучит каждое слово (Karaoke.pieces); пусто, если в каталоге есть только время строк.
    var words: [Double] = []
}

enum LyricsState: Equatable {
    case idle, loading, found, missing, failed
}

/// Разбор LRC и выбор текущей строки. Чистые функции, проверяются в --snapshot.
enum LRC {
    /// «[01:23.45] текст» (можно несколько меток на строку). Служебные строки вроде «[ar:…]» пропускаются.
    static func parse(_ text: String) -> [LyricLine] {
        var out: [LyricLine] = []
        for raw in text.split(whereSeparator: \.isNewline) {
            var rest = Substring(raw)
            var times: [Double] = []
            while rest.hasPrefix("["), let close = rest.firstIndex(of: "]") {
                let tag = rest[rest.index(after: rest.startIndex)..<close]
                let parts = tag.split(separator: ":", maxSplits: 1)
                if parts.count == 2, let minutes = Double(parts[0]), let seconds = Double(parts[1]) { times.append(minutes * 60 + seconds) }
                rest = rest[rest.index(after: close)...]
            }
            guard !times.isEmpty else { continue }
            let line = rest.trimmingCharacters(in: .whitespaces)
            for time in times { out.append(LyricLine(time: time, text: line)) }
        }
        return out.sorted { ($0.time ?? 0) < ($1.time ?? 0) }
    }

    static func plain(_ text: String) -> [LyricLine] {
        text.split(omittingEmptySubsequences: false, whereSeparator: \.isNewline).map { LyricLine(time: nil, text: String($0)) }
    }

    /// На сколько раньше строка загорается: ровно на полшага обновления экрана (0,1 с), чтобы в среднем она
    /// загоралась вовремя. Прежние 0,15 с вместе с задержкой наушников давали заметное опережение.
    static let lead: Double = 0.05

    /// Индекс строки, которая звучит в момент `position`; nil, пока первая ещё не началась или текст без времени.
    static func activeIndex(_ lines: [LyricLine], at position: Double) -> Int? {
        var found: Int?
        for (index, line) in lines.enumerated() {
            guard let time = line.time else { return nil }
            if time <= position + lead { found = index } else { break }
        }
        return found
    }
}

/// Когда загорается строка. Плеер сообщает, где он в песне, а слышно это позже: в Bluetooth-наушниках звук идёт
/// ещё около 0,2 с, и строки спешили. Плюс своя поправка для песни, у которой разметка в каталоге сдвинута.
@MainActor @Observable
final class LyricsSync {
    static let shared = LyricsSync()

    /// Задержка звука в Bluetooth-наушниках. macOS её не сообщает (у AirPods говорит 0,03 с), поэтому берётся типичная.
    nonisolated static let bluetoothDelay: Double = 0.2
    /// Шаг и предел ручной поправки.
    nonisolated static let step: Double = 0.25
    nonisolated static let limit: Double = 5
    nonisolated static let key = "lyrics.offsets"
    /// Сколько песен помнится: самые старые поправки забываются.
    nonisolated static let remembered = 300

    /// Звук идёт в Bluetooth-наушники или колонку.
    private(set) var bluetooth = false
    /// Поправка по песне (`trackKey`), секунды: больше нуля — строки позже.
    private(set) var offsets: [String: Double]
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private var listening = false

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        offsets = defaults.dictionary(forKey: Self.key) as? [String: Double] ?? [:]
    }

    /// Что слышно сейчас: позиция плеера минус задержка звука и поправка песни. По ней выбирается строка.
    nonisolated static func heard(_ position: Double, bluetooth: Bool, offset: Double) -> Double {
        position - (bluetooth ? bluetoothDelay : 0) - offset
    }

    func position(of track: NowPlaying, at date: Date) -> Double {
        listen()
        return Self.heard(track.position(at: date), bluetooth: bluetooth, offset: offsets[track.trackKey] ?? 0)
    }

    func offset(for track: NowPlaying) -> Double { offsets[track.trackKey] ?? 0 }

    /// Новая поправка: по шагу 0,25 с, не дальше 5 с в любую сторону.
    nonisolated static func nudged(_ value: Double, by delta: Double) -> Double {
        let next = ((value + delta) / step).rounded() * step
        return min(limit, max(-limit, next))
    }

    func nudge(_ track: NowPlaying, by delta: Double) {
        set(Self.nudged(offset(for: track), by: delta), for: track)
    }

    func reset(_ track: NowPlaying) { set(0, for: track) }

    private func set(_ value: Double, for track: NowPlaying) {
        if value == 0 { offsets.removeValue(forKey: track.trackKey) } else { offsets[track.trackKey] = value }
        if offsets.count > Self.remembered, let drop = offsets.keys.first(where: { $0 != track.trackKey }) { offsets.removeValue(forKey: drop) }
        defaults.set(offsets, forKey: Self.key)
    }

    /// «+0,25 с» или «−0,5 с» на языке интерфейса.
    nonisolated static func label(_ value: Double) -> String {
        let formatter = NumberFormatter()
        formatter.minimumFractionDigits = 0
        formatter.maximumFractionDigits = 2
        formatter.positivePrefix = "+"
        formatter.negativePrefix = "−"
        let number = formatter.string(from: NSNumber(value: value)) ?? "\(value)"
        return String(localized: "\(number) с")
    }

    // MARK: Куда идёт звук

    private func listen() {
        guard !listening else { return }
        listening = true
        refreshOutput()
        var address = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice,
                                                 mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, .main) { _, _ in
            Task { @MainActor in LyricsSync.shared.refreshOutput() }
        }
    }

    private func refreshOutput() {
        let value = Self.outputIsBluetooth()
        if value != bluetooth { bluetooth = value }
    }

    nonisolated static func outputIsBluetooth() -> Bool {
        var address = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice,
                                                 mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        var device: AudioDeviceID = 0
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size, &device) == noErr, device != 0 else { return false }
        address.mSelector = kAudioDevicePropertyTransportType
        var transport: UInt32 = 0
        size = UInt32(MemoryLayout<UInt32>.size)
        guard AudioObjectGetPropertyData(device, &address, 0, nil, &size, &transport) == noErr else { return false }
        return transport == kAudioDeviceTransportTypeBluetooth || transport == kAudioDeviceTransportTypeBluetoothLE
    }
}

/// Тексты песен из lrclib.net (открытый каталог без ключа). С отметками времени, если они есть: строка подсвечивается по позиции трека.
/// Позицию отдают только Spotify и Музыка; у сайтов (Яндекс Музыка и др.) текст показывается целиком без подсветки.
@MainActor @Observable
final class LyricsStore {
    static let shared = LyricsStore()

    var lines: [LyricLine] = []
    var state: LyricsState = .idle
    @ObservationIgnored private var key = ""
    @ObservationIgnored private var task: Task<Void, Never>?
    @ObservationIgnored private var wordsKey = ""
    @ObservationIgnored private var wordsTask: Task<Void, Never>?

    var isSynced: Bool { lines.first?.time != nil }

    func ensure(for track: NowPlaying) {
        guard track.trackKey != key else { return }
        key = track.trackKey
        task?.cancel()
        lines = []
        state = .loading
        task = Task { [weak self] in
            let result = await Self.fetch(title: track.title, artist: track.artist, album: track.album, duration: track.duration)
            guard let self, !Task.isCancelled, self.key == track.trackKey else { return }
            switch result {
            case .success(let found):
                self.lines = found
                self.state = found.isEmpty ? .missing : .found
            case .failure:
                self.state = .failed
                self.key = "" // следующий опрос попробует снова
            }
        }
    }

    /// Для караоке ещё и время каждого слова. Строки показываются сразу, а слова ищутся в других записях той же песни:
    /// на экране при этом меняется только момент, когда слово загорается.
    func ensureWords(for track: NowPlaying) {
        ensure(for: track)
        guard track.trackKey != wordsKey else { return }
        wordsKey = track.trackKey
        let loading = task
        wordsTask?.cancel()
        wordsTask = Task { [weak self] in
            await loading?.value
            guard let self, !Task.isCancelled else { return }
            // Сами строки не загрузились: при следующем показе попробуем снова.
            guard self.key == track.trackKey else { return self.forgetWords(of: track) }
            let lines = self.lines
            guard self.isSynced, lines.allSatisfy(\.words.isEmpty) else { return }
            do {
                let found = try await Self.timedWords(for: lines, title: track.title, artist: track.artist, duration: track.duration)
                guard !Task.isCancelled, self.key == track.trackKey, let found else { return }
                self.lines = found
            } catch {
                self.forgetWords(of: track)
            }
        }
    }

    private func forgetWords(of track: NowPlaying) {
        if wordsKey == track.trackKey { wordsKey = "" }
    }

    // MARK: Сеть

    private static func timedWords(for lines: [LyricLine], title: String, artist: String, duration: Double?) async throws -> [LyricLine]? {
        let data = try await get(url("search", [("track_name", title), ("artist_name", Deezer.primaryArtist(artist))]))
        let list = data.flatMap { try? JSONSerialization.jsonObject(with: $0) as? [[String: Any]] } ?? []
        let files = close(list, duration: duration, title: title, artist: artist)
            .filter { $0["hasWordSync"] as? Bool == true }.compactMap { $0["lyricsfile"] as? String }
        guard !files.isEmpty else { return nil }
        return await Task.detached(priority: .userInitiated) { Karaoke.attach(best: files, to: lines) }.value
    }

    private static func url(_ path: String, _ items: [(String, String)]) -> URL? {
        var parts = URLComponents(string: "https://lrclib.net/api/\(path)")
        parts?.queryItems = items.filter { !$0.1.isEmpty }.map { URLQueryItem(name: $0.0, value: $0.1) }
        return parts?.url
    }

    private static func get(_ url: URL?) async throws -> Data? {
        guard let url else { return nil }
        var request = URLRequest(url: url, timeoutInterval: 10)
        request.setValue("Visor (personal macOS app)", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse else { return nil }
        if http.statusCode == 404 { return nil }
        guard http.statusCode == 200 else { throw URLError(.badServerResponse) }
        return data
    }

    static func pick(_ object: [String: Any]) -> [LyricLine]? {
        if let synced = object["syncedLyrics"] as? String, !synced.isEmpty {
            let parsed = LRC.parse(synced)
            if !parsed.isEmpty {
                guard object["hasWordSync"] as? Bool == true, let file = object["lyricsfile"] as? String else { return parsed }
                return Karaoke.attach(file, to: parsed)?.lines ?? parsed
            }
        }
        if let plain = object["plainLyrics"] as? String, !plain.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return LRC.plain(plain)
        }
        return nil
    }

    /// Название или артист для сравнения: без скобок, «feat.», «- Remastered», знаков и регистра.
    static func fold(_ text: String) -> String {
        var value = text.lowercased()
        value = value.replacingOccurrences(of: #"[\(\[][^\)\]]*[\)\]]"#, with: " ", options: .regularExpression)
        for cut in [" - ", " – ", " feat", " ft.", " ft "] {
            if let range = value.range(of: cut) { value = String(value[..<range.lowerBound]) }
        }
        return value.folding(options: .diacriticInsensitive, locale: nil).filter { $0.isLetter || $0.isNumber }
    }

    /// Запись из каталога это та же песня: совпадает название и артист (допускается вариант вроде «Live» или «feat.»).
    static func sameSong(_ item: [String: Any], title: String, artist: String) -> Bool {
        let wantTitle = fold(title), wantArtist = fold(Deezer.primaryArtist(artist))
        let haveTitle = fold(item["trackName"] as? String ?? item["name"] as? String ?? "")
        let haveArtist = fold(item["artistName"] as? String ?? "")
        guard !wantTitle.isEmpty, !haveTitle.isEmpty else { return false }
        let titleOK = wantTitle == haveTitle || (min(wantTitle.count, haveTitle.count) >= 4
                                                  && (wantTitle.contains(haveTitle) || haveTitle.contains(wantTitle)))
        let artistOK = wantArtist.isEmpty || haveArtist.isEmpty || haveArtist.contains(wantArtist) || wantArtist.contains(haveArtist)
        return titleOK && artistOK
    }

    /// Записи той же песни (название и артист), близкие по длине: иначе в текст попадала чужая запись.
    private static func close(_ candidates: [[String: Any]], duration: Double?, title: String, artist: String) -> [[String: Any]] {
        candidates.filter { item in
            guard sameSong(item, title: title, artist: artist) else { return false }
            guard let duration, let length = item["duration"] as? Double else { return true }
            return abs(length - duration) <= 3
        }
    }

    /// Выбор варианта текста: с таймингами лучше, чем без (только такие строки идут вместе с песней и нажимаются).
    /// Точное совпадение главнее, но если у него нет таймингов, берётся близкий по длине вариант с таймингами.
    static func choose(exact: [String: Any]?, candidates: [[String: Any]], duration: Double?,
                       title: String, artist: String) -> [LyricLine]? {
        var plainFallback: [LyricLine]?
        if let exact, let lines = pick(exact) {
            if lines.first?.time != nil { return lines }
            plainFallback = lines
        }
        for item in close(candidates, duration: duration, title: title, artist: artist).sorted(by: { ($0["syncedLyrics"] is String ? 0 : 1) < ($1["syncedLyrics"] is String ? 0 : 1) }) {
            guard let lines = pick(item) else { continue }
            if lines.first?.time != nil { return lines }
            if plainFallback == nil { plainFallback = lines }
        }
        return plainFallback
    }

    static func fetch(title: String, artist: String, album: String, duration: Double?) async -> Result<[LyricLine], Error> {
        let name = Deezer.primaryArtist(artist)
        do {
            let exactData = try await get(url("get", [("track_name", title), ("artist_name", name), ("album_name", album),
                                                      ("duration", duration.map { String(Int($0.rounded())) } ?? "")]))
            let exact = exactData.flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] }
            // Точное совпадение с таймингами: поиск не нужен.
            if let exact, let lines = pick(exact), lines.first?.time != nil { return .success(lines) }
            let search = try await get(url("search", [("track_name", title), ("artist_name", name)]))
            let list = search.flatMap { try? JSONSerialization.jsonObject(with: $0) as? [[String: Any]] } ?? []
            return .success(choose(exact: exact, candidates: list, duration: duration, title: title, artist: artist) ?? [])
        } catch {
            return .failure(error)
        }
    }
}
