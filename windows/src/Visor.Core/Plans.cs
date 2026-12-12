using System.Globalization;
using System.Text;

// l10n: язык выбирается в коде — русские слова здесь в основном словарь разбора строки «завтра 16:00».
namespace Visor.Core;

public enum PlanHorizon { Day, Week, Month }

public static class PlanHorizons
{
    public static readonly PlanHorizon[] All = [PlanHorizon.Day, PlanHorizon.Week, PlanHorizon.Month];

    public static string Title(this PlanHorizon h) => h switch
    {
        PlanHorizon.Day => "Сегодня",
        PlanHorizon.Week => "Неделя",
        _ => "Месяц",
    };
}

public sealed class PlanTask
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public PlanHorizon Horizon { get; set; }
    /// <summary>Названная дата, если была: «завтра сдать домашку».</summary>
    public DateTime? Due { get; set; }
    public bool Done { get; set; }
    public DateTime Created { get; set; }
    public DateTime? DoneAt { get; set; }
}

/// <summary>Ваши дела на сегодня, неделю и месяц. Сделанное убирается, когда период кончился.</summary>
public sealed class PlansStore
{
    private readonly string? _path;
    private readonly Func<DateTime> _clock;

    public PlansStore(string? directory, Func<DateTime>? clock = null)
    {
        _path = directory == null ? null : Path.Combine(directory, "plans.json");
        _clock = clock ?? (() => DateTime.Now);
        if (_path != null) Tasks = Files.ReadJson<List<PlanTask>>(_path) ?? [];
        Prune();
    }

    public List<PlanTask> Tasks { get; private set; } = [];
    public event Action? Changed;

    /// <summary>Сначала несделанные, потом сделанные, внутри групп по порядку добавления.</summary>
    public List<PlanTask> In(PlanHorizon horizon)
    {
        var list = Tasks.Where(t => t.Horizon == horizon).ToList();
        return list.Where(t => !t.Done).Concat(list.Where(t => t.Done)).ToList();
    }

    public void Add(string title, PlanHorizon horizon, DateTime? due = null)
    {
        var clean = title.Trim();
        if (clean.Length == 0) return;
        Tasks.Add(new PlanTask { Title = clean, Horizon = horizon, Due = due, Created = _clock() });
        Save();
    }

    public void Toggle(Guid id)
    {
        var task = Tasks.FirstOrDefault(t => t.Id == id);
        if (task == null) return;
        task.Done = !task.Done;
        task.DoneAt = task.Done ? _clock() : null;
        Save();
    }

    public void Rename(Guid id, string title)
    {
        var task = Tasks.FirstOrDefault(t => t.Id == id);
        var clean = title.Trim();
        if (task == null || clean.Length == 0) return;
        task.Title = clean;
        Save();
    }

    public void Move(Guid id, PlanHorizon horizon)
    {
        var task = Tasks.FirstOrDefault(t => t.Id == id);
        if (task == null) return;
        task.Horizon = horizon;
        Save();
    }

    public void Remove(Guid id)
    {
        Tasks.RemoveAll(t => t.Id == id);
        Save();
    }

    /// <summary>Сделанное за прошлый день, неделю или месяц убирается. Несделанное остаётся.</summary>
    public void Prune()
    {
        var now = _clock();
        var startOfDay = now.Date;
        var startOfWeek = startOfDay.AddDays(-(((int)startOfDay.DayOfWeek + 6) % 7)); // неделя с понедельника
        var startOfMonth = new DateTime(now.Year, now.Month, 1);
        var removed = Tasks.RemoveAll(t => t.Done && t.DoneAt is { } finished && t.Horizon switch
        {
            PlanHorizon.Day => finished < startOfDay,
            PlanHorizon.Week => finished < startOfWeek,
            _ => finished < startOfMonth,
        });
        if (removed > 0) Save();
    }

    private void Save()
    {
        if (_path != null) Files.WriteJson(_path, Tasks);
        Changed?.Invoke();
    }
}

/// <summary>Результат разбора строки быстрого ввода.</summary>
public sealed record ParsedEntry(string Title, DateTime? Date, DateTime? Start, int DurationMinutes)
{
    /// <summary>Со временем это событие в календаре, без времени это дело.</summary>
    public bool IsEvent => Start != null;

    public PlanHorizon? Horizon(DateTime now)
    {
        if (Date is not { } date) return null;
        var days = (date.Date - now.Date).Days;
        if (days <= 0) return PlanHorizon.Day;
        return days <= 7 ? PlanHorizon.Week : PlanHorizon.Month;
    }
}

/// <summary>Разбор русской строки: «завтра 16:00 репетитор 1ч», «в пятницу в 15 робототехника 90 мин»,
/// «15 ноября день рождения», «через 3 дня 18:30 созвон». Без даты и времени это просто дело.</summary>
public static class QuickParser
{
    private sealed class Scan(string text)
    {
        public string Value { get; private set; } = text;

        public (string[] Groups, int Index, int Length)? Find(string pattern)
        {
            var m = Rx.Get(pattern).Match(Value);
            if (!m.Success) return null;
            return (m.Groups.Cast<System.Text.RegularExpressions.Group>().Select(g => g.Success ? g.Value : "").ToArray(), m.Index, m.Length);
        }

        public void Remove(int index, int length) => Value = Value[..index] + " " + Value[(index + length)..];

        public string[]? Take(string pattern)
        {
            var found = Find(pattern);
            if (found == null) return null;
            Remove(found.Value.Index, found.Value.Length);
            return found.Value.Groups;
        }
    }

    // Дни недели как DayOfWeek .NET (воскресенье 0).
    private static readonly (string, DayOfWeek)[] WeekdayByPrefix =
    [
        ("пон", DayOfWeek.Monday), ("вто", DayOfWeek.Tuesday), ("сре", DayOfWeek.Wednesday), ("чет", DayOfWeek.Thursday),
        ("пят", DayOfWeek.Friday), ("суб", DayOfWeek.Saturday), ("вос", DayOfWeek.Sunday),
    ];

    private static readonly Dictionary<string, DayOfWeek> WeekdayShort = new()
    {
        ["пн"] = DayOfWeek.Monday, ["вт"] = DayOfWeek.Tuesday, ["ср"] = DayOfWeek.Wednesday, ["чт"] = DayOfWeek.Thursday,
        ["пт"] = DayOfWeek.Friday, ["сб"] = DayOfWeek.Saturday, ["вс"] = DayOfWeek.Sunday,
    };

    private static int? Month(string word)
    {
        var w = word.ToLowerInvariant();
        if (w is "мая" or "май") return 5;
        (string, int)[] prefixes = [("янв", 1), ("фев", 2), ("мар", 3), ("апр", 4), ("июн", 6), ("июл", 7), ("авг", 8), ("сен", 9), ("окт", 10), ("ноя", 11), ("дек", 12)];
        foreach (var (p, m) in prefixes) if (w.StartsWith(p)) return m;
        return null;
    }

    private static DayOfWeek? Weekday(string word)
    {
        var w = word.ToLowerInvariant();
        if (WeekdayShort.TryGetValue(w, out var d)) return d;
        foreach (var (p, day) in WeekdayByPrefix) if (w.StartsWith(p)) return day;
        return null;
    }

    public static ParsedEntry? Parse(string input, DateTime now)
    {
        var scan = new Scan(input);
        var minutes = 60;
        var today = now.Date;
        // Длительность: «1ч», «1.5 часа», «90 мин». «в 16 часов» это время, а не длительность.
        if (scan.Take(@"(?<!в\s)(?<![\d.:])(\d+(?:[.,]\d+)?)\s*(?:часов|часа|час|ч|h)(?![\p{L}\d])") is { } g1)
        {
            var hours = Num.Parse(g1[1].Replace(',', '.')) ?? 1;
            minutes = Math.Max(5, (int)Math.Round(hours * 60));
        }
        else if (scan.Take(@"(?<![\d.:])(\d+)\s*(?:минуты|минут|мин|min)(?![\p{L}\d])") is { } g2)
            minutes = Math.Max(5, int.TryParse(g2[1], out var m) ? m : 60);

        int? hour = null;
        var minute = 0;
        if (scan.Take(@"(?<![\d.:])([01]?\d|2[0-3]):([0-5]\d)(?![\d:])") is { } g3)
        {
            hour = int.Parse(g3[1]);
            minute = int.Parse(g3[2]);
        }

        DateTime? date = null;
        var namedWeekday = false;
        if (scan.Take(@"через\s+(\d+)\s*(?:дня|дней|день|дн)(?![\p{L}])") is { } g4 && int.TryParse(g4[1], out var n))
            date = today.AddDays(n);
        else if (scan.Take(@"через\s+неделю(?![\p{L}])") != null)
            date = today.AddDays(7);
        else if (scan.Take(@"(?<![\p{L}])(послезавтра|завтра|сегодня)(?![\p{L}])") is { } g5)
            date = today.AddDays(g5[1].ToLowerInvariant() switch { "завтра" => 1, "послезавтра" => 2, _ => 0 });

        if (date == null && scan.Take(@"(?<!\d)(\d{1,2})\s+(янв\p{L}*|фев\p{L}*|мар\p{L}*|апр\p{L}*|ма[яй]|июн\p{L}*|июл\p{L}*|авг\p{L}*|сен\p{L}*|окт\p{L}*|ноя\p{L}*|дек\p{L}*)") is { } g6
            && int.TryParse(g6[1], out var day6) && Month(g6[2]) is { } m6)
            date = NextDate(day6, m6, null, today);

        if (date == null && scan.Find(@"(?<![\d:.])(\d{1,2})\.(\d{1,2})(?:\.(\d{2,4}))?(?![\d:.])") is { } found
            && int.TryParse(found.Groups[1], out var d7) && int.TryParse(found.Groups[2], out var m7) && d7 is >= 1 and <= 31 && m7 is >= 1 and <= 12)
        {
            scan.Remove(found.Index, found.Length);
            int? year = int.TryParse(found.Groups[3], out var y) ? y : null;
            if (year is < 100) year += 2000;
            date = NextDate(d7, m7, year, today);
        }

        if (date == null && scan.Take(@"(?<![\p{L}])(?:(?:в|во|на)\s+)?(понедельник\p{L}*|вторник\p{L}*|сред\p{L}*|четверг\p{L}*|пятниц\p{L}*|суббот\p{L}*|воскресен\p{L}*|пн|вт|ср|чт|пт|сб|вс)(?![\p{L}])") is { } g8
            && Weekday(g8[1]) is { } target)
        {
            var delta = ((int)target - (int)today.DayOfWeek + 7) % 7;
            // Если названный день сегодня, а названное время уже прошло, имеется в виду следующая неделя.
            if (delta == 0 && hour is { } h0 && today.AddHours(h0).AddMinutes(minute) <= now) delta = 7;
            date = today.AddDays(delta);
            namedWeekday = true;
        }

        // «в 16», «в 16 часов»: время без минут.
        if (hour == null && scan.Take(@"(?<![\p{L}\d])в\s+([01]?\d|2[0-3])(?![\d:.,])(?:\s*(?:часов|часа|час|ч)(?![\p{L}]))?") is { } g9)
            hour = int.Parse(g9[1]);

        var title = CleanTitle(scan.Value);
        if (title.Length == 0) return null;
        DateTime? start = null;
        if (hour is { } h)
        {
            var dayOf = date ?? today;
            start = dayOf.AddHours(h).AddMinutes(minute);
            // Время без даты, которое сегодня уже прошло, означает завтра.
            if (date == null && start <= now)
            {
                dayOf = today.AddDays(1);
                start = dayOf.AddHours(h).AddMinutes(minute);
                date = dayOf;
            }
            else date ??= today;
            if (namedWeekday && start <= now && date == today)
            {
                date = today.AddDays(7);
                start = start.Value.AddDays(7);
            }
        }
        return new ParsedEntry(title, date, start, minutes);
    }

    private static DateTime? NextDate(int day, int month, int? year, DateTime today)
    {
        var y = year ?? today.Year;
        if (day > DateTime.DaysInMonth(y, month)) return null;
        var date = new DateTime(y, month, day);
        // Дата без года, которая в этом году уже прошла, означает следующий год.
        if (year == null && date < today)
        {
            if (day > DateTime.DaysInMonth(y + 1, month)) return date;
            date = new DateTime(y + 1, month, day);
        }
        return date;
    }

    private static string CleanTitle(string raw)
    {
        var words = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        HashSet<string> stray = ["в", "во", "на", "к", "с", "до", "по", "и", ","];
        while (words.Count > 0 && stray.Contains(words[0].ToLowerInvariant())) words.RemoveAt(0);
        while (words.Count > 0 && stray.Contains(words[^1].ToLowerInvariant())) words.RemoveAt(words.Count - 1);
        var title = string.Join(' ', words).Trim(' ', ',', ';', ':', '.', '-', '—', '–');
        return title.Length == 0 ? title : char.ToUpperInvariant(title[0]) + title[1..];
    }
}

/// <summary>Событие календаря из подписки .ics.</summary>
public sealed record CalendarEvent(string Id, string Title, DateTime Start, DateTime End, bool AllDay, string Calendar, string? Location, string? Url);

/// <summary>Разбор iCalendar (RFC 5545) настолько, насколько нужно для показа: VEVENT с DTSTART, DTEND, SUMMARY, LOCATION,
/// URL и простыми повторами RRULE (DAILY, WEEKLY с BYDAY, MONTHLY, YEARLY; COUNT, UNTIL, INTERVAL; EXDATE).</summary>
public static class Ics
{
    public static List<CalendarEvent> Parse(string text, string calendar, DateTime from, DateTime to)
    {
        var lines = Unfold(text);
        var result = new List<CalendarEvent>();
        Dictionary<string, (string Value, string Params)>? current = null;
        var exdates = new List<DateTime>();
        foreach (var line in lines)
        {
            if (line == "BEGIN:VEVENT") { current = new(); exdates = []; continue; }
            if (line == "END:VEVENT")
            {
                if (current != null) result.AddRange(Expand(current, exdates, calendar, from, to));
                current = null;
                continue;
            }
            if (current == null) continue;
            var colon = IndexOfValueColon(line);
            if (colon < 0) continue;
            var head = line[..colon];
            var value = line[(colon + 1)..];
            var semi = head.IndexOf(';');
            var name = (semi < 0 ? head : head[..semi]).ToUpperInvariant();
            var parameters = semi < 0 ? "" : head[(semi + 1)..];
            if (name == "EXDATE")
            {
                foreach (var part in value.Split(',')) if (ParseDate(part, parameters) is { } ex) exdates.Add(ex.Date);
            }
            else current.TryAdd(name, (value, parameters));
        }
        return result.OrderBy(e => e.Start).ToList();
    }

    private static int IndexOfValueColon(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        }
        return -1;
    }

    private static List<string> Unfold(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if ((raw.StartsWith(' ') || raw.StartsWith('\t')) && lines.Count > 0) lines[^1] += raw[1..];
            else if (raw.Length > 0) lines.Add(raw);
        }
        return lines;
    }

    public static string Unescape(string value) =>
        value.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    /// <summary>Дата или дата со временем; UTC (Z) переводится в местное время, TZID считается местным, если зона не найдена.</summary>
    public static DateTime? ParseDate(string value, string parameters)
    {
        value = value.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return day;
        var utc = value.EndsWith('Z');
        var plain = value.TrimEnd('Z');
        if (!DateTime.TryParseExact(plain, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment)) return null;
        if (utc) return DateTime.SpecifyKind(moment, DateTimeKind.Utc).ToLocalTime();
        var tz = parameters.Split(';').Select(p => p.Split('=')).FirstOrDefault(p => p.Length == 2 && p[0].Equals("TZID", StringComparison.OrdinalIgnoreCase))?[1].Trim('"');
        if (tz != null && WorldClocks.Find(tz) is { } zone)
        {
            try { return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(moment, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local); }
            catch (ArgumentException) { }
        }
        return moment;
    }

    private static IEnumerable<CalendarEvent> Expand(Dictionary<string, (string Value, string Params)> e, List<DateTime> exdates, string calendar, DateTime from, DateTime to)
    {
        if (!e.TryGetValue("DTSTART", out var startRaw) || ParseDate(startRaw.Value, startRaw.Params) is not { } start) yield break;
        var allDay = startRaw.Value.Trim().Length == 8;
        DateTime end;
        if (e.TryGetValue("DTEND", out var endRaw) && ParseDate(endRaw.Value, endRaw.Params) is { } parsedEnd) end = parsedEnd;
        else if (e.TryGetValue("DURATION", out var dur) && ParseDuration(dur.Value) is { } span) end = start + span;
        else end = allDay ? start.AddDays(1) : start.AddHours(1);
        var length = end - start;
        var title = e.TryGetValue("SUMMARY", out var s) ? Unescape(s.Value) : "Без названия";
        var location = e.TryGetValue("LOCATION", out var l) ? Unescape(l.Value) : null;
        var url = e.TryGetValue("URL", out var u) ? u.Value : ConferenceLink.Find(location, e.TryGetValue("DESCRIPTION", out var d) ? Unescape(d.Value) : null);
        var uid = e.TryGetValue("UID", out var id) ? id.Value : title + start.Ticks;
        if (e.TryGetValue("STATUS", out var status) && status.Value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) yield break;

        foreach (var occurrence in Occurrences(start, e.TryGetValue("RRULE", out var rule) ? rule.Value : null, from - length, to))
        {
            if (exdates.Contains(occurrence.Date)) continue;
            if (occurrence + length <= from || occurrence >= to) continue;
            yield return new CalendarEvent(uid + "@" + occurrence.Ticks, title, occurrence, occurrence + length, allDay, calendar, location, url);
        }
    }

    public static TimeSpan? ParseDuration(string value)
    {
        var m = Rx.Match(@"^([-+])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$", value.Trim());
        if (m == null) return null;
        int V(int i) => m[i].Length == 0 ? 0 : int.Parse(m[i]);
        var span = new TimeSpan(V(2) * 7 + V(3), V(4), V(5), V(6));
        return m[1] == "-" ? -span : span;
    }

    private static IEnumerable<DateTime> Occurrences(DateTime start, string? rule, DateTime from, DateTime until)
    {
        if (rule == null)
        {
            yield return start;
            yield break;
        }
        var parts = rule.Split(';').Select(p => p.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0].ToUpperInvariant(), p => p[1]);
        var freq = parts.GetValueOrDefault("FREQ", "");
        var interval = int.TryParse(parts.GetValueOrDefault("INTERVAL"), out var i) && i > 0 ? i : 1;
        int? count = int.TryParse(parts.GetValueOrDefault("COUNT"), out var c) ? c : null;
        DateTime? ruleEnd = parts.TryGetValue("UNTIL", out var untilRaw) ? ParseDate(untilRaw, "") : null;
        var limit = ruleEnd is { } re && re < until ? re : until;
        var byDay = parts.TryGetValue("BYDAY", out var days)
            ? days.Split(',').Select(d => d.Length >= 2 ? d[^2..] : d).Select(DayCode).Where(d => d != null).Select(d => d!.Value).ToList()
            : [];
        var produced = 0;
        // Без COUNT давние повторы не перебираются по одному: сразу к началу окна.
        var first = 0;
        if (count == null && from > start)
        {
            var gap = (from - start).TotalDays;
            first = freq switch
            {
                "DAILY" => (int)(gap / interval),
                "WEEKLY" => (int)(gap / 7 / interval),
                "MONTHLY" => (int)(gap / 31 / interval),
                "YEARLY" => (int)(gap / 366 / interval),
                _ => 0,
            };
            first = Math.Max(0, first - 1);
        }
        for (var step = first; step < first + 5000; step++)
        {
            IEnumerable<DateTime> batch;
            switch (freq)
            {
                case "DAILY": batch = [start.AddDays(step * interval)]; break;
                case "WEEKLY":
                    var weekStart = start.AddDays(step * 7 * interval);
                    if (byDay.Count == 0) batch = [weekStart];
                    else
                    {
                        var monday = weekStart.Date.AddDays(-(((int)weekStart.DayOfWeek + 6) % 7));
                        batch = byDay.Select(d => monday.AddDays(((int)d + 6) % 7) + start.TimeOfDay).OrderBy(x => x).ToList();
                    }
                    break;
                case "MONTHLY": batch = [start.AddMonths(step * interval)]; break;
                case "YEARLY": batch = [start.AddYears(step * interval)]; break;
                default: batch = step == 0 ? [start] : []; break;
            }
            var any = false;
            foreach (var occurrence in batch)
            {
                if (occurrence < start) continue;
                if (occurrence > limit) yield break;
                if (count is { } max && produced >= max) yield break;
                produced++;
                any = true;
                yield return occurrence;
            }
            if (!any && freq is not "WEEKLY" && step > first) yield break;
        }
    }

    private static DayOfWeek? DayCode(string code) => code.ToUpperInvariant() switch
    {
        "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday,
        "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, "SU" => DayOfWeek.Sunday, _ => null,
    };

    /// <summary>Событие для своего календаря Visor в формате .ics.</summary>
    public static string Serialize(IEnumerable<CalendarEvent> events)
    {
        var sb = new StringBuilder("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Visor//RU\r\n");
        foreach (var e in events)
        {
            sb.Append("BEGIN:VEVENT\r\n");
            sb.Append("UID:").Append(e.Id).Append("\r\n");
            sb.Append("DTSTART:").Append(e.Start.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("DTEND:").Append(e.End.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("SUMMARY:").Append(e.Title.Replace("\\", "\\\\").Replace(",", "\\,").Replace(";", "\\;").Replace("\n", "\\n")).Append("\r\n");
            sb.Append("END:VEVENT\r\n");
        }
        return sb.Append("END:VCALENDAR\r\n").ToString();
    }
}

/// <summary>Ссылка на созвон в месте или описании события: Zoom, Meet, Teams.</summary>
public static class ConferenceLink
{
    public static string? Find(params string?[] texts)
    {
        foreach (var text in texts)
        {
            if (text == null) continue;
            var m = Rx.Match(@"https?://[^\s<>""]*(?:zoom\.us|meet\.google\.com|teams\.microsoft\.com|teams\.live\.com|telemost\.yandex|webex\.com)[^\s<>""]*", text);
            if (m != null) return m[0];
        }
        return null;
    }
}

/// <summary>Календари: подписки .ics (Google, Outlook, iCloud дают «секретный адрес в формате iCal») и свои события Visor.</summary>
public sealed class CalendarStore
{
    public sealed record Subscription(string Id, string Name, string Url, bool Visible = true);

    private readonly Defaults _d;
    private readonly string? _dir;
    private readonly HttpClient _http;
    private readonly Func<DateTime> _clock;
    private Dictionary<string, string> _cache = new();
    private readonly Dictionary<string, (DateTime From, DateTime To, List<CalendarEvent> Events)> _parsed = new();

    public CalendarStore(Defaults defaults, string? directory, HttpClient? http = null, Func<DateTime>? clock = null)
    {
        _d = defaults;
        _dir = directory;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _clock = clock ?? (() => DateTime.Now);
        Subscriptions = _d.Get<List<Subscription>>("calendar.subscriptions") ?? [];
        Own = _dir == null ? [] : Files.ReadJson<List<CalendarEvent>>(Path.Combine(_dir, "events.json")) ?? [];
        if (_dir != null) _cache = Files.ReadJson<Dictionary<string, string>>(Path.Combine(_dir, "calendar-cache.json")) ?? new();
    }

    public List<Subscription> Subscriptions { get; private set; }
    public List<CalendarEvent> Own { get; }
    public string? Error { get; private set; }
    public event Action? Changed;

    /// <summary>webcal:// и https://…ics.</summary>
    public static string? SubscriptionUrl(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) t = "https://" + t[9..];
        return Uri.TryCreate(t, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? uri.ToString() : null;
    }

    public bool Subscribe(string text, string? name = null)
    {
        if (SubscriptionUrl(text) is not { } url || Subscriptions.Any(s => s.Url == url)) return false;
        var title = string.IsNullOrWhiteSpace(name) ? new Uri(url).Host : name.Trim();
        Subscriptions = [.. Subscriptions, new Subscription(Guid.NewGuid().ToString("N"), title, url)];
        _d.Set("calendar.subscriptions", Subscriptions);
        Changed?.Invoke();
        return true;
    }

    public void Unsubscribe(string id)
    {
        Subscriptions = Subscriptions.Where(s => s.Id != id).ToList();
        _cache.Remove(id);
        _parsed.Remove(id);
        _d.Set("calendar.subscriptions", Subscriptions);
        Changed?.Invoke();
    }

    public void SetVisible(string id, bool visible)
    {
        Subscriptions = Subscriptions.Select(s => s.Id == id ? s with { Visible = visible } : s).ToList();
        _d.Set("calendar.subscriptions", Subscriptions);
        Changed?.Invoke();
    }

    /// <summary>Скачивает подписки. Без сети остаётся последняя скачанная копия.</summary>
    public async Task Refresh()
    {
        var failed = new List<string>();
        foreach (var sub in Subscriptions)
        {
            try
            {
                _cache[sub.Id] = await _http.GetStringAsync(sub.Url);
                _parsed.Remove(sub.Id);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { failed.Add(sub.Name); }
        }
        Error = failed.Count == 0 ? null : L.T("Не обновились: ") + string.Join(", ", failed);
        if (_dir != null) Files.WriteJson(Path.Combine(_dir, "calendar-cache.json"), _cache);
        Changed?.Invoke();
    }

    /// <summary>Только для тестов: подставить текст подписки без сети.</summary>
    public void SetCached(string id, string ics)
    {
        _cache[id] = ics;
        _parsed.Remove(id);
    }

    /// <summary>Подписка разбирается один раз на окно «неделя назад — три месяца вперёд», а не на каждый показ.</summary>
    private List<CalendarEvent> Parsed(Subscription sub, string text, DateTime from, DateTime to)
    {
        if (_parsed.TryGetValue(sub.Id, out var hit) && hit.From <= from && hit.To >= to) return hit.Events;
        var start = (from < _clock().Date.AddDays(-7) ? from : _clock().Date.AddDays(-7));
        var end = to > _clock().Date.AddDays(90) ? to : _clock().Date.AddDays(90);
        var events = Ics.Parse(text, sub.Name, start, end);
        _parsed[sub.Id] = (start, end, events);
        return events;
    }

    public List<CalendarEvent> Events(DateTime from, DateTime to)
    {
        var list = new List<CalendarEvent>();
        foreach (var sub in Subscriptions.Where(s => s.Visible))
            if (_cache.TryGetValue(sub.Id, out var text)) list.AddRange(Parsed(sub, text, from, to).Where(e => e.End > from && e.Start < to));
        list.AddRange(Own.Where(e => e.End > from && e.Start < to));
        return list.OrderBy(e => e.Start).ToList();
    }

    public CalendarEvent Create(ParsedEntry entry)
    {
        var start = entry.Start ?? entry.Date ?? _clock().Date;
        var e = new CalendarEvent(Guid.NewGuid().ToString("N") + "@visor", entry.Title, start, start.AddMinutes(entry.DurationMinutes), entry.Start == null, "Visor", null, null);
        Own.Add(e);
        SaveOwn();
        return e;
    }

    public void RemoveOwn(string id)
    {
        Own.RemoveAll(e => e.Id == id);
        SaveOwn();
    }

    private void SaveOwn()
    {
        if (_dir != null)
        {
            Files.WriteJson(Path.Combine(_dir, "events.json"), Own);
            // Тот же календарь файлом .ics: его можно открыть в Outlook или подписаться на него.
            Files.WriteAtomic(Path.Combine(_dir, "Visor.ics"), Ics.Serialize(Own));
        }
        Changed?.Invoke();
    }

    public CalendarEvent? NextEvent(DateTime now) => Events(now, now.AddDays(1)).FirstOrDefault(e => !e.AllDay && e.End > now);

    /// <summary>Встреча скоро: начнётся в ближайшие 15 минут или уже идёт.</summary>
    public CalendarEvent? ImminentEvent(DateTime now) =>
        Events(now.AddHours(-3), now.AddMinutes(16)).FirstOrDefault(e => !e.AllDay && e.Start <= now.AddMinutes(15) && e.End > now);
}
