namespace Visor.Core;

/// <summary>Куда отдавать готовый WAV. На Windows это System.Media.SoundPlayer, в тестах — запись в список.</summary>
public interface IWavOutput
{
    void Play(byte[] wav);
    void Stop();
}

/// <summary>Сигнал таймера: «Арфа» по кругу с паузой 0,6 с, громче и громче, пока его не выключат (Stop).
/// Громкость зашита прямо в отсчёты каждого круга, поэтому нарастание плавное и внутри одного звука.</summary>
public sealed class AlarmLoop
{
    /// <summary>Сколько секунд громкость растёт до максимума.</summary>
    public const double Ramp = 40;
    public static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(600);

    private readonly IWavOutput _output;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _cts;

    public AlarmLoop(IWavOutput output, Func<DateTimeOffset>? clock = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _output = output;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Громкость из настроек, 0…1. Сигнал начинает с 60 % от неё.</summary>
    public double Volume { get; set; } = 1.0;

    public bool Ringing { get; private set; }
    public event Action? RingingChanged;

    /// <summary>Задача текущего круга (для тестов).</summary>
    public Task? Running { get; private set; }

    /// <summary>Громкость сигнала через elapsed секунд: от 60 % громкости из настроек до полной, плавно.</summary>
    public static double Level(double elapsed, double volume)
    {
        var start = Math.Min(1, Math.Max(0.05, volume * 0.6));
        return Math.Min(1, start + (1 - start) * Math.Max(0, elapsed) / Ramp);
    }

    /// <summary>Один круг сигнала: каждый отсчёт умножен на громкость в свой момент времени.</summary>
    public static byte[] RenderCycle(double[] samples, int rate, double startElapsed, double volume)
    {
        var scaled = new double[samples.Length];
        for (var i = 0; i < samples.Length; i++)
            scaled[i] = samples[i] * Level(startElapsed + (double)i / rate, volume);
        return Wav.Encode(scaled, rate);
    }

    public void Start()
    {
        Stop();
        SetRinging(true);
        _cts = new CancellationTokenSource();
        Running = Run(_cts.Token);
    }

    public void Stop()
    {
        if (_cts != null)
        {
            _cts.Cancel();
            _cts = null;
            _output.Stop();
        }
        SetRinging(false);
    }

    private async Task Run(CancellationToken token)
    {
        var samples = Harp.Samples();
        var length = TimeSpan.FromSeconds((double)samples.Length / Harp.Rate);
        var started = _clock();
        while (!token.IsCancellationRequested)
        {
            var elapsed = (_clock() - started).TotalSeconds;
            _output.Play(RenderCycle(samples, Harp.Rate, elapsed, Volume));
            try { await _delay(length + Gap, token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private void SetRinging(bool value)
    {
        if (Ringing == value) return;
        Ringing = value;
        RingingChanged?.Invoke();
    }
}
