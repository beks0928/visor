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
                message = "Чтобы видеть плейлисты Spotify, войдите в Spotify (кнопка «Где играет»)."
                return
            }
            var all: [Item] = []
            var offset = 0
            // До 200 плейлистов, по 50 за запрос.
            while offset < 200 {
                guard let (code, data) = try? await SpotifyConnect.shared.call("GET", "/me/playlists?limit=50&offset=\(offset)", body: nil),
                      code == 200 else {
                    if all.isEmpty { message = "Spotify не отдал список плейлистов. Попробуйте «Обновить»." }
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
            if items.isEmpty { message = "В Музыке нет своих плейлистов, или Visor не получил доступ к Музыке." }
        } else if let track = PlayerController.shared.nowPlaying, track.source.id == sourceID, WebMusic.service(track.source) != nil {
            switch await WebMusic.playlists(track, withTrack: false) {
            case .success(let lists):
                items = lists.map { Item(id: $0.id, name: $0.name, tracks: $0.count, owner: nil) }
                if items.isEmpty { message = "Плейлистов пока нет." }
            case .failure(let failure):
                items = []
                message = failure.text
            }
        } else {
            items = []
            message = "Плейлисты включаются для Spotify, Музыки, Яндекс Музыки, YouTube Music и SoundCloud."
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
            if result?.contains("ok") != true { message = "Музыка не включила «\(item.name)»."; return }
        }
        playingID = item.id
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
                Text("Плейлисты").font(.system(size: 15, weight: .semibold))
                if let track {
                    Text(summary(track)).font(.system(size: 11.5)).foregroundStyle(Palette.muted).lineLimit(1)
                }
                Spacer()
                Button("Обновить") {
                    Task {
                        await library.load(sourceID: sourceID, force: true)
                        if let track { await actions.loadPlaylists(for: track, force: true) }
                    }
                }
                .font(.system(size: 12)).disabled(library.loading)
                .hint("Обновить список", "Перечитать плейлисты и то, в каких из них есть песня.")
                Button { player.showPlaylists = false } label: {
                    Image(systemName: "xmark").font(.system(size: 12, weight: .semibold)).frame(width: 28, height: 28)
                        .background(Palette.hover, in: Circle()).contentShape(Circle())
                }
                .buttonStyle(PressStyle())
                .hint("Назад к плееру", nil, keys: ["Esc"])
            }
            if library.loading && library.items.isEmpty {
                ProgressView().controlSize(.small).frame(maxHeight: .infinity)
            } else if library.items.isEmpty {
                Text(library.message ?? "Плейлистов нет.")
                    .font(.system(size: 12)).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
                    .frame(maxWidth: 420, maxHeight: .infinity)
            } else {
                VScroll {
                    LazyVGrid(columns: [GridItem(.flexible(), spacing: 6), GridItem(.flexible(), spacing: 6)], spacing: 6) {
                        ForEach(library.items) { row($0) }
                    }
                }
            }
            if let message = library.message ?? actions.message, !library.items.isEmpty {
                Text(message).font(.system(size: 11)).foregroundStyle(Palette.muted).lineLimit(2)
            }
        }
        .padding(.horizontal, 6)
        .task { await library.load(sourceID: sourceID) }
        .task(id: track?.trackKey) { if let track { await actions.loadPlaylists(for: track) } }
    }

    private func summary(_ track: NowPlaying) -> String {
        let count = actions.playlists.filter { actions.contains(track, in: $0) }.count
        return count == 0 ? "«\(track.title)» ещё ни в одном" : "«\(track.title)» есть в \(count)"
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
            .hint("Включить «\(item.name)»", "Плейлист заиграет с начала.")
            songToggle(item)
        }
        .background(RoundedRectangle(cornerRadius: 10).fill(Palette.card))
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
            .hint(inside ? "Убрать песню" : "Добавить песню",
                  inside ? "«\(track.title)» уже в «\(item.name)». Нажмите, чтобы убрать." : "Добавить «\(track.title)» в «\(item.name)».")
        }
    }

    nonisolated static func detail(_ item: PlaylistLibrary.Item) -> String? {
        let parts = [item.tracks.map { "\($0) \(songs($0))" }, item.owner].compactMap { $0 }
        return parts.isEmpty ? nil : parts.joined(separator: " · ")
    }

    nonisolated static func songs(_ n: Int) -> String {
        let mod10 = n % 10, mod100 = n % 100
        if mod10 == 1 && mod100 != 11 { return "песня" }
        if (2...4).contains(mod10) && !(12...14).contains(mod100) { return "песни" }
        return "песен"
    }
}
