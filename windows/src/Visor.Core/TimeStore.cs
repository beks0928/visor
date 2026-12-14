using System.Globalization;
using System.Text.Json;

namespace Visor.Core;

/// <summary>Обратный отсчёт. Идёт (EndAt), стоит на паузе (PausedRemaining) или закончился (FinishedAt).</summary>
public sealed record Countdown(
    double Total,
    string Label,
    DateTimeOffset? EndAt = null,
    double? PausedRemaining = null,
    DateTimeOffset? FinishedAt = null,
    // Откуда запущен: Pomodoro или Timer. null у таймеров прежних версий и из команды visor.
    string? Kind = null,
    // Круги: сколько прошло за каждый, по порядку.
    double[]? Laps = null);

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

    /// <summary>Для таблетки: без ведущего нуля у минут (3:10, а не 03:10).</summary>
    public static string Short(double seconds)
    {
        var text = Clock(seconds);
        return text.Length == 5 && text[0] == '0' ? text[1..] : text;
    }
}

/// <summary>Набор времени с клавиатуры на круге таймера (как на Mac). Нажали на минуты или секунды — цифры идут в это поле,
/// две цифры минут сами переводят к секундам. Нажали на круг — время набирается целиком, цифры въезжают справа
/// (1-3-0 — это 1:30, лишние секунды переходят в минуты: 0-9-0 — тоже 1:30).</summary>
public sealed class DialInput
{
    public enum Field { Minutes, Seconds, Whole }

    public Field? Mode { get; private set; }
    private string _buffer = "";

    public void Begin(Field field)
    {
        Mode = field;
        _buffer = "";
    }

    public void End() => Mode = null;

    /// <summary>Перейти к другому полю (стрелки, Tab).</summary>
    public void Switch(Field field)
    {
        if (Mode is Field.Minutes or Field.Seconds) Begin(field);
    }

    public int Type(char digit, int seconds)
    {
        if (Mode is not { } mode || digit < '0' || digit > '9') return seconds;
        int m = seconds / 60, s = seconds % 60;
        if (mode == Field.Whole)
        {
            _buffer = (_buffer + digit).TrimStart('0');
            if (_buffer.Length > 4) _buffer = _buffer[^4..];
            return Whole();
        }
        _buffer = (_buffer + digit) is var b && b.Length > 2 ? b[^2..] : _buffer + digit;
        var n = int.Parse(_buffer, CultureInfo.InvariantCulture);
        var result = mode == Field.Minutes ? Math.Min(99, n) * 60 + s : m * 60 + Math.Min(59, n);
        if (mode == Field.Minutes && _buffer.Length == 2) Begin(Field.Seconds);
        return result;
    }

    public int Back(int seconds)
    {
        if (Mode is not { } mode) return seconds;
        if (_buffer.Length > 0) _buffer = _buffer[..^1];
        if (mode == Field.Whole) return Whole();
        int m = seconds / 60, s = seconds % 60;
        var n = _buffer.Length == 0 ? 0 : int.Parse(_buffer, CultureInfo.InvariantCulture);
        return mode == Field.Minutes ? n * 60 + s : m * 60 + n;
    }

    private int Whole()
    {
        var d = _buffer.PadLeft(4, '0');
        return Math.Min(TimeDialRules.Max, int.Parse(d[..2], CultureInfo.InvariantCulture) * 60 + int.Parse(d[2..], CultureInfo.InvariantCulture));
    }
}

public static class TimeDialRules
{
    /// <summary>Наибольшее время на круге: 99:59.</summary>
    public const int Max = 99 * 60 + 59;

    /// <summary>Шаг барабана: минуты 0…99 и секунды 0…59 крутятся по кругу, вторая часть не меняется.</summary>
    public static int Roll(int seconds, bool minutes, int delta)
    {
        int m = seconds / 60, s = seconds % 60;
        return minutes ? ((m + delta) % 100 + 100) % 100 * 60 + s : m * 60 + ((s + delta) % 60 + 60) % 60;
    }
}

/// <summary>Таймер и Pomodoro. Идущий таймер переживает перезапуск приложения.</summary>
public sealed class TimeStore
{
    /// <summary>Закончившийся таймер после перезапуска остаётся на виду две минуты.</summary>
    public static readonly TimeSpan FinishedLifetime = TimeSpan.FromSeconds(120);
    /// <summary>За столько секунд до конца кольцо становится янтарным: последние 5% времени,
    /// у таймеров от часа — последние 1,5%.</summary>
    public static double WarnBefore(double total) => total * (total >= 3600 ? 0.015 : 0.05);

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

    /// <summary>В янтарном хвосте идущего отсчёта, см. <see cref="WarnBefore"/>.</summary>
    public bool IsWarning(DateTimeOffset now) => Countdown is { } c && !IsFinished && Remaining(now) < WarnBefore(c.Total);

    public void Start(double seconds, string label, TimeSub? kind = null)
    {
        if (seconds <= 0) return;
        Countdown = new Countdown(seconds, label, EndAt: _clock().AddSeconds(seconds), Kind: kind?.ToString());
        Commit();
    }

    /// <summary>«Повторить»: тот же таймер с начала.</summary>
    public void Again()
    {
        if (Countdown is not { } c) return;
        Start(c.Total, c.Label, Enum.TryParse<TimeSub>(c.Kind, out var kind) ? kind : null);
    }

    /// <summary>Круг: сколько прошло с прошлого круга (или со старта). Таймер идёт дальше.</summary>
    public void Lap()
    {
        if (Countdown is not { } c || c.FinishedAt != null) return;
        var passed = c.Total - Remaining(_clock());
        var done = (c.Laps ?? []).Sum();
        if (passed - done < 0.5) return;
        Countdown = c with { Laps = [.. c.Laps ?? [], passed - done] };
        Commit();
    }

    /// <summary>Подвкладка, где живёт таймер: по тому, откуда запущен, а у прежних по названию.</summary>
    public static TimeSub Sub(Countdown countdown) =>
        Enum.TryParse<TimeSub>(countdown.Kind, out var kind) && kind is TimeSub.Pomodoro or TimeSub.Timer ? kind
        : countdown.Label == "Таймер" || countdown.Label == L.T("Таймер") ? TimeSub.Timer : TimeSub.Pomodoro;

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
