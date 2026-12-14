import SwiftUI

/// Вкладка «Время»: Pomodoro, таймер, секундомер и мировые часы.
/// Переключатель всегда на одном месте по центру, а содержимое каждой подвкладки стоит в одной и той же сцене
/// (центр, одинаковая ширина), поэтому при переключении ничего не прыгает.
struct TimePage: View {
    let model: IslandModel
    var store: TimeStore = .shared

    /// Ширина сцены: одна для всех подвкладок.
    static let stageWidth: CGFloat = 640

    var body: some View {
        VStack(spacing: 14) {
            HStack(spacing: 2) {
                ForEach(TimeSub.allCases) { sub in
                    Button { store.sub = sub } label: {
                        Text(sub.title)
                            .font(.system(size: 12.5, weight: store.sub == sub ? .semibold : .regular))
                            .foregroundStyle(store.sub == sub ? Palette.text : Palette.muted)
                            .padding(.horizontal, 14)
                            .frame(height: 28)
                            .background(store.sub == sub ? Palette.selected : .clear, in: Capsule())
                            .contentShape(Capsule())
                    }
                    .buttonStyle(.plain)
                }
            }
            .frame(maxWidth: .infinity)
            Group {
                switch store.sub {
                case .pomodoro: CountdownPanel(store: store, kind: .pomodoro)
                case .timer: CountdownPanel(store: store, kind: .timer)
                case .stopwatch: StopwatchPanel(store: store)
                case .clocks: ClocksPanel(store: store)
                }
            }
            .frame(maxWidth: Self.stageWidth)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }
}

// MARK: Обратный отсчёт

/// Pomodoro и таймер. Круг всегда сверху по центру и не двигается, всё остальное под ним и тоже по центру.
/// Пока не запущен: в круге выбор времени до секунды, под ним заготовки и «Старт».
/// Запущен: в круге остаток, под ним какой таймер и на сколько, ниже кнопки.
/// Идёт — «Стоп» и «Круг», на паузе — «Выключить» и «Продолжить». Время вышло — круг мигает красным,
/// остров раскрывается сам, главная кнопка крупная «Выключить», рядом «Повторить».
struct CountdownPanel: View {
    enum Kind {
        case pomodoro, timer

        var presets: [(title: String, minutes: Int)] {
            switch self {
            case .pomodoro: [(String(localized: "Фокус 25"), 25), (String(localized: "Перерыв 5"), 5), (String(localized: "Урок 40"), 40), (String(localized: "Длинный 15"), 15)]
            case .timer: [(String(localized: "1 мин"), 1), (String(localized: "5 мин"), 5), (String(localized: "10 мин"), 10), (String(localized: "30 мин"), 30)]
            }
        }

        var sub: TimeSub { self == .pomodoro ? .pomodoro : .timer }
    }

    let store: TimeStore
    let kind: Kind
    /// Выбранное время в секундах.
    @State private var seconds: Int
    @State private var label: String
    @Namespace private var ring
    /// Один размер круга в выборе и на ходу: при старте круг остаётся на месте.
    static let ringSize: CGFloat = 150

    init(store: TimeStore, kind: Kind) {
        self.store = store
        self.kind = kind
        _seconds = State(initialValue: kind.presets[0].minutes * 60)
        _label = State(initialValue: kind == .pomodoro ? String(localized: "Фокус") : String(localized: "Таймер"))
    }

    var body: some View {
        let active = store.countdown != nil
        Group {
            if let countdown = store.countdown {
                running(countdown)
            } else {
                setup
            }
        }
        .animation(.spring(duration: 0.45, bounce: 0.12), value: active)
    }

    // MARK: Выбор времени

    private var setup: some View {
        VStack(spacing: 12) {
            TimeDial(seconds: $seconds, size: Self.ringSize) { label = customLabel }
                .matchedGeometryEffect(id: "ring", in: ring)
            HStack(spacing: 6) {
                ForEach(kind.presets, id: \.title) { preset in
                    let chosen = seconds == preset.minutes * 60
                    Button { choose(preset.title, preset.minutes * 60) } label: {
                        Text(preset.title)
                            .font(.system(size: 12))
                            .foregroundStyle(chosen ? Palette.text : Palette.muted)
                            .padding(.horizontal, 14)
                            .frame(height: 30)
                            .background(Capsule().fill(chosen ? Color.white.opacity(0.16) : Palette.card))
                            .overlay(Capsule().stroke(Palette.cardBorder))
                            .contentShape(Capsule())
                    }
                    .buttonStyle(.plain)
                }
                Button("Старт") { store.start(seconds: TimeInterval(seconds), label: label, kind: kind.sub) }
                    .buttonStyle(VisorButtonStyle(kind: .primary))
                    .hint(String(localized: "Старт"), String(localized: "Пробел без выбора запускает 25 минут фокуса или 5 минут таймера."), keys: [String(localized: "Пробел")])
                    .padding(.leading, 6)
            }
            Text("Тяните цифры, крутите колёсиком или нажмите и наберите: 1-3-0 — это 1:30.")
                .font(.system(size: 11.5)).foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
    }

    private var customLabel: String { kind == .pomodoro ? String(localized: "Свой") : String(localized: "Таймер") }

    private func choose(_ title: String, _ value: Int) {
        seconds = value
        // У таймера название одно, у помидора — первое слово заготовки («Фокус», «Перерыв»).
        label = kind == .pomodoro ? (title.split(separator: " ").first.map(String.init) ?? title) : String(localized: "Таймер")
    }

    // MARK: Таймер запущен

    private func running(_ countdown: Countdown) -> some View {
        let finished = countdown.finishedAt != nil
        return TimelineView(.periodic(from: .now, by: finished ? 0.5 : 1)) { context in
            let left = store.remaining(at: context.date)
            // Время вышло: круг мигает раз в полсекунды.
            let blink = finished && Int(context.date.timeIntervalSinceReferenceDate / 0.5) % 2 == 1
            VStack(spacing: 10) {
                RingGauge(remaining: left, total: countdown.total, warn: TimerPill.warns(left: left, total: countdown.total, finished: finished),
                          alarm: finished, dimmed: blink, size: Self.ringSize, lap: lapText(countdown))
                    .matchedGeometryEffect(id: "ring", in: ring)
                HStack(spacing: 6) {
                    Text(countdown.label).font(.system(size: 15, weight: .semibold))
                    Text("·").foregroundStyle(Palette.muted)
                    Text(TimeFormat.short(countdown.total)).font(.system(size: 15, design: .rounded).monospacedDigit()).foregroundStyle(Palette.muted)
                    if finished {
                        Text("время вышло").font(.system(size: 13, weight: .medium)).foregroundStyle(AgentState.error.color).padding(.leading, 4)
                    } else if store.isPaused {
                        Text("пауза").font(.system(size: 13)).foregroundStyle(Palette.muted).padding(.leading, 4)
                    }
                }
                HStack(spacing: 10) { controls(finished: finished) }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        }
    }

    /// Последний круг под временем в круге: «круг 2 · 0:42».
    private func lapText(_ countdown: Countdown) -> String? {
        guard let laps = countdown.laps, let last = laps.last else { return nil }
        return String(localized: "круг \(laps.count) · \(TimeFormat.short(last))")
    }

    @ViewBuilder
    private func controls(finished: Bool) -> some View {
        if finished {
            Button(String(localized: "Выключить")) { store.reset() }
                .buttonStyle(VisorButtonStyle(kind: .primary, large: true))
                .hint(String(localized: "Выключить"), String(localized: "Остановить сигнал и убрать таймер."), keys: [String(localized: "Пробел")])
            Button("Повторить") { store.again() }
                .buttonStyle(VisorButtonStyle(large: true))
                .hint(String(localized: "Повторить"), String(localized: "Запустить этот таймер заново."))
        } else if store.isPaused {
            Button(String(localized: "Выключить")) { store.reset() }
                .buttonStyle(VisorButtonStyle())
                .hint(String(localized: "Выключить"), String(localized: "Остановить и убрать таймер."), keys: ["R"])
            Button("Продолжить") { store.resume() }
                .buttonStyle(VisorButtonStyle(kind: .primary))
                .hint(String(localized: "Продолжить"), nil, keys: [String(localized: "Пробел")])
        } else {
            Button("Стоп") { store.pause() }
                .buttonStyle(VisorButtonStyle(kind: .primary))
                .hint(String(localized: "Стоп"), String(localized: "Остановить: потом можно продолжить или выключить."), keys: [String(localized: "Пробел")])
            Button("Круг") { store.lap() }
                .buttonStyle(VisorButtonStyle())
                .hint(String(localized: "Круг"), String(localized: "Запомнить, сколько прошло с прошлого круга. Таймер идёт дальше."), keys: ["L"])
        }
    }
}

/// Круг выбора времени: внутри два барабана, минуты и секунды. Тянуть цифры вверх-вниз, крутить колёсиком или тачпадом,
/// нажать на минуты или секунды и набрать число, нажать на круг мимо цифр и набрать время целиком (1-3-0 — это 1:30).
/// Всё работает сразу, ничего не переключается.
struct TimeDial: View {
    @Binding var seconds: Int
    /// Поперечник круга; цифры и барабаны меняются вместе с ним.
    var size: CGFloat = 196
    /// Время поменяли руками (а не заготовкой): название становится «Свой».
    var onEdit: () -> Void = {}
    @State private var input = DialInput()
    private var scale: CGFloat { size / 196 }
    @FocusState private var focused: Bool

    private func set(_ value: Int) {
        let value = min(DialInput.max, max(0, value))
        guard value != seconds else { return }
        seconds = value
        onEdit()
    }

    private func begin(_ field: DialInput.Field) {
        input.begin(field)
        focused = true
    }

    var body: some View {
        let fraction = Double(seconds % 3600) / 3600
        ZStack {
            Circle().stroke(Color.white.opacity(0.16), lineWidth: 9).padding(4.5)
            Circle()
                .trim(from: 0, to: fraction)
                .stroke(Palette.accent, style: StrokeStyle(lineWidth: 9, lineCap: .round))
                .rotationEffect(.degrees(-90))
                .padding(4.5)
                .opacity(fraction > 0.001 ? 1 : 0)
            if input.mode == .whole {
                Circle().stroke(AgentState.waiting.color, lineWidth: 2).padding(-7)
            }
            HStack(spacing: 2) {
                TimeDrum(value: seconds / 60, count: 100, highlighted: input.mode == .minutes, scale: scale,
                         step: { set(DialInput.roll(seconds, minutes: true, by: $0)) }, tap: { begin(.minutes) })
                Text(":").font(.system(size: 34 * scale, weight: .semibold, design: .rounded)).opacity(0.55).padding(.bottom, 4 * scale)
                TimeDrum(value: seconds % 60, count: 60, highlighted: input.mode == .seconds, scale: scale,
                         step: { set(DialInput.roll(seconds, minutes: false, by: $0)) }, tap: { begin(.seconds) })
            }
        }
        .frame(width: size, height: size)
        .contentShape(Circle())
        // Нажатие на круг мимо цифр: набирать время целиком.
        .onTapGesture { begin(.whole) }
        .focusable()
        .focused($focused)
        .focusEffectDisabled()
        .onChange(of: focused) { _, now in if !now { input.end() } }
        .onKeyPress(phases: .down) { press in key(press) }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(String(localized: "Время таймера"))
        .accessibilityValue(TimeFormat.short(TimeInterval(seconds)))
        .accessibilityAdjustableAction { direction in
            set(DialInput.roll(seconds, minutes: false, by: direction == .increment ? 1 : -1))
        }
    }

    private func key(_ press: KeyPress) -> KeyPress.Result {
        guard let mode = input.mode else { return .ignored }
        if let digit = press.characters.first, digit.isASCII, digit.isNumber, press.modifiers.isEmpty {
            var next = input
            let value = next.type(digit, seconds: seconds)
            input = next
            set(value)
            return .handled
        }
        switch press.key {
        case .upArrow, .downArrow:
            set(DialInput.roll(seconds, minutes: mode == .minutes, by: press.key == .upArrow ? 1 : -1))
        case .rightArrow:
            input.switchTo(.seconds)
        case .leftArrow:
            input.switchTo(.minutes)
        case .tab:
            input.switchTo(press.modifiers.contains(.shift) ? .minutes : .seconds)
        case .delete:
            var next = input
            let value = next.back(seconds: seconds)
            input = next
            set(value)
        case .return, .escape:
            input.end()
            focused = false
        default:
            return .ignored
        }
        return .handled
    }
}

/// Барабан: пять строк, звучащая посередине. Тянется за мышью, крутится колёсиком и тачпадом, нажатие — ввод цифр.
private struct TimeDrum: View {
    let value: Int
    let count: Int
    let highlighted: Bool
    var scale: CGFloat = 1
    let step: (Int) -> Void
    let tap: () -> Void
    @State private var offset: CGFloat = 0
    @State private var lastY: CGFloat = 0
    @State private var moved = false
    @Environment(\.snapshotMode) private var snapshotMode

    private var row: CGFloat { 40 * scale }

    var body: some View {
        VStack(spacing: 0) {
            ForEach(-2...2, id: \.self) { i in
                Text(String(format: "%02d", (value + i + count) % count))
                    .font(.system(size: (i == 0 ? 44 : 24) * scale, weight: .semibold, design: .rounded).monospacedDigit())
                    .foregroundStyle(i == 0 ? Palette.text : Palette.muted)
                    .contentTransition(.numericText(value: Double(value)))
                    .frame(height: row)
            }
        }
        .animation(.snappy(duration: 0.18), value: value)
        .offset(y: offset)
        .frame(width: 72 * scale, height: row * 3)
        .clipped()
        .mask(LinearGradient(stops: [.init(color: .clear, location: 0), .init(color: .black, location: 0.32),
                                     .init(color: .black, location: 0.68), .init(color: .clear, location: 1)],
                             startPoint: .top, endPoint: .bottom))
        .background(RoundedRectangle(cornerRadius: 14 * scale, style: .continuous).fill(highlighted ? AgentState.waiting.color.opacity(0.2) : .clear))
        .contentShape(Rectangle())
        // Колёсико ловит невидимый вид AppKit; в снимках его нет (ImageRenderer такие виды не рисует).
        .background { if !snapshotMode { ScrollWheel { delta in step(delta) } } }
        .gesture(DragGesture(minimumDistance: 0)
            .onChanged { g in
                if !moved, abs(g.translation.height) < 4 { return }
                moved = true
                offset += (g.translation.height - lastY) * 1.5
                lastY = g.translation.height
                while offset >= row { offset -= row; step(-1) }
                while offset <= -row { offset += row; step(1) }
            }
            .onEnded { _ in
                if !moved { tap() }
                withAnimation(.easeOut(duration: 0.18)) { offset = 0 }
                moved = false
                lastY = 0
            })
    }
}

/// Колёсико мыши и тачпад над видом: шаг ±1 на каждую щёлку колеса или на 28 точек тачпада.
private struct ScrollWheel: NSViewRepresentable {
    let onStep: (Int) -> Void

    func makeNSView(context: Context) -> CatcherView { CatcherView() }

    func updateNSView(_ view: CatcherView, context: Context) { view.onStep = onStep }

    final class CatcherView: NSView {
        var onStep: ((Int) -> Void)?
        private var monitor: Any?
        private var acc: CGFloat = 0

        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            if let monitor { NSEvent.removeMonitor(monitor) }
            monitor = nil
            guard window != nil else { return }
            monitor = NSEvent.addLocalMonitorForEvents(matching: .scrollWheel) { [weak self] event in
                guard let self, event.window === self.window, self.bounds.contains(self.convert(event.locationInWindow, from: nil)) else { return event }
                if event.hasPreciseScrollingDeltas {
                    self.acc += event.scrollingDeltaY
                    while abs(self.acc) >= 28 { let s: CGFloat = self.acc > 0 ? 1 : -1; self.acc -= s * 28; self.onStep?(s > 0 ? -1 : 1) }
                } else if event.scrollingDeltaY != 0 {
                    self.onStep?(event.scrollingDeltaY > 0 ? -1 : 1)
                }
                return nil
            }
        }

        override func hitTest(_ point: NSPoint) -> NSView? { nil }
    }
}

/// Круг таймера: дуга остатка и время в центре. В последние 5 минут дуга оранжевая, когда время вышло — красный
/// круг мигает. Под временем последний круг, если его отметили.
struct RingGauge: View {
    let remaining: TimeInterval
    let total: TimeInterval
    var warn = false
    var alarm = false
    /// Время вышло, и сейчас «выключенная» половина мигания.
    var dimmed = false
    var size: CGFloat = 176
    var lap: String?

    var body: some View {
        let fraction = total > 0 ? min(1, max(0, remaining / total)) : 0
        let red = AgentState.error.color
        ZStack {
            // Обводка ложится половиной толщины наружу, поэтому круг сдвинут внутрь на половину толщины.
            Circle().stroke(alarm ? red : Color.white.opacity(0.16), lineWidth: 9).padding(4.5)
            Circle()
                .trim(from: 0, to: fraction)
                .stroke(warn ? AgentState.waiting.color : Palette.accent, style: StrokeStyle(lineWidth: 9, lineCap: .round))
                .rotationEffect(.degrees(-90))
                .padding(4.5)
            VStack(spacing: 2) {
                Text(TimeFormat.clock(remaining))
                    .font(.system(size: size * 0.18, weight: .medium, design: .rounded).monospacedDigit())
                    .foregroundStyle(alarm ? red : Palette.text)
                if let lap {
                    Text(lap).font(.system(size: 11, design: .rounded).monospacedDigit()).foregroundStyle(Palette.muted)
                }
            }
        }
        .opacity(dimmed ? 0.3 : 1)
        .animation(.easeInOut(duration: 0.2), value: dimmed)
        .frame(width: size, height: size)
    }
}

// MARK: Секундомер

struct StopwatchPanel: View {
    let store: TimeStore

    var body: some View {
        HStack(alignment: .center, spacing: 40) {
            VStack(spacing: 16) {
                TimelineView(.animation(minimumInterval: 0.1, paused: !store.swRunning)) { context in
                    Text(TimeFormat.stopwatch(store.swElapsed(at: context.date)))
                        .font(.system(size: 52, weight: .medium, design: .rounded).monospacedDigit())
                }
                HStack(spacing: 8) {
                    Button(store.swRunning ? String(localized: "Стоп") : String(localized: "Старт")) { store.swToggle() }
                        .buttonStyle(VisorButtonStyle(kind: .primary))
                        .hint(store.swRunning ? String(localized: "Стоп") : String(localized: "Старт"), nil, keys: [String(localized: "Пробел")])
                    Button("Круг") { store.swLap() }.buttonStyle(VisorButtonStyle()).disabled(!store.swRunning)
                        .hint(String(localized: "Круг"), String(localized: "Запомнить время круга, секундомер идёт дальше."), keys: ["L"])
                    Button("Сброс") { store.swReset() }.buttonStyle(VisorButtonStyle())
                        .hint(String(localized: "Сброс"), String(localized: "Обнулить время и круги."), keys: ["R"])
                }
            }
            .frame(maxWidth: .infinity)
            laps
                .frame(width: 252, height: 176)
        }
    }

    @ViewBuilder
    private var laps: some View {
        if store.laps.isEmpty {
            Text("Кругов пока нет")
                .font(.system(size: 12.5))
                .foregroundStyle(Palette.muted)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(RoundedRectangle(cornerRadius: 14).fill(Palette.card.opacity(0.6)))
        } else {
            VScroll {
                VStack(spacing: 6) {
                    ForEach(Array(store.laps.enumerated()), id: \.offset) { index, lap in
                        HStack {
                            Text("Круг \(store.laps.count - index)").font(.system(size: 12)).foregroundStyle(Palette.muted)
                            Spacer()
                            Text(TimeFormat.stopwatch(lap)).font(.system(size: 12.5, design: .rounded).monospacedDigit())
                        }
                        .padding(.horizontal, 12)
                        .frame(height: 32)
                        .background(RoundedRectangle(cornerRadius: 10).fill(Palette.card))
                    }
                }
            }
        }
    }
}

// MARK: Мировые часы

/// Левая колонка: ваше время и дата крупно. Справа плитки городов по две в ряд.
/// В плитке время города, разница с вашим, и полоса из 24 клеток по вашим часам: синий рабочее время там (9–18),
/// тёмный ночь, рамка это сейчас.
struct ClocksPanel: View {
    let store: TimeStore

    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            LocalClockCard()
                .frame(width: 210)
            VStack(alignment: .leading, spacing: 8) {
                VScroll {
                    LazyVGrid(columns: [GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8)], spacing: 8) {
                        ForEach(store.zones.filter { $0 != TimeZone.current.identifier }, id: \.self) { zone in ZoneTile(zone: zone, store: store) }
                        addTile
                    }
                }
                Text("Синий: рабочее время в городе, тёмный: ночь, рамка: сейчас")
                    .font(.system(size: 11)).foregroundStyle(Palette.muted)
            }
        }
        .frame(height: 216)
    }

    private var addTile: some View {
        Menu {
            ForEach(TimeStore.catalog.filter { !store.zones.contains($0.id) }) { info in
                Button(info.name) { store.addZone(info.id) }
            }
        } label: {
            HStack(spacing: 6) {
                Image(systemName: "plus").font(.system(size: 11, weight: .semibold))
                Text("Город").font(.system(size: 12.5))
            }
            .foregroundStyle(Palette.muted)
            .frame(maxWidth: .infinity)
            .frame(height: 92)
            .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(Palette.cardBorder, style: StrokeStyle(lineWidth: 1, dash: [4, 4])))
            .contentShape(RoundedRectangle(cornerRadius: 14))
        }
        .hint(String(localized: "Добавить город"), String(localized: "Часы и разница во времени с вами."))
        .menuStyle(.borderlessButton)
        .menuIndicator(.hidden)
    }
}

/// Ваше время: крупные часы, секунды рядом и дата.
struct LocalClockCard: View {
    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            let now = context.date
            VStack(alignment: .leading, spacing: 4) {
                Text(ZoneClock.city(of: TimeZone.current))
                    .font(.system(size: 13, weight: .medium)).foregroundStyle(Palette.muted)
                HStack(alignment: .firstTextBaseline, spacing: 4) {
                    Text(ZoneClock.time(zone: .current, at: now))
                        .font(.system(size: 54, weight: .medium, design: .rounded).monospacedDigit())
                    Text(ZoneClock.seconds(at: now))
                        .font(.system(size: 18, design: .rounded).monospacedDigit()).foregroundStyle(Palette.muted)
                }
                Text(ZoneClock.dateText(now))
                    .font(.system(size: 13)).foregroundStyle(Palette.muted)
                Spacer(minLength: 0)
                DayBar(date: now)
            }
            .padding(16)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(RoundedRectangle(cornerRadius: 18).fill(Palette.card))
            .overlay(RoundedRectangle(cornerRadius: 18).stroke(Palette.cardBorder))
        }
    }
}

/// Сколько дня прошло: тонкая полоса от полуночи до полуночи.
struct DayBar: View {
    let date: Date

    var body: some View {
        let cal = Calendar.current
        let minutes = cal.component(.hour, from: date) * 60 + cal.component(.minute, from: date)
        VStack(alignment: .leading, spacing: 5) {
            GeometryReader { geometry in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.white.opacity(0.14))
                    Capsule().fill(Color.white.opacity(0.7)).frame(width: max(4, geometry.size.width * CGFloat(minutes) / 1440))
                }
            }
            .frame(height: 4)
            Text("День прошёл на \(Int((Double(minutes) / 14.4).rounded())) %")
                .font(.system(size: 11)).foregroundStyle(Palette.muted)
        }
    }
}

struct ZoneTile: View {
    let zone: String
    let store: TimeStore

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            let now = context.date
            let tz = TimeZone(identifier: zone) ?? .current
            let minutesShift = (tz.secondsFromGMT(for: now) - TimeZone.current.secondsFromGMT(for: now)) / 60
            let shift = Int((Double(minutesShift) / 60).rounded())
            let localHour = Calendar.current.component(.hour, from: now)
            let hereHour = ((localHour + shift) % 24 + 24) % 24
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 6) {
                    Image(systemName: (7..<19).contains(hereHour) ? "sun.max.fill" : "moon.stars.fill")
                        .font(.system(size: 11)).foregroundStyle(Palette.muted)
                    Text(TimeStore.name(of: zone)).font(.system(size: 13, weight: .medium)).lineLimit(1)
                    Spacer(minLength: 4)
                    Button { store.removeZone(zone) } label: {
                        Image(systemName: "xmark")
                            .font(.system(size: 9, weight: .bold))
                            .foregroundStyle(Palette.muted)
                            .frame(width: 22, height: 22)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .hint(String(localized: "Убрать \(TimeStore.name(of: zone))"))
                    .accessibilityLabel("Убрать \(TimeStore.name(of: zone))")
                }
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Text(ZoneClock.time(zone: tz, at: now))
                        .font(.system(size: 28, weight: .medium, design: .rounded).monospacedDigit())
                    Text([dayNote(now: now, tz: tz), ZoneClock.offsetText(minutes: minutesShift)].compactMap { $0 }.joined(separator: " · "))
                        .font(.system(size: 11)).foregroundStyle(Palette.muted).lineLimit(1)
                }
                HStack(spacing: 1) {
                    ForEach(0..<24, id: \.self) { hour in
                        let there = ((hour + shift) % 24 + 24) % 24
                        RoundedRectangle(cornerRadius: 1.5)
                            .fill(color(forHour: there))
                            .frame(height: 8)
                            .overlay(RoundedRectangle(cornerRadius: 1.5).stroke(hour == localHour ? Color.white : .clear, lineWidth: 1))
                    }
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 10)
            .frame(height: 92)
            .background(RoundedRectangle(cornerRadius: 14).fill(Palette.card))
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(Palette.cardBorder))
        }
    }

    private func color(forHour hour: Int) -> Color {
        if (9..<18).contains(hour) { return Color(red: 0.23, green: 0.29, blue: 0.54) }
        if hour >= 22 || hour < 7 { return Color(white: 0.03) }
        return Color.white.opacity(0.16)
    }

    /// «завтра» или «вчера», если в городе уже другая дата.
    private func dayNote(now: Date, tz: TimeZone) -> String? {
        var there = Calendar.current
        there.timeZone = tz
        let days = there.ordinality(of: .day, in: .era, for: now) ?? 0
        let here = Calendar.current.ordinality(of: .day, in: .era, for: now) ?? 0
        if days > here { return String(localized: "завтра") }
        if days < here { return String(localized: "вчера") }
        return nil
    }
}

@MainActor
enum ZoneClock {
    private static var formatters: [String: DateFormatter] = [:]

    static func time(zone: TimeZone, at date: Date) -> String {
        let formatter = formatters[zone.identifier] ?? {
            let f = DateFormatter()
            f.dateFormat = "HH:mm"
            f.timeZone = zone
            formatters[zone.identifier] = f
            return f
        }()
        return formatter.string(from: date)
    }

    static func seconds(at date: Date) -> String {
        String(format: "%02d", Calendar.current.component(.second, from: date))
    }

    static func dateText(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.setLocalizedDateFormatFromTemplate("EEEEdMMMM")
        return formatter.string(from: date).capitalizedFirst
    }

    /// «Алматы» из идентификатора пояса: последняя часть без подчёркиваний.
    static func city(of zone: TimeZone) -> String {
        TimeStore.name(of: zone.identifier)
    }

    /// Разница с вашим временем: «то же время», «+5 ч», «−3 ч 30 м».
    nonisolated static func offsetText(minutes: Int) -> String {
        if minutes == 0 { return String(localized: "как у вас") }
        let sign = minutes > 0 ? "+" : "−"
        let value = abs(minutes)
        let hours = value / 60, rest = value % 60
        return rest == 0 ? String(localized: "\(sign)\(hours) ч") : String(localized: "\(sign)\(hours) ч \(rest) м")
    }
}

private extension String {
    var capitalizedFirst: String { prefix(1).uppercased() + dropFirst() }
}

// MARK: Таймер в правой таблетке острова

struct TimerCapsule: View {
    var store: TimeStore = .shared

    var body: some View {
        if let countdown = store.countdown {
            // Время вышло: таблетка мигает красным раз в полсекунды, пока таймер не выключат.
            TimelineView(.periodic(from: .now, by: store.isFinished ? 0.5 : 1)) { context in
                TimerPill(left: store.remaining(at: context.date), total: countdown.total,
                          paused: store.isPaused, finished: store.isFinished,
                          dimmed: store.isFinished && Int(context.date.timeIntervalSinceReferenceDate / 0.5) % 2 == 1)
            }
        }
    }
}

/// Вид таблетки таймера. Главное в ней — сколько осталось, крупными цифрами. Шкалой служит сама таблетка:
/// светлая часть — оставшееся время, она тает справа налево. Отдельного кольца с цифрой внутри больше нет:
/// оно повторяло минуты мелким нечитаемым шрифтом. В последние 5 минут шкала и цифры оранжевые, на паузе приглушены.
struct TimerPill: View {
    let left: TimeInterval
    let total: TimeInterval
    var paused = false
    var finished = false
    /// Время вышло, и сейчас «выключенная» половина мигания.
    var dimmed = false

    /// Доля оставшегося времени, 0…1.
    nonisolated static func fraction(left: TimeInterval, total: TimeInterval) -> Double {
        guard total > 0 else { return 0 }
        return min(1, max(0, left / total))
    }

    /// Янтарный хвост: последние 5% отсчёта, у таймеров от часа — последние 1,5%.
    static func warns(left: TimeInterval, total: TimeInterval, finished: Bool) -> Bool {
        !finished && left < TimeStore.warnBefore(total: total)
    }

    var body: some View {
        let warn = Self.warns(left: left, total: total, finished: finished)
        let red = AgentState.error.color
        let tint = finished ? red : (warn ? AgentState.waiting.color : Color.white)
        let fraction = finished ? 1 : Self.fraction(left: left, total: total)
        let text = finished ? String(localized: "готово") : TimeFormat.short(left)
        HStack(spacing: 5) {
            Image(systemName: paused ? "pause.fill" : "timer")
                .font(.system(size: paused ? 8.5 : 10, weight: .semibold))
                .frame(width: 11)
            Text(text)
                .font(.system(size: 12, design: .rounded).monospacedDigit())
                .fixedSize()
        }
        .foregroundStyle(paused ? Palette.muted : (warn || finished ? tint : Palette.text))
        .padding(.horizontal, 10)
        .frame(height: 24)
        .background {
            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Color.white.opacity(0.06)
                    // Шаг шкалы за секунду меньше пикселя: она не анимируется, чтобы не перерисовывать таблетку весь день.
                    tint.opacity(paused ? 0.08 : (finished ? (dimmed ? 0.08 : 0.32) : (warn ? 0.24 : 0.13)))
                        .frame(width: proxy.size.width * fraction)
                }
            }
            .clipShape(Capsule())
        }
        .overlay(Capsule().strokeBorder(warn || finished ? tint.opacity(dimmed ? 0.3 : 0.6) : Palette.cardBorder, lineWidth: 1))
        .animation(.easeOut(duration: 0.3), value: warn)
        .animation(.easeInOut(duration: 0.2), value: dimmed)
        .animation(.easeOut(duration: 0.2), value: paused)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(String(localized: "Таймер"))
        .accessibilityValue(paused ? String(localized: "\(text), пауза") : text)
    }
}
