using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Глазик и/или таблетка сверху по центру экрана; по клику раскрывается остров со всеми вкладками Mac-версии.</summary>
public partial class IslandWindow : Window
{
    private readonly DispatcherTimer _frame = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Dictionary<IslandTab, Page> _pages = new();
    private SettingsPage? _settings;
    private bool _isOpen;
    private bool _showSettings;
    private int _rotation;
    private DateTime _rotatedAt = DateTime.UtcNow;
    private DateTime _mouseInsideAt = DateTime.UtcNow;
    private long _lastSecond = -1;
    private Vector _pupil;
    private bool _hovering;
    private nint _hwnd;
    private ContextMenu? _menu;

    public IslandWindow()
    {
        InitializeComponent();
        _frame.Tick += (_, _) => OnFrame();
        SourceInitialized += (_, _) => OnSourceInitialized();
        SizeChanged += (_, _) => Recenter();
        Deactivated += (_, _) => { if (S.Prefs.CloseOnOutsideClick) Collapse(); };
        PreviewKeyDown += OnKey;
        DragEnter += (_, e) =>
        {
            // Файл тащат к острову: он раскрывается на полке, бросать можно прямо на него.
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (!_isOpen || _showSettings || S.Prefs.Tab != IslandTab.Shelf) Expand(IslandTab.Shelf);
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) S.Shelf.Add(files);
        };
        ClosedBar.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _menu = IslandMenu.Build(this);
            _menu.PlacementTarget = ClosedBar;
            _menu.IsOpen = true;
        };
        S.Changed += () => Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);
        S.Agents.NeedsAnswer += () => Expand(IslandTab.Agents);
        Loaded += (_, _) =>
        {
            BuildRail();
            Refresh();
            _frame.Start();
        };
    }

    // Окно

    private void OnSourceInitialized()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(_hwnd, GwlExStyle);
        SetWindowLongPtr(_hwnd, GwlExStyle, (nint)((long)style | WsExToolWindow)); // нет в панели задач и в Alt+Tab
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        RegisterHotKey();
        S.Prefs.Changed += RegisterHotKey;
    }

    private HotKeyChoice? _registered;

    /// <summary>Клавишу уже занял кто-то другой.</summary>
    public bool HotKeyBusy { get; private set; }

    private void RegisterHotKey()
    {
        if (_hwnd == 0 || _registered == S.Prefs.HotKey) return;
        _registered = S.Prefs.HotKey;
        HotKeyBusy = !GlobalHotKey.Register(_hwnd, S.Prefs.HotKey);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == GlobalHotKey.Message && wParam == GlobalHotKey.Id)
        {
            handled = true;
            if (_isOpen) Collapse(); else Expand();
        }
        return 0;
    }

    private void Recenter()
    {
        Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
        Top = 0;
    }

    public void Expand(IslandTab? tab = null, SettingsTab? settings = null)
    {
        if (S.Prefs.TemporarilyHidden(DateTimeOffset.UtcNow)) S.Prefs.SetHiddenUntil(null);
        if (tab is { } t && S.Prefs.EnabledTabs.Contains(t)) S.Prefs.Select(t);
        _showSettings = settings != null;
        if (settings is { } st) Settings().Select(st);
        _isOpen = true;
        _mouseInsideAt = DateTime.UtcNow;
        ClosedBar.Visibility = Visibility.Collapsed;
        OpenPanel.Visibility = Visibility.Visible;
        Visibility = Visibility.Visible;
        ShowPage();
        Activate();
        Focus();
    }

    public void Collapse()
    {
        if (!_isOpen) return;
        _isOpen = false;
        OpenPanel.Visibility = Visibility.Collapsed;
        ClosedBar.Visibility = Visibility.Visible;
        Refresh();
    }

    private SettingsPage Settings() => _settings ??= new SettingsPage(this);

    private Page Current => _showSettings ? Settings() : PageFor(S.Prefs.Tab);

    private Page PageFor(IslandTab tab)
    {
        if (_pages.TryGetValue(tab, out var page)) return page;
        page = tab switch
        {
            IslandTab.Agents => new AgentsPage(this),
            IslandTab.Chat => new ChatPage(this),
            IslandTab.Time => new TimePage(),
            IslandTab.Plans => new PlansPage(this),
            IslandTab.Clipboard => new ClipboardPage(),
            IslandTab.Tools => new ToolsPage(),
            IslandTab.Shelf => new ShelfPage(),
            IslandTab.Dev => new DevPage(),
            _ => new MediaPage(),
        };
        return _pages[tab] = page;
    }

    private void ShowPage()
    {
        var page = Current;
        PageHost.Content = page.View;
        page.Shown();
        BuildRail();
    }

    public void SelectTab(IslandTab tab)
    {
        _showSettings = false;
        S.Prefs.Select(tab);
        ShowPage();
    }

    public void OpenSettings(SettingsTab tab)
    {
        if (!_isOpen)
        {
            Expand(settings: tab);
            return;
        }
        _showSettings = true;
        Settings().Select(tab);
        ShowPage();
    }

    /// <summary>Шапка как на Mac: значки вкладок (у выбранной ещё и название), «+», справа настройки, звук и «свернуть».</summary>
    private void BuildRail()
    {
        TabRail.Children.Clear();
        var tabs = S.Prefs.VisibleTabs;
        for (var i = 0; i < tabs.Count; i++)
        {
            var tab = tabs[i];
            var selected = !_showSettings && tab == S.Prefs.Tab;
            TabRail.Children.Add(HeaderIcon(tab.Glyph(), tab.Title(), selected, true, tab.Detail(), i < 9 ? (i + 1).ToString() : null, () => SelectTab(tab)));
        }
        TabRail.Children.Add(HeaderIcon("\uE710", "Вкладки и модули", _showSettings && Settings().Current == SettingsTab.Tabs, false,
            "Какие вкладки видны и в каком порядке.", "=", () => OpenSettings(SettingsTab.Tabs)));
        var right = (StackPanel)((DockPanel)TabRail.Parent).Children[0];
        right.Children.Clear();
        right.Children.Add(HeaderIcon("\uE713", "Настройки", _showSettings && Settings().Current != SettingsTab.Tabs, false,
            "Остров, вкладки, клавиши, звуки, агенты, календари, «не засыпать» и чат.", ",", () =>
            {
                _showSettings = !_showSettings;
                ShowPage();
            }));
        right.Children.Add(HeaderIcon(S.Sound.Muted ? "\uE74F" : "\uE767", S.Sound.Muted ? "Включить звук" : "Выключить звук", false, false,
            "Звуки Visor: агент закончил, нужен ответ, таймер.", "M", () => S.Sound.SetMuted(!S.Sound.Muted)));
        right.Children.Add(HeaderIcon("\uE711", "Свернуть", false, false, "Остров уходит обратно наверх.", "Esc", Collapse));
    }

    private static Button HeaderIcon(string glyph, string title, bool selected, bool showsTitle, string detail, string? key, Action action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(U.Icon(glyph, 15, selected ? U.Res("Text") : null).Also(t => t.Foreground = selected ? U.Res("Text") : U.Res("Muted")));
        if (selected && showsTitle) content.Children.Add(U.T(title, 12.5, weight: FontWeights.Medium).Margin(7, 0, 0, 0));
        var tip = U.V(2, U.T(title, 12, weight: FontWeights.SemiBold), U.Muted(detail, 11.5, wrap: true), key != null ? U.Muted("Клавиша: " + key, 11) : null);
        var b = new Button
        {
            Content = content, Style = U.Style("PillButton"), Tag = selected ? "Selected" : "Flat", Height = 34, MinWidth = 34,
            Padding = new Thickness(selected && showsTitle ? 11 : 0, 0, selected && showsTitle ? 11 : 0, 0), Margin = new Thickness(0, 0, 2, 0),
            ToolTip = new ToolTip { Content = tip },
        };
        U.AutomationName(b, title);
        b.Click += (_, _) => action();
        return b;
    }

    private void ClosedBar_LeftClick(object sender, MouseButtonEventArgs e)
    {
        // Нажатие на таблетку открывает остров сразу на её вкладке: время на «Время», песня на «Медиа».
        var pill = CurrentPill();
        if (PillArea.IsMouseOver && pill is { Kind: PillKind.Update })
        {
            OpenSettings(SettingsTab.General);
            return;
        }
        if (PillArea.IsMouseOver && pill != null)
        {
            Expand(pill.Kind switch
            {
                PillKind.Timer or PillKind.Alarm or PillKind.Stopwatch or PillKind.Clock => IslandTab.Time,
                PillKind.Music => IslandTab.Media,
                PillKind.Meeting or PillKind.Tasks => IslandTab.Plans,
                PillKind.Battery => IslandTab.Dev,
                _ => IslandTab.Agents,
            });
            if (pill.Kind == PillKind.Stopwatch && _pages.GetValueOrDefault(IslandTab.Time) is TimePage tp) tp.Show(TimeSub.Stopwatch);
            return;
        }
        Expand();
    }

    private void ToggleSettings()
    {
        _showSettings = !_showSettings;
        ShowPage();
    }

    public void Quit()
    {
        S.Stop();
        Close();
        Application.Current.Shutdown();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!_isOpen) return;
        if (e.Key == Key.Escape && Keyboard.FocusedElement is not (TextBox or PasswordBox) && !_showSettings && Current.Key(Key.Escape))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (_showSettings) ToggleSettings();
            else Collapse();
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBox or PasswordBox || !S.Prefs.KeyboardControl) return;
        var tabs = S.Prefs.VisibleTabs;
        if (!_showSettings && e.Key is Key.Left or Key.Right && Keyboard.Modifiers == ModifierKeys.None)
        {
            var index = tabs.IndexOf(S.Prefs.Tab);
            SelectTab(tabs[(index + (e.Key == Key.Right ? 1 : tabs.Count - 1)) % tabs.Count]);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.None && !_showSettings && S.Prefs.Tab != IslandTab.Media)
        {
            S.Sound.SetMuted(!S.Sound.Muted);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.None)
        {
            ToggleSettings();
            e.Handled = true;
            return;
        }
        if (e.Key is Key.OemPlus && Keyboard.Modifiers == ModifierKeys.None)
        {
            OpenSettings(SettingsTab.Tabs);
            e.Handled = true;
            return;
        }
        if (e.Key is >= Key.D1 and <= Key.D9 && Keyboard.Modifiers == ModifierKeys.None)
        {
            var n = e.Key - Key.D1;
            if (n < tabs.Count) SelectTab(tabs[n]);
            e.Handled = true;
            return;
        }
        if (Current.Key(e.Key)) e.Handled = true;
    }

    // Кадр: глазик каждый кадр, остальное раз в секунду

    private void OnFrame()
    {
        var now = DateTime.UtcNow;
        var second = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (second != _lastSecond)
        {
            _lastSecond = second;
            if (!_isOpen && (now - _rotatedAt).TotalSeconds >= S.Prefs.RotationSeconds)
            {
                _rotation++;
                _rotatedAt = now;
            }
            Refresh();
            if (_isOpen) Current.Tick();
        }
        if (_isOpen)
        {
            // Курсор ушёл с острова: через N секунд он сворачивается сам, если в нём ничего не пишут.
            var typing = Keyboard.FocusedElement is TextBox or PasswordBox;
            if (IsMouseOver || typing || _menu?.IsOpen == true) _mouseInsideAt = now;
            else if (S.Prefs.AutoCloseSeconds > 0 && (now - _mouseInsideAt).TotalSeconds > S.Prefs.AutoCloseSeconds) Collapse();
        }
        else if (Eye.IsVisible) UpdateEye();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    /// <summary>Зрачок смотрит на курсор, при наведении возвращается в центр, от кольца расходится круг.</summary>
    private void UpdateEye()
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target || !GetCursorPos(out var cursor)) return;
        var toDip = target.TransformFromDevice;
        var mouse = toDip.Transform(new Point(cursor.X, cursor.Y));
        var center = toDip.Transform(Eye.PointToScreen(new Point(Eye.ActualWidth / 2, Eye.ActualHeight / 2)));
        var barTopLeft = toDip.Transform(ClosedBar.PointToScreen(new Point(0, 0)));
        var hovering = new Rect(barTopLeft, ClosedBar.RenderSize).Contains(mouse);
        if (hovering && !_hovering) Ripple();
        _hovering = hovering;
        var (x, y) = EyeMath.Offset(mouse.X, mouse.Y, center.X, center.Y);
        var goal = hovering ? new Vector() : new Vector(x, y);
        _pupil += (goal - _pupil) * (hovering ? 0.25 : 0.6);
        PupilShift.X = _pupil.X;
        PupilShift.Y = _pupil.Y;
    }

    private void Ripple()
    {
        var duration = TimeSpan.FromMilliseconds(700);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        RippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 1.9, duration) { EasingFunction = ease });
        RippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.9, duration) { EasingFunction = ease });
        EyeRipple.BeginAnimation(OpacityProperty, new DoubleAnimation(0.8, 0, duration) { EasingFunction = ease });
    }

    // Отрисовка

    private PillState? CurrentPill() => Updater.Flash ?? Pills.Current(Pills.Items(S.PillInputs(), S.Prefs.HiddenCapsules), _rotation, S.Alarm.Ringing);

    private void Refresh()
    {
        var hidden = S.Prefs.TemporarilyHidden(DateTimeOffset.UtcNow);
        Visibility = hidden && !_isOpen ? Visibility.Hidden : Visibility.Visible;
        if (_isOpen)
        {
            BuildRail();
            if (!IsTyping(Current)) Current.Refresh();
            return;
        }

        var look = S.Prefs.Look;
        var items = Pills.Items(S.PillInputs(), S.Prefs.HiddenCapsules);
        var pill = Updater.Flash ?? Pills.Current(items, _rotation, S.Alarm.Ringing);
        var showPill = look.ShowsPill() && pill != null;
        Eye.Visibility = look.ShowsEye() ? Visibility.Visible : Visibility.Collapsed;
        PillArea.Visibility = showPill ? Visibility.Visible : Visibility.Collapsed;
        // Поменять стороны: таблетка слева, глазик справа.
        if (Wings.Children[0] != (S.Prefs.SwapSides ? (UIElement)PillArea : Eye))
        {
            Wings.Children.Clear();
            if (S.Prefs.SwapSides)
            {
                Wings.Children.Add(PillArea);
                Wings.Children.Add(Eye);
            }
            else
            {
                Wings.Children.Add(Eye);
                Wings.Children.Add(PillArea);
            }
        }
        var both = look == IslandLook.Both && showPill;
        PillArea.Margin = new Thickness(both && !S.Prefs.SwapSides ? 10 : 0, 0, both && S.Prefs.SwapSides ? 10 : 0, 0);

        // Глазик: кольцо — агент, зрачок — его состояние. Без агентов зрачок показывает таймер.
        var summary = S.Agents.Summary;
        EyeRing.Stroke = U.Hex(summary.State == AgentState.Idle ? "#B3FFFFFF" : summary.Agent.Color());
        EyeRipple.Stroke = EyeRing.Stroke;
        var now = DateTimeOffset.UtcNow;
        var state = summary.State != AgentState.Idle ? summary.State
            : S.Timer.IsFinished ? AgentState.Done
            : S.Timer.IsWarning(now) ? AgentState.Waiting
            : S.Timer.IsRunning ? AgentState.Working
            : AgentState.Idle;
        Pupil.Fill = U.Hex(state.Color());

        if (pill != null) DrawPill(pill, items.Count);
    }

    private static bool IsTyping(Page page) => Keyboard.FocusedElement is TextBox or PasswordBox && page.View.IsKeyboardFocusWithin;

    private void DrawPill(PillState pill, int count)
    {
        var timer = pill.Kind is PillKind.Timer;
        PillTimer.Visibility = timer ? Visibility.Visible : Visibility.Collapsed;
        PillDot.Visibility = pill.Color != null ? Visibility.Visible : Visibility.Collapsed;
        if (pill.Color != null) PillDot.Fill = U.Hex(pill.Color);
        var glyph = pill.Kind switch
        {
            PillKind.Clock => "",
            PillKind.Stopwatch => "",
            PillKind.Meeting => "",
            PillKind.Music => pill.Playing ? "" : "",
            PillKind.Tasks => "",
            PillKind.Battery => "",
            PillKind.Update => "\uE896",
            PillKind.Alarm => "",
            _ => "",
        };
        PillIcon.Text = glyph;
        PillIcon.Visibility = glyph.Length > 0 && !timer ? Visibility.Visible : Visibility.Collapsed;
        PillIcon.Foreground = pill.Kind switch
        {
            PillKind.Battery => U.Res("Error"),
            PillKind.Update => U.Res("Done"),
            PillKind.Alarm => U.Res("Waiting"),
            _ => Brushes.White,
        };
        PillText.Text = pill.Text;
        PillText.MaxWidth = pill.Kind is PillKind.Music or PillKind.Meeting ? 110 : double.PositiveInfinity;
        PillText.Foreground = pill.Dim ? U.Res("Muted") : Brushes.White;
        PillText.FontSize = pill.Kind == PillKind.Clock ? 12 : 11.5;
        PillRing.Fraction = pill.Fraction;
        PillRing.Stroke = pill.Warn ? U.Res("Waiting") : Brushes.White;
        PillMinutes.Text = timer ? ((int)Math.Ceiling(S.Timer.Remaining(DateTimeOffset.UtcNow) / 60)).ToString() : "";
        Pill.BorderBrush = pill.Warn ? U.Hex("#B3FFB554") : U.Res("CardBorder");

        // Точки справа: сколько таблеток в ротации и какая сейчас.
        PillDots.Children.Clear();
        if (count > 1 && pill.Kind != PillKind.Alarm)
            for (var i = 0; i < count; i++)
                PillDots.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 4, Height = 4, Margin = new Thickness(0, 1.5, 0, 1.5),
                    Fill = i == _rotation % count ? Brushes.White : U.Hex("#FF404040"),
                });
    }

    protected override void OnClosed(EventArgs e)
    {
        _frame.Stop();
        base.OnClosed(e);
    }

    // Win32

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hWnd, int index, nint value);
}

/// <summary>Меню по правому клику: вид, стороны, скрыть на время, что показывать в таблетке, скорость, без звука, настройки.</summary>
internal static class IslandMenu
{
    private static MenuItem Item(string header, Action click, bool? check = null)
    {
        var item = new MenuItem { Header = header, IsCheckable = check != null, IsChecked = check == true };
        item.Click += (_, _) => click();
        return item;
    }

    private static MenuItem Sub(string header, params object[] items)
    {
        var item = new MenuItem { Header = header };
        foreach (var i in items) item.Items.Add(i);
        return item;
    }

    public static ContextMenu Build(IslandWindow window)
    {
        var p = S.Prefs;
        var menu = new ContextMenu();
        foreach (var look in IslandLookText.All) menu.Items.Add(Item(look.Title(), () => p.SetLook(look), p.Look == look));
        menu.Items.Add(Item(p.SwapSides ? "Глазик слева, таблетка справа" : "Таблетка слева, глазик справа", () => p.SetSwapSides(!p.SwapSides)));
        menu.Items.Add(Sub("Скрыть на время",
            Item("На 15 минут", () => p.SetHiddenUntil(DateTimeOffset.UtcNow.AddMinutes(15))),
            Item("На час", () => p.SetHiddenUntil(DateTimeOffset.UtcNow.AddHours(1))),
            Item("До перезапуска Visor", () => p.SetHiddenUntil(DateTimeOffset.MaxValue))));
        var kinds = Sub("Что показывать в таблетке");
        foreach (var (kind, title) in CapsuleKinds.Menu)
            kinds.Items.Add(Item(title, () => p.SetCapsuleHidden(kind, !p.HiddenCapsules.Contains(kind)), !p.HiddenCapsules.Contains(kind)));
        menu.Items.Add(kinds);
        var rotation = Sub("Менять таблетку каждые");
        foreach (var s in IslandPrefs.RotationOptions) rotation.Items.Add(Item($"{s} с", () => p.SetRotation(s), p.RotationSeconds == s));
        menu.Items.Add(rotation);
        menu.Items.Add(new Separator());
        var awake = Sub("Не засыпать");
        if (S.Awake.Active) awake.Items.Add(Item("Выключить", S.Awake.Disable));
        else
            foreach (var (seconds, title) in AwakeOptions.All)
                awake.Items.Add(Item(seconds == 0 ? "Пока не выключу" : "На " + title, () => S.Awake.Enable(seconds, AwakeOptions.Display)));
        menu.Items.Add(awake);
        menu.Items.Add(Item("Без звука", () => S.Sound.SetMuted(!S.Sound.Muted), S.Sound.Muted));
        menu.Items.Add(new Separator());
        if (Updater.Available) menu.Items.Add(Item($"Обновить до {Updater.Latest}", Updater.Install));
        menu.Items.Add(Item("Настройки Visor…", () => window.OpenSettings(SettingsTab.General)));
        menu.Items.Add(Item("Выйти из Visor", window.Quit));
        return menu;
    }
}

internal static class AwakeOptions
{
    public static readonly (int Seconds, string Title)[] All = [(30 * 60, "30 минут"), (3600, "1 час"), (2 * 3600, "2 часа"), (5 * 3600, "5 часов"), (0, "")];

    /// <summary>Держать включённым и экран, а не только компьютер.</summary>
    public static bool Display => S.Defaults.Bool("awake.display") ?? false;
}
