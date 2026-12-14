using Visor.Core;

namespace Visor.Core.Tests;

public sealed class IslandTests
{
    [Theory]
    [InlineData(IslandLook.Eye, true, false, "Только глазик")]
    [InlineData(IslandLook.Pill, false, true, "Только таблетка")]
    [InlineData(IslandLook.Both, true, true, "Глазик и таблетка")]
    public void LookControlsWhatIsVisible(IslandLook look, bool eye, bool pill, string title)
    {
        Assert.Equal(eye, look.ShowsEye());
        Assert.Equal(pill, look.ShowsPill());
        Assert.Equal(title, look.Title());
    }

    [Fact]
    public void PupilLooksAtCursorWithinReach()
    {
        var (x, y) = EyeMath.Offset(1000, 0, 0, 0);
        Assert.Equal(3.2, x, 6);
        Assert.Equal(0, y, 6);

        (x, y) = EyeMath.Offset(0, 500, 0, 0); // курсор ниже: зрачок вниз
        Assert.Equal(0, x, 6);
        Assert.Equal(3.2, y, 6);

        (x, _) = EyeMath.Offset(7, 0, 0, 0); // близко: зрачок сдвигается меньше
        Assert.Equal(0.5, x, 6);

        (x, y) = EyeMath.Offset(0, 0, 0, 0); // курсор в центре: без деления на ноль
        Assert.Equal(0, x);
        Assert.Equal(0, y);

        (x, y) = EyeMath.Offset(-300, -400, 0, 0);
        Assert.Equal(3.2, Math.Sqrt(x * x + y * y), 6);
    }

    [Fact]
    public void TimerPillShowsWarningAndDone()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var store = new TimeStore(null, () => now);
        // 55 минут: янтарный хвост — последние 5%, 165 секунд.
        store.Start(3300, "Фокус");
        now = now.AddSeconds(3150);
        var pill = Pills.Items(new PillInputs(now, DateTime.Now, store), new HashSet<string>()).Single(p => p.Kind == PillKind.Timer);
        // Без ведущего нуля у минут, как на Mac.
        Assert.Equal("2:30", pill.Text);
        Assert.Equal(150.0 / 3300, pill.Fraction, 6);
        Assert.True(pill.Warn);
        store.Pause();
        Assert.True(Pills.Items(new PillInputs(now, DateTime.Now, store), new HashSet<string>()).Single(p => p.Kind == PillKind.Timer).Dim);
        store.Resume();
        now = now.AddSeconds(200);
        store.Tick();
        pill = Pills.Items(new PillInputs(now, DateTime.Now, store), new HashSet<string>()).Single(p => p.Kind == PillKind.Timer);
        Assert.Equal("готово", pill.Text);
        Assert.False(pill.Warn);
    }
}
