import Foundation

/// Какой источник показывать, когда их несколько: тот, что заиграл последним.
/// Каждый источник (Spotify, Музыка, окно Visor, вкладка браузера) получает отметку «был активен»,
/// когда начал играть или сменил песню во время игры. Выигрывает самый свежий из играющих.
/// Так плеер сам переходит с Spotify на YouTube Music, с Яндекса на SoundCloud и обратно, в любом сочетании.
struct SourceArbiter: Sendable {
    struct Seen: Sendable {
        var key: String
        var playing: Bool?
        /// Начал играть или сменил песню во время игры.
        var active: Date
        /// Именно начал играть (с паузы или впервые): только это снимает выбор кнопкой.
        var started: Date
        /// Сколько опросов подряд источника не было.
        var missed = 0
    }

    private(set) var seen: [String: Seen] = [:]
    /// Какие виды источников уже опрошены хотя бы раз: приложения и окно Visor, вкладки браузера.
    /// Вкладки опрашиваются реже, и без этого при запуске Visor они считались бы «только что заигравшими».
    private var primedApps = false
    private var primedWeb = false
    /// Источник забывается только после стольких пропусков подряд: один сорвавшийся опрос
    /// (браузер не ответил вовремя) не делает его «новым» и не ставит остальных на паузу.
    static let forgetAfter = 3

    nonisolated static func isWeb(_ id: String) -> Bool { id.hasPrefix("web-") }

    /// Учесть свежий опрос. Возвращает источники, которые именно сейчас начали играть: ради них остальные ставятся на паузу.
    /// Неизвестное состояние (вкладка, о которой macOS молчит) никогда не считается началом игры.
    @discardableResult
    mutating func update(_ found: [NowPlaying], webPolled: Bool = true, now: Date = Date()) -> Set<String> {
        var started: Set<String> = []
        for track in found {
            let id = track.source.id
            let playing = track.isPlaying == true
            guard let before = seen[id] else {
                // На первом опросе всё, что уже играло, не считается «только что заигравшим»: отметки равны.
                let fresh = (Self.isWeb(id) ? primedWeb : primedApps) && playing
                let stamp = fresh ? now : .distantPast
                seen[id] = Seen(key: track.trackKey, playing: track.isPlaying, active: stamp, started: stamp)
                if fresh { started.insert(id) }
                continue
            }
            var next = before
            next.missed = 0
            let resumed = playing && before.playing != true
            let changed = playing && track.trackKey != before.key
            if resumed || changed { next.active = now }
            if resumed {
                next.started = now
                started.insert(id)
            }
            next.key = track.trackKey
            next.playing = track.isPlaying
            seen[id] = next
        }
        let present = Set(found.map(\.source.id))
        for id in seen.keys where !present.contains(id) {
            // Вкладки между опросами браузера не проверяются: их пропуск не считается.
            if Self.isWeb(id), !webPolled { continue }
            seen[id]?.missed += 1
            if (seen[id]?.missed ?? 0) >= Self.forgetAfter { seen[id] = nil }
        }
        primedApps = true
        if webPolled { primedWeb = true }
        return started
    }

    func active(_ id: String) -> Date { seen[id]?.active ?? .distantPast }
    func started(_ id: String) -> Date { seen[id]?.started ?? .distantPast }

    /// Играющие первыми, среди них заигравший последним; при равенстве тот, кого macOS держит в «Сейчас играет» (`current`).
    /// Если ничего не играет: заигравший последним, при равенстве `current`, затем вкладки с неизвестным состоянием, затем стоящие на паузе.
    /// `last`: сервис последней песни из истории прослушивания, на случай когда отметок ещё нет (Visor только что запущен).
    func pick(_ found: [NowPlaying], current: String? = nil, last: String? = nil) -> NowPlaying? {
        func rank(_ track: NowPlaying) -> Int {
            switch track.isPlaying {
            case true: 2
            case nil: 1
            default: 0
            }
        }
        let playing = found.filter { $0.isPlaying == true }
        if !playing.isEmpty {
            return playing.max { a, b in
                let timeA = active(a.source.id), timeB = active(b.source.id)
                if timeA != timeB { return timeA < timeB }
                return a.source.id == current
            }
        }
        // Ничего не играет: показывается то, что играло последним, а не случайное приложение на паузе.
        return found.max { a, b in
            let timeA = active(a.source.id), timeB = active(b.source.id)
            if timeA != timeB { return timeA < timeB }
            if (a.source.id == last) != (b.source.id == last) { return b.source.id == last }
            if (a.source.id == current) != (b.source.id == current) { return b.source.id == current }
            return rank(a) < rank(b)
        }
    }
}
