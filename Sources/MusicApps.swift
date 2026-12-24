import AppKit
import SwiftUI

/// Сервис, который Visor умеет показывать в плеере. Кнопка открывает приложение, а если его нет на Mac, то сайт.
struct MusicApp: Identifiable {
    let id: String
    let name: String
    let bundleIDs: [String]
    /// Имена файлов в «Программах», если у приложения неизвестный идентификатор.
    let fileNames: [String]
    let site: URL
    let tint: UInt32
    /// Идентификаторы MediaSource, под которыми этот сервис появляется в плеере (приложение, вкладка браузера, окно Visor).
    let sourceIDs: [String]
    /// Сервис, который умеет играть в окне Visor, когда приложения нет.
    let web: WebService2?

    var installedURL: URL? {
        for bundleID in bundleIDs {
            if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) { return url }
        }
        for name in fileNames {
            let path = "/Applications/\(name).app"
            if FileManager.default.fileExists(atPath: path) { return URL(fileURLWithPath: path) }
        }
        return nil
    }

    /// Приложение, если оно есть. Иначе сервис открывается в окне Visor (`onWeb`), а без такой возможности на сайте.
    func open(onWeb: (WebService2) -> Void) {
        if let url = installedURL {
            NSWorkspace.shared.openApplication(at: url, configuration: NSWorkspace.OpenConfiguration())
        } else if let web {
            onWeb(web)
        } else {
            NSWorkspace.shared.open(site)
        }
    }

    static let all: [MusicApp] = [
        MusicApp(id: "spotify", name: "Spotify", bundleIDs: ["com.spotify.client"], fileNames: ["Spotify"],
                 site: URL(string: "https://open.spotify.com")!, tint: 0x1DB954,
                 sourceIDs: ["spotify", "web-spotify", "own-spotify"], web: .spotify),
        MusicApp(id: "music", name: "Apple Music", bundleIDs: ["com.apple.Music"], fileNames: ["Music"],
                 site: URL(string: "https://music.apple.com")!, tint: 0xFFFFFF,
                 sourceIDs: ["music", "web-apple"], web: nil),
        MusicApp(id: "yandex", name: "Яндекс Музыка", bundleIDs: ["ru.yandex.desktop.music"], fileNames: ["Яндекс Музыка", "Yandex Music"],
                 site: URL(string: "https://music.yandex.ru")!, tint: 0xFFDD00,
                 sourceIDs: ["yandex-app", "web-yandex", "own-yandex"], web: .yandex),
        MusicApp(id: "ytmusic", name: "YouTube Music", bundleIDs: [], fileNames: [],
                 site: URL(string: "https://music.youtube.com")!, tint: 0xFF0033,
                 sourceIDs: ["web-ytmusic", "own-ytmusic"], web: .ytmusic),
        MusicApp(id: "soundcloud", name: "SoundCloud", bundleIDs: [], fileNames: [],
                 site: URL(string: "https://soundcloud.com")!, tint: 0xFF5500,
                 sourceIDs: ["web-soundcloud", "own-soundcloud"], web: .soundcloud),
    ]
}

struct MusicAppButton: View {
    let app: MusicApp
    /// Выбор сервиса: плеер теперь показывает именно его.
    let onOpenWeb: (WebService2) -> Void
    @State private var hovered = false

    var body: some View {
        let installed = app.installedURL
        Button {
            PlayerController.shared.preferredApp = app.id
            PlayerController.shared.showSources = false
            app.open(onWeb: onOpenWeb)
        } label: {
            VStack(spacing: 5) {
                Group {
                    if let installed {
                        Image(nsImage: NSWorkspace.shared.icon(forFile: installed.path)).resizable().scaledToFit()
                    } else {
                        ServiceLogo(appID: app.id, tint: app.tint)
                    }
                }
                .frame(width: 34, height: 34)
                Text(app.name).font(.system(size: 11, weight: .medium)).foregroundStyle(Palette.text).lineLimit(1)
                Text(installed != nil ? String(localized: "Открыть") : (app.web != nil ? String(localized: "В Visor") : String(localized: "Открыть сайт"))).font(.system(size: 10)).foregroundStyle(Palette.muted)
            }
            .frame(width: 92, height: 88)
            .background(hovered ? Palette.hover : Palette.card, in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(Palette.cardBorder))
            .contentShape(RoundedRectangle(cornerRadius: 12))
        }
        .buttonStyle(PressStyle())
        .onHover { hovered = $0 }
        .hint(app.name, installed != nil ? String(localized: "Открыть приложение и показывать его в плеере.") : String(localized: "Открыть сайт сервиса."))
    }
}

/// Знак сервиса без приложения на Mac, нарисованный простыми фигурами в его цветах:
/// YouTube Music — красный круг с кольцом и треугольником, SoundCloud — оранжевая плашка с облаком,
/// Яндекс Музыка — жёлтый круг с нотой, Spotify — зелёный круг с дугами, Apple Music — белая плашка с чёрной двойной нотой.
struct ServiceLogo: View {
    let appID: String
    let tint: UInt32

    private var color: Color {
        Color(red: Double(tint >> 16 & 255) / 255, green: Double(tint >> 8 & 255) / 255, blue: Double(tint & 255) / 255)
    }

    var body: some View {
        switch appID {
        case "ytmusic":
            ZStack {
                Circle().fill(color)
                Circle().stroke(.white, lineWidth: 2.2).padding(8)
                Image(systemName: "play.fill").font(.system(size: 10, weight: .bold)).foregroundStyle(.white).offset(x: 1)
            }
        case "soundcloud":
            ZStack {
                RoundedRectangle(cornerRadius: 8).fill(color)
                Image(systemName: "cloud.fill").font(.system(size: 17)).foregroundStyle(.white)
            }
        case "spotify":
            ZStack {
                Circle().fill(color)
                // Три дуги, как на знаке Spotify: сверху длиннее и толще.
                ForEach(0..<3) { row in
                    SpotifyArc().stroke(.black, style: StrokeStyle(lineWidth: [3.4, 2.8, 2.3][row], lineCap: .round))
                        .frame(width: [20, 17, 13][row], height: 6).offset(y: CGFloat(row) * 5.5 - 5)
                }
            }
        case "music":
            ZStack {
                RoundedRectangle(cornerRadius: 8).fill(color)
                BeamedNote().fill(.black).frame(width: 22, height: 22)
            }
        case "yandex":
            ZStack {
                Circle().fill(color)
                Image(systemName: "music.note").font(.system(size: 16, weight: .bold)).foregroundStyle(.black)
            }
        default:
            Image(systemName: "globe").font(.system(size: 22)).foregroundStyle(Palette.muted)
        }
    }
}

/// Две ноты под ребром для знака Apple Music. Сетка 24×24, те же числа, что у значка notes на Windows.
struct BeamedNote: Shape {
    func path(in rect: CGRect) -> Path {
        var path = Path()
        path.addEllipse(in: CGRect(x: 3.8, y: 15.4, width: 6.4, height: 5.2))
        path.addEllipse(in: CGRect(x: 14, y: 13, width: 6.4, height: 5.2))
        path.move(to: CGPoint(x: 8.4, y: 18))
        path.addLine(to: CGPoint(x: 8.4, y: 6.9))
        path.addCurve(to: CGPoint(x: 9.6, y: 5.4), control1: CGPoint(x: 8.4, y: 6.2), control2: CGPoint(x: 8.9, y: 5.6))
        path.addLine(to: CGPoint(x: 19, y: 3))
        path.addCurve(to: CGPoint(x: 20.4, y: 4.1), control1: CGPoint(x: 19.7, y: 2.8), control2: CGPoint(x: 20.4, y: 3.3))
        for point in [CGPoint(x: 20.4, y: 15.6), CGPoint(x: 18.6, y: 15.6), CGPoint(x: 18.6, y: 8.2), CGPoint(x: 10.2, y: 10.4), CGPoint(x: 10.2, y: 18)] {
            path.addLine(to: point)
        }
        path.closeSubpath()
        return path.applying(CGAffineTransform(translationX: rect.minX, y: rect.minY).scaledBy(x: rect.width / 24, y: rect.height / 24))
    }
}

/// Дуга, выгнутая вверх, для знака Spotify.
struct SpotifyArc: Shape {
    func path(in rect: CGRect) -> Path {
        var path = Path()
        path.move(to: CGPoint(x: rect.minX, y: rect.maxY))
        path.addQuadCurve(to: CGPoint(x: rect.maxX, y: rect.maxY), control: CGPoint(x: rect.midX, y: rect.minY - rect.height * 0.4))
        return path
    }
}
