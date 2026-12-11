using Visor.Core;

namespace Visor.Core.Tests;

public sealed class TimeStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "visor-tests-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private string FilePath => Path.Combine(_dir, "timer.json");
    private TimeStore Make(string? path = null) => new(path, () => _now);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(59.2, "01:00")]
    [InlineData(1500, "25:00")]
    [InlineData(3900, "1:05:00")]
    [InlineData(-5, "00:00")]
    public void ClockFormat(double seconds, string expected) => Assert.Equal(expected, TimeFormat.Clock(seconds));

    [Fact]
    public void CountsDown()
    {
        var store = Make();
        store.Start(25 * 60, "Фокус");
        Assert.True(store.IsRunning);
        _now = _now.AddMinutes(10);
        Assert.Equal(15 * 60, store.Remaining(_now), 3);
        Assert.False(store.Tick());
    }

    [Fact]
    public void IgnoresZeroLength()
    {
        var store = Make();
        store.Start(0, "x");
        Assert.Null(store.Countdown);
    }

    [Fact]
    public void PauseFreezesAndResumeContinues()
    {
        var store = Make();
        store.Start(600, "Таймер");
        _now = _now.AddSeconds(100);
        store.Pause();
        Assert.True(store.IsPaused);
        _now = _now.AddHours(1);
        Assert.Equal(500, store.Remaining(_now), 3);
        Assert.False(store.Tick());
        store.Resume();
        _now = _now.AddSeconds(200);
        Assert.Equal(300, store.Remaining(_now), 3);
    }

    [Fact]
    public void FinishesOnceAndStaysUntilReset()
    {
        var store = Make();
        var finished = 0;
        store.Finished += () => finished++;
        store.Start(60, "Таймер");
        _now = _now.AddSeconds(61);
        Assert.True(store.Tick());
        Assert.False(store.Tick());
        Assert.Equal(1, finished);
        Assert.True(store.IsFinished);
        Assert.Equal(0, store.Remaining(_now));
        _now = _now.AddMinutes(30);
        Assert.True(store.IsFinished); // «Время вышло» не исчезает само
        store.Reset();
        Assert.Null(store.Countdown);
    }

    [Fact]
    public void WarnsInLastFiveMinutes()
    {
        var store = Make();
        store.Start(600, "Таймер");
        Assert.False(store.IsWarning(_now));
        _now = _now.AddSeconds(301);
        Assert.True(store.IsWarning(_now));
        _now = _now.AddSeconds(400);
        store.Tick();
        Assert.False(store.IsWarning(_now));
    }

    [Fact]
    public void RunningTimerSurvivesRestart()
    {
        var store = Make(FilePath);
        store.Start(600, "Фокус");
        _now = _now.AddSeconds(120);

        var again = Make(FilePath);
        Assert.True(again.IsRunning);
        Assert.Equal("Фокус", again.Countdown!.Label);
        Assert.Equal(480, again.Remaining(_now), 3);
    }

    [Fact]
    public void PausedTimerSurvivesRestart()
    {
        var store = Make(FilePath);
        store.Start(600, "Фокус");
        _now = _now.AddSeconds(60);
        store.Pause();
        _now = _now.AddDays(1);

        var again = Make(FilePath);
        Assert.True(again.IsPaused);
        Assert.Equal(540, again.Remaining(_now), 3);
    }

    [Fact]
    public void TimerThatEndedWhileClosedIsDropped()
    {
        var store = Make(FilePath);
        store.Start(60, "Таймер");
        _now = _now.AddMinutes(5);

        var again = Make(FilePath);
        Assert.Null(again.Countdown);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void FinishedTimerKeptForTwoMinutesAfterRestart()
    {
        var store = Make(FilePath);
        store.Start(60, "Таймер");
        _now = _now.AddSeconds(60);
        store.Tick();

        _now = _now.AddSeconds(90);
        Assert.True(Make(FilePath).IsFinished);
        _now = _now.AddSeconds(60);
        Assert.Null(Make(FilePath).Countdown);
    }

    [Fact]
    public void ResetDeletesFile()
    {
        var store = Make(FilePath);
        store.Start(60, "Таймер");
        Assert.True(File.Exists(FilePath));
        store.Reset();
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void BrokenFileIsIgnored()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");
        Assert.Null(Make(FilePath).Countdown);
    }

    [Fact]
    public void ChangedFiresOnEveryAction()
    {
        var store = Make();
        var changes = 0;
        store.Changed += () => changes++;
        store.Start(60, "x");
        store.Pause();
        store.Resume();
        store.Reset();
        Assert.Equal(4, changes);
    }
}
