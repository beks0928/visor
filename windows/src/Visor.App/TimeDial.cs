using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Visor.Core;

namespace Visor.App;

/// <summary>Круг выбора времени (как на Mac): внутри два барабана, минуты и секунды. Тянуть цифры вверх-вниз,
/// крутить колёсиком, нажать на минуты или секунды и набрать число, нажать на круг мимо цифр и набрать время целиком
/// (1-3-0 — это 1:30). Всё работает сразу, ничего не переключается.</summary>
internal sealed class TimeDial : Grid
{
    private const double Row = 40;

    public int Value { get; private set; }
    public event Action<int>? Changed;

    private readonly RingGauge _ring;
    private readonly Ellipse _outline;
    private readonly Drum _minutes;
    private readonly Drum _seconds;
    private readonly TextBox _keys;
    private readonly DialInput _input = new();

    public TimeDial(int value, double size = 196)
    {
        Value = Math.Clamp(value, 0, TimeDialRules.Max);
        Width = size;
        Height = size;
        Background = Brushes.Transparent;
        Cursor = Cursors.IBeam;
        _ring = new RingGauge { Thickness = 9 };
        _outline = new Ellipse { Stroke = U.Res("Waiting"), StrokeThickness = 2, Margin = new Thickness(-7), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        Children.Add(_ring);
        Children.Add(_outline);
        _minutes = new Drum(this, minutes: true);
        _seconds = new Drum(this, minutes: false);
        var colon = U.T(":", 34, weight: FontWeights.SemiBold);
        colon.Opacity = 0.55;
        colon.VerticalAlignment = VerticalAlignment.Center;
        colon.Margin = new Thickness(2, -4, 2, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_minutes.View);
        row.Children.Add(colon);
        row.Children.Add(_seconds.View);
        // Цифры и барабаны меняются вместе с кругом: размер задан для круга в 196.
        if (Math.Abs(size - 196) > 0.5) row.LayoutTransform = new ScaleTransform(size / 196, size / 196);
        Children.Add(row);
        // Клавиши ловит невидимое поле: остров и подсказки считают, что идёт набор, и не перехватывают цифры.
        _keys = new TextBox { Width = 1, Height = 1, Opacity = 0, IsTabStop = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        _keys.PreviewKeyDown += OnKey;
        _keys.PreviewTextInput += (_, e) => e.Handled = true;
        _keys.LostKeyboardFocus += (_, _) => { _input.End(); Paint(); };
        Children.Add(_keys);
        // Нажатие на круг мимо цифр: набирать время целиком.
        MouseLeftButtonDown += (_, e) => { if (!e.Handled) { Begin(DialInput.Field.Whole); e.Handled = true; } };
        AutomationProperties(this, L.T("Время таймера"));
        Paint();
    }

    private static void AutomationProperties(UIElement element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    /// <summary>Значение снаружи (заготовка «Фокус 25»).</summary>
    public void Set(int value)
    {
        Value = Math.Clamp(value, 0, TimeDialRules.Max);
        Paint();
    }

    private void Update(int value)
    {
        value = Math.Clamp(value, 0, TimeDialRules.Max);
        if (value == Value) { Paint(); return; }
        Value = value;
        Paint();
        Changed?.Invoke(value);
    }

    private void Begin(DialInput.Field field)
    {
        _input.Begin(field);
        _keys.Focus();
        Keyboard.Focus(_keys);
        Paint();
    }

    private void Paint()
    {
        _ring.Fraction = Value % 3600 / 3600.0;
        _minutes.Paint(Value / 60, _input.Mode == DialInput.Field.Minutes);
        _seconds.Paint(Value % 60, _input.Mode == DialInput.Field.Seconds);
        _outline.Visibility = _input.Mode == DialInput.Field.Whole ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_input.Mode is not { } mode) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        char? digit = key switch
        {
            >= Key.D0 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.None => (char)('0' + (key - Key.D0)),
            >= Key.NumPad0 and <= Key.NumPad9 => (char)('0' + (key - Key.NumPad0)),
            _ => null,
        };
        if (digit is { } d) Update(_input.Type(d, Value));
        else if (key is Key.Up or Key.Down)
        {
            var step = key == Key.Up ? 1 : -1;
            (mode == DialInput.Field.Minutes ? _minutes : _seconds).Roll(step);
        }
        else if (key == Key.Right || (key == Key.Tab && Keyboard.Modifiers != ModifierKeys.Shift)) { _input.Switch(DialInput.Field.Seconds); Paint(); }
        else if (key == Key.Left || (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift)) { _input.Switch(DialInput.Field.Minutes); Paint(); }
        else if (key == Key.Back) Update(_input.Back(Value));
        else if (key is Key.Enter or Key.Escape)
        {
            _input.End();
            Keyboard.ClearFocus();
            Paint();
        }
        else return;
        e.Handled = true;
    }

    /// <summary>Барабан: пять строк, звучащая посередине. Тянется за мышью, крутится колёсиком, нажатие — ввод цифр.</summary>
    private sealed class Drum
    {
        public readonly Border View;
        private readonly StackPanel _list = new();
        private readonly TranslateTransform _shift = new(0, -Row);
        private readonly TextBlock[] _rows = new TextBlock[5];
        private readonly Border[] _cells = new Border[5];
        private readonly TimeDial _dial;
        private readonly bool _minutes;
        private double _offset;
        private double _lastY, _startY;
        private bool _moved;

        public Drum(TimeDial dial, bool minutes)
        {
            _dial = dial;
            _minutes = minutes;
            for (var i = 0; i < 5; i++)
            {
                // Каждая строка — ячейка ровно в строку высотой, цифры по её центру: крупная звучащая не сдвигает соседние.
                var t = U.T("", i == 2 ? 44 : 22, weight: FontWeights.SemiBold);
                t.TextAlignment = TextAlignment.Center;
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
                _rows[i] = t;
                _cells[i] = new Border { Height = Row, Child = t, Opacity = i == 2 ? 1 : 0.45 };
                _list.Children.Add(_cells[i]);
            }
            _list.RenderTransform = _shift;
            _list.Width = 72;
            // Холст, а не сетка: сетка обрезала бы список по своей высоте ещё до сдвига, и нижняя строка пропадала.
            var clip = new Canvas { Height = Row * 3, Width = 72, ClipToBounds = true, Background = Brushes.Transparent };
            clip.Children.Add(_list);
            View = new Border { Child = clip, CornerRadius = new CornerRadius(14), Cursor = Cursors.SizeNS, Background = Brushes.Transparent };
            AutomationProperties(View, minutes ? L.T("Минуты") : L.T("Секунды"));
            View.MouseLeftButtonDown += Down;
            View.MouseMove += Move;
            View.MouseLeftButtonUp += Up;
            View.MouseWheel += (_, e) => { Roll(e.Delta > 0 ? 1 : -1); e.Handled = true; };
        }

        public void Paint(int current, bool focused)
        {
            var max = _minutes ? 100 : 60;
            for (var i = 0; i < 5; i++)
            {
                _rows[i].Text = ((current + i - 2 + max) % max).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                _rows[i].Foreground = i == 2 ? U.Res("Text") : U.Res("Muted");
            }
            View.Background = focused ? new SolidColorBrush(Color.FromArgb(0x33, 0xF5, 0xA5, 0x24)) : Brushes.Transparent;
            if (!_shift.HasAnimatedProperties) _shift.Y = -Row + _offset;
        }

        /// <summary>Шаг с прокруткой: новое число въезжает снизу (больше) или сверху (меньше).</summary>
        public void Roll(int delta)
        {
            _dial.Update(TimeDialRules.Roll(_dial.Value, _minutes, delta));
            Settle(-Row + (delta > 0 ? Row : -Row), 160);
        }

        private void Down(object sender, MouseButtonEventArgs e)
        {
            _shift.BeginAnimation(TranslateTransform.YProperty, null);
            _lastY = _startY = e.GetPosition(_dial).Y;
            _moved = false;
            View.CaptureMouse();
            e.Handled = true;
        }

        private void Move(object sender, MouseEventArgs e)
        {
            if (!View.IsMouseCaptured) return;
            var y = e.GetPosition(_dial).Y;
            if (!_moved && Math.Abs(y - _startY) < 4) return;
            _moved = true;
            _offset += (y - _lastY) * 1.5;
            _lastY = y;
            while (_offset >= Row) { _offset -= Row; _dial.Update(TimeDialRules.Roll(_dial.Value, _minutes, -1)); }
            while (_offset <= -Row) { _offset += Row; _dial.Update(TimeDialRules.Roll(_dial.Value, _minutes, 1)); }
            _shift.Y = -Row + _offset;
        }

        private void Up(object sender, MouseButtonEventArgs e)
        {
            View.ReleaseMouseCapture();
            var from = -Row + _offset;
            _offset = 0;
            if (!_moved) _dial.Begin(_minutes ? DialInput.Field.Minutes : DialInput.Field.Seconds);
            else Settle(from, 180);
            e.Handled = true;
        }

        /// <summary>Доезд строк на место. Анимация не держит значение после конца: дальше барабан снова идёт за мышью.</summary>
        private void Settle(double from, int ms)
        {
            _shift.Y = -Row;
            _shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, -Row, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
        }
    }
}
