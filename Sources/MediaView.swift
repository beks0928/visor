import AppKit
import SwiftUI

enum MediaSub: String, CaseIterable, Identifiable {
    case player, web, teleprompter, notes

    var id: String { rawValue }

    var title: String {
        switch self {
        case .player: String(localized: "Плеер")
        case .web: String(localized: "В Visor")
        case .teleprompter: String(localized: "Телесуфлёр")
        case .notes: String(localized: "Заметки")
        }
    }
}

/// Вкладка «Медиа»: плеер, телесуфлёр и заметки.
struct MediaPage: View {
    let model: IslandModel
    var player: PlayerController = .shared
    var teleprompter: TeleprompterStore = .shared
    var notes: NotesStore = .shared
    var search: MusicSearchModel = .shared
    private var sub: MediaSub { model.mediaSub }

    init(model: IslandModel, player: PlayerController = .shared, teleprompter: TeleprompterStore = .shared,
         notes: NotesStore = .shared, search: MusicSearchModel = .shared, start: MediaSub? = nil) {
        self.model = model
        self.player = player
        self.teleprompter = teleprompter
        self.notes = notes
        self.search = search
        if let start { model.mediaSub = start }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 2) {
                ForEach(MediaSub.allCases) { item in
                    Button { model.mediaSub = item } label: {
                        Text(item.title)
                            .font(.system(size: 12.5))
                            .foregroundStyle(sub == item ? Palette.text : Palette.muted)
                            .padding(.horizontal, 12)
                            .frame(height: 26)
                            .background(sub == item ? Palette.selected : .clear, in: Capsule())
                            .contentShape(Capsule())
                    }
                    .buttonStyle(.plain)
                }
                if sub == .player {
                    Spacer(minLength: 12)
                    PlayerSearchField(model: search)
                }
            }
            switch sub {
            case .player: PlayerPanel(player: player, model: model)
            case .web: WebPlayerPanel()
            case .teleprompter: TeleprompterPanel(model: model, store: teleprompter)
            case .notes: NotesPanel(model: model, store: notes)
            }
        }
        .overlay(alignment: .topTrailing) {
            if sub == .player, search.isOpen {
                PlayerSearchDropdown(model: search).padding(.top, 34)
            }
        }
    }
}

/// Круглая кнопка с иконкой: нажимается вся окружность, а не только рисунок.
struct RoundIconButton: View {
    let symbol: String
    var size: CGFloat = 34
    var filled = false
    var tint: Color = .white
    /// Цвет круга у главной кнопки и цвет значка на нём.
    var fill: Color = Palette.accent
    var glyph: Color = .black
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: size * 0.4, weight: .semibold))
                .foregroundStyle(filled ? glyph : tint)
                .frame(width: size, height: size)
                .background(Circle().fill(filled ? fill : Palette.hover))
                .contentShape(Circle())
        }
        .buttonStyle(PressStyle())
    }
}

/// Нажатие чуть уменьшает кнопку: видно, что клик принят.
struct PressStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? 0.93 : 1)
            .opacity(configuration.isPressed ? 0.85 : 1)
            .animation(.easeOut(duration: 0.12), value: configuration.isPressed)
    }
}

// MARK: Плеер

struct PlayerPanel: View {
    let player: PlayerController
    var model: IslandModel?

    /// Сервис без приложения играет в окне Visor: открывается вкладка «В Visor» и там нужный сайт.
    private func openInVisor(_ service: WebService2) {
        WebPlayer.shared.open(service)
        model?.mediaSub = .web
    }

    /// Подсказка для открытого приложения: нет доступа или ничего не играет. Показывается над списком сервисов.
    @ViewBuilder
    private var appStatus: some View {
        if let denied = player.deniedApp {
            VStack(spacing: 6) {
                Text("Visor не видит \(denied.name)").font(.system(size: 14, weight: .semibold))
                Text("macOS не разрешила Visor читать, что играет. Откройте «Автоматизация», найдите Visor и включите «\(denied.name == "Apple Music" ? String(localized: "Музыка") : denied.name)». Если Visor там нет, закройте и снова откройте \(denied.name).")
                    .font(.system(size: 12)).foregroundStyle(Palette.muted).multilineTextAlignment(.center).frame(maxWidth: 460)
                Button("Открыть «Автоматизацию»") { PlayerController.openAutomationSettings() }
                    .buttonStyle(VisorButtonStyle(kind: .primary))
                    .hint(String(localized: "Системные настройки"), String(localized: "Конфиденциальность и безопасность → Автоматизация → Visor."))
            }
            .padding(12).frame(maxWidth: 520).background(RoundedRectangle(cornerRadius: 12).fill(Palette.card))
        } else if let idle = player.idleApps.first {
            VStack(spacing: 6) {
                Text("\(idle.name) открыта, но ничего не играет").font(.system(size: 14, weight: .semibold))
                Text("Включите песню в \(idle.name) или нажмите кнопку ниже: трек, обложка и кнопки появятся здесь сами.")
                    .font(.system(size: 12)).foregroundStyle(Palette.muted).multilineTextAlignment(.center).frame(maxWidth: 460)
                Button("Включить музыку") { Task { await player.startPlaying(idle) } }
                    .buttonStyle(VisorButtonStyle(kind: .primary))
                    .hint(String(localized: "Включить музыку"), String(localized: "Заиграет то, что играло последним, или ваша медиатека."), keys: [String(localized: "Пробел")])
            }
            .padding(12).frame(maxWidth: 520).background(RoundedRectangle(cornerRadius: 12).fill(Palette.card))
        }
    }

    /// Выбранный сервис ещё не играет: где включить песню. Без этого плеер показывал бы прежний сервис на паузе.
    @ViewBuilder
    private var waitingCard: some View {
        if let app = player.waitingApp {
            let installed = app.installedURL != nil
            VStack(spacing: 6) {
                Text("\(app.name): пока ничего не играет").font(.system(size: 14, weight: .semibold))
                Text(installed || app.web == nil ? String(localized: "Включите песню там: трек, обложка и кнопки появятся здесь сами.")
                                                 : String(localized: "Включите песню в окне «В Visor»: трек, обложка и кнопки появятся здесь сами."))
                    .font(.system(size: 12)).foregroundStyle(Palette.muted).multilineTextAlignment(.center).frame(maxWidth: 460)
                Button(installed ? String(localized: "Открыть \(app.name)") : (app.web != nil ? String(localized: "Открыть в Visor") : String(localized: "Открыть сайт"))) {
                    app.open(onWeb: openInVisor)
                }
                .buttonStyle(VisorButtonStyle(kind: .primary))
            }
            .padding(12).frame(maxWidth: 520).background(RoundedRectangle(cornerRadius: 12).fill(Palette.card))
        }
    }

    private var sources: some View {
        VStack(spacing: 10) {
            waitingCard
            appStatus
            Text(player.waitingApp != nil ? String(localized: "Или выберите другой сервис")
                 : player.nowPlaying == nil ? String(localized: "Ничего не играет") : String(localized: "Выберите, откуда играть")).font(.system(size: 17, weight: .semibold))
            Text("Visor показывает трек из запущенного приложения. Поддерживаются эти сервисы: откройте любой и включите музыку.")
                .font(.system(size: 12.5)).foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center).frame(maxWidth: 440)
            HStack(spacing: 10) {
                ForEach(MusicApp.all) { app in MusicAppButton(app: app, onOpenWeb: openInVisor) }
            }
            .padding(.top, 4)
            Text("Нет приложения на Mac: сервис откроется в окне Visor, вкладка «В Visor», войдите там в аккаунт. В Mac App Store этих сервисов нет.")
                .font(.system(size: 11)).foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center).frame(maxWidth: 440)
            if !SpotifyConnect.shared.signedIn {
                // Без входа Visor не знает, что играет на телефоне.
                Text("Играете на телефоне? Войдите в Spotify: песня с телефона появится здесь, а кнопка «Играть здесь» перенесёт её на Mac с того же места.")
                    .font(.system(size: 11)).foregroundStyle(Palette.muted)
                    .multilineTextAlignment(.center).frame(maxWidth: 440)
                Button("Подключить Spotify") { player.showDevices = true }.font(.system(size: 12))
            }
            if player.nowPlaying != nil {
                Button("Назад к плееру") { player.showSources = false }.font(.system(size: 12))
            }
            if let failure = player.failure, player.nowPlaying == nil, player.deniedApp == nil {
                Text(failure).font(.system(size: 11.5)).foregroundStyle(AgentState.waiting.color)
            }
        }
    }

    var body: some View {
        Group {
            if player.showDevices { DevicesScreen(player: player) } else if player.showPlaylists, let id = player.nowPlaying?.source.id {
                PlaylistsScreen(player: player, sourceID: id)
            } else if player.showSources || player.nowPlaying == nil { sources } else if let track = player.nowPlaying { playing(track) }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .onAppear { player.panelVisible = true }
        .onDisappear {
            player.panelVisible = false
            IslandController.shared.setLyricsExpanded(false)
            IslandController.shared.setCoverExpanded(false)
        }
        .task {
            while !Task.isCancelled {
                await player.refresh()
                try? await Task.sleep(for: .seconds(2))
            }
        }
    }

    // MARK: Играет

    private func playing(_ track: NowPlaying) -> some View {
        Group {
            if player.showLyrics { lyricsScreen(track) } else if player.showCover { coverScreen(track) } else { layout(track) }
        }
        .animation(.easeOut(duration: 0.2), value: player.showCover)
        .onChange(of: player.showCover) { _, shown in IslandController.shared.setCoverExpanded(shown) }
        .onDisappear { player.showCover = false }
        .onChange(of: player.nowPlaying?.trackKey, initial: true) { _, _ in
            if player.showLyrics { LyricsStore.shared.ensure(for: track) }
        }
        .onChange(of: player.showLyrics) { _, shown in
            if shown { LyricsStore.shared.ensure(for: track) } else { IslandController.shared.setLyricsExpanded(false) }
        }
    }

    /// Текст песни на всю вкладку: крупно по центру, звучащая строка подсвечена.
    private func lyricsScreen(_ track: NowPlaying) -> some View {
        VStack(spacing: 8) {
            HStack(spacing: 10) {
                CoverArt(image: player.cover, size: 40)
                VStack(alignment: .leading, spacing: 1) {
                    Text(track.title).font(.system(size: 14, weight: .semibold)).lineLimit(1)
                    Text(track.device.map { String(localized: "\(track.artist) · на «\($0)»") } ?? track.artist)
                        .font(.system(size: 11.5)).foregroundStyle(Palette.muted).lineLimit(1)
                }
                Spacer()
                if LyricsStore.shared.isSynced { LyricsNudge(track: track) }
                Button { IslandController.shared.setLyricsExpanded(!(model?.lyricsExpanded ?? false)) } label: {
                    Image(systemName: (model?.lyricsExpanded ?? false) ? "arrow.down.right.and.arrow.up.left" : "arrow.up.left.and.arrow.down.right")
                        .font(.system(size: 12, weight: .semibold)).frame(width: 28, height: 28)
                        .background(Palette.hover, in: Circle()).contentShape(Circle())
                }
                .buttonStyle(PressStyle())
                .hint((model?.lyricsExpanded ?? false) ? String(localized: "Свернуть окно") : String(localized: "Развернуть текст на весь экран"))
                Button {
                    IslandController.shared.setLyricsExpanded(false)
                    player.showLyrics = false
                } label: {
                    Image(systemName: "xmark").font(.system(size: 12, weight: .semibold)).frame(width: 28, height: 28)
                        .background(Palette.hover, in: Circle()).contentShape(Circle())
                }
                .buttonStyle(PressStyle())
            }
            LyricsView(track: track, size: (model?.lyricsExpanded ?? false) ? 32 : 24, centered: true)
        }
        .padding(.horizontal, 6)
    }

    /// Другой вид песни: сверху название и артист, под ними крупная обложка, окно острова выше обычного.
    /// Нажатие на обложку возвращает обычный вид.
    private func coverScreen(_ track: NowPlaying) -> some View {
        GeometryReader { geometry in
            VStack(spacing: 12) {
                VStack(spacing: 2) {
                    Text(track.title).font(.system(size: 22, weight: .semibold)).lineLimit(1)
                    if !track.artist.isEmpty {
                        Text(track.artist).font(.system(size: 14.5)).foregroundStyle(Palette.muted).lineLimit(1)
                    }
                }
                .frame(maxWidth: .infinity)
                CoverArt(image: player.cover, size: max(140, min(340, geometry.size.height - 150)))
                    .contentShape(Rectangle())
                    .onTapGesture { player.showCover = false }
                    .hint(String(localized: "Вернуться к обычному виду"))
                TrackActionBar(track: track)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            // Явная кнопка выхода: раньше вернуться можно было только нажатием на обложку.
            .overlay(alignment: .topTrailing) {
                Button { player.showCover = false } label: {
                    Image(systemName: "xmark").font(.system(size: 12, weight: .semibold)).frame(width: 28, height: 28)
                        .background(Palette.hover, in: Circle()).contentShape(Circle())
                }
                .buttonStyle(PressStyle())
                .hint(String(localized: "Закрыть"), nil, keys: ["Esc"])
            }
        }
        .padding(.horizontal, 6)
    }

    private func layout(_ track: NowPlaying) -> some View {
        HStack(alignment: .center, spacing: 28) {
            CoverArt(image: player.cover, size: 200)
                .contentShape(Rectangle())
                .onTapGesture { player.showCover = true }
                .hint(String(localized: "Открыть обложку"))
            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 0) {
                    sourceLabel(track.source)
                    Spacer(minLength: 8)
                    LikeButton(track: track)
                }
                Text(track.title)
                    .font(.system(size: 24, weight: .semibold))
                    .lineLimit(2)
                    .padding(.top, 10)
                if !track.artist.isEmpty { artistRow(track) }
                if !track.album.isEmpty {
                    Text(track.album).font(.system(size: 12)).foregroundStyle(Palette.muted).lineLimit(1).padding(.top, 6)
                }
                if let device = track.device { deviceRow(device) } else if track.source.id == MediaSource.spotify.id { syncRow }
                // Итог лайка или добавления в плейлист: гаснет сам.
                if let note = TrackActions.shared.message, !TrackActions.shared.needsLogin {
                    Text(note).font(.system(size: 11)).foregroundStyle(Palette.muted).lineLimit(3)
                        .fixedSize(horizontal: false, vertical: true).padding(.top, 6)
                }
                Spacer(minLength: 12)
                if track.canSeek {
                    SeekBar(track: track) { seconds in player.seek(to: seconds) }
                }
                controls(track.source, isPlaying: track.isPlaying, controllable: track.controllable)
                    .frame(maxWidth: .infinity)
                    .padding(.top, track.canSeek ? 6 : 0)
                if !track.controllable {
                    Text("Название взято из заголовка вкладки. Кнопки появятся, когда песня заиграет: тогда её видит macOS.")
                        .font(.system(size: 11)).foregroundStyle(Palette.muted).padding(.top, 6)
                }
                if let failure = player.failure {
                    Text(failure).font(.system(size: 11)).foregroundStyle(AgentState.waiting.color).padding(.top, 6)
                }
            }
            .frame(width: 360, height: 200, alignment: .leading)
        }
        .animation(.easeOut(duration: 0.25), value: player.cover == nil)
    }

    /// Песня играет на другом устройстве аккаунта (телефон): её можно перенести на этот Mac с того же места.
    @ViewBuilder private func deviceRow(_ device: String) -> some View {
        HStack(spacing: 8) {
            Image(systemName: "iphone").font(.system(size: 11)).foregroundStyle(MediaSource.spotify.color)
            Text("Играет на «\(device)»").font(.system(size: 11.5)).foregroundStyle(Palette.muted).lineLimit(1)
            Button {
                Task {
                    await SpotifyConnect.shared.playHere()
                    await player.refresh()
                }
            } label: {
                Text(SpotifyConnect.shared.busy ? String(localized: "Переношу…") : String(localized: "Играть здесь")).font(.system(size: 11, weight: .medium))
                    .padding(.horizontal, 9).frame(height: 22)
                    .background(MediaSource.spotify.color, in: Capsule()).foregroundStyle(.black)
            }
            .buttonStyle(PressStyle())
            .disabled(SpotifyConnect.shared.busy)
        }
        .padding(.top, 8)
        if let volume = player.nowPlaying?.deviceVolume {
            DeviceVolume(percent: volume).padding(.top, 6)
        } else {
            // Клавиши громкости меняют звук Mac, а не телефона; Spotify не даёт менять громкость iPhone издалека.
            Text("Громкость меняется на самом «\(device)»").font(.system(size: 11)).foregroundStyle(Palette.muted).lineLimit(1).padding(.top, 4)
        }
    }

    /// Песня на Mac, а Spotify не отдаёт плеер аккаунта: пишем, почему телефон не виден, и даём войти заново.
    @ViewBuilder private var syncRow: some View {
        let connect = SpotifyConnect.shared
        if !connect.signedIn || connect.syncStatus != nil {
            HStack(spacing: 8) {
                Image(systemName: "iphone.slash").font(.system(size: 11)).foregroundStyle(AgentState.waiting.color)
                Text(connect.signedIn ? (connect.syncStatus ?? "") : String(localized: "Телефон не виден: войдите в Spotify."))
                    .font(.system(size: 11)).foregroundStyle(AgentState.waiting.color).lineLimit(2)
                Button { Task { await connect.signIn() } } label: {
                    Text(connect.busy ? String(localized: "Жду входа…") : String(localized: "Войти")).font(.system(size: 11, weight: .medium))
                        .padding(.horizontal, 9).frame(height: 22)
                        .background(MediaSource.spotify.color, in: Capsule()).foregroundStyle(.black)
                }
                .buttonStyle(PressStyle())
                .disabled(connect.busy)
            }
            .padding(.top, 8)
        }
    }

    private func sourceLabel(_ source: MediaSource) -> some View {
        HStack(spacing: 7) {
            Group {
                if let icon = player.sourceIcon {
                    Image(nsImage: icon).resizable().scaledToFit()
                } else {
                    Circle().fill(source.color)
                }
            }
            .frame(width: 16, height: 16)
            .clipShape(RoundedRectangle(cornerRadius: 4))
            Text(source.name).font(.system(size: 12, weight: .medium)).foregroundStyle(Palette.muted)
            Button { player.showSources = true } label: {
                Label("Сменить", systemImage: "arrow.left.arrow.right").font(.system(size: 10.5)).foregroundStyle(Palette.muted)
                    .padding(.horizontal, 7).frame(height: 20).background(Palette.hover, in: Capsule())
            }
            .buttonStyle(PressStyle())
        }
    }

    private func artistRow(_ track: NowPlaying) -> some View {
        HStack(spacing: 9) {
            Group {
                if let avatar = player.avatar {
                    Image(nsImage: avatar).resizable().scaledToFill()
                } else {
                    Text(String(track.artist.prefix(1)).uppercased())
                        .font(.system(size: 12, weight: .semibold)).foregroundStyle(Palette.muted)
                        .frame(maxWidth: .infinity, maxHeight: .infinity).background(Palette.card)
                }
            }
            .frame(width: 28, height: 28)
            .clipShape(Circle())
            .overlay(Circle().stroke(Color.white.opacity(0.1)))
            Text(track.artist).font(.system(size: 15)).foregroundStyle(Color(white: 0.82)).lineLimit(1)
        }
        .padding(.top, 8)
    }

    private func controls(_ source: MediaSource?, isPlaying: Bool?, controllable: Bool) -> some View {
        HStack(spacing: 16) {
            // Spotify и Музыка через AppleScript, окно Visor напрямую, вкладки браузера и прочие приложения через «Сейчас играет» macOS.
            if controllable {
                RoundIconButton(symbol: "backward.fill", size: 38) { Task { await player.send(.previous) } }
                    .hint(String(localized: "Предыдущая песня"), nil, keys: ["P", "⌘←"])
                RoundIconButton(symbol: isPlaying == true ? "pause.fill" : "play.fill",
                                size: 52, filled: true, fill: source?.color ?? Palette.accent, glyph: source?.glyph ?? .black) {
                    Task { await player.send(.playPause) }
                }
                .hint(isPlaying == true ? String(localized: "Пауза") : String(localized: "Играть"), String(localized: "Перемотка на 10 секунд: ⇧← и ⇧→."), keys: [String(localized: "Пробел")])
                RoundIconButton(symbol: "forward.fill", size: 38) { Task { await player.send(.next) } }
                    .hint(String(localized: "Следующая песня"), nil, keys: ["N", "⌘→"])
            }
            // Одна кнопка плейлистов: включить любой плейлист и добавить или убрать играющую песню.
            if let track = player.nowPlaying {
                PlaylistMenu(track: track, size: 38)
            }
            if source?.id == MediaSource.spotify.id {
                RoundIconButton(symbol: "iphone.radiowaves.left.and.right", size: 38) { player.showDevices = true }
                    .hint(String(localized: "Где играет"), String(localized: "Перенести Spotify на телефон, колонку или этот Mac."))
            }
            if source != nil {
                RoundIconButton(symbol: "quote.bubble", size: 38, filled: player.showLyrics, fill: Palette.selected, glyph: .white) {
                    player.showLyrics.toggle()
                }
                .hint(player.showLyrics ? String(localized: "Скрыть текст песни") : String(localized: "Текст песни"), String(localized: "Строка, которая звучит сейчас, подсвечивается."))
                RoundIconButton(symbol: "rectangle.inset.filled", size: 38) { FullscreenPlayer.shared.show() }
                    .hint(String(localized: "Песня на весь экран"), String(localized: "Обложка и текст песни на весь экран. Выйти: Esc."))
            }
        }
    }

    // MARK: Ничего не играет

}

/// Обложка трека: пока её нет или она грузится, стоит тёмная плитка с нотой.
struct CoverArt: View {
    let image: NSImage?
    let size: CGFloat

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: size * 0.07).fill(Palette.card)
            Image(systemName: "music.note").font(.system(size: size * 0.28)).foregroundStyle(Color(white: 0.28))
            if let image {
                Image(nsImage: image).resizable().scaledToFill().transition(.opacity)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: size * 0.07))
        .overlay(RoundedRectangle(cornerRadius: size * 0.07).stroke(Color.white.opacity(0.08)))
        .shadow(color: .black.opacity(0.6), radius: 16, y: 8)
    }
}

/// Таймлайн: тянется за любую точку полосы, позиция идёт сама между опросами плеера.
struct SeekBar: View {
    let track: NowPlaying
    let onSeek: (Double) -> Void
    @State private var scrub: Double?

    var body: some View {
        let duration = track.duration ?? 0
        TimelineView(.animation(minimumInterval: 0.25)) { context in
            let value = scrub ?? track.position(at: context.date)
            let fraction = duration > 0 ? min(1, value / duration) : 0
            VStack(spacing: 2) {
                GeometryReader { proxy in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.16)).frame(height: 4)
                        Capsule().fill(track.source.color).frame(width: max(4, proxy.size.width * fraction), height: 4)
                        Circle().fill(Color.white)
                            .frame(width: scrub == nil ? 10 : 14, height: scrub == nil ? 10 : 14)
                            .offset(x: proxy.size.width * fraction - (scrub == nil ? 5 : 7))
                    }
                    .frame(maxHeight: .infinity)
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { scrub = Self.seconds(at: $0.location.x, width: proxy.size.width, duration: duration) }
                            .onEnded { drag in
                                let target = Self.seconds(at: drag.location.x, width: proxy.size.width, duration: duration)
                                // Сначала новая позиция уходит плееру, потом ползунок отпускается: без промежуточного кадра со старым временем.
                                onSeek(target)
                                scrub = nil
                            }
                    )
                }
                .frame(height: 22)
                HStack {
                    Text(Self.format(value))
                    Spacer()
                    Text(Self.format(duration))
                }
                .font(.system(size: 11).monospacedDigit())
                .foregroundStyle(Palette.muted)
            }
        }
    }

    static func seconds(at x: CGFloat, width: CGFloat, duration: Double) -> Double {
        guard width > 0 else { return 0 }
        return Double(max(0, min(1, x / width))) * duration
    }

    static func format(_ seconds: Double) -> String {
        let total = Int(seconds.rounded(.down))
        return String(format: "%d:%02d", total / 60, total % 60)
    }
}

// MARK: Телесуфлёр

struct TeleprompterPanel: View {
    let model: IslandModel
    let store: TeleprompterStore
    var dictation: Dictation = .shared
    @FocusState private var focused: Bool

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            VStack(alignment: .leading, spacing: 8) {
                ZStack(alignment: .topLeading) {
                    TextEditor(text: Bindable(store).text)
                        .font(.system(size: 13))
                        .scrollContentBackground(.hidden)
                        .focused($focused)
                        .padding(8)
                    if store.text.isEmpty {
                        Text("Вставьте или продиктуйте текст выступления.")
                            .font(.system(size: 13)).foregroundStyle(Palette.muted)
                            .padding(.horizontal, 13).padding(.top, 8).allowsHitTesting(false)
                    }
                }
                .background(RoundedRectangle(cornerRadius: 14).fill(Palette.card))
                .overlay(RoundedRectangle(cornerRadius: 14).stroke(focused ? Palette.accent : Palette.cardBorder))
                HStack(spacing: 8) {
                    RoundIconButton(symbol: dictation.isListening ? "mic.fill" : "mic", size: 30,
                                    tint: dictation.isListening ? AgentState.error.color : .white) {
                        dictation.toggle(current: store.text) { store.text = $0 }
                    }
                    .hint(dictation.isListening ? String(localized: "Остановить диктовку") : String(localized: "Диктовка"), String(localized: "Говорите по-русски, текст появится в поле."))
                    if case .failed(let message) = dictation.state {
                        Text(message).font(.system(size: 11)).foregroundStyle(AgentState.waiting.color).lineLimit(2)
                    }
                }
            }
            .frame(maxWidth: 300)
            VStack(alignment: .leading, spacing: 8) {
                viewport
                controls
            }
            .frame(maxWidth: .infinity)
        }
        .onChange(of: focused) { _, value in
            model.keepOpen = value
            if value { IslandController.shared.focusForTyping() }
        }
        .onDisappear {
            model.keepOpen = false
            store.pause()
            dictation.stop()
        }
    }

    private var viewport: some View {
        GeometryReader { proxy in
            Text(store.text.isEmpty ? " " : store.text)
                .font(.system(size: store.fontSize, weight: .medium))
                .multilineTextAlignment(.leading)
                .frame(width: proxy.size.width - 24, alignment: .leading)
                .fixedSize(horizontal: false, vertical: true)
                .background(GeometryReader { text in
                    Color.clear
                        .onAppear { store.contentHeight = text.size.height }
                        .onChange(of: text.size.height) { _, height in store.contentHeight = height }
                })
                .offset(x: 12, y: proxy.size.height * 0.3 - store.offset)
                .scaleEffect(x: store.mirrored ? -1 : 1, y: 1)
        }
        .frame(height: 150)
        .clipped()
        .background(RoundedRectangle(cornerRadius: 14).fill(Palette.card))
        .overlay(alignment: .topLeading) {
            // Полоска у левого края стоит там, где текст начинает появляться: эту строку и читают.
            Rectangle().fill(Palette.accent).frame(width: 3, height: 26).padding(.top, 150 * 0.3)
        }
        .clipShape(RoundedRectangle(cornerRadius: 14))
        .overlay(RoundedRectangle(cornerRadius: 14).stroke(Palette.cardBorder))
    }

    private var controls: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                RoundIconButton(symbol: store.isRunning ? "pause.fill" : "play.fill", size: 38, filled: true) { store.toggle() }
                    .hint(store.isRunning ? String(localized: "Остановить прокрутку") : String(localized: "Запустить прокрутку"), String(localized: "Скорость: ⌘↑ и ⌘↓."), keys: [String(localized: "Пробел")])
                RoundIconButton(symbol: "backward.end.fill", size: 30) { store.rewind() }
                    .hint(String(localized: "В начало текста"), nil, keys: ["R"])
                Toggle("Зеркало", isOn: Bindable(store).mirrored).toggleStyle(.switch).controlSize(.small)
                    .font(.system(size: 12)).foregroundStyle(Palette.muted)
            }
            HStack(spacing: 8) {
                Text("Скорость").font(.system(size: 11.5)).foregroundStyle(Palette.muted).frame(width: 66, alignment: .leading)
                Slider(value: Bindable(store).speed, in: 10...150)
                Text("\(Int(store.speed))").font(.system(size: 11.5).monospacedDigit()).foregroundStyle(Palette.muted).frame(width: 28)
            }
            HStack(spacing: 8) {
                Text("Размер").font(.system(size: 11.5)).foregroundStyle(Palette.muted).frame(width: 66, alignment: .leading)
                Slider(value: Bindable(store).fontSize, in: 16...60)
                Text("\(Int(store.fontSize))").font(.system(size: 11.5).monospacedDigit()).foregroundStyle(Palette.muted).frame(width: 28)
            }
        }
    }
}

// MARK: Заметки

struct NotesPanel: View {
    let model: IslandModel
    let store: NotesStore
    var dictation: Dictation = .shared
    @State private var selected: UUID?
    @State private var confirmDelete = false
    @FocusState private var focused: Bool

    var body: some View {
        let current = store.note(selected) ?? store.ordered.first
        HStack(alignment: .top, spacing: 12) {
            VStack(alignment: .leading, spacing: 6) {
                Button("Новая заметка") {
                    selected = store.add().id
                    focused = true
                }
                .buttonStyle(VisorButtonStyle(kind: .primary))
                VScroll {
                    VStack(alignment: .leading, spacing: 4) {
                        ForEach(store.ordered) { note in row(note, isCurrent: note.id == current?.id) }
                    }
                }
            }
            .frame(width: 230)
            editor(current)
        }
        .onChange(of: focused) { _, value in
            model.keepOpen = value
            if value { IslandController.shared.focusForTyping() }
        }
        .onDisappear {
            model.keepOpen = false
            dictation.stop()
        }
    }

    private func row(_ note: Note, isCurrent: Bool) -> some View {
        Button {
            selected = note.id
            confirmDelete = false
        } label: {
            HStack(spacing: 6) {
                if note.pinned { Image(systemName: "pin.fill").font(.system(size: 10)).foregroundStyle(Palette.accent) }
                Text(note.title).font(.system(size: 12.5)).lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10)
            .frame(height: 30)
            .background(isCurrent ? Palette.selected : .clear, in: Capsule())
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
    }

    @ViewBuilder
    private func editor(_ current: Note?) -> some View {
        if let note = current {
            VStack(alignment: .leading, spacing: 8) {
                TextEditor(text: Binding(get: { store.note(note.id)?.body ?? "" }, set: { store.update(note.id, body: $0) }))
                    .font(.system(size: 13.5))
                    .scrollContentBackground(.hidden)
                    .focused($focused)
                    .padding(8)
                    .background(RoundedRectangle(cornerRadius: 14).fill(Palette.card))
                    .overlay(RoundedRectangle(cornerRadius: 14).stroke(focused ? Palette.accent : Palette.cardBorder))
                HStack(spacing: 8) {
                    RoundIconButton(symbol: dictation.isListening ? "mic.fill" : "mic", size: 30,
                                    tint: dictation.isListening ? AgentState.error.color : .white) {
                        dictation.toggle(current: store.note(note.id)?.body ?? "") { store.update(note.id, body: $0) }
                    }
                    .hint(dictation.isListening ? String(localized: "Остановить диктовку") : String(localized: "Диктовка"), String(localized: "Говорите по-русски, текст добавится в заметку."))
                    Button(note.pinned ? String(localized: "Открепить") : String(localized: "Закрепить")) { store.togglePin(note.id) }.buttonStyle(VisorButtonStyle())
                    Button(confirmDelete ? String(localized: "Точно удалить?") : String(localized: "Удалить")) {
                        if confirmDelete {
                            confirmDelete = false
                            selected = nil
                            store.delete(note.id)
                        } else {
                            confirmDelete = true
                        }
                    }
                    .buttonStyle(VisorButtonStyle(kind: confirmDelete ? .danger : .normal))
                    if case .failed(let message) = dictation.state {
                        Text(message).font(.system(size: 11)).foregroundStyle(AgentState.waiting.color).lineLimit(2)
                    }
                }
            }
        } else {
            DevCard(title: String(localized: "Заметки")) {
                Text("Заметок пока нет. Нажмите «Новая заметка».").font(.system(size: 12.5)).foregroundStyle(Palette.muted)
            }
        }
    }
}


/// Текст песни: строка, которая звучит, подсвечена и держится по центру; без отметок времени текст листается пальцем.
/// Подстройка текста под песню, если строки спешат или отстают: только для этой песни, шагом 0,25 с.
/// Пока поправки нет, видны одни стрелки; с поправкой между ними число, нажатие на него сбрасывает её.
struct LyricsNudge: View {
    let track: NowPlaying
    var sync: LyricsSync = .shared

    var body: some View {
        let offset = sync.offset(for: track)
        HStack(spacing: 0) {
            step("chevron.left", by: -LyricsSync.step,
                 String(localized: "Текст отстаёт"), String(localized: "Показывать строки раньше. Только для этой песни."))
            if offset != 0 {
                Button { sync.reset(track) } label: {
                    Text(LyricsSync.label(offset))
                        .font(.system(size: 11, design: .rounded).monospacedDigit())
                        .foregroundStyle(Palette.text)
                        .padding(.horizontal, 2)
                        .frame(height: 28)
                        .contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .hint(String(localized: "Сбросить сдвиг текста"))
                .transition(.opacity)
            }
            step("chevron.right", by: LyricsSync.step,
                 String(localized: "Текст спешит"), String(localized: "Показывать строки позже. Только для этой песни."))
        }
        .background(Palette.hover, in: Capsule())
        .animation(.easeOut(duration: 0.15), value: offset == 0)
        .accessibilityElement(children: .contain)
        .accessibilityLabel(String(localized: "Сдвиг текста"))
    }

    private func step(_ symbol: String, by delta: Double, _ title: String, _ detail: String) -> some View {
        Button { sync.nudge(track, by: delta) } label: {
            Image(systemName: symbol).font(.system(size: 11, weight: .semibold)).frame(width: 28, height: 28).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .hint(title, detail)
        .accessibilityLabel(title)
    }
}

struct LyricsView: View {
    let track: NowPlaying
    var size: CGFloat = 14
    var centered = false
    private let store = LyricsStore.shared

    var body: some View {
        Group {
            switch store.state {
            case .idle, .loading:
                note(String(localized: "Ищу текст…"))
            case .missing:
                note(String(localized: "Текста этой песни нет в каталоге."))
            case .failed:
                note(String(localized: "Не получилось загрузить текст. Проверьте интернет."))
            case .found:
                if store.isSynced { synced } else { plain }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: centered ? .top : .topLeading)
    }

    private func note(_ text: String) -> some View {
        Text(text).font(.system(size: 12.5)).foregroundStyle(Palette.muted)
    }

    private var synced: some View {
        TimelineView(.periodic(from: .now, by: 0.25)) { context in
            let active = LRC.activeIndex(store.lines, at: LyricsSync.shared.position(of: track, at: context.date))
            ScrollViewReader { proxy in
                ScrollView(.vertical, showsIndicators: false) {
                    VStack(alignment: centered ? .center : .leading, spacing: 7) {
                        ForEach(Array(store.lines.enumerated()), id: \.offset) { index, line in
                            Text(line.text.isEmpty ? "♪" : line.text)
                                .multilineTextAlignment(centered ? .center : .leading)
                                .font(.system(size: size, weight: index == active ? .semibold : .regular))
                                .foregroundStyle(index == active ? Palette.text : Palette.muted.opacity(0.7))
                                .contentShape(Rectangle())
                                // Нажатие на строку перематывает песню к ней, если плеер умеет перемотку.
                                .onTapGesture {
                                    guard track.canSeek, let time = line.time else { return }
                                    PlayerController.shared.seek(to: time)
                                }
                                .id(index)
                        }
                    }
                    .padding(.vertical, 40)
                }
                .onChange(of: active) { _, index in
                    guard let index else { return }
                    withAnimation(.easeOut(duration: 0.3)) { proxy.scrollTo(index, anchor: .center) }
                }
                // При открытии текст сразу встаёт на звучащую строку, а не начинается с первой.
                .onAppear {
                    if let active { proxy.scrollTo(active, anchor: .center) }
                }
            }
        }
    }

    private var plain: some View {
        ScrollView(.vertical, showsIndicators: false) {
            VStack(alignment: centered ? .center : .leading, spacing: 4) {
                // Без таймингов строки нельзя привязать к песне: объясняем, почему текст стоит на месте.
                Text("У этой песни в каталоге нет разметки по времени: текст показан целиком, строки не подсвечиваются и не перематывают.")
                    .font(.system(size: 10.5)).foregroundStyle(Palette.muted)
                    .multilineTextAlignment(centered ? .center : .leading)
                    .padding(.bottom, 6)
                ForEach(Array(store.lines.enumerated()), id: \.offset) { _, line in
                    Text(line.text.isEmpty ? " " : line.text).font(.system(size: size - 0.5)).foregroundStyle(Palette.text)
                        .multilineTextAlignment(centered ? .center : .leading)
                }
            }
            .padding(.vertical, 4)
        }
    }
}

/// Громкость устройства Spotify (телефона, колонки): меняется через Spotify, когда отпускаете ползунок.
struct DeviceVolume: View {
    let percent: Int
    @State private var value: Double?

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "speaker.fill").font(.system(size: 10)).foregroundStyle(Palette.muted)
            Slider(value: Binding(get: { value ?? Double(percent) }, set: { value = $0 }), in: 0...100) { editing in
                guard !editing, let chosen = value else { return }
                Task {
                    await SpotifyConnect.shared.setVolume(Int(chosen.rounded()))
                    value = nil
                }
            }
            .controlSize(.mini)
            .frame(width: 150)
            Image(systemName: "speaker.wave.3.fill").font(.system(size: 10)).foregroundStyle(Palette.muted)
        }
        .hint(String(localized: "Громкость на телефоне"))
    }
}
