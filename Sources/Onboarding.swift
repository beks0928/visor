import SwiftUI

/// Первый запуск новой установки: один экран «Что тебе нужно?». Включаются только выбранные вкладки.
/// У тех, у кого Visor уже стоит, экран не показывается и ничего не меняется.
@MainActor @Observable
final class Onboarding {
    static let shared = Onboarding()

    struct Card: Identifiable, Equatable, Sendable {
        let id: String
        let title: String
        let detail: String
        let symbol: String
        let tabs: [IslandTab]
        /// «Агенты» есть всегда: без них остров остался бы без единой вкладки.
        var locked = false
    }

    nonisolated static let cards: [Card] = [
        Card(id: "agents", title: String(localized: "Агенты"), detail: String(localized: "Что делают Claude Code и Codex"),
             symbol: IslandTab.agents.symbol, tabs: [.agents], locked: true),
        Card(id: "music", title: String(localized: "Музыка"), detail: String(localized: "Плеер и текст песни"), symbol: IslandTab.media.symbol, tabs: [.media]),
        Card(id: "time", title: String(localized: "Время и планы"), detail: String(localized: "Таймер, Pomodoro, дела и календарь"), symbol: IslandTab.time.symbol, tabs: [.time, .plans]),
        Card(id: "tools", title: String(localized: "Инструменты"), detail: String(localized: "Калькулятор, единицы, валюты, перевод"), symbol: IslandTab.tools.symbol, tabs: [.tools]),
        Card(id: "shelf", title: String(localized: "Полка"), detail: String(localized: "Файлы и снимки экрана под рукой"), symbol: IslandTab.shelf.symbol, tabs: [.shelf]),
        Card(id: "clipboard", title: String(localized: "Буфер"), detail: String(localized: "История копирований и сниппеты"), symbol: IslandTab.clipboard.symbol, tabs: [.clipboard]),
        Card(id: "dev", title: "Dev", detail: String(localized: "Нагрузка, порты, PR и деплои"), symbol: IslandTab.dev.symbol, tabs: [.dev]),
        Card(id: "chat", title: String(localized: "Чат"), detail: String(localized: "Вопрос модели по своему ключу"), symbol: IslandTab.chat.symbol, tabs: [.chat]),
    ]

    enum Key {
        static let pending = "onboarding.pending"
        static let done = "onboarding.done"
        static let tabs = "island.enabledTabs"
    }

    /// Экран ещё не пройден: раскрытый остров показывает его вместо вкладок.
    private(set) var pending = false
    /// Выбранные карточки.
    private(set) var chosen: Set<String> = ["agents"]

    @ObservationIgnored private let defaults: UserDefaults

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
    }

    // MARK: Правила

    /// Новая установка: у Visor ещё нет ни одной настройки и нет папки данных.
    nonisolated static func isFreshInstall(domain: [String: Any]?, supportExists: Bool) -> Bool {
        // Ключи выбора языка пишутся в самом начале запуска: новую установку они не делают старой.
        (domain ?? [:]).keys.allSatisfy { AppLanguage.ownKeys.contains($0) } && !supportExists
    }

    /// Экран показывается только новой установке и только пока вкладки ещё не выбирали.
    /// `pendingFlag`: экран уже показывали, но Visor закрыли, не выбрав.
    nonisolated static func shouldShow(tabsKeyExists: Bool, pendingFlag: Bool, done: Bool, fresh: Bool) -> Bool {
        if done || tabsKeyExists { return false }
        return pendingFlag || fresh
    }

    /// Вкладки выбранных карточек. «Агенты» есть всегда.
    nonisolated static func tabs(for chosen: Set<String>) -> Set<IslandTab> {
        Set(cards.filter { chosen.contains($0.id) }.flatMap(\.tabs)).union([.agents])
    }

    // MARK: Ход

    /// Вызывается в самом начале запуска, до того как Visor запишет первую настройку или создаст папку данных.
    func detect(domain: [String: Any]?, supportExists: Bool) {
        pending = Self.shouldShow(tabsKeyExists: defaults.object(forKey: Key.tabs) != nil,
                                  pendingFlag: defaults.bool(forKey: Key.pending), done: defaults.bool(forKey: Key.done),
                                  fresh: Self.isFreshInstall(domain: domain, supportExists: supportExists))
        if pending { defaults.set(true, forKey: Key.pending) }
    }

    func toggle(_ card: Card) {
        guard !card.locked else { return }
        if chosen.contains(card.id) { chosen.remove(card.id) } else { chosen.insert(card.id) }
    }

    func chooseAll() {
        chosen = Set(Self.cards.map(\.id))
    }

    /// «Готово»: включаются только выбранные вкладки, остальные остаются на странице «+».
    func finish(model: IslandModel) {
        let wanted = Self.tabs(for: chosen)
        for tab in IslandTab.allCases where tab != .agents { model.setTab(tab, enabled: wanted.contains(tab)) }
        defaults.set(true, forKey: Key.done)
        defaults.removeObject(forKey: Key.pending)
        pending = false
        TabServices.sync(model: model)
    }
}

/// Службы вкладок, которым нужны разрешения macOS: снимки экрана с «Рабочего стола» (Полка), чтение буфера обмена (Буфер),
/// опрос плееров и вкладок браузера (Музыка).
/// У прежних установок всё стартует при запуске, как раньше. У новых, прошедших экран выбора, служба стартует вместе
/// со своей вкладкой, и macOS спрашивает разрешение тогда, когда вкладку включают, а не при первом запуске.
@MainActor
enum TabServices {
    nonisolated static let gated: Set<IslandTab> = [.shelf, .clipboard, .media]
    private static var started = Set<IslandTab>()

    /// Какие службы должны работать. `lazy`: установка прошла экран выбора (или ещё на нём).
    nonisolated static func wanted(lazy: Bool, pending: Bool, enabled: Set<IslandTab>) -> Set<IslandTab> {
        if !lazy { return gated }
        if pending { return [] }
        return enabled.intersection(gated)
    }

    static func sync(model: IslandModel) {
        // Самопроверка служб не запускает: они полезли бы в буфер обмена и к плеерам.
        guard !CommandLine.arguments.contains("--snapshot") else { return }
        let pending = Onboarding.shared.pending
        let lazy = pending || UserDefaults.standard.bool(forKey: Onboarding.Key.done)
        for tab in wanted(lazy: lazy, pending: pending, enabled: model.enabledTabs) where started.insert(tab).inserted {
            switch tab {
            case .shelf: ScreenshotWatcher.shared.start()
            case .clipboard: ClipboardStore.shared.start()
            case .media:
                PlayerController.shared.startBackgroundPolling()
                // Микрофон включился (диктовка, звонок): музыка стихает плавно, а не обрывается.
                MicWatch.shared.start()
                SiteWatcher.shared.start()
            default: break
            }
        }
    }
}

/// Экран первого запуска в раскрытом острове.
struct OnboardingPage: View {
    let model: IslandModel
    var onboarding: Onboarding = .shared

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text("Что тебе нужно?").font(.system(size: 20, weight: .semibold)).foregroundStyle(Palette.text)
                Text("Выбранное появится вкладками в острове. Остальное включается позже кнопкой «+».")
                    .font(.system(size: 12)).foregroundStyle(Palette.muted)
            }
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 10), count: 4), spacing: 10) {
                ForEach(Onboarding.cards) { card in
                    OnboardingCard(card: card, selected: onboarding.chosen.contains(card.id)) { onboarding.toggle(card) }
                }
            }
            HStack(spacing: 8) {
                Button("Выбрать всё") { onboarding.chooseAll() }.buttonStyle(VisorButtonStyle())
                    .hint(String(localized: "Выбрать всё"), String(localized: "Включить все вкладки сразу."))
                Spacer(minLength: 8)
                Button("Готово") { onboarding.finish(model: model) }.buttonStyle(VisorButtonStyle(kind: .primary))
                    .hint(String(localized: "Готово"), String(localized: "Включить выбранные вкладки."), keys: ["↵"])
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}

private struct OnboardingCard: View {
    let card: Onboarding.Card
    let selected: Bool
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 8) {
                    Image(systemName: card.symbol).font(.system(size: 15, weight: .medium))
                    Text(card.title).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                    Spacer(minLength: 4)
                    Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 15)).foregroundStyle(selected ? Palette.accent : Palette.muted)
                }
                .foregroundStyle(Palette.text)
                Text(card.locked ? String(localized: "\(card.detail). Есть всегда.") : card.detail)
                    .font(.system(size: 11)).foregroundStyle(Palette.muted)
                    .lineLimit(2).multilineTextAlignment(.leading)
                    .frame(maxWidth: .infinity, alignment: .leading)
                Spacer(minLength: 0)
            }
            .padding(12)
            .frame(maxWidth: .infinity, minHeight: 88, maxHeight: 88, alignment: .topLeading)
            .background(RoundedRectangle(cornerRadius: 14).fill(selected ? Palette.selected : (hovering ? Palette.hover : Palette.card)))
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(Palette.cardBorder))
            .contentShape(RoundedRectangle(cornerRadius: 14))
        }
        .buttonStyle(PressStyle())
        .onHover { hovering = $0 }
        .accessibilityLabel(card.title)
        .accessibilityValue(selected ? String(localized: "выбрано") : String(localized: "не выбрано"))
    }
}
