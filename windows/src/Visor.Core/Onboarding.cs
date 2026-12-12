namespace Visor.Core;

/// <summary>Первый запуск новой установки, как Onboarding на Mac: один экран «Что тебе нужно?», включаются только
/// выбранные вкладки. У тех, у кого Visor уже стоит, экран не показывается и ничего не меняется.</summary>
public sealed class Onboarding
{
    public sealed record Card(string Id, string Title, string Detail, IslandTab[] Tabs, bool Locked = false);

    public static readonly Card[] Cards =
    [
        new("agents", "Агенты", "Что делают Claude Code и Codex", [IslandTab.Agents], true),
        new("music", "Музыка", "Плеер и текст песни", [IslandTab.Media]),
        new("time", "Время и планы", "Таймер, Pomodoro, дела и календарь", [IslandTab.Time, IslandTab.Plans]),
        new("tools", "Инструменты", "Калькулятор, единицы, валюты, перевод", [IslandTab.Tools]),
        new("shelf", "Полка", "Файлы и снимки экрана под рукой", [IslandTab.Shelf]),
        new("clipboard", "Буфер", "История копирований и сниппеты", [IslandTab.Clipboard]),
        new("dev", "Dev", "Нагрузка, порты, PR и деплои", [IslandTab.Dev]),
        new("chat", "Чат", "Вопрос модели по своему ключу", [IslandTab.Chat]),
    ];

    public const string PendingKey = "onboarding.pending";
    public const string DoneKey = "onboarding.done";
    public const string TabsKey = "island.enabledTabs";

    private readonly Defaults _d;

    public Onboarding(Defaults defaults) => _d = defaults;

    /// <summary>Экран ещё не пройден: раскрытый остров показывает его вместо вкладок.</summary>
    public bool Pending { get; private set; }

    public HashSet<string> Chosen { get; private set; } = ["agents"];

    /// <summary>Новая установка: у Visor ещё нет ни одной настройки (кроме выбора языка) и не было папки данных.</summary>
    public static bool IsFreshInstall(IEnumerable<string> savedKeys, bool supportExisted) =>
        savedKeys.All(L.OwnKeys.Contains) && !supportExisted;

    /// <summary>Экран показывается только новой установке и только пока вкладки ещё не выбирали.
    /// pendingFlag: экран уже показывали, но Visor закрыли, не выбрав.</summary>
    public static bool ShouldShow(bool tabsKeyExists, bool pendingFlag, bool done, bool fresh)
    {
        if (done || tabsKeyExists) return false;
        return pendingFlag || fresh;
    }

    /// <summary>Вкладки выбранных карточек. «Агенты» есть всегда.</summary>
    public static HashSet<IslandTab> TabsFor(IEnumerable<string> chosen)
    {
        var set = chosen.ToHashSet();
        return Cards.Where(c => set.Contains(c.Id)).SelectMany(c => c.Tabs).Append(IslandTab.Agents).ToHashSet();
    }

    /// <summary>Вызывается в начале запуска. fresh считается до того, как Visor создаст папку данных и запишет настройки.</summary>
    public void Detect(bool fresh)
    {
        Pending = ShouldShow(_d.Has(TabsKey), _d.Bool(PendingKey) ?? false, _d.Bool(DoneKey) ?? false, fresh);
        if (Pending) _d.Set(PendingKey, true);
    }

    public void Toggle(Card card)
    {
        if (card.Locked) return;
        if (!Chosen.Remove(card.Id)) Chosen.Add(card.Id);
    }

    public void ChooseAll() => Chosen = Cards.Select(c => c.Id).ToHashSet();

    /// <summary>Для снимков: показать экран, ничего не записывая.</summary>
    public void SnapshotPending(bool on) => Pending = on;

    /// <summary>«Готово»: включаются только выбранные вкладки, остальные остаются на странице «+».</summary>
    public void Finish(IslandPrefs prefs)
    {
        var wanted = TabsFor(Chosen);
        foreach (var tab in IslandTabs.All.Where(t => t != IslandTab.Agents)) prefs.SetTab(tab, wanted.Contains(tab));
        _d.Set(DoneKey, true);
        _d.Remove(PendingKey);
        Pending = false;
    }
}
