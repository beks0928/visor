using System.Globalization;

namespace Visor.Core;

/// <summary>Что видно у верхнего края экрана. У Windows-ноутбуков нет чёлки, поэтому вместо острова — глазик, таблетка или оба.</summary>
public enum IslandLook { Eye, Pill, Both }

public static class IslandLookText
{
    public static readonly IslandLook[] All = [IslandLook.Eye, IslandLook.Pill, IslandLook.Both];

    public static string Title(this IslandLook look) => look switch
    {
        IslandLook.Eye => "Только глазик",
        IslandLook.Pill => "Только таблетка",
        _ => "Глазик и таблетка",
    };

    public static bool ShowsEye(this IslandLook look) => look != IslandLook.Pill;
    public static bool ShowsPill(this IslandLook look) => look != IslandLook.Eye;
}

public enum IslandTab { Agents, Chat, Time, Plans, Clipboard, Tools, Shelf, Dev, Media }

public static class IslandTabs
{
    public static readonly IslandTab[] All = Enum.GetValues<IslandTab>();

    public static string Key(this IslandTab t) => t.ToString().ToLowerInvariant();

    public static string Title(this IslandTab t) => t switch
    {
        IslandTab.Agents => "Агенты",
        IslandTab.Chat => "Чат",
        IslandTab.Time => "Время",
        IslandTab.Plans => "Планы",
        IslandTab.Clipboard => "Буфер",
        IslandTab.Tools => "Инструменты",
        IslandTab.Shelf => "Полка",
        IslandTab.Dev => "Dev",
        _ => "Медиа",
    };

    /// <summary>Пояснение для подсказки над значком вкладки.</summary>
    public static string Detail(this IslandTab t) => t switch
    {
        IslandTab.Agents => "Что делают Claude Code, Codex и другие агенты, запросы разрешения и лимиты плана.",
        IslandTab.Chat => "Вопрос модели по вашему ключу: Claude, Gemini, OpenAI и другие.",
        IslandTab.Time => "Pomodoro, таймер, секундомер и мировые часы.",
        IslandTab.Plans => "Календарь и дела на сегодня и неделю.",
        IslandTab.Clipboard => "История копирования и сохранённые сниппеты.",
        IslandTab.Tools => "Калькулятор с курсами валют в одну строку и перевод.",
        IslandTab.Shelf => "Полка для файлов и снимков экрана: перетащите сюда, заберёте потом.",
        IslandTab.Dev => "Нагрузка компьютера, порты, GitHub и Vercel.",
        _ => "Что играет: управление, текст песни, телесуфлёр и заметки.",
    };

    /// <summary>Значок Segoe Fluent Icons.</summary>
    public static string Glyph(this IslandTab t) => t switch
    {
        IslandTab.Agents => "",
        IslandTab.Chat => "",
        IslandTab.Time => "",
        IslandTab.Plans => "",
        IslandTab.Clipboard => "",
        IslandTab.Tools => "",
        IslandTab.Shelf => "",
        IslandTab.Dev => "",
        _ => "",
    };
}

public enum SettingsTab { General, Look, Tabs, Keys, Sound, Agents, Calendars, Awake, Chat }

public static class SettingsTabs
{
    public static readonly SettingsTab[] All = Enum.GetValues<SettingsTab>();

    public static string Title(this SettingsTab t) => t switch
    {
        SettingsTab.General => "Основные",
        SettingsTab.Look => "Оформление",
        SettingsTab.Tabs => "Вкладки",
        SettingsTab.Keys => "Клавиши",
        SettingsTab.Sound => "Звук",
        SettingsTab.Agents => "Агенты",
        SettingsTab.Calendars => "Календари",
        SettingsTab.Awake => "Не засыпать",
        _ => "Чат",
    };
}

/// <summary>Виды таблеток для меню «что показывать».</summary>
public static class CapsuleKinds
{
    public static readonly (string Kind, string Title)[] Menu =
    [
        ("clock", "Часы"), ("timer", "Таймер"), ("stopwatch", "Секундомер"), ("meeting", "Ближайшая встреча"),
        ("agent", "Агент Claude"), ("music", "Музыка"), ("tasks", "Дела на сегодня"), ("battery", "Низкий заряд"), ("limits", "Лимиты агентов"),
    ];
}

public enum HotKeyChoice { AltSpace, AltShiftSpace, CtrlShiftSpace }

public static class HotKeys
{
    public static readonly HotKeyChoice[] All = Enum.GetValues<HotKeyChoice>();

    public static string Title(this HotKeyChoice h) => h switch
    {
        HotKeyChoice.AltSpace => "Alt + Пробел",
        HotKeyChoice.AltShiftSpace => "Alt + Shift + Пробел",
        _ => "Ctrl + Shift + Пробел",
    };
}

/// <summary>Основные настройки острова: вид, ротация таблетки, вкладки, клавиши.</summary>
public sealed class IslandPrefs
{
    public static readonly int[] AutoCloseOptions = [5, 8, 15, 30, 0];
    public static readonly int[] RotationOptions = [2, 3, 5, 10];

    private readonly Defaults _d;

    public IslandPrefs(Defaults defaults)
    {
        _d = defaults;
        Look = Enum.TryParse<IslandLook>(_d.String("prefs.look"), true, out var look) ? look : IslandLook.Both;
        SwapSides = _d.Bool("prefs.swapSides") ?? false;
        var close = _d.Int("prefs.autoClose");
        AutoCloseSeconds = close is { } c && AutoCloseOptions.Contains(c) ? c : 8;
        var rotation = _d.Int("prefs.rotation");
        RotationSeconds = rotation is { } r && RotationOptions.Contains(r) ? r : 3;
        CloseOnOutsideClick = _d.Bool("prefs.outsideClick") ?? true;
        KeyboardControl = _d.Bool("prefs.keyboard") ?? true;
        HiddenCapsules = (_d.Strings("prefs.hiddenCapsules") ?? []).ToHashSet();
        HotKey = Enum.TryParse<HotKeyChoice>(_d.String("prefs.hotKey"), true, out var h) ? h : HotKeyChoice.AltShiftSpace;
        WatchScreenshots = _d.Bool("shelf.screenshots") ?? false;

        var seen = new HashSet<IslandTab>();
        var saved = (_d.Strings("island.tabOrder") ?? []).Select(ParseTab).Where(t => t != null).Select(t => t!.Value).Where(seen.Add).ToList();
        // Новые вкладки, которых нет в сохранённом порядке, встают в конец.
        TabOrder = saved.Concat(IslandTabs.All.Where(t => !saved.Contains(t))).ToList();
        var savedTabs = _d.Strings("island.enabledTabs")?.Select(ParseTab).Where(t => t != null).Select(t => t!.Value);
        // «Агенты» остаются всегда, иначе остров может остаться без единой вкладки.
        EnabledTabs = (savedTabs ?? IslandTabs.All).Append(IslandTab.Agents).ToHashSet();
        Tab = ParseTab(_d.String("island.tab")) is { } t && EnabledTabs.Contains(t) ? t : IslandTab.Agents;
        EnabledModules = (_d.Strings("island.modules") ?? [])
            .Select(raw => IslandModules.All.Cast<IslandModule?>().FirstOrDefault(m => m!.Value.Key() == raw))
            .Where(m => m != null).Select(m => m!.Value).ToHashSet();
    }

    private static IslandTab? ParseTab(string? raw) => IslandTabs.All.Cast<IslandTab?>().FirstOrDefault(t => t!.Value.Key() == raw);

    public event Action? Changed;

    public IslandLook Look { get; private set; }
    public bool SwapSides { get; private set; }
    public int AutoCloseSeconds { get; private set; }
    public int RotationSeconds { get; private set; }
    public bool CloseOnOutsideClick { get; private set; }
    public bool KeyboardControl { get; private set; }
    public HashSet<string> HiddenCapsules { get; }
    public HotKeyChoice HotKey { get; private set; }
    public bool WatchScreenshots { get; private set; }
    /// <summary>Всё спрятано до этого времени. Не сохраняется: после перезапуска остров возвращается.</summary>
    public DateTimeOffset? HiddenUntil { get; private set; }

    public IslandTab Tab { get; private set; }
    public List<IslandTab> TabOrder { get; private set; }
    public HashSet<IslandTab> EnabledTabs { get; }
    /// <summary>Модули вкладки «Dev» со страницы «+»: порты, GitHub, Vercel. По умолчанию выключены, как на Mac.</summary>
    public HashSet<IslandModule> EnabledModules { get; }

    public void SetModule(IslandModule module, bool enabled)
    {
        if (enabled) EnabledModules.Add(module); else EnabledModules.Remove(module);
        _d.Set("island.modules", IslandModules.All.Where(EnabledModules.Contains).Select(m => m.Key()).ToList());
        Changed?.Invoke();
    }

    public bool TemporarilyHidden(DateTimeOffset now) => HiddenUntil is { } until && until > now;

    public void SetLook(IslandLook v) { Look = v; _d.Set("prefs.look", v.ToString()); Changed?.Invoke(); }
    public void SetSwapSides(bool v) { SwapSides = v; _d.Set("prefs.swapSides", v); Changed?.Invoke(); }
    public void SetAutoClose(int v) { AutoCloseSeconds = v; _d.Set("prefs.autoClose", v); Changed?.Invoke(); }
    public void SetRotation(int v) { RotationSeconds = v; _d.Set("prefs.rotation", v); Changed?.Invoke(); }
    public void SetCloseOnOutsideClick(bool v) { CloseOnOutsideClick = v; _d.Set("prefs.outsideClick", v); Changed?.Invoke(); }
    public void SetKeyboardControl(bool v) { KeyboardControl = v; _d.Set("prefs.keyboard", v); Changed?.Invoke(); }
    public void SetHotKey(HotKeyChoice v) { HotKey = v; _d.Set("prefs.hotKey", v.ToString()); Changed?.Invoke(); }
    public void SetWatchScreenshots(bool v) { WatchScreenshots = v; _d.Set("shelf.screenshots", v); Changed?.Invoke(); }
    public void SetHiddenUntil(DateTimeOffset? v) { HiddenUntil = v; Changed?.Invoke(); }

    public void SetCapsuleHidden(string kind, bool hidden)
    {
        if (hidden) HiddenCapsules.Add(kind); else HiddenCapsules.Remove(kind);
        _d.Set("prefs.hiddenCapsules", HiddenCapsules.OrderBy(x => x).ToList());
        Changed?.Invoke();
    }

    /// <summary>Включённые вкладки в порядке рейки.</summary>
    public List<IslandTab> VisibleTabs => TabOrder.Where(EnabledTabs.Contains).ToList();

    public void Select(IslandTab tab)
    {
        Tab = tab;
        _d.Set("island.tab", tab.Key());
        Changed?.Invoke();
    }

    public void SetTab(IslandTab tab, bool enabled)
    {
        if (tab == IslandTab.Agents) return;
        if (enabled) EnabledTabs.Add(tab);
        else
        {
            EnabledTabs.Remove(tab);
            if (Tab == tab) Select(IslandTab.Agents);
        }
        _d.Set("island.enabledTabs", VisibleTabs.Select(t => t.Key()).ToList());
        Changed?.Invoke();
    }

    /// <summary>Сдвиг вкладки в рейке на offset позиций; упирается в край списка.</summary>
    public void MoveTab(IslandTab tab, int offset)
    {
        var from = TabOrder.IndexOf(tab);
        if (from < 0) return;
        var to = Math.Clamp(from + offset, 0, TabOrder.Count - 1);
        if (to == from) return;
        TabOrder.RemoveAt(from);
        TabOrder.Insert(to, tab);
        _d.Set("island.tabOrder", TabOrder.Select(t => t.Key()).ToList());
        Changed?.Invoke();
    }

    /// <summary>Перетаскивание: вкладка встаёт на место другой, остальные сдвигаются.</summary>
    public void MoveTab(IslandTab tab, IslandTab onto)
    {
        var from = TabOrder.IndexOf(tab);
        var to = TabOrder.IndexOf(onto);
        if (from < 0 || to < 0 || from == to) return;
        TabOrder.RemoveAt(from);
        TabOrder.Insert(to, tab);
        _d.Set("island.tabOrder", TabOrder.Select(t => t.Key()).ToList());
        Changed?.Invoke();
    }

    public bool TabOrderIsDefault => TabOrder.SequenceEqual(IslandTabs.All);

    public void ResetTabOrder()
    {
        TabOrder = IslandTabs.All.ToList();
        _d.Set("island.tabOrder", TabOrder.Select(t => t.Key()).ToList());
        Changed?.Invoke();
    }
}

/// <summary>Зрачок глазика смотрит на курсор. Всё в DIP, ось Y вниз (как на экране Windows).</summary>
public static class EyeMath
{
    /// <summary>Сдвиг зрачка от центра кольца: не дальше 3,2, а рядом с курсором меньше, чтобы не дёргался.</summary>
    public static (double X, double Y) Offset(double mouseX, double mouseY, double centerX, double centerY)
    {
        var dx = mouseX - centerX;
        var dy = mouseY - centerY;
        var distance = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1);
        var reach = Math.Min(3.2, distance / 14);
        return (dx / distance * reach, dy / distance * reach);
    }
}

public enum PillKind { Clock, Timer, Stopwatch, Meeting, Agent, Music, Tasks, Battery, Limits, Alarm, Update, Message }

/// <summary>Что показать в таблетке: текст, доля кольца, предупреждение, цвет точки.</summary>
public sealed record PillState(PillKind Kind, string Text, double Fraction = 0, bool Warn = false, bool Dim = false, bool Playing = false,
    string? Color = null, AgentKind? Agent = null, string? Glyph = null, IslandTab? Opens = null)
{
    public string KindKey => Kind switch
    {
        PillKind.Clock => "clock",
        PillKind.Timer or PillKind.Alarm => "timer",
        PillKind.Stopwatch => "stopwatch",
        PillKind.Meeting => "meeting",
        PillKind.Agent => "agent",
        PillKind.Music => "music",
        PillKind.Tasks => "tasks",
        PillKind.Battery => "battery",
        PillKind.Update => "update",
        PillKind.Message => "message",
        _ => "limits",
    };
}

/// <summary>Всё, из чего собираются таблетки. Наполняет приложение, проверяют тесты.</summary>
public sealed record PillInputs(
    DateTimeOffset Now,
    DateTime LocalNow,
    TimeStore Timer,
    Stopwatch? Stopwatch = null,
    CalendarEvent? Meeting = null,
    AgentSession? Agent = null,
    string? Music = null,
    bool MusicPlaying = false,
    int TasksLeft = 0,
    int? LowBattery = null,
    IReadOnlyDictionary<AgentKind, PlanUsage>? Limits = null);

public static class Pills
{
    /// <summary>Таблетки по очереди, как на Mac: часы всегда, остальные — когда есть что показать. Скрытые в меню не попадают.</summary>
    public static List<PillState> Items(PillInputs x, ISet<string> hidden)
    {
        var items = new List<PillState> { new(PillKind.Clock, x.LocalNow.ToString("HH:mm", CultureInfo.InvariantCulture)) };
        if (x.Timer.Countdown is { } c)
        {
            var left = x.Timer.Remaining(x.Now);
            items.Add(new PillState(PillKind.Timer, x.Timer.IsFinished ? "готово" : TimeFormat.Short(left),
                Fraction: c.Total > 0 ? Math.Clamp(left / c.Total, 0, 1) : 0, Warn: x.Timer.IsWarning(x.Now), Dim: x.Timer.IsPaused));
        }
        if (x.Stopwatch is { Running: true } sw)
            items.Add(new PillState(PillKind.Stopwatch, Stopwatch.Format(sw.Elapsed(x.Now)).Split('.')[0]));
        if (x.Meeting is { } m)
        {
            var minutes = (int)Math.Ceiling((m.Start - x.LocalNow).TotalMinutes);
            items.Add(new PillState(PillKind.Meeting, $"{m.Title} · {(minutes > 0 ? L.T($"через {minutes} мин") : L.T("идёт"))}"));
        }
        if (x.Agent is { } a)
        {
            var label = a.State == SessionState.Working && a.WorkingSince is { } since ? L.T($"работает {AgentInfo.RunTime(since, x.Now)}") : a.State.Title();
            items.Add(new PillState(PillKind.Agent, label, Color: a.State.ToAgentState().Color(), Agent: a.Agent));
        }
        if (!string.IsNullOrWhiteSpace(x.Music)) items.Add(new PillState(PillKind.Music, x.Music.Trim(), Playing: x.MusicPlaying));
        if (x.TasksLeft > 0) items.Add(new PillState(PillKind.Tasks, $"{x.TasksLeft} {Text.Plural(x.TasksLeft, "дело", "дела", "дел")}"));
        if (x.LowBattery is { } b) items.Add(new PillState(PillKind.Battery, $"{b}%", Warn: true));
        foreach (var (agent, usage) in (x.Limits ?? new Dictionary<AgentKind, PlanUsage>()).OrderBy(p => p.Key))
            if (usage.DominantPct(x.Now) != null) items.Add(new PillState(PillKind.Limits, usage.PillText(x.Now), Color: agent.Color(), Agent: agent));
        return items.Where(i => !hidden.Contains(i.KindKey)).ToList();
    }

    /// <summary>Звенящий таймер перекрывает ротацию.</summary>
    public static PillState? Current(List<PillState> items, int rotation, bool alarmRinging)
    {
        if (alarmRinging) return new PillState(PillKind.Alarm, "время вышло", Warn: true);
        return items.Count == 0 ? null : items[rotation % items.Count];
    }
}
