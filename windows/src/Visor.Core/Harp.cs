namespace Visor.Core;

/// <summary>Звук таймера «Арфа», как в Mac-версии: четыре щипка струны ре-фа♯-ля-ре (алгоритм Карплуса–Стронга).
/// Громкость выровнена не по пику, а по самым громким 300 мс (−10 дБ), пики мягко скруглены (tanh) не выше −1 дБ.</summary>
public static class Harp
{
    public const int Rate = 44100;

    private static double[]? _cached;

    /// <summary>Отсчёты −1…1, моно, 44,1 кГц, 2,3 с. Одинаковые от запуска к запуску.</summary>
    public static double[] Samples() => _cached ??= Synthesize();

    private static double[] Synthesize()
    {
        const double rate = Rate;
        (double frequency, double start, double duration)[] notes =
            [(587.33, 0, 1.6), (739.99, 0.11, 1.6), (880.0, 0.22, 1.6), (1174.66, 0.33, 2.0)];
        var samples = new double[(int)(2.3 * rate)];
        for (var index = 0; index < notes.Length; index++)
        {
            var note = notes[index];
            var period = (int)(rate / note.frequency);
            // Начальный шум струны: свой для каждой ноты, но одинаковый от запуска к запуску.
            var seed = unchecked((ulong)(index + 1) * 0x9E3779B97F4A7C15UL);
            var buffer = new double[period];
            for (var k = 0; k < period; k++)
            {
                seed = unchecked(seed * 6364136223846793005UL + 1442695040888963407UL);
                buffer[k] = (double)(seed >> 11) / (1UL << 53) * 2 - 1;
            }
            var begin = (int)(note.start * rate);
            var count = (int)(note.duration * rate);
            for (var i = 0; i < count && begin + i < samples.Length; i++)
            {
                var j = i % period;
                var attack = Math.Min(1, i / rate / 0.002);
                samples[begin + i] += buffer[j] * attack;
                buffer[j] = 0.996 * 0.5 * (buffer[j] + buffer[(j + 1) % period]);
            }
        }

        var mean = samples.Average();
        for (var i = 0; i < samples.Length; i++) samples[i] -= mean;
        var tail = (int)(0.08 * rate);
        for (var i = 0; i < tail; i++) samples[samples.Length - tail + i] *= 1 - (double)i / tail;

        var window = (int)(0.3 * rate);
        double target = Math.Pow(10, -10.0 / 20), ceiling = Math.Pow(10, -1.0 / 20);
        for (var pass = 0; pass < 4; pass++)
        {
            var gain = target / Math.Max(Loudest(samples, window), 0.0001);
            for (var i = 0; i < samples.Length; i++) samples[i] = ceiling * Math.Tanh(samples[i] * gain / ceiling);
        }
        return samples;
    }

    /// <summary>Громкость (RMS) самого громкого окна, шаг четверть окна.</summary>
    public static double Loudest(double[] x, int window)
    {
        var best = 0.0;
        for (var start = 0; start < x.Length - window; start += window / 4)
        {
            var sum = 0.0;
            for (var i = start; i < start + window; i++) sum += x[i] * x[i];
            best = Math.Max(best, Math.Sqrt(sum / window));
        }
        return best;
    }
}

public static class Wav
{
    /// <summary>16-битный моно WAV из отсчётов в диапазоне −1…1.</summary>
    public static byte[] Encode(IReadOnlyList<double> samples, int rate)
    {
        var dataBytes = samples.Count * 2;
        using var stream = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36 + dataBytes);
        w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataBytes);
        foreach (var s in samples) w.Write((short)(Math.Clamp(s, -1, 1) * short.MaxValue));
        w.Flush();
        return stream.ToArray();
    }
}
