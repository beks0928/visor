using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Глазик и/или таблетка у края экрана; по клику раскрывается остров со всеми вкладками Mac-версии.
/// Плашку можно перетащить к любому краю любого монитора: она прилипает, место запоминается.</summary>
public partial class IslandWindow : Window
{
    private readonly DispatcherTimer _frame = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Dictionary<IslandTab, Page> _pages = new();
    private readonly bool _snapshot;
    private SettingsPage? _settings;
    private AddPage? _add;
    private bool _isOpen;
    private IslandPageKind _page;
    private int _rotation;
    private DateTime _rotatedAt = DateTime.UtcNow;
    private DateTime _mouseInsideAt = DateTime.UtcNow;
    private long _lastSecond = -1;
    private Vector _pupil;
    private bool _hovering;
    private nint _hwnd;
    private nint _previousWindow;
    private ContextMenu? _menu;

    /// <summary>Остров раскрылся сам, чтобы показать вопрос: не сворачивается, пока на него не навели курсор.</summary>
    private bool _holdOpen;
    /// <summary>Перестройка отложена: мышь занята (тянут ползунок или вкладку, открыт выпадающий список).</summary>
    private bool _refreshPending;
    private string _lookKey = "";
    private string _railKey = "";
    private string _bannerKey = "";

    // Перетаскивание плашки
    private bool _barPressed;
    private bool _barDragging;
    private double _barHeight = 36;
    private Point _barPress;
    private Vector _barGrip;

    // Перетаскивание вкладок в шапке
    private readonly ReorderDrag<IslandTab> _reorder = new();
    private readonly Dictionary<IslandTab, Button> _tabButtons = new();
    private IslandTab? _pressedTab;
    private double _pressX;

    public IslandWindow() : this(false) { }

    /// <param name="snapshot">Режим снимков: окно не показывается, таймеров и глобальной клавиши нет.</param>
    internal IslandWindow(bool snapshot)
    {
        _snapshot = snapshot;
        InitializeComponent();
        HintCenter.Use(HintLayer);
        S.Changed += () => Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);
        if (snapshot)
        {
            ApplyLook();
            return;
        }
        _frame.Tick += (_, _) => OnFrame();
        SourceInitialized += (_, _) => OnSourceInitialized();
        SizeChanged += (_, _) => Reposition();
        Deactivated += (_, _) => { if (S.Prefs.CloseOnOutsideClick && !_holdOpen && !TimerHolds) Collapse(); };
        PreviewKeyDown += OnKey;
        PreviewMouseDown += (_, _) => HintCenter.Dismiss();
        PreviewMouseWheel += (_, _) => HintCenter.Dismiss();
        DragEnter += (_, e) =>
        {
            // Файл тащат к острову: он раскрывается на полке, бросать можно прямо на него.
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (!_isOpen || _page != IslandPageKind.None || S.Prefs.Tab != IslandTab.Shelf) Expand(IslandTab.Shelf);
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) S.Shelf.Add(files);
        };
        WireClosedBar();
        S.Agents.NeedsAnswer += () => Expand(IslandTab.Agents);
        S.Timer.Finished += TimerFinished;
        Updater.PromptRequested += ExpandForQuestion;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Loaded += (_, _) =>
        {
            Refresh();
            _frame.Start();
            AskAutostartOnce();
        };
    }

    // Окно

    private void OnSourceInitialized()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(_hwnd, GwlExStyle);
        SetWindowLongPtr(_hwnd, GwlExStyle, (nint)((long)style | WsExToolWindow)); // нет в панели задач и в Alt+Tab
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        if (!_snapshot) LidWatch.Register(_hwnd);
        RegisterHotKey();
        S.Prefs.Changed += RegisterHotKey;
        Reposition();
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
        else if (LidWatch.Handle(msg, wParam, lParam)) handled = true;
        return 0;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reposition);

    /// <summary>Ставит окно к сохранённому краю сохранённого монитора. Раскрытый остров открывается от того же места
    /// и не выходит за экран; если монитор отключили, окно переезжает на основной.</summary>
    private void Reposition()
    {
        if (_barDragging || _snapshot) return;
        var screens = Monitors.All(Monitors.Scale(this));
        var index = Placement.ScreenByName(screens.Select(s => s.Name).ToList(), S.Look.DockScreen);
        // Высота свёрнутой плашки нужна, чтобы раскрытый остров открывался от неё, когда она стоит не у края.
        if (!_isOpen && ActualHeight > 0) _barHeight = ActualHeight;
        var (x, y) = Placement.Position(S.Look.Dock, screens[index].Work, ActualWidth, ActualHeight, _isOpen, _barHeight);
        Left = x;
        Top = y;
    }

    // Оформление: акцент, фон, прозрачность, размер, край

    private static Color Rgba(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>Применяет «Оформление» сразу, без перестройки страниц. Вызывается при любом изменении, дорогая часть — только когда что-то поменялось.</summary>
    private void ApplyLook()
    {
        var look = S.Look;
        var key = $"{look.Accent}|{look.Background}|{look.CustomBackground}|{look.Opacity}|{look.Size}|{look.Dock.Key}|{look.DockScreen}";
        if (key == _lookKey) return;
        _lookKey = key;
        LookApplier.Apply(look);
        RootScale.ScaleX = RootScale.ScaleY = look.Scale;

        var edge = look.Dock.Edge;
        var (tl, tr, br, bl) = Placement.Corners(edge, 12);
        ClosedBar.CornerRadius = new CornerRadius(tl, tr, br, bl);
        ClosedBar.Background = new SolidColorBrush(Rgba(Appearance.WithAlpha(look.BarColor, look.Opacity)));

        (tl, tr, br, bl) = Placement.Corners(edge, 26);
        OpenPanel.CornerRadius = new CornerRadius(tl, tr, br, bl);
        // Сторона у края экрана без кромки.
        OpenPanel.BorderThickness = edge switch
        {
            DockEdge.Top => new Thickness(1, 0, 1, 1),
            DockEdge.Bottom => new Thickness(1, 1, 1, 0),
            DockEdge.Left => new Thickness(0, 1, 1, 1),
            DockEdge.Right => new Thickness(1, 1, 0, 1),
            _ => new Thickness(1),
        };
        // Градиент идёт от края экрана вглубь: у края темнее.
        var (from, to) = edge switch
        {
            DockEdge.Top => (new Point(0, 0), new Point(0, 1)),
            DockEdge.Bottom => (new Point(0, 1), new Point(0, 0)),
            DockEdge.Left => (new Point(0, 0), new Point(1, 0)),
            DockEdge.Right => (new Point(1, 0), new Point(0, 0)),
            _ => (new Point(0, 0), new Point(0, 1)),
        };
        var colors = look.PanelColors;
        var glass = look.Background == IslandBackground.Glass ? 0.98 : 1;
        var body = Rgba(Appearance.WithAlpha(colors.Base, look.Opacity, glass));
        OpenPanel.Background = new LinearGradientBrush(
        [
            new GradientStop(Rgba(Appearance.WithAlpha(colors.Edge, look.Opacity)), 0),
            new GradientStop(Rgba(Appearance.WithAlpha(colors.Middle, look.Opacity)), 0.12),
            new GradientStop(body, 0.32),
            new GradientStop(body, 1),
        ], from, to);
        OpenPanel.BorderBrush = new LinearGradientBrush(
        [
            new GradientStop(Rgba("#00FFFFFF"), 0), new GradientStop(Rgba("#38FFFFFF"), 0.5), new GradientStop(Rgba("#14FFFFFF"), 1),
        ], from, to);
        Reposition();
    }

    // Плашка: клик раскрывает, перетаскивание переносит к другому краю

    private void WireClosedBar()
    {
        ClosedBar.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _menu = IslandMenu.Build(this);
            _menu.PlacementTarget = ClosedBar;
            _menu.IsOpen = true;
        };
        ClosedBar.MouseLeftButtonDown += (_, e) =>
        {
            _barPressed = true;
            _barDragging = false;
            _barPress = Monitors.Cursor(Monitors.Scale(this));
            _barGrip = _barPress - new Point(Left, Top);
            ClosedBar.CaptureMouse();
            e.Handled = true;
        };
        ClosedBar.MouseMove += (_, _) =>
        {
            if (!_barPressed) return;
            var cursor = Monitors.Cursor(Monitors.Scale(this));
            // Пока мышь почти на месте, это ещё клик.
            if (!_barDragging && (cursor - _barPress).Length < 6) return;
            _barDragging = true;
            Left = cursor.X - _barGrip.X;
            Top = cursor.Y - _barGrip.Y;
        };
        ClosedBar.MouseLeftButtonUp += (_, e) =>
        {
            if (!_barPressed) return;
            var dragged = _barDragging;
            _barPressed = false;
            _barDragging = false;
            ClosedBar.ReleaseMouseCapture();
            if (dragged) DropBar(); else ClosedBarClick();
            e.Handled = true;
        };
        ClosedBar.LostMouseCapture += (_, _) =>
        {
            var dragged = _barDragging;
            _barPressed = false;
            _barDragging = false;
            if (dragged) DropBar();
        };
    }

    /// <summary>Плашку отпустили: она остаётся там, где её оставили (вплотную к краю — прилипает к нему, у верха по центру —
    /// возвращается на место по умолчанию). Монитор — тот, что под курсором, место запоминается.</summary>
    private void DropBar()
    {
        var scale = Monitors.Scale(this);
        var cursor = Monitors.Cursor(scale);
        var screens = Monitors.All(scale);
        var screen = screens[Placement.ScreenAt(screens.Select(s => s.Work).ToList(), cursor.X, cursor.Y)];
        var dock = Placement.Drop(screen.Work, Left + ActualWidth / 2, Top + ActualHeight / 2, ActualWidth, ActualHeight);
        S.Look.SetDock(dock, screen.Primary ? null : screen.Name);
        ApplyLook();
        Reposition();
    }

    private void ClosedBarClick()
    {
        // Нажатие на таблетку открывает остров сразу на её вкладке: время на «Время», песня на «Медиа».
        var pill = CurrentPill();
        if (PillArea.IsMouseOver && pill is { Kind: PillKind.Update })
        {
            Expand();
            return;
        }
        if (PillArea.IsMouseOver && pill is { Kind: PillKind.Message })
        {
            Expand(pill.Opens);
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

    // Раскрыть и свернуть

    public void Expand(IslandTab? tab = null, SettingsTab? settings = null, bool activate = true)
    {
        if (S.Prefs.TemporarilyHidden(DateTimeOffset.UtcNow)) S.Prefs.SetHiddenUntil(null);
        if (tab is { } t && S.Prefs.EnabledTabs.Contains(t)) S.Prefs.Select(t);
        if (tab != null || settings != null) _page = settings != null ? IslandPageKind.Settings : IslandPageKind.None;
        if (settings is { } st) Settings().Select(st);
        _isOpen = true;
        _mouseInsideAt = DateTime.UtcNow;
        if (activate) _holdOpen = false;
        ClosedBar.Visibility = Visibility.Collapsed;
        OpenPanel.Visibility = Visibility.Visible;
        Visibility = Visibility.Visible;
        ShowPage();
        if (!activate || _snapshot) return;
        // Запоминаем окно, из которого пришли: при сворачивании клавиатура вернётся ему (releaseFocus на Mac).
        var foreground = GetForegroundWindow();
        if (foreground != _hwnd) _previousWindow = foreground;
        Activate();
        Focus();
    }

    /// <summary>Время вышло: остров раскрывается сам на этом таймере с кнопкой «Выключить». Клавиатуру у вашего окна
    /// не забирает. Пока таймер не выключат, остров не сворачивается ни сам, ни от клика мимо (см. TimerHolds).</summary>
    private void TimerFinished()
    {
        if (_snapshot) return;
        if (S.Timer.Countdown is { } countdown && PageFor(IslandTab.Time) is TimePage time) time.Show(TimeStore.Sub(countdown));
        Expand(IslandTab.Time, activate: false);
    }

    private bool TimerHolds => _isOpen && _page == IslandPageKind.None && S.Prefs.Tab == IslandTab.Time && S.Timer.IsFinished;

    /// <summary>Остров раскрывается сам, чтобы вопрос увидели. Фокус у текущей программы не отбирается.</summary>
    private void ExpandForQuestion()
    {
        if (_isOpen)
        {
            Refresh();
            return;
        }
        _holdOpen = true;
        Expand(activate: false);
    }

    public void Collapse()
    {
        if (!_isOpen) return;
        _isOpen = false;
        _holdOpen = false;
        HintCenter.Dismiss();
        OpenPanel.Visibility = Visibility.Collapsed;
        ClosedBar.Visibility = Visibility.Visible;
        // Остров свернули клавишей или кнопкой, а не кликом в другое окно: фокус возвращается туда, откуда пришли.
        if (_previousWindow != 0 && _hwnd != 0 && GetForegroundWindow() == _hwnd) SetForegroundWindow(_previousWindow);
        _previousWindow = 0;
        Refresh();
    }

    /// <summary>При первом запуске из своей папки автозапуск включается сам, один раз (как на Mac).
    /// Вопрос в острове легко было пропустить, и Visor не появлялся после перезагрузки.</summary>
    private void AskAutostartOnce()
    {
        bool enabled;
        try { enabled = Autostart.Enabled; }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return; }
        if (!FirstRun.ShouldEnableAutostart(S.Defaults, enabled, Install.IsInstalled)) return;
        FirstRun.MarkAutostartAsked(S.Defaults);
        Autostart.TrySet(true);
    }

    private SettingsPage Settings() => _settings ??= new SettingsPage(this);

    private OnboardingPage? _onboarding;

    /// <summary>Пока экран первого запуска не пройден, раскрытый остров показывает его вместо вкладок.</summary>
    private Page Current => S.Onboarding.Pending ? _onboarding ??= new OnboardingPage(this) : _page switch
    {
        IslandPageKind.Settings => Settings(),
        IslandPageKind.Add => _add ??= new AddPage(),
        _ => PageFor(S.Prefs.Tab),
    };

    /// <summary>«Готово» на экране первого запуска: остров показывает вкладки.</summary>
    public void FinishOnboarding()
    {
        S.Onboarding.Finish(S.Prefs);
        _railKey = "";
        ShowPage();
    }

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
        HintCenter.Dismiss();
        var page = Current;
        PageHost.Content = page.View;
        page.Shown();
        BuildRail();
        BuildBanners();
    }

    public void SelectTab(IslandTab tab)
    {
        _page = IslandPageKind.None;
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
        _page = IslandPageKind.Settings;
        Settings().Select(tab);
        ShowPage();
    }

    /// <summary>Открыть страницу поверх вкладок или закрыть её, если она уже открыта.</summary>
    private void TogglePage(IslandPageKind page)
    {
        _page = _page == page ? IslandPageKind.None : page;
        ShowPage();
    }

    // Шапка

    /// <summary>Шапка как на Mac: значки вкладок (у выбранной ещё и название), «+», справа настройки, звук и «свернуть».
    /// Значки вкладок переставляются перетаскиванием.</summary>
    private void BuildRail()
    {
        var tabs = S.Prefs.VisibleTabs;
        var key = $"{string.Join(',', tabs)}|{S.Prefs.Tab}|{_page}|{S.Sound.Muted}";
        if (key == _railKey && TabRail.Children.Count > 0) return;
        if (_reorder.Active) return;
        _railKey = key;
        TabRail.Children.Clear();
        _tabButtons.Clear();
        for (var i = 0; i < tabs.Count; i++)
        {
            var tab = tabs[i];
            var selected = _page == IslandPageKind.None && tab == S.Prefs.Tab;
            var button = HeaderIcon(tab.Glyph(), tab.Title(), selected, true, tab.Icon(), L.T(tab.Detail()) + " " + L.T("Значок можно перетащить."), i < 9 ? (i + 1).ToString() : null, () => SelectTab(tab));
            WireReorder(button, tab);
            _tabButtons[tab] = button;
            TabRail.Children.Add(button);
        }
        TabRail.Children.Add(HeaderIcon("", "Вкладки и модули", _page == IslandPageKind.Add, false, "plus",
            "Какие вкладки видны и какие модули включены: порты, GitHub, Vercel.", "=", () => TogglePage(IslandPageKind.Add)));
        RightRail.Children.Clear();
        RightRail.Children.Add(HeaderIcon("", "Настройки", _page == IslandPageKind.Settings, false,
            "Остров, оформление, вкладки, клавиши, звуки, агенты, календари, «не засыпать» и чат. Все клавиши: Shift+/", ",", () => TogglePage(IslandPageKind.Settings)));
        RightRail.Children.Add(HeaderIcon(S.Sound.Muted ? "" : "", S.Sound.Muted ? "Включить звук" : "Выключить звук", false, false,
            "Звуки Visor: агент закончил, нужен ответ, таймер.", "M", () => S.Sound.SetMuted(!S.Sound.Muted)));
        RightRail.Children.Add(HeaderIcon("", "Свернуть", false, false, "Остров уходит обратно к краю экрана.", "Esc", Collapse));
    }

    private static Button HeaderIcon(string glyph, string title, bool selected, bool showsTitle, string detail, string? key, Action action) =>
        HeaderIcon(glyph, title, selected, showsTitle, null, detail, key, action);

    /// <summary>icon — нарисованный значок (IconShapes), как на Mac; без него значок шрифта Windows.</summary>
    private static Button HeaderIcon(string glyph, string title, bool selected, bool showsTitle, string? icon, string detail, string? key, Action action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var brush = selected ? U.Res("Text") : U.Res("Muted");
        content.Children.Add(icon != null ? Vec.Icon(icon, 17, brush, glyph) : U.Icon(glyph, 15, brush));
        if (selected && showsTitle) content.Children.Add(U.T(title, 12.5, weight: FontWeights.SemiBold).Margin(7, 0, 0, 0));
        var b = new Button
        {
            Content = content, Style = U.Style("PillButton"), Tag = selected ? "Selected" : "Flat", Height = 34, MinWidth = 34,
            Padding = new Thickness(selected && showsTitle ? 11 : 0, 0, selected && showsTitle ? 11 : 0, 0), Margin = new Thickness(0, 0, 2, 0),
        };
        U.AutomationName(b, title);
        if (key != null) b.Hint(title, detail, key); else b.Hint(title, detail);
        b.Click += (_, _) => action();
        return b;
    }

    /// <summary>Значок вкладки можно взять и повести вдоль строки: взятый едет за курсором, соседи расступаются,
    /// порядок записывается один раз при отпускании (ReorderDrag на Mac).</summary>
    private void WireReorder(Button button, IslandTab tab)
    {
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _pressedTab = tab;
            _pressX = e.GetPosition(TabRail).X;
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (_pressedTab != tab || e.LeftButton != MouseButtonState.Pressed) return;
            var dx = e.GetPosition(TabRail).X - _pressX;
            if (!_reorder.Active)
            {
                if (Math.Abs(dx) < 4) return;
                var frames = new Dictionary<IslandTab, (double Mid, double Length)>();
                foreach (var (other, b) in _tabButtons)
                {
                    var x = b.TranslatePoint(new Point(), TabRail).X;
                    frames[other] = (x + b.ActualWidth / 2, b.ActualWidth);
                }
                if (!_reorder.Begin(tab, S.Prefs.VisibleTabs, frames, 2)) return;
                HintCenter.Dismiss();
                button.CaptureMouse();
                Panel.SetZIndex(button, 1);
            }
            _reorder.Move(dx);
            foreach (var (other, b) in _tabButtons)
            {
                b.RenderTransform = new TranslateTransform(_reorder.Shift(other), 0);
                b.Opacity = other == tab ? 1 : 0.65;
            }
        };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            _pressedTab = null;
            if (!_reorder.Active) return; // обычный клик: кнопка сама выберет вкладку
            e.Handled = true;
            FinishReorder(button);
        };
        button.LostMouseCapture += (_, _) =>
        {
            if (_reorder.Active && _reorder.Dragging == tab) FinishReorder(button);
        };
    }

    private void FinishReorder(Button button)
    {
        var move = _reorder.Finish();
        button.ReleaseMouseCapture();
        foreach (var b in _tabButtons.Values)
        {
            b.RenderTransform = null;
            b.Opacity = 1;
        }
        Panel.SetZIndex(button, 0);
        _railKey = "";
        if (move is { } m) S.Prefs.MoveTab(m.Item, m.Onto);
        BuildRail();
    }

    // Строки-вопросы над страницей

    private void BuildBanners()
    {
        var key = $"{Updater.PromptVisible}|{Updater.Installing}|{(int)(Updater.Progress * 100)}|{Updater.Latest}|{Updater.Error}|{S.Message}";
        if (key == _bannerKey) return;
        _bannerKey = key;
        Banners.Children.Clear();
        if (Updater.PromptVisible) Banners.Children.Add(Banner(UpdateRow()));
        if (S.Message is { } message) Banners.Children.Add(Banner(MessageRow(message)));
    }

    private static Border Banner(UIElement content) => new()
    {
        Child = content, Height = 40, Padding = new Thickness(12, 0, 6, 0), Margin = new Thickness(0, 0, 0, 10),
        Background = U.Res("Card"), BorderBrush = U.Res("CardBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
    };

    /// <summary>«Вышла версия X. Обновить?» — как UpdateBanner на Mac. Не исчезает, пока не ответят.</summary>
    private static UIElement UpdateRow()
    {
        var icon = U.Icon("", 15, U.Res("Done"));
        if (Updater.Installing)
            return U.Row(U.H(10, icon, U.T(L.T($"Скачиваю и ставлю версию {Updater.Latest}. Visor перезапустится сам."), 12.5, weight: FontWeights.SemiBold)),
                U.Muted($"{(int)(Updater.Progress * 100)} %", 12).Margin(0, 0, 8, 0));
        var news = Updater.Page is { } page ? U.Btn("Что нового", () => U.Open(page), tip: "Открыть страницу версии на GitHub.") : null;
        var later = U.Btn("Позже", Updater.Postpone, tip: "Спрошу снова при следующем запуске Visor.");
        if (Updater.Error is { } error)
        {
            // Обновление не прошло: причина текстом на месте вопроса (целиком — в подсказке и в «Настройки → Основные»).
            var reason = U.T(error, 12.5, U.Res("Waiting")).Hint("Обновление не поставлено", error);
            reason.Margin = new Thickness(10, 0, 0, 0);
            var row = U.Row(reason, news, later,
                U.Btn("Повторить", Updater.Install, "Primary", "Скачать и поставить версию ещё раз."));
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Insert(0, icon);
            return row;
        }
        return U.Row(U.H(10, icon, U.T(L.T($"Вышла версия {Updater.Latest}. Обновить?"), 12.5, weight: FontWeights.SemiBold), U.Muted(L.T($"у вас {Updater.Current}"), 11.5)),
            news, later,
            U.Btn("Обновить", Updater.Install, "Primary", "Visor сам скачает новую версию, сверит контрольную сумму и перезапустится."));
    }

    private static UIElement MessageRow(string message) => U.Row(
        U.H(10, U.Icon("", 14, U.Res("Waiting")), U.T(message, 12.5)),
        U.IconBtn("", () => S.Say(null), "Закрыть", size: 26));

    public void Quit()
    {
        S.Stop();
        Close();
        Application.Current.Shutdown();
    }

    // Клавиши

    private static IslandKey Map(Key key) => key switch
    {
        Key.Escape => IslandKey.Escape,
        Key.Left => IslandKey.Left,
        Key.Right => IslandKey.Right,
        Key.Up => IslandKey.Up,
        Key.Down => IslandKey.Down,
        Key.Space => IslandKey.Space,
        Key.Enter => IslandKey.Enter,
        Key.Back => IslandKey.Backspace,
        Key.Delete => IslandKey.Delete,
        Key.OemComma => IslandKey.Comma,
        Key.OemQuestion or Key.Divide => IslandKey.Slash,
        Key.OemPlus or Key.Add => IslandKey.Equal,
        Key.A => IslandKey.A,
        Key.L => IslandKey.L,
        Key.M => IslandKey.M,
        Key.N => IslandKey.N,
        Key.P => IslandKey.P,
        Key.R => IslandKey.R,
        Key.Y => IslandKey.Y,
        >= Key.D1 and <= Key.D9 => IslandKey.D1 + (key - Key.D1),
        >= Key.NumPad1 and <= Key.NumPad9 => IslandKey.D1 + (key - Key.NumPad1),
        _ => IslandKey.Other,
    };

    /// <summary>Фокус в поле ввода, списке или ползунке: клавиши принадлежат ему, командами они не становятся.</summary>
    private static bool FocusTakesKeys => Keyboard.FocusedElement is TextBoxBase or PasswordBox or ComboBox or ComboBoxItem or Slider;

    private KeyContext Context(bool typing)
    {
        var permission = S.Agents.Permissions.FirstOrDefault();
        var media = _pages.GetValueOrDefault(IslandTab.Media) as MediaPage;
        var time = _pages.GetValueOrDefault(IslandTab.Time) as TimePage;
        return new KeyContext(_page, S.Prefs.Tab, S.Prefs.VisibleTabs.Count, S.Prefs.KeyboardControl,
            HasPermission: permission != null, PermissionAlways: permission?.Agent == AgentKind.Claude,
            MediaSub: media?.Sub ?? MediaSub.Player, MediaLayerOpen: !typing && media?.LayerOpen == true,
            TimeSub: time?.Sub ?? TimeSub.Pomodoro, ShelfHasSelection: S.Shelf.Selection.Count > 0,
            HasOffer: permission == null && S.Agents.OfferSession != null);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!_isOpen) return;
        HintCenter.Dismiss();
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var typing = FocusTakesKeys;
        // В поле ввода работает только Esc: он закрывает страницу или сворачивает остров.
        if (typing && key != Key.Escape) return;
        var mods = KeyMods.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= KeyMods.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= KeyMods.Ctrl;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= KeyMods.Alt;
        var result = KeyRouter.Route(Map(key), mods, e.IsRepeat, Context(typing));
        if (!result.Handled) return;
        e.Handled = Execute(result);
    }

    /// <summary>Выполняет команду клавиатуры. false — команда к этой странице не подошла, клавиша уходит дальше.</summary>
    private bool Execute(KeyResult result)
    {
        var tabs = S.Prefs.VisibleTabs;
        switch (result.Command)
        {
            case IslandCommand.Swallow:
                return true;
            case IslandCommand.Close:
                Collapse();
                return true;
            case IslandCommand.ClosePage:
                _page = IslandPageKind.None;
                ShowPage();
                return true;
            case IslandCommand.SettingsPrev or IslandCommand.SettingsNext:
                Settings().Select(KeyRouter.Cycle(SettingsTabs.All, Settings().Current, result.Command == IslandCommand.SettingsNext ? 1 : -1));
                ShowPage();
                return true;
            case IslandCommand.TabPrev or IslandCommand.TabNext:
                if (tabs.Count > 1) SelectTab(KeyRouter.Cycle(tabs, S.Prefs.Tab, result.Command == IslandCommand.TabNext ? 1 : -1));
                return true;
            case IslandCommand.SelectTab:
                SelectTab(tabs[result.Number - 1]);
                return true;
            case IslandCommand.ToggleSettings:
                TogglePage(IslandPageKind.Settings);
                return true;
            case IslandCommand.ToggleAdd:
                TogglePage(IslandPageKind.Add);
                return true;
            case IslandCommand.ToggleMute:
                S.Sound.SetMuted(!S.Sound.Muted);
                return true;
            case IslandCommand.OpenKeys:
                OpenSettings(SettingsTab.Keys);
                return true;
            default:
                return Current.Run(result.Command);
        }
    }

    // Кадр: глазик каждый кадр, остальное раз в секунду

    private void OnFrame()
    {
        var now = DateTime.UtcNow;
        // Время вышло: таблетка мигает красным.
        if (_alarmPill && _blinkPhase != (now.Millisecond < 500)) PaintPillFill();
        var second = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (_isOpen && _refreshPending && Mouse.Captured == null) Refresh();
        if (second != _lastSecond)
        {
            _lastSecond = second;
            if (!_isOpen && (now - _rotatedAt).TotalSeconds >= S.Prefs.RotationSeconds)
            {
                _rotation++;
                _rotatedAt = now;
            }
            // Раскрытая страница не пересобирается раз в секунду: только её собственный Tick (часы, таймер),
            // иначе прокрутка в «Настройках» и списках отскакивала в начало.
            if (_isOpen)
            {
                var page = Current;
                if (!IsTyping(page) && Mouse.Captured == null) KeepScroll(page, page.Tick);
            }
            else Refresh();
        }
        if (_isOpen)
        {
            Current.Frame();
            // Курсор ушёл с острова: через N секунд он сворачивается сам, если в нём ничего не пишут и не тянут.
            var busy = Keyboard.FocusedElement is TextBoxBase or PasswordBox || _menu?.IsOpen == true || Mouse.Captured != null;
            if (IsMouseOver) _holdOpen = false;
            if (IsMouseOver || busy || _holdOpen || TimerHolds) _mouseInsideAt = now;
            else if (S.Prefs.AutoCloseSeconds > 0 && (now - _mouseInsideAt).TotalSeconds > S.Prefs.AutoCloseSeconds) Collapse();
        }
        else if (Eye.IsVisible && !_barDragging) UpdateEye();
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
        var scale = S.Look.Scale;
        var hovering = new Rect(barTopLeft, new Size(ClosedBar.RenderSize.Width * scale, ClosedBar.RenderSize.Height * scale)).Contains(mouse);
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

    private PillState? CurrentPill() => S.Flash ?? Updater.Flash ?? Pills.Current(Pills.Items(S.PillInputs(), S.Prefs.HiddenCapsules), _rotation, S.Alarm.Ringing);

    private void Refresh()
    {
        // Оформление применяется сразу, даже пока тянут ползунок прозрачности.
        ApplyLook();
        if (_isOpen && Mouse.Captured != null && !_snapshot)
        {
            // Перестройка страницы уничтожила бы то, что сейчас тянут мышью, и закрыла бы открытый список.
            _refreshPending = true;
            return;
        }
        _refreshPending = false;
        var hidden = S.Prefs.TemporarilyHidden(DateTimeOffset.UtcNow);
        // В режиме снимков окно не показывается: присвоение Visibility вывело бы его на экран.
        if (!_snapshot) Visibility = hidden && !_isOpen ? Visibility.Hidden : Visibility.Visible;
        if (_isOpen)
        {
            BuildRail();
            BuildBanners();
            var current = Current;
            if (!IsTyping(current)) KeepScroll(current, current.Refresh);
            return;
        }

        var look = S.Prefs.Look;
        var items = Pills.Items(S.PillInputs(), S.Prefs.HiddenCapsules);
        var pill = S.Flash ?? Updater.Flash ?? Pills.Current(items, _rotation, S.Alarm.Ringing);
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

    /// <summary>Перестройка страницы сохраняет позицию прокрутки каждого списка (по порядку на странице).</summary>
    private static void KeepScroll(Page page, Action rebuild)
    {
        var before = ScrollViewers(page.View).Select(v => v.VerticalOffset).ToList();
        rebuild();
        if (before.All(o => o == 0)) return;
        page.View.Dispatcher.BeginInvoke(() =>
        {
            var after = ScrollViewers(page.View).ToList();
            for (var i = 0; i < after.Count && i < before.Count; i++)
                if (before[i] > 0 && after[i].VerticalOffset == 0) after[i].ScrollToVerticalOffset(before[i]);
        }, DispatcherPriority.Loaded);
    }

    private static IEnumerable<ScrollViewer> ScrollViewers(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv && sv.TemplatedParent is not TextBoxBase) yield return sv;
            foreach (var inner in ScrollViewers(child)) yield return inner;
        }
    }

    private static bool IsTyping(Page page) => Keyboard.FocusedElement is TextBoxBase or PasswordBox && page.View.IsKeyboardFocusWithin;

    private bool _alarmPill;
    private PillState? _timerPill;
    private bool? _blinkPhase;

    /// <summary>Фон таблетки таймера: светлая часть слева — сколько осталось. Время вышло — красная, мигает раз в полсекунды.</summary>
    private void PaintPillFill()
    {
        if (!_alarmPill && _timerPill == null) { Pill.Background = U.Res("Card"); _blinkPhase = null; return; }
        var on = DateTime.UtcNow.Millisecond < 500;
        _blinkPhase = on;
        Color tint;
        double fraction, alpha;
        if (_alarmPill) { tint = Color.FromRgb(0xFF, 0x6B, 0x6B); fraction = 1; alpha = on ? 0.32 : 0.08; }
        else
        {
            var p = _timerPill!;
            tint = p.Warn ? Color.FromRgb(0xFF, 0xB5, 0x54) : Colors.White;
            fraction = Math.Clamp(p.Fraction, 0, 1);
            alpha = p.Dim ? 0.08 : p.Warn ? 0.24 : 0.13;
        }
        var lit = Color.FromArgb((byte)(alpha * 255), tint.R, tint.G, tint.B);
        var rest = Color.FromArgb((byte)(0.06 * 255), 255, 255, 255);
        Pill.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(lit, 0), new(lit, fraction), new(rest, fraction), new(rest, 1),
        }, new Point(0, 0.5), new Point(1, 0.5));
    }

    private void DrawPill(PillState pill, int count)
    {
        var timer = pill.Kind is PillKind.Timer;
        // Таймер как на Mac: значок и время крупно, шкалой служит сама таблетка (светлая часть — сколько осталось).
        // Кольцо с мелкой цифрой внутри больше не рисуется. Время вышло — таблетка красная и мигает.
        PillTimer.Visibility = Visibility.Collapsed;
        _alarmPill = pill.Kind is PillKind.Alarm || (timer && S.Timer.IsFinished);
        PillDot.Visibility = pill.Color != null ? Visibility.Visible : Visibility.Collapsed;
        if (pill.Color != null) PillDot.Fill = U.Hex(pill.Color);
        var glyph = pill.Kind switch
        {
            PillKind.Clock => "\uE823",
            PillKind.Timer => pill.Dim ? "\uE769" : "\uE916",
            PillKind.Stopwatch => "",
            PillKind.Meeting => "",
            PillKind.Music => pill.Playing ? "" : "",
            PillKind.Tasks => "",
            PillKind.Battery => "",
            PillKind.Update => "",
            PillKind.Alarm => "",
            PillKind.Message => pill.Glyph ?? "",
            _ => "",
        };
        PillIcon.Text = glyph;
        PillIcon.Visibility = glyph.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PillIcon.Foreground = pill.Kind switch
        {
            PillKind.Battery => U.Res("Error"),
            PillKind.Update => U.Res("Done"),
            PillKind.Alarm => U.Res("Error"),
            PillKind.Timer when S.Timer.IsFinished => U.Res("Error"),
            PillKind.Timer when pill.Warn => U.Res("Waiting"),
            PillKind.Timer when pill.Dim => U.Res("Muted"),
            PillKind.Message when pill.Color != null => U.Hex(pill.Color),
            _ => Brushes.White,
        };
        if (pill.Kind == PillKind.Message) PillDot.Visibility = Visibility.Collapsed;
        // Строки таблетки собраны в коде по-русски; песня, встреча и сообщение — чужой текст, он не переводится.
        PillText.Text = pill.Kind is PillKind.Music or PillKind.Meeting or PillKind.Message ? pill.Text : L.T(pill.Text);
        PillText.MaxWidth = pill.Kind is PillKind.Music or PillKind.Meeting ? 110 : pill.Kind == PillKind.Message ? 320 : double.PositiveInfinity;
        PillText.Foreground = pill.Dim ? U.Res("Muted") : _alarmPill ? U.Res("Error") : timer && pill.Warn ? U.Res("Waiting") : Brushes.White;
        PillText.FontSize = pill.Kind is PillKind.Clock or PillKind.Timer ? 12 : 11.5;
        _timerPill = timer ? pill : null;
        PaintPillFill();
        PillRing.Fraction = pill.Fraction;
        PillRing.Stroke = pill.Warn ? U.Res("Waiting") : Brushes.White;
        PillMinutes.Text = timer ? ((int)Math.Ceiling(S.Timer.Remaining(DateTimeOffset.UtcNow) / 60)).ToString() : "";
        Pill.BorderBrush = _alarmPill ? U.Hex("#99FF6B6B") : pill.Warn ? U.Hex("#B3FFB554") : U.Res("CardBorder");

        // Точки справа: сколько таблеток в ротации и какая сейчас.
        PillDots.Children.Clear();
        if (count > 1 && pill.Kind is not (PillKind.Alarm or PillKind.Message or PillKind.Update))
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
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        base.OnClosed(e);
    }

    // Снимки самопроверки (Visor.exe --snapshot): состояния задаются напрямую, окно на экране не появляется.

    internal FrameworkElement SnapshotRoot => Root;

    /// <summary>Свёрнутая плашка с глазиком и таблеткой.</summary>
    internal void SnapshotClosed()
    {
        _isOpen = false;
        OpenPanel.Visibility = Visibility.Collapsed;
        ClosedBar.Visibility = Visibility.Visible;
        Refresh();
    }

    internal void SnapshotOpen(IslandTab tab, IslandPageKind page = IslandPageKind.None, SettingsTab settings = SettingsTab.General)
    {
        _page = page;
        if (page == IslandPageKind.Settings) Settings().Select(settings);
        S.Prefs.Select(tab);
        _isOpen = true;
        ClosedBar.Visibility = Visibility.Collapsed;
        OpenPanel.Visibility = Visibility.Visible;
        _railKey = _bannerKey = "";
        ShowPage();
    }

    internal void SnapshotMediaDevices(bool on) => ((MediaPage)PageFor(IslandTab.Media)).SnapshotDevices(on);

    internal void SnapshotMediaPlaylists(bool on) => ((MediaPage)PageFor(IslandTab.Media)).SnapshotPlaylists(on);

    /// <summary>Экран первого запуска («Что тебе нужно?»).</summary>
    internal void SnapshotOnboarding(bool on)
    {
        S.Onboarding.SnapshotPending(on);
        _railKey = _bannerKey = "";
        if (on) SnapshotOpen(IslandTab.Agents);
    }

    /// <summary>Подсказка у первой вкладки шапки, показанная без наведения.</summary>
    internal void SnapshotHint()
    {
        if (TabRail.Children.Count > 0 && TabRail.Children[0] is Button first)
            HintCenter.Preview(first, new Hint(S.Prefs.VisibleTabs[0].Title(), S.Prefs.VisibleTabs[0].Detail(), ["1"]));
    }

    // Win32

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hWnd, int index, nint value);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);
}

/// <summary>Живая подмена кистей акцента в ресурсах приложения: стили ссылаются на них через DynamicResource,
/// а страницы берут их заново при следующей перестройке.</summary>
internal static class LookApplier
{
    public static void Apply(Appearance look)
    {
        var resources = Application.Current.Resources;
        var light = Appearance.IsLight(look.Accent);
        resources["Accent"] = U.Hex("#FF" + look.Accent[1..]);
        resources["AccentText"] = light ? Brushes.Black : Brushes.White;
        resources["AccentHover"] = U.Hex("#FF" + Appearance.Darker(look.Accent, 0.88)[1..]);
        // Белый акцент оставляет переключатели зелёными, как на Mac; любой другой красит и их.
        var custom = look.Accent != Appearance.DefaultAccent;
        resources["SwitchOn"] = custom ? U.Hex("#FF" + look.Accent[1..]) : U.Hex("#FF5ED499");
        resources["SwitchKnob"] = !custom || light ? U.Hex("#D9000000") : Brushes.White;
    }
}

/// <summary>Меню по правому клику: вид, стороны, скрыть на время, что показывать в таблетке, скорость, без звука, настройки.</summary>
internal static class IslandMenu
{
    private static MenuItem Item(string header, Action click, bool? check = null)
    {
        var item = new MenuItem { Header = L.T(header), IsCheckable = check != null, IsChecked = check == true };
        item.Click += (_, _) => click();
        return item;
    }

    private static MenuItem Sub(string header, params object[] items)
    {
        var item = new MenuItem { Header = L.T(header) };
        foreach (var i in items) item.Items.Add(i);
        return item;
    }

    public static ContextMenu Build(IslandWindow window)
    {
        var p = S.Prefs;
        var menu = new ContextMenu();
        foreach (var look in IslandLookText.All) menu.Items.Add(Item(look.Title(), () => p.SetLook(look), p.Look == look));
        menu.Items.Add(Item(p.SwapSides ? "Глазик слева, таблетка справа" : "Таблетка слева, глазик справа", () => p.SetSwapSides(!p.SwapSides)));
        if (!S.Look.DockIsDefault) menu.Items.Add(Item("Вернуть наверх по центру", S.Look.ResetDock));
        menu.Items.Add(Sub("Скрыть на время",
            Item("На 15 минут", () => p.SetHiddenUntil(DateTimeOffset.UtcNow.AddMinutes(15))),
            Item("На час", () => p.SetHiddenUntil(DateTimeOffset.UtcNow.AddHours(1))),
            Item("До перезапуска Visor", () => p.SetHiddenUntil(DateTimeOffset.MaxValue))));
        var kinds = Sub("Что показывать в таблетке");
        foreach (var (kind, title) in CapsuleKinds.Menu)
            kinds.Items.Add(Item(title, () => p.SetCapsuleHidden(kind, !p.HiddenCapsules.Contains(kind)), !p.HiddenCapsules.Contains(kind)));
        menu.Items.Add(kinds);
        var rotation = Sub("Менять таблетку каждые");
        foreach (var s in IslandPrefs.RotationOptions) rotation.Items.Add(Item(L.T($"{s} с"), () => p.SetRotation(s), p.RotationSeconds == s));
        menu.Items.Add(rotation);
        menu.Items.Add(new Separator());
        var awake = Sub("Не засыпать");
        if (S.Awake.Active) awake.Items.Add(Item("Выключить", S.Awake.Disable));
        else
            foreach (var (seconds, title) in AwakeOptions.All)
                awake.Items.Add(Item(seconds == 0 ? "Пока не выключу" : L.F("На {0}", L.T(title)), () => S.Awake.Enable(seconds, AwakeOptions.Display)));
        menu.Items.Add(awake);
        menu.Items.Add(Item("Без звука", () => S.Sound.SetMuted(!S.Sound.Muted), S.Sound.Muted));
        menu.Items.Add(new Separator());
        if (Updater.Available && !Updater.Installing) menu.Items.Add(Item(L.T($"Обновить до {Updater.Latest}"), Updater.Install));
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
