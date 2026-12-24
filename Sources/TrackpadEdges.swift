import AppKit
import CoreAudio
import IOKit
import Observation

// Модуль «Трекпад» (по умолчанию выключен): пока зажата клавиша, палец по одному краю трекпада меняет громкость,
// по другому яркость. Разрешений не нужно: касания приходят из MultitouchSupport, клавиша читается общим флагом.
// Раскладка касания, ширина полосы и пороги ладони взяты из EdgePad (MIT, © 2026 Thomas Lenh): THIRD-PARTY-NOTICES.md.

// MARK: Правила (проверяются в самопроверке)

/// Клавиша, которую держат во время жеста. Левая и правая одинаковы: macOS отдаёт общий флаг, а код правой ⌘
/// в опросе клавиш приходит как код левой, поэтому по кодам их не проверить.
enum EdgeKey: String, CaseIterable, Identifiable, Sendable {
    case command, option, control, fn

    var id: String { rawValue }

    var title: String {
        switch self {
        case .command: "⌘"
        case .option: "⌥"
        case .control: "⌃"
        case .fn: "fn"
        }
    }

    var flag: UInt64 {
        switch self {
        case .command: CGEventFlags.maskCommand.rawValue
        case .option: CGEventFlags.maskAlternate.rawValue
        case .control: CGEventFlags.maskControl.rawValue
        case .fn: CGEventFlags.maskSecondaryFn.rawValue
        }
    }

    private static let all = CGEventFlags([.maskCommand, .maskAlternate, .maskControl, .maskShift, .maskSecondaryFn]).rawValue

    /// Зажата только она: ⌘⇧ и другие сочетания это уже не жест.
    func alone(in flags: UInt64) -> Bool { flags & Self.all == flag }
}

enum EdgeSide: Sendable { case left, right }

enum EdgeControl: Sendable {
    case volume, brightness

    /// Справа громкость, слева яркость. В настройках края меняются местами.
    static func at(_ side: EdgeSide, swapped: Bool) -> EdgeControl { (side == .right) != swapped ? .volume : .brightness }
}

/// Одно касание: x от 0 слева до 1 справа, y от 0 снизу до 1 сверху.
struct EdgeTouch: Equatable, Sendable {
    var id: Int32
    var x: Float
    var y: Float
    var size: Float = 0.6
    var aspect: Float = 1.2

    /// Ладонь шире и длиннее пальца. Она не начинает жест и не мешает ему.
    var isPalm: Bool { size > 2.2 || (size > 1.3 && aspect > 1.8) }
}

/// Решает по касаниям, идёт ли жест у края. Системных вызовов здесь нет.
struct EdgeTracker: Sendable {
    enum Step: Equatable { case none, began(EdgeSide), moved(EdgeSide, Float), ended(EdgeSide) }

    /// Полоса у края, где жест начинается, и полоса пошире, из которой палец не должен выйти.
    static let strip: Float = 0.10
    static let hold: Float = 0.18
    /// Пока палец не сдвинулся на столько, уровень не меняется: лёгкое касание края ничего не делает.
    static let deadZone: Float = 0.015

    private(set) var side: EdgeSide?
    private var id: Int32 = 0
    private var startX: Float = 0
    private var lastY: Float = 0
    private var live = false
    /// Касания прошлого кадра: жест начинает только новое, то есть палец опустился в полосу при уже зажатой клавише.
    private var known: [Int32] = []

    static func side(at x: Float) -> EdgeSide? { x < strip ? .left : (x > 1 - strip ? .right : nil) }

    /// `held`: клавиша зажата одна, и с её нажатия других клавиш не нажимали.
    mutating func step(_ touches: [EdgeTouch], held: Bool) -> Step {
        defer {
            known.removeAll(keepingCapacity: true)
            for touch in touches { known.append(touch.id) }
        }
        if let side {
            guard held else { return stop(side) }
            var finger: EdgeTouch?
            for touch in touches where !touch.isPalm {
                // Второй палец: это уже прокрутка или другой жест.
                guard touch.id == id else { return stop(side) }
                finger = touch
            }
            guard let finger, side == .left ? finger.x < Self.hold : finger.x > 1 - Self.hold else { return stop(side) }
            let moved = finger.y - lastY
            if !live {
                let across = abs(finger.x - startX)
                // Палец пошёл вбок: ведут курсор, а не уровень.
                if across >= Self.deadZone, across > abs(moved) { return stop(side) }
                guard abs(moved) >= Self.deadZone else { return .none }
                // Отсчёт с этого места, поэтому уровень не прыгает.
                live = true
                lastY = finger.y
                return .moved(side, 0)
            }
            lastY = finger.y
            return moved == 0 ? .none : .moved(side, moved)
        }
        guard held else { return .none }
        var finger: EdgeTouch?
        for touch in touches where !touch.isPalm {
            guard finger == nil else { return .none }
            finger = touch
        }
        guard let finger, !known.contains(finger.id), let side = Self.side(at: finger.x) else { return .none }
        self.side = side
        id = finger.id
        startX = finger.x
        lastY = finger.y
        live = false
        return .began(side)
    }

    /// Жест обрывают снаружи. Палец, который ещё лежит, нового жеста не начнёт.
    mutating func cancel() { side = nil }

    private mutating func stop(_ side: EdgeSide) -> Step {
        self.side = nil
        return .ended(side)
    }
}

enum EdgeRules {
    /// Три ступени чувствительности: какую часть шкалы проходит палец за всю высоту трекпада.
    static let sensitivities: [Float] = [0.8, 1.2, 1.8]

    static func sensitivity(_ step: Int) -> Float { sensitivities[min(sensitivities.count - 1, max(0, step))] }

    /// Уровень идёт за пальцем от нынешнего значения. У края шкалы палец назад сразу ведёт уровень назад.
    static func level(_ level: Float, moved: Float, sensitivity: Float) -> Float { min(1, max(0, level + moved * sensitivity)) }

    /// Уровень только что дошёл до 0 или до 100 %.
    static func reachedEnd(from old: Float, to new: Float) -> Bool { old != new && (new <= 0 || new >= 1) }

    /// С нажатия клавиши жеста нажимали ещё одну (⌘C, ⌘Tab): обе величины — сколько секунд назад.
    static func otherKey(sinceKeyDown: Double, sinceModifier: Double) -> Bool { sinceKeyDown < sinceModifier }

    /// Доли каналов: баланс левого и правого сохраняется. У тишины каналы равны.
    static func shares(_ levels: [Float]) -> [Float] {
        let top = levels.max() ?? 0
        return levels.map { top > 0 ? $0 / top : 1 }
    }
}

// MARK: Громкость и яркость

/// Громкость нынешнего выхода звука. У многих Bluetooth-наушников общей громкости нет, только левый и правый канал.
struct VolumeOutput: Sendable {
    let device: AudioObjectID
    let channels: [UInt32]
    let shares: [Float]
    let level: Float
    let muted: Bool

    private static func address(_ selector: AudioObjectPropertySelector, _ element: UInt32) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: selector, mScope: kAudioDevicePropertyScopeOutput, mElement: element)
    }

    private static func settable(_ device: AudioObjectID, _ selector: AudioObjectPropertySelector, _ element: UInt32) -> Bool {
        var address = address(selector, element)
        var settable: DarwinBoolean = false
        return AudioObjectHasProperty(device, &address) && AudioObjectIsPropertySettable(device, &address, &settable) == noErr && settable.boolValue
    }

    /// nil: громкость этого выхода не меняется (например, монитор по HDMI) или выхода нет.
    static func current() -> VolumeOutput? {
        var device = AudioObjectID(kAudioObjectUnknown)
        var size = UInt32(MemoryLayout<AudioObjectID>.size)
        var output = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice, mScope: kAudioObjectPropertyScopeGlobal,
                                                mElement: kAudioObjectPropertyElementMain)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &output, 0, nil, &size, &device) == noErr,
              device != kAudioObjectUnknown else { return nil }
        let volume = kAudioDevicePropertyVolumeScalar
        let channels = settable(device, volume, 0) ? [0] : [1, 2].filter { settable(device, volume, $0) }
        guard !channels.isEmpty else { return nil }
        let levels = channels.map { element -> Float in
            var address = address(volume, element), value: Float32 = 0, size = UInt32(MemoryLayout<Float32>.size)
            return AudioObjectGetPropertyData(device, &address, 0, nil, &size, &value) == noErr ? value : 0
        }
        var mute = address(kAudioDevicePropertyMute, 0), muted: UInt32 = 0, muteSize = UInt32(MemoryLayout<UInt32>.size)
        let known = AudioObjectHasProperty(device, &mute) && AudioObjectGetPropertyData(device, &mute, 0, nil, &muteSize, &muted) == noErr
        return VolumeOutput(device: device, channels: channels, shares: EdgeRules.shares(levels), level: levels.max() ?? 0, muted: known && muted != 0)
    }

    func set(_ level: Float, unmute: Bool) {
        for (channel, share) in zip(channels, shares) {
            var address = Self.address(kAudioDevicePropertyVolumeScalar, channel), value = Float32(level * share)
            AudioObjectSetPropertyData(device, &address, 0, nil, UInt32(MemoryLayout<Float32>.size), &value)
        }
        if unmute, Self.settable(device, kAudioDevicePropertyMute, 0) {
            var address = Self.address(kAudioDevicePropertyMute, 0), off: UInt32 = 0
            AudioObjectSetPropertyData(device, &address, 0, nil, UInt32(MemoryLayout<UInt32>.size), &off)
        }
    }
}

/// Яркость встроенного экрана через закрытый DisplayServices. Библиотека загружается с первым жестом.
enum PanelBrightness {
    private typealias Get = @Sendable @convention(c) (CGDirectDisplayID, UnsafeMutablePointer<Float>) -> Int32
    private typealias Set = @Sendable @convention(c) (CGDirectDisplayID, Float) -> Int32

    private static let functions: (get: Get, set: Set)? = {
        guard let library = dlopen("/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices", RTLD_LAZY),
              let get = dlsym(library, "DisplayServicesGetBrightness"), let set = dlsym(library, "DisplayServicesSetBrightness") else { return nil }
        return (unsafeBitCast(get, to: Get.self), unsafeBitCast(set, to: Set.self))
    }()

    /// Встроенный экран, даже если главный сейчас внешний монитор. nil: крышка закрыта или встроенного экрана нет.
    private static func panel() -> CGDirectDisplayID? {
        var count: UInt32 = 0
        guard CGGetOnlineDisplayList(0, nil, &count) == .success, count > 0 else { return nil }
        var displays = [CGDirectDisplayID](repeating: 0, count: Int(count))
        guard CGGetOnlineDisplayList(count, &displays, &count) == .success else { return nil }
        return displays.prefix(Int(count)).first { CGDisplayIsBuiltin($0) != 0 }
    }

    static func current() -> (display: CGDirectDisplayID, level: Float)? {
        guard let functions, let display = panel() else { return nil }
        var level: Float = 0
        return functions.get(display, &level) == 0 ? (display, min(1, max(0, level))) : nil
    }

    static func set(_ level: Float, on display: CGDirectDisplayID) { _ = functions?.set(display, level) }
}

/// Что меняет идущий жест.
private enum EdgeTarget: Sendable {
    case volume(VolumeOutput), brightness(CGDirectDisplayID)

    func write(_ level: Float, unmute: Bool) {
        switch self {
        case .volume(let output): output.set(level, unmute: unmute)
        case .brightness(let display): PanelBrightness.set(level, on: display)
        }
    }
}

// MARK: Движок

/// Касание в том виде, в каком его отдаёт MultitouchSupport (96 байт).
struct MTTouch {
    struct Point { var x: Float, y: Float }
    struct Vector { var position: Point, velocity: Point }
    var frame: Int32, timestamp: Double, identifier: Int32, state: Int32, finger: Int32, hand: Int32
    var normalized: Vector, size: Float, pressure: Int32, angle: Float, major: Float, minor: Float
    var absolute: Vector, unused1: Int32, unused2: Int32, density: Float

    /// Палец коснулся (3) или лежит (4). Остальное: ещё над трекпадом или уже поднимается.
    var touching: Bool { state == 3 || state == 4 }
}

/// Кадры касаний приходят в поток MultitouchSupport около 125 раз в секунду, пока палец на трекпаде. Без зажатой клавиши
/// кадр отбрасывается здесь же, главный поток о нём не знает.
final class EdgeEngine: @unchecked Sendable {
    struct Config: Equatable, Sendable {
        var key = EdgeKey.command
        var swapped = false
        var sensitivity: Float = EdgeRules.sensitivity(1)
        var click = true
    }

    static let shared = EdgeEngine()

    private let lock = NSLock()
    /// Запись громкости бывает долгой (наушники по Bluetooth: до 65 мс), поэтому идёт отдельно от касаний и острова.
    private let work = DispatchQueue(label: "visor.edges", qos: .userInteractive)

    private var config = Config()
    private var tracker = EdgeTracker()
    private var touches: [EdgeTouch] = []
    private var lastFrame = 0.0
    private var watchdog: (any DispatchSourceTimer)?

    // Идущий жест
    private var gesture = 0
    private var active = false
    private var control = EdgeControl.volume
    private var target: EdgeTarget?
    private var found = false
    private var level: Float = 0
    private var muted = false
    private var pending: Float = 0
    private var shown = false
    private var cursor: CGPoint?

    // Очереди: показ и запись берут последнее значение, промежуточные пропускаются.
    private var showQueued = false
    private var writeQueued = false
    private var toWrite: (target: EdgeTarget, level: Float, unmute: Bool)?

    func configure(_ config: Config) {
        lock.lock(); defer { lock.unlock() }
        self.config = config
    }

    /// Обрывает жест и отдаёт курсор: модуль выключили, Mac засыпает, Visor закрывается.
    func cancel() {
        lock.lock(); defer { lock.unlock() }
        guard active else { return }
        tracker.cancel()
        finish()
    }

    func frame(_ data: UnsafePointer<MTTouch>?, count: Int) {
        lock.lock(); defer { lock.unlock() }
        lastFrame = ProcessInfo.processInfo.systemUptime
        touches.removeAll(keepingCapacity: true)
        if let data {
            for index in 0..<count where data[index].touching {
                let touch = data[index]
                touches.append(EdgeTouch(id: touch.identifier, x: touch.normalized.position.x, y: touch.normalized.position.y,
                                         size: touch.size, aspect: touch.minor > 0 ? touch.major / touch.minor : 1))
            }
        }
        switch tracker.step(touches, held: held()) {
        case .none: break
        case .began(let side): begin(EdgeControl.at(side, swapped: config.swapped))
        case .moved(_, let distance): move(distance)
        case .ended: finish()
        }
    }

    private func held() -> Bool {
        let state = CGEventSourceStateID.combinedSessionState
        guard config.key.alone(in: CGEventSource.flagsState(state).rawValue) else { return false }
        return !EdgeRules.otherKey(sinceKeyDown: CGEventSource.secondsSinceLastEventType(state, eventType: .keyDown),
                                   sinceModifier: CGEventSource.secondsSinceLastEventType(state, eventType: .flagsChanged))
    }

    private func begin(_ control: EdgeControl) {
        gesture += 1
        active = true
        self.control = control
        target = nil
        found = false
        pending = 0
        shown = false
        cursor = CGEvent(source: nil)?.location
        CGAssociateMouseAndMouseCursorPosition(0)
        startWatchdog()
        let current = gesture
        work.async { [self] in
            var target: EdgeTarget?, level: Float = 0, muted = false
            switch control {
            case .volume:
                if let output = VolumeOutput.current() { target = .volume(output); level = output.level; muted = output.muted }
            case .brightness:
                if let panel = PanelBrightness.current() { target = .brightness(panel.display); level = panel.level }
            }
            lock.lock(); defer { lock.unlock() }
            guard active, gesture == current else { return }
            self.target = target
            self.level = level
            self.muted = muted
            found = true
            if shown { move(0) }
        }
    }

    private func move(_ distance: Float) {
        shown = true
        pending += distance
        guard found else { return }
        let step = pending
        pending = 0
        if let target {
            let next = EdgeRules.level(level, moved: step, sensitivity: config.sensitivity)
            if next != level {
                // Вверх из «без звука»: звук включается. Вниз остаётся как был.
                let unmute = muted && next > level
                if unmute { muted = false }
                if config.click, EdgeRules.reachedEnd(from: level, to: next) { Self.click() }
                level = next
                write(target, unmute: unmute)
            }
        }
        show()
    }

    private func write(_ target: EdgeTarget, unmute: Bool) {
        toWrite = (target, level, unmute || toWrite?.unmute == true)
        guard !writeQueued else { return }
        writeQueued = true
        work.async { [self] in
            lock.lock()
            let next = toWrite
            toWrite = nil
            writeQueued = false
            lock.unlock()
            if let next { next.target.write(next.level, unmute: next.unmute) }
        }
    }

    private func show() {
        guard !showQueued else { return }
        showQueued = true
        DispatchQueue.main.async { [self] in
            lock.lock()
            showQueued = false
            let reading = EdgeReading(control: control, level: target == nil ? nil : level, muted: muted)
            lock.unlock()
            MainActor.assumeIsolated { EdgeLevel.shared.show(reading) }
        }
    }

    private func finish() {
        active = false
        watchdog?.cancel()
        watchdog = nil
        // Сначала на место, потом связать с трекпадом: в обратном порядке macOS на долю секунды придерживает курсор.
        if let cursor, let now = CGEvent(source: nil)?.location, hypot(now.x - cursor.x, now.y - cursor.y) > 0.5 { CGWarpMouseCursorPosition(cursor) }
        CGAssociateMouseAndMouseCursorPosition(1)
        cursor = nil
        guard shown else { return }
        shown = false
        DispatchQueue.main.async { MainActor.assumeIsolated { EdgeLevel.shared.finish() } }
    }

    /// Страховка: кадры перестали приходить (трекпад отключился), а курсор держим мы. Работает, только пока идёт жест.
    private func startWatchdog() {
        watchdog?.cancel()
        let timer = DispatchSource.makeTimerSource(queue: .global(qos: .userInitiated))
        timer.schedule(deadline: .now() + 0.5, repeating: 0.5)
        timer.setEventHandler { [self] in
            lock.lock(); defer { lock.unlock() }
            guard active else { return }
            let quiet = ProcessInfo.processInfo.systemUptime - lastFrame
            guard quiet > 3 || (quiet > 0.3 && !held()) else { return }
            tracker.cancel()
            finish()
        }
        timer.resume()
        watchdog = timer
    }

    private static func click() {
        DispatchQueue.main.async { NSHapticFeedbackManager.defaultPerformer.perform(.levelChange, performanceTime: .now) }
    }
}

// MARK: Служба

/// Функции MultitouchSupport. Библиотека закрытая: если в новой macOS какой-то функции не станет, модуль скажет об этом.
private struct MultitouchLibrary: Sendable {
    typealias Callback = @convention(c) (UnsafeMutableRawPointer?, UnsafeMutableRawPointer?, Int32, Double, Int32) -> Int32
    typealias List = @Sendable @convention(c) () -> Unmanaged<CFArray>?
    typealias Register = @Sendable @convention(c) (UnsafeMutableRawPointer, Callback) -> Void
    typealias Start = @Sendable @convention(c) (UnsafeMutableRawPointer, Int32) -> Int32
    typealias Stop = @Sendable @convention(c) (UnsafeMutableRawPointer) -> Int32
    typealias Size = @Sendable @convention(c) (UnsafeMutableRawPointer, UnsafeMutablePointer<Int32>, UnsafeMutablePointer<Int32>) -> Int32

    let list: List
    let register: Register
    let unregister: Register
    let start: Start
    let stop: Stop
    let size: Size

    /// Загружается при первом включении модуля.
    static let shared: MultitouchLibrary? = {
        guard let library = dlopen("/System/Library/PrivateFrameworks/MultitouchSupport.framework/MultitouchSupport", RTLD_LAZY),
              let list = dlsym(library, "MTDeviceCreateList"), let register = dlsym(library, "MTRegisterContactFrameCallback"),
              let unregister = dlsym(library, "MTUnregisterContactFrameCallback"), let start = dlsym(library, "MTDeviceStart"),
              let stop = dlsym(library, "MTDeviceStop"), let size = dlsym(library, "MTDeviceGetSensorDimensions") else { return nil }
        return MultitouchLibrary(list: unsafeBitCast(list, to: List.self), register: unsafeBitCast(register, to: Register.self),
                                 unregister: unsafeBitCast(unregister, to: Register.self), start: unsafeBitCast(start, to: Start.self),
                                 stop: unsafeBitCast(stop, to: Stop.self), size: unsafeBitCast(size, to: Size.self))
    }()
}

private let edgeCallback: MultitouchLibrary.Callback = { _, data, count, _, _ in
    EdgeEngine.shared.frame(data.map { UnsafePointer($0.assumingMemoryBound(to: MTTouch.self)) }, count: Int(count))
    return 0
}

@MainActor @Observable
final class TrackpadEdges {
    static let shared = TrackpadEdges()

    enum Status: Equatable { case off, ready, missing, blocked, unsupported }

    /// Почему модуль не работает. nil: всё в порядке.
    static func problem(_ status: Status) -> String? {
        switch status {
        case .off, .ready: nil
        case .missing: String(localized: "Трекпад не найден. Подключите его, и модуль заработает сам.")
        case .blocked: String(localized: "macOS не отдаёт касания трекпада. Выключите модуль и включите снова.")
        case .unsupported: String(localized: "Не работает на этой версии macOS.")
        }
    }

    private(set) var status = Status.off

    /// Список держит сами устройства, пока за ними следим.
    @ObservationIgnored private var list: CFArray?
    @ObservationIgnored private var pads: [UnsafeMutableRawPointer] = []
    @ObservationIgnored private var observers: [any NSObjectProtocol] = []
    @ObservationIgnored private var port: IONotificationPortRef?
    @ObservationIgnored private var iterators: [io_iterator_t] = []
    @ObservationIgnored private var restarting: Task<Void, Never>?

    /// Включает и выключает слежение вместе с модулем.
    func sync(enabled: Bool) {
        guard !CommandLine.arguments.contains("--snapshot") else { return }
        if enabled {
            guard status == .off else { return }
            applySettings()
            watch()
            startPads()
        } else {
            guard status != .off else { return }
            restarting?.cancel()
            unwatch()
            stopPads()
            status = .off
        }
    }

    func applySettings() {
        let prefs = IslandPrefs.shared
        EdgeEngine.shared.configure(.init(key: prefs.edgeKey, swapped: prefs.edgeSwap, sensitivity: EdgeRules.sensitivity(prefs.edgeSensitivity),
                                          click: prefs.edgeClick))
    }

    private func startPads() {
        guard let library = MultitouchLibrary.shared else { status = .unsupported; return }
        guard let found = library.list()?.takeRetainedValue() else { status = .missing; return }
        list = found
        var seen = false
        for index in 0..<CFArrayGetCount(found) {
            guard let value = CFArrayGetValueAtIndex(found, index) else { continue }
            let pad = UnsafeMutableRawPointer(mutating: value)
            var rows: Int32 = 0, columns: Int32 = 0
            _ = library.size(pad, &rows, &columns)
            // Touch Bar и другие узкие датчики не трекпад.
            guard rows >= 10 else { continue }
            seen = true
            library.register(pad, edgeCallback)
            if library.start(pad, 0) == 0 { pads.append(pad) } else { library.unregister(pad, edgeCallback) }
        }
        status = !pads.isEmpty ? .ready : (seen ? .blocked : .missing)
    }

    private func stopPads() {
        if let library = MultitouchLibrary.shared {
            for pad in pads {
                library.unregister(pad, edgeCallback)
                _ = library.stop(pad)
            }
        }
        pads = []
        list = nil
        EdgeEngine.shared.cancel()
    }

    // MARK: Сон, крышка, подключение трекпада

    private func watch() {
        let center = NSWorkspace.shared.notificationCenter
        observers = [
            center.addObserver(forName: NSWorkspace.willSleepNotification, object: nil, queue: .main) { _ in EdgeEngine.shared.cancel() },
            center.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { TrackpadEdges.shared.restart() }
            },
        ]
        // Трекпад появился или пропал (подключили Magic Trackpad, открыли крышку): macOS сообщает сама, опроса нет.
        guard let port = IONotificationPortCreate(kIOMainPortDefault) else { return }
        self.port = port
        IONotificationPortSetDispatchQueue(port, .main)
        let changed: IOServiceMatchingCallback = { _, iterator in
            TrackpadEdges.drain(iterator)
            MainActor.assumeIsolated { TrackpadEdges.shared.restart() }
        }
        for event in [kIOFirstMatchNotification, kIOTerminatedNotification] {
            var iterator: io_iterator_t = 0
            guard IOServiceAddMatchingNotification(port, event, IOServiceMatching("AppleMultitouchDevice"), changed, nil, &iterator) == KERN_SUCCESS else { continue }
            // Уже подключённые трекпады новостью не считаются. Без этого прохода сообщения не приходят.
            Self.drain(iterator)
            iterators.append(iterator)
        }
    }

    private func unwatch() {
        observers.forEach { NSWorkspace.shared.notificationCenter.removeObserver($0) }
        observers = []
        iterators.forEach { IOObjectRelease($0) }
        iterators = []
        if let port { IONotificationPortDestroy(port) }
        port = nil
    }

    private nonisolated static func drain(_ iterator: io_iterator_t) {
        while case let service = IOIteratorNext(iterator), service != 0 { IOObjectRelease(service) }
    }

    /// После сна прежние устройства молчат, поэтому список берётся заново. Сразу после пробуждения он бывает пуст.
    private func restart() {
        restarting?.cancel()
        restarting = Task { [weak self] in
            for delay in [1.0, 3.0] {
                try? await Task.sleep(for: .seconds(delay))
                guard let self, !Task.isCancelled, status != .off else { return }
                stopPads()
                startPads()
                if status == .ready { return }
            }
        }
    }
}
