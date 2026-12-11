using System.Globalization;
using System.Text.Json;

namespace Visor.Core;

/// <summary>Обратный отсчёт. Идёт (EndAt), стоит на паузе (PausedRemaining) или закончился (FinishedAt).</summary>
public sealed record Countdown(
    double Total,
    string Label,
    DateTimeOffset? EndAt = null,
    double? PausedRemaining = null,
    DateTimeOffset? FinishedAt = null);

public static class TimeFormat
{
    /// <summary>18:42 или 1:05:00.</summary>
    public static string Clock(double seconds)
    {
        var total = (int)Math.Max(0, Math.Ceiling(seconds));
        int hours = total / 3600, minutes = total % 3600 / 60, secs = total % 60;
        return hours > 0
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", hours, minutes, secs)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minutes, secs);
    }
}

/// <summary>Таймер и Pomodoro. Идущий таймер переживает перезапуск приложения.</summary>
public sealed class TimeStore
{
    /// <summary>Закончившийся таймер после перезапуска остаётся на виду две минуты.</summary>
    public static readonly TimeSpan FinishedLifetime = TimeSpan.FromSeconds(120);
    /// <summary>За столько секунд до конца кольцо становится янтарным.</summary>
    public const double WarnBefore = 300;

    private readonly string? _path;
    private readonly Func<DateTimeOffset> _clock;

    public Countdown? Countdown { get; private set; }

    /// <summary>Любое изменение состояния.</summary>
    public event Action? Changed;
    /// <summary>Время вышло: пора звонить.</summary>
    public event Action? Finished;

    /// <param name="path">Файл для сохранения таймера; null — не сохранять.</param>
    /// <param name="clock">Через подмену часов тесты проверяют время без ожидания.</param>
    public TimeStore(string? path, Func<DateTimeOffset>? clock = null)
    {
        _path = path;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Restore();
    }

    public bool IsRunning => Countdown?.EndAt != null;
    public bool IsPaused => Countdown?.PausedRemaining != null;
    public bool IsFinished => Countdown?.FinishedAt != null;

    public double Remaining(DateTimeOffset now)
    {
        if (Countdown is not { } c) return 0;
        if (c.FinishedAt != null) return 0;
        if (c.EndAt is { } end) return Math.Max(0, (end - now).TotalSeconds);
        return c.PausedRemaining ?? c.Total;
    }

    /// <summary>В последние 5 минут идущего отсчёта.</summary>
    public bool IsWarning(DateTimeOffset now) => Countdown != null && !IsFinished && Remaining(now) < WarnBefore;

    public void Start(double seconds, string label)
    {
        if (seconds <= 0) return;
        Countdown = new Countdown(seconds, label, EndAt: _clock().AddSeconds(seconds));
        Commit();
    }

    public void Pause()
    {
        if (Countdown is not { EndAt: not null } c) return;
        Countdown = c with { PausedRemaining = Remaining(_clock()), EndAt = null };
        Commit();
    }

    public void Resume()
    {
        if (Countdown is not { PausedRemaining: { } left } c) return;
        Countdown = c with { EndAt = _clock().AddSeconds(left), PausedRemaining = null };
        Commit();
    }

    public void Reset()
    {
        if (Countdown == null) return;
        Countdown = null;
        Commit();
    }

    /// <summary>Вызывается по таймеру интерфейса. Возвращает true, если отсчёт только что закончился.</summary>
    public bool Tick()
    {
        if (Countdown is not { EndAt: { } end } c) return false;
        var now = _clock();
        if (now < end) return false;
        Countdown = c with { EndAt = null, FinishedAt = now };
        Commit();
        Finished?.Invoke();
        return true;
    }

    private void Commit()
    {
        Save();
        Changed?.Invoke();
    }

    // Хранение

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private void Save()
    {
        if (_path == null) return;
        try
        {
            if (Countdown == null) { File.Delete(_path); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(Countdown, Json));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>После перезапуска идущий таймер продолжается. Тот, что закончился, пока приложение было закрыто, молча убирается.</summary>
    private void Restore()
    {
        if (_path == null || !File.Exists(_path)) return;
        Countdown? saved;
        try { saved = JsonSerializer.Deserialize<Countdown>(File.ReadAllText(_path)); }
        catch (Exception e) when (e is JsonException or IOException) { saved = null; }
        if (saved == null) return;

        var now = _clock();
        if (saved.EndAt is { } end)
        {
            if (end <= now) { Drop(); return; }
        }
        else if (saved.FinishedAt is { } finished)
        {
            if (now - finished >= FinishedLifetime) { Drop(); return; }
        }
        Countdown = saved;

        void Drop()
        {
            try { File.Delete(_path!); } catch (IOException) { }
        }
    }
}
