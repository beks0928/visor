import AppKit
import Foundation
import os
import Observation
import SwiftUI

/// Откуда играет музыка: свой цвет, значок и способ управления.
struct MediaSource: Identifiable, Equatable, Sendable {
    let id: String
    let name: String
    let bundleID: String?
    /// Сайт для значка, когда приложения нет.
    let domain: String?
    /// Фирменный цвет, 0xRRGGBB.
    let tint: UInt32
    /// Тёмный значок на кнопке: у светлых цветов (жёлтый, зелёный) читается лучше, чем белый.
    let darkGlyph: Bool
    /// Имя для AppleScript: только у приложений, которые умеют перемотку и точные команды.
    let scriptName: String?
    /// Играет во встроенном окне Visor (WebPlayer): управление и перемотка идут туда.
    var embedded = false

    var color: Color {
        Color(red: Double(tint >> 16 & 255) / 255, green: Double(tint >> 8 & 255) / 255, blue: Double(tint & 255) / 255)
    }

    var glyph: Color { darkGlyph ? .black : .white }
    var canSeek: Bool { scriptName != nil || embedded }

    static let spotify = MediaSource(id: "spotify", name: "Spotify", bundleID: "com.spotify.client", domain: "spotify.com",
                                     tint: 0x1DB954, darkGlyph: true, scriptName: "Spotify")
    /// С iOS и macOS 27.2 Apple Music чёрно-белый: на тёмном острове белый цвет и чёрные значки, красного больше нет.
    static let appleMusic = MediaSource(id: "music", name: "Apple Music", bundleID: "com.apple.Music", domain: "music.apple.com",
                                        tint: 0xFFFFFF, darkGlyph: true, scriptName: "Music")
    static let yandexApp = MediaSource(id: "yandex-app", name: "Яндекс Музыка", bundleID: nil, domain: "music.yandex.ru",
                                       tint: 0xFFDD00, darkGlyph: true, scriptName: nil)
}

/// Музыкальные сайты, которые ищутся во вкладках браузера.
struct WebService: Sendable {
    let match: String
    let source: MediaSource

    static let all: [WebService] = [
        WebService(match: "music.yandex", source: MediaSource(id: "web-yandex", name: "Яндекс Музыка", bundleID: nil, domain: "music.yandex.ru", tint: 0xFFDD00, darkGlyph: true, scriptName: nil)),
        WebService(match: "music.youtube.com", source: MediaSource(id: "web-ytmusic", name: "YouTube Music", bundleID: nil, domain: "music.youtube.com", tint: 0xFF0033, darkGlyph: false, scriptName: nil)),
        WebService(match: "soundcloud.com", source: MediaSource(id: "web-soundcloud", name: "SoundCloud", bundleID: nil, domain: "soundcloud.com", tint: 0xFF5500, darkGlyph: false, scriptName: nil)),
        WebService(match: "vk.com/audio", source: MediaSource(id: "web-vk", name: String(localized: "VK Музыка"), bundleID: nil, domain: "vk.com", tint: 0x0077FF, darkGlyph: false, scriptName: nil)),
        WebService(match: "vk.com/music", source: MediaSource(id: "web-vk", name: String(localized: "VK Музыка"), bundleID: nil, domain: "vk.com", tint: 0x0077FF, darkGlyph: false, scriptName: nil)),
        WebService(match: "deezer.com", source: MediaSource(id: "web-deezer", name: "Deezer", bundleID: nil, domain: "deezer.com", tint: 0xA238FF, darkGlyph: false, scriptName: nil)),
        WebService(match: "tidal.com", source: MediaSource(id: "web-tidal", name: "Tidal", bundleID: nil, domain: "tidal.com", tint: 0xFFFFFF, darkGlyph: true, scriptName: nil)),
        WebService(match: "open.spotify.com", source: MediaSource(id: "web-spotify", name: "Spotify", bundleID: nil, domain: "spotify.com", tint: 0x1DB954, darkGlyph: true, scriptName: nil)),
        WebService(match: "music.apple.com", source: MediaSource(id: "web-apple", name: "Apple Music", bundleID: nil, domain: "music.apple.com", tint: 0xFFFFFF, darkGlyph: true, scriptName: nil)),
    ]
}

struct NowPlaying: Equatable, Sendable {
    let source: MediaSource
    let title: String
    let artist: String
    let album: String
    /// Секунды. У сайтов и приложений без скриптов длины и позиции нет.
    let duration: Double?
    var position: Double?
    let artworkURL: URL?
    /// nil: состояние неизвестно (вкладка с музыкой, приложение без скриптов).
    var isPlaying: Bool?
    var fetchedAt: Date
    /// Песня из «Сейчас играет» macOS (вкладка браузера, приложение без скриптов): кнопки и перемотка идут через macOS.
    var viaSystem = false
    /// Устройство, на котором песня играет сейчас, если это не этот Mac (телефон в Spotify).
    var device: String? = nil
    /// Громкость этого устройства в Spotify, 0–100. nil: Spotify не даёт менять её отсюда (часто так у iPhone).
    var deviceVolume: Int? = nil
    /// Номер песни в Spotify (для лайка, плейлистов и ссылки).
    var trackID: String? = nil

    var trackKey: String { "\(title)|\(artist)" }
    var canSeek: Bool { (source.canSeek || viaSystem) && duration != nil }
    /// Visor может играть, ставить на паузу и переключать песни этого источника.
    var controllable: Bool { source.canSeek || viaSystem || device != nil }

    /// Позиция в момент `date`: между опросами она идёт сама, пока трек играет.
    func position(at date: Date) -> Double {
        guard let position else { return 0 }
        let moved = isPlaying == true ? date.timeIntervalSince(fetchedAt) : 0
        return min(duration ?? .infinity, max(0, position + moved))
    }
}

enum MediaCommand: String, Sendable {
    case playPause = "playpause"
    case next = "next track"
    case previous = "previous track"
}

/// Публичный каталог Deezer без ключа: обложки и фото артистов для любого плеера.
enum Deezer {
    static func artistURL(_ name: String) -> URL? {
        var parts = URLComponents(string: "https://api.deezer.com/search/artist")
        parts?.queryItems = [URLQueryItem(name: "q", value: name), URLQueryItem(name: "limit", value: "5")]
        return parts?.url
    }

    static func trackURL(title: String, artist: String) -> URL? {
        var parts = URLComponents(string: "https://api.deezer.com/search")
        parts?.queryItems = [URLQueryItem(name: "q", value: "artist:\"\(artist)\" track:\"\(title)\""), URLQueryItem(name: "limit", value: "1")]
        return parts?.url
    }

    /// Первый артист из строки «A, B & C feat. D»: фото ищется по нему.
    static func primaryArtist(_ text: String) -> String {
        var name = text
        for separator in [", ", " & ", " feat. ", " feat ", " ft. ", " x ", " × ", "; "] {
            if let range = name.range(of: separator, options: .caseInsensitive) { name = String(name[..<range.lowerBound]) }
        }
        return name.trimmingCharacters(in: .whitespaces)
    }

    /// Фото артиста, только если имя совпало: иначе Deezer подсунул бы чужого.
    static func parseArtistPicture(_ data: Data, name: String) -> URL? {
        guard let items = (try? JSONSerialization.jsonObject(with: data) as? [String: Any])?["data"] as? [[String: Any]] else { return nil }
        func fold(_ text: String) -> String { text.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil) }
        let match = items.first { fold($0["name"] as? String ?? "") == fold(name) }
        return (match?["picture_medium"] as? String).flatMap(URL.init(string:))
    }

    static func parseTrackCover(_ data: Data) -> URL? {
        let first = ((try? JSONSerialization.jsonObject(with: data) as? [String: Any])?["data"] as? [[String: Any]])?.first
        return ((first?["album"] as? [String: Any])?["cover_big"] as? String).flatMap(URL.init(string:))
    }
}

/// Когда искать обложку и фото артиста: для новой песни сразу, после неудачи снова, с растущей паузой.
/// Пока поиск идёт или всё найдено, опросы ничего не запускают и не обрывают.
struct ArtGate {
    /// Паузы между попытками, секунды; последняя повторяется.
    static let pauses: [Double] = [2, 5, 15, 60, 300]
    private(set) var key = ""
    private var loading = false
    private var complete = false
    private var failures = 0
    private var retryAt = Date.distantPast

    /// Пора ли начать поиск для песни `next`.
    mutating func begin(_ next: String, now: Date = Date()) -> Bool {
        if next != key {
            self = ArtGate()
            key = next
        } else if loading || complete || now < retryAt {
            return false
        }
        loading = true
        return true
    }

    mutating func finish(_ done: String, complete found: Bool, now: Date = Date()) {
        guard done == key else { return }
        loading = false
        complete = found
        if !found {
            retryAt = now.addingTimeInterval(Self.pauses[min(failures, Self.pauses.count - 1)])
            failures += 1
        }
    }
}

/// Что играет, обложка, фото артиста и кнопки управления.
/// Умеют точный статус и перемотку Spotify и Apple Music. Музыка на сайтах (Яндекс, YouTube Music и другие)
/// находится по вкладкам браузера, а управляется клавишами мультимедиа.
@MainActor @Observable
final class PlayerController {
    static let shared = PlayerController()

    var nowPlaying: NowPlaying?
    var cover: NSImage?
    var avatar: NSImage?
    var sourceIcon: NSImage?
    var failure: String?
    /// Приложения, которые открыты, но ничего не играют: плеер подсказывает, что делать дальше.
    private(set) var idleApps: [MediaSource] = []
    /// Приложение, которым Visor не разрешили управлять в «Автоматизации».
    private(set) var deniedApp: MediaSource?
    @ObservationIgnored private var refreshing = false
    /// Страница плеера открыта и опрашивает сама, с сайтами. Фоновый опрос в это время молчит.
    var panelVisible = false
    /// В плеере вместо обычного вида открыта крупная обложка с названием и артистом.
    var showCover = false
    /// В плеере вместо названия показан текст песни.
    var showLyrics = false
    /// Сервис, выбранный кнопкой: если он играет, плеер показывает его, даже когда одновременно играет другой.
    /// Действует, пока после выбора не заиграл другой источник: тогда плеер переходит на него.
    var preferredApp: String? {
        didSet { preferredAt = Date() }
    }
    @ObservationIgnored private var preferredAt = Date.distantPast
    @ObservationIgnored private var arbiter = SourceArbiter()
    @ObservationIgnored private var pollTick = 0
    /// Когда «Сейчас играет» последний раз читалось отдельным процессом. Между такими чтениями опрос берёт строку слежения.
    @ObservationIgnored private var systemReadAt = Date.distantPast
    /// Последний ответ Spotify и Музыки на опрос: что ответили, когда и играли ли.
    @ObservationIgnored private var nativeCache: [String: (result: Shell.ScriptResult, at: Date, playing: Bool)] = [:]
    @ObservationIgnored private var lastWeb: [NowPlaying] = []
    /// Последняя песня приложения Яндекс Музыки из «Сейчас играет».
    @ObservationIgnored private var lastYandexApp: NowPlaying?
    /// Для `--now-playing`: какие источники нашёл последний опрос.
    @ObservationIgnored var debugSources = ""
    @ObservationIgnored var webError: String?
    @ObservationIgnored private var lastSystem: (value: SystemNowPlaying?, at: Date)?
    /// Играл ли источник по последнему событию (macOS, Spotify, Музыка): начало игры отличается от смены песни.
    @ObservationIgnored private var eventPlaying: [String: Bool] = [:]
    @ObservationIgnored private var eventAt: [String: Date] = [:]
    /// Источники, которые Visor только что остановил: пока пауза до них доходит, их «игра» не считается новым началом.
    @ObservationIgnored private var quietUntil: [String: Date] = [:]
    @ObservationIgnored private var watching = false
    /// Быстрый опрос: играла ли вкладка в прошлый раз, по браузерам.
    @ObservationIgnored private var tabStates: [String: [String: Bool]] = [:]
    @ObservationIgnored private var tabQuiet: [String: Date] = [:]
    @ObservationIgnored private var lastEvent: SystemNowPlaying?
    @ObservationIgnored private var quietTitles: (titles: Set<String>, until: Date) = ([], .distantPast)
    @ObservationIgnored private var refreshAgain = false
    /// Окно Visor в событиях macOS: у его звука нет своего приложения.
    static let embeddedID = "embedded"
    /// Браузер, в котором по данным macOS играет музыка: команды сайту идут в его вкладку.
    var systemBundleID: String? { lastSystem?.value?.bundleID }
    /// Музыкальные вкладки по браузерам: по ним песня из «Сейчас играет» macOS узнаёт свой сервис.
    @ObservationIgnored private var webTabs: [(browser: String, source: MediaSource?, title: String, song: String)] = []
    /// Вместо трека открыт выбор сервиса.
    var showSources = false
    /// Сервис, выбранный кнопкой, который пока ничего не играет: плеер ждёт его и говорит, где включить песню.
    var waitingApp: MusicApp? {
        guard nowPlaying == nil, let preferredApp else { return nil }
        return MusicApp.all.first { $0.id == preferredApp }
    }
    /// Вместо трека открыт список устройств Spotify (перенос на телефон).
    var showDevices = false
    /// Вместо трека открыт список плейлистов, которые можно включить.
    var showPlaylists = false

    @ObservationIgnored private var seekHold: (key: String, target: Double, started: Date)?
    /// Состояние кнопки после нажатия «играть/пауза» (см. `held`).
    @ObservationIgnored private var commandHold: CommandHold?
    @ObservationIgnored private var lastRecordedKey = ""
    @ObservationIgnored private var artGate = ArtGate()
    @ObservationIgnored private var iconKey = ""
    @ObservationIgnored private var artTask: Task<Void, Never>?
    @ObservationIgnored private let images = NSCache<NSURL, NSImage>()
    /// Обложки недавних песен («cover|…») и фото артистов («artist|…»).
    @ObservationIgnored private let art: NSCache<NSString, NSImage> = {
        let cache = NSCache<NSString, NSImage>()
        cache.countLimit = 60
        return cache
    }()

    static let browsers: [(name: String, bundleID: String, safari: Bool)] = [
        ("Google Chrome", "com.google.Chrome", false), ("Safari", "com.apple.Safari", true),
        ("Yandex", "ru.yandex.desktop.yandex-browser", false), ("Brave Browser", "com.brave.Browser", false),
        ("Microsoft Edge", "com.microsoft.edgemac", false), ("Arc", "company.thebrowser.Browser", false),
    ]

    // MARK: Опрос

    /// `event`: опрос по событию (что-то заиграло или встало). Идёт и при открытом острове, и без нового чтения «Сейчас играет»:
    /// событие его уже принесло.
    func refresh(includeWeb: Bool = true, background: Bool = false, event: Bool = false) async {
        if (!includeWeb || background), panelVisible, !event { return }
        // Опросы не наслаиваются: пока прежний ждёт ответа приложения, новый не начинается.
        if event {
            // Событие не теряется: дожидается идущего опроса и сразу показывает своё.
            var waited = 0
            while refreshing, waited < 100 { try? await Task.sleep(for: .milliseconds(20)); waited += 1 }
        }
        guard !refreshing else { refreshAgain = true; return }
        refreshing = true
        defer {
            refreshing = false
            // Событие пришло во время опроса: его итог показывается сразу следующим опросом, а не через 5 секунд.
            if refreshAgain { refreshAgain = false; Task { await refresh(includeWeb: false, event: true) } }
        }
        // «Сейчас играет» macOS читается параллельно с опросом приложений.
        // Слежение уже присылает каждую перемену. Отдельный процесс perl запускается не чаще раза в 30 секунд, для сверки,
        // а не каждые 5 секунд: так Visor почти не тратит процессор, пока остров свёрнут.
        let watched = SystemWatcher.shared.isRunning && lastEvent != nil
        let known = watched && (event || Date().timeIntervalSince(systemReadAt) < 30) ? lastEvent : nil
        if known == nil { systemReadAt = Date() }
        async let systemRead = Self.readSystem(known)
        let t0 = Date()
        var timing: [String] = []
        func mark(_ name: String) { timing.append("\(name) \(String(format: "%.1f", Date().timeIntervalSince(t0)))с") }
        var found: [NowPlaying] = []
        var denied: String?
        var idle: [MediaSource] = []
        var deniedSource: MediaSource?
        // Spotify и Музыка опрашиваются одновременно.
        let natives = [MediaSource.spotify, .appleMusic].filter { Self.isRunning($0.bundleID) }
        // Молчащее приложение само сообщит о старте (событие ниже вызывает опрос сразу). Фоновый опрос не будит его
        // osascript каждые 5 секунд, а берёт прежний ответ, сверяясь раз в минуту. Играющее спрашивается как раньше.
        let cached: [Shell.ScriptResult?] = natives.map { source in
            guard !event, !panelVisible, let entry = nativeCache[source.id], !entry.playing,
                  Date().timeIntervalSince(entry.at) < 60, (eventAt[source.id] ?? .distantPast) < entry.at else { return nil }
            return entry.result
        }
        let scripts = natives.map { Self.script(for: $0) }
        let answers = await withTaskGroup(of: (Int, Shell.ScriptResult?).self) { group in
            for (index, script) in scripts.enumerated() where cached[index] == nil {
                group.addTask { (index, await Shell.osascript(script)) }
            }
            var all = cached
            for await (index, answer) in group {
                all[index] = answer
                if let answer, !answer.timedOut {
                    let playing = Self.parseNative(answer.output, source: natives[index])?.isPlaying == true
                    nativeCache[natives[index].id] = (answer, Date(), playing)
                }
            }
            return all
        }
        for (source, answer) in zip(natives, answers) {
            guard let result = answer, !result.timedOut else { continue }
            if Shell.isAutomationDenied(result.error) {
                deniedSource = source
                denied = String(localized: "Visor не может читать «\(source.name)»: нет разрешения в «Автоматизации».")
            } else if var parsed = Self.parseNative(result.output, source: source) {
                // Приложение только что сообщило о старте или паузе, а на вопрос ещё отвечает по-старому: верим событию.
                if let at = eventAt[source.id], Date().timeIntervalSince(at) < 1.5, let playing = eventPlaying[source.id] { parsed.isPlaying = playing }
                found.append(parsed)
            } else if result.output.trimmingCharacters(in: .whitespacesAndNewlines) == "stopped" {
                idle.append(source)
            }
        }
        mark("приложения")
        if idleApps != idle { idleApps = idle }
        if deniedApp != deniedSource { deniedApp = deniedSource }
        if let own = WebPlayer.shared.track { found.append(own) }
        // Песня, которая играет в аккаунте Spotify на телефоне, показывается, пока на этом Mac Spotify молчит.
        if let remote = await SpotifyConnect.shared.remoteTrack(), remote.device != nil {
            let local = found.first { $0.source.id == MediaSource.spotify.id }
            // Ответ серверов Spotify отстаёт на секунды. Про этот же Mac приложение знает точнее: иначе после паузы
            // сервер ещё говорил бы «играет», и Spotify считался бы только что заигравшим.
            let recentLocal = eventAt[MediaSource.spotify.id].map { Date().timeIntervalSince($0) < 10 } ?? false
            let stale = local != nil && (Self.isThisMac(remote.device) || recentLocal)
            if !stale {
            // Пока Spotify на этом Mac молчит, верна песня аккаунта, даже на паузе: это последняя, что звучала
            // на телефоне. Приложение на Mac после сна помнит ту, что играла до него.
            if local?.isPlaying != true {
                found.removeAll { $0.source.id == MediaSource.spotify.id }
                found.append(remote)
            }
            }
        }
        mark("Spotify Connect")
        if includeWeb { found += await webTracks() }
        mark("вкладки")
        if includeWeb, !background, found.isEmpty, Self.yandexAppRunning {
            found.append(NowPlaying(source: .yandexApp, title: "Яндекс Музыка", artist: String(localized: "Приложение не сообщает название трека"),
                                    album: "", duration: nil, position: nil, artworkURL: nil, isPlaying: nil, fetchedAt: Date()))
        }
        // Вкладки опрашиваются не каждый раз: между опросами берутся прежние, иначе они «пропадали бы» и заново считались заигравшими.
        if includeWeb {
            lastWeb = found.filter { $0.source.id.hasPrefix("web-") }
        } else {
            // Играет ли вкладка, знает только свежее «Сейчас играет»: прежнее «играет» из кэша не переносится,
            // иначе остановленная вкладка заслоняла бы только что заигравшее приложение.
            found += lastWeb.map { old in
                var track = old
                if track.viaSystem { track.isPlaying = nil; track.viaSystem = false }
                return track
            }
        }
        // Главный источник правды: «Сейчас играет» macOS. Оно знает, какое приложение или вкладка заиграли последними,
        // и точную песню, даже когда заголовок вкладки её не показывает.
        var current: String?
        // Сорвавшееся чтение не роняет песню: до 15 секунд берётся прежнее.
        var system = await systemRead
        mark("macOS")
        if system != nil { lastSystem = (system, Date()) } else if let last = lastSystem, Date().timeIntervalSince(last.at) < 15 { system = last.value }
        if let system, system.bundleID == nil || system.bundleID == Bundle.main.bundleIdentifier {
            // Окно Visor (его звук идёт из процесса WebKit, у которого нет своего приложения).
            if WebPlayer.shared.started { current = WebPlayer.shared.track?.source.id }
        } else if let system, let bundle = system.bundleID {
            if let native = [MediaSource.spotify, .appleMusic].first(where: { $0.bundleID == bundle }) {
                current = native.id
            } else if let source = systemSource(bundle: bundle, title: system.title) {
                found.removeAll { $0.source.id == source.id || $0.source.id == MediaSource.yandexApp.id }
                found.append(NowPlaying(source: source, title: system.title, artist: system.artist, album: system.album,
                                        duration: system.duration, position: system.elapsed, artworkURL: nil,
                                        isPlaying: system.playing, fetchedAt: system.stamp, viaSystem: true))
                current = source.id
            }
        }
        // Приложение Яндекс Музыки управляется только через «Сейчас играет», а macOS помнит лишь последний источник.
        // Заиграл ролик в браузере, и песня Яндекса пропала бы, а плеер перескочил бы на Spotify на паузе:
        // пока приложение открыто, его последняя песня остаётся (состояние неизвестно, кнопок нет).
        if let yandex = found.first(where: { $0.source.id == MediaSource.yandexApp.id && $0.viaSystem }) {
            lastYandexApp = yandex
        } else if let cached = lastYandexApp, Self.yandexAppRunning {
            found.removeAll { $0.source.id == MediaSource.yandexApp.id }
            var track = cached
            track.isPlaying = nil
            track.viaSystem = false
            found.append(track)
        } else if !Self.yandexAppRunning {
            lastYandexApp = nil
        }
        debugSources = timing.joined(separator: ", ") + "\nfound: " + found.map { "\($0.source.id)=\($0.title)/\(String(describing: $0.isPlaying))" }.joined(separator: ", ")
            + " | current: \(current ?? "nil") | web error: \(webError ?? "нет") | tabs: " + webTabs.map { "\($0.browser):\($0.source?.id ?? "-")" }.joined(separator: ",")
        // Заглушка «приложение Яндекс Музыки» без названия песни в выбор «кто заиграл последним» не входит.
        // Песня из приложения, которую назвала macOS, входит: иначе после паузы в Яндексе плеер уходил на Spotify.
        let started = arbiter.update(found.filter { !Self.isYandexStub($0) }, webPolled: includeWeb)
        let paused = await pauseSupplanted(found, started: started)
        found.removeAll { paused.contains($0.source.id) }
        var chosen: NowPlaying?
        var waiting = false
        if let preferredApp, let ids = MusicApp.all.first(where: { $0.id == preferredApp })?.sourceIDs {
            // Выбранный кнопкой сервис уступает, как только после выбора другой начал играть или его самого остановили.
            let others = found.contains { !ids.contains($0.source.id) && arbiter.started($0.source.id) > preferredAt }
            if others || ids.contains(where: paused.contains) {
                self.preferredApp = nil
            } else {
                chosen = arbiter.pick(found.filter { ids.contains($0.source.id) })
                // На паузе он не заслоняет то, что действительно играет.
                if chosen?.isPlaying == false, found.contains(where: { $0.isPlaying == true }) { chosen = nil }
                // Выбранный сервис ещё молчит, и больше ничего не играет: плеер ждёт его, а не возвращается
                // к прежнему сервису на паузе (иначе выбор Яндекса «перекидывал» обратно на Spotify).
                waiting = chosen == nil && !found.contains { $0.isPlaying == true }
            }
        }
        // После перезапуска Visor свежих отметок нет: тогда последним считается сервис последней песни из истории прослушивания.
        let last = ListeningHistory.shared.entries.first?.sourceID
        nowPlaying = waiting ? nil : applyCommandHold(to: applySeekHold(to: chosen ?? arbiter.pick(found, current: current, last: last)))
        let summary = found.map { "\($0.source.id)=\(String(describing: $0.isPlaying))@\(Int(arbiter.active($0.source.id).timeIntervalSince1970) % 1000)" }.joined(separator: " ")
        Self.trace.debug("pick \(self.nowPlaying?.source.id ?? "-", privacy: .public) from \(summary, privacy: .public) current=\(current ?? "-", privacy: .public) preferred=\(self.preferredApp ?? "-", privacy: .public) web=\(includeWeb) event=\(event)")
        if let track = nowPlaying, track.isPlaying != false, track.trackKey != lastRecordedKey {
            lastRecordedKey = track.trackKey
            ListeningHistory.shared.record(track)
        }
        failure = nowPlaying == nil ? denied : nil
        updateArt()
    }

    /// Заиграл новый источник: все прочие, которые сейчас играют на этом Mac (Spotify, Музыка, окно Visor, вкладки браузеров), ставятся на паузу.
    /// Играет ли вкладка, macOS говорит только про последнюю, поэтому остальным музыкальным вкладкам нажимается их собственная пауза.
    /// Возвращает номера источников, которые остановлены (без вкладок: их состояние и так неизвестно).
    private func pauseSupplanted(_ found: [NowPlaying], started: Set<String>) async -> Set<String> {
        guard !started.isEmpty else { return [] }
        // Песня на телефоне сюда не входит: Mac ей не управляет через AppleScript.
        let older = found.filter { track in
            track.isPlaying == true && track.device == nil && !started.contains(track.source.id)
                && (track.source.scriptName != nil || track.source.embedded)
        }
        for track in older {
            if track.source.embedded {
                WebPlayer.shared.pause()
            } else if let name = track.source.scriptName {
                _ = await InProcessScripts.queue(name).run(Self.fadePauseScript(name))
            }
        }
        if Self.browsers.contains(where: { Self.isRunning($0.bundleID) }) {
            let keep = started.compactMap { id in WebService.all.first { $0.source.id == id }?.match }
            // Две вкладки разом заиграть не могут; если всё же так, их не трогаем.
            // Вкладка с песней из «Сейчас играет» не трогается, даже если сервис по заголовкам определился неверно.
            let playingTitle = lastSystem?.value.flatMap { $0.playing ? $0.title : nil }
            if keep.count <= 1 { await WebMusic.pauseTabs(keep: keep.first, keepTitle: playingTitle) }
        }
        return Set(older.map(\.source.id))
    }

    /// События вместо ожидания опроса: «Сейчас играет» macOS (вкладки, любые приложения), Spotify и Музыка.
    /// Как только что-то начало играть, всё остальное встаёт на паузу сразу, без двух играющих песен.
    private func startWatching() {
        guard !watching else { return }
        watching = true
        SystemWatcher.shared.onChange = { system in
            Task { await PlayerController.shared.systemChanged(system) }
        }
        SystemWatcher.shared.start()
        startFastTabs()
        let center = DistributedNotificationCenter.default()
        for (name, source) in [("com.spotify.client.PlaybackStateChanged", MediaSource.spotify), ("com.apple.Music.playerInfo", MediaSource.appleMusic)] {
            center.addObserver(forName: Notification.Name(name), object: nil, queue: .main) { note in
                let playing = (note.userInfo?["Player State"] as? String) == "Playing"
                Task { await PlayerController.shared.sourceEvent(source.id, playing: playing) }
            }
        }
    }

    /// Отладка задержек: `log stream --level debug --predicate 'subsystem == "com.beksultan.visor"'`.
    nonisolated static let trace = Logger(subsystem: "com.beksultan.visor", category: "switch")

    /// Устройство Spotify Connect с именем этого компьютера.
    nonisolated static func isThisMac(_ device: String?, name: String? = Host.current().localizedName) -> Bool {
        guard let device, let name else { return false }
        func fold(_ text: String) -> String { text.lowercased().filter { $0.isLetter || $0.isNumber } }
        return !fold(device).isEmpty && fold(device) == fold(name)
    }

    nonisolated private static func readSystem(_ known: SystemNowPlaying?) async -> SystemNowPlaying? {
        if let known { return known }
        return await SystemNowPlaying.read()
    }

    /// Перемена из события показывается сразу, до опроса: кнопка и название не ждут.
    private func showNow(_ system: SystemNowPlaying) {
        if var track = nowPlaying, track.viaSystem, track.title == system.title {
            track.isPlaying = system.playing
            track.position = system.elapsed
            track.fetchedAt = system.stamp
            nowPlaying = applyCommandHold(to: applySeekHold(to: track))
        } else if system.playing, let bundle = system.bundleID, let source = systemSource(bundle: bundle, title: system.title) {
            nowPlaying = NowPlaying(source: source, title: system.title, artist: system.artist, album: system.album,
                                    duration: system.duration, position: system.elapsed, artworkURL: nil,
                                    isPlaying: true, fetchedAt: system.stamp, viaSystem: true)
            updateArt()
        }
    }

    /// То же для своей команды и событий Spotify и Музыки: состояние меняется на экране сразу.
    private func showNow(playing: Bool, source id: String? = nil) {
        guard var track = nowPlaying, id == nil || track.source.id == id, track.isPlaying != nil, track.isPlaying != playing else { return }
        // Событие от приложения (id задан) во время удержания: плеер ещё стихает и шлёт «играет». Кнопку оно не трогает.
        if id != nil, Self.held(playing, sourceID: track.source.id, hold: commandHold, now: Date()).playing != playing { return }
        let now = Date()
        track.position = track.position.map { _ in track.position(at: now) }
        track.fetchedAt = now
        track.isPlaying = playing
        nowPlaying = track
    }

    private func systemChanged(_ system: SystemNowPlaying) async {
        lastSystem = (system, Date())
        let previous = lastEvent
        lastEvent = system
        Self.trace.debug("event \(system.bundleID ?? "-", privacy: .public) playing=\(system.playing) \(system.title, privacy: .public)")
        if let id = nativeID(for: system) {
            // Spotify и Музыка сообщают о себе сами и точнее: macOS в момент старта ещё отдаёт прежнее состояние.
            if id == Self.embeddedID { await sourceEvent(id, playing: system.playing) } else { await refresh(includeWeb: false, event: true) }
            return
        }
        // Вкладка браузера. Какая именно, выяснять некогда: каждая музыкальная вкладка сама сверяет свою песню
        // (navigator.mediaSession) с той, что заиграла, и чужие встают на паузу. Так обе песни не звучат и полсекунды.
        let started = system.playing && (previous.map { !$0.playing || $0.bundleID != system.bundleID || $0.title != system.title } ?? true)
        let echo = quietTitles.until > Date() && quietTitles.titles.contains(system.title)
        if started, !echo {
            // Остановленная вкладка может ещё мгновение числиться играющей: это не новое начало.
            quietTitles = (Set([previous?.title].compactMap { $0 }), Date().addingTimeInterval(1.5))
            showNow(system)
            // Пауза остальным и выяснение, чья это вкладка, идут одновременно.
            async let pausing: Void = pauseAll(except: nil, keepTitle: system.title)
            await identifyTab(system)
            await pausing
            Self.trace.debug("others paused")
        } else {
            await identifyTab(system)
        }
        await refresh(includeWeb: false, event: true)
        Self.trace.debug("shown \(self.nowPlaying?.source.id ?? "-", privacy: .public) playing=\(String(describing: self.nowPlaying?.isPlaying), privacy: .public)")
    }

    /// Песня из события, а вкладка ещё неизвестна (только открыли, сменилась песня): перечитать вкладки и показать сразу.
    private func identifyTab(_ system: SystemNowPlaying) async {
        if let bundle = system.bundleID, systemSource(bundle: bundle, title: system.title) == nil {
            lastWeb = await webTracks()
        }
        showNow(system)
    }

    /// Spotify, Музыка или окно Visor; nil у вкладок браузера.
    private func nativeID(for system: SystemNowPlaying) -> String? {
        guard let bundle = system.bundleID, bundle != Bundle.main.bundleIdentifier else {
            return WebPlayer.shared.started ? Self.embeddedID : nil
        }
        return [MediaSource.spotify, .appleMusic].first(where: { $0.bundleID == bundle })?.id
    }

    private func sourceEvent(_ id: String, playing: Bool) async {
        let was = eventPlaying[id] ?? false
        eventPlaying[id] = playing
        eventAt[id] = Date()
        Self.trace.debug("source event \(id, privacy: .public) playing=\(playing)")
        showNow(playing: playing, source: id)
        if playing, !was, (quietUntil[id] ?? .distantPast) < Date() {
            await pauseAll(except: id)
            Self.trace.debug("others paused")
        }
        await refresh(includeWeb: false, event: true)
        Self.trace.debug("shown \(self.nowPlaying?.source.id ?? "-", privacy: .public) playing=\(String(describing: self.nowPlaying?.isPlaying), privacy: .public)")
    }

    /// Пауза Spotify или Музыки с затуханием: громкость за 0,8 секунды плавно уходит в ноль, потом пауза,
    /// и громкость возвращается прежней. Стоящее приложение не трогается.
    /// `steps` шагов по `pause` секунд. По кнопке затухание короче (около полсекунды), чтобы пауза не казалась запоздавшей.
    /// Сколько ждать после паузы, прежде чем вернуть громкость: за это время плеер точно доигрывает свой буфер.
    nonisolated static let restoreDelay = 0.6

    /// Затухание, когда музыку прерывает другое (видео, диктовка, звонок): медленнее кнопки, около полутора секунд.
    nonisolated static let interruptionFade = (steps: 10, pause: 0.1)

    nonisolated static func fadePauseScript(_ name: String, steps: Int = interruptionFade.steps, pause: Double = interruptionFade.pause) -> String {
        """
        with timeout of 4 seconds
            tell application "\(name)"
                if player state is not playing then return
                set v to sound volume
                repeat with i from 1 to \(steps)
                    set sound volume to (v * (\(steps) - i) * (\(steps) - i) div \(steps * steps))
                    delay \(pause)
                end repeat
                pause
                -- Плеер ещё долю секунды доигрывает звук после паузы. Если сразу вернуть громкость, этот остаток
                -- прозвучит на полной громкости: короткий хвост музыки уже после нажатия. Ждём тишины и только потом возвращаем.
                repeat 10 times
                    if player state is not playing then exit repeat
                    delay 0.05
                end repeat
                delay \(restoreDelay)
                set sound volume to v
                -- Spotify округляет громкость вниз (96 читается как 95): без поправки она таяла бы с каждой паузой.
                if sound volume < v then set sound volume to v + 1
            end tell
        end timeout
        """
    }

    /// Пауза всему, кроме `id`: приложениям, окну Visor и музыкальным вкладкам браузеров, всем сразу.
    private func pauseAll(except id: String?, keepTitle: String? = nil, tabsDone: Bool = false) async {
        var paused: [String] = []
        // Приложение, о котором известно, что оно стоит, не трогается.
        let natives = [MediaSource.spotify, .appleMusic].filter { $0.id != id && Self.isRunning($0.bundleID) && eventPlaying[$0.id] != false }
        if id != Self.embeddedID, WebPlayer.shared.started {
            WebPlayer.shared.pause()
            paused.append(Self.embeddedID)
        }
        let keep = WebService.all.first { $0.source.id == id }?.match
        // Не по списку вкладок: он обновляется раз в 10 секунд, а вкладку могли открыть только что.
        let tabs = !tabsDone && Self.browsers.contains { Self.isRunning($0.bundleID) }
        if tabs, keepTitle == nil { paused += WebService.all.map(\.source.id).filter { $0 != id } }
        paused += natives.map(\.id)
        // Затухание длится почти секунду: всё это время источник ещё «играет», но заигравшим заново не считается.
        let quiet = Date().addingTimeInterval(2.5)
        for other in paused {
            eventPlaying[other] = false
            eventAt[other] = Date()
            quietUntil[other] = quiet
        }
        await withTaskGroup(of: Void.self) { group in
            for source in natives {
                guard let name = source.scriptName else { continue }
                group.addTask { _ = await InProcessScripts.queue(name).run(Self.fadePauseScript(name)) }
            }
            if tabs { group.addTask { await WebMusic.pauseTabs(keep: keep, keepTitle: keepTitle) } }
        }
    }

    // MARK: Быстрый опрос вкладок

    /// macOS узнаёт о заигравшей вкладке с опозданием в полсекунды и больше. Пока что-то играет, Visor сам спрашивает
    /// музыкальные вкладки несколько раз в секунду и, едва одна начала играть, сразу ставит на паузу всё остальное.
    /// Когда ничего не играет, опроса нет: новой песне не с чем звучать одновременно.
    private func startFastTabs() {
        Task {
            while true {
                let active = await fastPoll()
                try? await Task.sleep(for: .milliseconds(active ? 60 : 400))
            }
        }
    }

    private func fastPoll() async -> Bool {
        let browsers = Self.browsers.filter { browser in
            Self.isRunning(browser.bundleID) && webTabs.contains { $0.browser == browser.bundleID && $0.source != nil }
        }
        let playing = nowPlaying?.isPlaying == true || eventPlaying.values.contains(true) || tabStates.values.contains { $0.values.contains(true) }
        guard playing, !browsers.isEmpty else {
            tabStates = [:]
            return false
        }
        for browser in browsers {
            guard let output = await InProcessScripts.queue(browser.bundleID).run(FastTabs.pollScript(browser: browser.name, safari: browser.safari)) else { continue }
            let tabs = FastTabs.parse(output)
            let before = tabStates[browser.bundleID]
            tabStates[browser.bundleID] = Dictionary(tabs.map { ($0.id, $0.playing) }, uniquingKeysWith: { $0 || $1 })
            guard let tab = FastTabs.started(tabs, before: before),
                  (tabQuiet[browser.bundleID + tab.id] ?? .distantPast) < Date() else { continue }
            await tabStarted(tab, in: browser, others: tabs.filter { $0.id != tab.id })
        }
        return true
    }

    private func tabStarted(_ tab: FastTabs.Tab, in browser: (name: String, bundleID: String, safari: Bool), others: [FastTabs.Tab]) async {
        Self.trace.debug("tab started \(tab.url, privacy: .public) \(tab.song, privacy: .public)")
        // Остановленная вкладка может ещё мгновение выглядеть играющей: это не её новое начало.
        let quiet = Date().addingTimeInterval(2.5)
        for other in others { tabQuiet[browser.bundleID + other.id] = quiet }
        let source = WebService.all.first { tab.url.contains($0.match) }?.source
        // Название песни у вкладки уже есть: плеер показывает её сразу, не дожидаясь macOS.
        if let source, !tab.song.isEmpty, nowPlaying?.source.id != source.id || nowPlaying?.title != tab.song || nowPlaying?.isPlaying != true {
            nowPlaying = NowPlaying(source: source, title: tab.song, artist: nowPlaying?.title == tab.song ? nowPlaying?.artist ?? "" : "", album: "",
                                    duration: nil, position: nil, artworkURL: nil, isPlaying: true, fetchedAt: Date(), viaSystem: true)
        }
        // Всё разом: вкладки всех браузеров (кроме заигравшей), приложения и окно Visor.
        let js = FastTabs.pauseJS(keepURL: tab.url)
        let running = Self.browsers.filter { Self.isRunning($0.bundleID) }
        async let tabsPaused: Void = FastTabs.pause(browsers: running, js: js)
        await pauseAll(except: source?.id, tabsDone: true)
        await tabsPaused
        Self.trace.debug("others paused (fast)")
    }

    /// Название трека для таблетки у выреза, пока вкладка «Плеер» закрыта. Только Музыка и Spotify, раз в 5 секунд,
    /// и только пока хотя бы один из них запущен.
    func startBackgroundPolling() {
        startWatching()
        Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                // Вкладки браузера опрашиваются через раз (раз в 10 секунд): так плеер замечает музыку на сайтах и с закрытым островом.
                self.pollTick += 1
                let browsers = Self.browsers.contains { Self.isRunning($0.bundleID) }
                // Слежение видит и вкладки браузера: тогда osascript к браузерам нужен лишь раз в минуту.
                let webEvery = SystemWatcher.shared.isRunning ? 12 : 2
                if browsers, self.pollTick % webEvery == 0 {
                    await self.refresh(includeWeb: true, background: true)
                } else if [MediaSource.spotify, MediaSource.appleMusic].contains(where: { Self.isRunning($0.bundleID) }) || WebPlayer.shared.started
                    || SpotifyConnect.shared.signedIn || browsers || SystemNowPlaying.helperPath != nil {
                    await self.refresh(includeWeb: false)
                } else if self.nowPlaying != nil, !self.panelVisible {
                    self.nowPlaying = nil
                }
            }
        }
    }

    /// Открытое, но молчащее приложение: включить музыку (то, что играло последним, или медиатеку).
    func startPlaying(_ source: MediaSource) async {
        guard let name = source.scriptName, Self.isRunning(source.bundleID) else { return }
        if source == .spotify { await resumeSpotify() } else { _ = await Shell.osascript("tell application \"\(name)\" to play") }
        try? await Task.sleep(for: .milliseconds(700))
        await refresh(includeWeb: false)
    }

    /// Spotify на этом Mac. Сначала обычное «играть». Если через секунду он всё ещё стоит, значит, держит песню,
    /// которая последней играла на телефоне, и сам её не продолжит (так ведёт себя приложение Spotify):
    /// воспроизведение переносится сюда через Spotify Connect, а без входа та же песня включается заново с того же места.
    func resumeSpotify() async {
        _ = await Shell.run("/usr/bin/osascript", ["-e", "tell application \"Spotify\" to play"])
        if await Self.spotifyPlaying(after: 1) { return }
        Self.trace.debug("spotify did not resume, trying Connect")
        // Кнопка продолжает показывать «играет», пока идёт перенос.
        commandHold = CommandHold(sourceID: MediaSource.spotify.id, playing: true, until: Date().addingTimeInterval(4))
        if await SpotifyConnect.shared.resumeHere(), await Self.spotifyPlaying(after: 1.5) { return }
        Self.trace.debug("spotify Connect did not help, replaying the track")
        _ = await Shell.osascript(Self.replaySpotifyScript, timeout: 5)
    }

    nonisolated static func spotifyPlaying(after seconds: Double) async -> Bool {
        try? await Task.sleep(for: .seconds(seconds))
        return await Shell.osascript("tell application \"Spotify\" to return player state as text", timeout: 2)?.output.contains("playing") == true
    }

    /// Та же песня заново и сразу на прежнюю секунду.
    nonisolated static let replaySpotifyScript = """
    with timeout of 5 seconds
        tell application "Spotify"
            set u to spotify url of current track
            set p to player position
            play track u
            repeat 20 times
                if player state is playing then exit repeat
                delay 0.1
            end repeat
            if p > 1 then set player position to p
        end tell
    end timeout
    """

    /// Раздел «Автоматизация» в системных настройках: там включается доступ Visor к Музыке и Spotify.
    static func openAutomationSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Automation") {
            NSWorkspace.shared.open(url)
        }
    }

    /// Команда плееру. Только Spotify и Музыка, и только если приложение уже запущено (`tell` иначе запустило бы его).
    /// Системные клавиши мультимедиа Visor не нажимает: они достаются всем играющим программам сразу
    /// (браузерам, роликам, рекламе), и звук включился бы везде.
    /// После нажатия «играть/пауза» кнопка показывает новое состояние сразу, а плеер догоняет: музыка стихает около секунды,
    /// сервер Spotify отвечает с опозданием. Пока он догоняет, его прежнее «играет» не переворачивает кнопку обратно:
    /// иначе она мигала пауза → играть → пауза.
    struct CommandHold: Equatable {
        let sourceID: String
        let playing: Bool
        let until: Date
    }

    /// Что показывать у источника при удержании. `release`: плеер подтвердил новое состояние или срок вышел, удержание снимается.
    nonisolated static func held(_ reported: Bool?, sourceID: String, hold: CommandHold?, now: Date) -> (playing: Bool?, release: Bool) {
        guard let hold else { return (reported, false) }
        guard hold.sourceID == sourceID, hold.until > now else { return (reported, hold.until <= now) }
        guard let reported else { return (nil, false) }
        return reported == hold.playing ? (reported, true) : (hold.playing, false)
    }

    /// Сколько секунд держать состояние после команды: дольше всего у песни на телефоне, там ответ идёт через серверы Spotify.
    nonisolated static func holdSeconds(for route: CommandRoute) -> TimeInterval {
        switch route {
        case .remote: 5
        case .tabFadePause: Double(WebMusic.fadeMilliseconds) / 1000 + 1.3
        case .native(_, let fadePause): fadePause ? manualFade.total + 1.2 : 1.5
        case .system, .embedded: 1.5
        case .none: 0
        }
    }

    /// Затухание по кнопке: 5 шагов по 0,04 с. Каждый шаг ещё и команда приложению (около 0,05 с), так что музыка
    /// стихает примерно за полсекунды; `total` с запасом на это и на паузу до возврата громкости.
    nonisolated static let manualFade = (steps: 5, pause: 0.04, total: 0.7)

    private func applyCommandHold(to picked: NowPlaying?) -> NowPlaying? {
        guard let hold = commandHold else { return picked }
        guard var track = picked else {
            if hold.until <= Date() { commandHold = nil }
            return picked
        }
        let result = Self.held(track.isPlaying, sourceID: track.source.id, hold: hold, now: Date())
        if result.release { commandHold = nil }
        track.isPlaying = result.playing
        return track
    }

    /// Куда и как отправить команду плеера.
    enum CommandRoute: Equatable {
        /// Песня на другом устройстве аккаунта: команда идёт через Spotify.
        case remote(wasPlaying: Bool?)
        /// Плавная пауза музыкальной вкладки с этим адресом.
        case tabFadePause(match: String)
        /// Вкладка браузера или приложение без скриптов: через «Сейчас играет» macOS.
        case system
        case embedded(fadePause: Bool)
        /// Spotify или Музыка. `fadePause`: музыка играет и её просят остановить, значит плавная пауза.
        case native(app: String, fadePause: Bool)
        case none
    }

    /// Маршрут выбирается по состоянию ДО нажатия. Кнопка на экране переворачивается сразу, и после этого `nowPlaying`
    /// уже показывает будущее состояние: по нему «играть» принималось за «паузу», и музыка не включалась.
    static func route(_ command: MediaCommand, track: NowPlaying?) -> CommandRoute {
        guard let track else { return .none }
        if track.device != nil { return .remote(wasPlaying: track.isPlaying) }
        let pausing = command == .playPause && track.isPlaying == true
        if track.viaSystem {
            if pausing, let match = WebService.all.first(where: { $0.source.id == track.source.id })?.match { return .tabFadePause(match: match) }
            return .system
        }
        if track.source.embedded { return .embedded(fadePause: pausing) }
        if let name = track.source.scriptName { return .native(app: name, fadePause: pausing) }
        return .none
    }

    /// `slow`: музыку прерывает другое (микрофон), пауза медленная, как при прерывании, а не как по кнопке.
    func send(_ command: MediaCommand, slow: Bool = false) async {
        let route = Self.route(command, track: nowPlaying)
        let extra = slow ? Double(Self.interruptionFade.steps) * (Self.interruptionFade.pause + 0.05) : 0
        let source = nowPlaying?.source
        // Кнопка меняется сразу, не дожидаясь ответа плеера, и держится, пока плеер догоняет.
        if command == .playPause, let playing = nowPlaying?.isPlaying, let source {
            showNow(playing: !playing)
            commandHold = CommandHold(sourceID: source.id, playing: !playing, until: Date().addingTimeInterval(Self.holdSeconds(for: route) + extra))
            // Стихая, приложение ещё числится играющим: новым стартом это не считается, остальное на паузу не ставится.
            if playing { quietUntil[source.id] = Date().addingTimeInterval(Self.holdSeconds(for: route) + extra) }
        }
        switch route {
        case .none:
            return
        case .remote(let wasPlaying):
            // Песня играет на телефоне: команды идут через Spotify, а не в приложение на Mac.
            await SpotifyConnect.shared.control(command, isPlaying: wasPlaying)
            try? await Task.sleep(for: .milliseconds(600))
            await refresh(includeWeb: false)
        case .tabFadePause(let match):
            // Пауза на музыкальной вкладке плавная: громкость страницы стихает, потом нажимается пауза самого сайта.
            let js = "(() => { if (!location.href.includes(\(WebMusic.jsString(match)))) return 'keep'; return \(WebMusic.pauseJS); })()"
            await FastTabs.pause(browsers: Self.browsers.filter { Self.isRunning($0.bundleID) }, js: js)
            try? await Task.sleep(for: .milliseconds(WebMusic.fadeMilliseconds + 300))
            await refresh()
        case .system:
            // Команда идёт через macOS, как кнопки Пункта управления.
            let name = switch command { case .playPause: "toggle"; case .next: "next"; case .previous: "previous" }
            _ = await SystemNowPlaying.send(name)
            // Итог приходит событием от macOS; этот опрос только страховка, если события нет.
            try? await Task.sleep(for: .milliseconds(700))
            await refresh()
        case .embedded(let fadePause):
            if fadePause { WebPlayer.shared.pause() } else { WebPlayer.shared.send(command) }
            try? await Task.sleep(for: .milliseconds(300))
            await WebPlayer.shared.poll()
            await refresh(includeWeb: false)
        case .native(let name, let fadePause):
            // Только если приложение уже запущено: `tell` иначе запустило бы его.
            guard let source, Self.isRunning(source.bundleID) else { return }
            if fadePause {
                // По кнопке музыка стихает за полсекунды, при прерывании медленнее: не обрывается в обоих случаях.
                let script = slow ? Self.fadePauseScript(name) : Self.fadePauseScript(name, steps: Self.manualFade.steps, pause: Self.manualFade.pause)
                _ = await InProcessScripts.queue(name).run(script)
            } else if command == .playPause, source == .spotify {
                // Пауза ушла веткой выше: здесь Spotify стоял и его просят играть.
                await resumeSpotify()
            } else {
                _ = await Shell.run("/usr/bin/osascript", ["-e", "tell application \"\(name)\" to \(command.rawValue)"])
            }
            try? await Task.sleep(for: .milliseconds(300))
            await refresh()
        }
    }

    /// Перемотка. Новая позиция применяется сразу, до ответа плеера, и удерживается, пока плеер её не подтвердит:
    /// иначе очередной опрос вернул бы старое время, и ползунок откатился бы назад перед прыжком.
    func seek(to seconds: Double) {
        guard let (name, target) = beginSeek(to: seconds) else { return }
        if nowPlaying?.device != nil { Task { await SpotifyConnect.shared.seek(to: target) }; return }
        if nowPlaying?.viaSystem == true { Task { _ = await SystemNowPlaying.send("seek:\(target)") }; return }
        if name.isEmpty { WebPlayer.shared.seek(to: target); return }
        Task { _ = await Shell.run("/usr/bin/osascript", ["-e", "tell application \"\(name)\" to set player position to \(Int(target))"]) }
    }

    /// Применяет новую позицию у себя и возвращает приложение и позицию для команды плееру.
    func beginSeek(to seconds: Double) -> (app: String, target: Double)? {
        guard let track = nowPlaying, let name = track.source.scriptName ?? (track.source.embedded || track.viaSystem ? "" : nil) else { return nil }
        let target = max(0, min(track.duration ?? seconds, seconds))
        seekHold = (track.trackKey, target, Date())
        var moved = track
        moved.position = target
        moved.fetchedAt = Date()
        nowPlaying = moved
        return (name, target)
    }

    /// Пока плеер не применил перемотку (до 2,5 секунды), его устаревшая позиция заменяется ожидаемой.
    func applySeekHold(to picked: NowPlaying?) -> NowPlaying? {
        guard let hold = seekHold, let picked, picked.trackKey == hold.key else {
            seekHold = nil
            return picked
        }
        let elapsed = Date().timeIntervalSince(hold.started)
        let expected = hold.target + (picked.isPlaying == true ? elapsed : 0)
        guard elapsed < 2.5, let reported = picked.position, abs(reported - expected) > 2 else {
            seekHold = nil
            return picked
        }
        var held = picked
        held.position = expected
        held.fetchedAt = Date()
        return held
    }

    // MARK: Источники

    static func isRunning(_ bundleID: String?) -> Bool {
        guard let bundleID else { return false }
        return !NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).isEmpty
    }

    /// Приложение Яндекс Музыки открыто, а песню macOS не назвала: только имя сервиса.
    nonisolated static func isYandexStub(_ track: NowPlaying) -> Bool {
        track.source.id == MediaSource.yandexApp.id && !track.viaSystem && track.title == MediaSource.yandexApp.name && track.album.isEmpty
    }

    private static var yandexAppRunning: Bool {
        NSWorkspace.shared.runningApplications.contains {
            let name = ($0.localizedName ?? "").lowercased()
            return name.contains("яндекс музыка") || name.contains("yandex music") || $0.bundleIdentifier?.contains("yandex.desktop.music") == true
        }
    }

    private static func script(for source: MediaSource) -> String {
        let name = source.scriptName ?? ""
        let duration = source == .spotify ? "((duration of current track) / 1000)" : "(duration of current track)"
        let artwork = source == .spotify ? "(artwork url of current track)" : "\"\""
        let trackID = source == .spotify ? "(id of current track)" : "\"\""
        return """
        with timeout of 3 seconds
            tell application "\(name)"
                if player state is stopped then return "stopped"
                return (name of current track) & linefeed & (artist of current track) & linefeed & (album of current track) & linefeed & \(duration) & linefeed & player position & linefeed & \(artwork) & linefeed & (player state as text) & linefeed & \(trackID)
            end tell
        end timeout
        """
    }

    nonisolated static func parseNative(_ output: String, source: MediaSource, now: Date = Date()) -> NowPlaying? {
        let lines = output.split(separator: "\n", omittingEmptySubsequences: false).map { $0.trimmingCharacters(in: .whitespaces) }
        guard lines.count >= 7, !lines[0].isEmpty else { return nil }
        // В русской локали AppleScript может напечатать запятую вместо точки.
        func number(_ text: String) -> Double? { Double(text.replacingOccurrences(of: ",", with: ".")) }
        return NowPlaying(source: source, title: lines[0], artist: lines[1], album: lines[2],
                          duration: number(lines[3]).flatMap { $0 > 0 ? $0 : nil }, position: number(lines[4]),
                          artworkURL: URL(string: lines[5]).flatMap { lines[5].isEmpty ? nil : $0 },
                          isPlaying: lines[6].lowercased().contains("playing"), fetchedAt: now,
                          trackID: lines.count > 7 ? SpotifyID.from(lines[7]) : nil)
    }

    /// Музыка во всех вкладках всех браузеров, по одной на сервис.
    private func webTracks() async -> [NowPlaying] {
        var tracks: [NowPlaying] = []
        var tabs: [(browser: String, source: MediaSource?, title: String, song: String)] = []
        let music = WebService.all.map { "u contains \"\($0.match)\"" }.joined(separator: " or ")
        defer { webTabs = tabs }
        for browser in Self.browsers where Self.isRunning(browser.bundleID) {
            let titleWord = browser.safari ? "name" : "title"
            let execute = browser.safari ? "do JavaScript js in t" : "execute t javascript js"
            let script = """
            tell application "\(browser.name)"
                -- Внутри tell браузера слово tab означает вкладку, а не табуляцию: разделитель задаётся кодом символа.
                set sep to character id 9
                set out to ""
                -- Музыкальная вкладка сама говорит, какая у неё песня: заголовок её часто не показывает.
                -- Песня, артист и состояние через символ 31: на паузе заголовок вкладки часто показывает главную страницу, а песню знает только сама вкладка.
                set js to "(function(){var m=navigator.mediaSession,d=m&&m.metadata;if(!d||!d.title)return '';var s=String.fromCharCode(31);return d.title+s+(d.artist||'')+s+(m.playbackState||'')})()"
                repeat with w in windows
                    repeat with t in tabs of w
                        set u to URL of t
                        set song to ""
                        if \(music) then
                            try
                                set song to (\(execute)) as text
                            end try
                        end if
                        set out to out & u & sep & (\(titleWord) of t) & sep & song & (character id 10)
                    end repeat
                end repeat
                return out
            end tell
            """
            guard let result = await Shell.osascript(script, timeout: 3), !result.timedOut, result.error.isEmpty || !result.output.isEmpty else {
                // Браузер не ответил: его вкладки остаются прежними, а не пропадают.
                webError = String(localized: "\(browser.name): нет ответа")
                tabs += webTabs.filter { $0.browser == browser.bundleID }
                tracks += lastWeb.filter { old in !tracks.contains { $0.source.id == old.source.id } }
                continue
            }
            if !result.error.isEmpty { webError = "\(browser.name): \(result.error.trimmingCharacters(in: .whitespacesAndNewlines))" }
            tabs += Self.browserTabs(result.output).map { (browser.bundleID, $0.source, $0.title, $0.song) }
            for track in Self.parseWebAll(result.output) where !tracks.contains(where: { $0.source.id == track.source.id }) {
                tracks.append(track)
            }
        }
        return tracks
    }

    /// Все вкладки браузера: у музыкальных указан сервис. Остальные нужны, чтобы ролик YouTube не приняли за музыку.
    nonisolated static func browserTabs(_ output: String) -> [(source: MediaSource?, title: String, song: String)] {
        output.split(separator: "\n").compactMap { line in
            let parts = line.split(separator: "\t", maxSplits: 2, omittingEmptySubsequences: false).map(String.init)
            guard parts.count >= 2 else { return nil }
            return (WebService.all.first { parts[0].contains($0.match) }?.source, parts[1], parts.count > 2 ? songParts(parts[2]).title : "")
        }
    }

    /// Сервис для песни из «Сейчас играет»: вкладка в том же браузере (с этой песней в заголовке, иначе первая музыкальная)
    /// или приложение Яндекс Музыки.
    private func systemSource(bundle: String, title: String) -> MediaSource? {
        let lower = bundle.lowercased()
        if lower.contains("yandex"), lower.contains("music") { return .yandexApp }
        let tabs = webTabs.filter { $0.browser == bundle }
        // Точный ответ: вкладка, которая сама назвала эту песню.
        if let own = tabs.first(where: { $0.source != nil && $0.song == title }) { return own.source }
        return Self.tabSource(tabs.map { ($0.source, $0.title) }, title: title)
    }

    /// Вкладка с этой песней в заголовке решает сразу: музыкальная, значит её сервис, иная (ролик) значит не музыка.
    /// Если заголовок песню не показывает (Яндекс пишет «собираем музыку…»), берётся единственный музыкальный сервис браузера.
    nonisolated static func tabSource(_ tabs: [(source: MediaSource?, title: String)], title: String) -> MediaSource? {
        if let tab = tabs.first(where: { $0.source != nil && $0.title.localizedCaseInsensitiveContains(title) })
            ?? tabs.first(where: { $0.title.localizedCaseInsensitiveContains(title) }) { return tab.source }
        func single(_ list: [(source: MediaSource?, title: String)]) -> MediaSource? {
            let services = list.compactMap(\.source)
            guard let first = services.first, services.allSatisfy({ $0.id == first.id }) else { return nil }
            return first
        }
        if let only = single(tabs) { return only }
        // Несколько сервисов: вкладка, где в заголовке другая песня, играет не эту. Остаётся та, что песню не показывает.
        return single(tabs.filter { $0.source != nil && (isIdleTitle($0.title) || splitTitle($0.title) == nil) })
    }

    nonisolated static func parseWeb(_ output: String, now: Date = Date()) -> NowPlaying? {
        parseWebAll(output, now: now).first
    }

    /// Вкладки с песней в заголовке. Играет ли она, заголовок не говорит: это знает только «Сейчас играет» macOS.
    nonisolated static func parseWebAll(_ output: String, now: Date = Date()) -> [NowPlaying] {
        var tracks: [NowPlaying] = []
        for line in output.split(separator: "\n") {
            let parts = line.split(separator: "\t", maxSplits: 2, omittingEmptySubsequences: false).map(String.init)
            guard parts.count >= 2, let service = WebService.all.first(where: { parts[0].contains($0.match) }),
                  !tracks.contains(where: { $0.source.id == service.source.id }) else { continue }
            // Песня от самой вкладки точнее заголовка и есть даже на паузе, когда заголовок показывает главную страницу.
            let song = parts.count > 2 ? songParts(parts[2]) : (title: "", artist: "", paused: false)
            if !song.title.isEmpty {
                tracks.append(NowPlaying(source: service.source, title: song.title, artist: song.artist, album: "", duration: nil,
                                         position: nil, artworkURL: nil, isPlaying: song.paused ? false : nil, fetchedAt: now))
                continue
            }
            guard !isIdleTitle(parts[1]), let split = splitTitle(parts[1]) else { continue }
            tracks.append(NowPlaying(source: service.source, title: split.title, artist: split.artist, album: "", duration: nil,
                                     position: nil, artworkURL: nil, isPlaying: nil, fetchedAt: now))
        }
        return tracks
    }

    /// Ответ вкладки «песня, артист, состояние» (через символ 31). Старый ответ из одного названия тоже понимается.
    nonisolated static func songParts(_ raw: String) -> (title: String, artist: String, paused: Bool) {
        let parts = raw.split(separator: "\u{1F}", omittingEmptySubsequences: false).map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
        return (parts.first ?? "", parts.count > 1 ? parts[1] : "", parts.count > 2 && parts[2] == "paused")
    }

    /// Заголовок вкладки без песни: главная страница сервиса.
    nonisolated static func isIdleTitle(_ title: String) -> Bool {
        let lower = title.lowercased().trimmingCharacters(in: .whitespaces)
        let home = ["яндекс музыка", "youtube music", "soundcloud", "deezer", "tidal", "vk музыка", "apple music",
                    "spotify – web player", "spotify - web player"]
        return home.contains(lower) || lower.contains("собираем музыку") || lower.contains("stream and listen to music")
    }

    /// Заголовок вкладки вида «Название — Артист — Сайт»: служебные части (имя сайта, «слушать онлайн») отбрасываются.
    nonisolated static func splitTitle(_ raw: String) -> (title: String, artist: String)? {
        let service = ["яндекс", "yandex", "youtube", "soundcloud", "вконтакте", "vk ", "deezer", "tidal", "spotify", "apple music", "слушать", "listen"]
        var parts = [raw]
        for separator in [" — ", " – ", " - ", " | ", " • "] {
            parts = parts.flatMap { $0.components(separatedBy: separator) }
        }
        let useful = parts.map { $0.trimmingCharacters(in: .whitespaces) }.filter { part in
            !part.isEmpty && !service.contains { part.lowercased().contains($0) }
        }
        guard let title = useful.first else { return nil }
        return (title, useful.count > 1 ? useful[1] : "")
    }

    // MARK: Обложка, фото артиста, значок

    /// Картинки к текущей песне. Вызывается после каждого опроса, но начатую загрузку той же песни не трогает:
    /// раньше каждый опрос отменял её, а песня уже считалась обработанной, и обложка не появлялась вовсе.
    private func updateArt() {
        guard let track = nowPlaying else {
            artTask?.cancel()
            artGate = ArtGate()
            cover = nil; avatar = nil; sourceIcon = nil; iconKey = ""
            return
        }
        if iconKey != track.source.id {
            iconKey = track.source.id
            Task {
                let found = await icon(for: track.source)
                if iconKey == track.source.id { sourceIcon = found }
            }
        }
        let another = track.trackKey != artGate.key
        guard artGate.begin(track.trackKey) else { return }
        if another {
            // Недавняя песня (пауза, возврат назад) показывает свои картинки сразу.
            cover = art.object(forKey: "cover|\(track.trackKey)" as NSString)
            avatar = art.object(forKey: "artist|\(Deezer.primaryArtist(track.artist))" as NSString)
        }
        artTask?.cancel()
        artTask = Task { await loadArt(for: track) }
    }

    private func loadArt(for track: NowPlaying) async {
        let artist = Deezer.primaryArtist(track.artist)
        // Фото артиста ищется одновременно с обложкой и её не задерживает.
        async let photo: Void = loadAvatar(artist)
        if cover == nil, let found = await findCover(track, artist: artist), !Task.isCancelled {
            setCover(found.image, for: track)
            // Сайт может сообщить новую песню раньше её картинки, и macOS ещё отдаёт прежнюю: чуть позже она сверяется.
            if let data = found.system {
                try? await Task.sleep(for: .seconds(1.5))
                if !Task.isCancelled, let now = await SystemNowPlaying.artwork(title: track.title), now != data,
                   let better = await findCover(track, artist: artist), !Task.isCancelled { setCover(better.image, for: track) }
            }
        }
        await photo
        guard !Task.isCancelled else { return }
        artGate.finish(track.trackKey, complete: cover != nil && (avatar != nil || artist.isEmpty))
    }

    private func setCover(_ image: NSImage, for track: NowPlaying) {
        art.setObject(image, forKey: "cover|\(track.trackKey)" as NSString)
        cover = image
    }

    /// Обложка: ссылка от Spotify, затем картинка от самой macOS, затем каталоги Deezer и iTunes.
    /// `system`: данные от macOS, если обложка взята оттуда.
    private func findCover(_ track: NowPlaying, artist: String) async -> (image: NSImage, system: Data?)? {
        if let url = track.artworkURL, let found = await image(url) { return (found, nil) }
        // Песня с телефона (Spotify Connect) в «Сейчас играет» этого Mac не попадает.
        let data = track.device == nil ? await SystemNowPlaying.artwork(title: track.title) : nil
        let own = data.flatMap { data in NSImage(data: data).map { (image: $0, system: Optional(data)) } }
        if let own, Self.sharpEnough(own.image) { return own }
        // Мелкая картинка (сайты отдают и 150 точек) остаётся на случай, если в каталогах песни нет.
        guard !artist.isEmpty, !Task.isCancelled else { return own }
        if let search = Deezer.trackURL(title: track.title, artist: artist), let data = await download(search),
           let url = Deezer.parseTrackCover(data), let found = await image(url) { return (found, nil) }
        guard !Task.isCancelled, let search = ITunesSearch.searchURL("\(artist) \(track.title)"), let data = await download(search),
              let url = ITunesSearch.cover(in: ITunesSearch.parse(data), title: track.title, artist: artist) else { return own }
        return await image(url).map { ($0, nil) } ?? own
    }

    /// Хватает ли картинки для плеера: меньшая сторона от 200 точек.
    nonisolated static func sharpEnough(_ image: NSImage) -> Bool {
        image.representations.contains { min($0.pixelsWide, $0.pixelsHigh) >= 200 }
    }

    private func loadAvatar(_ artist: String) async {
        guard avatar == nil, !artist.isEmpty, let search = Deezer.artistURL(artist), let data = await download(search),
              let url = Deezer.parseArtistPicture(data, name: artist), let found = await image(url), !Task.isCancelled else { return }
        art.setObject(found, forKey: "artist|\(artist)" as NSString)
        avatar = found
    }

    private func icon(for source: MediaSource) async -> NSImage? {
        if let bundleID = source.bundleID, let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) {
            return NSWorkspace.shared.icon(forFile: url.path)
        }
        guard let domain = source.domain, let url = URL(string: "https://www.google.com/s2/favicons?domain=\(domain)&sz=64") else { return nil }
        return await image(url)
    }

    private func download(_ url: URL) async -> Data? {
        // Не дольше 8 секунд вместо обычной минуты: зависший каталог не держит обложку, очередь следующего.
        guard let (data, response) = try? await URLSession.shared.data(for: URLRequest(url: url, timeoutInterval: 8)),
              (response as? HTTPURLResponse)?.statusCode == 200 else { return nil }
        return data
    }

    private func image(_ url: URL) async -> NSImage? {
        if let cached = images.object(forKey: url as NSURL) { return cached }
        guard let data = await download(url), let loaded = NSImage(data: data) else { return nil }
        images.setObject(loaded, forKey: url as NSURL)
        return loaded
    }
}
