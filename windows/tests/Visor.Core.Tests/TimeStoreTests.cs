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
    public void WarnsInLastShareOfTime()
    {
        // До часа — последние 5% (у 10 минут это 30 секунд).
        var store = Make();
        store.Start(600, "Таймер");
        Assert.False(store.IsWarning(_now));
        _now = _now.AddSeconds(569);
        Assert.False(store.IsWarning(_now));
        _now = _now.AddSeconds(2);
        Assert.True(store.IsWarning(_now));
        _now = _now.AddSeconds(400);
        store.Tick();
        Assert.False(store.IsWarning(_now));
    }

    [Theory]
    [InlineData(600, 30)]
    [InlineData(1500, 75)]
    [InlineData(3540, 177)]
    [InlineData(3600, 54)]
    [InlineData(7200, 108)]
    public void WarnShareDropsFromAnHour(double total, double expected) =>
        Assert.Equal(expected, TimeStore.WarnBefore(total), 6);

    [Fact]
    public void LongTimerWarnsInLastOneAndHalfPercent()
    {
        // От часа — последние 1,5%: у двух часов это 108 секунд, а не 360.
        var store = Make();
        store.Start(7200, "Таймер");
        _now = _now.AddSeconds(7200 - 109);
        Assert.False(store.IsWarning(_now));
        _now = _now.AddSeconds(2);
        Assert.True(store.IsWarning(_now));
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

    [Fact]
    public void LapsAgainAndWhereTheTimerLives()
    {
        var now = DateTimeOffset.UtcNow;
        var store = new TimeStore(null, () => now);
        store.Start(90, "Таймер", TimeSub.Timer);
        now = now.AddSeconds(20);
        store.Lap();
        now = now.AddSeconds(15);
        store.Lap();
        store.Lap();
        Assert.Equal([20.0, 15.0], store.Countdown!.Laps!);
        Assert.Equal(TimeSub.Timer, TimeStore.Sub(store.Countdown!));
        now = now.AddSeconds(10);
        store.Again();
        Assert.Null(store.Countdown!.Laps);
        Assert.Equal(90, store.Remaining(now), 3);
        Assert.Equal(TimeSub.Pomodoro, TimeStore.Sub(new Countdown(60, "Фокус")));
        Assert.Equal(TimeSub.Pomodoro, TimeStore.Sub(new Countdown(60, "Свой", Kind: "Pomodoro")));
        Assert.Equal("3:10", TimeFormat.Short(190));
        Assert.Equal("18:42", TimeFormat.Short(1122));
        Assert.Equal("1:10:10", TimeFormat.Short(4210));
    }

    [Fact]
    public void DialTyping()
    {
        var input = new DialInput();
        // Поле минут: две цифры, потом само переходит к секундам.
        input.Begin(DialInput.Field.Minutes);
        var v = input.Type('1', 25 * 60 + 30);
        Assert.Equal(1 * 60 + 30, v);
        v = input.Type('2', v);
        Assert.Equal(12 * 60 + 30, v);
        Assert.Equal(DialInput.Field.Seconds, input.Mode);
        v = input.Type('7', v);
        v = input.Type('5', v);
        Assert.Equal(12 * 60 + 59, v);
        // Время целиком: цифры въезжают справа, лишние секунды переходят в минуты.
        input.Begin(DialInput.Field.Whole);
        v = input.Type('1', 0);
        v = input.Type('3', v);
        v = input.Type('0', v);
        Assert.Equal(90, v);
        v = input.Back(v);
        Assert.Equal(13, v);
        input.Begin(DialInput.Field.Whole);
        v = input.Type('9', 0);
        v = input.Type('0', v);
        Assert.Equal(90, v);
        // Барабаны крутятся по кругу.
        Assert.Equal(25 * 60 + 59, TimeDialRules.Roll(25 * 60, minutes: false, -1));
        Assert.Equal(99 * 60, TimeDialRules.Roll(0, minutes: true, -1));
        Assert.Equal(26 * 60 + 5, TimeDialRules.Roll(25 * 60 + 5, minutes: true, 1));
    }
}
