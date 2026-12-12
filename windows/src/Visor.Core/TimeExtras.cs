using System.Globalization;

namespace Visor.Core;

public enum TimeSub { Pomodoro, Timer, Stopwatch, Clocks }

public sealed record ZoneInfo(string Id, string Name, string WindowsId);

/// <summary>Секундомер и мировые часы вкладки «Время».</summary>
public sealed class Stopwatch
{
    private readonly Func<DateTimeOffset> _clock;

    public Stopwatch(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public double Accumulated { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public List<double> Laps { get; } = [];
    public bool Running => StartedAt != null;

    public event Action? Changed;

    public double Elapsed(DateTimeOffset now) => Accumulated + (StartedAt is { } s ? (now - s).TotalSeconds : 0);

    public void Toggle()
    {
        if (StartedAt is { } started)
        {
            Accumulated += (_clock() - started).TotalSeconds;
            StartedAt = null;
        }
        else StartedAt = _clock();
        Changed?.Invoke();
    }

    public void Lap()
    {
        if (!Running) return;
        Laps.Insert(0, Elapsed(_clock()));
        Changed?.Invoke();
    }

    public void Reset()
    {
        Accumulated = 0;
        StartedAt = null;
        Laps.Clear();
        Changed?.Invoke();
    }

    /// <summary>01:23.4.</summary>
    public static string Format(double seconds)
    {
        var tenths = (int)(seconds * 10) % 10;
        var whole = (int)seconds;
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2}", whole / 60, whole % 60, tenths);
    }
}

public sealed class WorldClocks
{
    private readonly Defaults _d;

    /// <summary>Id IANA, как на Mac, и Id Windows: .NET на Windows понимает оба, но второй надёжнее на старых системах.</summary>
    public static readonly ZoneInfo[] Catalog =
    [
        new("Asia/Almaty", "Алматы", "Central Asia Standard Time"), new("Europe/Moscow", "Москва", "Russian Standard Time"),
        new("Europe/London", "Лондон", "GMT Standard Time"), new("Europe/Paris", "Париж", "Romance Standard Time"),
        new("Europe/Istanbul", "Стамбул", "Turkey Standard Time"), new("Asia/Dubai", "Дубай", "Arabian Standard Time"),
        new("Asia/Shanghai", "Пекин", "China Standard Time"), new("Asia/Tokyo", "Токио", "Tokyo Standard Time"),
        new("Asia/Seoul", "Сеул", "Korea Standard Time"), new("Australia/Sydney", "Сидней", "AUS Eastern Standard Time"),
        new("America/New_York", "Нью-Йорк", "Eastern Standard Time"), new("America/Los_Angeles", "Лос-Анджелес", "Pacific Standard Time"),
    ];

    public WorldClocks(Defaults defaults)
    {
        _d = defaults;
        Zones = _d.Strings("time.zones") ?? ["Asia/Almaty", "Europe/London", "America/New_York", "Asia/Tokyo"];
    }

    public List<string> Zones { get; private set; }

    public void Add(string id)
    {
        if (Zones.Contains(id) || Find(id) == null) return;
        Zones.Add(id);
        _d.Set("time.zones", Zones);
    }

    public void Remove(string id)
    {
        Zones.Remove(id);
        _d.Set("time.zones", Zones);
    }

    public static TimeZoneInfo? Find(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            var win = Catalog.FirstOrDefault(z => z.Id == id)?.WindowsId;
            if (win == null) return null;
            try { return TimeZoneInfo.FindSystemTimeZoneById(win); } catch { return null; }
        }
    }

    public static string Name(string id) =>
        Catalog.FirstOrDefault(z => z.Id == id)?.Name ?? id.Split('/').Last().Replace('_', ' ');

    /// <summary>Разница с местным временем: «+5 ч», «−3,5 ч», «так же».</summary>
    public static string Offset(string id, DateTime utcNow)
    {
        var zone = Find(id);
        if (zone == null) return "";
        var diff = (zone.GetUtcOffset(utcNow) - TimeZoneInfo.Local.GetUtcOffset(utcNow)).TotalHours;
        if (Math.Abs(diff) < 0.01) return L.T("так же");
        return L.F("{0} ч", (diff > 0 ? "+" : "−") + Num.Local(Math.Abs(diff), 1));
    }

    /// <summary>Час в городе для каждого из 24 ваших часов: по ним рисуется полоса «рабочее время там».</summary>
    public static int[] HoursThere(string id, DateTime localDay)
    {
        var zone = Find(id) ?? TimeZoneInfo.Local;
        var result = new int[24];
        for (var h = 0; h < 24; h++)
        {
            var local = localDay.Date.AddHours(h);
            var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local);
            result[h] = TimeZoneInfo.ConvertTimeFromUtc(utc, zone).Hour;
        }
        return result;
    }
}
