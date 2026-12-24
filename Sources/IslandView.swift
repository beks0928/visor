import AppKit
import Observation
import SwiftUI
import UniformTypeIdentifiers

// MARK: Модель

enum AgentState {
    case idle, working, waiting, done, error

    var color: Color {
        switch self {
        case .idle: Color(white: 0.45)
        case .working: Color(red: 0.44, green: 0.69, blue: 1.0)
        case .waiting: Color(red: 1.0, green: 0.71, blue: 0.33)
        case .done: Color(red: 0.37, green: 0.83, blue: 0.60)
        case .error: Color(red: 1.0, green: 0.42, blue: 0.42)
        }
    }
}

enum IslandTab: String, CaseIterable, Identifiable {
    case agents, chat, time, plans, clipboard, tools, shelf, dev, media

    var id: String { rawValue }

    var title: String {
        switch self {
        case .agents: String(localized: "Агенты")
        case .chat: String(localized: "Чат")
        case .time: String(localized: "Время")
        case .plans: String(localized: "Планы")
        case .clipboard: String(localized: "Буфер")
        case .tools: String(localized: "Инструменты")
        case .shelf: String(localized: "Полка")
        case .dev: "Dev"
        case .media: String(localized: "Медиа")
        }
    }

    /// Пояснение для подсказки над иконкой вкладки.
    var detail: String {
        switch self {
        case .agents: String(localized: "Что делают Claude Code, Codex и другие агенты, запросы разрешения и лимиты плана.")
        case .chat: String(localized: "Вопрос модели по вашему ключу: Claude, Gemini, OpenAI и другие.")
        case .time: String(localized: "Pomodoro, таймер, секундомер и мировые часы.")
        case .plans: String(localized: "Календарь и дела на сегодня и неделю.")
        case .clipboard: String(localized: "История копирования и сохранённые сниппеты.")
        case .tools: String(localized: "Калькулятор с курсами валют в одну строку и перевод.")
        case .shelf: String(localized: "Полка для файлов и снимков экрана: перетащите сюда, заберёте потом.")
        case .dev: String(localized: "Нагрузка Mac, Bluetooth, что греет, порты, GitHub и Vercel.")
        case .media: String(localized: "Плеер Spotify и Apple Music с текстом песен, сайты, телесуфлёр и заметки.")
        }
    }

    var symbol: String {
        switch self {
        case .agents: "house"
        case .chat: "bubble.left"
        case .time: "clock"
        case .plans: "checklist"
        case .clipboard: "doc.on.clipboard"
        case .tools: "plus.forwardslash.minus"
        case .shelf: "tray"
        case .dev: "chevron.left.forwardslash.chevron.right"
        case .media: "music.note"
        }
    }
}

/// Страницы поверх вкладок: «+» и настройки.
enum IslandPage: Equatable {
    case add, settings
}

enum SettingsTab: String, CaseIterable, Identifiable {
    case general, tabs, keys, sound, agents, calendars, awake, chat

    var id: String { rawValue }

    var title: String {
        switch self {
        case .awake: "Awake"
        case .chat: String(localized: "Чат")
        case .general: String(localized: "Основные")
        case .tabs: String(localized: "Вкладки")
        case .keys: String(localized: "Клавиши")
        case .sound: String(localized: "Звук")
        case .agents: String(localized: "Агенты")
        case .calendars: String(localized: "Календари")
        }
    }
}

/// Что показывает правая таблетка свёрнутого острова.
enum CapsuleItem: Hashable {
    case clock, timer, stopwatch, meeting, agent, music, site, tasks, battery, limits(AgentKind)

    /// Ключ вида таблетки для настройки «что показывать». Лимиты всех агентов считаются одним видом.
    var kind: String {
        switch self {
        case .clock: "clock"
        case .timer: "timer"
        case .stopwatch: "stopwatch"
        case .meeting: "meeting"
        case .agent: "agent"
        case .music: "music"
        case .site: "site"
        case .tasks: "tasks"
        case .battery: "battery"
        case .limits: "limits"
        }
    }

    /// Виды таблеток в меню по правому клику.
    static let menuKinds: [(kind: String, title: String)] = [
        ("clock", String(localized: "Часы")), ("timer", String(localized: "Таймер")), ("stopwatch", String(localized: "Секундомер")), ("meeting", String(localized: "Ближайшая встреча")),
        ("agent", String(localized: "Агент Claude")), ("music", String(localized: "Музыка")), ("site", String(localized: "Сайты: YouTube, TikTok…")),
        ("tasks", String(localized: "Дела на сегодня")), ("battery", String(localized: "Низкий заряд")), ("limits", String(localized: "Лимиты агентов")),
    ]
}

/// Модули и интеграции. По умолчанию все выключены, включаются на странице «+».
enum IslandModule: String, CaseIterable, Identifiable {
    case ports, github, vercel, headphones, focus, trackpad

    var id: String { rawValue }

    var title: String {
        switch self {
        case .ports: String(localized: "Порты")
        case .github: "GitHub"
        case .vercel: "Vercel"
        case .headphones: String(localized: "Наушники")
        case .focus: String(localized: "Фокус")
        case .trackpad: String(localized: "Трекпад")
        }
    }

    var subtitle: String {
        switch self {
        case .ports: String(localized: "локальные серверы")
        case .github: String(localized: "PR и проверки CI")
        case .vercel: String(localized: "деплои")
        case .headphones: String(localized: "имя и заряд при подключении")
        case .focus: String(localized: "напоминание о соцсетях во время помидора, итог дня")
        case .trackpad: String(localized: "громкость и яркость на краях")
        }
    }
}

@MainActor @Observable
final class IslandModel {
    var isOpen = false
    var isHovering = false
    /// Остров сняли с выреза и поставили к краю экрана (или тащат сейчас): он рисуется отдельной капсулой.
    var floating = false
    /// Край, у которого стоит снятый с выреза остров. nil: на вырезе или его тащат (в руке капсула лежачая).
    var dockEdge: DockEdge?
    /// Место капсулы вдоль края, 0…1: на той же доле она стоит и внутри своего окна. В руке капсула посередине окна.
    var dockAlong: Double = 0.5
    /// Размер нарисованной капсулы у края и стоит ли она вертикально: по ним окно подгоняется под капсулу.
    @ObservationIgnored var pillSize: CGSize = .zero
    @ObservationIgnored var pillVertical = false
    @ObservationIgnored var onPillResize: (() -> Void)?
    /// Куда смотрит точка в кольце агента, в pt относительно центра.
    var eye: CGSize = .zero
    var page: IslandPage?
    var settingsTab: SettingsTab = .general
    /// Остров не сворачивается сам, пока вы что-то пишете в нём.
    var keepOpen = false
    /// Выбранные внутри вкладок страницы. Хранятся здесь, чтобы стрелки вверх и вниз на клавиатуре могли их переключать.
    var mediaSub: MediaSub = .player
    /// Заряд, когда он ниже 20 % и Mac не на зарядке: тогда в ротации появляется таблетка заряда.
    var lowBattery: Int?
    var devSub: DevSub = .system
    var toolsSub: ToolsSub = .line
    var plansHorizon: PlanHorizon = .day
    /// Номер таблетки справа, меняется раз в 3 секунды, пока остров свёрнут.
    var rotation = 0
    /// Текст песни развёрнут: окно острова выше обычного.
    var lyricsExpanded = false
    /// Вид с крупной обложкой: окно немного выше обычного, но ниже, чем у текста.
    var coverExpanded = false

    /// Цвет кольца это агент, точка внутри это состояние. Берутся из живых сессий.
    var agentState: AgentState { AgentCenter.shared.summary.state }
    var agentColor: Color { AgentCenter.shared.summary.agent.color }

    var capsuleItems: [CapsuleItem] {
        var items: [CapsuleItem] = [.clock]
        if TimeStore.shared.countdown != nil { items.append(.timer) }
        if TimeStore.shared.swRunning { items.append(.stopwatch) }
        if CalendarService.shared.imminentEvent() != nil { items.append(.meeting) }
        if AgentCenter.shared.focusSession != nil { items.append(.agent) }
        if PlayerController.shared.nowPlaying != nil { items.append(.music) }
        if SiteWatcher.shared.current != nil { items.append(.site) }
        if PlansStore.shared.tasks(in: .day).contains(where: { !$0.done }) { items.append(.tasks) }
        if lowBattery != nil { items.append(.battery) }
        items += AgentCenter.shared.usageAgents.map { CapsuleItem.limits($0) }
        // Виды, выключенные в меню по правому клику, в ротацию не попадают. Если выключено всё, таблетки нет совсем.
        let hidden = IslandPrefs.shared.hiddenCapsules
        return items.filter { !hidden.contains($0.kind) }
    }

    var currentCapsule: CapsuleItem {
        let items = capsuleItems
        return items.isEmpty ? .clock : items[rotation % items.count]
    }

    func openSettings(_ tab: SettingsTab) {
        settingsTab = tab
        page = .settings
    }

    private(set) var tab: IslandTab
    /// Порядок всех вкладок в рейке. Включённые показываются в этом порядке.
    private(set) var tabOrder: [IslandTab]
    private(set) var enabledTabs: Set<IslandTab>
    private(set) var enabledModules: Set<IslandModule>
    private(set) var isMuted: Bool

    @ObservationIgnored private let defaults: UserDefaults

    private enum Key {
        static let tab = "island.tab"
        static let tabs = "island.enabledTabs"
        static let order = "island.tabOrder"
        static let modules = "island.enabledModules"
        static let muted = "island.muted"
    }

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        var seen = Set<IslandTab>()
        let savedOrder = (defaults.stringArray(forKey: Key.order) ?? []).compactMap(IslandTab.init(rawValue:)).filter { seen.insert($0).inserted }
        // Новые вкладки, которых нет в сохранённом порядке, встают в конец.
        tabOrder = savedOrder + IslandTab.allCases.filter { !savedOrder.contains($0) }
        let savedTabs = defaults.stringArray(forKey: Key.tabs)?.compactMap(IslandTab.init(rawValue:))
        // «Агенты» остаются всегда, иначе остров может остаться без единой вкладки.
        let tabs = Set(savedTabs ?? IslandTab.allCases).union([.agents])
        enabledTabs = tabs
        let savedTab = defaults.string(forKey: Key.tab).flatMap(IslandTab.init(rawValue:))
        tab = savedTab.flatMap { tabs.contains($0) ? $0 : nil } ?? .agents
        enabledModules = Set(defaults.stringArray(forKey: Key.modules)?.compactMap(IslandModule.init(rawValue:)) ?? [])
        isMuted = defaults.bool(forKey: Key.muted)
        SoundEngine.shared.isMuted = isMuted
    }

    /// Включённые вкладки в порядке рейки.
    var visibleTabs: [IslandTab] {
        tabOrder.filter { enabledTabs.contains($0) }
    }

    /// Перетаскивание в рейке: вкладка встаёт на место той, на которую её бросили.
    func moveTab(_ tab: IslandTab, onto target: IslandTab) {
        guard tab != target, let from = tabOrder.firstIndex(of: tab), let to = tabOrder.firstIndex(of: target) else { return }
        tabOrder.remove(at: from)
        tabOrder.insert(tab, at: to)
        defaults.set(tabOrder.map(\.rawValue), forKey: Key.order)
    }

    func resetTabOrder() {
        tabOrder = IslandTab.allCases
        defaults.set(tabOrder.map(\.rawValue), forKey: Key.order)
    }

    /// Стрелки на странице «+»: на одну позицию влево (-1) или вправо (+1).
    func moveTab(_ tab: IslandTab, by offset: Int) {
        guard let index = tabOrder.firstIndex(of: tab) else { return }
        // Большой сдвиг (в начало или в конец) упирается в край списка.
        let target = max(0, min(tabOrder.count - 1, index + offset))
        moveTab(tab, onto: tabOrder[target])
    }

    func select(_ tab: IslandTab) {
        self.tab = tab
        page = nil
        defaults.set(tab.rawValue, forKey: Key.tab)
    }

    func togglePage(_ target: IslandPage) {
        page = page == target ? nil : target
    }

    func setTab(_ tab: IslandTab, enabled: Bool) {
        guard tab != .agents else { return }
        if enabled {
            enabledTabs.insert(tab)
        } else {
            enabledTabs.remove(tab)
            if self.tab == tab { select(.agents) }
        }
        defaults.set(visibleTabs.map(\.rawValue), forKey: Key.tabs)
        // Вкладку включили: её служба стартует сейчас, и разрешение macOS спрашивается в этот момент.
        if enabled { TabServices.sync(model: self) }
    }

    func setModule(_ module: IslandModule, enabled: Bool) {
        if enabled { enabledModules.insert(module) } else { enabledModules.remove(module) }
        defaults.set(enabledModules.map(\.rawValue).sorted(), forKey: Key.modules)
        if module == .headphones { HeadphonesWatch.shared.sync(enabled: enabled) }
        if module == .focus { FocusGuard.shared.sync(enabled: enabled) }
        if module == .trackpad { TrackpadEdges.shared.sync(enabled: enabled) }
    }

    func toggleMute() {
        isMuted.toggle()
        SoundEngine.shared.isMuted = isMuted
        defaults.set(isMuted, forKey: Key.muted)
    }
}

/// Размеры свёрнутого острова. Крылья узкие: слева кольцо, справа таблетка, всё прижато к вырезу.
enum IslandLayout {
    static let edgePadding: CGFloat = 12
    static let leftWing: CGFloat = 46
    static let rightWing: CGFloat = 158

    /// Таблетка на экране: включена и есть что показать. Уровень громкости и яркости виден, даже если таблетка спрятана.
    @MainActor static func capsuleShown(for model: IslandModel) -> Bool {
        EdgeLevel.shared.visible || (IslandPrefs.shared.capsuleVisible && !model.capsuleItems.isEmpty)
    }

    /// Ширина крыльев свёрнутого острова. Спрятанный глазок или таблетка места не занимают: остров сжимается до выреза.
    @MainActor static func wings(for model: IslandModel) -> (left: CGFloat, right: CGFloat) {
        let prefs = IslandPrefs.shared
        let eye = prefs.eyeVisible ? leftWing : 0
        let capsule = capsuleShown(for: model) ? rightWing : 0
        return prefs.swapSides ? (capsule, eye) : (eye, capsule)
    }
}

// MARK: Корневой вид

struct IslandView: View {
    let model: IslandModel
    let notchWidth: CGFloat
    let rowHeight: CGFloat
    let onToggle: () -> Void
    let onClose: () -> Void

    var body: some View {
        Group {
            if model.isOpen {
                OpenIsland(model: model, rowHeight: rowHeight, onClose: onClose)
            } else {
                ClosedIsland(model: model, notchWidth: notchWidth, rowHeight: rowHeight)
                    .contentShape(Rectangle())
                    // Перетаскивание ведёт сам контроллер, следя за мышью на уровне окна (IslandController.trackDrag).
                    .onTapGesture(perform: onToggle)
            }
        }
        .preferredColorScheme(.dark)
        // Файлы, брошенные на остров, ложатся на полку.
        .onDrop(of: [.fileURL], isTargeted: nil) { providers in
            ShelfStore.accept(providers)
            return true
        }
    }
}

// MARK: Свёрнутый остров: по бокам выреза

struct ClosedIsland: View {
    let model: IslandModel
    let notchWidth: CGFloat
    let rowHeight: CGFloat

    private enum Wing { case eye, capsule }

    private var swapped: Bool { IslandPrefs.shared.swapSides }

    @ViewBuilder private func wing(_ kind: Wing) -> some View {
        switch kind {
        case .eye: EyeRing(model: model)
        case .capsule: RotatingCapsule(model: model)
        }
    }

    var body: some View {
        Group {
            if model.floating {
                DockedIsland(model: model)
            } else {
                notched
            }
        }
        // Правый клик или касание двумя пальцами по острову: что показывать и как прятать.
        .contextMenu { IslandContextMenu(model: model) }
    }

    /// На вырезе: глазок и таблетка по бокам от него.
    private var notched: some View {
        let wings = IslandLayout.wings(for: model)
        return HStack(spacing: 0) {
            if wings.left > 0 {
                wing(swapped ? .capsule : .eye)
                    .padding(.leading, IslandLayout.edgePadding)
                    .frame(width: wings.left, alignment: .leading)
            }
            // Под вырезом промежуток его ширины.
            Color.clear.frame(width: notchWidth)
            if wings.right > 0 {
                wing(swapped ? .eye : .capsule)
                    .padding(.leading, IslandLayout.edgePadding)
                    .frame(width: wings.right, alignment: .leading)
            }
        }
        .frame(height: rowHeight)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(UnevenRoundedRectangle(bottomLeadingRadius: 12, bottomTrailingRadius: 12).fill(.black))
    }
}

/// Свёрнутый остров у края экрана (и в руке, пока его тащат): чёрная капсула ровно по размеру содержимого.
/// У верхнего и нижнего края лежит, у левого и правого стоит вертикально.
struct DockedIsland: View {
    let model: IslandModel

    private struct Measure: Equatable {
        let size: CGSize
        let vertical: Bool
    }

    /// Где капсула стоит внутри окна, если окно больше неё: прижата к своему краю, вдоль него на доле `dockAlong`.
    private var anchor: CGPoint {
        guard let edge = model.dockEdge else { return CGPoint(x: 0.5, y: 0.5) }
        let along = CGFloat(min(1, max(0, model.dockAlong)))
        switch edge {
        case .top: return CGPoint(x: along, y: 0)
        case .bottom: return CGPoint(x: along, y: 1)
        case .left: return CGPoint(x: 0, y: along)
        case .right: return CGPoint(x: 1, y: along)
        }
    }

    var body: some View {
        let vertical = model.dockEdge?.vertical == true
        let anchor = anchor
        GeometryReader { proxy in
            ZStack(alignment: .topLeading) {
                Color.clear
                pill(vertical: vertical)
                    .fixedSize()
                    .onGeometryChange(for: Measure.self) { Measure(size: $0.size, vertical: vertical) } action: { measure in
                        model.pillSize = measure.size
                        model.pillVertical = measure.vertical
                        model.onPillResize?()
                    }
                    .alignmentGuide(.leading) { -anchor.x * (proxy.size.width - $0.width) }
                    .alignmentGuide(.top) { -anchor.y * (proxy.size.height - $0.height) }
            }
        }
    }

    @ViewBuilder private func pill(vertical: Bool) -> some View {
        let prefs = IslandPrefs.shared
        let showEye = prefs.eyeVisible
        let showCapsule = IslandLayout.capsuleShown(for: model)
        if vertical {
            VStack(spacing: 6) {
                if showEye { EyeRing(model: model) }
                if showCapsule { StandingCapsule(model: model) }
            }
            .padding(.vertical, 9)
            .frame(width: EdgeDock.verticalWidth)
            .frame(minHeight: EdgeDock.verticalWidth)
            .background(.black, in: RoundedRectangle(cornerRadius: EdgeDock.verticalWidth / 2, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: EdgeDock.verticalWidth / 2, style: .continuous).strokeBorder(Color.white.opacity(0.14), lineWidth: 1))
        } else {
            HStack(spacing: 8) {
                if prefs.swapSides {
                    if showCapsule { RotatingCapsule(model: model, dotsFirst: true) }
                    if showEye { EyeRing(model: model) }
                } else {
                    if showEye { EyeRing(model: model) }
                    if showCapsule { RotatingCapsule(model: model) }
                }
            }
            .padding(.horizontal, 7)
            .frame(height: EdgeDock.thickness)
            .frame(minWidth: 56)
            .background(.black, in: Capsule())
            .overlay(Capsule().strokeBorder(Color.white.opacity(0.14), lineWidth: 1))
        }
    }
}

/// Меню свёрнутого острова: спрятать глазок и таблетку, выбрать виды таблеток, скорость, режим «не засыпать».
struct IslandContextMenu: View {
    let model: IslandModel

    var body: some View {
        let prefs = IslandPrefs.shared
        let lid = LidAwake.shared
        Toggle("Показывать глазок", isOn: Binding(get: { prefs.showEye }, set: { prefs.showEye = $0 }))
        Toggle("Показывать таблетку", isOn: Binding(get: { prefs.showCapsule }, set: { prefs.showCapsule = $0 }))
        Button(prefs.swapSides ? String(localized: "Глазок слева, таблетка справа") : String(localized: "Таблетка слева, глазок справа")) { prefs.swapSides.toggle() }
        Menu("Скрыть остров на время") {
            Button("На 15 минут") { prefs.hiddenUntil = Date().addingTimeInterval(15 * 60) }
            Button("На час") { prefs.hiddenUntil = Date().addingTimeInterval(3600) }
            Button("До перезапуска Visor") { prefs.hiddenUntil = .distantFuture }
            if prefs.temporarilyHidden {
                Divider()
                Button("Показать сейчас") { prefs.hiddenUntil = nil }
            }
        }
        Menu("Что показывать в таблетке") {
            ForEach(CapsuleItem.menuKinds, id: \.kind) { entry in
                Toggle(entry.title, isOn: Binding(
                    get: { !prefs.hiddenCapsules.contains(entry.kind) },
                    set: { on in if on { prefs.hiddenCapsules.remove(entry.kind) } else { prefs.hiddenCapsules.insert(entry.kind) } }
                ))
            }
        }
        Menu("Менять таблетку каждые") {
            Picker("Менять таблетку каждые", selection: Binding(get: { prefs.rotationSeconds }, set: { prefs.rotationSeconds = $0 })) {
                ForEach(IslandPrefs.rotationOptions, id: \.self) { Text("\($0) с").tag($0) }
            }
            .pickerStyle(.inline)
        }
        Divider()
        Menu("Не засыпать при закрытой крышке") {
            if lid.active {
                Button("Выключить") { Task { await lid.stop() } }
            } else {
                ForEach(LidPmset.durations, id: \.seconds) { option in
                    Button(option.seconds == 0 ? String(localized: "Пока не выключу") : String(localized: "На \(option.title)")) { Task { await lid.enable(seconds: option.seconds) } }
                }
            }
        }
        Toggle("Без звука", isOn: Binding(get: { model.isMuted }, set: { _ in model.toggleMute() }))
        Divider()
        if prefs.position != nil {
            Button("Вернуть к вырезу") { IslandController.shared.returnToNotch() }
        }
        Button("Настройки Visor…") {
            model.openSettings(.general)
            IslandController.shared.open(userInitiated: true)
        }
    }
}

/// Кольцо агента «Глаз»: цвет кольца это агент, точка внутри это состояние.
/// Точка смотрит на курсор. При наведении возвращается в центр пружиной, от кольца расходится круг.
struct EyeRing: View {
    let model: IslandModel
    @State private var ripple: CGFloat = 1

    var body: some View {
        let offset = model.isHovering ? CGSize.zero : model.eye
        ZStack {
            Circle()
                .stroke(model.agentColor, lineWidth: 2)
                .frame(width: 20, height: 20)
            Circle()
                .stroke(model.agentColor, lineWidth: 1)
                .frame(width: 20, height: 20)
                .scaleEffect(1 + 0.9 * ripple)
                .opacity((1 - ripple) * 0.8)
            Circle()
                .fill(model.agentState.color)
                .frame(width: 8, height: 8)
                .offset(offset)
                .animation(
                    model.isHovering ? .interpolatingSpring(stiffness: 220, damping: 9) : .linear(duration: 0.08),
                    value: offset
                )
        }
        .frame(width: 22, height: 22)
        .onChange(of: model.isHovering) { _, hovering in
            guard hovering else { return }
            ripple = 0
            Task { @MainActor in
                try? await Task.sleep(for: .milliseconds(30))
                withAnimation(.easeOut(duration: 0.7)) { ripple = 1 }
            }
        }
    }
}

/// Правая фишка: таблетки меняют друг друга, справа точки с номером. Сейчас это часы и состояние агента.
/// Таймер, лимит плана и встреча добавятся на шагах 6, 7 и 3e.
struct RotatingCapsule: View {
    let model: IslandModel
    /// Точки с номером таблетки слева от неё: так у капсулы, где таблетка стоит слева от глазка.
    var dotsFirst = false

    var body: some View {
        // Уровень громкости или яркости важнее всего, пока его меняют: появляется и уходит сразу, без перехода.
        if let reading = EdgeLevel.shared.reading { EdgeLevelPill(reading: reading) } else { rotating }
    }

    private var rotating: some View {
        let items = model.capsuleItems
        let alert = AlertCenter.shared.current
        return HStack(spacing: 6) {
            if dotsFirst, items.count > 1, alert == nil { dots(items.count) }
            Group {
                if let alert {
                    AlertCapsule(alert: alert)
                } else {
                switch model.currentCapsule {
                case .clock: ClockCapsule()
                case .timer: TimerCapsule()
                case .stopwatch: StopwatchCapsule()
                case .music: MusicCapsule()
                case .site: SiteCapsule()
                case .tasks: TasksCapsule()
                case .battery: BatteryCapsule(percent: model.lowBattery ?? 0)
                case .meeting: MeetingCapsule()
                case .agent: AgentCapsule()
                case .limits(let agent): LimitsCapsule(agent: agent)
                }
                }
            }
            .id(alert?.kind.hashValue ?? model.currentCapsule.hashValue)
            .transition(.opacity.combined(with: .offset(y: 6)))
            .contentShape(Rectangle())
            // Нажатие на таблетку открывает остров сразу на её вкладке: время на «Время», песня на «Плеер».
            .onTapGesture {
                if let alert { IslandController.shared.openFromAlert(alert) } else { IslandController.shared.openFromPill(model.currentCapsule) }
            }
            if !dotsFirst, items.count > 1, alert == nil { dots(items.count) }
        }
        .animation(.easeOut(duration: 0.3), value: model.currentCapsule)
        .animation(.easeOut(duration: 0.3), value: alert?.kind)
    }

    private func dots(_ count: Int) -> some View {
        VStack(spacing: 3) {
            ForEach(0..<count, id: \.self) { index in
                Circle()
                    .fill(index == model.rotation % count ? Color.white : Color(white: 0.25))
                    .frame(width: 4, height: 4)
            }
        }
    }
}

/// Таблетка стоячего острова (у левого и правого края): значок и короткое значение друг под другом.
/// Длинный текст сюда не входит: у песни и сайта остаётся значок, у агента время работы или состояние.
struct StandingCapsule: View {
    let model: IslandModel

    private static let clock: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm"
        return formatter
    }()

    var body: some View {
        if let reading = EdgeLevel.shared.reading { EdgeLevelChip(reading: reading) } else { rotating }
    }

    private var rotating: some View {
        let items = model.capsuleItems
        let alert = AlertCenter.shared.current
        return VStack(spacing: 6) {
            Group {
                if let alert {
                    StandingChip(text: nil, tint: alert.state.color) {
                        Image(systemName: alert.symbol).font(.system(size: 11, weight: .semibold)).foregroundStyle(alert.state.color)
                    }
                } else {
                    content(model.currentCapsule)
                }
            }
            .id(alert?.kind.hashValue ?? model.currentCapsule.hashValue)
            .transition(.opacity)
            .contentShape(Rectangle())
            .onTapGesture {
                if let alert { IslandController.shared.openFromAlert(alert) } else { IslandController.shared.openFromPill(model.currentCapsule) }
            }
            if items.count > 1, alert == nil {
                HStack(spacing: 2) {
                    ForEach(0..<items.count, id: \.self) { index in
                        Circle()
                            .fill(index == model.rotation % items.count ? Color.white : Color(white: 0.25))
                            .frame(width: 3, height: 3)
                    }
                }
            }
        }
        .animation(.easeOut(duration: 0.3), value: model.currentCapsule)
        .animation(.easeOut(duration: 0.3), value: alert?.kind)
    }

    @ViewBuilder private func content(_ item: CapsuleItem) -> some View {
        switch item {
        case .clock:
            TimelineView(.everyMinute) { context in
                StandingChip(text: Self.clock.string(from: context.date)) { Image(systemName: "clock").font(.system(size: 11)) }
            }
        case .timer:
            TimelineView(.periodic(from: .now, by: TimeStore.shared.isFinished ? 0.5 : 1)) { context in
                let store = TimeStore.shared
                let left = store.remaining(at: context.date)
                let warn = TimerPill.warns(left: left, total: store.countdown?.total ?? 0, finished: store.isFinished)
                let blinkOff = store.isFinished && Int(context.date.timeIntervalSinceReferenceDate / 0.5) % 2 == 1
                // Как у лежачей таблетки: время крупно, плитка — шкала, оставшееся тает сверху вниз.
                // Время вышло: плитка красная и мигает.
                StandingChip(text: store.isFinished ? String(localized: "готово") : TimeFormat.short(left),
                             tint: store.isFinished ? AgentState.error.color : (warn ? AgentState.waiting.color : nil),
                             progress: store.isFinished ? (blinkOff ? 0 : 1) : TimerPill.fraction(left: left, total: store.countdown?.total ?? 0),
                             muted: store.isPaused) {
                    Image(systemName: store.isPaused ? "pause.fill" : "timer")
                        .font(.system(size: store.isPaused ? 9.5 : 11, weight: .semibold))
                }
            }
        case .stopwatch:
            TimelineView(.periodic(from: .now, by: 1)) { context in
                StandingChip(text: TimeFormat.stopwatch(TimeStore.shared.swElapsed(at: context.date)).split(separator: ".").first.map(String.init)) {
                    Image(systemName: "stopwatch").font(.system(size: 11, weight: .semibold))
                }
            }
        case .music:
            if let track = PlayerController.shared.nowPlaying {
                let playing = track.isPlaying == true
                StandingChip(text: nil) {
                    Image(systemName: playing ? "waveform" : "pause.fill")
                        .font(.system(size: 12, weight: .bold))
                        .foregroundStyle(track.source.color)
                        .symbolEffect(.variableColor.iterative, isActive: playing)
                }
            }
        case .site:
            if let tab = SiteWatcher.shared.current {
                StandingChip(text: nil) {
                    Image(systemName: tab.symbol).font(.system(size: 12, weight: .bold)).foregroundStyle(tab.color)
                }
            }
        case .tasks:
            let left = PlansStore.shared.tasks(in: .day).filter { !$0.done }.count
            StandingChip(text: "\(left)") { Image(systemName: "checklist").font(.system(size: 11, weight: .semibold)) }
        case .battery:
            let percent = model.lowBattery ?? 0
            StandingChip(text: "\(percent)%") {
                Image(systemName: percent < 10 ? "battery.0percent" : "battery.25percent")
                    .font(.system(size: 12))
                    .foregroundStyle(AgentState.error.color)
            }
        case .meeting:
            TimelineView(.periodic(from: .now, by: 30)) { context in
                if let event = CalendarService.shared.imminentEvent(at: context.date) {
                    let started = event.start <= context.date
                    StandingChip(text: started ? nil : Self.clock.string(from: event.start), tint: started ? AgentState.done.color : nil) {
                        Image(systemName: "calendar").font(.system(size: 11, weight: .semibold))
                    }
                }
            }
        case .agent:
            if let session = AgentCenter.shared.focusSession {
                TimelineView(.periodic(from: .now, by: 1)) { context in
                    StandingChip(text: Self.agentText(session, at: context.date)) {
                        Circle().fill(session.state.agentState.color).frame(width: 8, height: 8)
                    }
                }
            }
        case .limits(let agent):
            if let usage = AgentCenter.shared.usage[agent], let window = usage.fiveHour ?? usage.sevenDay {
                StandingChip(text: "\(Int(window.effectivePct().rounded()))%") {
                    Circle().fill(agent.color).frame(width: 7, height: 7)
                }
            }
        }
    }

    /// Работает: сколько уже (текст в плитке сам ужимается под ширину). Иначе состояние словом.
    static func agentText(_ session: AgentSession, at date: Date) -> String {
        guard session.state == .working, let since = session.workingSince else { return session.state.title }
        let seconds = max(0, Int(date.timeIntervalSince(since)))
        return seconds >= 3600 ? String(format: "%d:%02d:%02d", seconds / 3600, seconds % 3600 / 60, seconds % 60)
                               : String(format: "%d:%02d", seconds / 60, seconds % 60)
    }
}

/// Плитка стоячей таблетки: значок сверху, короткое значение под ним. Того же вида, что лежачие таблетки.
struct StandingChip<Icon: View>: View {
    let text: String?
    var tint: Color?
    /// Шкала внутри плитки (таймер): светлая часть снизу — сколько осталось. nil: плитка ровная.
    var progress: Double?
    /// На паузе значок и текст приглушены.
    var muted = false
    @ViewBuilder let icon: Icon

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 11, style: .continuous)
        VStack(spacing: 3) {
            icon.frame(height: 14)
            if let text, !text.isEmpty {
                Text(text)
                    .font(.system(size: 10.5, design: .rounded).monospacedDigit())
                    .lineLimit(1)
                    .minimumScaleFactor(0.6)
            }
        }
        .foregroundStyle(muted ? Palette.muted : (progress != nil && tint != nil ? tint! : Palette.text))
        .padding(.vertical, 6)
        .padding(.horizontal, 2)
        .frame(width: 34)
        .background {
            if let progress {
                GeometryReader { proxy in
                    ZStack(alignment: .bottom) {
                        Color.white.opacity(0.06)
                        (tint ?? Color.white).opacity(muted ? 0.08 : (tint == nil ? 0.13 : 0.24))
                            .frame(height: proxy.size.height * min(1, max(0, progress)))
                    }
                }
                .clipShape(shape)
            } else {
                shape.fill((tint ?? Color.white).opacity(tint == nil ? 0.10 : 0.22))
            }
        }
        .overlay(shape.strokeBorder(tint?.opacity(progress == nil ? 0.7 : 0.5) ?? Palette.cardBorder, lineWidth: 1))
    }
}

struct AgentCapsule: View {
    var body: some View {
        if let session = AgentCenter.shared.focusSession {
            TimelineView(.periodic(from: .now, by: 1)) { context in
                HStack(spacing: 6) {
                    Circle().fill(session.state.agentState.color).frame(width: 6, height: 6)
                    Text(label(for: session, at: context.date))
                        .font(.system(size: 10.5, design: .rounded).monospacedDigit())
                        .fixedSize()
                }
                .padding(.horizontal, 8)
                .frame(height: 24)
                .background(Color.white.opacity(0.10), in: Capsule())
                .overlay(Capsule().stroke(Palette.cardBorder))
            }
        }
    }

    private func label(for session: AgentSession, at date: Date) -> String {
        guard session.state == .working, let since = session.workingSince else { return session.state.title }
        let seconds = max(0, Int(date.timeIntervalSince(since)))
        if seconds >= 3600 {
            return String(format: String(localized: "работает %d:%02d:%02d"), seconds / 3600, seconds % 3600 / 60, seconds % 60)
        }
        return String(format: String(localized: "работает %d:%02d"), seconds / 60, seconds % 60)
    }
}

/// Лимиты плана: «5ч 42% · н 18%». Точка слева показывает, чей это лимит.
struct LimitsCapsule: View {
    let agent: AgentKind

    var body: some View {
        if let usage = AgentCenter.shared.usage[agent] {
            let parts = [usage.fiveHour.map { String(localized: "5ч \(Int($0.effectivePct().rounded()))%") },
                         usage.sevenDay.map { String(localized: "н \(Int($0.effectivePct().rounded()))%") }].compactMap { $0 }
                + (usage.models ?? []).map { "\($0.name) \(Int($0.window.effectivePct().rounded()))%" }
            HStack(spacing: 5) {
                Circle().fill(agent.color).frame(width: 5, height: 5)
                Text(parts.joined(separator: " · "))
                    .font(.system(size: 10.5, design: .rounded).monospacedDigit())
                    .fixedSize()
            }
            .padding(.horizontal, 8)
            .frame(height: 24)
            .background(Color.white.opacity(0.10), in: Capsule())
            .overlay(Capsule().stroke(Palette.cardBorder))
        }
    }
}

/// Общий вид таблетки у выреза: значок или точка и короткий текст.
struct PillLabel<Leading: View>: View {
    let text: String
    var maxWidth: CGFloat?
    @ViewBuilder let leading: Leading

    var body: some View {
        HStack(spacing: 6) {
            leading
            Text(text)
                .font(.system(size: 10.5, design: .rounded).monospacedDigit())
                .lineLimit(1)
                .truncationMode(.tail)
                .frame(maxWidth: maxWidth, alignment: .leading)
                .fixedSize(horizontal: maxWidth == nil, vertical: true)
        }
        .padding(.horizontal, 8)
        .frame(height: 24)
        .background(Color.white.opacity(0.10), in: Capsule())
        .overlay(Capsule().stroke(Palette.cardBorder))
    }
}

/// Что играет: значок состояния цвета сервиса и название. Название обрезается многоточием, если не помещается.
struct MusicCapsule: View {
    var body: some View {
        if let track = PlayerController.shared.nowPlaying {
            let playing = track.isPlaying == true
            PillLabel(text: track.title, maxWidth: 86) {
                Image(systemName: playing ? "waveform" : "pause.fill")
                    .font(.system(size: 9, weight: .bold))
                    .foregroundStyle(track.source.color)
                    .symbolEffect(.variableColor.iterative, isActive: playing)
            }
        }
    }
}

struct StopwatchCapsule: View {
    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            let store = TimeStore.shared
            PillLabel(text: TimeFormat.stopwatch(store.swElapsed(at: context.date)).split(separator: ".").first.map(String.init) ?? "",
                      maxWidth: nil) {
                Image(systemName: "stopwatch").font(.system(size: 9, weight: .semibold))
            }
        }
    }
}

/// Сколько дел на сегодня ещё не сделано.
struct TasksCapsule: View {
    var body: some View {
        let left = PlansStore.shared.tasks(in: .day).filter { !$0.done }.count
        if left > 0 {
            PillLabel(text: left == 1 ? String(localized: "1 дело") : (L10n.russian ? "\(left) \(left < 5 ? "дела" : "дел")" : "\(left) tasks"), maxWidth: nil) {
                Image(systemName: "checklist").font(.system(size: 9, weight: .semibold))
            }
        }
    }
}

struct BatteryCapsule: View {
    let percent: Int

    var body: some View {
        PillLabel(text: "\(percent)%", maxWidth: nil) {
            Image(systemName: percent < 10 ? "battery.0percent" : "battery.25percent")
                .font(.system(size: 10))
                .foregroundStyle(AgentState.error.color)
        }
    }
}

struct ClockCapsule: View {
    private static let formatter: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm"
        return formatter
    }()

    var body: some View {
        TimelineView(.everyMinute) { context in
            HStack(spacing: 6) {
                Image(systemName: "clock").font(.system(size: 10))
                Text(Self.formatter.string(from: context.date))
                    .font(.system(size: 12, design: .rounded).monospacedDigit())
            }
            .padding(.horizontal, 10)
            .frame(height: 24)
            .background(Color.white.opacity(0.10), in: Capsule())
            .overlay(Capsule().stroke(Palette.cardBorder))
        }
    }
}

// MARK: Развёрнутый остров

enum Palette {
    /// Основной текст на стекле: почти чистый белый.
    static let text = Color.white.opacity(0.96)
    static let muted = Color.white.opacity(0.64)
    /// Слои лежат на стекле прозрачными белыми заливками: сквозь них проступает размытый рабочий стол.
    static let card = Color.white.opacity(0.10)
    static let cardBorder = Color.white.opacity(0.14)
    /// Главное действие и выбор: белый.
    static let accent = Color.white
    static let selected = Color.white.opacity(0.22)
    static let hover = Color.white.opacity(0.13)
    static let hairline = Color.white.opacity(0.12)
    static let good = Color(red: 0.42, green: 0.88, blue: 0.58)
}

struct OpenIsland: View {
    let model: IslandModel
    let rowHeight: CGFloat
    let onClose: () -> Void
    @State private var reorder = ReorderDrag()

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if Onboarding.shared.pending {
                // Первый запуск новой установки: вместо вкладок один экран выбора.
                OnboardingPage(model: model)
            } else {
                header
                if UpdateChecker.shared.promptVisible { UpdateBanner() }
                content
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .id(contentKey)
                    .transition(.opacity)
            }
        }
        // Единственное движение при смене вкладки: страница проявляется за 0,15 с.
        .animation(.easeOut(duration: 0.15), value: contentKey)
        // На вырезе верхняя полоса занята им; снятый с выреза остров начинается сразу с вкладок.
        .padding(.top, model.floating ? 14 : rowHeight + 4)
        .padding(.horizontal, 14)
        .padding(.bottom, 16)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(GlassBackground(rowHeight: rowHeight, floating: model.floating))
        .overlay { HintLayer() }
        .coordinateSpace(name: HintSpace.name)
    }

    /// Меняется, когда открывается другая страница или вкладка.
    private var contentKey: String {
        model.page.map { "page-\($0)" } ?? "tab-\(model.tab.rawValue)"
    }

    @ViewBuilder
    private var content: some View {
        switch model.page {
        case .add: AddPage(model: model)
        case .settings: SettingsPage(model: model)
        case nil:
            switch model.tab {
            case .agents: AgentsPage(model: model)
            case .shelf: ShelfPage(model: model)
            case .clipboard: ClipboardPage(model: model)
            case .time: TimePage(model: model)
            case .plans: PlansPage(model: model)
            case .tools: ToolsPage(model: model)
            case .dev: DevPage(model: model)
            case .chat: ChatPage(model: model)
            case .media: MediaPage(model: model)
            }
        }
    }

    private var header: some View {
        HStack(spacing: 2) {
            // Иконки переставляются перетаскиванием: взяли иконку, повели вдоль строки, остальные расступаются.
            // Порядок меняется уже в пути, поэтому точно целиться при отпускании не нужно.
            HStack(spacing: 2) {
                ForEach(Array(model.visibleTabs.enumerated()), id: \.element) { index, tab in
                    HeaderIcon(symbol: tab.symbol, title: tab.title, selected: model.page == nil && model.tab == tab,
                               showsTitle: true, lifted: false, detail: tab.detail,
                               keys: index < 9 ? ["\(index + 1)"] : []) {
                        model.select(tab)
                    }
                    .reorderable(tab, model: model, axis: .horizontal, space: "tabsRow", spacing: 2,
                                 order: model.visibleTabs, drag: reorder)
                }
            }
            .coordinateSpace(name: "tabsRow")
            .onPreferenceChange(TabFrames.self) { reorder.frames = $0 }
            HeaderIcon(symbol: "plus", title: String(localized: "Вкладки и модули"), selected: model.page == .add, showsTitle: false, lifted: false,
                       detail: String(localized: "Какие вкладки видны и какие модули включены: порты, GitHub, Vercel."), keys: ["="]) {
                model.togglePage(.add)
            }
            Spacer()
            if let reading = EdgeLevel.shared.reading { EdgeLevelPill(reading: reading) }
            HeaderIcon(symbol: "gearshape", title: String(localized: "Настройки"), selected: model.page == .settings, showsTitle: false, lifted: false,
                       detail: String(localized: "Остров, вкладки, клавиши, звуки, агенты, календари, Awake и чат. Все клавиши: ⇧/"), keys: [","]) {
                model.togglePage(.settings)
            }
            HeaderIcon(symbol: model.isMuted ? "speaker.slash" : "speaker.wave.2", title: model.isMuted ? String(localized: "Включить звук") : String(localized: "Выключить звук"),
                       selected: false, showsTitle: false, lifted: false,
                       detail: String(localized: "Звуки Visor: агент закончил, нужен ответ, таймер."), keys: ["M"]) {
                model.toggleMute()
            }
            HeaderIcon(symbol: "xmark", title: String(localized: "Свернуть"), selected: false, showsTitle: false, lifted: false,
                       detail: String(localized: "Остров уходит обратно в вырез."), keys: ["Esc"], action: onClose)
        }
    }
}

/// Иконка шапки. Выбранная вкладка показывает ещё и название, остальные только значок.
struct HeaderIcon: View {
    let symbol: String
    let title: String
    let selected: Bool
    let showsTitle: Bool
    let lifted: Bool
    var detail: String? = nil
    var keys: [String] = []
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 7) {
                Image(systemName: symbol)
                    .font(.system(size: 15, weight: .medium))
                if selected && showsTitle {
                    Text(title).font(.system(size: 12.5, weight: .medium))
                }
            }
            .foregroundStyle(selected ? Palette.text : (hovering ? Palette.text.opacity(0.85) : Palette.muted))
            .padding(.horizontal, selected && showsTitle ? 11 : 0)
            .frame(minWidth: 34, minHeight: 34)
            .background(selected ? Palette.selected : (hovering ? Palette.hover : .clear), in: Capsule())
            .opacity(lifted ? 0.45 : 1)
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .hint(title, detail, keys: keys)
        .accessibilityLabel(title)
    }
}

/// Рамки вкладок в координатах их контейнера: по ним определяется, над какой вкладкой сейчас курсор.
struct TabFrames: PreferenceKey {
    static let defaultValue: [IslandTab: CGRect] = [:]
    static func reduce(value: inout [IslandTab: CGRect], nextValue: () -> [IslandTab: CGRect]) {
        value.merge(nextValue()) { $1 }
    }
}

/// Состояние одного перетаскивания в списке или строке вкладок.
/// Пока иконку тянут, раскладка не меняется: взятая вкладка едет за курсором, соседи сдвигаются на её ширину, а порядок
/// записывается один раз при отпускании. Так нет петли «поменяли порядок, пересчитали положение, вкладку подбросило».
@MainActor @Observable
final class ReorderDrag {
    @ObservationIgnored var frames: [IslandTab: CGRect] = [:]
    private(set) var dragging: IslandTab?
    private(set) var translation: CGFloat = 0
    private(set) var target = 0
    @ObservationIgnored private var order: [IslandTab] = []
    @ObservationIgnored private var starts: [IslandTab: CGFloat] = [:]
    @ObservationIgnored private var origin = 0
    @ObservationIgnored private var length: CGFloat = 0

    private func mid(_ rect: CGRect, _ axis: Axis) -> CGFloat { axis == .horizontal ? rect.midX : rect.midY }

    func begin(_ tab: IslandTab, order: [IslandTab], axis: Axis, spacing: CGFloat) {
        guard dragging == nil, let frame = frames[tab] else { return }
        self.order = order
        starts = frames.mapValues { mid($0, axis) }
        origin = order.firstIndex(of: tab) ?? 0
        target = origin
        length = (axis == .horizontal ? frame.width : frame.height) + spacing
        translation = 0
        dragging = tab
    }

    func move(translation: CGFloat) {
        guard let dragging, let start = starts[dragging] else { return }
        self.translation = translation
        let pointer = start + translation
        target = order.indices.min { abs((starts[order[$0]] ?? 0) - pointer) < abs((starts[order[$1]] ?? 0) - pointer) } ?? origin
    }

    /// На сколько вкладка сейчас смещена: взятая едет за курсором, соседи расступаются.
    func shift(for tab: IslandTab) -> CGFloat {
        guard let dragging, let index = order.firstIndex(of: tab) else { return 0 }
        if tab == dragging { return translation }
        if origin < target, index > origin, index <= target { return -length }
        if origin > target, index >= target, index < origin { return length }
        return 0
    }

    func finish() -> (tab: IslandTab, onto: IslandTab)? {
        defer {
            dragging = nil
            translation = 0
        }
        guard let dragging, order.indices.contains(target), target != origin else { return nil }
        return (dragging, order[target])
    }
}

extension View {
    /// Вкладку можно взять и перетащить вдоль строки или списка. Свой жест вместо системного перетаскивания:
    /// он работает в окне острова, которое не активно, и даёт видимый отклик.
    func reorderable(_ tab: IslandTab, model: IslandModel, axis: Axis, space: String, spacing: CGFloat,
                     order: [IslandTab], drag: ReorderDrag) -> some View {
        modifier(TabReorder(tab: tab, model: model, axis: axis, space: space, spacing: spacing, order: order, drag: drag))
    }
}

struct TabReorder: ViewModifier {
    let tab: IslandTab
    let model: IslandModel
    let axis: Axis
    let space: String
    let spacing: CGFloat
    let order: [IslandTab]
    let drag: ReorderDrag

    func body(content: Content) -> some View {
        let lifted = drag.dragging == tab
        let others = drag.dragging != nil && !lifted
        let shift = drag.shift(for: tab)
        content
            .background(GeometryReader { proxy in
                Color.clear.preference(key: TabFrames.self, value: [tab: proxy.frame(in: .named(space))])
            })
            .opacity(others ? 0.65 : 1)
            .scaleEffect(lifted ? 1.05 : 1)
            .shadow(color: .black.opacity(lifted ? 0.3 : 0), radius: 5, y: 2)
            .animation(.easeOut(duration: 0.12), value: drag.dragging)
            .offset(x: axis == .horizontal ? shift : 0, y: axis == .vertical ? shift : 0)
            // Соседи сдвигаются плавно, взятая вкладка следует за курсором без задержки.
            .animation(lifted ? nil : .easeOut(duration: 0.14), value: shift)
            .zIndex(lifted ? 1 : 0)
            .simultaneousGesture(
                DragGesture(minimumDistance: 4, coordinateSpace: .named(space))
                    .onChanged { value in
                        if drag.dragging == nil { drag.begin(tab, order: order, axis: axis, spacing: spacing) }
                        guard drag.dragging == tab else { return }
                        drag.move(translation: axis == .horizontal ? value.translation.width : value.translation.height)
                    }
                    .onEnded { _ in
                        guard drag.dragging == tab else { return }
                        // Порядок записывается без анимации: положение всех вкладок при этом не меняется скачком.
                        var transaction = Transaction()
                        transaction.disablesAnimations = true
                        withTransaction(transaction) {
                            if let move = drag.finish() { model.moveTab(move.tab, onto: move.onto) }
                        }
                    }
            )
    }
}

struct TabPlaceholder: View {
    let tab: IslandTab

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 16).fill(Palette.card)
            Text("\(tab.title): появится на следующих шагах")
                .foregroundStyle(.secondary)
        }
    }
}

// MARK: Страница «+»: вкладки и модули

private struct SnapshotModeKey: EnvironmentKey {
    static let defaultValue = false
}

extension EnvironmentValues {
    /// В режиме снимка прокрутки нет: ImageRenderer не рисует содержимое ScrollView.
    var snapshotMode: Bool {
        get { self[SnapshotModeKey.self] }
        set { self[SnapshotModeKey.self] = newValue }
    }
}

/// Вертикальная прокрутка. В режиме снимка прокрутки нет, иначе содержимое не рисуется.
struct VScroll<Content: View>: View {
    @Environment(\.snapshotMode) private var snapshotMode
    @ViewBuilder let content: Content

    var body: some View {
        if snapshotMode {
            content.frame(maxHeight: .infinity, alignment: .top)
        } else {
            ScrollView(showsIndicators: false) { content }
        }
    }
}

struct AddPage: View {
    let model: IslandModel
    @Environment(\.snapshotMode) private var snapshotMode
    @State private var reorder = ReorderDrag()

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            column(title: String(localized: "Вкладки"), caption: nil) {
                ForEach(model.tabOrder) { tab in
                    SwitchRow(
                        title: tab.title,
                        subtitle: tab == .agents ? String(localized: "всегда включена") : nil,
                        symbol: tab.symbol,
                        isOn: Binding(
                            get: { model.enabledTabs.contains(tab) },
                            set: { model.setTab(tab, enabled: $0) }
                        ),
                        locked: tab == .agents,
                        onMove: { model.moveTab(tab, by: $0) }
                    )
                    .reorderable(tab, model: model, axis: .vertical, space: "addList", spacing: 0,
                                 order: model.tabOrder, drag: reorder)
                }
            }
            .coordinateSpace(name: "addList")
            .onPreferenceChange(TabFrames.self) { reorder.frames = $0 }
            column(title: String(localized: "Модули и интеграции"), caption: String(localized: "По умолчанию выключены")) {
                ForEach(IslandModule.allCases) { module in
                    SwitchRow(
                        title: module.title,
                        subtitle: module.subtitle,
                        symbol: nil,
                        isOn: Binding(
                            get: { model.enabledModules.contains(module) },
                            set: { model.setModule(module, enabled: $0) }
                        ),
                        locked: false
                    )
                    if module == .trackpad, model.enabledModules.contains(.trackpad) { TrackpadModuleSettings() }
                }
            }
        }
    }

    private func column<Content: View>(title: String, caption: String?, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Text(title)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(Palette.muted)
                if let caption {
                    Text(caption).font(.system(size: 11)).foregroundStyle(Color(white: 0.4))
                }
            }
            let rows = VStack(spacing: 0) { content() }
            if snapshotMode {
                rows.frame(maxHeight: .infinity, alignment: .top)
            } else {
                ScrollView(showsIndicators: false) { rows }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}

struct SwitchRow: View {
    let title: String
    let subtitle: String?
    let symbol: String?
    @Binding var isOn: Bool
    let locked: Bool
    /// Стрелки порядка: -1 выше, +1 ниже. Без неё стрелок нет.
    var onMove: ((Int) -> Void)?

    var body: some View {
        HStack(spacing: 10) {
            if onMove != nil {
                Image(systemName: "line.3.horizontal")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(Palette.muted.opacity(0.7))
                    .frame(width: 12)
                    .hint(String(localized: "Потяните, чтобы переставить"))
            }
            if let symbol {
                Image(systemName: symbol)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(Palette.muted)
                    .frame(width: 18)
            }
            Text(title).font(.system(size: 13))
            if let subtitle {
                Text(subtitle).font(.system(size: 11)).foregroundStyle(Palette.muted)
            }
            Spacer(minLength: 8)
            if let onMove {
                HStack(spacing: 0) {
                    moveButton("arrow.up.to.line", label: String(localized: "В начало")) { onMove(-99) }
                    moveButton("chevron.up", label: String(localized: "Выше")) { onMove(-1) }
                    moveButton("chevron.down", label: String(localized: "Ниже")) { onMove(1) }
                    moveButton("arrow.down.to.line", label: String(localized: "В конец")) { onMove(99) }
                }
            }
            Toggle(title, isOn: $isOn)
                .toggleStyle(VisorSwitchStyle())
                .labelsHidden()
                .disabled(locked)
                .opacity(locked ? 0.45 : 1)
        }
        .padding(.horizontal, 12)
        .frame(height: 38)
        .contentShape(Rectangle())
        .onTapGesture { if !locked { isOn.toggle() } }
        .listRow()
    }

    private func moveButton(_ symbol: String, label: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 10, weight: .bold))
                .foregroundStyle(Palette.muted)
                .frame(width: 26, height: 26)
                .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .hint(label)
        .accessibilityLabel(label)
    }
}

struct VisorSwitchStyle: ToggleStyle {
    func makeBody(configuration: Configuration) -> some View {
        Button {
            configuration.isOn.toggle()
        } label: {
            Capsule()
                .fill(configuration.isOn ? Palette.good : Color.white.opacity(0.16))
                .frame(width: 34, height: 20)
                .overlay(alignment: configuration.isOn ? .trailing : .leading) {
                    Circle()
                        .fill(configuration.isOn ? Color.black.opacity(0.85) : Palette.text)
                        .frame(width: 16, height: 16)
                        .padding(2)
                }
                .animation(.easeOut(duration: 0.15), value: configuration.isOn)
        }
        .buttonStyle(.plain)
        .accessibilityRepresentation { Toggle(isOn: configuration.$isOn) { configuration.label } }
    }
}


extension View {
    /// Строка списка без рамки: волосяная линия снизу и лёгкая подсветка при наведении. Выделенная (закреплённая) подсвечена всегда.
    func listRow(emphasized: Bool = false) -> some View { modifier(ListRowStyle(emphasized: emphasized)) }

    /// Блок страницы без коробки: отделён тонкой линией сверху.
    func flatSection() -> some View {
        overlay(alignment: .top) { Rectangle().fill(Palette.hairline).frame(height: 1) }
    }
}

struct ListRowStyle: ViewModifier {
    let emphasized: Bool
    @State private var hovering = false

    func body(content: Content) -> some View {
        content
            .background(emphasized ? Palette.selected : (hovering ? Palette.hover : Color.white.opacity(0.07)),
                        in: RoundedRectangle(cornerRadius: 14))
            .onHover { hovering = $0 }
            .padding(.vertical, 2)
    }
}

/// Фон раскрытого острова: размытое стекло с затемнением. Полоса у выреза остаётся чёрной и плавно переходит в стекло,
/// поэтому остров продолжает вырез, а не лежит на нём отдельной плиткой.
struct GlassBackground: View {
    let rowHeight: CGFloat
    /// Остров не на вырезе: скруглён со всех сторон, чёрной полосы выреза сверху нет.
    var floating = false
    @Environment(\.snapshotMode) private var snapshotMode

    var body: some View {
        let shape = UnevenRoundedRectangle(topLeadingRadius: floating ? 26 : 0, bottomLeadingRadius: 26,
                                           bottomTrailingRadius: 26, topTrailingRadius: floating ? 26 : 0)
        ZStack(alignment: .top) {
            if snapshotMode {
                // ImageRenderer не умеет размытие окна: в снимках стекло заменено ровным тёмным тоном.
                shape.fill(Color(red: 0.13, green: 0.15, blue: 0.20))
            } else {
                VisualEffectView(material: .hudWindow).clipShape(shape)
                shape.fill(Color.black.opacity(0.30))
            }
            if !floating {
                LinearGradient(colors: [.black, .black, .black.opacity(0)], startPoint: .top, endPoint: .bottom)
                    .frame(height: rowHeight + 26)
                    .clipShape(shape)
            }
            shape.strokeBorder(
                LinearGradient(colors: [Color.white.opacity(0.0), Color.white.opacity(0.22), Color.white.opacity(0.08)],
                               startPoint: .top, endPoint: .bottom), lineWidth: 1)
        }
    }
}

/// Размытие того, что лежит за окном (рабочий стол), как у системных панелей.
struct VisualEffectView: NSViewRepresentable {
    let material: NSVisualEffectView.Material

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = .behindWindow
        view.state = .active
        view.appearance = NSAppearance(named: .darkAqua)
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {
        view.material = material
    }
}
