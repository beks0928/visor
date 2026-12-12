import SwiftUI

/// Плейлисты, которые можно включить прямо из плеера. В отличие от меню «Добавить в плейлист»,
/// здесь все плейлисты: и свои, и те, на которые вы подписаны.
@MainActor @Observable
final class PlaylistLibrary {
    static let shared = PlaylistLibrary()

    struct Item: Identifiable, Equatable {
        let id: String
        let name: String
        let tracks: Int?
        let owner: String?
    }

    /// Песня внутри открытого плейлиста. `index`: её место в плейлисте, с единицы.
    struct Song: Identifiable, Equatable {
        let id: String
        let title: String
        let artist: String
        let index: Int
    }

    /// Плейлист, раскрытый до песен. nil: виден список плейлистов.
    private(set) var opened: Item?
    private(set) var songs: [Song] = []
    private(set) var songsLoading = false

    private(set) var items: [Item] = []
    private(set) var loading = false
    private(set) var message: String?
    private(set) var playingID: String?
    @ObservationIgnored private var loaded: (source: String, at: Date)?

    /// Список запоминается на 5 минут: открыть и закрыть экран не стоит запроса в сеть.
    func load(sourceID: String, force: Bool = false) async {
        if !force, let loaded, loaded.source == sourceID, Date().timeIntervalSince(loaded.at) < 300, !items.isEmpty { return }
        loading = true
        message = nil
        defer { loading = false }
        if sourceID == MediaSource.spotify.id {
            guard SpotifyConnect.shared.signedIn else {
                items = []
                message = String(localized: "Чтобы видеть плейлисты Spotify, войдите в Spotify (кнопка «Где играет»).")
                return
            }
            var all: [Item] = []
            var offset = 0
            // До 200 плейлистов, по 50 за запрос.
            while offset < 200 {
                guard let (code, data) = try? await SpotifyConnect.shared.call("GET", "/me/playlists?limit=50&offset=\(offset)", body: nil),
                      code == 200 else {
                    if all.isEmpty { message = String(localized: "Spotify не отдал список плейлистов. Попробуйте «Обновить».") }
                    break
                }
                let page = Self.parseSpotify(data)
                all += page
                if page.count < 50 { break }
                offset += 50
            }
            items = all
        } else if sourceID == MediaSource.appleMusic.id {
            let script = """
            tell application "Music" to set names to name of user playlists
            set AppleScript's text item delimiters to linefeed
            return names as text
            """
            let output = await Shell.run("/usr/bin/osascript", ["-e", script]) ?? ""
            items = Self.parseAppleNames(output)
            if items.isEmpty { message = String(localized: "В Музыке нет своих плейлистов, или Visor не получил доступ к Музыке.") }
        } else if let track = PlayerController.shared.nowPlaying, track.source.id == sourceID, WebMusic.service(track.source) != nil {
            switch await WebMusic.playlists(track, withTrack: false) {
            case .success(let lists):
                items = lists.map { Item(id: $0.id, name: $0.name, tracks: $0.count, owner: nil) }
                if items.isEmpty { message = String(localized: "Плейлистов пока нет.") }
            case .failure(let failure):
                items = []
                message = failure.text
            }
        } else {
            items = []
            message = String(localized: "Плейлисты включаются для Spotify, Музыки, Яндекс Музыки, YouTube Music и SoundCloud.")
        }
        loaded = (sourceID, Date())
    }

    func play(_ item: Item, sourceID: String) async {
        message = nil
        if let track = PlayerController.shared.nowPlaying, track.source.id == sourceID, WebMusic.service(track.source) != nil {
            if case .failure(let failure) = await WebMusic.play(track, playlist: item.id) { message = failure.text; return }
        } else if sourceID == MediaSource.spotify.id {
            await MusicSearchModel.launchInBackground(MediaSource.spotify.bundleID)
            let uri = "spotify:playlist:\(item.id)"
            _ = await Shell.run("/usr/bin/osascript", ["-e", "tell application \"Spotify\" to play track \(MusicSearchModel.quoted(uri))"])
        } else {
            await MusicSearchModel.launchInBackground(MediaSource.appleMusic.bundleID)
            let result = await Shell.run("/usr/bin/osascript", ["-e", "tell application \"Music\" to play playlist \(MusicSearchModel.quoted(item.name))\nreturn \"ok\""])
            if result?.contains("ok") != true { message = String(localized: "Музыка не включила «\(item.name)»."); return }
        }
        playingID = item.id
    }

    func close() {
        opened = nil
        songs = []
        message = nil
    }

    /// Раскрывает плейлист до песен, чтобы включить любую из них.
    func open(_ item: Item, sourceID: String) async {
        opened = item
        songs = []
        message = nil
        songsLoading = true
        defer { songsLoading = false }
        var found: [(id: String, title: String, artist: String)] = []
        if let track = PlayerController.shared.nowPlaying, track.source.id == sourceID, WebMusic.service(track.source) != nil {
            switch await WebMusic.tracks(track, playlist: item.id) {
            case .success(let list): found = list
            case .failure(let failure): message = failure.text
            }
        } else if sourceID == MediaSource.spotify.id {
            var offset = 0
            // До 500 песен, по 50 за запрос.
            while offset < 500 {
                guard let (code, data) = try? await SpotifyConnect.shared.call("GET", "/playlists/\(item.id)/items?limit=50&offset=\(offset)", body: nil),
                      code == 200, let page = Self.parseSpotifySongs(data) else {
                    if found.isEmpty { message = String(localized: "Spotify не отдал песни плейлиста. Попробуйте ещё раз.") }
                    break
                }
                found += page.songs
                if !page.hasNext { break }
                offset += 50
            }
        } else if sourceID == MediaSource.appleMusic.id {
            let script = """
            tell application "Music"
                set p to playlist \(MusicSearchModel.quoted(item.name))
                set AppleScript's text item delimiters to linefeed
                return ((name of tracks of p) as text) & linefeed & (character id 31) & linefeed & ((artist of tracks of p) as text)
            end tell
            """
            found = Self.parseAppleSongs(await Shell.run("/usr/bin/osascript", ["-e", script]) ?? "")
        }
        // Пока шла загрузка, могли открыть другой плейлист или вернуться к списку.
        guard opened == item else { return }
        songs = found.enumerated().map { Song(id: $1.id, title: $1.title, artist: $1.artist, index: $0 + 1) }
        if songs.isEmpty, message == nil { message = String(localized: "В плейлисте нет песен, или сервис их не отдал.") }
    }

    /// Включает выбранную песню. Плейлист остаётся очередью: после неё идут его следующие песни.
    func play(_ song: Song, in item: Item, sourceID: String) async {
        message = nil
        if let track = PlayerController.shared.nowPlaying, track.source.id == sourceID, WebMusic.service(track.source) != nil {
            if case .failure(let failure) = await WebMusic.play(track, playlist: item.id, song: song.id) { message = failure.text; return }
        } else if sourceID == MediaSource.spotify.id {
            await MusicSearchModel.launchInBackground(MediaSource.spotify.bundleID)
            let script = "tell application \"Spotify\" to play track \(MusicSearchModel.quoted("spotify:track:\(song.id)")) in context \(MusicSearchModel.quoted("spotify:playlist:\(item.id)"))"
            _ = await Shell.run("/usr/bin/osascript", ["-e", script])
        } else {
            await MusicSearchModel.launchInBackground(MediaSource.appleMusic.bundleID)
            let result = await Shell.run("/usr/bin/osascript", ["-e", "tell application \"Music\" to play track \(song.index) of playlist \(MusicSearchModel.quoted(item.name))\nreturn \"ok\""])
            if result?.contains("ok") != true { message = String(localized: "Музыка не включила «\(song.title)»."); return }
        }
        playingID = item.id
    }

    /// Песни из ответа `GET /playlists/{id}/items`. Подкасты и удалённые песни без номера пропускаются.
    nonisolated static func parseSpotifySongs(_ data: Data) -> (songs: [(id: String, title: String, artist: String)], hasNext: Bool)? {
        guard let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let items = object["items"] as? [[String: Any]] else { return nil }
        let songs = items.compactMap { entry -> (id: String, title: String, artist: String)? in
            guard let item = (entry["item"] ?? entry["track"]) as? [String: Any], let id = item["id"] as? String,
                  let title = item["name"] as? String, !title.isEmpty, (item["type"] as? String ?? "track") == "track" else { return nil }
            let artist = (item["artists"] as? [[String: Any]])?.compactMap { $0["name"] as? String }.joined(separator: ", ") ?? ""
            return (id, title, artist)
        }
        return (songs, object["next"] is String)
    }

    /// Ответ Музыки: названия построчно, строка с символом 31, артисты построчно. Номер песни у Музыки это её место в плейлисте.
    nonisolated static func parseAppleSongs(_ text: String) -> [(id: String, title: String, artist: String)] {
        let halves = text.components(separatedBy: "\n\u{1F}\n")
        guard let first = halves.first else { return [] }
        let names = first.components(separatedBy: "\n")
        let artists = halves.count > 1 ? halves[1].components(separatedBy: "\n") : []
        return names.enumerated().compactMap { index, name in
            let title = name.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !title.isEmpty else { return nil }
            return (String(index + 1), title, index < artists.count ? artists[index].trimmingCharacters(in: .whitespacesAndNewlines) : "")
        }
    }

    /// Ответ `/me/playlists`. Число песен Spotify отдаёт в `items.total` (раньше в `tracks.total`).
    nonisolated static func parseSpotify(_ data: Data) -> [Item] {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let list = root["items"] as? [[String: Any]] else { return [] }
        return list.compactMap { entry in
            guard let id = entry["id"] as? String, let name = entry["name"] as? String else { return nil }
            let total = ((entry["items"] as? [String: Any])?["total"] as? Int) ?? ((entry["tracks"] as? [String: Any])?["total"] as? Int)
            let owner = (entry["owner"] as? [String: Any])?["display_name"] as? String
            return Item(id: id, name: name, tracks: total, owner: owner)
        }
    }

    nonisolated static func parseAppleNames(_ text: String) -> [Item] {
        text.split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
            .map { Item(id: $0, name: $0, tracks: nil, owner: nil) }
    }
}

/// Экран плейлистов на месте плеера. Одно место для всего: нажатие на плейлист включает его,
/// кнопка справа добавляет играющую песню в плейлист или убирает её оттуда.
struct PlaylistsScreen: View {
    let player: PlayerController
    let sourceID: String
    var library: PlaylistLibrary = .shared
    var actions: TrackActions = .shared

    private var track: NowPlaying? {
        guard let track = player.nowPlaying, actions.supports(track) else { return nil }
        return track
    }

    var body: some View {
        VStack(spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                if let opened = library.opened {
                    Button { library.close() } label: {
                        Image(systemName: "chevron.left").font(.system(size: 12, weight: .semibold)).frame(width: 28, height: 28)
                            .background(Palette.hover, in: Circle()).contentShape(Circle())
                    }
                    .buttonStyle(PressStyle())
                    .hint(String(localized: "К плейлистам"), nil)
                    Text(opened.name).font(.system(size: 15, weight: .semibold)).lineLimit(1)
                    if !library.songs.isEmpty {
                        Text("\(library.songs.count) \(Self.songs(library.songs.count))").font(.system(size: 11.5)).foregroundStyle(Palette.muted)
                    }
                } else {
                    Text("Плейлисты").font(.system(size: 15, weight: .semibold))
                    if let track {
                        Text(summary(track)).font(.system(size: 11.5)).foregroundStyle(Palette.muted).lineLimit(1)
                    }
                }
                Spacer()
                Button("Обновить") {
                    Task {
                        await library.load(sourceID: sourceID, force: true)
                        if let track { await actions.loadPlaylists(for: track, force: true) }
                    }
                }
                .font(.system(size: 12)).disabled(library.loading)
                .opacity(library.opened == nil ? 1 : 0).allowsHitTesting(library.opened == nil)
                .hint(String(localized: "Обновить список"), String(localized: "Перечитать плейлисты и то, в каких из них есть песня."))
                Button {
                    library.close()
                    player.showPlaylists = false
                } label: {
                    Image(systemName: "xmark").font(.system(size: 12, weight: .semibold)).frame(width: 28, height: 28)
                        .background(Palette.hover, in: Circle()).contentShape(Circle())
                }
                .buttonStyle(PressStyle())
                .hint(String(localized: "Назад к плееру"), nil, keys: ["Esc"])
            }
            if let opened = library.opened {
                if library.songsLoading {
                    ProgressView().controlSize(.small).frame(maxHeight: .infinity)
                } else if library.songs.isEmpty {
                    Text(library.message ?? String(localized: "Песен нет."))
                        .font(.system(size: 12)).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
                        .frame(maxWidth: 420, maxHeight: .infinity)
                } else {
                    VScroll {
                        LazyVGrid(columns: [GridItem(.flexible(), spacing: 6), GridItem(.flexible(), spacing: 6)], spacing: 6) {
                            ForEach(library.songs) { songRow($0, in: opened) }
                        }
                    }
                }
            } else if library.loading && library.items.isEmpty {
                ProgressView().controlSize(.small).frame(maxHeight: .infinity)
            } else if library.items.isEmpty {
                Text(library.message ?? String(localized: "Плейлистов нет."))
                    .font(.system(size: 12)).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
                    .frame(maxWidth: 420, maxHeight: .infinity)
            } else {
                VScroll {
                    LazyVGrid(columns: [GridItem(.flexible(), spacing: 6), GridItem(.flexible(), spacing: 6)], spacing: 6) {
                        ForEach(library.items) { row($0) }
                    }
                }
            }
            if let message = library.message ?? actions.message, !library.items.isEmpty, library.opened == nil || !library.songs.isEmpty {
                Text(message).font(.system(size: 11)).foregroundStyle(Palette.muted).lineLimit(2)
            }
        }
        .padding(.horizontal, 6)
        .task { await library.load(sourceID: sourceID) }
        .task(id: track?.trackKey) { if let track { await actions.loadPlaylists(for: track) } }
    }

    private func summary(_ track: NowPlaying) -> String {
        let count = actions.playlists.filter { actions.contains(track, in: $0) }.count
        return count == 0 ? String(localized: "«\(track.title)» ещё ни в одном") : String(localized: "«\(track.title)» есть в \(count)")
    }

    private func row(_ item: PlaylistLibrary.Item) -> some View {
        let current = library.playingID == item.id
        return HStack(spacing: 0) {
            Button {
                Task {
                    await library.play(item, sourceID: sourceID)
                    if library.message == nil { player.showPlaylists = false }
                }
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: current ? "speaker.wave.2.fill" : "play.fill")
                        .font(.system(size: 11)).foregroundStyle(current ? Palette.good : Palette.muted).frame(width: 18)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(item.name).font(.system(size: 12.5, weight: .medium)).lineLimit(1)
                        if let detail = Self.detail(item) {
                            Text(detail).font(.system(size: 10.5)).foregroundStyle(Palette.muted).lineLimit(1)
                        }
                    }
                    Spacer(minLength: 0)
                }
                .padding(.leading, 10)
                .frame(maxWidth: .infinity, minHeight: 40, alignment: .leading)
                .contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .hint(String(localized: "Включить «\(item.name)»"), String(localized: "Плейлист заиграет с начала."))
            Button {
                Task { await library.open(item, sourceID: sourceID) }
            } label: {
                Image(systemName: "list.bullet").font(.system(size: 13)).foregroundStyle(Palette.muted)
                    .frame(width: 34, height: 40).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .hint(String(localized: "Песни плейлиста"), String(localized: "Открыть «\(item.name)» и включить любую песню из него."))
            songToggle(item)
        }
        .background(RoundedRectangle(cornerRadius: 10).fill(Palette.card))
    }

    /// Строка песни в раскрытом плейлисте: нажатие включает именно её.
    private func songRow(_ song: PlaylistLibrary.Song, in item: PlaylistLibrary.Item) -> some View {
        let current = player.nowPlaying?.title == song.title && player.nowPlaying?.source.id == sourceID
        return Button {
            Task {
                await library.play(song, in: item, sourceID: sourceID)
                if library.message == nil {
                    library.close()
                    player.showPlaylists = false
                }
            }
        } label: {
            HStack(spacing: 10) {
                Group {
                    if current {
                        Image(systemName: "speaker.wave.2.fill").font(.system(size: 11)).foregroundStyle(Palette.good)
                    } else {
                        Text("\(song.index)").font(.system(size: 11).monospacedDigit()).foregroundStyle(Palette.muted)
                    }
                }
                .frame(width: 24)
                VStack(alignment: .leading, spacing: 1) {
                    Text(song.title).font(.system(size: 12.5, weight: .medium)).lineLimit(1)
                    if !song.artist.isEmpty {
                        Text(song.artist).font(.system(size: 10.5)).foregroundStyle(Palette.muted).lineLimit(1)
                    }
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8)
            .frame(maxWidth: .infinity, minHeight: 40, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 10).fill(Palette.card))
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .hint(String(localized: "Включить «\(song.title)»"), String(localized: "Дальше пойдут следующие песни плейлиста."))
    }

    /// Добавить или убрать играющую песню. Только в своих и общих плейлистах: в чужие Spotify писать не даёт.
    @ViewBuilder
    private func songToggle(_ item: PlaylistLibrary.Item) -> some View {
        if let track, let ref = actions.playlists.first(where: { $0.id == item.id }) {
            let inside = actions.contains(track, in: ref)
            let removable = actions.canRemove(track)
            Button {
                Task {
                    if inside { await actions.remove(track, from: ref) } else { await actions.add(track, to: ref) }
                }
            } label: {
                Image(systemName: inside ? "checkmark.circle.fill" : "plus.circle")
                    .font(.system(size: 15))
                    .foregroundStyle(inside ? Palette.good : Palette.muted)
                    .frame(width: 38, height: 40)
                    .contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .disabled(actions.busy || (inside && !removable))
            .hint(inside ? String(localized: "Убрать песню") : String(localized: "Добавить песню"),
                  inside ? String(localized: "«\(track.title)» уже в «\(item.name)». Нажмите, чтобы убрать.") : String(localized: "Добавить «\(track.title)» в «\(item.name)»."))
        }
    }

    nonisolated static func detail(_ item: PlaylistLibrary.Item) -> String? {
        let parts = [item.tracks.map { "\($0) \(songs($0))" }, item.owner].compactMap { $0 }
        return parts.isEmpty ? nil : parts.joined(separator: " · ")
    }

    nonisolated static func songs(_ n: Int) -> String {
        guard L10n.russian else { return n == 1 ? "song" : "songs" }
        let mod10 = n % 10, mod100 = n % 100
        if mod10 == 1 && mod100 != 11 { return "песня" }
        if (2...4).contains(mod10) && !(12...14).contains(mod100) { return "песни" }
        return "песен"
    }
}
