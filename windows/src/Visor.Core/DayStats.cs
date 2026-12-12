using System.Globalization;

// l10n: язык выбирается в коде (L.Russian), английские строки рядом с русскими.
namespace Visor.Core;

/// <summary>Итоги дня: помидоры, минуты фокуса, время на YouTube, TikTok и Instagram во время помидора и время работы агентов.</summary>
public sealed record DayRecord(int Pomodoros = 0, int FocusMinutes = 0, int DistractedSeconds = 0, int AgentSeconds = 0);

/// <summary>Итоги последних 60 дней в настройках Visor (ключ stats.days), как DayStats на Mac.
/// Из них собираются вечерний итог модуля «Фокус» и недельная карточка.</summary>
public sealed class DayStats
{
    public const string Key = "stats.days";
    private readonly Defaults _d;
    private readonly Dictionary<string, DayRecord> _days;

    public DayStats(Defaults defaults)
    {
        _d = defaults;
        _days = defaults.Get<Dictionary<string, DayRecord>>(Key) ?? new();
    }

    public IReadOnlyDictionary<string, DayRecord> Days => _days;

    /// <summary>«2026-12-12» по местному времени.</summary>
    public static string DayKey(DateTime local) => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Помидор фокуса, а не перерыв: метка «Фокус» на любом языке интерфейса.</summary>
    public static bool IsFocusLabel(string label)
    {
        var lower = label.Trim().ToLowerInvariant();
        return lower.StartsWith("фокус", StringComparison.Ordinal) || lower.StartsWith("focus", StringComparison.Ordinal);
    }

    public DayRecord Record(DateTime local) => _days.GetValueOrDefault(DayKey(local)) ?? new DayRecord();

    /// <summary>Итоги последних count дней, считая этот.</summary>
    public List<DayRecord> Records(int count, DateTime until) =>
        Enumerable.Range(0, count).Select(i => _days.GetValueOrDefault(DayKey(until.Date.AddDays(-i))) ?? new DayRecord()).ToList();

    public void AddAgentWork(int seconds, DateTime local)
    {
        if (seconds > 0) Update(local, r => r with { AgentSeconds = r.AgentSeconds + seconds });
    }

    public void AddPomodoro(int minutes, DateTime local) => Update(local, r => r with { Pomodoros = r.Pomodoros + 1, FocusMinutes = r.FocusMinutes + minutes });

    public void AddDistraction(int seconds, DateTime local)
    {
        if (seconds > 0) Update(local, r => r with { DistractedSeconds = r.DistractedSeconds + seconds });
    }

    private void Update(DateTime local, Func<DayRecord, DayRecord> change)
    {
        var key = DayKey(local);
        _days[key] = change(_days.GetValueOrDefault(key) ?? new DayRecord());
        // Хранятся последние 60 дней: ключи сортируются как даты.
        foreach (var old in _days.Keys.Order(StringComparer.Ordinal).Take(Math.Max(0, _days.Count - 60)).ToList()) _days.Remove(old);
        _d.Set(Key, _days);
    }
}

/// <summary>Правила модуля «Фокус» (выключен по умолчанию): пока идёт помидор, мягко напоминает, если открыт YouTube,
/// TikTok или Instagram, а с 21:00 один раз показывает итог дня. На Windows сайт узнаётся по заголовкам окон браузера.</summary>
public static class FocusRules
{
    public static readonly string[] Distracting = ["YouTube", "TikTok", "Instagram"];
    /// <summary>Не чаще одного напоминания в 3 минуты.</summary>
    public static readonly TimeSpan ReminderGap = TimeSpan.FromSeconds(180);
    public const int SummaryHour = 21;
    public const string ShownKey = "focus.summaryShown";

    /// <summary>Программы-браузеры по имени процесса.</summary>
    public static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "browser", "arc", "zen", "librewolf", "chromium", "thorium", "waterfox",
    };

    /// <summary>Какой сайт отвлекает: заголовок окна браузера (там название открытой вкладки). null — всё в порядке.</summary>
    public static string? Distraction(IEnumerable<string> browserTitles)
    {
        foreach (var title in browserTitles)
            foreach (var site in Distracting)
                if (title.Contains(site, StringComparison.OrdinalIgnoreCase)) return site;
        return null;
    }

    public static bool ShouldRemind(DateTimeOffset now, DateTimeOffset last) => now - last >= ReminderGap;

    public static string ReminderText(string site, bool? russian = null) =>
        russian ?? L.Russian ? $"Идёт помидор · отложите {site}" : $"Focus session · set {site} aside";

    /// <summary>«1 помидор», «3 помидора», «5 помидоров».</summary>
    public static string PomodorosWord(int count, bool russian)
    {
        if (!russian) return count == 1 ? "focus session" : "focus sessions";
        int tens = count % 100, ones = count % 10;
        if (tens is >= 11 and <= 14) return "помидоров";
        if (ones == 1) return "помидор";
        return ones is >= 2 and <= 4 ? "помидора" : "помидоров";
    }

    public static string Duration(int minutes, bool russian)
    {
        int hours = minutes / 60, rest = minutes % 60;
        if (hours == 0) return russian ? $"{rest} мин" : $"{rest} min";
        if (rest == 0) return russian ? $"{hours} ч" : $"{hours} h";
        return russian ? $"{hours} ч {rest} мин" : $"{hours} h {rest} min";
    }

    /// <summary>«Итог дня: 4 помидора, 1 ч 40 мин фокуса, 6 мин в соцсетях». null: за день ни помидоров, ни отвлечений.</summary>
    public static string? SummaryText(DayRecord record, bool? russian = null)
    {
        var ru = russian ?? L.Russian;
        if (record.Pomodoros == 0 && record.DistractedSeconds == 0) return null;
        var social = (record.DistractedSeconds + 59) / 60;
        if (ru)
        {
            var text = $"Итог дня: {record.Pomodoros} {PomodorosWord(record.Pomodoros, true)}, {Duration(record.FocusMinutes, true)} фокуса";
            return text + (social > 0 ? $", {Duration(social, true)} в соцсетях" : ", без соцсетей");
        }
        var en = $"Today: {record.Pomodoros} {PomodorosWord(record.Pomodoros, false)}, {Duration(record.FocusMinutes, false)} focused";
        return en + (social > 0 ? $", {Duration(social, false)} on social media" : ", no social media");
    }

    /// <summary>Итог показывается один раз за день, начиная с 21:00.</summary>
    public static bool SummaryDue(DateTime local, string? lastShownDay) => local.Hour >= SummaryHour && lastShownDay != DayStats.DayKey(local);
}

/// <summary>Итоги 7 дней для недельной карточки 1080×1350.</summary>
public sealed record WeekSummary(DateTime Start, DateTime End, int AgentSeconds, int Pomodoros, int FocusMinutes, int Songs, string? TopArtist);

public static class WeeklyCards
{
    /// <summary>Итоги 7 дней по записям дней и истории песен.</summary>
    public static WeekSummary Summary(List<DayRecord> days, IEnumerable<(string Artist, DateTime Date)> songs, DateTime end)
    {
        var start = end.Date.AddDays(-6);
        var recent = songs.Where(s => s.Date >= start && s.Date <= end).ToList();
        var top = recent.Select(s => s.Artist).Where(a => a.Length > 0).GroupBy(a => a)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
        return new WeekSummary(start, end, days.Sum(d => d.AgentSeconds), days.Sum(d => d.Pomodoros), days.Sum(d => d.FocusMinutes), recent.Count, top);
    }

    private static string Word(int count, string one, string few, string many)
    {
        int tens = count % 100, ones = count % 10;
        if (tens is >= 11 and <= 14) return many;
        if (ones == 1) return one;
        return ones is >= 2 and <= 4 ? few : many;
    }

    public static string PomodoroCaption(WeekSummary week, bool? russian = null) => russian ?? L.Russian
        ? $"{Word(week.Pomodoros, "помидор", "помидора", "помидоров")} · {Hours(week.FocusMinutes * 60, true)} фокуса"
        : $"{(week.Pomodoros == 1 ? "focus session" : "focus sessions")} · {Hours(week.FocusMinutes * 60, false)} focused";

    public static string SongsCaption(WeekSummary week, bool? russian = null) => russian ?? L.Russian
        ? Word(week.Songs, "песня", "песни", "песен") + (week.TopArtist is { } a ? $" · чаще всех {a}" : "")
        : (week.Songs == 1 ? "song" : "songs") + (week.TopArtist is { } b ? $" · most played {b}" : "");

    /// <summary>«12 ч 30 мин» / «12 h 30 min».</summary>
    public static string Hours(int seconds, bool russian)
    {
        int minutes = seconds / 60, h = minutes / 60, m = minutes % 60;
        if (h == 0) return russian ? $"{m} мин" : $"{m} min";
        return m == 0 ? (russian ? $"{h} ч" : $"{h} h") : (russian ? $"{h} ч {m} мин" : $"{h} h {m} min");
    }

    /// <summary>«6–12 декабря» / «Dec 6–12»; через границу месяца «29 ноября – 5 декабря».</summary>
    public static string Range(DateTime start, DateTime end, bool? russian = null)
    {
        var ru = russian ?? L.Russian;
        var culture = new CultureInfo(ru ? "ru-RU" : "en-US");
        var sameMonth = start.Month == end.Month;
        if (ru)
        {
            string Day(DateTime d) => d.Day.ToString(CultureInfo.InvariantCulture) + " " + culture.DateTimeFormat.MonthGenitiveNames[d.Month - 1];
            return sameMonth ? $"{start.Day}–{Day(end)}" : $"{Day(start)} – {Day(end)}";
        }
        string Short(DateTime d) => d.ToString("MMM d", culture);
        return sameMonth ? $"{Short(start)}–{end.Day}" : $"{Short(start)} – {Short(end)}";
    }

    /// <summary>Имя файла картинки, как на Mac: «Visor 2026-12-12.png».</summary>
    public static string FileName(WeekSummary week) => $"Visor {DayStats.DayKey(week.End)}.png";
}
