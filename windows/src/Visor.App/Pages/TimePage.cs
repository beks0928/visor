using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Время»: Pomodoro, таймер, секундомер и мировые часы. Переключатель всегда по центру, содержимое в одной сцене.
/// Цифры идут сами: раз в секунду меняется только текст и кольцо, страница не перестраивается (открытый список городов не закрывается).</summary>
internal sealed class TimePage : Page
{
    private static readonly (string Title, int Minutes)[] PomodoroPresets = [("Фокус 25", 25), ("Перерыв 5", 5), ("Урок 40", 40), ("Длинный 15", 15)];
    private static readonly (string Title, int Minutes)[] TimerPresets = [("1 мин", 1), ("5 мин", 5), ("10 мин", 10), ("30 мин", 30)];
    /// <summary>Даты на языке интерфейса.</summary>
    private static System.Globalization.CultureInfo Ru => L.Culture;

    private TimeSub _sub = Enum.TryParse<TimeSub>(S.Defaults.String("time.sub"), out var s) ? s : TimeSub.Pomodoro;
    private int _seconds = 25 * 60;
    private string _label = "Фокус";
    private TextBlock? _stopwatchText;

    public TimeSub Sub => _sub;

    public void Show(TimeSub sub)
    {
        _sub = sub;
        S.Defaults.Set("time.sub", sub.ToString());
        if (sub is TimeSub.Pomodoro or TimeSub.Timer)
        {
            _seconds = sub == TimeSub.Pomodoro ? 25 * 60 : 60;
            _label = sub == TimeSub.Pomodoro ? "Фокус" : "Таймер";
        }
        Refresh();
    }

    public override void Tick() => Refresh();

    /// <summary>Время вышло: красный круг мигает раз в полсекунды.</summary>
    private void Blink()
    {
        if (_alarmRing != null) _alarmRing.Opacity = DateTime.UtcNow.Millisecond < 500 ? 1 : 0.3;
    }

    /// <summary>Сотые секундомера идут каждый кадр, а не раз в секунду.</summary>
    public override void Frame()
    {
        Blink();
        if (_sub == TimeSub.Stopwatch && S.Stopwatch.Running && _stopwatchText is { } text)
            text.Text = Stopwatch.Format(S.Stopwatch.Elapsed(DateTimeOffset.UtcNow));
    }

    public override bool Run(IslandCommand command)
    {
        switch (command)
        {
            case IslandCommand.TimerMain: Main(); return true;
            case IslandCommand.TimerReset: Reset(); return true;
            case IslandCommand.TimerLap: S.Timer.Lap(); return true;
            case IslandCommand.StopwatchToggle: S.Stopwatch.Toggle(); return true;
            case IslandCommand.StopwatchLap: S.Stopwatch.Lap(); return true;
            case IslandCommand.StopwatchReset: S.Stopwatch.Reset(); return true;
            case IslandCommand.SubPrev or IslandCommand.SubNext:
                Show(KeyRouter.Cycle(Enum.GetValues<TimeSub>(), _sub, command == IslandCommand.SubNext ? 1 : -1));
                return true;
            default: return false;
        }
    }

    /// <summary>От чего зависит состав страницы. Сами цифры времени сюда не входят.</summary>
    private string Shape()
    {
        var t = S.Timer;
        return _sub switch
        {
            // Выбранное время и название сюда не входят: их круг выбора меняет на ходу, без перестройки страницы.
            TimeSub.Pomodoro or TimeSub.Timer =>
                $"{_sub}|{t.Countdown?.Label}|{t.Countdown?.Total}|{t.Countdown != null}|{t.IsFinished}|{t.IsPaused}|{S.Alarm.Ringing}",
            TimeSub.Stopwatch => $"{_sub}|{S.Stopwatch.Running}|{S.Stopwatch.Laps.Count}|{(S.Stopwatch.Running ? 0 : S.Stopwatch.Elapsed(DateTimeOffset.UtcNow))}",
            // Полоска часов города подсвечивает текущий час: раз в час страница перестраивается.
            _ => $"{_sub}|{string.Join(',', S.Clocks.Zones)}|{DateTime.Now:yyyyMMddHH}",
        };
    }

    public override void Refresh() => Sync(Shape(), Build);

    private void Build()
    {
        _stopwatchText = null;
        var subs = U.Segments(Enum.GetValues<TimeSub>(), _sub, t => t switch
        {
            TimeSub.Pomodoro => "Pomodoro",
            TimeSub.Timer => "Таймер",
            TimeSub.Stopwatch => "Секундомер",
            _ => "Часы",
        }, Show);
        UIElement stage = _sub switch
        {
            TimeSub.Pomodoro or TimeSub.Timer => Countdown(),
            TimeSub.Stopwatch => StopwatchView(),
            _ => Clocks(),
        };
        if (stage is FrameworkElement fe)
        {
            fe.MaxWidth = 640;
            fe.HorizontalAlignment = HorizontalAlignment.Center;
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        Host.Content = U.TopFill(subs, U.ScrollFit(stage), 14);
    }

    // Обратный отсчёт

    private void Main()
    {
        var store = S.Timer;
        if (store.Countdown == null)
        {
            S.Alarm.Stop();
            store.Start(_seconds, _label, _sub);
        }
        else if (store.IsFinished) Reset();
        else if (store.IsPaused) store.Resume();
        else store.Pause();
    }

    private static void Reset()
    {
        S.Alarm.Stop();
        S.Timer.Reset();
    }

    private static void Again()
    {
        S.Alarm.Stop();
        S.Timer.Again();
    }

    private void Choose(string title, int minutes)
    {
        if (S.Timer.Countdown != null) Reset();
        _seconds = minutes * 60;
        // У таймера название одно, у помидора — первое слово заготовки («Фокус», «Перерыв»).
        _label = _sub == TimeSub.Pomodoro ? title.Split(' ')[0] : "Таймер";
        _dial?.Set(_seconds);
        PaintSetup();
        Refresh();
    }

    /// <summary>Круг выбора, название и время справа меняются на ходу, без перестройки страницы: иначе крутящийся барабан
    /// или набор цифр сбросился бы.</summary>
    private TimeDial? _dial;
    private TextBlock? _setupTitle;
    private TextBlock? _setupTime;
    private readonly List<(Button Button, int Seconds)> _presetButtons = [];

    private void PaintSetup()
    {
        if (_setupTitle != null) _setupTitle.Text = L.T(_label);
        if (_setupTime != null) _setupTime.Text = TimeFormat.Short(_seconds);
        foreach (var (button, seconds) in _presetButtons) button.Tag = seconds == _seconds ? "Selected" : null;
    }

    private UIElement Countdown() => S.Timer.Countdown is { } countdown ? Running(countdown) : Setup();

    /// <summary>Таймер не запущен: круг слева, справа выбор. Время ставится на самом круге до секунды.</summary>
    private UIElement Setup()
    {
        _dial = new TimeDial(_seconds);
        _dial.Changed += value =>
        {
            _seconds = value;
            _label = _sub == TimeSub.Pomodoro ? "Свой" : "Таймер";
            PaintSetup();
        };
        _setupTitle = U.T(L.T(_label), 24, weight: FontWeights.SemiBold);
        _setupTime = U.Muted(TimeFormat.Short(_seconds), 13);
        var start = U.Btn("Старт", () => { if (_seconds > 0) Main(); }, "Primary", "Запустить отсчёт.", "Пробел");
        start.HorizontalAlignment = HorizontalAlignment.Left;
        var presets = new UniformGrid { Columns = 2, Margin = new Thickness(-3, 0, -3, 0) };
        _presetButtons.Clear();
        foreach (var (title, minutes) in _sub == TimeSub.Pomodoro ? PomodoroPresets : TimerPresets)
        {
            var b = U.Btn(title, () => Choose(title, minutes), null, L.T($"Поставить {minutes} мин."));
            b.Margin = new Thickness(3);
            b.Height = 30;
            _presetButtons.Add((b, minutes * 60));
            presets.Children.Add(b);
        }
        PaintSetup();
        var hint = U.Muted("Потяните цифры или покрутите колёсиком. Нажмите на минуты или секунды и наберите число, нажмите на круг — время целиком: 1-3-0 — это 1:30.", 11.5);
        hint.TextWrapping = TextWrapping.Wrap;
        var right = U.V(12, U.V(2, _setupTitle, _setupTime), start, presets, hint);
        right.Width = 252;
        right.VerticalAlignment = VerticalAlignment.Center;
        return U.H(40, _dial, right);
    }

    private Ellipse? _alarmRing;

    /// <summary>Таймер запущен: круг посередине, над ним какой таймер и на сколько, под ним кнопки.
    /// Идёт — «Стоп» и «Круг», на паузе — «Выключить» и «Продолжить». Время вышло — круг мигает красным,
    /// главная кнопка крупная «Выключить», рядом «Повторить».</summary>
    private UIElement Running(Countdown countdown)
    {
        _dial = null;
        var store = S.Timer;
        var finished = store.IsFinished;
        var red = U.Res("Error");
        var title = U.H(6, U.T(L.T(countdown.Label), 15, weight: FontWeights.SemiBold), U.Muted("·", 15),
            U.Muted(TimeFormat.Short(countdown.Total), 15),
            finished ? U.T("время вышло", 13, red, FontWeights.Medium).Margin(4, 0, 0, 0)
            : store.IsPaused ? U.Muted("пауза", 13).Margin(4, 0, 0, 0) : null);
        title.HorizontalAlignment = HorizontalAlignment.Center;

        var ring = new Grid { Width = 156, Height = 156, HorizontalAlignment = HorizontalAlignment.Center };
        var gauge = new RingGauge { Thickness = 9 };
        _alarmRing = finished ? new Ellipse { Stroke = red, StrokeThickness = 9, Margin = new Thickness(0) } : null;
        var time = U.T("", 28, weight: FontWeights.Medium);
        System.Windows.Documents.Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
        var lap = U.Muted("", 11);
        var center = U.V(2, time, lap);
        center.HorizontalAlignment = HorizontalAlignment.Center;
        center.VerticalAlignment = VerticalAlignment.Center;
        time.HorizontalAlignment = lap.HorizontalAlignment = HorizontalAlignment.Center;
        ring.Children.Add(gauge);
        if (_alarmRing != null) ring.Children.Add(_alarmRing);
        ring.Children.Add(center);
        Live(gauge, g =>
        {
            var now = DateTimeOffset.UtcNow;
            var remaining = store.Remaining(now);
            g.Fraction = countdown.Total > 0 ? remaining / countdown.Total : 0;
            g.Stroke = store.IsWarning(now) ? U.Res("Waiting") : U.Res("Accent");
            time.Text = TimeFormat.Clock(remaining);
            time.Foreground = finished ? red : U.Res("Text");
            var laps = store.Countdown?.Laps;
            lap.Text = laps is { Length: > 0 } ? L.T($"круг {laps.Length} · {TimeFormat.Short(laps[^1])}") : "";
            lap.Visibility = lap.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        });

        StackPanel buttons;
        if (finished)
        {
            var off = U.Btn("Выключить", Reset, "Primary", "Остановить сигнал и убрать таймер.", "Пробел");
            var again = U.Btn("Повторить", Again, null, "Запустить этот таймер заново.");
            foreach (var big in new[] { off, again }) { big.Height = 40; big.FontSize = 15; big.Padding = new Thickness(26, 0, 26, 0); }
            buttons = U.H(10, off, again);
        }
        else if (store.IsPaused)
            buttons = U.H(10, U.Btn("Выключить", Reset, null, "Остановить и убрать таймер.", "R"),
                U.Btn("Продолжить", store.Resume, "Primary", null, "Пробел"));
        else
            buttons = U.H(10, U.Btn("Стоп", store.Pause, "Primary", "Остановить: потом можно продолжить или выключить.", "Пробел"),
                U.Btn("Круг", store.Lap, null, "Запомнить, сколько прошло с прошлого круга. Таймер идёт дальше.", "L"));
        buttons.HorizontalAlignment = HorizontalAlignment.Center;
        return U.V(12, title, ring, buttons);
    }

    // Секундомер

    private UIElement StopwatchView()
    {
        var sw = S.Stopwatch;
        var time = U.T(Stopwatch.Format(sw.Elapsed(DateTimeOffset.UtcNow)), 52, weight: FontWeights.Medium);
        time.HorizontalAlignment = HorizontalAlignment.Center;
        _stopwatchText = time;
        var lapButton = U.Btn("Круг", sw.Lap, null, "Запомнить время круга, секундомер идёт дальше.", "L");
        lapButton.IsEnabled = sw.Running;
        var left = U.V(16, time, U.H(8,
            U.Btn(sw.Running ? "Стоп" : "Старт", sw.Toggle, "Primary", sw.Running ? "Остановить секундомер." : "Запустить секундомер.", "Пробел"), lapButton,
            U.Btn("Сброс", sw.Reset, null, "Обнулить время и круги.", "R")).Also(p => p.HorizontalAlignment = HorizontalAlignment.Center));
        left.VerticalAlignment = VerticalAlignment.Center;
        UIElement laps;
        if (sw.Laps.Count == 0)
        {
            var empty = U.Muted("Кругов пока нет", 12.5);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            laps = new Border { Child = empty, Background = U.Hex("#10FFFFFF"), CornerRadius = new CornerRadius(14) };
        }
        else
        {
            var list = new StackPanel();
            for (var i = 0; i < sw.Laps.Count; i++)
                list.Children.Add(new Border
                {
                    Child = U.Row(U.Muted(L.T($"Круг {sw.Laps.Count - i}")), U.T(Stopwatch.Format(sw.Laps[i]), 12.5)),
                    Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 6),
                    Background = U.Res("Card"), CornerRadius = new CornerRadius(10),
                });
            laps = U.Scroll(list);
        }
        if (laps is FrameworkElement fe)
        {
            fe.Width = 252;
            fe.Height = 176;
        }
        return U.Columns(left, laps, 252, 40);
    }

    // Мировые часы

    private UIElement Clocks()
    {
        var clock = U.T("", 40, weight: FontWeights.Medium);
        var date = U.Muted("", 12.5);
        Live(clock, c =>
        {
            var now = DateTime.Now;
            c.Text = now.ToString("HH:mm");
            date.Text = now.ToString("dddd, d MMMM", Ru);
        });
        // Сколько дня прошло: тонкая полоса от полуночи до полуночи (DayBar на Mac).
        var dayBar = U.Bar(0, U.Hex("#B3FFFFFF"), 4);
        var dayText = U.Muted("", 11);
        Live(dayBar, bar =>
        {
            var minutes = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
            U.SetBar(bar, minutes / 14.4, U.Hex("#B3FFFFFF"));
            dayText.Text = L.T($"День прошёл на {Math.Round(minutes / 14.4)} %");
        });
        var local = U.Card(U.V(4, U.Muted("У вас", 12), clock, date, U.Muted(TimeZoneInfo.Local.DisplayName, 10.5, wrap: true),
            dayBar.Margin(0, 6, 0, 0), dayText), 14);
        local.Width = 210;
        local.VerticalAlignment = VerticalAlignment.Top;

        var tiles = new WrapPanel();
        foreach (var zone in S.Clocks.Zones)
        {
            if (WorldClocks.Find(zone) is not { } tz || tz.Id == TimeZoneInfo.Local.Id) continue;
            tiles.Children.Add(ZoneTile(zone, tz));
        }
        tiles.Children.Add(AddTile());
        var right = U.V(8, U.Scroll(tiles).Also(sv => sv.Height = 190), U.Muted("Синий: рабочее время в городе, тёмный: ночь, рамка: сейчас", 11));
        var grid = U.Columns(local, right, 420, 14);
        grid.Height = 216;
        return grid;
    }

    private Border ZoneTile(string zone, TimeZoneInfo tz)
    {
        var hours = WorldClocks.HoursThere(zone, DateTime.Today);
        var strip = new UniformGrid { Rows = 1, Columns = 24, Height = 8, Margin = new Thickness(0, 6, 0, 0) };
        for (var h = 0; h < 24; h++)
        {
            var hour = hours[h];
            strip.Children.Add(new Border
            {
                Margin = new Thickness(0.5, 0, 0.5, 0), CornerRadius = new CornerRadius(1.5),
                Background = hour is >= 9 and < 18 ? U.Res("Working") : hour is >= 7 and < 22 ? U.Hex("#33FFFFFF") : U.Hex("#14FFFFFF"),
                BorderBrush = h == DateTime.Now.Hour ? Brushes.White : null, BorderThickness = new Thickness(h == DateTime.Now.Hour ? 1 : 0),
            });
        }
        var remove = U.IconBtn("", () => S.Clocks.Remove(zone), "Убрать город", size: 22);
        remove.FontSize = 9;
        var there = Live(U.T("", 20, weight: FontWeights.Medium), t => t.Text = TimeZoneInfo.ConvertTime(DateTime.Now, tz).ToString("HH:mm"));
        // «завтра» или «вчера», если в городе уже другая дата.
        var note = Live(U.Muted("", 11), t =>
        {
            var days = (TimeZoneInfo.ConvertTime(DateTime.Now, tz).Date - DateTime.Today).Days;
            t.Text = WorldClocks.Offset(zone, DateTime.UtcNow) + (days > 0 ? " · " + L.T("завтра") : days < 0 ? " · " + L.T("вчера") : "");
        });
        var tile = U.Card(U.V(2,
            U.Row(U.T(WorldClocks.Name(zone), 12.5, weight: FontWeights.Medium), remove),
            U.Row(there, note),
            strip), 10, radius: 12);
        tile.Width = 202;
        tile.Margin = new Thickness(0, 0, 8, 8);
        return tile;
    }

    private static Border AddTile()
    {
        var box = new ComboBox { Width = 170, IsEditable = false };
        foreach (var z in WorldClocks.Catalog.Where(z => !S.Clocks.Zones.Contains(z.Id))) box.Items.Add(new ComboBoxItem { Content = z.Name, Tag = z.Id });
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: string id }) S.Clocks.Add(id);
        };
        U.AutomationName(box, "Добавить город");
        var tile = U.Card(U.V(6, U.Muted("Добавить город", 12), box), 10, radius: 12);
        tile.Width = 202;
        tile.Margin = new Thickness(0, 0, 8, 8);
        return tile;
    }
}
