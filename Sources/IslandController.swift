import AppKit
import SwiftUI

/// Окно острова: без рамки, поверх строки меню, не забирает фокус у других приложений.
final class IslandPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    /// Клавиши, которые не взяло ни одно поле, гасятся здесь: иначе macOS пищит на каждое нажатие.
    /// Esc сворачивает остров.
    override func keyDown(with event: NSEvent) {
        _ = MainActor.assumeIsolated { IslandController.shared.handleKey(event) }
    }
}

/// Окно острова не активно, и по умолчанию первое нажатие по нему тратится на «пробуждение» окна, а действие срабатывает
/// только со второго. Здесь первое нажатие работает сразу.
final class IslandHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@MainActor
final class IslandController {
    static let shared = IslandController()

    let model = IslandModel()

    private var panel: IslandPanel?
    private var monitors: [Any] = []
    private var idleTimer: Timer?
    private var rotationTimer: Timer?
    private var outsideSince: Date?

    private let normalSize = CGSize(width: 860, height: 380)
    /// Обычный размер, а при развёрнутом тексте песни окно вырастает вниз, но не выходит за экран.
    private var expandedSize: CGSize {
        // Вопрос об обновлении занимает строку над страницей: окно вырастает на её высоту, страницы не сжимаются.
        let banner: CGFloat = UpdateChecker.shared.promptVisible ? UpdateBanner.height + 10 : 0
        let wanted: CGFloat = (model.lyricsExpanded ? 680 : (model.coverExpanded ? 500 : normalSize.height)) + banner
        let room = screen.visibleFrame.height - 16
        return CGSize(width: normalSize.width, height: max(normalSize.height, min(wanted, room)))
    }
    private let prefs = IslandPrefs.shared
    /// Экран, на котором остров стоит сейчас при выборе «Где курсор».
    private var cursorScreen: NSScreen?
    private var rotationTicks = 0

    // MARK: Геометрия выреза

    /// Экран, куда остров перетащили. nil: остров на вырезе или того экрана сейчас нет (тогда остров на вырезе).
    private var floatingScreen: NSScreen? {
        guard let position = prefs.position else { return nil }
        return NSScreen.screens.first { $0.localizedName == position.screen }
    }

    /// Остров снят с выреза: стоит у края, его сейчас тащат или он долетает до края.
    private var isFloating: Bool { drag != nil || settling || floatingScreen != nil }

    /// Перетащенный остров живёт на своём экране, остальное время на экране по настройке.
    private var screen: NSScreen { floatingScreen ?? homeScreen }

    /// Экран по настройке, где остров стоит на вырезе. «Авто»: с вырезом, иначе основной (тот, где строка меню).
    private var homeScreen: NSScreen {
        let primary = NSScreen.screens.first ?? NSScreen.main
        let notched = NSScreen.screens.first { $0.safeAreaInsets.top > 0 }
        switch prefs.screen {
        case .auto: return (notched ?? primary) ?? NSScreen.screens[0]
        case .main: return primary ?? NSScreen.screens[0]
        case .cursor: return cursorScreen ?? (notched ?? primary) ?? NSScreen.screens[0]
        }
    }

    /// Вырез экрана. Если его нет (старые Mac, внешний монитор), остров рисует свой такой же по центру строки меню.
    private var metrics: NotchMetrics.Result { metrics(for: screen) }

    private func metrics(for target: NSScreen) -> NotchMetrics.Result {
        NotchMetrics.resolve(screenWidth: target.frame.width, left: target.auxiliaryTopLeftArea?.width,
                             right: target.auxiliaryTopRightArea?.width, safeTop: target.safeAreaInsets.top,
                             menuBar: NSStatusBar.system.thickness)
    }

    /// Окно лежачего острова, пока его настоящая ширина не измерена: глазок и самая длинная таблетка рядом.
    private var lyingFallback: CGSize {
        let wings = IslandLayout.wings(for: model)
        return CGSize(width: max(56, wings.left + wings.right + 6), height: EdgeDock.thickness)
    }

    private let standingFallback = CGSize(width: EdgeDock.verticalWidth, height: EdgeDock.verticalLength)

    /// Измеренная капсула этого вида (лежачая или стоячая). nil: сейчас нарисована другая или ещё никакая.
    private func measuredPill(vertical: Bool) -> CGSize? {
        guard model.pillVertical == vertical, model.pillSize.width > 1, model.pillSize.height > 1 else { return nil }
        return CGSize(width: ceil(model.pillSize.width), height: ceil(model.pillSize.height))
    }

    /// Окно свёрнутого острова у края: по размеру самой капсулы.
    private func dockedSize(_ edge: DockEdge) -> CGSize {
        measuredPill(vertical: edge.vertical) ?? (edge.vertical ? standingFallback : lyingFallback)
    }

    /// Свёрнутый остров на вырезе этого экрана.
    private func homeFrame(on target: NSScreen) -> NSRect {
        let m = metrics(for: target)
        let wings = IslandLayout.wings(for: model)
        return NSRect(x: target.frame.minX + m.minX - wings.left, y: target.frame.maxY - m.height,
                      width: wings.left + m.width + wings.right, height: m.height)
    }

    private var notchWidth: CGFloat { metrics.width }
    private var notchHeight: CGFloat { metrics.height }

    /// Левый край выреза в координатах экрана.
    private var notchMinX: CGFloat { screen.frame.minX + metrics.minX }

    /// Экран под курсором.
    private func screenUnderCursor() -> NSScreen? {
        let mouse = NSEvent.mouseLocation
        return NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) }
    }

    private func frame(open: Bool) -> NSRect {
        // Перетащенный остров стоит у своего края и раскрывается от него внутрь экрана.
        if let floatingScreen, let position = prefs.position {
            let area = floatingScreen.visibleFrame
            let closed = EdgeDock.closedFrame(edge: position.edge, along: position.along, size: dockedSize(position.edge), in: area)
            guard open else { return closed }
            return EdgeDock.openFrame(edge: position.edge, closed: closed, size: expandedSize, in: area)
        }
        let y = screen.frame.maxY
        if open {
            return NSRect(
                x: screen.frame.midX - expandedSize.width / 2,
                y: y - expandedSize.height,
                width: expandedSize.width,
                height: expandedSize.height
            )
        }
        // Свёрнутый остров прилегает к вырезу: узкие крылья по содержимому, а не симметрично по экрану.
        // Спрятанные глазок и таблетка места не занимают: остров сжимается до самого выреза.
        let wings = IslandLayout.wings(for: model)
        let width = wings.left + notchWidth + wings.right
        let height = notchHeight
        return NSRect(x: notchMinX - wings.left, y: y - height, width: width, height: height)
    }

    // MARK: Жизненный цикл

    func start(openAtLaunch: Bool) {
        let panel = IslandPanel(
            contentRect: frame(open: false),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.level = .statusBar
        panel.isMovable = false
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        self.panel = panel

        model.onPillResize = { [weak self] in self?.pillResized() }
        TimeStore.shared.onFinish = { [weak self] in self?.timerFinished() }
        rebuildContent()
        panel.orderFrontRegardless()
        installMonitors()

        // Запрос прав: остров раскрывается на «Агентах», решение за вами.
        AgentCenter.shared.onNeedsAnswer = { [weak self] in
            guard let self else { return }
            model.select(.agents)
            if !model.isOpen { open() }
        }
        // Правая таблетка сменяется через заданное число секунд, пока остров свёрнут и курсор не на нём.
        rotationTimer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in
                // Срок временного скрытия вышел: остров возвращается. Ширина следует за тем, что сейчас показано.
                if let self, let until = self.prefs.hiddenUntil, until <= Date() { self.prefs.hiddenUntil = nil }
                AlertCenter.shared.evaluate()
                // Жест перетаскивания потерялся (кнопку отпустили вне окна): остров встаёт туда, где он сейчас.
                if let self, self.drag != nil, NSEvent.pressedMouseButtons & 1 == 0 { self.dragEnded() }
                self?.syncWings()
                self?.keepOnNotch()
                guard let self, !self.model.isOpen, !self.model.isHovering, self.model.capsuleItems.count > 1 else { return }
                self.rotationTicks += 1
                if self.rotationTicks >= self.prefs.rotationSeconds {
                    self.rotationTicks = 0
                    self.model.rotation += 1
                }
            }
        }

        // Экраны меняются не одним шагом: после сна с закрытой крышкой встроенный экран сначала приходит временным,
        // а вырез и размеры появляются чуть позже. Поэтому раскладка повторяется ещё дважды.
        NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main
        ) { [weak self] _ in
            Task { @MainActor in self?.relayoutSettled() }
        }
        let workspace = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.didWakeNotification, NSWorkspace.screensDidWakeNotification, NSWorkspace.activeSpaceDidChangeNotification] {
            workspace.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                Task { @MainActor in self?.relayoutSettled() }
            }
        }
        NotificationCenter.default.addObserver(forName: .visorWingsChanged, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.syncWings() }
        }
        NotificationCenter.default.addObserver(forName: .visorPositionChanged, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.relayout() }
        }
        NotificationCenter.default.addObserver(forName: .visorScreenChoiceChanged, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in
                self?.cursorScreen = self?.screenUnderCursor()
                self?.relayout()
            }
        }

        // Опрос плееров и сайтов запускает TabServices: у новых установок только при включённой вкладке «Медиа».
        // Новая вкладка YouTube, TikTok или другого сайта выходит в таблетку сразу, дальше идёт обычная ротация.
        SiteWatcher.shared.onNew = { [weak self] in
            guard let self, let index = model.capsuleItems.firstIndex(of: .site) else { return }
            model.rotation = index
            rotationTicks = 0
        }
        updateBattery()
        Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.updateBattery() }
        }

        if openAtLaunch { open() }
    }

    /// Таблетка заряда появляется, только когда он ниже 20 % и Mac не на зарядке.
    private func updateBattery() {
        let reading = SystemMonitor.battery()
        model.lowBattery = (reading.map { $0.percent < 20 && !$0.onPower } ?? false) ? reading?.percent : nil
    }

    func stop() {
        monitors.forEach { NSEvent.removeMonitor($0) }
        monitors.removeAll()
        removeDragMonitor()
        idleTimer?.invalidate()
    }

    private func rebuildContent() {
        guard let panel else { return }
        model.floating = isFloating
        // Пока остров тащат или он долетает до края, его вид ведёт само перетаскивание.
        if drag == nil, !settling {
            model.dockEdge = floatingScreen != nil ? prefs.position?.edge : nil
            model.dockAlong = prefs.position?.along ?? 0.5
        }
        let view = IslandView(
            model: model,
            notchWidth: notchWidth,
            rowHeight: notchHeight,
            onToggle: { [weak self] in self?.toggle() },
            onClose: { [weak self] in self?.close() }
        )
        // Вид обновляется на месте. Замена вида на каждую смену рабочего стола оставляла в окне связи со старым видом,
        // и память росла, пока Visor работает.
        if let host = panel.contentView as? IslandHostingView<IslandView> { host.rootView = view } else { panel.contentView = Self.host(view) }
    }

    /// Вид острова для окна. Размер окна задаёт только контроллер: без этого SwiftUI растягивал окно обратно под прежнее
    /// содержимое, и остров, который взяли с выреза, оставался во всю свою длину, пока его тащили.
    static func host<Content: View>(_ view: Content) -> IslandHostingView<Content> {
        let host = IslandHostingView(rootView: view)
        host.sizingOptions = []
        host.autoresizingMask = [.width, .height]
        return host
    }

    /// Ширина свёрнутого острова под то, что сейчас показано (глазок, таблетка). Окно меняется, только если ширина другая.
    private var lastWings: (left: CGFloat, right: CGFloat) = (-1, -1)

    private func syncWings() {
        let wings = IslandLayout.wings(for: model)
        guard wings.left != lastWings.left || wings.right != lastWings.right else { return }
        lastWings = wings
        guard !model.isOpen, drag == nil, !settling else { return }
        panel?.setFrame(frame(open: false), display: true)
    }

    // MARK: Перетаскивание

    /// Остров тащат: насколько середина капсулы смещена от курсора. nil: остров не тащат.
    private var drag: CGSize?
    /// Остров отпустили, и он долетает до своего края.
    private var settling = false
    private var settleTimer: Timer?
    private var settleFrom = NSRect.zero
    private var settleTo = NSRect.zero
    private var settleBegan = Date()
    private var settleDone: (() -> Void)?
    private let overlay = DockOverlay()
    /// Последние измеренные размеры лежачей и стоячей капсулы: по ним считается место у края.
    private var lastLying: CGSize?
    private var lastStanding: CGSize?
    private var fitGeneration = 0
    /// До этого времени окно не подгоняется под капсулу: она ещё доезжает до нового размера.
    private var fitQuietUntil = Date.distantPast

    private var lyingPill: CGSize { measuredPill(vertical: false) ?? lastLying ?? CGSize(width: 150, height: EdgeDock.thickness) }
    private var standingPill: CGSize { measuredPill(vertical: true) ?? lastStanding ?? CGSize(width: EdgeDock.verticalWidth, height: 92) }

    /// Экран, над которым эта точка.
    private func screen(at point: CGPoint) -> NSScreen {
        NSScreen.screens.first { NSMouseInRect(point, $0.frame, false) } ?? screenUnderCursor() ?? screen
    }

    /// Куда встанет остров, если отпустить его с серединой капсулы в этой точке: к ближайшему краю или обратно на вырез.
    private func dockTarget(center: CGPoint) -> (target: EdgeDock.Target, screen: NSScreen) {
        let target = screen(at: center)
        // На вырез остров возвращается только на своём экране по настройке.
        let home = target.frame == homeScreen.frame ? homeFrame(on: target) : NSRect.null
        // Край выбирается по треугольнику экрана, в котором курсор.
        return (EdgeDock.target(center: center, pointer: NSEvent.mouseLocation, area: target.visibleFrame, bounds: target.frame,
                                home: home, lying: lyingPill, standing: standingPill), target)
    }

    /// Свёрнутый остров взяли и ведут. Он сразу становится капсулой по размеру содержимого и едет за курсором;
    /// ближайший край светится и притягивает его.
    func dragChanged() {
        dragSteps += 1
        guard let panel, !model.isOpen, !settling else { return }
        let mouse = NSEvent.mouseLocation
        if drag == nil {
            // Лежачую капсулу у края ведут за то место, за которое взялись. С выреза и стоячая встаёт серединой под курсор.
            var offset = CGSize.zero
            if floatingScreen != nil, prefs.position?.edge.vertical == false {
                offset = CGSize(width: panel.frame.midX - mouse.x, height: panel.frame.midY - mouse.y)
            }
            drag = offset
            dragOrigin = panel.frame
            // Esc во время перетаскивания отменяет его. Клавиши идут активной программе, поэтому на время перетаскивания
            // клавиатура у Visor; после него возвращается туда, где была.
            if !CommandLine.arguments.contains("--snapshot") { focusForTyping() }
            // Вид меняется через модель, без пересборки окна: иначе жест перетаскивания оборвался бы.
            model.floating = true
            model.dockEdge = nil
            model.dockAlong = 0.5
        }
        guard let offset = drag else { return }
        let raw = CGPoint(x: mouse.x + offset.width, y: mouse.y + offset.height)
        let (target, screen) = dockTarget(center: raw)
        // У края остров подтягивается к своему месту. Над вырезом идёт за курсором как есть.
        let center = target.home ? raw : EdgeDock.magnetized(center: raw, edge: target.edge, pill: lyingPill, in: screen.visibleFrame)
        // Окно с запасом под самую длинную таблетку, капсула посередине него. Размер задаётся каждый раз заново.
        let size = lyingFallback
        panel.setFrame(NSRect(x: center.x - size.width / 2, y: center.y - size.height / 2, width: size.width, height: size.height), display: true)
        // В самопроверке свет на экран не выводится.
        if !CommandLine.arguments.contains("--snapshot") { overlay.show(target, area: screen.visibleFrame, screen: screen) }
    }

    /// Где было окно острова, когда его взяли: туда он возвращается по Esc.
    private var dragOrigin: NSRect?
    /// Перетаскивание отменили по Esc, а кнопка мыши ещё зажата.
    private var dragCancelled = false

    /// Esc во время перетаскивания: свет гаснет, капсула долетает обратно на прежнее место (к краю или к вырезу),
    /// и остров принимает прежний вид. Место в настройках не меняется.
    private func cancelDrag() {
        guard let panel, drag != nil else { return }
        let origin = dragOrigin ?? frame(open: false)
        drag = nil
        dragOrigin = nil
        dragCancelled = true
        overlay.hide()
        let size = panel.frame.size
        let back = NSRect(x: origin.midX - size.width / 2, y: origin.midY - size.height / 2, width: size.width, height: size.height)
        settling = true
        glide(from: panel.frame, to: back) { [weak self] in
            guard let self else { return }
            settling = false
            relayout()
        }
        releaseFocus()
    }

    /// Сколько раз остров подвинули за курсором (для самопроверки).
    private var dragSteps = 0

    /// Где нажали на свёрнутый остров (на экране): отсюда может начаться перетаскивание.
    private var pressPoint: CGPoint?
    /// Сдвиг, с которого нажатие считается перетаскиванием, а не кликом.
    private static let dragThreshold: CGFloat = 5

    /// Слежение за мышью на уровне окна, а не жестом SwiftUI. Жест обрывался, как только остров менял вид (с выреза
    /// в капсулу), а размер окна, изменённый внутри его обработчика, SwiftUI возвращал прежним: остров, взятый с выреза,
    /// оставался во всю свою длину. `location` — точка события в окне. true: событие забрано и до SwiftUI не доходит,
    /// поэтому после перетаскивания остров не раскрывается как от клика.
    private func trackDrag(_ type: NSEvent.EventType, windowNumber: Int, location: CGPoint, keyCode: UInt16 = 0) -> Bool {
        switch type {
        case .keyDown:
            // Esc: остров возвращается туда, откуда его взяли.
            guard keyCode == 53, drag != nil else { return false }
            cancelDrag()
            return true
        case .leftMouseDown:
            pressPoint = nil
            dragCancelled = false
            guard let panel, windowNumber == panel.windowNumber, !model.isOpen, !settling else { return false }
            pressPoint = panel.convertPoint(toScreen: location)
            return false
        case .leftMouseDragged:
            // Перетаскивание отменили по Esc: пока кнопку не отпустят, остров за курсором не едет.
            if dragCancelled { return true }
            if drag != nil {
                dragChanged()
                return true
            }
            guard let pressPoint, let panel, windowNumber == panel.windowNumber, !model.isOpen else { return false }
            let now = panel.convertPoint(toScreen: location)
            guard hypot(now.x - pressPoint.x, now.y - pressPoint.y) >= Self.dragThreshold else { return false }
            dragChanged()
            return drag != nil
        case .leftMouseUp:
            pressPoint = nil
            // После отмены отпущенная кнопка не считается кликом: остров не раскрывается.
            if dragCancelled {
                dragCancelled = false
                return true
            }
            guard drag != nil else { return false }
            dragEnded()
            return true
        default:
            return false
        }
    }

    private var dragMonitor: Any?

    private func installDragMonitor() {
        guard dragMonitor == nil else { return }
        dragMonitor = NSEvent.addLocalMonitorForEvents(matching: [.leftMouseDown, .leftMouseDragged, .leftMouseUp, .keyDown]) { [weak self] event in
            let type = event.type, number = event.windowNumber, location = event.locationInWindow
            let key = type == .keyDown ? event.keyCode : 0
            let taken = MainActor.assumeIsolated { self?.trackDrag(type, windowNumber: number, location: location, keyCode: key) ?? false }
            return taken ? nil : event
        }
    }

    private func removeDragMonitor() {
        if let dragMonitor { NSEvent.removeMonitor(dragMonitor) }
        dragMonitor = nil
    }

    struct DragProbe {
        /// Ширина окна на вырезе.
        var home: CGFloat = 0
        /// Размер окна на каждом шаге, пока остров ведут.
        var sizes: [CGSize] = []
        /// Сколько раз остров подвинули за курсором.
        var steps = 0
        /// Капсула в руке по размеру содержимого.
        var pill = CGSize.zero
        /// Остров отпустили, и он встал на место.
        var placed = false
        var position: IslandPosition?
        /// Окно после долёта и рамка, где оно должно стоять.
        var landed = NSRect.zero
        var expected = NSRect.zero
        /// Клик без сдвига перетаскиванием не считается.
        var clickStartsDrag = false
        /// Esc посреди перетаскивания: остров вернулся на прежнее место, место не записано, дальше за курсором не едет.
        var escReturned = false
        var escPlaced = false
        var escIgnoresDrag = false
    }

    /// Самопроверка на настоящем окне острова (прозрачном): его берут с выреза, ведут и отпускают.
    /// События мыши подаются приложению, как настоящие; курсор не двигается, место в настройки не пишется.
    func dragProbe() -> DragProbe {
        var probe = DragProbe()
        let panel = IslandPanel(contentRect: frame(open: false), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.level = .statusBar
        panel.alphaValue = 0
        panel.ignoresMouseEvents = true
        self.panel = panel
        placeProbe = { position in
            probe.placed = true
            probe.position = position
        }
        rebuildContent()
        installDragMonitor()
        panel.orderFrontRegardless()
        func spin(_ seconds: TimeInterval) { RunLoop.main.run(until: Date().addingTimeInterval(seconds)) }
        func send(_ type: NSEvent.EventType, _ point: CGPoint) {
            guard let event = NSEvent.mouseEvent(with: type, location: point, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                                 windowNumber: panel.windowNumber, context: nil, eventNumber: 0, clickCount: 1,
                                                 pressure: type == .leftMouseUp ? 0 : 1) else { return }
            NSApp.sendEvent(event)
        }
        spin(0.3)
        probe.home = panel.frame.width
        let start = CGPoint(x: 24, y: panel.frame.height / 2)
        // Нажали и чуть дрогнули: перетаскивание не начинается. Кнопку здесь не отпускают: клик раскрыл бы остров
        // и забрал бы клавиатуру у вашего окна.
        send(.leftMouseDown, start)
        send(.leftMouseDragged, CGPoint(x: start.x + 2, y: start.y))
        probe.clickStartsDrag = drag != nil
        spin(0.05)
        // Взяли и повели.
        dragSteps = 0
        send(.leftMouseDown, start)
        spin(0.05)
        for step in 1...8 {
            send(.leftMouseDragged, CGPoint(x: start.x + CGFloat(step) * 3, y: start.y))
            spin(0.03)
            probe.sizes.append(panel.frame.size)
        }
        probe.steps = dragSteps
        probe.pill = model.pillVertical ? .zero : model.pillSize
        send(.leftMouseUp, CGPoint(x: start.x + 24, y: start.y))
        spin(EdgeDock.settle + 0.35)
        probe.landed = panel.frame
        if let position = probe.position, let target = NSScreen.screens.first(where: { $0.localizedName == position.screen }) {
            probe.expected = EdgeDock.closedFrame(edge: position.edge, along: position.along,
                                                  size: position.edge.vertical ? standingFallback : lyingFallback, in: target.visibleFrame)
        } else if probe.placed {
            // Курсор оказался над вырезом: остров вернулся бы на него, окно остаётся там, где его отпустили.
            probe.expected = probe.landed
        }
        // Esc: взяли с прежнего места, повели, нажали Esc, повели ещё и отпустили.
        relayout()
        spin(0.2)
        let before = panel.frame
        let placedFirst = probe.placed
        probe.placed = false
        send(.leftMouseDown, start)
        spin(0.03)
        for step in 1...4 {
            send(.leftMouseDragged, CGPoint(x: start.x + CGFloat(step) * 30, y: start.y - CGFloat(step) * 20))
            spin(0.03)
        }
        if let esc = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                      windowNumber: panel.windowNumber, context: nil, characters: "\u{1b}", charactersIgnoringModifiers: "\u{1b}",
                                      isARepeat: false, keyCode: 53) {
            NSApp.sendEvent(esc)
        }
        spin(0.03)
        let steps = dragSteps
        send(.leftMouseDragged, CGPoint(x: start.x + 200, y: start.y - 200))
        spin(0.03)
        probe.escIgnoresDrag = dragSteps == steps && drag == nil
        send(.leftMouseUp, CGPoint(x: start.x + 200, y: start.y - 200))
        spin(EdgeDock.settle + 0.35)
        probe.escPlaced = probe.placed
        probe.placed = placedFirst
        probe.escReturned = abs(panel.frame.minX - before.minX) < 1 && abs(panel.frame.minY - before.minY) < 1
            && abs(panel.frame.width - before.width) < 1 && !model.isOpen
        removeDragMonitor()
        placeProbe = nil
        drag = nil
        pressPoint = nil
        settling = false
        settleTimer?.invalidate()
        settleTimer = nil
        model.floating = false
        model.dockEdge = nil
        model.isOpen = false
        panel.orderOut(nil)
        self.panel = nil
        return probe
    }

    /// Остров отпустили: он долетает до ближайшего края и остаётся там. Над вырезом возвращается на вырез.
    func dragEnded() {
        guard let panel, let offset = drag else { return }
        drag = nil
        dragOrigin = nil
        overlay.hide()
        releaseFocus()
        let mouse = NSEvent.mouseLocation
        let (target, screen) = dockTarget(center: CGPoint(x: mouse.x + offset.width, y: mouse.y + offset.height))
        if target.home {
            place(nil)
            return
        }
        let position = IslandPosition(screen: screen.localizedName, edge: target.edge, along: target.along)
        // Капсула сразу принимает вид для своего края (у бокового встаёт вертикально) и долетает до места.
        let shown = CGPoint(x: panel.frame.midX, y: panel.frame.midY)
        let vertical = target.edge.vertical
        let size = vertical ? standingFallback : lyingFallback
        let pill = vertical ? standingPill : lyingPill
        let end = EdgeDock.closedFrame(edge: target.edge, along: target.along, size: size, in: screen.visibleFrame)
        // Откуда лететь: окно того же размера, в котором капсула стоит там, где её отпустили.
        let t = CGFloat(target.along)
        let start = vertical
            ? NSRect(x: shown.x - size.width / 2, y: shown.y + t * (size.height - pill.height) + pill.height / 2 - size.height,
                     width: size.width, height: size.height)
            : NSRect(x: shown.x - t * (size.width - pill.width) - pill.width / 2, y: shown.y - size.height / 2,
                     width: size.width, height: size.height)
        settling = true
        model.dockEdge = target.edge
        model.dockAlong = target.along
        glide(from: start, to: end) { [weak self] in
            guard let self else { return }
            settling = false
            place(position)
        }
    }

    /// Остров встал на место: оно запоминается, окно и вид приводятся к нему.
    private func place(_ position: IslandPosition?) {
        if let placeProbe {
            placeProbe(position)
        } else if prefs.position == position {
            relayout()
        } else {
            prefs.position = position
        }
    }

    /// Самопроверка подменяет запись места в настройки: настоящие настройки она не трогает.
    private var placeProbe: ((IslandPosition?) -> Void)?

    /// Долёт окна: только сдвиг, размер тот же.
    private func glide(from start: NSRect, to end: NSRect, done: @escaping () -> Void) {
        settleTimer?.invalidate()
        settleFrom = start
        settleTo = end
        settleBegan = Date()
        settleDone = done
        panel?.setFrame(start, display: true)
        let timer = Timer(timeInterval: 1.0 / 120, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.glideStep() }
        }
        // В общем режиме: таймер идёт и пока система ещё ведёт жест мыши.
        RunLoop.main.add(timer, forMode: .common)
        settleTimer = timer
    }

    private func glideStep() {
        let progress = Date().timeIntervalSince(settleBegan) / EdgeDock.settle
        let t = CGFloat(EdgeDock.ease(progress))
        panel?.setFrameOrigin(CGPoint(x: settleFrom.minX + (settleTo.minX - settleFrom.minX) * t,
                                      y: settleFrom.minY + (settleTo.minY - settleFrom.minY) * t))
        guard progress >= 1 else { return }
        settleTimer?.invalidate()
        settleTimer = nil
        let done = settleDone
        settleDone = nil
        done?()
    }

    /// Капсула у края изменила размер (сменилась таблетка): окно подстраивается под неё. Растёт сразу, а сжимается чуть позже,
    /// когда капсула уже доехала до нового размера: иначе окно обрезало бы её на ходу.
    private func pillResized() {
        if let size = measuredPill(vertical: model.pillVertical) {
            if model.pillVertical { lastStanding = size } else { lastLying = size }
        }
        guard let panel, !model.isOpen, drag == nil, !settling, floatingScreen != nil, let position = prefs.position else { return }
        let want = dockedSize(position.edge)
        let have = panel.frame.size
        guard abs(want.width - have.width) > 0.5 || abs(want.height - have.height) > 0.5 else { return }
        let grown = CGSize(width: max(want.width, have.width), height: max(want.height, have.height))
        if grown != have {
            panel.setFrame(EdgeDock.closedFrame(edge: position.edge, along: position.along, size: grown, in: screen.visibleFrame), display: true)
        }
        guard grown != want else { return }
        fitGeneration += 1
        let generation = fitGeneration
        fitQuietUntil = Date().addingTimeInterval(0.4)
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
            guard let self, generation == fitGeneration, !model.isOpen, drag == nil, !settling, floatingScreen != nil else { return }
            self.panel?.setFrame(frame(open: false), display: true)
        }
    }

    /// Пункт меню «Вернуть к вырезу».
    func returnToNotch() { prefs.position = nil }

    private func relayoutSettled() {
        relayout()
        for delay in [0.6, 2.0] {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in self?.relayout() }
        }
    }

    /// Свёрнутый остров должен стоять ровно на вырезе. Если он съехал (сменился экран, Mac проснулся,
    /// macOS переставила окно), он возвращается на место. Раскрытый и наведённый остров не трогаем.
    private func keepOnNotch() {
        guard let panel, !model.isOpen, !model.isHovering, drag == nil, !settling, Date() >= fitQuietUntil else { return }
        let want = frame(open: false)
        let have = panel.frame
        if abs(have.minX - want.minX) > 1 || abs(have.maxY - want.maxY) > 1 || abs(have.width - want.width) > 1 || abs(have.height - want.height) > 1 {
            panel.setFrame(want, display: true)
        }
    }

    private func relayout() {
        panel?.setFrame(frame(open: model.isOpen), display: true)
        rebuildContent()
    }

    // MARK: Открытие и закрытие

    /// Горячая клавиша и клик по острову. Если остров раскрылся сам (запрос агента), первое нажатие отдаёт ему клавиатуру,
    /// второе сворачивает.
    func toggle() {
        if model.isOpen {
            if prefs.keyboardControl, !NSApp.isActive { focusForTyping() } else { close() }
        } else {
            open(userInitiated: true)
        }
    }

    /// `userInitiated`: остров открыт вами (клавиша или клик), и ему можно отдать клавиатуру.
    /// Открытый самим (запрос агента, файл над вырезом) он клавиатуру не забирает: набор текста в другом окне не прерывается.
    func open(userInitiated: Bool = false) {
        model.isOpen = true
        panel?.setFrame(frame(open: true), display: true)
        outsideSince = nil
        startIdleTimer()
        if userInitiated, prefs.keyboardControl { focusForTyping() }
    }

    /// Нажатие на таблетку справа от выреза открывает остров сразу на нужной вкладке.
    /// Нажатие на мигающую таблетку: ответ агенту открывает «Агентов», заряд открывает «Dev» с системой.
    func openFromAlert(_ alert: CapsuleAlert) {
        switch alert.kind {
        case .needsAnswer, .failed, .done: openFromPill(.agent)
        case .charging, .batteryCritical, .batteryLow, .deviceLow, .deviceConnected: openFromPill(.battery)
        case .focus: openFromPill(.timer)
        case .message: open(userInitiated: true)
        case .lidOff:
            open(userInitiated: true)
            model.openSettings(.awake)
        case .update:
            open(userInitiated: true)
            // Вопрос «Обновить?» виден прямо в острове; если его уже отложили, кнопка есть в настройках.
            if !UpdateChecker.shared.promptVisible { model.openSettings(.general) }
        }
    }

    func openFromPill(_ item: CapsuleItem) {
        var tab = model.tab
        switch item {
        case .clock, .site: break
        case .timer:
            tab = .time
            TimeStore.shared.sub = TimeStore.shared.countdown.map(TimeStore.sub(for:)) ?? .pomodoro
        case .stopwatch:
            tab = .time
            TimeStore.shared.sub = .stopwatch
        case .meeting, .tasks:
            tab = .plans
            model.plansHorizon = .day
        case .agent, .limits:
            tab = .agents
        case .music:
            tab = .media
            model.mediaSub = .player
            // Нажатие только открывает плеер. Воспроизведение не запускается: включать музыку нужно отдельной кнопкой.
        case .battery:
            tab = .dev
            model.devSub = .system
        }
        model.select(model.enabledTabs.contains(tab) ? tab : .agents)
        open(userInitiated: true)
    }

    /// Время вышло: остров раскрывается на своём таймере с кнопкой «Выключить». Клавиатуру у вашего окна не забирает.
    /// Пока таймер не выключили, остров не сворачивается сам (см. `holdsOpen`).
    func timerFinished() {
        let store = TimeStore.shared
        if let countdown = store.countdown { store.sub = TimeStore.sub(for: countdown) }
        model.select(.time)
        if !model.isOpen { open() }
    }

    func handleKey(_ event: NSEvent) -> Bool {
        guard model.isOpen, prefs.keyboardControl else { return false }
        return IslandKeys.handle(event, model: model) { [weak self] in self?.close() }
    }

    /// Приложение, которое было активным до того, как остров забрал фокус для набора текста.
    private var previousApp: NSRunningApplication?

    /// Делает остров активным окном, чтобы в поля ввода можно было печатать.
    func focusForTyping() {
        if !NSApp.isActive, let front = NSWorkspace.shared.frontmostApplication,
           front.bundleIdentifier != Bundle.main.bundleIdentifier {
            previousApp = front
        }
        NSApp.activate(ignoringOtherApps: true)
        panel?.makeKeyAndOrderFront(nil)
    }

    /// Возвращает фокус приложению, из которого вы пришли. Без этого Visor оставался активным после сворачивания,
    /// и ваше окно не получало клавиш.
    func releaseFocus() {
        guard NSApp.isActive else {
            previousApp = nil
            return
        }
        if let previousApp, !previousApp.isTerminated {
            previousApp.activate(options: [])
        } else {
            NSApp.deactivate()
        }
        previousApp = nil
    }

    /// `restoreFocus: false` для клика в другом приложении: оно уже стало активным само, фокус отдавать не нужно.
    /// Разворачивает окно под текст песни или возвращает обычный размер.
    func setLyricsExpanded(_ expanded: Bool) {
        guard model.lyricsExpanded != expanded else { return }
        model.lyricsExpanded = expanded
        guard model.isOpen, let panel else { return }
        // Без анимации рамки: она заставляла тяжёлый вид перерисовываться на каждом кадре, и закрытие занимало секунды.
        panel.setFrame(frame(open: true), display: true, animate: false)
    }

    /// Вопрос об обновлении появился или исчез: раскрытое окно меняет высоту.
    func updatePromptChanged() {
        guard model.isOpen, let panel else { return }
        panel.setFrame(frame(open: true), display: true, animate: false)
    }

    /// Новая версия найдена при запуске: остров раскрывается сам, чтобы вопрос увидели. Фокус у текущей программы не отбирается.
    func showUpdatePrompt() {
        guard panel != nil else { return }
        if model.isOpen { updatePromptChanged() } else { open() }
    }

    /// Вид с крупной обложкой: окно чуть выше обычного.
    func setCoverExpanded(_ expanded: Bool) {
        guard model.coverExpanded != expanded else { return }
        model.coverExpanded = expanded
        guard model.isOpen, let panel else { return }
        panel.setFrame(frame(open: true), display: true, animate: false)
    }

    func close(restoreFocus: Bool = true) {
        WebPlayer.shared.islandClosed()
        model.isOpen = false
        model.keepOpen = false
        model.lyricsExpanded = false
        model.coverExpanded = false
        panel?.setFrame(frame(open: false), display: true)
        idleTimer?.invalidate()
        idleTimer = nil
        if restoreFocus { releaseFocus() } else { previousApp = nil }
    }

    /// Клик вне острова сворачивает его. Слежение глобальное и только читает событие: клик доходит до окна, на которое нажали.
    private func outsideClick() {
        guard model.isOpen, prefs.closeOnOutsideClick, let panel, !ClipboardStore.shared.isPicking, !lyricsShown, !timerHolds else { return }
        guard !panel.frame.contains(NSEvent.mouseLocation) else { return }
        close(restoreFocus: false)
    }

    private func startIdleTimer() {
        idleTimer?.invalidate()
        idleTimer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.checkIdle() }
        }
    }

    /// Текст песни открыт на всю вкладку «Плеер» или открыт список поиска: остров не сворачивается ни по таймеру, ни по клику рядом. Esc и крестик работают.
    /// Таймер закончился и показан на вкладке «Время»: остров ждёт, пока его выключат.
    private var timerHolds: Bool {
        model.tab == .time && model.page == nil && TimeStore.shared.isFinished
    }

    private var lyricsShown: Bool {
        model.tab == .media && model.mediaSub == .player && (PlayerController.shared.showLyrics || MusicSearchModel.shared.isOpen)
    }

    /// Сворачивает остров, если курсор не над ним дольше `autoCloseAfter` секунд.
    private func checkIdle() {
        guard model.isOpen, let panel else { return }
        // Пипетка и набор сниппета не должны прерываться сворачиванием.
        if model.keepOpen || ClipboardStore.shared.isPicking || lyricsShown || timerHolds {
            outsideSince = nil
            return
        }
        if panel.frame.contains(NSEvent.mouseLocation) {
            outsideSince = nil
        } else if prefs.autoCloseSeconds == 0 {
            outsideSince = nil
        } else if let since = outsideSince {
            if Date().timeIntervalSince(since) >= TimeInterval(prefs.autoCloseSeconds) { close() }
        } else {
            outsideSince = Date()
        }
    }

    // MARK: Курсор

    private var dragBaseline = NSPasteboard(name: .drag).changeCount

    private func installMonitors() {
        let global = NSEvent.addGlobalMonitorForEvents(matching: [.mouseMoved, .leftMouseDragged]) { [weak self] event in
            let dragging = event.type == .leftMouseDragged
            Task { @MainActor in self?.pointerMoved(dragging: dragging) }
        }
        let local = NSEvent.addLocalMonitorForEvents(matching: [.mouseMoved]) { [weak self] event in
            Task { @MainActor in self?.pointerMoved(dragging: false) }
            return event
        }
        let clicks = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown, .otherMouseDown]) { [weak self] _ in
            Task { @MainActor in
                // Буфер перетаскивания помнит прошлый файл; запоминаем его состояние в момент нажатия.
                self?.dragBaseline = NSPasteboard(name: .drag).changeCount
                self?.outsideClick()
            }
        }
        monitors = [global, local, clicks].compactMap { $0 }
        installDragMonitor()
    }

    /// Наведение считается по координатам, а не по событиям окна: окно не активное.
    /// Заодно считаем, куда «смотрит» точка в кольце агента.
    private func pointerMoved(dragging: Bool) {
        guard let panel else { return }
        let mouse = NSEvent.mouseLocation
        model.isHovering = panel.frame.contains(mouse)

        // «Где курсор»: свёрнутый остров переезжает на экран, куда ушёл курсор. Раскрытый остров остаётся на месте.
        if prefs.screen == .cursor, !model.isOpen, floatingScreen == nil, drag == nil, !settling, let target = screenUnderCursor(), target != cursorScreen {
            cursorScreen = target
            relayout()
            return
        }

        // Файл тащат к вырезу: остров раскрывается на полке сам, бросать можно прямо на него.
        // Двигают окно или выделяют текст: буфер перетаскивания не менялся с нажатия, и старый файл в нём не в счёт.
        if dragging, !model.isOpen, model.enabledTabs.contains(.shelf), NSPasteboard(name: .drag).changeCount != dragBaseline,
           ShelfStore.dragHasFiles(),
           panel.frame.insetBy(dx: -40, dy: -40).contains(mouse) {
            model.select(.shelf)
            open()
        }

        guard !model.isOpen else { return }
        // Где кольцо глазка: на вырезе слева в строке, у лежачей капсулы с краю, у стоячей сверху.
        let ring: CGPoint
        if !model.floating {
            ring = CGPoint(x: panel.frame.minX + IslandLayout.edgePadding + 11, y: panel.frame.maxY - notchHeight / 2)
        } else if model.dockEdge?.vertical == true {
            ring = CGPoint(x: panel.frame.midX, y: panel.frame.maxY - 20)
        } else {
            ring = CGPoint(x: prefs.swapSides ? panel.frame.maxX - 18 : panel.frame.minX + 18, y: panel.frame.midY)
        }
        let dx = mouse.x - ring.x
        let dy = -(mouse.y - ring.y)
        let distance = max(hypot(dx, dy), 1)
        let reach = min(3.2, distance / 14)
        model.eye = CGSize(width: dx / distance * reach, height: dy / distance * reach)
    }
}
