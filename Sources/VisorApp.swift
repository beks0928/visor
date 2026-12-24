import AppKit
import Carbon.HIToolbox
import SwiftUI

@main
struct VisorApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate

    init() {
        // Прежние установки остаются на русском: язык записывается до первой переведённой строки.
        AppLanguage.migrateExistingInstall()
    }

    var body: some Scene {
        // Окон нет: всё живёт в острове и в строке меню.
        Settings { EmptyView() }
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var statusItem: NSStatusItem?
    private var toggleItem: NSMenuItem?
    private var hookServer: HookServer?
    private var hookWatchdog: Timer?

    func applicationDidFinishLaunching(_ notification: Notification) {
        if let flag = CommandLine.arguments.firstIndex(of: "--snapshot"), flag + 1 < CommandLine.arguments.count {
            Snapshot.write(to: CommandLine.arguments[flag + 1])
            NSApp.terminate(nil)
            return
        }
        // Проверка «Инструментов» из терминала: файл со строками запросов, на каждую печатается ответ или «—».
        if let flag = CommandLine.arguments.firstIndex(of: "--tools-eval"), flag + 1 < CommandLine.arguments.count {
            let lines = (try? String(contentsOfFile: CommandLine.arguments[flag + 1], encoding: .utf8))?.split(separator: "\n") ?? []
            for line in lines {
                let result = ToolsEngine.evaluate(String(line), rates: .builtIn, defaultCurrency: "KZT")
                print("\(line)\t=>\t\(result?.headline ?? "—")")
            }
            fflush(stdout)
            exit(0)
        }
        // Проверка плеера из терминала: что видит «Сейчас играет» macOS и что выбрал плеер.
        if CommandLine.arguments.contains("--now-playing") {
            Task { @MainActor in
                let system = await SystemNowPlaying.read()
                print("helper:", SystemNowPlaying.helperPath ?? "нет", "system:", system.map { "\($0.bundleID ?? "?") \($0.title) playing=\($0.playing)" } ?? "nil")
                let player = PlayerController()
                await player.refresh()
                print("chosen:", player.nowPlaying.map { "\($0.source.id) \($0.title) playing=\(String(describing: $0.isPlaying))" } ?? "nil")
                print(player.debugSources)
                // Обложка при частых опросах, как с открытым плеером: опрос не должен обрывать её загрузку.
                let coverStart = Date()
                while player.nowPlaying != nil, player.cover == nil, Date().timeIntervalSince(coverStart) < 12 {
                    await player.refresh(includeWeb: false, event: true)
                    try? await Task.sleep(for: .milliseconds(200))
                }
                print("обложка:", player.cover.map { "\(Int($0.size.width))×\(Int($0.size.height)) через \(String(format: "%.1f", Date().timeIntervalSince(coverStart))) с" }
                    ?? "нет за \(String(format: "%.0f", Date().timeIntervalSince(coverStart))) с")
                var probe = player.nowPlaying
                if CommandLine.arguments.contains("--yandex-tab"), let source = WebService.all.first(where: { $0.source.id == "web-yandex" })?.source {
                    probe = NowPlaying(source: source, title: "Last Christmas", artist: "Wham!", album: "", duration: nil, position: nil,
                                       artworkURL: nil, isPlaying: nil, fetchedAt: Date())
                }
                if let track = probe, WebMusic.service(track.source) != nil {
                    PlayerController.shared.nowPlaying = track
                    switch await WebMusic.state(track) {
                    case .success(let liked): print("лайк:", liked)
                    case .failure(let failure): print("лайк: ошибка —", failure.text)
                    }
                    switch await WebMusic.playlists(track, withTrack: true) {
                    case .success(let lists): print("плейлисты:", lists.count, "с песней:", lists.filter { $0.contains == true }.count)
                    case .failure(let failure): print("плейлисты: ошибка —", failure.text)
                    }
                }
                fflush(stdout)
                exit(0)
            }
            return
        }
        NSApp.setActivationPolicy(.accessory)
        // Новая установка определяется первой: дальше запуск сам пишет настройки и создаёт папку данных.
        Onboarding.shared.detect(domain: Bundle.main.bundleIdentifier.flatMap { UserDefaults.standard.persistentDomain(forName: $0) },
                                 supportExists: FileManager.default.fileExists(atPath: VisorPaths.supportDir.path))
        SecretStore.delete("medkoalu-link") // связь с MedKoalu убрана: забытый ключ больше не нужен
        UserDefaults.standard.removeObject(forKey: "island.medkoaluTabAdded")
        IslandController.shared.start(openAtLaunch: CommandLine.arguments.contains("--open"))
        installStatusItem()
        HotKey.register(IslandPrefs.shared.hotKey)
        NotificationCenter.default.addObserver(forName: .visorHotKeyChanged, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.applyHotKeyToMenu() }
        }
        applyHotKeyToMenu()
        startAgents()
        // Снимки экрана, буфер и опрос плееров: у новых установок только у включённых вкладок (см. TabServices).
        TabServices.sync(model: IslandController.shared.model)
        HeadphonesWatch.shared.sync(enabled: IslandController.shared.model.enabledModules.contains(.headphones))
        FocusGuard.shared.sync(enabled: IslandController.shared.model.enabledModules.contains(.focus))
        TrackpadEdges.shared.sync(enabled: IslandController.shared.model.enabledModules.contains(.trackpad))
        SpotifyConnect.shared.startWatching()
        LidAwake.shared.start()
        PowerSaver.shared.start()
        ClosedLidActions.shared.start()
        HotspotFailover.shared.start()
        _ = TimeStore.shared // идущий таймер продолжается после перезапуска
        CalendarService.shared.start() // без запроса доступа: работает, только если он уже выдан
        UpdateChecker.shared.start()
        TelegramRelay.shared.start()
        // Первый запуск: остров раскрывается с экраном выбора вкладок.
        if Onboarding.shared.pending { IslandController.shared.open() }
    }

    /// Адреса visor://… от команды visor в терминале.
    func application(_ application: NSApplication, open urls: [URL]) {
        urls.forEach(VisorCLI.handle)
    }

    func applicationWillTerminate(_ notification: Notification) {
        hookServer?.stop()
        TrackpadEdges.shared.sync(enabled: false) // курсор возвращается, даже если закрыли посреди жеста
        LidAwake.shared.willQuit()
        IslandController.shared.stop()
    }

    /// Ретранслятор хуков, сервер на сокете и состояние агентов.
    private func startAgents() {
        HookRelay.install()
        // Хуки Claude, подключённые прежней версией, получают нынешние тайм-ауты: иначе вопрос в острове
        // жил бы 110 секунд и в приложении Claude.
        AgentInstaller.upgradeInstalled(.claude)
        AgentCenter.shared.start()
        startHookServer()
        // Если сокет пропал (его удалила другая копия Visor или очистка), сервер поднимается заново:
        // без него события агентов и звук «готово» молча не доходят.
        hookWatchdog = Timer.scheduledTimer(withTimeInterval: 15, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self, self.hookServer?.isReachable != true else { return }
                NSLog("Visor: сокет хуков пропал, запускаю сервер заново")
                self.hookServer?.stop()
                self.startHookServer()
            }
        }
    }

    private func startHookServer() {
        let server = HookServer()
        do {
            try server.start { request in
                Task { @MainActor in AgentCenter.shared.handle(request) }
            }
            hookServer = server
        } catch {
            hookServer = nil
            NSLog("Visor: сервер хуков не запустился: \(error)")
        }
    }

    private func installStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = item.button {
            button.image = NSImage(systemSymbolName: "eye.circle", accessibilityDescription: "Visor")
            button.image?.isTemplate = true
        }
        let menu = NSMenu()
        let toggle = NSMenuItem(title: String(localized: "Открыть остров"), action: #selector(toggleIsland), keyEquivalent: " ")
        toggle.keyEquivalentModifierMask = [.option]
        toggle.target = self
        menu.addItem(toggle)
        menu.addItem(.separator())
        if Feedback.repository != nil {
            let report = NSMenuItem(title: String(localized: "Сообщить о проблеме…"), action: #selector(reportProblem), keyEquivalent: "")
            report.target = self
            menu.addItem(report)
        }
        let quit = NSMenuItem(title: String(localized: "Выйти из Visor"), action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menu.addItem(quit)
        menu.delegate = self
        item.menu = menu
        statusItem = item
        toggleItem = toggle
    }

    /// Подпись сочетания в меню строки состояния следует настройке.
    private func applyHotKeyToMenu() {
        toggleItem?.keyEquivalentModifierMask = IslandPrefs.shared.hotKey.menuModifiers
    }

    @objc private func reportProblem() {
        Feedback.open(.bug)
    }

    @objc private func toggleIsland() {
        IslandController.shared.toggle()
    }
}

extension AppDelegate: NSMenuDelegate {
    func menuWillOpen(_ menu: NSMenu) {
        toggleItem?.title = IslandController.shared.model.isOpen ? String(localized: "Свернуть остров") : String(localized: "Открыть остров")
    }
}

/// Глобальная горячая клавиша с пробелом, сочетание выбирается в настройках. Carbon не требует системных разрешений.
@MainActor
enum HotKey {
    private static var ref: EventHotKeyRef?
    private static var handlerInstalled = false

    /// Возвращает false, если сочетание уже занято другим приложением.
    @discardableResult
    static func register(_ choice: HotKeyChoice) -> Bool {
        if !handlerInstalled {
            var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
            InstallEventHandler(GetApplicationEventTarget(), { _, _, _ in
                Task { @MainActor in IslandController.shared.toggle() }
                return noErr
            }, 1, &spec, nil, nil)
            handlerInstalled = true
        }
        if let ref {
            UnregisterEventHotKey(ref)
            self.ref = nil
        }
        let id = EventHotKeyID(signature: OSType(0x5649_534F), id: 1) // «VISO»
        var fresh: EventHotKeyRef?
        let status = RegisterEventHotKey(UInt32(kVK_Space), choice.carbonModifiers, id, GetApplicationEventTarget(), 0, &fresh)
        ref = status == noErr ? fresh : nil
        return status == noErr
    }
}
