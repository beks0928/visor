namespace Visor.Core;

public enum SoundEvent { Finish, Approval, Error, Timer }

public static class SoundEventInfo
{
    public static readonly SoundEvent[] All = [SoundEvent.Finish, SoundEvent.Approval, SoundEvent.Error, SoundEvent.Timer];

    public static string Key(this SoundEvent e) => e.ToString().ToLowerInvariant();

    public static string Title(this SoundEvent e) => e switch
    {
        SoundEvent.Finish => "Агент закончил работу",
        SoundEvent.Approval => "Агенту нужен ответ",
        SoundEvent.Error => "Ошибка",
        _ => "Таймер закончился",
    };

    public static string KindName(this SoundEvent e) => e switch
    {
        SoundEvent.Finish => "Колокольчик",
        SoundEvent.Approval => "Два тона",
        SoundEvent.Error => "Низкий",
        _ => "Арфа",
    };
}

/// <summary>Звуки событий синтезируются в коде, как в Mac-версии. Файл finish.wav, approval.wav, error.wav или timer.wav
/// в папке Sounds заменяет встроенный звук.</summary>
public static class Synth
{
    private readonly record struct Note(double Frequency, double Duration, double Start);

    private static readonly Dictionary<SoundEvent, byte[]> Cache = new();

    public static byte[] Wav(SoundEvent e)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(e, out var data)) return data;
            data = e switch
            {
                // восходящий колокольчик
                SoundEvent.Finish => Notes([new(659.25, 0.5, 0), new(880.0, 0.5, 0.13), new(1108.7, 0.9, 0.26)], triangle: false),
                // два одинаковых тона
                SoundEvent.Approval => Notes([new(783.99, 0.3, 0), new(783.99, 0.4, 0.18)], triangle: false),
                // нисходящий низкий
                SoundEvent.Error => Notes([new(246.94, 0.4, 0), new(185.0, 0.7, 0.22)], triangle: true),
                _ => Core.Wav.Encode(Harp.Samples(), Harp.Rate),
            };
            Cache[e] = data;
            return data;
        }
    }

    private static byte[] Notes(Note[] notes, bool triangle)
    {
        const double rate = 44100.0;
        var total = notes.Max(n => n.Start + n.Duration) + 0.05;
        var samples = new double[(int)(total * rate)];
        foreach (var note in notes)
        {
            var begin = (int)(note.Start * rate);
            var count = (int)(note.Duration * rate);
            for (var i = 0; i < count && begin + i < samples.Length; i++)
            {
                var t = i / rate;
                var attack = Math.Min(1, t / 0.008);
                var decay = Math.Exp(-t * 5.5 / note.Duration);
                var phase = 2 * Math.PI * note.Frequency * t;
                var tone = triangle ? 2 / Math.PI * Math.Asin(Math.Sin(phase))
                    : Math.Sin(phase) + 0.3 * Math.Sin(2 * phase) + 0.08 * Math.Sin(3 * phase);
                samples[begin + i] += tone * attack * decay;
            }
        }
        var peak = Math.Max(samples.Max(Math.Abs), 0.0001);
        return Core.Wav.Encode(samples.Select(s => s / peak * 0.8).ToArray(), (int)rate);
    }

    /// <summary>WAV с другой громкостью: на Windows громкость звука удобнее зашить в отсчёты.</summary>
    public static byte[] Scaled(byte[] wav, double gain)
    {
        if (Math.Abs(gain - 1) < 0.001 || wav.Length < 44) return wav;
        var copy = (byte[])wav.Clone();
        for (var i = 44; i + 1 < copy.Length; i += 2)
        {
            var value = (short)(copy[i] | copy[i + 1] << 8);
            var scaled = (short)Math.Clamp(value * gain, short.MinValue, short.MaxValue);
            copy[i] = (byte)(scaled & 0xFF);
            copy[i + 1] = (byte)(scaled >> 8 & 0xFF);
        }
        return copy;
    }
}

/// <summary>Настройки звука и правило «играть или нет»: без звука, тихие часы, кнопка «Проверить».</summary>
public sealed class SoundSettings
{
    private readonly Defaults _d;

    public SoundSettings(Defaults defaults)
    {
        _d = defaults;
        Volume = _d.Double("sound.volume") ?? 0.6;
        QuietHoursEnabled = _d.Bool("sound.quiet.enabled") ?? false;
        QuietStart = _d.Int("sound.quiet.start") ?? 8 * 60;
        QuietEnd = _d.Int("sound.quiet.end") ?? 15 * 60;
        Muted = _d.Bool("island.muted") ?? false;
        SkipWhenTerminalFocused = _d.Bool("sound.skipTerminalFocused") ?? false;
    }

    /// <summary>Не играть звуки агентов, пока на переднем плане терминал: вы и так смотрите на агента.</summary>
    public bool SkipWhenTerminalFocused { get; private set; }

    public void SetSkipWhenTerminalFocused(bool on) { SkipWhenTerminalFocused = on; _d.Set("sound.skipTerminalFocused", on); Changed?.Invoke(); }

    /// <summary>Программы-терминалы Windows по имени процесса.</summary>
    public static readonly HashSet<string> Terminals = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsTerminal", "cmd", "powershell", "pwsh", "conhost", "OpenConsole", "wezterm-gui", "alacritty", "mintty", "Hyper", "Tabby", "warp",
    };

    public static bool IsTerminal(string? processName) => processName != null && Terminals.Contains(processName);

    public double Volume { get; private set; }
    public bool QuietHoursEnabled { get; private set; }
    public int QuietStart { get; private set; }
    public int QuietEnd { get; private set; }
    public bool Muted { get; private set; }

    public event Action? Changed;

    public void SetVolume(double v) { Volume = Math.Clamp(v, 0, 1); _d.Set("sound.volume", Volume); Changed?.Invoke(); }
    public void SetQuietHours(bool on) { QuietHoursEnabled = on; _d.Set("sound.quiet.enabled", on); Changed?.Invoke(); }
    public void SetQuietStart(int minutes) { QuietStart = minutes; _d.Set("sound.quiet.start", minutes); Changed?.Invoke(); }
    public void SetQuietEnd(int minutes) { QuietEnd = minutes; _d.Set("sound.quiet.end", minutes); Changed?.Invoke(); }
    public void SetMuted(bool on) { Muted = on; _d.Set("island.muted", on); Changed?.Invoke(); }

    /// <summary>Интервал может идти через полночь: 22:00–07:00.</summary>
    public static bool IsQuiet(int nowMinutes, int start, int end) =>
        start <= end ? nowMinutes >= start && nowMinutes < end : nowMinutes >= start || nowMinutes < end;

    /// <summary>preview — кнопка «Проверить»: играет всегда, кроме выключенного звука.</summary>
    public bool ShouldPlay(DateTime localNow, bool preview, bool terminalFocused = false)
    {
        if (Muted) return false;
        if (preview) return true;
        if (SkipWhenTerminalFocused && terminalFocused) return false;
        return !(QuietHoursEnabled && IsQuiet(localNow.Hour * 60 + localNow.Minute, QuietStart, QuietEnd));
    }
}
