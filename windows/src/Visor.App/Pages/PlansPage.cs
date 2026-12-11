using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Планы»: одна строка для дел и событий («завтра 16:00 репетитор 1ч»), дела на сегодня, неделю и месяц, календарь.</summary>
internal sealed class PlansPage(IslandWindow window) : Page
{
    private static readonly CultureInfo Ru = new("ru-RU");
    private readonly TextBox _input = U.Field("Что и когда: «завтра 16:00 репетитор 1ч», «сдать домашку»");
    private readonly TextBlock _preview = U.Muted("", 11.5);
    private PlanHorizon _horizon = PlanHorizon.Day;
    private bool _wired;

    public override void Shown()
    {
        if (!_wired)
        {
            _wired = true;
            _input.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                e.Handled = true;
                Add();
            };
            _input.TextChanged += (_, _) =>
            {
                _preview.Text = Preview() ?? "";
                _preview.Visibility = _preview.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            };
        }
        Refresh();
    }

    public override bool Key(Key key)
    {
        if (key is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down)) return false;
        var i = Array.IndexOf(PlanHorizons.All, _horizon);
        _horizon = PlanHorizons.All[(i + (key == System.Windows.Input.Key.Down ? 1 : 2)) % 3];
        Refresh();
        return true;
    }

    private void Add()
    {
        var text = _input.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        var now = DateTime.Now;
        var parsed = QuickParser.Parse(text, now);
        if (parsed is { IsEvent: true }) S.Calendar.Create(parsed);
        else if (parsed != null) S.Plans.Add(parsed.Title, parsed.Horizon(now) ?? _horizon, parsed.Date);
        else S.Plans.Add(text, _horizon);
        _input.Text = "";
    }

    /// <summary>Что получится из строки: подсказка под полем.</summary>
    private string? Preview()
    {
        if (string.IsNullOrWhiteSpace(_input.Text)) return null;
        var now = DateTime.Now;
        if (QuickParser.Parse(_input.Text, now) is not { } p) return null;
        if (p.Start is { } start) return $"Событие: {p.Title} · {start.ToString("ddd d MMM, HH:mm", Ru)} · {p.DurationMinutes} мин";
        var horizon = p.Horizon(now) ?? _horizon;
        return $"Дело: {p.Title} · {horizon.Title()}" + (p.Date is { } d ? $" · {d.ToString("d MMMM", Ru)}" : "");
    }

    public override void Refresh()
    {
        var left = new StackPanel();
        left.Children.Add(U.Reuse(_input));
        _preview.Text = Preview() ?? "";
        _preview.Visibility = _preview.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        left.Children.Add(U.Reuse(_preview).Margin(4, 4, 0, 0));
        left.Children.Add(U.Segments(PlanHorizons.All, _horizon, h => $"{h.Title()} {S.Plans.In(h).Count(t => !t.Done)}".TrimEnd(' ', '0'), h =>
        {
            _horizon = h;
            Refresh();
        }, center: false).Margin(0, 10, 0, 8));
        var tasks = new StackPanel();
        var list = S.Plans.In(_horizon);
        if (list.Count == 0) tasks.Children.Add(U.Muted(_horizon switch
        {
            PlanHorizon.Day => "На сегодня дел нет. Напишите в строку выше, что сделать.",
            PlanHorizon.Week => "На неделю дел нет.",
            _ => "На месяц дел нет.",
        }, 12, wrap: true).Margin(4, 6, 0, 0));
        foreach (var task in list) tasks.Children.Add(TaskRow(task));
        var leftGrid = U.TopFill(left, U.Scroll(tasks), 0);
        Host.Content = U.Columns(leftGrid, CalendarColumn(), 300, 14);
    }

    private UIElement TaskRow(PlanTask task)
    {
        var check = new CheckBox { IsChecked = task.Done, Style = U.Style("Check"), VerticalAlignment = VerticalAlignment.Center };
        U.AutomationName(check, task.Title);
        check.Click += (_, _) => S.Plans.Toggle(task.Id);
        var title = U.T(task.Title, 13, task.Done ? U.Res("Muted") : null);
        if (task.Done) title.TextDecorations = TextDecorations.Strikethrough;
        var due = task.Due is { } d ? U.Muted(d.ToString("d MMM", Ru), 11) : null;
        var menu = new ContextMenu();
        foreach (var h in PlanHorizons.All.Where(h => h != task.Horizon))
        {
            var item = new MenuItem { Header = "Перенести: " + h.Title() };
            item.Click += (_, _) => S.Plans.Move(task.Id, h);
            menu.Items.Add(item);
        }
        var row = U.ListRow(U.Row(U.H(10, check, title), due, U.IconBtn("", () => S.Plans.Remove(task.Id), "Удалить", size: 26)), 38);
        row.ContextMenu = menu;
        row.Margin = new Thickness(0, 0, 0, 6);
        return row;
    }

    private UIElement CalendarColumn()
    {
        var now = DateTime.Now;
        var events = S.Calendar.Events(now.Date, now.Date.AddDays(7)).Where(e => e.End > now).Take(12).ToList();
        var list = new StackPanel();
        DateTime? day = null;
        foreach (var e in events)
        {
            if (day != e.Start.Date)
            {
                day = e.Start.Date;
                var head = e.Start.Date == now.Date ? "Сегодня" : e.Start.Date == now.Date.AddDays(1) ? "Завтра" : e.Start.ToString("dddd, d MMMM", Ru);
                list.Children.Add(U.Title(head, 11.5).Margin(2, list.Children.Count == 0 ? 0 : 8, 0, 4));
            }
            var when = e.AllDay ? "весь день" : $"{e.Start:HH:mm}–{e.End:HH:mm}";
            var live = !e.AllDay && e.Start <= now && e.End > now;
            var join = e.Url != null ? U.Btn("Войти", () => U.Open(e.Url), "Primary") : null;
            var del = e.Calendar == "Visor" ? U.IconBtn("", () => S.Calendar.RemoveOwn(e.Id), "Удалить событие", size: 24) : null;
            var row = U.ListRow(U.Row(U.V(1, U.T(e.Title, 12.5, weight: FontWeights.Medium), U.Muted($"{when} · {e.Calendar}", 11)), join, del), 40);
            if (live) row.BorderBrush = U.Res("Working");
            row.BorderThickness = new Thickness(live ? 1 : 0);
            row.Margin = new Thickness(0, 0, 0, 6);
            list.Children.Add(row);
        }
        if (events.Count == 0)
            list.Children.Add(U.Muted(S.Calendar.Subscriptions.Count == 0
                ? "Календарь пуст. События со временем из строки слева ложатся сюда. Google, Outlook и iCloud подключаются ссылкой .ics в настройках."
                : "На неделю событий нет.", 12, wrap: true));
        var head2 = U.Row(U.Title("Календарь"), S.Calendar.Error != null ? U.Icon("", 11, U.Res("Waiting")).Tip(S.Calendar.Error) : null,
            U.IconBtn("", () => _ = S.Calendar.Refresh(), "Обновить", size: 24),
            U.IconBtn("", () => window.OpenSettings(SettingsTab.Calendars), "Календари", size: 24));
        return U.TopFill(head2, U.Scroll(list), 6);
    }
}
