using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Подсказки острова, как HintCenter на Mac: одна на весь остров, рисует её сам остров поверх страницы.
/// Системный ToolTip здесь не используется: это отдельное окно, которое у неактивного окна появляется не всегда.</summary>
internal static class HintCenter
{
    private static readonly DispatcherTimer Pending = new() { Interval = TimeSpan.FromMilliseconds(HintRules.FirstDelayMs) };
    private static Canvas? _layer;
    private static FrameworkElement? _owner;
    private static FrameworkElement? _waiting;
    private static Hint? _waitingHint;
    private static DateTimeOffset _lastHidden = DateTimeOffset.MinValue;

    static HintCenter()
    {
        Pending.Tick += (_, _) =>
        {
            Pending.Stop();
            if (_waiting is { } owner && _waitingHint is { } hint) Show(owner, hint);
        };
    }

    /// <summary>Слой раскрытого острова, в котором рисуется пузырёк.</summary>
    public static void Use(Canvas layer) => _layer = layer;

    public static void Attach(FrameworkElement element, Hint hint)
    {
        element.ToolTip = null;
        System.Windows.Automation.AutomationProperties.SetHelpText(element, hint.Detail ?? "");
        element.MouseEnter += (_, _) => Enter(element, hint);
        element.MouseLeave += (_, _) => Leave(element);
        element.Unloaded += (_, _) => Leave(element);
    }

    private static void Enter(FrameworkElement owner, Hint hint)
    {
        Pending.Stop();
        if (HintRules.ShowsAtOnce(_owner != null, _lastHidden, DateTimeOffset.UtcNow))
        {
            Show(owner, hint);
            return;
        }
        _waiting = owner;
        _waitingHint = hint;
        Pending.Start();
    }

    private static void Leave(FrameworkElement owner)
    {
        if (_waiting == owner)
        {
            Pending.Stop();
            _waiting = null;
        }
        if (_owner != owner) return;
        Hide();
        _lastHidden = DateTimeOffset.UtcNow;
    }

    /// <summary>Нажатие, клавиша или прокрутка прячут подсказку: человек уже действует, она мешает.</summary>
    public static void Dismiss()
    {
        Pending.Stop();
        _waiting = null;
        if (_owner == null) return;
        Hide();
        _lastHidden = DateTimeOffset.MinValue;
    }

    private static void Hide()
    {
        _owner = null;
        _layer?.Children.Clear();
    }

    /// <summary>Показать сразу, без наведения (снимки самопроверки).</summary>
    public static void Preview(FrameworkElement owner, Hint hint) => Show(owner, hint);

    private static void Show(FrameworkElement owner, Hint hint)
    {
        if (_layer is not { } layer) return;
        Rect rect;
        // Кнопка может быть не в окне острова (пипетка) или уже снята со страницы: тогда общего предка нет.
        try { rect = owner.TransformToVisual(layer).TransformBounds(new Rect(owner.RenderSize)); }
        catch (InvalidOperationException) { return; }
        var bubble = Bubble(hint);
        bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = bubble.DesiredSize;
        var (x, y) = HintRules.Position(rect.X, rect.Y, rect.Width, rect.Height, size.Width, size.Height, layer.ActualWidth, layer.ActualHeight);
        Canvas.SetLeft(bubble, x);
        Canvas.SetTop(bubble, y);
        layer.Children.Clear();
        layer.Children.Add(bubble);
        _owner = owner;
        _waiting = null;
    }

    /// <summary>Пузырёк: название и клавиши в строку, ниже пояснение. Ширина 240, если есть пояснение.</summary>
    public static Border Bubble(Hint hint)
    {
        var head = new DockPanel { LastChildFill = true };
        if (hint.KeyList.Count > 0)
        {
            var keys = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            for (var i = 0; i < hint.KeyList.Count; i++)
            {
                if (i > 0) keys.Children.Add(U.Muted("или", 10).Margin(3, 0, 3, 0));
                keys.Children.Add(KeyCap(hint.KeyList[i]));
            }
            DockPanel.SetDock(keys, Dock.Right);
            head.Children.Add(keys);
        }
        head.Children.Add(U.T(hint.Title, 12, weight: FontWeights.SemiBold));
        var body = new StackPanel();
        body.Children.Add(head);
        if (hint.Detail != null) body.Children.Add(U.Muted(hint.Detail, 11, wrap: true).Margin(0, 4, 0, 0));
        var bubble = new Border
        {
            Child = body,
            Padding = new Thickness(10, 8, 10, 8),
            Background = U.Hex("#FF242424"),
            BorderBrush = U.Res("CardBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            IsHitTestVisible = false,
            MaxWidth = 320,
        };
        if (hint.Detail != null) bubble.Width = HintRules.DetailWidth;
        return bubble;
    }

    public static Border KeyCap(string text) => new()
    {
        Child = U.T(text, 10.5, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center),
        Padding = new Thickness(5, 0, 5, 0),
        MinWidth = 18,
        MinHeight = 18,
        Background = U.Hex("#1FFFFFFF"),
        BorderBrush = U.Hex("#2EFFFFFF"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(5),
    };
}
