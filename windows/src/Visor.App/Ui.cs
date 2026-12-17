using L = Visor.Core.L;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Visor.App;

/// <summary>Маленькие строительные блоки интерфейса в стиле острова: текст, кнопки, карточки, переключатели.
/// Страницы собираются из них в коде, как SwiftUI-виды на Mac.</summary>
public static class U
{
    public static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);
    public static FontFamily Font(string key) => (FontFamily)Application.Current.FindResource(key);

    private static readonly Dictionary<string, SolidColorBrush> Cache = new();

    /// <summary>Кисть из «#RRGGBB» или «#AARRGGBB».</summary>
    public static SolidColorBrush Hex(string hex)
    {
        if (Cache.TryGetValue(hex, out var b)) return b;
        b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return Cache[hex] = b;
    }

    public static TextBlock T(string text, double size = 13, Brush? color = null, FontWeight? weight = null, bool wrap = false, bool mono = false)
    {
        var t = new TextBlock
        {
            Text = L.Exact(text),
            FontSize = size,
            Foreground = color ?? Res("Text"),
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (mono) t.FontFamily = Font("MonoFont");
        Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    public static TextBlock Muted(string text, double size = 12, bool wrap = false) => T(text, size, Res("Muted"), wrap: wrap);

    public static TextBlock Title(string text, double size = 12) => T(text, size, Res("Muted"), FontWeights.SemiBold);

    public static TextBlock Icon(string glyph, double size = 12, Brush? color = null)
    {
        var t = T(glyph, size, color);
        t.FontFamily = Font("IconFont");
        return t;
    }

    /// <summary>Кнопка-капсула. kind: null, "Primary", "Danger", "Selected", "Flat".</summary>
    public static Button Btn(string text, Action click, string? kind = null, string? tip = null, params string[] keys)
    {
        var b = new Button { Content = L.Exact(text), Style = Style("PillButton"), Tag = kind };
        b.Click += (_, _) => click();
        if (tip != null) b.Hint(text, tip, keys);
        return b;
    }

    /// <summary>Круглая кнопка со значком. tip — название в подсказке, detail — что она делает.</summary>
    public static Button IconBtn(string glyph, Action click, string tip, string? kind = "Flat", double size = 30, string? detail = null, params string[] keys)
    {
        var b = new Button { Content = glyph, Style = Style("RoundButton"), Tag = kind, Width = size, Height = size };
        AutomationName(b, L.Exact(tip));
        b.Hint(tip, detail, keys);
        b.Click += (_, _) => click();
        return b;
    }

    public static void AutomationName(DependencyObject o, string name) => System.Windows.Automation.AutomationProperties.SetName(o, name);

    /// <summary>Подсказка острова при наведении: название, пояснение и клавиши (как .hint на Mac).</summary>
    public static T Hint<T>(this T element, string title, string? detail = null, params string[] keys) where T : FrameworkElement
    {
        HintCenter.Attach(element, new Visor.Core.Hint(L.Exact(title), detail == null ? null : L.Exact(detail), keys.Select(L.Exact).ToArray()));
        return element;
    }

    public static StackPanel V(double spacing, params UIElement?[] children) => Stack(Orientation.Vertical, spacing, children);
    public static StackPanel H(double spacing, params UIElement?[] children) => Stack(Orientation.Horizontal, spacing, children);

    private static StackPanel Stack(Orientation o, double spacing, UIElement?[] children)
    {
        var p = new StackPanel { Orientation = o };
        var first = true;
        foreach (var c in children)
        {
            if (c == null) continue;
            if (!first && c is FrameworkElement fe)
                fe.Margin = o == Orientation.Vertical
                    ? new Thickness(fe.Margin.Left, fe.Margin.Top + spacing, fe.Margin.Right, fe.Margin.Bottom)
                    : new Thickness(fe.Margin.Left + spacing, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
            p.Children.Add(c);
            first = false;
        }
        return p;
    }

    /// <summary>Строка: слева растягивается, справа по размеру.</summary>
    public static DockPanel Row(UIElement left, params UIElement?[] right)
    {
        var d = new DockPanel { LastChildFill = true };
        foreach (var r in right.Reverse())
        {
            if (r == null) continue;
            DockPanel.SetDock(r, Dock.Right);
            if (r is FrameworkElement fe) fe.Margin = new Thickness(8, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
            d.Children.Add(r);
        }
        d.Children.Add(left);
        return d;
    }

    public static Border Card(UIElement child, double padding = 12, Brush? background = null, Brush? border = null, double radius = 14) => new()
    {
        Child = child,
        Padding = new Thickness(padding),
        Background = background ?? Res("Card"),
        BorderBrush = border ?? Res("CardBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
    };

    /// <summary>Строка списка, как listRow() на Mac: белый 7 %, при наведении 13 %, скругление 14.</summary>
    public static Border ListRow(UIElement child, double height = 44)
    {
        var row = new Border
        {
            Child = child,
            MinHeight = height,
            Padding = new Thickness(12, 4, 8, 4),
            Background = Hex("#12FFFFFF"),
            CornerRadius = new CornerRadius(14),
        };
        row.MouseEnter += (_, _) => row.Background = Res("Hover");
        row.MouseLeave += (_, _) => row.Background = Hex("#12FFFFFF");
        return row;
    }

    /// <summary>Блок страницы без коробки, отделён тонкой линией сверху (flatSection на Mac).</summary>
    public static Border Flat(UIElement child, double padding = 12) => new()
    {
        Child = child,
        Padding = new Thickness(padding),
        BorderBrush = Res("Hairline"),
        BorderThickness = new Thickness(0, 1, 0, 0),
    };

    public static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };

    /// <summary>Прокрутка для страницы без своей. Пока всё помещается, содержимое растянуто на всю высоту
    /// (центрирование по вертикали работает как раньше), а не помещается — листается колёсиком и тачпадом.
    /// Раньше такие страницы на маленьком экране или с крупным размером острова просто обрезались снизу.</summary>
    public static ScrollViewer ScrollFit(UIElement content)
    {
        var holder = new Grid();
        holder.Children.Add(content);
        var scroll = Scroll(holder);
        holder.SetBinding(FrameworkElement.MinHeightProperty, new System.Windows.Data.Binding(nameof(ScrollViewer.ViewportHeight)) { Source = scroll });
        return scroll;
    }

    public static Ellipse Dot(Brush color, double size = 9) => new() { Width = size, Height = size, Fill = color, VerticalAlignment = VerticalAlignment.Center };
    public static Ellipse Dot(string hex, double size = 9) => Dot(Hex(hex), size);

    public static CheckBox Switch(bool value, Action<bool> changed, string? name = null)
    {
        var c = new CheckBox { IsChecked = value, Style = Style("Switch"), VerticalAlignment = VerticalAlignment.Center };
        if (name != null) AutomationName(c, L.Exact(name));
        c.Checked += (_, _) => changed(true);
        c.Unchecked += (_, _) => changed(false);
        return c;
    }

    /// <summary>Строка настройки: заголовок, пояснение и элементы справа.</summary>
    public static Border SettingRow(string title, string? subtitle, params UIElement?[] right)
    {
        var text = subtitle == null ? (UIElement)T(title) : V(1, T(title), Muted(subtitle, 11.5, wrap: true));
        return new Border
        {
            Child = Row(text, right),
            Padding = new Thickness(12, 8, 12, 8),
            MinHeight = 44,
            Background = Res("Card"),
            CornerRadius = new CornerRadius(12),
        };
    }

    public static TextBox Field(string hint, Action<string>? enter = null, string text = "", bool multiline = false)
    {
        var t = new TextBox { Style = Style("Field"), Tag = L.Exact(hint), Text = text, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
        AutomationName(t, L.Exact(hint));
        if (multiline)
        {
            t.VerticalContentAlignment = VerticalAlignment.Top;
            t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        if (enter != null)
            t.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || multiline && Keyboard.Modifiers != ModifierKeys.Control) return;
                e.Handled = true;
                enter(t.Text);
            };
        return t;
    }

    public static PasswordBox Secret(string name)
    {
        var p = new PasswordBox { Style = Style("SecretField") };
        AutomationName(p, L.Exact(name));
        return p;
    }

    /// <summary>Подвкладки, как на Mac: капсулы высотой 26, текст 12,5, выбранная на белом 22 %, остальные приглушены.</summary>
    public static StackPanel Segments<T>(IEnumerable<T> items, T selected, Func<T, string> title, Action<T> choose, bool center = true, double height = 26)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left };
        foreach (var item in items)
        {
            var on = EqualityComparer<T>.Default.Equals(item, selected);
            var b = Btn(title(item), () => choose(item), on ? "Selected" : "Flat");
            b.Height = height;
            b.Padding = new Thickness(12, 0, 12, 0);
            b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            b.Margin = new Thickness(0, 0, 2, 0);
            p.Children.Add(b);
        }
        return p;
    }

    /// <summary>Карточка с заголовком, как DevCard на Mac: заголовок 12 полужирный приглушённый, отступ 12, скругление 14.</summary>
    public static Border DevCard(string title, params UIElement?[] content) =>
        Card(V(9, [Title(title), .. content]), 12, radius: 14);

    /// <summary>Полоса процента: серая дорожка и цветная часть.</summary>
    public static Grid Bar(double pct, Brush color, double height = 5)
    {
        var g = new Grid { Height = height };
        var filled = Math.Clamp(pct, 1, 100);
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(filled, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - filled, GridUnitType.Star) });
        var track = new Border { Background = Res("Track"), CornerRadius = new CornerRadius(height / 2) };
        Grid.SetColumnSpan(track, 2);
        g.Children.Add(track);
        g.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(height / 2) });
        return g;
    }

    /// <summary>Меняет долю и цвет готовой полосы Bar, не пересоздавая её.</summary>
    public static void SetBar(Grid bar, double pct, Brush color)
    {
        var filled = Math.Clamp(pct, 1, 100);
        bar.ColumnDefinitions[0].Width = new GridLength(filled, GridUnitType.Star);
        bar.ColumnDefinitions[1].Width = new GridLength(100 - filled, GridUnitType.Star);
        ((Border)bar.Children[1]).Background = color;
    }

    /// <summary>Выпадающий список в стиле острова.</summary>
    public static ComboBox Choice<T>(IEnumerable<T> items, T selected, Func<T, string> title, Action<T> choose, double width = 140, string? name = null, bool translate = true)
    {
        var box = new ComboBox { Width = width };
        foreach (var item in items) box.Items.Add(new ComboBoxItem { Content = translate ? L.Exact(title(item)) : title(item), Tag = item, IsSelected = EqualityComparer<T>.Default.Equals(item, selected) });
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem { Tag: T value }) choose(value); };
        if (name != null) AutomationName(box, name);
        return box;
    }

    /// <summary>Ряд вариантов в одной капсуле, как в настройках на Mac: все варианты видны сразу, выбранный подсвечен.
    /// Для коротких списков (язык, секунды); длинные остаются выпадающим Choice.</summary>
    public static Border Pick<T>(IEnumerable<T> items, T selected, Func<T, string> title, Action<T> choose, string? name = null, bool translate = true)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items)
        {
            var on = EqualityComparer<T>.Default.Equals(item, selected);
            var text = title(item);
            var b = new Button
            {
                Content = translate ? L.Exact(text) : text, Style = Style("PillButton"), Tag = on ? "Selected" : "Flat",
                Height = 24, Padding = new Thickness(11, 0, 11, 0), FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
            };
            b.Click += (_, _) =>
            {
                // Подсветка переезжает сразу: страница после выбора не всегда перерисовывается.
                foreach (var other in p.Children.OfType<Button>())
                {
                    other.Tag = ReferenceEquals(other, b) ? "Selected" : "Flat";
                    other.FontWeight = ReferenceEquals(other, b) ? FontWeights.SemiBold : FontWeights.Normal;
                }
                choose(item);
            };
            p.Children.Add(b);
        }
        var box = new Border
        {
            Child = p, Padding = new Thickness(2), CornerRadius = new CornerRadius(14), Background = Hex("#12FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (name != null) AutomationName(box, name);
        return box;
    }

    /// <summary>Две колонки: левая растягивается, правая фиксированной ширины.</summary>
    public static Grid Columns(UIElement left, UIElement right, double rightWidth, double gap = 12)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightWidth) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    /// <summary>Сетка: строка сверху по размеру, содержимое ниже на всю высоту.</summary>
    public static Grid TopFill(UIElement top, UIElement fill, double gap = 12)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(gap) });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(fill, 2);
        g.Children.Add(top);
        g.Children.Add(fill);
        return g;
    }

    public static Border Empty(string title, string? detail = null, UIElement? action = null)
    {
        var head = T(title, 13, weight: FontWeights.SemiBold);
        head.HorizontalAlignment = HorizontalAlignment.Center;
        TextBlock? text = null;
        if (detail != null)
        {
            text = Muted(detail, 12, wrap: true);
            text.TextAlignment = TextAlignment.Center;
            text.HorizontalAlignment = HorizontalAlignment.Center;
        }
        if (action is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Center;
        // Как пустые состояния на Mac: заливка карточки без рамки, скругление 16.
        return new Border { Child = V(8, head, text, action), Padding = new Thickness(16, 30, 16, 30), Background = Res("Card"), CornerRadius = new CornerRadius(16) };
    }

    public static T Also<T>(this T value, Action<T> configure)
    {
        configure(value);
        return value;
    }

    /// <summary>Отцепляет элемент от прежнего родителя: поля ввода живут между перестройками страницы.</summary>
    public static T Reuse<T>(T element) where T : FrameworkElement
    {
        switch (element.Parent)
        {
            case Panel panel: panel.Children.Remove(element); break;
            case ContentControl control: control.Content = null; break;
            case Decorator decorator: decorator.Child = null; break;
        }
        element.Margin = new Thickness(0);
        return element;
    }

    public static T Margin<T>(this T element, double left, double top, double right, double bottom) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, right, bottom);
        return element;
    }

    public static T Width<T>(this T element, double width) where T : FrameworkElement
    {
        element.Width = width;
        return element;
    }

    public static T OnClick<T>(this T element, Action action) where T : UIElement
    {
        element.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        if (element is FrameworkElement fe) fe.Cursor = Cursors.Hand;
        return element;
    }

    public static T Tip<T>(this T element, string tip) where T : FrameworkElement => element.Hint(tip);

    /// <summary>Открывает ссылку, папку или файл. Если Windows не смог, об этом сказано в острове: молча ничего не происходит только при успехе.</summary>
    public static void Open(string target)
    {
        try
        {
            if (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }) is { } p) p.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            S.Say(L.T($"Не удалось открыть {Visor.Core.Text.OneLine(target, 60)}: {e.Message}"));
        }
    }
}

/// <summary>Страница раскрытого острова. Строит себя заново по Refresh, поля ввода держит у себя.</summary>
public abstract class Page
{
    protected readonly ContentControl Host = new() { Focusable = false };

    public UIElement View => Host;

    /// <summary>Перестроить содержимое из текущего состояния.</summary>
    public abstract void Refresh();

    /// <summary>Вкладку открыли.</summary>
    public virtual void Shown() => Refresh();

    /// <summary>Команда с клавиатуры (KeyRouter), пока вкладка открыта и фокус не в поле ввода.</summary>
    public virtual bool Run(Visor.Core.IslandCommand command) => false;

    /// <summary>Раз в секунду (таймеры, часы).</summary>
    public virtual void Tick() { }

    /// <summary>Каждый кадр, пока страница открыта (сотые секундомера).</summary>
    public virtual void Frame() { }

    // Точечное обновление: страница перестраивается, только когда изменилась её структура (shape),
    // а раз в секунду меняются одни «живые» тексты. Прокрутка, наведение и открытые списки при этом не сбрасываются.

    private readonly List<Action> _live = [];
    private string? _shape;

    /// <summary>Запоминает, как обновлять элемент, и сразу применяет.</summary>
    protected T Live<T>(T element, Action<T> update)
    {
        update(element);
        _live.Add(() => update(element));
        return element;
    }

    protected void Sync(string shape, Action build)
    {
        if (shape == _shape && Host.Content != null)
        {
            foreach (var update in _live) update();
            return;
        }
        _live.Clear();
        _shape = shape;
        build();
    }

    /// <summary>Следующий Refresh перестроит страницу целиком.</summary>
    protected void Invalidate() => _shape = null;

    /// <summary>Перестраивает, только если фокус не в поле ввода этой страницы: иначе текст и курсор сбросились бы.</summary>
    protected bool Typing => Keyboard.FocusedElement is TextBox or PasswordBox && Host.IsKeyboardFocusWithin;
}
