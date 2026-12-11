using Visor.Core;

namespace Visor.Core.Tests;

public sealed class SoundTests
{
    [Fact]
    public void HarpIsDeterministicAndShaped()
    {
        var a = Harp.Samples();
        Assert.Equal((int)(2.3 * Harp.Rate), a.Length);
        // Пики не выше −1 дБ.
        var ceiling = Math.Pow(10, -1.0 / 20);
        Assert.All(a, s => Assert.True(Math.Abs(s) <= ceiling + 1e-9));
        // Самые громкие 300 мс около −10 дБ.
        var loudest = Harp.Loudest(a, (int)(0.3 * Harp.Rate));
        Assert.InRange(20 * Math.Log10(loudest), -11.5, -8.5);
        // Хвост затихает к нулю, щелчка в конце нет.
        Assert.True(Math.Abs(a[^1]) < 0.01);
    }

    [Fact]
    public void WavHeaderIsValid()
    {
        var wav = Wav.Encode([0.0, 0.5, -0.5, 1.0, -2.0], 44100);
        Assert.Equal(44 + 10, wav.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(44100, BitConverter.ToInt32(wav, 24));
        Assert.Equal(16, BitConverter.ToInt16(wav, 34));
        Assert.Equal(10, BitConverter.ToInt32(wav, 40));
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(wav, 44 + 6));
        Assert.Equal(-short.MaxValue, BitConverter.ToInt16(wav, 44 + 8)); // −2 обрезано до −1
    }

    [Theory]
    [InlineData(0, 1.0, 0.6)]
    [InlineData(20, 1.0, 0.8)]
    [InlineData(40, 1.0, 1.0)]
    [InlineData(120, 1.0, 1.0)]
    [InlineData(-3, 1.0, 0.6)]
    [InlineData(0, 0.5, 0.3)]
    [InlineData(0, 0.0, 0.05)]
    public void AlarmLevelRampsFromSixtyPercentToMax(double elapsed, double volume, double expected) =>
        Assert.Equal(expected, AlarmLoop.Level(elapsed, volume), 6);

    [Fact]
    public void AlarmLevelNeverDecreases()
    {
        var previous = 0.0;
        for (var t = 0.0; t <= 60; t += 0.5)
        {
            var level = AlarmLoop.Level(t, 0.8);
            Assert.True(level >= previous);
            previous = level;
        }
    }

    [Fact]
    public void RenderedCycleGetsLouderInside()
    {
        var samples = Enumerable.Repeat(0.5, Harp.Rate).ToArray(); // 1 с постоянного сигнала
        var wav = AlarmLoop.RenderCycle(samples, Harp.Rate, 0, 1.0);
        var first = BitConverter.ToInt16(wav, 44);
        var last = BitConverter.ToInt16(wav, wav.Length - 2);
        Assert.Equal((short)(0.5 * 0.6 * short.MaxValue), first);
        Assert.True(last > first);
    }

    private sealed class FakeOutput : IWavOutput
    {
        public List<byte[]> Played { get; } = [];
        public int Stops { get; private set; }
        public void Play(byte[] wav) => Played.Add(wav);
        public void Stop() => Stops++;
    }

    /// <summary>Пиковая амплитуда круга.</summary>
    private static int Peak(byte[] wav)
    {
        var peak = 0;
        for (var i = 44; i < wav.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(wav, i)));
        return peak;
    }

    [Fact]
    public void AlarmRepeatsLouderUntilStopped()
    {
        var output = new FakeOutput();
        var now = DateTimeOffset.UnixEpoch;
        var waits = new List<TimeSpan>();
        AlarmLoop? alarm = null;
        alarm = new AlarmLoop(output, () => now, (span, token) =>
        {
            waits.Add(span);
            now += span;
            if (output.Played.Count == 20) alarm!.Stop();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });

        var ringingChanges = 0;
        alarm.RingingChanged += () => ringingChanges++;
        alarm.Start();

        Assert.Equal(20, output.Played.Count);
        Assert.False(alarm.Ringing);
        Assert.Equal(2, ringingChanges);
        Assert.True(alarm.Running!.IsCompleted);
        Assert.Equal(1, output.Stops);
        // Круг: 2,3 с звука и 0,6 с паузы.
        Assert.All(waits, w => Assert.Equal(2.9, w.TotalSeconds, 3));
        // Громче от круга к кругу, пока не дойдёт до максимума (40 с ≈ 14 кругов), потом ровно.
        var peaks = output.Played.Select(Peak).ToList();
        for (var i = 1; i < peaks.Count; i++) Assert.True(peaks[i] >= peaks[i - 1]);
        Assert.True(peaks[0] < peaks[^1] * 0.75);
        Assert.Equal(peaks[^2], peaks[^1]);
    }

    [Fact]
    public void StartAgainRestartsFromQuiet()
    {
        var output = new FakeOutput();
        var alarm = new AlarmLoop(output, delay: (_, token) => Task.Delay(Timeout.Infinite, token));
        alarm.Start();
        Assert.True(alarm.Ringing);
        alarm.Start();
        Assert.True(alarm.Ringing);
        Assert.Equal(2, output.Played.Count);
        Assert.Equal(Peak(output.Played[0]), Peak(output.Played[1]));
        alarm.Stop();
        Assert.False(alarm.Ringing);
    }

    [Fact]
    public void StopWhenSilentDoesNothing()
    {
        var output = new FakeOutput();
        var alarm = new AlarmLoop(output);
        alarm.Stop();
        Assert.Equal(0, output.Stops);
        Assert.False(alarm.Ringing);
    }
}
