using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Core;

namespace Visor.App;

/// <summary>Страница «+», как AddPage на Mac: слева вкладки (включить, выключить, переставить), справа модули вкладки «Dev».</summary>
internal sealed class AddPage : Page
{
    private readonly TabList _tabs = new();

    public override void Refresh()
    {
        var modules = new StackPanel();
        foreach (var module in IslandModules.All)
        {
            var m = module;
            modules.Children.Add(TabList.SwitchRow(null, m.Title(), m.Subtitle(), S.Prefs.EnabledModules.Contains(m), v => S.Prefs.SetModule(m, v), false, null));
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = Column("Вкладки", "строку можно перетащить", _tabs.Build());
        var right = Column("Модули и интеграции", "по умолчанию выключены", modules);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        Host.Content = grid;
    }

    private static UIElement Column(string title, string caption, UIElement rows) =>
        U.TopFill(U.H(6, U.Title(title), U.T(caption, 11, U.Hex("#FF666666"))), U.Scroll(rows), 6);
}

/// <summary>Список вкладок с переключателями и порядком. Строку можно взять и перетащить (ReorderDrag), рядом кнопки
/// «в начало, выше, ниже, в конец». Один и тот же список на странице «+» и в «Настройки → Вкладки».</summary>
internal sealed class TabList
{
    private readonly ReorderDrag<IslandTab> _drag = new();
    private readonly Dictionary<IslandTab, Border> _rows = new();
    private StackPanel _panel = new();
    private IslandTab? _pressed;
    private double _pressY;

    public StackPanel Build()
    {
        var p = S.Prefs;
        _rows.Clear();
        _drag.Cancel();
        _panel = new StackPanel();
        foreach (var tab in p.TabOrder)
        {
            var t = tab;
            var row = SwitchRow(tab.Icon(), tab.Title(), tab == IslandTab.Agents ? "всегда включена" : null, p.EnabledTabs.Contains(tab),
                v => p.SetTab(t, v), tab == IslandTab.Agents, offset => p.MoveTab(t, offset));
            Wire(row, tab);
            _rows[tab] = row;
            _panel.Children.Add(row);
        }
        return _panel;
    }

    /// <summary>Строка: ручка и значок, название, кнопки порядка, переключатель. Щелчок по строке переключает.</summary>
    public static Border SwitchRow(string? glyph, string title, string? subtitle, bool on, Action<bool> set, bool locked, Action<int>? move)
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (move != null) left.Children.Add(U.Icon("", 11, U.Hex("#73FFFFFF")).Width(18).Hint("Потяните, чтобы переставить"));
        if (glyph != null)
            left.Children.Add(IconShapes.Has(glyph)
                ? new Border { Width = 24, Child = Vec.Icon(glyph, 15, U.Res("Muted")).Also(v => v.HorizontalAlignment = HorizontalAlignment.Left) }
                : U.Icon(glyph, 13, U.Res("Muted")).Width(24));
        left.Children.Add(U.T(title, 13));
        if (subtitle != null) left.Children.Add(U.Muted(subtitle, 11).Margin(8, 0, 0, 0));
        var toggle = U.Switch(on, set, title);
        toggle.IsEnabled = !locked;
        UIElement?[] right = move == null
            ? [toggle]
            :
            [
                MoveButton("", "В начало", () => move(-99)), MoveButton("", "Выше", () => move(-1)),
                MoveButton("", "Ниже", () => move(1)), MoveButton("", "В конец", () => move(99)), toggle,
            ];
        var row = U.ListRow(U.Row(left, right), 38);
        row.Margin = new Thickness(0, 0, 0, 4);
        row.Padding = new Thickness(12, 0, 10, 0);
        if (move == null && !locked) row.OnClick(() => toggle.IsChecked = toggle.IsChecked != true);
        return row;
    }

    private static Button MoveButton(string glyph, string label, Action action)
    {
        var b = U.IconBtn(glyph, action, label, size: 26);
        b.FontSize = 10;
        b.Margin = new Thickness(0);
        return b;
    }

    private void Wire(Border row, IslandTab tab)
    {
        row.Cursor = Cursors.SizeNS;
        row.MouseLeftButtonDown += (_, e) =>
        {
            _pressed = tab;
            _pressY = e.GetPosition(_panel).Y;
            row.CaptureMouse();
            e.Handled = true;
        };
        row.MouseMove += (_, e) =>
        {
            if (_pressed != tab || !row.IsMouseCaptured) return;
            var dy = e.GetPosition(_panel).Y - _pressY;
            if (!_drag.Active)
            {
                if (Math.Abs(dy) < 4) return;
                var frames = new Dictionary<IslandTab, (double Mid, double Length)>();
                foreach (var (other, r) in _rows)
                {
                    var y = r.TranslatePoint(new Point(), _panel).Y;
                    frames[other] = (y + r.ActualHeight / 2, r.ActualHeight);
                }
                if (!_drag.Begin(tab, S.Prefs.TabOrder, frames, 4)) return;
                HintCenter.Dismiss();
                Panel.SetZIndex(row, 1);
            }
            _drag.Move(dy);
            foreach (var (other, r) in _rows)
            {
                r.RenderTransform = new TranslateTransform(0, _drag.Shift(other));
                r.Opacity = other == tab ? 1 : 0.65;
            }
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (_pressed != tab) return;
            _pressed = null;
            e.Handled = true;
            var move = _drag.Finish();
            row.ReleaseMouseCapture();
            Reset();
            if (move is { } m) S.Prefs.MoveTab(m.Item, m.Onto);
        };
        row.LostMouseCapture += (_, _) =>
        {
            if (_pressed != tab) return;
            _pressed = null;
            _drag.Cancel();
            Reset();
        };
    }

    private void Reset()
    {
        foreach (var r in _rows.Values)
        {
            r.RenderTransform = null;
            r.Opacity = 1;
            Panel.SetZIndex(r, 0);
        }
    }
}
