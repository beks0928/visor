import AppKit
import Carbon.HIToolbox
import Observation
import ServiceManagement

/// На каком экране живёт остров.
enum ScreenChoice: String, CaseIterable, Identifiable {
    case auto, main, cursor

    var id: String { rawValue }

    var title: String {
        switch self {
        case .auto: String(localized: "Авто")
        case .main: String(localized: "Основной")
        case .cursor: String(localized: "Где курсор")
        }
    }

    var hint: String {
        switch self {
        case .auto: String(localized: "Экран с вырезом, а если выреза нет, основной")
        case .main: String(localized: "Экран со строкой меню")
        case .cursor: String(localized: "Остров переезжает на экран, где сейчас курсор")
        }
    }
}

enum HotKeyChoice: String, CaseIterable, Identifiable {
    case option, optionShift, commandShift

    var id: String { rawValue }

    var title: String {
        switch self {
        case .option: String(localized: "⌥ Пробел")
        case .optionShift: String(localized: "⌥⇧ Пробел")
        case .commandShift: String(localized: "⌘⇧ Пробел")
        }
    }

    var carbonModifiers: UInt32 {
        switch self {
        case .option: UInt32(optionKey)
        case .optionShift: UInt32(optionKey | shiftKey)
        case .commandShift: UInt32(cmdKey | shiftKey)
        }
    }

    var menuModifiers: NSEvent.ModifierFlags {
        switch self {
        case .option: [.option]
        case .optionShift: [.option, .shift]
        case .commandShift: [.command, .shift]
        }
    }
}

extension Notification.Name {
    static let visorHotKeyChanged = Notification.Name("visorHotKeyChanged")
    static let visorScreenChoiceChanged = Notification.Name("visorScreenChoiceChanged")
    /// Глазок или таблетка справа показаны или спрятаны: свёрнутый остров меняет ширину.
    static let visorWingsChanged = Notification.Name("visorWingsChanged")
    /// Остров перетащили на новое место или вернули к вырезу.
    static let visorPositionChanged = Notification.Name("visorPositionChanged")
}

/// К какому краю экрана пристыкован остров, снятый с выреза.
enum DockEdge: String, Codable, Sendable, CaseIterable {
    case top, bottom, left, right

    /// У левого и правого края остров стоит вертикально.
    var vertical: Bool { self == .left || self == .right }
}

/// Где стоит остров, который сняли с выреза: экран, край и место вдоль края. `along` от 0 до 1: у верхнего и нижнего
/// края слева направо, у левого и правого сверху вниз. Хранится в настройках, переживает перезапуск.
struct IslandPosition: Codable, Equatable, Sendable {
    var screen: String
    var edge: DockEdge
    var along: Double
}

/// Место из версии 0.1.18, где остров стоял где угодно на экране: при запуске переезжает к ближайшему краю.
struct LegacyIslandPosition: Codable {
    var screen: String
    var x: Double
    var top: Double

    /// `screen` — рамка того экрана, начало в его левом нижнем углу.
    func docked(size: CGSize, screen: CGSize) -> IslandPosition {
        let area = CGRect(origin: .zero, size: screen)
        let center = CGPoint(x: x, y: screen.height - top - size.height / 2)
        let edge = EdgeDock.triangle(of: center, in: area)
        return IslandPosition(screen: self.screen, edge: edge, along: EdgeDock.along(center: center, edge: edge, size: size, in: area))
    }
}

/// Остров у края экрана: он стоит только у краёв, а пока его тащат, ближайший край светится и притягивает.
/// Только геометрия: проверяется в самопроверке. Координаты как в AppKit: начало внизу слева, Y растёт вверх.
/// `area` — видимая область экрана (без строки меню и Dock).
enum EdgeDock {
    /// Зазор между островом и краем.
    static let margin: CGFloat = 8
    /// Высота лежачего острова (у верхнего и нижнего края).
    static let thickness: CGFloat = 36
    /// Ширина стоячего острова (у левого и правого края).
    static let verticalWidth: CGFloat = 44
    /// Запас длины под стоячий остров, пока его настоящая высота не измерена.
    static let verticalLength: CGFloat = 112
    /// Ближе этого край притягивает остров. Не больше двух высот капсулы: иначе она уезжала бы из-под курсора.
    static let magnet: CGFloat = 72
    /// С этого расстояния подсветка края набирает яркость.
    static let glowReach: CGFloat = 220
    /// Насколько зона возврата шире самого острова на вырезе.
    static let homeReach: CGFloat = 36
    /// Сколько длится долёт до края после того, как остров отпустили.
    static let settle: TimeInterval = 0.25

    /// Край, к которому пойдёт остров. Диагонали экрана делят его на четыре невидимых треугольника; в каком из них
    /// курсор, к тому краю остров и прилипает. На широком экране боковые треугольники уже верхнего и нижнего,
    /// поэтому сбоку остров встаёт, только когда его поднесли к самому краю.
    nonisolated static func triangle(of point: CGPoint, in bounds: CGRect) -> DockEdge {
        guard bounds.width > 0, bounds.height > 0 else { return .bottom }
        let u = (point.x - bounds.minX) / bounds.width, v = (point.y - bounds.minY) / bounds.height
        let distances: [(DockEdge, CGFloat)] = [(.left, u), (.right, 1 - u), (.top, 1 - v), (.bottom, v)]
        return distances.min { $0.1 < $1.1 }?.0 ?? .bottom
    }

    /// Расстояние от точки до края. За краем ноль.
    nonisolated static func distance(from point: CGPoint, to edge: DockEdge, in area: CGRect) -> CGFloat {
        switch edge {
        case .left: max(0, point.x - area.minX)
        case .right: max(0, area.maxX - point.x)
        case .top: max(0, area.maxY - point.y)
        case .bottom: max(0, point.y - area.minY)
        }
    }

    /// Свободный ход острова вдоль края.
    private nonisolated static func room(_ edge: DockEdge, size: CGSize, in area: CGRect) -> CGFloat {
        max(0, (edge.vertical ? area.height - size.height : area.width - size.width) - 2 * margin)
    }

    /// Место вдоль края для острова с серединой в точке.
    nonisolated static func along(center: CGPoint, edge: DockEdge, size: CGSize, in area: CGRect) -> Double {
        let room = room(edge, size: size, in: area)
        guard room > 0 else { return 0.5 }
        let value = edge.vertical ? (area.maxY - margin - size.height / 2 - center.y) / room
                                  : (center.x - area.minX - margin - size.width / 2) / room
        return Double(min(1, max(0, value)))
    }

    /// Рамка свёрнутого острова у края. Окно может быть шире самой капсулы: капсула стоит в нём на той же доле `along`,
    /// поэтому её место на экране от ширины окна не зависит.
    nonisolated static func closedFrame(edge: DockEdge, along: Double, size: CGSize, in area: CGRect) -> CGRect {
        let shift = CGFloat(min(1, max(0, along))) * room(edge, size: size, in: area)
        let origin: CGPoint = switch edge {
        case .top: CGPoint(x: area.minX + margin + shift, y: area.maxY - margin - size.height)
        case .bottom: CGPoint(x: area.minX + margin + shift, y: area.minY + margin)
        case .left: CGPoint(x: area.minX + margin, y: area.maxY - margin - shift - size.height)
        case .right: CGPoint(x: area.maxX - margin - size.width, y: area.maxY - margin - shift - size.height)
        }
        return CGRect(origin: origin, size: size)
    }

    /// Раскрытый остров открывается от свёрнутого внутрь экрана: сверху вниз, снизу вверх, от бокового края вбок.
    nonisolated static func openFrame(edge: DockEdge, closed: CGRect, size: CGSize, in area: CGRect) -> CGRect {
        func fit(_ value: CGFloat, _ low: CGFloat, _ high: CGFloat) -> CGFloat { min(max(value, low), max(low, high)) }
        let x = fit(closed.midX - size.width / 2, area.minX + margin, area.maxX - margin - size.width)
        let y = fit(closed.midY - size.height / 2, area.minY + margin, area.maxY - margin - size.height)
        let origin: CGPoint = switch edge {
        case .top: CGPoint(x: x, y: closed.maxY - size.height)
        case .bottom: CGPoint(x: x, y: closed.minY)
        case .left: CGPoint(x: closed.minX, y: y)
        case .right: CGPoint(x: closed.maxX - size.width, y: y)
        }
        return CGRect(origin: origin, size: size)
    }

    /// Магнит: ближе `magnet` к месту у края остров подтягивается к нему, и чем ближе, тем сильнее.
    /// `distance` — сколько осталось до места у края. Возвращает, сколько показывать.
    nonisolated static func pulled(_ distance: CGFloat) -> CGFloat {
        guard distance > 0, distance < magnet else { return distance }
        return distance * distance / magnet
    }

    /// Середина острова, который тащат, с учётом магнита ближайшего края. `pill` — размер капсулы в руке.
    nonisolated static func magnetized(center: CGPoint, edge: DockEdge, pill: CGSize, in area: CGRect) -> CGPoint {
        switch edge {
        case .left:
            let rest = area.minX + margin + pill.width / 2
            return CGPoint(x: rest + pulled(center.x - rest), y: center.y)
        case .right:
            let rest = area.maxX - margin - pill.width / 2
            return CGPoint(x: rest - pulled(rest - center.x), y: center.y)
        case .top:
            let rest = area.maxY - margin - pill.height / 2
            return CGPoint(x: center.x, y: rest - pulled(rest - center.y))
        case .bottom:
            let rest = area.minY + margin + pill.height / 2
            return CGPoint(x: center.x, y: rest + pulled(center.y - rest))
        }
    }

    /// Яркость подсветки края: слабая издалека, полная у самого края.
    nonisolated static func glow(distance: CGFloat) -> Double {
        Double(min(1, max(0.3, 1 - distance / glowReach)))
    }

    /// Куда встанет остров, если отпустить его сейчас.
    struct Target: Equatable {
        /// Вернётся на вырез.
        var home: Bool
        var edge: DockEdge
        var along: Double
        /// Место капсулы у края (или острова на вырезе).
        var slot: CGRect
        var strength: Double
    }

    /// `center` — середина капсулы в руке, `pointer` — курсор (по нему выбирается треугольник, а с ним и край),
    /// `bounds` — весь экран, `area` — его видимая часть, где стоит остров, `home` — рамка острова на вырезе этого экрана,
    /// `lying` и `standing` — размеры лежачей и стоячей капсулы.
    nonisolated static func target(center: CGPoint, pointer: CGPoint? = nil, area: CGRect, bounds: CGRect? = nil, home: CGRect,
                                   lying: CGSize, standing: CGSize) -> Target {
        if home.insetBy(dx: -homeReach, dy: -homeReach).contains(center) {
            return Target(home: true, edge: .top, along: 0.5, slot: home, strength: 1)
        }
        let edge = triangle(of: pointer ?? center, in: bounds ?? area)
        let size = edge.vertical ? standing : lying
        let along = along(center: center, edge: edge, size: size, in: area)
        return Target(home: false, edge: edge, along: along, slot: closedFrame(edge: edge, along: along, size: size, in: area),
                      strength: glow(distance: distance(from: center, to: edge, in: area)))
    }

    /// Ход долёта: быстро в начале, мягко в конце.
    nonisolated static func ease(_ progress: Double) -> Double {
        let t = min(1, max(0, progress))
        return 1 - pow(1 - t, 3)
    }
}

/// Положение и размер выреза. На Mac без выреза остров рисует свой такой же по центру строки меню.
enum NotchMetrics {
    struct Result: Equatable {
        let width: CGFloat
        let height: CGFloat
        /// Левый край выреза от левого края экрана.
        let minX: CGFloat
    }

    static let virtualWidth: CGFloat = 180

    static func resolve(screenWidth: CGFloat, left: CGFloat?, right: CGFloat?, safeTop: CGFloat, menuBar: CGFloat) -> Result {
        if safeTop > 0 {
            if let left, let right { return Result(width: screenWidth - left - right, height: safeTop, minX: left) }
            return Result(width: virtualWidth, height: safeTop, minX: (screenWidth - virtualWidth) / 2)
        }
        // Без выреза остров повторяет высоту строки меню: так он выглядит как её часть.
        let height = min(40, max(22, menuBar))
        return Result(width: virtualWidth, height: height, minX: (screenWidth - virtualWidth) / 2)
    }
}

/// Автозапуск при входе в систему.
@MainActor
enum LaunchAtLogin {
    static var isEnabled: Bool { SMAppService.mainApp.status == .enabled }
    static var needsApproval: Bool { SMAppService.mainApp.status == .requiresApproval }

    static var isInApplications: Bool {
        let path = Bundle.main.bundleURL.path
        return path.hasPrefix("/Applications/") || path.hasPrefix(NSHomeDirectory() + "/Applications/")
    }

    /// Один раз после установки автозапуск включается сам: без него Visor не появляется после перезагрузки.
    /// Только из «Программ» и только если он ещё не включён. Выключенный вручную потом остаётся выключенным.
    nonisolated static func shouldEnableOnFirstRun(offered: Bool, inApplications: Bool, enabled: Bool) -> Bool {
        !offered && inApplications && !enabled
    }

    @MainActor static func enableOnFirstRun(defaults: UserDefaults = .standard) {
        let key = "prefs.launchAtLoginOffered"
        guard shouldEnableOnFirstRun(offered: defaults.bool(forKey: key), inApplications: isInApplications, enabled: isEnabled) else { return }
        defaults.set(true, forKey: key)
        try? set(true)
        IslandPrefs.shared.refreshLaunch()
    }

    static func set(_ enabled: Bool) throws {
        if enabled { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
    }
}

/// Основные настройки острова. Хранятся в UserDefaults.
@MainActor @Observable
final class IslandPrefs {
    static let shared = IslandPrefs(defaults: .standard)

    /// Через сколько секунд без курсора остров сворачивается сам. 0 значит никогда.
    var autoCloseSeconds: Int { didSet { defaults.set(autoCloseSeconds, forKey: "prefs.autoClose") } }
    var rotationSeconds: Int { didSet { defaults.set(rotationSeconds, forKey: "prefs.rotation") } }
    var screen: ScreenChoice {
        didSet {
            defaults.set(screen.rawValue, forKey: "prefs.screen")
            NotificationCenter.default.post(name: .visorScreenChoiceChanged, object: nil)
        }
    }
    var hotKey: HotKeyChoice {
        didSet {
            defaults.set(hotKey.rawValue, forKey: "prefs.hotKey")
            hotKeyBusy = !HotKey.register(hotKey)
            NotificationCenter.default.post(name: .visorHotKeyChanged, object: nil)
        }
    }
    /// Раскрытый остров управляется клавишами: стрелки, пробел, цифры.
    /// Клик в любом месте вне острова сворачивает его. Сам клик не перехватывается: окно, на которое нажали, получает его как обычно.
    var closeOnOutsideClick: Bool { didSet { defaults.set(closeOnOutsideClick, forKey: "prefs.outsideClick") } }
    var keyboardControl: Bool { didSet { defaults.set(keyboardControl, forKey: "prefs.keyboard") } }
    /// Глазок слева и таблетка справа свёрнутого острова. Если мешают (закрывают чужие значки в строке меню), прячутся:
    /// остров сжимается до самого выреза. Меню по правому клику на острове.
    var showEye: Bool { didSet { defaults.set(showEye, forKey: "prefs.showEye"); wingsChanged() } }
    var showCapsule: Bool { didSet { defaults.set(showCapsule, forKey: "prefs.showCapsule"); wingsChanged() } }
    /// Поменять стороны: таблетка слева от выреза, глазок справа.
    var swapSides: Bool { didSet { defaults.set(swapSides, forKey: "prefs.swapSides"); wingsChanged() } }
    /// Модуль «Трекпад»: какую клавишу держать, края местами, ступень чувствительности 0…2, щелчок на 0 и 100 %.
    var edgeKey: EdgeKey { didSet { defaults.set(edgeKey.rawValue, forKey: "prefs.edgeKey"); TrackpadEdges.shared.applySettings() } }
    var edgeSwap: Bool { didSet { defaults.set(edgeSwap, forKey: "prefs.edgeSwap"); TrackpadEdges.shared.applySettings() } }
    var edgeSensitivity: Int { didSet { defaults.set(edgeSensitivity, forKey: "prefs.edgeSensitivity"); TrackpadEdges.shared.applySettings() } }
    var edgeClick: Bool { didSet { defaults.set(edgeClick, forKey: "prefs.edgeClick"); TrackpadEdges.shared.applySettings() } }
    /// Виды таблеток, которые не участвуют в ротации (`CapsuleItem.kind`).
    var hiddenCapsules: Set<String> {
        didSet { defaults.set(hiddenCapsules.sorted(), forKey: "prefs.hiddenCapsules"); wingsChanged() }
    }
    /// Всё спрятано до этого времени. Не сохраняется: после перезапуска Visor остров возвращается.
    var hiddenUntil: Date? { didSet { wingsChanged() } }
    /// Остров сняли с выреза и поставили к этому краю. nil: на вырезе (как раньше).
    var position: IslandPosition? {
        didSet {
            guard position != oldValue else { return }
            if let position, let data = try? JSONEncoder().encode(position) {
                defaults.set(data, forKey: Self.dockKey)
            } else {
                defaults.removeObject(forKey: Self.dockKey)
            }
            NotificationCenter.default.post(name: .visorPositionChanged, object: nil)
        }
    }
    private(set) var hotKeyBusy = false
    private(set) var launchAtLogin = false
    private(set) var launchNeedsApproval = false
    private(set) var launchError: String?

    static let autoCloseOptions = [5, 8, 15, 30, 0]
    static let rotationOptions = [2, 3, 5, 10]

    @ObservationIgnored private let defaults: UserDefaults

    init(defaults: UserDefaults) {
        self.defaults = defaults
        let close = defaults.object(forKey: "prefs.autoClose") as? Int
        autoCloseSeconds = close.flatMap { Self.autoCloseOptions.contains($0) ? $0 : nil } ?? 8
        let rotation = defaults.object(forKey: "prefs.rotation") as? Int
        rotationSeconds = rotation.flatMap { Self.rotationOptions.contains($0) ? $0 : nil } ?? 3
        closeOnOutsideClick = defaults.object(forKey: "prefs.outsideClick") as? Bool ?? true
        keyboardControl = defaults.object(forKey: "prefs.keyboard") as? Bool ?? true
        showEye = defaults.object(forKey: "prefs.showEye") as? Bool ?? true
        showCapsule = defaults.object(forKey: "prefs.showCapsule") as? Bool ?? true
        swapSides = defaults.bool(forKey: "prefs.swapSides")
        edgeKey = EdgeKey(rawValue: defaults.string(forKey: "prefs.edgeKey") ?? "") ?? .command
        edgeSwap = defaults.bool(forKey: "prefs.edgeSwap")
        let sensitivity = defaults.object(forKey: "prefs.edgeSensitivity") as? Int
        edgeSensitivity = sensitivity.flatMap { EdgeRules.sensitivities.indices.contains($0) ? $0 : nil } ?? 1
        edgeClick = defaults.object(forKey: "prefs.edgeClick") as? Bool ?? true
        hiddenCapsules = Set(defaults.stringArray(forKey: "prefs.hiddenCapsules") ?? [])
        screen = ScreenChoice(rawValue: defaults.string(forKey: "prefs.screen") ?? "") ?? .auto
        hotKey = HotKeyChoice(rawValue: defaults.string(forKey: "prefs.hotKey") ?? "") ?? .option
        position = Self.loadPosition(defaults: defaults)
    }

    static let dockKey = "prefs.dock"
    static let legacyPositionKey = "prefs.position"

    /// Место у края. Место из 0.1.18 (где угодно на экране) один раз переводится к ближайшему краю.
    static func loadPosition(defaults: UserDefaults, screenSize: (String) -> CGSize? = { name in
        NSScreen.screens.first { $0.localizedName == name }?.frame.size
    }) -> IslandPosition? {
        if let data = defaults.data(forKey: dockKey) { return try? JSONDecoder().decode(IslandPosition.self, from: data) }
        guard let data = defaults.data(forKey: legacyPositionKey) else { return nil }
        defaults.removeObject(forKey: legacyPositionKey)
        guard let legacy = try? JSONDecoder().decode(LegacyIslandPosition.self, from: data), let size = screenSize(legacy.screen) else { return nil }
        let docked = legacy.docked(size: CGSize(width: 150, height: EdgeDock.thickness), screen: size)
        if let encoded = try? JSONEncoder().encode(docked) { defaults.set(encoded, forKey: dockKey) }
        return docked
    }

    /// Спрятано «на время», и срок ещё не вышел.
    var temporarilyHidden: Bool { hiddenUntil.map { $0 > Date() } ?? false }
    var eyeVisible: Bool { showEye && !temporarilyHidden }
    var capsuleVisible: Bool { showCapsule && !temporarilyHidden }

    private func wingsChanged() {
        NotificationCenter.default.post(name: .visorWingsChanged, object: nil)
    }

    func refreshLaunch() {
        launchAtLogin = LaunchAtLogin.isEnabled
        launchNeedsApproval = LaunchAtLogin.needsApproval
    }

    func setLaunchAtLogin(_ enabled: Bool) {
        do {
            try LaunchAtLogin.set(enabled)
            launchError = nil
        } catch {
            launchError = String(localized: "macOS не дала включить автозапуск. Положите Visor в «Программы» и попробуйте снова.")
        }
        refreshLaunch()
    }
}
