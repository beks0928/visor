using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Планы», как PlansView.swift: периоды «Сегодня / Неделя / Месяц», одна строка ввода,
/// ближайшая встреча, события и дела; в «Месяце» сетка календаря.</summary>
internal sealed class PlansPage(IslandWindow window) : Page
{
    /// <summary>Даты на языке интерфейса.</summary>
    private static CultureInfo Ru => L.Culture;
    private readonly TextBox _input = U.Field("завтра 16:00 репетитор 1ч, и Enter. Без времени это просто дело");
    private readonly TextBlock _preview = U.Muted("", 11.5);
    private PlanHorizon _horizon = PlanHorizon.Day;
    private string? _notice;
    private DateTime _month = DateTime.Today;
    private DateTime _selectedDay = DateTime.Today;
    private bool _wired;

    public override void Shown()
    {
        if (!_wired)
        {
            _wired = true;
            _input.Height = 34;
            _input.FontSize = 12.5;
            _input.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                e.Handled = true;
                Add();
            };
            _input.TextChanged += (_, _) => UpdatePreview();
        }
        S.Plans.Prune();
        Refresh();
    }

    public override bool Run(IslandCommand command)
    {
        if (command is not (IslandCommand.SubPrev or IslandCommand.SubNext)) return false;
        _horizon = KeyRouter.Cycle(PlanHorizons.All, _horizon, command == IslandCommand.SubNext ? 1 : -1);
        Refresh();
        return true;
    }

    private static string Hhmm(DateTime d) => d.ToString("HH:mm", Ru);

    private static string DayName(DateTime date)
    {
        var days = (date.Date - DateTime.Today).Days;
        if (days == 0) return "сегодня";
        if (days == 1) return "завтра";
        if (days == 2) return "послезавтра";
        var text = date.ToString("ddd d MMMM", Ru);
        return char.ToUpper(text[0], Ru) + text[1..];
    }

    private static string Human(int minutes)
    {
        if (minutes < 60) return L.T($"{Math.Max(minutes, 1)} мин");
        int hours = minutes / 60, rest = minutes % 60;
        if (hours >= 24) return L.T($"{hours / 24} д");
        return rest == 0 ? L.T($"{hours} ч") : L.T($"{hours} ч {rest:00} мин");
    }

    private void UpdatePreview()
    {
        var text = _input.Text.Trim();
        string? line = null;
        if (text.Length > 0)
        {
            var now = DateTime.Now;
            if (QuickParser.Parse(text, now) is not { } p) line = "Добавьте название.";
            else if (p.Start is { } start)
                line = L.T($"Событие «{p.Title}», {DayName(start)} {Hhmm(start)}–{Hhmm(start.AddMinutes(p.DurationMinutes))}, календарь «Visor». Enter добавит.");
            else line = L.T($"Дело «{p.Title}» в списке «{(p.Horizon(now) ?? _horizon).Title()}». Enter добавит.");
        }
        _preview.Text = line ?? "";
        _preview.Visibility = line == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Add()
    {
        var now = DateTime.Now;
        if (QuickParser.Parse(_input.Text, now) is not { } parsed) return;
        if (parsed.IsEvent)
        {
            S.Calendar.Create(parsed);
            _notice = "Добавлено в календарь «Visor»";
        }
        else
        {
            S.Plans.Add(parsed.Title, parsed.Horizon(now) ?? _horizon, parsed.Date);
            _notice = "Добавлено в дела";
        }
        _input.Text = "";
        Refresh();
        _ = Task.Delay(2500).ContinueWith(_ =>
        {
            _notice = null;
            Refresh();
        }, Visor.Core.Ui.Scheduler());
    }

    public override void Refresh()
    {
        var tabs = U.Segments(PlanHorizons.All, _horizon, h => h.Title(), h =>
        {
            _horizon = h;
            Refresh();
        }, center: false);
        var head = U.Row(tabs, _notice != null ? U.T(_notice, 12, U.Res("Done")) : null,
            U.IconBtn("", () => window.OpenSettings(SettingsTab.Calendars), "Календари: подписки Google, Outlook, iCloud"));
        UpdatePreview();
        var top = U.V(8, head, U.Reuse(_input), U.Reuse(_preview));

        var list = new StackPanel();
        if (S.Calendar.Subscriptions.Count == 0 && _horizon == PlanHorizon.Day)
            list.Children.Add(U.Card(U.V(6, U.T("Подключите календарь", 13, weight: FontWeights.SemiBold),
                U.Muted("Google, Outlook и iCloud подключаются ссылкой .ics, события со временем из строки выше ложатся в календарь Visor.", 12, wrap: true),
                U.Btn("Календари", () => window.OpenSettings(SettingsTab.Calendars), "Primary", "Откроются «Настройки → Календари»: подписка на Google, Outlook или iCloud по ссылке .ics.").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left)), 12));
        if (S.Calendar.Error != null) list.Children.Add(U.T(S.Calendar.Error, 11.5, U.Res("Waiting"), wrap: true).Margin(0, 6, 0, 0));
        switch (_horizon)
        {
            case PlanHorizon.Day: Day(list); break;
            case PlanHorizon.Week: Week(list); break;
            default: Month(list); break;
        }
        Host.Content = U.TopFill(top, U.Scroll(list), 8);
    }

    private static TextBlock Label(string text) => U.Title(text, 12).Margin(0, 12, 0, 4);
    private static TextBlock Empty(string text) => U.Muted(text, 12);

    private void Day(StackPanel list)
    {
        var now = DateTime.Now;
        if (S.Calendar.NextEvent(now) is { } next) list.Children.Add(MeetingCard(next, now));
        list.Children.Add(Label("События сегодня"));
        var today = S.Calendar.Events(now.Date, now.Date.AddDays(1));
        if (today.Count == 0) list.Children.Add(Empty("Событий нет."));
        foreach (var e in today) list.Children.Add(EventRow(e));
        Tasks(list, PlanHorizon.Day, "Дела на сегодня");
    }

    private void Week(StackPanel list)
    {
        for (var offset = 0; offset < 7; offset++)
        {
            var day = DateTime.Today.AddDays(offset);
            list.Children.Add(Label(DayName(day)));
            var events = S.Calendar.Events(day, day.AddDays(1));
            if (events.Count == 0) list.Children.Add(Empty("Свободно."));
            foreach (var e in events) list.Children.Add(EventRow(e));
        }
        Tasks(list, PlanHorizon.Week, "Дела на неделю");
    }

    private void Month(StackPanel list)
    {
        var first = new DateTime(_month.Year, _month.Month, 1);
        var start = first.AddDays(-(((int)first.DayOfWeek + 6) % 7)); // понедельник
        var events = S.Calendar.Events(start, start.AddDays(42));
        Button Nav(string glyph, int by) => U.IconBtn(glyph, () =>
        {
            _month = _month.AddMonths(by);
            Refresh();
        }, by < 0 ? "Прошлый месяц" : "Следующий месяц", null);
        var title = first.ToString("MMMM yyyy", Ru);
        var monthName = U.T(char.ToUpper(title[0], Ru) + title[1..], 13, weight: FontWeights.SemiBold);
        monthName.MinWidth = 130;
        monthName.TextAlignment = TextAlignment.Center;
        list.Children.Add(U.H(4, Nav("", -1), monthName, Nav("", 1)));
        var heads = new UniformGrid { Columns = 7, Margin = new Thickness(0, 6, 0, 4) };
        foreach (var d in new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" }) heads.Children.Add(U.Muted(d, 11).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        list.Children.Add(heads);
        var grid = new UniformGrid { Columns = 7, Rows = 6 };
        for (var i = 0; i < 42; i++)
        {
            var day = start.AddDays(i);
            var isToday = day == DateTime.Today;
            var inMonth = day.Month == _month.Month;
            var busy = events.Any(e => e.Start.Date <= day && e.End > day);
            var number = U.T(day.Day.ToString(), 12, isToday ? Brushes.Black : inMonth ? Brushes.White : U.Hex("#FF595959"), isToday ? FontWeights.SemiBold : FontWeights.Normal);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            var dot = U.Dot(busy ? (isToday ? Brushes.Black : Brushes.White) : Brushes.Transparent, 4);
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = new Border
            {
                Height = 32, Margin = new Thickness(2), CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand,
                Background = isToday ? Brushes.White : Brushes.Transparent,
                BorderBrush = day == _selectedDay && !isToday ? Brushes.White : Brushes.Transparent, BorderThickness = new Thickness(1),
                Child = U.V(2, number, dot).Also(p => p.VerticalAlignment = VerticalAlignment.Center),
            };
            var d = day;
            grid.Children.Add(cell.OnClick(() =>
            {
                _selectedDay = d;
                Refresh();
            }));
        }
        list.Children.Add(grid);
        list.Children.Add(Label(DayName(_selectedDay)));
        var dayEvents = S.Calendar.Events(_selectedDay, _selectedDay.AddDays(1));
        if (dayEvents.Count == 0) list.Children.Add(Empty("Событий нет."));
        foreach (var e in dayEvents) list.Children.Add(EventRow(e));
        Tasks(list, PlanHorizon.Month, "Дела на месяц");
    }

    private static void Tasks(StackPanel list, PlanHorizon horizon, string title)
    {
        list.Children.Add(Label(title));
        var tasks = S.Plans.In(horizon);
        if (tasks.Count == 0) list.Children.Add(Empty("Пусто. Напишите дело в строку выше."));
        foreach (var t in tasks) list.Children.Add(TaskRow(t));
    }

    /// <summary>Ближайшая встреча: сколько осталось и «Подключиться», если в событии есть ссылка на звонок.</summary>
    private static UIElement MeetingCard(CalendarEvent e, DateTime now)
    {
        var started = e.Start <= now;
        var minutes = (int)Math.Ceiling((e.Start - now).TotalMinutes);
        var text = U.V(2, U.Muted("Ближайшая встреча", 11), U.T(e.Title, 14, weight: FontWeights.SemiBold),
            U.Muted(started ? L.T($"идёт сейчас · до {Hhmm(e.End)}") : L.T($"через {Human(minutes)} · в {Hhmm(e.Start)}"), 12));
        return U.Card(U.Row(text, e.Url != null ? U.Btn("Подключиться", () => U.Open(e.Url), "Primary", "Открыть ссылку встречи в браузере или программе для звонков.") : null), 12, border: U.Hex("#33FFFFFF"));
    }

    private static UIElement EventRow(CalendarEvent e)
    {
        var range = U.T(e.AllDay ? "весь день" : $"{Hhmm(e.Start)}–{Hhmm(e.End)}", 11.5, U.Res("Muted")).Width(96);
        var del = e.Calendar == "Visor" ? U.IconBtn("", () => S.Calendar.RemoveOwn(e.Id), "Удалить событие", size: 24).Also(b => b.FontSize = 10) : null;
        var row = U.ListRow(U.Row(U.H(10, range, U.T(e.Title, 13)), U.Muted(e.Calendar, 11),
            e.Url != null ? U.Btn("Подключиться", () => U.Open(e.Url), "Primary", "Открыть ссылку встречи в браузере или программе для звонков.") : null, del), 38);
        row.Padding = new Thickness(12, 0, 8, 0);
        row.Margin = new Thickness(0, 2, 0, 2);
        return row;
    }

    private static UIElement TaskRow(PlanTask task)
    {
        var check = new CheckBox { IsChecked = task.Done, Style = U.Style("Check"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        U.AutomationName(check, task.Title);
        check.Click += (_, _) => S.Plans.Toggle(task.Id);
        var title = U.T(task.Title, 13, task.Done ? U.Res("Muted") : Brushes.White);
        if (task.Done) title.TextDecorations = TextDecorations.Strikethrough;
        var due = task.Due is { } d ? U.Muted(DayName(d), 11) : null;
        var menu = new ContextMenu();
        foreach (var h in PlanHorizons.All.Where(h => h != task.Horizon))
        {
            var item = new MenuItem { Header = L.F("Перенести: {0}", L.T(h.Title())) };
            item.Click += (_, _) => S.Plans.Move(task.Id, h);
            menu.Items.Add(item);
        }
        var row = U.ListRow(U.Row(U.H(10, check, title), due, U.IconBtn("", () => S.Plans.Remove(task.Id), "Удалить", size: 24).Also(b => b.FontSize = 10)), 38);
        row.Padding = new Thickness(10, 0, 8, 0);
        row.Margin = new Thickness(0, 2, 0, 2);
        row.ContextMenu = menu;
        return row;
    }
}
