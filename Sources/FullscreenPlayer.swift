import AppKit
import SwiftUI

/// Три строки текста вокруг звучащей: предыдущая, текущая, следующая, и по одной невидимой с каждой стороны,
/// чтобы новая строка въезжала снизу, а ушедшая уезжала вверх. Чистая функция: проверяется в самопроверке.
enum LyricWindow {
    struct Row: Equatable {
        /// Номер строки; -1 — пауза до первой строки.
        let index: Int
        /// Место относительно звучащей: 0 — она сама, -1 — предыдущая, 1 — следующая, ±2 — невидимые.
        let offset: Int
        let text: String
    }

    nonisolated static func rows(_ lines: [LyricLine], active: Int?) -> [Row] {
        let current = active ?? -1
        return (current - 2...current + 2).compactMap { index in
            guard index >= -1, index < lines.count else { return nil }
            // До первой строки и в проигрышах вместо текста нота.
            let text = index < 0 ? "♪" : lines[index].text.trimmingCharacters(in: .whitespaces)
            return Row(index: index, offset: index - current, text: text.isEmpty ? "♪" : text)
        }
    }
}

/// Окно песни на весь экран. Esc выходит, пробел ставит на паузу, клавиши ← → перематывают на 10 секунд.
final class FullscreenPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }

    override func keyDown(with event: NSEvent) {
        MainActor.assumeIsolated {
            let player = PlayerController.shared
            switch event.keyCode {
            case 53: FullscreenPlayer.shared.hide()
            case 49: Task { await player.send(.playPause) }
            case 123: FullscreenPlayer.skip(by: -10)
            case 124: FullscreenPlayer.skip(by: 10)
            default: break
            }
        }
    }
}

/// Песня на весь экран, как у плееров в Instagram: слева сервис, название, артист и обложка с кнопками,
/// справа текст песни. Открывается кнопкой в плеере острова.
@MainActor
final class FullscreenPlayer {
    static let shared = FullscreenPlayer()

    /// Клавиши ← →: на 10 секунд назад или вперёд. Где перематывать нельзя, они переключают песни. Кнопки на экране всегда переключают песни.
    static func skip(by delta: Double) {
        let player = PlayerController.shared
        guard let track = player.nowPlaying, track.canSeek, let duration = track.duration else {
            Task { await player.send(delta < 0 ? .previous : .next) }
            return
        }
        player.seek(to: min(duration, max(0, track.position(at: Date()) + delta)))
    }
    private var panel: FullscreenPanel?

    var isShown: Bool { panel != nil }

    func show() {
        guard panel == nil else { return }
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main ?? NSScreen.screens[0]
        let panel = FullscreenPanel(contentRect: screen.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        panel.isOpaque = true
        panel.backgroundColor = .black
        panel.hasShadow = false
        // Выше острова и строки меню: экран целиком отдан песне.
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.statusBar.rawValue + 1)
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        panel.isReleasedWhenClosed = false
        let host = IslandHostingView(rootView: FullscreenPlayerView(player: .shared, onClose: { [weak self] in self?.hide() }))
        host.autoresizingMask = [.width, .height]
        panel.contentView = host
        panel.setFrame(screen.frame, display: true)
        panel.alphaValue = 0
        self.panel = panel
        IslandController.shared.close(restoreFocus: false)
        NSApp.activate()
        panel.makeKeyAndOrderFront(nil)
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.28
            context.timingFunction = CAMediaTimingFunction(name: .easeOut)
            panel.animator().alphaValue = 1
        }
    }

    func hide() {
        guard let panel else { return }
        self.panel = nil
        // Остров при показе закрылся, а страницу встроенного плеера тогда не выгрузили: теперь это можно, если она молчит.
        if !IslandController.shared.model.isOpen { WebPlayer.shared.islandClosed() }
        NSAnimationContext.runAnimationGroup({ context in
            context.duration = 0.2
            context.timingFunction = CAMediaTimingFunction(name: .easeIn)
            panel.animator().alphaValue = 0
        }, completionHandler: {
            MainActor.assumeIsolated {
                panel.orderOut(nil)
                panel.contentView = nil
            }
        })
    }
}

/// «Жидкое стекло» macOS 26; на macOS 15 матовое стекло с тонкой кромкой. В снимках ровный полупрозрачный тон.
private struct LiquidGlass<S: Shape>: ViewModifier {
    let shape: S
    @Environment(\.snapshotMode) private var snapshotMode

    func body(content: Content) -> some View {
        if snapshotMode {
            content.background(Color.white.opacity(0.12), in: shape).overlay(shape.stroke(Color.white.opacity(0.22), lineWidth: 1))
        } else if #available(macOS 26.0, *) {
            content.glassEffect(.regular, in: shape)
        } else {
            content.background(.ultraThinMaterial, in: shape).overlay(shape.stroke(Color.white.opacity(0.18), lineWidth: 1))
        }
    }
}

private extension View {
    func liquidGlass<S: Shape>(_ shape: S) -> some View { modifier(LiquidGlass(shape: shape)) }
}

struct FullscreenPlayerView: View {
    let player: PlayerController
    var lyrics: LyricsStore = .shared
    let onClose: () -> Void
    /// Снимки самопроверки: текст уже подставлен, сеть не трогаем.
    var fetchLyrics = true
    /// Куда тянут полосу песни: пока палец на ней, полоса и время идут за курсором.
    @State private var scrub: Double?
    /// Позиция для текста без мелких возвратов: спетые слова не мигают.
    @State private var clock = ClockBox()

    private final class ClockBox { var clock = Karaoke.Clock() }

    var body: some View {
        GeometryReader { geometry in
            let size = geometry.size
            let art = min(460, max(220, min(size.height * 0.44, size.width * 0.27)))
            ZStack(alignment: .topTrailing) {
                if let track = player.nowPlaying {
                    HStack(alignment: .center, spacing: size.width * 0.06) {
                        info(track, art: art)
                            .frame(width: art, alignment: .leading)
                        lyricsColumn(track, width: min(760, size.width * 0.5))
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .padding(.horizontal, size.width * 0.08)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    Text("Ничего не играет")
                        .font(.system(size: 28, weight: .semibold)).foregroundStyle(.white.opacity(0.7))
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
                closeButton.padding(28)
            }
            .frame(width: size.width, height: size.height)
            // Фон не участвует в раскладке: растянутая обложка больше экрана и иначе сдвинула бы всё вниз.
            .background { background.frame(width: size.width, height: size.height).clipped() }
        }
        .ignoresSafeArea()
        .preferredColorScheme(.dark)
        .onChange(of: player.nowPlaying?.trackKey, initial: true) { _, _ in
            if fetchLyrics, let track = player.nowPlaying { lyrics.ensureWords(for: track) }
        }
        .task {
            // Пока экран открыт, плеер опрашивается чаще: строка текста не отстаёт от песни.
            guard fetchLyrics else { return }
            player.panelVisible = true
            defer { player.panelVisible = false }
            while !Task.isCancelled {
                await player.refresh()
                try? await Task.sleep(for: .seconds(1))
            }
        }
    }

    // MARK: Фон

    /// Размытая обложка во весь экран, слева темнее: там название и кнопки.
    private var background: some View {
        ZStack {
            Color.black
            if let cover = player.cover {
                Image(nsImage: cover)
                    .resizable()
                    .scaledToFill()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .scaleEffect(1.3)
                    .blur(radius: 90)
                    .saturation(1.35)
                    .opacity(0.9)
                    .clipped()
                    .id(player.nowPlaying?.trackKey ?? "")
                    .transition(.opacity)
            } else if let source = player.nowPlaying?.source {
                RadialGradient(colors: [source.color.opacity(0.35), .black], center: .topLeading, startRadius: 0, endRadius: 1400)
            }
            LinearGradient(colors: [.black.opacity(0.55), .black.opacity(0.25), .black.opacity(0.45)], startPoint: .leading, endPoint: .trailing)
        }
        .animation(.easeInOut(duration: 0.9), value: player.nowPlaying?.trackKey)
    }

    // MARK: Слева

    private func info(_ track: NowPlaying, art: CGFloat) -> some View {
        VStack(alignment: .leading, spacing: 22) {
            sourceChip(track)
            VStack(alignment: .leading, spacing: 6) {
                Text(track.title)
                    .font(.system(size: 34, weight: .bold))
                    .foregroundStyle(.white)
                    .lineLimit(2)
                    .fixedSize(horizontal: false, vertical: true)
                if !track.artist.isEmpty {
                    Text(track.artist).font(.system(size: 20, weight: .medium)).foregroundStyle(.white.opacity(0.68)).lineLimit(1)
                }
            }
            cover(art)
            if let duration = track.duration, duration > 0 {
                progress(track, duration: duration)
            }
            if track.controllable { controls(track) }
        }
    }

    private func sourceChip(_ track: NowPlaying) -> some View {
        HStack(spacing: 8) {
            Group {
                if let icon = player.sourceIcon {
                    Image(nsImage: icon).resizable().scaledToFit()
                } else {
                    Circle().fill(track.source.color)
                }
            }
            .frame(width: 18, height: 18)
            .clipShape(RoundedRectangle(cornerRadius: 5))
            Text(track.device.map { String(localized: "\(track.source.name) · на «\($0)»") } ?? track.source.name)
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(.white.opacity(0.9))
                .lineLimit(1)
        }
        .padding(.horizontal, 12)
        .frame(height: 32)
        .liquidGlass(Capsule())
    }

    private func cover(_ size: CGFloat) -> some View {
        ZStack {
            RoundedRectangle(cornerRadius: 22).fill(Color.white.opacity(0.08))
            Image(systemName: "music.note").font(.system(size: size * 0.22)).foregroundStyle(.white.opacity(0.3))
            if let image = player.cover {
                Image(nsImage: image).resizable().scaledToFill()
                    .id(player.nowPlaying?.trackKey ?? "")
                    .transition(.opacity)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: 22))
        .overlay(RoundedRectangle(cornerRadius: 22).stroke(Color.white.opacity(0.12), lineWidth: 1))
        .animation(.easeInOut(duration: 0.5), value: player.nowPlaying?.trackKey)
    }

    /// Полоса песни. Её можно тянуть или нажать в нужное место, если источник умеет перематывать.
    private func progress(_ track: NowPlaying, duration: Double) -> some View {
        TimelineView(.periodic(from: .now, by: 0.5)) { context in
            let position = scrub ?? track.position(at: context.date)
            VStack(spacing: 7) {
                GeometryReader { bar in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.18))
                        Capsule().fill(Color.white.opacity(0.9))
                            .frame(width: bar.size.width * CGFloat(min(1, max(0, position / duration))))
                    }
                    // Полоса тонкая, а ловит курсор на 8 точек выше и ниже: попасть в неё легко.
                    .padding(.vertical, 8)
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { scrub = SeekBar.seconds(at: $0.location.x, width: bar.size.width, duration: duration) }
                            .onEnded { drag in
                                // Сначала новая позиция уходит плееру, потом полоса отпускается: без кадра со старым временем.
                                player.seek(to: SeekBar.seconds(at: drag.location.x, width: bar.size.width, duration: duration))
                                scrub = nil
                            }
                    )
                    .allowsHitTesting(track.canSeek)
                    .padding(.vertical, -8)
                }
                .frame(height: 4)
                HStack {
                    Text(Self.clock(position))
                    Spacer()
                    Text("−" + Self.clock(max(0, duration - position)))
                }
                .font(.system(size: 12, weight: .medium).monospacedDigit())
                .foregroundStyle(.white.opacity(0.6))
            }
        }
    }

    private func controls(_ track: NowPlaying) -> some View {
        HStack(spacing: 26) {
            controlButton("backward.fill", size: 20) { Task { await player.send(.previous) } }
            controlButton(track.isPlaying == true ? "pause.fill" : "play.fill", size: 28) { Task { await player.send(.playPause) } }
            controlButton("forward.fill", size: 20) { Task { await player.send(.next) } }
        }
        .padding(.horizontal, 26)
        .frame(maxWidth: .infinity)
        .frame(height: 58)
        .liquidGlass(Capsule())
    }

    private func controlButton(_ symbol: String, size: CGFloat, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: size, weight: .semibold))
                .foregroundStyle(.white)
                .frame(width: 44, height: 44)
                .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
    }

    private var closeButton: some View {
        Button(action: onClose) {
            Image(systemName: "xmark")
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(.white)
                .frame(width: 42, height: 42)
                .contentShape(Circle())
        }
        .buttonStyle(PressStyle())
        .liquidGlass(Circle())
        .help(String(localized: "Выйти (Esc)"))
    }

    // MARK: Справа: текст

    @ViewBuilder
    private func lyricsColumn(_ track: NowPlaying, width: CGFloat) -> some View {
        switch lyrics.state {
        case .idle, .loading:
            note(String(localized: "Ищу текст…"))
        case .missing:
            note(String(localized: "Текста этой песни нет в каталоге."))
        case .failed:
            note(String(localized: "Не получилось загрузить текст. Проверьте интернет."))
        case .found:
            if lyrics.isSynced { synced(track, width: width) } else { plain(width: width) }
        }
    }

    private func note(_ text: String) -> some View {
        Text(text).font(.system(size: 24, weight: .semibold)).foregroundStyle(.white.opacity(0.55))
    }

    /// Караоке: звучащая строка крупная и видна целиком, слова в ней по одному становятся жирными и белыми и такими
    /// остаются. Соседние строки мельче, бледнее и чуть размыты. Строки едут вверх пружиной.
    private func synced(_ track: NowPlaying, width: CGFloat) -> some View {
        TimelineView(.periodic(from: .now, by: 0.1)) { context in
            let position = clock.clock.steady(LyricsSync.shared.position(of: track, at: context.date), key: track.trackKey)
            let active = LRC.activeIndex(lyrics.lines, at: position)
            ZStack(alignment: .leading) {
                ForEach(LyricWindow.rows(lyrics.lines, active: active), id: \.index) { row in
                    let distance = abs(row.offset)
                    // У ноты в паузе слов нет: она горит сразу.
                    let times = Karaoke.times(lyrics.lines, row.index)
                    KaraokeRow(text: row.text, width: width, current: distance == 0,
                               sung: times.isEmpty ? .max : Karaoke.sung(times, at: position))
                        .scaleEffect(distance == 0 ? 1 : (distance == 1 ? 0.64 : 0.5), anchor: .leading)
                        .opacity(distance == 0 ? 1 : (distance == 1 ? (row.offset < 0 ? 0.32 : 0.5) : 0))
                        .blur(radius: distance == 0 ? 0 : (distance == 1 ? 1.4 : 8))
                        .offset(y: CGFloat(row.offset) * 116)
                        .contentShape(Rectangle())
                        // Нажатие на строку перематывает песню к ней, если плеер умеет перемотку.
                        .onTapGesture {
                            guard track.canSeek, row.index >= 0, let time = lyrics.lines[row.index].time else { return }
                            player.seek(to: time)
                        }
                }
            }
            .frame(width: width, height: 116 * 4, alignment: .leading)
            .animation(.spring(response: 0.6, dampingFraction: 0.86), value: active)
        }
    }

    /// Текст без разметки по времени: целиком, без подсветки.
    private func plain(width: CGFloat) -> some View {
        ScrollView(.vertical, showsIndicators: false) {
            VStack(alignment: .leading, spacing: 10) {
                Text("У этой песни в каталоге нет разметки по времени: текст показан целиком, строки не подсвечиваются и не перематывают.")
                    .font(.system(size: 13)).foregroundStyle(.white.opacity(0.5))
                ForEach(Array(lyrics.lines.enumerated()), id: \.offset) { _, line in
                    Text(line.text.isEmpty ? " " : line.text).font(.system(size: 26, weight: .semibold)).foregroundStyle(.white.opacity(0.85))
                }
            }
            .frame(width: width, alignment: .leading)
            .padding(.vertical, 60)
        }
        .frame(maxHeight: 640)
    }

    /// «3:07».
    nonisolated static func clock(_ seconds: Double) -> String {
        let total = Int(max(0, seconds).rounded(.down))
        return String(format: "%d:%02d", total / 60, total % 60)
    }
}
