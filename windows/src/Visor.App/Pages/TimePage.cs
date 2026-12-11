using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Время»: Pomodoro, таймер, секундомер и мировые часы. Переключатель всегда по центру, содержимое в одной сцене.</summary>
internal sealed class TimePage : Page
{
    private static readonly (string Title, int Minutes)[] PomodoroPresets = [("Фокус 25", 25), ("Перерыв 5", 5), ("Урок 40", 40), ("Длинный 15", 15)];
    private static readonly (string Title, int Minutes)[] TimerPresets = [("1 мин", 1), ("5 мин", 5), ("10 мин", 10), ("30 мин", 30)];

    private TimeSub _sub = Enum.TryParse<TimeSub>(S.Defaults.String("time.sub"), out var s) ? s : TimeSub.Pomodoro;
    private int _minutes = 25;
    private string _label = "Фокус";

    public void Show(TimeSub sub)
    {
        _sub = sub;
        S.Defaults.Set("time.sub", sub.ToString());
        if (sub is TimeSub.Pomodoro or TimeSub.Timer)
        {
            _minutes = sub == TimeSub.Pomodoro ? 25 : 1;
            _label = sub == TimeSub.Pomodoro ? "Фокус" : "Таймер";
        }
        Refresh();
    }

    public override void Tick() => Refresh();

    public override bool Key(Key key)
    {
        switch (_sub)
        {
            case TimeSub.Pomodoro or TimeSub.Timer when key == System.Windows.Input.Key.Space:
                Main();
                return true;
            case TimeSub.Pomodoro or TimeSub.Timer when key == System.Windows.Input.Key.R:
                Reset();
                return true;
            case TimeSub.Stopwatch when key == System.Windows.Input.Key.Space:
                S.Stopwatch.Toggle();
                return true;
            case TimeSub.Stopwatch when key == System.Windows.Input.Key.L:
                S.Stopwatch.Lap();
                return true;
            case TimeSub.Stopwatch when key == System.Windows.Input.Key.R:
                S.Stopwatch.Reset();
                return true;
            case not TimeSub.Clocks when key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down:
                var all = Enum.GetValues<TimeSub>();
                Show(all[(Array.IndexOf(all, _sub) + (key == System.Windows.Input.Key.Down ? 1 : all.Length - 1)) % all.Length]);
                return true;
        }
        return false;
    }

    public override void Refresh()
    {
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
        Host.Content = U.TopFill(subs, stage, 14);
    }

    // Обратный отсчёт

    private void Main()
    {
        var store = S.Timer;
        if (store.Countdown == null)
        {
            S.Alarm.Stop();
            store.Start(_minutes * 60, _label);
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

    private void Choose(string title, int minutes)
    {
        if (S.Timer.Countdown != null) Reset();
        _minutes = minutes;
        _label = title.Split(' ')[0];
        Refresh();
    }

    private UIElement Countdown()
    {
        var store = S.Timer;
        var now = DateTimeOffset.UtcNow;
        var active = store.Countdown != null;
        var remaining = active ? store.Remaining(now) : _minutes * 60;
        var total = store.Countdown?.Total ?? _minutes * 60;
        var warn = store.IsWarning(now);

        var ring = new Grid { Width = 176, Height = 176 };
        ring.Children.Add(new RingGauge { Thickness = 9, Fraction = total > 0 ? remaining / total : 0, Stroke = warn ? U.Res("Waiting") : Brushes.White });
        var time = U.T(TimeFormat.Clock(remaining), 32, weight: FontWeights.Medium);
        time.HorizontalAlignment = HorizontalAlignment.Center;
        ring.Children.Add(time);

        var status = !active ? $"{_minutes} мин" : store.IsFinished ? "Время вышло" : store.IsPaused ? "пауза" : "идёт";
        var mainTitle = !active ? "Старт" : store.IsFinished ? (S.Alarm.Ringing ? "Выключить" : "Заново") : store.IsPaused ? "Продолжить" : "Пауза";
        var buttons = U.H(8,
            U.Btn(mainTitle, Main, "Primary", mainTitle + " — Пробел"),
            active && !store.IsFinished ? U.Btn("Сброс", Reset, tip: "Остановить и обнулить. Клавиша R.") : null);

        var presets = new UniformGrid { Columns = 2, Margin = new Thickness(-3, 0, -3, 0) };
        foreach (var (title, minutes) in _sub == TimeSub.Pomodoro ? PomodoroPresets : TimerPresets)
        {
            var b = U.Btn(title, () => Choose(title, minutes), !active && _minutes == minutes ? "Selected" : null);
            b.Margin = new Thickness(3);
            b.Height = 30;
            presets.Children.Add(b);
        }
        var custom = U.H(8, U.Muted("Свой"),
            U.IconBtn("", () => Choose("Свой", Math.Max(1, _minutes - 1)), "Убавить минуту", null),
            U.T($"{_minutes} мин", 13).Also(t => { t.MinWidth = 58; t.TextAlignment = TextAlignment.Center; }),
            U.IconBtn("", () => Choose("Свой", Math.Min(180, _minutes + 1)), "Прибавить минуту", null));

        var right = U.V(12, U.V(2, U.T(store.Countdown?.Label ?? _label, 24, weight: FontWeights.SemiBold), U.Muted(status, 13)), buttons, presets, custom);
        right.Width = 252;
        right.VerticalAlignment = VerticalAlignment.Center;
        return U.H(40, ring, right);
    }

    // Секундомер

    private static UIElement StopwatchView()
    {
        var sw = S.Stopwatch;
        var time = U.T(Stopwatch.Format(sw.Elapsed(DateTimeOffset.UtcNow)), 52, weight: FontWeights.Medium);
        time.HorizontalAlignment = HorizontalAlignment.Center;
        var lapButton = U.Btn("Круг", sw.Lap, tip: "Запомнить время круга, секундомер идёт дальше. Клавиша L.");
        lapButton.IsEnabled = sw.Running;
        var left = U.V(16, time, U.H(8,
            U.Btn(sw.Running ? "Стоп" : "Старт", sw.Toggle, "Primary", "Пробел"), lapButton,
            U.Btn("Сброс", sw.Reset, tip: "Обнулить время и круги. Клавиша R.")).Also(p => p.HorizontalAlignment = HorizontalAlignment.Center));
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
                    Child = U.Row(U.Muted($"Круг {sw.Laps.Count - i}"), U.T(Stopwatch.Format(sw.Laps[i]), 12.5)),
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

    private static UIElement Clocks()
    {
        var now = DateTime.Now;
        var local = U.Card(U.V(4,
            U.Muted("У вас", 12),
            U.T(now.ToString("HH:mm"), 40, weight: FontWeights.Medium),
            U.Muted(now.ToString("dddd, d MMMM", new System.Globalization.CultureInfo("ru-RU")), 12.5),
            U.Muted(TimeZoneInfo.Local.DisplayName, 10.5, wrap: true)), 14);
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

    private static Border ZoneTile(string zone, TimeZoneInfo tz)
    {
        var there = TimeZoneInfo.ConvertTime(DateTime.Now, tz);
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
        var tile = U.Card(U.V(2,
            U.Row(U.T(WorldClocks.Name(zone), 12.5, weight: FontWeights.Medium), remove),
            U.Row(U.T(there.ToString("HH:mm"), 20, weight: FontWeights.Medium), U.Muted(WorldClocks.Offset(zone, DateTime.UtcNow), 11)),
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
