import AppKit
import WebKit

/// Вход в музыкальные сервисы в большом обычном окне, а не в низком окне острова.
/// Окно делит хранилище входа с плеером острова (`WKWebsiteDataStore.default()`): вошли здесь, и остров уже в аккаунте.
/// Вход из Safari или Chrome Visor не берёт: их cookie защищены, а чтение чужих данных входа было бы небезопасно.
extension WebService2 {
    /// Страница входа, после которой сервис возвращает на свой сайт.
    var loginURL: URL {
        switch self {
        case .spotify: URL(string: "https://accounts.spotify.com/login?continue=https%3A%2F%2Fopen.spotify.com%2F")!
        case .yandex: URL(string: "https://passport.yandex.ru/auth?retpath=https%3A%2F%2Fmusic.yandex.ru%2F")!
        case .ytmusic: URL(string: "https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fmusic.youtube.com%2F")!
        case .soundcloud: URL(string: "https://soundcloud.com/signin")!
        }
    }

    /// Cookie, по которым видно, что вход состоялся: (домен, имя). Значения Visor не читает.
    var sessionCookies: [(domain: String, name: String)] {
        switch self {
        case .spotify: [("spotify.com", "sp_dc")]
        case .yandex: [("yandex.ru", "Session_id"), ("yandex.com", "Session_id"), ("yandex.kz", "Session_id")]
        case .ytmusic: [("youtube.com", "SAPISID"), ("youtube.com", "__Secure-3PAPISID")]
        case .soundcloud: [("soundcloud.com", "oauth_token")]
        }
    }

    /// Страницы входа: в окне острова они не открываются, их перехватывает большое окно.
    nonisolated static func isLoginPage(_ url: URL) -> Bool {
        guard let host = url.host?.lowercased() else { return false }
        let path = url.path.lowercased()
        if host == "accounts.google.com" || host == "accounts.spotify.com" || host.hasPrefix("passport.yandex.") { return true }
        if host == "secure.soundcloud.com" { return true }
        if host.hasSuffix("soundcloud.com"), path.hasPrefix("/signin") { return true }
        return false
    }

    nonisolated static func signedIn(cookies: [(domain: String, name: String)], service: WebService2) -> Bool {
        service.sessionCookies.contains { need in
            cookies.contains { $0.name == need.name && ($0.domain == need.domain || $0.domain.hasSuffix("." + need.domain)) }
        }
    }
}

@MainActor
final class SignInWindow: NSObject, WKNavigationDelegate, WKUIDelegate, NSWindowDelegate {
    static let shared = SignInWindow()

    private var window: NSWindow?
    private var webView: WKWebView?
    private var popup: NSWindow?
    private var service: WebService2 = .spotify
    private var check: Timer?
    private var lastShown = Date.distantPast
    /// Сессия, которая была до открытия окна. Окно закрывается само, только когда появилась новая:
    /// иначе при уже выполненном входе оно закрывалось сразу, не дав ничего сделать.
    private var baseline: Set<Int> = []

    /// Открывает окно входа. `url`: страница, которую сайт сам хотел открыть для входа (например, Google из YouTube Music).
    func show(_ service: WebService2, url: URL? = nil) {
        // Окно уже открыто: просто ведём его на нужную страницу, без повторного вывода на передний план.
        if window?.isVisible == true {
            if let url { webView?.load(URLRequest(url: url)) }
            return
        }
        // Страховка от петли: не чаще раза в 3 секунды.
        guard Date().timeIntervalSince(lastShown) > 3 else { return }
        lastShown = Date()
        self.service = service
        IslandController.shared.close(restoreFocus: false)
        let web = webView ?? makeWebView()
        let window = self.window ?? makeWindow(web)
        window.title = String(localized: "Вход в \(service.title) для Visor")
        window.center()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        Task {
            baseline = await sessionSignature()
            web.load(URLRequest(url: url ?? service.loginURL))
            check?.invalidate()
            // Некоторые сайты входят без перехода на новую страницу: проверяем и по таймеру.
            check = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { _ in
                Task { @MainActor in await SignInWindow.shared.checkSignedIn() }
            }
        }
    }

    private func makeWebView() -> WKWebView {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .default()
        config.preferences.javaScriptCanOpenWindowsAutomatically = true
        let web = WKWebView(frame: .zero, configuration: config)
        web.customUserAgent = WebPlayer.safariAgent
        web.navigationDelegate = self
        web.uiDelegate = self
        webView = web
        return web
    }

    private func makeWindow(_ web: WKWebView) -> NSWindow {
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 980, height: 760),
                              styleMask: [.titled, .closable, .resizable, .miniaturizable], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = web
        window.delegate = self
        window.minSize = NSSize(width: 520, height: 520)
        self.window = window
        return window
    }

    /// Отпечаток cookie сессии этого сервиса (имя, домен, значение). Значения нигде не сохраняются и не показываются.
    private func sessionSignature() async -> Set<Int> {
        let all = await WKWebsiteDataStore.default().httpCookieStore.allCookies()
        let wanted = service.sessionCookies
        return Set(all.filter { cookie in
            let domain = cookie.domain.trimmingCharacters(in: CharacterSet(charactersIn: "."))
            return wanted.contains { $0.name == cookie.name && (domain == $0.domain || domain.hasSuffix("." + $0.domain)) }
        }.map { "\($0.domain)|\($0.name)|\($0.value)".hashValue })
    }

    func checkSignedIn() async {
        guard window?.isVisible == true, check != nil else { return }
        let now = await sessionSignature()
        if !now.isEmpty, now != baseline, await currentlySignedIn() { finish(signedIn: true) }
    }

    private func currentlySignedIn() async -> Bool {
        let all = await WKWebsiteDataStore.default().httpCookieStore.allCookies()
        let pairs = all.map { (domain: $0.domain.trimmingCharacters(in: CharacterSet(charactersIn: ".")), name: $0.name) }
        return WebService2.signedIn(cookies: pairs, service: service)
    }

    /// Вход состоялся или окно закрыли: остров перечитывает сервис уже с новыми данными входа.
    private func finish(signedIn: Bool) {
        check?.invalidate()
        check = nil
        popup?.orderOut(nil)
        popup = nil
        window?.orderOut(nil)
        webView?.load(URLRequest(url: URL(string: "about:blank")!))
        WebPlayer.shared.reloadAfterSignIn(service, signedIn: signedIn)
    }

    nonisolated func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        Task { @MainActor in await SignInWindow.shared.checkSignedIn() }
    }

    /// «Войти через Google / Apple / VK» открывает настоящее всплывающее окно: после входа оно само закрывается
    /// и передаёт вход странице сервиса, как в обычном браузере.
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration,
                 for navigationAction: WKNavigationAction, windowFeatures: WKWindowFeatures) -> WKWebView? {
        let child = WKWebView(frame: .zero, configuration: configuration)
        child.customUserAgent = WebPlayer.safariAgent
        child.uiDelegate = self
        child.navigationDelegate = self
        let panel = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 680),
                             styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
        panel.isReleasedWhenClosed = false
        panel.contentView = child
        panel.title = navigationAction.request.url?.host ?? String(localized: "Вход")
        if let parent = window {
            parent.addChildWindow(panel, ordered: .above)
            let frame = parent.frame
            panel.setFrameOrigin(NSPoint(x: frame.midX - 260, y: frame.midY - 340))
        } else {
            panel.center()
        }
        panel.makeKeyAndOrderFront(nil)
        popup = panel
        return child
    }

    /// Всплывающее окно закрыло само себя (вход через Google готов).
    func webViewDidClose(_ webView: WKWebView) {
        guard let popup, popup.contentView === webView else { return }
        window?.removeChildWindow(popup)
        popup.orderOut(nil)
        self.popup = nil
        Task { await checkSignedIn() }
    }

    func windowWillClose(_ notification: Notification) {
        guard (notification.object as? NSWindow) === window, check != nil else { return }
        // Закрыли вручную: остров перезагружается, только если вход есть.
        Task {
            let signed = await currentlySignedIn()
            finish(signedIn: signed)
        }
    }
}
