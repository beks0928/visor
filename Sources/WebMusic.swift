import Foundation
import WebKit

/// Лайки и плейлисты Яндекс Музыки, YouTube Music и SoundCloud. Открытого API у них нет, поэтому Visor выполняет
/// небольшой скрипт прямо на странице сервиса: в окне «В Visor» или во вкладке браузера, где вы уже вошли.
/// Скрипт обращается к тем же внутренним адресам, что и сам сайт, с его же входом; данные входа Visor не читает и не хранит.
/// Во вкладке Chrome (и Safari) для этого один раз включается «Разрешить JavaScript из Apple Events».
@MainActor
enum WebMusic {
    enum Service: String, Sendable {
        case yandex, ytmusic, soundcloud

        var match: String {
            switch self {
            case .yandex: "music.yandex"
            case .ytmusic: "music.youtube.com"
            case .soundcloud: "soundcloud.com"
            }
        }

        var title: String {
            switch self {
            case .yandex: "Яндекс Музыка"
            case .ytmusic: "YouTube Music"
            case .soundcloud: "SoundCloud"
            }
        }

        /// Убрать песню из плейлиста: YouTube Music требует номер позиции, который сайт наружу не отдаёт.
        var canRemove: Bool { self != .ytmusic }
    }

    struct Playlist: Sendable, Equatable {
        let id: String
        let name: String
        let count: Int?
        /// Играющая песня уже в нём; nil, если сервис этого не говорит.
        let contains: Bool?
        /// Свой или общий: только в такие можно добавлять.
        let editable: Bool
    }

    enum Failure: Error, Equatable {
        /// В браузере выключено «Разрешить JavaScript из Apple Events».
        case browserSetting(String)
        case noTab
        case site(String)

        var text: String {
            switch self {
            case .browserSetting(let browser):
                browser == "Safari"
                    ? String(localized: "Чтобы ставить лайки и работать с плейлистами во вкладке Safari, включите «Разработка → Разрешить JavaScript из Apple Events».")
                    : String(localized: "Чтобы ставить лайки и работать с плейлистами во вкладке \(browser), включите в \(browser): «Вид → Разработчик → Разрешить JavaScript из Apple Events». Один раз.")
            case .noTab: String(localized: "Вкладка сервиса не найдена.")
            case .site(let text): text
            }
        }
    }

    static func service(_ source: MediaSource) -> Service? {
        switch source.id {
        case "web-yandex", "own-yandex": .yandex
        case "web-ytmusic", "own-ytmusic": .ytmusic
        case "web-soundcloud", "own-soundcloud": .soundcloud
        default: nil
        }
    }

    // MARK: Операции

    static func state(_ track: NowPlaying) async -> Result<Bool, Failure> {
        await run(track, "state").map { ($0 as? [String: Any])?["liked"] as? Bool ?? false }
    }

    static func setLike(_ track: NowPlaying, _ on: Bool) async -> Result<Bool, Failure> {
        await run(track, on ? "like" : "unlike").map { ($0 as? [String: Any])?["liked"] as? Bool ?? on }
    }

    static func playlists(_ track: NowPlaying, withTrack: Bool) async -> Result<[Playlist], Failure> {
        await run(track, "playlists", ["withTrack": withTrack]).map(parsePlaylists)
    }

    static func add(_ track: NowPlaying, to id: String) async -> Result<Void, Failure> {
        await run(track, "add", ["playlist": id]).map { _ in () }
    }

    static func remove(_ track: NowPlaying, from id: String) async -> Result<Void, Failure> {
        await run(track, "remove", ["playlist": id]).map { _ in () }
    }

    /// Включает плейлист: страница уходит на него и нажимает «Играть».
    static func play(_ track: NowPlaying, playlist id: String) async -> Result<Void, Failure> {
        guard let service = service(track.source) else { return .failure(.noTab) }
        let opened = await run(track, "open", ["playlist": id])
        guard case .success(let value) = opened, let url = (value as? [String: Any])?["url"] as? String else {
            return opened.map { _ in () }
        }
        if case .failure(let failure) = await navigate(track, to: url) { return .failure(failure) }
        // Страница грузится заново: «Играть» нажимается, как только появится кнопка.
        for _ in 0..<16 {
            try? await Task.sleep(for: .seconds(1))
            if case .success(let value) = await run(track, "start", [:], service: service), (value as? [String: Any])?["started"] as? Bool == true {
                return .success(())
            }
        }
        return .failure(.site(String(localized: "Плейлист открылся, но не заиграл: нажмите «Играть» на странице.")))
    }

    /// Песни плейлиста: номер на сайте, название, артист.
    static func tracks(_ track: NowPlaying, playlist id: String) async -> Result<[(id: String, title: String, artist: String)], Failure> {
        await run(track, "tracks", ["playlist": id]).map(parseTracks)
    }

    nonisolated static func parseTracks(_ value: Any) -> [(id: String, title: String, artist: String)] {
        ((value as? [String: Any])?["items"] as? [[String: Any]] ?? []).compactMap { item in
            guard let id = (item["id"] as? String) ?? (item["id"] as? Int).map(String.init), let title = item["title"] as? String, !title.isEmpty else { return nil }
            return (id, title, item["artist"] as? String ?? "")
        }
    }

    /// Включает одну песню плейлиста: страница уходит на неё, остальные песни плейлиста идут следом.
    static func play(_ track: NowPlaying, playlist id: String, song: String) async -> Result<Void, Failure> {
        guard let service = service(track.source) else { return .failure(.noTab) }
        let opened = await run(track, "openTrack", ["playlist": id, "song": song])
        guard case .success(let value) = opened, let url = (value as? [String: Any])?["url"] as? String else {
            return opened.map { _ in () }
        }
        if case .failure(let failure) = await navigate(track, to: url) { return .failure(failure) }
        for _ in 0..<16 {
            try? await Task.sleep(for: .seconds(1))
            if case .success(let value) = await run(track, "startTrack", ["playlist": id, "song": song], service: service),
               (value as? [String: Any])?["started"] as? Bool == true {
                return .success(())
            }
        }
        return .failure(.site(String(localized: "Плейлист открылся, но песня не заиграла: нажмите на неё на странице.")))
    }

    nonisolated static func parsePlaylists(_ value: Any) -> [Playlist] {
        ((value as? [String: Any])?["items"] as? [[String: Any]] ?? []).compactMap { item in
            guard let id = (item["id"] as? String) ?? (item["id"] as? Int).map(String.init), let name = item["name"] as? String else { return nil }
            return Playlist(id: id, name: name, count: item["count"] as? Int, contains: item["contains"] as? Bool,
                            editable: item["editable"] as? Bool ?? true)
        }
    }

    // MARK: Выполнение на странице

    private static func run(_ track: NowPlaying, _ op: String, _ extra: [String: Any] = [:], service known: Service? = nil) async -> Result<Any, Failure> {
        guard let service = known ?? service(track.source) else { return .failure(.noTab) }
        var argument: [String: Any] = ["title": track.title, "artist": track.artist]
        argument.merge(extra) { $1 }
        let argJSON = String(decoding: (try? JSONSerialization.data(withJSONObject: argument)) ?? Data("{}".utf8), as: UTF8.self)
        let raw: Result<String, Failure>
        if track.source.embedded {
            raw = await runEmbedded(adapter(service), op: op, arg: argJSON)
        } else {
            raw = await runInBrowser(service, adapter: adapter(service), op: op, arg: argJSON)
        }
        return raw.flatMap(decode)
    }

    nonisolated static func decode(_ text: String) -> Result<Any, Failure> {
        guard let root = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] else {
            return .failure(.site(String(localized: "Сайт не ответил.")))
        }
        if root["ok"] as? Bool == true { return .success(root["r"] ?? [:]) }
        return .failure(.site(root["e"] as? String ?? String(localized: "Сайт не принял действие.")))
    }

    private static func runEmbedded(_ adapter: String, op: String, arg: String) async -> Result<String, Failure> {
        let body = "const run = \(adapter); try { return JSON.stringify({ok: true, r: await run(op, JSON.parse(arg))}); } catch (e) { return JSON.stringify({ok: false, e: String(e && e.message || e)}); }"
        do {
            let value = try await WebPlayer.shared.webView.callAsyncJavaScript(body, arguments: ["op": op, "arg": arg], contentWorld: .page)
            return .success(value as? String ?? "")
        } catch {
            return .failure(.site(String(localized: "Страница в окне Visor не ответила.")))
        }
    }

    /// Вкладка браузера. `execute javascript` не ждёт обещаний, поэтому скрипт кладёт ответ в `window.__visor`, а Visor его забирает.
    private static func runInBrowser(_ service: Service, adapter: String, op: String, arg: String) async -> Result<String, Failure> {
        let key = "k" + UUID().uuidString.prefix(8)
        let argLiteral = jsString(arg)
        let start = """
        (function(){ window.__visor = window.__visor || {}; window.__visor['\(key)'] = ''; const run = \(adapter);
        run(\(jsString(op)), JSON.parse(\(argLiteral))).then(r => { window.__visor['\(key)'] = JSON.stringify({ok: true, r}); },
        e => { window.__visor['\(key)'] = JSON.stringify({ok: false, e: String(e && e.message || e)}); }); return 'started'; })()
        """
        let first = await browserJS(service, start)
        guard case .success = first else { return first }
        let read = "(function(){ const v = (window.__visor || {})['\(key)'] || ''; if (v) delete window.__visor['\(key)']; return v; })()"
        for _ in 0..<60 {
            try? await Task.sleep(for: .milliseconds(250))
            let result = await browserJS(service, read)
            if case .success(let text) = result, text.isEmpty { continue }
            return result
        }
        return .failure(.site(String(localized: "\(service.title) не ответила вовремя.")))
    }

    private static func navigate(_ track: NowPlaying, to url: String) async -> Result<Void, Failure> {
        if track.source.embedded {
            if let address = URL(string: url) { WebPlayer.shared.webView.load(URLRequest(url: address)) }
            return .success(())
        }
        guard let service = service(track.source) else { return .failure(.noTab) }
        return await browserJS(service, "location.href = \(jsString(url)); 'ok'").map { _ in () }
    }

    /// Выполняет выражение в первой вкладке сервиса. Браузер, где по данным macOS играет музыка, проверяется первым.
    private static func browserJS(_ service: Service, _ js: String) async -> Result<String, Failure> {
        let preferred = PlayerController.shared.systemBundleID
        let browsers = PlayerController.browsers.sorted { a, _ in a.bundleID == preferred }
        var sawTab = false
        for browser in browsers where PlayerController.isRunning(browser.bundleID) {
            let execute = browser.safari ? "do JavaScript (item 1 of argv) in t" : "execute t javascript (item 1 of argv)"
            let script = """
            on run argv
                tell application "\(browser.name)"
                    repeat with w in windows
                        repeat with t in tabs of w
                            if (URL of t as text) contains "\(service.match)" then return "<<tab>>" & (\(execute))
                        end repeat
                    end repeat
                end tell
                return "<<none>>"
            end run
            """
            guard let result = await osascript(script, argument: js) else { continue }
            if result.output.hasPrefix("<<tab>>") {
                return .success(String(result.output.dropFirst(7)).trimmingCharacters(in: .newlines))
            }
            let error = result.error.lowercased()
            if error.contains("apple events") || error.contains("applescript is turned off") || error.contains("allow javascript") {
                return .failure(.browserSetting(browser.safari ? "Safari" : browser.name))
            }
            if !result.error.isEmpty { sawTab = true }
        }
        return .failure(sawTab ? .site(String(localized: "Браузер не выполнил действие.")) : .noTab)
    }

    /// Ставит на паузу музыку во вкладках браузеров: всех сервисов, кроме `keep` (той вкладки, что только что заиграла).
    /// Нажимается кнопка паузы самого сайта, чтобы его плеер знал, что стоит; на уже стоящей вкладке ничего не происходит.
    /// `keepTitle`: вкладка, чья песня (по `navigator.mediaSession`) так называется, не трогается — это та, что заиграла.
    static func pauseTabs(keep: String?, keepTitle: String? = nil) async {
        // `keep`: адреса этого сервиса не трогаются (страница сверяет свой адрес сама).
        var js = FastTabs.pauseJS(keepTitle: keepTitle)
        if let keep { js = "(() => { if (location.href.includes(\(jsString(keep)))) return 'keep'; return \(js); })()" }
        let browsers = PlayerController.browsers.filter { PlayerController.isRunning($0.bundleID) }
        await FastTabs.pause(browsers: browsers, js: js)
    }

    nonisolated static let pauseJS = fadeThen(#"""
      const sc = document.querySelector('.playControls__play.playing');
      const labels = ['пауза', 'pause', 'приостановить'];
      const button = [...document.querySelectorAll('button[aria-label]')].find(b => labels.includes(b.getAttribute('aria-label').trim().toLowerCase()));
      if (sc) sc.click(); else if (button) button.click();
      document.querySelectorAll('video, audio').forEach(m => { if (!m.paused) m.pause(); });
    """#)

    /// Сколько длится затухание перед паузой, как в приложениях Spotify и Яндекс Музыки.
    nonisolated static let fadeMilliseconds = 800

    /// Музыка не обрывается, а за `fadeMilliseconds` плавно стихает, затем выполняется `stop` (пауза),
    /// и громкость возвращается прежней, чтобы следующее включение звучало как раньше.
    /// Ответ сразу: число играющих элементов (или '0', если страница уже стоит).
    nonisolated static func fadeThen(_ stop: String) -> String {
        """
        (() => {
          if (navigator.mediaSession && navigator.mediaSession.playbackState === 'paused') return '0';
          const stop = () => { try { \(stop) } catch (e) {} };
          // Окно Visor помнит и звук вне страницы (так играет Яндекс Музыка): он тоже стихает.
          const media = [...new Set([...document.querySelectorAll('video, audio'), ...(window.__visor ? window.__visor.media : [])])].filter(m => !m.paused);
          if (window.__visorFade) return String(media.length || 1);
          const loud = media.filter(m => !m.muted && m.volume > 0);
          if (!loud.length) { stop(); return String(media.length); }
          window.__visorFade = true;
          const start = loud.map(m => m.volume), t0 = Date.now(), ms = \(fadeMilliseconds);
          const restore = () => { loud.forEach((m, i) => { try { m.volume = start[i]; } catch (e) {} }); window.__visorFade = false; };
          const step = () => {
            const k = Math.min(1, (Date.now() - t0) / ms);
            loud.forEach((m, i) => { try { m.volume = start[i] * (1 - k) * (1 - k); } catch (e) {} });
            if (k < 1) { setTimeout(step, 30); return; }
            stop();
            setTimeout(restore, 300);
          };
          step();
          return String(media.length);
        })()
        """
    }

    nonisolated private static func osascript(_ script: String, argument: String) async -> Shell.ScriptResult? {
        await osascript(script, arguments: [argument])
    }

    nonisolated private static func osascript(_ script: String, arguments: [String]) async -> Shell.ScriptResult? {
        await Task.detached {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
            process.arguments = ["-e", script] + arguments
            let out = Pipe(), err = Pipe()
            process.standardOutput = out
            process.standardError = err
            do { try process.run() } catch { return nil }
            let deadline = Date().addingTimeInterval(6)
            while process.isRunning, Date() < deadline { usleep(30_000) }
            let timedOut = process.isRunning
            if timedOut { process.terminate() }
            let output = String(decoding: out.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
            let error = String(decoding: err.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
            process.waitUntilExit()
            return timedOut ? nil : Shell.ScriptResult(output: output, error: error, timedOut: false)
        }.value
    }

    nonisolated static func jsString(_ text: String) -> String {
        let data = (try? JSONSerialization.data(withJSONObject: [text])) ?? Data("[\"\"]".utf8)
        return String(String(decoding: data, as: UTF8.self).dropFirst().dropLast())
    }

    // MARK: Скрипты сервисов

    /// `async (op, arg) => результат`. Операции: state, like, unlike, playlists, add, remove, open, start, tracks, openTrack, startTrack.
    nonisolated static func adapter(_ service: Service) -> String {
        switch service {
        case .yandex: yandexJS
        case .ytmusic: ytmusicJS
        case .soundcloud: soundcloudJS
        }
    }

    /// Яндекс Музыка: тот же api.music.yandex.*, что у самого сайта, с cookie сайта. Песня находится поиском по названию и артисту.
    nonisolated static let yandexJS = #"""
    (async (op, arg) => {
      const origin = location.hostname.includes('music.yandex') ? location.origin : 'https://music.yandex.ru';
      const API = origin.replace('//music.', '//api.music.');
      const call = async (path, form) => {
        const options = { credentials: 'include' };
        if (form) { options.method = 'POST'; options.headers = { 'Content-Type': 'application/x-www-form-urlencoded' }; options.body = new URLSearchParams(form).toString(); }
        const r = await fetch(API + path, options);
        if (r.status === 401 || r.status === 403) throw new Error('Войдите в Яндекс Музыку на этой странице.');
        if (!r.ok) throw new Error('Яндекс Музыка ответила ' + r.status + '.');
        return (await r.json()).result;
      };
      const me = await call('/account/about');
      if (!me || !me.uid) throw new Error('Войдите в Яндекс Музыку на этой странице.');
      const uid = me.uid;
      const fold = s => (s || '').toLowerCase().replace(/ё/g, 'е').trim();
      const current = async () => {
        const found = await call('/search?type=track&page=0&text=' + encodeURIComponent((arg.title + ' ' + arg.artist).trim()));
        const list = (found && found.tracks && found.tracks.results) || [];
        const artist = fold(arg.artist).split(',')[0];
        const t = list.find(t => fold(t.title) === fold(arg.title) && (!artist || (t.artists || []).some(a => artist.includes(fold(a.name)) || fold(a.name).includes(artist))))
          || list.find(t => fold(t.title) === fold(arg.title)) || list[0];
        if (!t) throw new Error('Яндекс Музыка не нашла эту песню.');
        return { id: String(t.id), album: String((t.albums && t.albums[0] && t.albums[0].id) || '') };
      };
      const liked = async id => ((await call('/users/' + uid + '/likes/tracks')).library.tracks || []).some(t => String(t.id) === id);
      const playlist = kind => call('/users/' + uid + '/playlists/' + kind);
      if (op === 'state') { const t = await current(); return { liked: await liked(t.id) }; }
      if (op === 'like' || op === 'unlike') {
        const t = await current();
        if (op === 'like') await call('/users/' + uid + '/likes/tracks/add-multiple', { 'track-ids': t.id + (t.album ? ':' + t.album : '') });
        else await call('/users/' + uid + '/likes/tracks/remove', { 'track-ids': t.id });
        return { liked: await liked(t.id) };
      }
      if (op === 'playlists') {
        const lists = (await call('/users/' + uid + '/playlists/list')) || [];
        let t = null;
        if (arg.withTrack) { try { t = await current(); } catch (e) {} }
        const items = [];
        for (const p of lists.slice(0, 40)) {
          let contains = null;
          if (t) { const full = await playlist(p.kind); contains = (full.tracks || []).some(x => String(x.id || (x.track && x.track.id)) === t.id); }
          items.push({ id: String(p.kind), name: p.title, count: p.trackCount, contains, editable: true });
        }
        return { items };
      }
      if (op === 'add' || op === 'remove') {
        const t = await current();
        const full = await playlist(arg.playlist);
        const tracks = full.tracks || [];
        const index = tracks.findIndex(x => String(x.id || (x.track && x.track.id)) === t.id);
        let diff;
        if (op === 'add') { if (index >= 0) return { done: true }; diff = [{ op: 'insert', at: 0, tracks: [{ id: t.id, albumId: t.album }] }]; }
        else { if (index < 0) return { done: true }; diff = [{ op: 'delete', from: index, to: index + 1, tracks: [{ id: t.id, albumId: t.album }] }]; }
        await call('/users/' + uid + '/playlists/' + arg.playlist + '/change-relative', { diff: JSON.stringify(diff), revision: String(full.revision) });
        return { done: true };
      }
      if (op === 'open') {
        const full = await playlist(arg.playlist);
        return { url: origin + '/playlists/' + full.playlistUuid };
      }
      if (op === 'tracks') {
        const full = await playlist(arg.playlist);
        return { items: (full.tracks || []).map(x => x.track).filter(Boolean).map(t => ({ id: String(t.id),
          title: t.title + (t.version ? ' (' + t.version + ')' : ''), artist: (t.artists || []).map(a => a.name).join(', ') })) };
      }
      if (op === 'openTrack') {
        const full = await playlist(arg.playlist);
        return { url: origin + '/playlists/' + full.playlistUuid };
      }
      if (op === 'startTrack') {
        if (!location.pathname.startsWith('/playlists/')) return { started: false };
        const main = document.querySelector('main') || document.body;
        const own = a => (a.getAttribute('href') || '').split('?')[0].endsWith('/track/' + arg.song);
        const link = [...main.querySelectorAll('a[href*="/track/"]')].find(own);
        if (!link) {
          // Длинный список рисуется по мере прокрутки: строка появится на следующей попытке.
          const rows = main.querySelectorAll('a[href*="/track/"]');
          if (rows.length) rows[rows.length - 1].scrollIntoView({ block: 'center' });
          return { started: false };
        }
        // Строка песни: самый большой блок вокруг ссылки, в котором нет ссылок на другие песни.
        let row = link.parentElement;
        while (row.parentElement && row.parentElement !== main && [...row.parentElement.querySelectorAll('a[href*="/track/"]')].every(own)) row = row.parentElement;
        row.scrollIntoView({ block: 'center' });
        const labels = ['Воспроизведение', 'Play', 'Слушать', 'Включить'];
        const button = [...row.querySelectorAll('button')].find(b => labels.some(l => (b.getAttribute('aria-label') || '').includes(l))) || row.querySelector('button');
        if (button) button.click(); else row.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
        return { started: true };
      }
      if (op === 'start') {
        if (!location.pathname.startsWith('/playlists/')) return { started: false };
        const main = document.querySelector('main') || document.body;
        const button = [...main.querySelectorAll('button[aria-label]')].find(b => b.getAttribute('aria-label') === 'Воспроизведение' || b.getAttribute('aria-label') === 'Play');
        if (!button) return { started: false };
        button.click();
        return { started: true };
      }
      throw new Error('Неизвестное действие.');
    })
    """#

    /// YouTube Music: внутренний youtubei с подписью SAPISIDHASH, как у самого сайта.
    nonisolated static let ytmusicJS = #"""
    (async (op, arg) => {
      const cfg = (window.ytcfg && window.ytcfg.data_) || {};
      if (!location.hostname.includes('music.youtube.com')) throw new Error('Откройте YouTube Music.');
      if (!cfg.LOGGED_IN) throw new Error('Войдите в YouTube Music на этой странице.');
      const cookie = name => (document.cookie.match(new RegExp('(?:^|; )' + name + '=([^;]+)')) || [])[1];
      const sapisid = cookie('__Secure-3PAPISID') || cookie('SAPISID');
      const auth = async () => {
        const ts = Math.floor(Date.now() / 1000);
        const buf = await crypto.subtle.digest('SHA-1', new TextEncoder().encode(ts + ' ' + sapisid + ' https://music.youtube.com'));
        return 'SAPISIDHASH ' + ts + '_' + [...new Uint8Array(buf)].map(b => b.toString(16).padStart(2, '0')).join('');
      };
      const call = async (endpoint, body) => {
        const r = await fetch('/youtubei/v1/' + endpoint + '?prettyPrint=false', { method: 'POST', credentials: 'include',
          headers: { 'Content-Type': 'application/json', 'Authorization': await auth(), 'X-Origin': 'https://music.youtube.com', 'X-Goog-AuthUser': String(cfg.SESSION_INDEX || 0) },
          body: JSON.stringify(Object.assign({ context: cfg.INNERTUBE_CONTEXT }, body)) });
        if (!r.ok) throw new Error('YouTube Music ответил ' + r.status + '.');
        return r.json();
      };
      const player = document.querySelector('#movie_player');
      const videoId = player && player.getVideoData && player.getVideoData().video_id;
      const likeButton = () => document.querySelector('ytmusic-player-bar ytmusic-like-button-renderer');
      const isLiked = () => { const b = likeButton(); return !!b && b.getAttribute('like-status') === 'LIKE'; };
      if (op === 'state') return { liked: isLiked() };
      if (op === 'like' || op === 'unlike') {
        if (!videoId) throw new Error('Сейчас ничего не играет.');
        await call(op === 'like' ? 'like/like' : 'like/removelike', { target: { videoId } });
        const b = likeButton(); if (b) b.setAttribute('like-status', op === 'like' ? 'LIKE' : 'INDIFFERENT');
        return { liked: op === 'like' };
      }
      if (op === 'playlists') {
        const data = await call('browse', { browseId: 'FEmusic_liked_playlists' });
        const items = [];
        const walk = node => {
          if (!node || typeof node !== 'object') return;
          const item = node.musicTwoRowItemRenderer;
          if (item) {
            const id = item.navigationEndpoint && item.navigationEndpoint.browseEndpoint && item.navigationEndpoint.browseEndpoint.browseId;
            const name = item.title && item.title.runs && item.title.runs.map(r => r.text).join('');
            const sub = (item.subtitle && item.subtitle.runs || []).map(r => r.text).join('');
            if (id && id.startsWith('VL') && name) {
              const n = parseInt((sub.match(/(\d[\d\s]*)\s/) || [])[1] || '', 10);
              items.push({ id, name, count: isNaN(n) ? null : n, contains: null, editable: id !== 'VLLM' && id !== 'VLSE' });
            }
            return;
          }
          for (const key in node) walk(node[key]);
        };
        walk(data);
        return { items };
      }
      if (op === 'add') {
        if (!videoId) throw new Error('Сейчас ничего не играет.');
        await call('browse/edit_playlist', { playlistId: arg.playlist.replace(/^VL/, ''), actions: [{ action: 'ACTION_ADD_VIDEO', addedVideoId: videoId, dedupeOption: 'DEDUPE_OPTION_SKIP' }] });
        return { done: true };
      }
      if (op === 'remove') throw new Error('Убрать песню из плейлиста YouTube Music можно только на его странице.');
      if (op === 'open') return { url: 'https://music.youtube.com/watch?list=' + arg.playlist.replace(/^VL/, '') };
      if (op === 'tracks') {
        const data = await call('browse', { browseId: arg.playlist });
        const items = [];
        const text = column => ((column && column.musicResponsiveListItemFlexColumnRenderer && column.musicResponsiveListItemFlexColumnRenderer.text && column.musicResponsiveListItemFlexColumnRenderer.text.runs) || []).map(r => r.text).join('');
        const walk = node => {
          if (!node || typeof node !== 'object') return;
          const item = node.musicResponsiveListItemRenderer;
          if (item) {
            const id = item.playlistItemData && item.playlistItemData.videoId;
            const columns = item.flexColumns || [];
            if (id && text(columns[0])) items.push({ id, title: text(columns[0]), artist: text(columns[1]) });
            return;
          }
          for (const key in node) walk(node[key]);
        };
        walk(data);
        return { items };
      }
      if (op === 'openTrack') return { url: 'https://music.youtube.com/watch?v=' + encodeURIComponent(arg.song) + '&list=' + arg.playlist.replace(/^VL/, '') };
      if (op === 'startTrack') return { started: location.pathname === '/watch' };
      if (op === 'start') return { started: location.pathname === '/watch' };
      throw new Error('Неизвестное действие.');
    })
    """#

    /// SoundCloud: api-v2 с токеном сайта из cookie и его client_id из уже сделанных сайтом запросов.
    nonisolated static let soundcloudJS = #"""
    (async (op, arg) => {
      const token = (document.cookie.match(/(?:^|; )oauth_token=([^;]+)/) || [])[1];
      if (!token) throw new Error('Войдите в SoundCloud на этой странице.');
      let clientId = (performance.getEntriesByType('resource').map(e => e.name).find(u => u.includes('api-v2.soundcloud.com') && u.includes('client_id=')) || '').replace(/.*client_id=([^&]+).*/, '$1');
      if (!clientId) {
        for (const s of [...document.scripts].map(s => s.src).filter(s => s.includes('sndcdn.com')).reverse()) {
          const m = (await (await fetch(s)).text()).match(/client_id:"([A-Za-z0-9]{20,})"/);
          if (m) { clientId = m[1]; break; }
        }
      }
      if (!clientId) throw new Error('SoundCloud не отдал ключ страницы. Обновите вкладку.');
      const call = async (path, method, body) => {
        const url = 'https://api-v2.soundcloud.com' + path + (path.includes('?') ? '&' : '?') + 'client_id=' + clientId;
        const r = await fetch(url, { method: method || 'GET', headers: Object.assign({ Authorization: 'OAuth ' + token }, body ? { 'Content-Type': 'application/json' } : {}), body: body ? JSON.stringify(body) : undefined });
        if (r.status === 401) throw new Error('Войдите в SoundCloud на этой странице.');
        if (!r.ok) throw new Error('SoundCloud ответил ' + r.status + '.');
        const text = await r.text(); return text ? JSON.parse(text) : {};
      };
      const me = await call('/me');
      const current = async () => {
        const link = document.querySelector('.playbackSoundBadge__titleLink');
        if (!link) throw new Error('Сейчас ничего не играет.');
        const track = await call('/resolve?url=' + encodeURIComponent(link.href.split('?')[0]));
        return track.id;
      };
      const likeButton = () => document.querySelector('.playControls .sc-button-like');
      if (op === 'state') { const b = likeButton(); return { liked: !!b && b.classList.contains('sc-button-selected') }; }
      if (op === 'like' || op === 'unlike') {
        const id = await current();
        await call('/users/' + me.id + '/track_likes/' + id, op === 'like' ? 'PUT' : 'DELETE');
        return { liked: op === 'like' };
      }
      const tracksOf = async id => ((await call('/playlists/' + id)).tracks || []).map(t => t.id);
      if (op === 'playlists') {
        const list = (await call('/users/' + me.id + '/playlists_without_albums?limit=50')).collection || [];
        let id = null;
        if (arg.withTrack) { try { id = await current(); } catch (e) {} }
        const items = [];
        for (const p of list.slice(0, 30)) {
          items.push({ id: String(p.id), name: p.title, count: p.track_count, contains: id ? (await tracksOf(p.id)).includes(id) : null, editable: true });
        }
        return { items };
      }
      if (op === 'add' || op === 'remove') {
        const id = await current();
        const ids = await tracksOf(arg.playlist);
        const next = op === 'add' ? (ids.includes(id) ? ids : ids.concat([id])) : ids.filter(x => x !== id);
        await call('/playlists/' + arg.playlist, 'PUT', { playlist: { tracks: next } });
        return { done: true };
      }
      if (op === 'tracks') {
        const list = (await call('/playlists/' + arg.playlist)).tracks || [];
        // Полностью SoundCloud отдаёт только первые песни, у остальных лишь номер: они дочитываются пачками.
        const known = {};
        list.filter(t => t.title).forEach(t => { known[t.id] = t; });
        const missing = list.filter(t => !t.title).map(t => t.id);
        for (let i = 0; i < missing.length && i < 450; i += 50) {
          const more = await call('/tracks?ids=' + missing.slice(i, i + 50).join(','));
          (Array.isArray(more) ? more : []).forEach(t => { known[t.id] = t; });
        }
        return { items: list.map(t => known[t.id]).filter(Boolean).map(t => ({ id: String(t.id), title: t.title, artist: (t.user && t.user.username) || '' })) };
      }
      if (op === 'openTrack') {
        const list = await call('/playlists/' + arg.playlist);
        const song = await call('/tracks/' + arg.song);
        return { url: song.permalink_url + '?in=' + new URL(list.permalink_url).pathname.slice(1) };
      }
      if (op === 'open') return { url: (await call('/playlists/' + arg.playlist)).permalink_url };
      if (op === 'start' || op === 'startTrack') {
        const button = [...document.querySelectorAll('.sc-button-play')].find(b => !b.closest('.playControls'));
        if (!button) return { started: false };
        if (!button.classList.contains('sc-button-pause')) button.click();
        return { started: true };
      }
      throw new Error('Неизвестное действие.');
    })
    """#
}
