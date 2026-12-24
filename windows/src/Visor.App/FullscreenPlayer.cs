using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Песня на весь экран, как у плееров из Instagram (FullscreenPlayer на Mac): слева сервис, название, исполнитель,
/// обложка, время и кнопки на полупрозрачном «стекле», справа текст песни — предыдущая, звучащая и следующая строки.
/// Фон — размытая обложка. Esc выходит, пробел ставит на паузу, клавиши ← → перематывают на 10 секунд.</summary>
internal sealed class FullscreenPlayer : Window
{
    private static FullscreenPlayer? _shown;

    private const double LineGap = 116;
    private readonly bool _snapshot;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Image _backdrop = new() { Stretch = Stretch.UniformToFill };
    private readonly Grid _left = new();
    private readonly Grid _lyrics = new() { ClipToBounds = false };
    private readonly Dictionary<int, LyricRow> _rows = new();
    /// <summary>Позиция для текста без мелких возвратов: спетые слова не мигают.</summary>
    private readonly Karaoke.Clock _clock = new();
    private readonly Border _progressFill = new() { Background = U.Hex("#E6FFFFFF"), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _elapsed = Small();
    private readonly TextBlock _remaining = Small();
    private readonly Grid _playIcon = new() { Width = 30, Height = 30 };
    private bool? _playShown;
    private string _trackKey = "";
    private List<LyricLine>? _lines;
    private bool _loading;
    private bool _failed;
    private int? _active = int.MinValue;
    private double _width = 760;
    private DateTime _refreshedAt = DateTime.MinValue;
    /// <summary>Полоса песни, которую можно тянуть, и куда её сейчас тянут. null — не тянут.</summary>
    private Grid? _seekArea;
    private double? _scrub;

    public static void Open()
    {
        if (_shown != null)
        {
            _shown.Activate();
            return;
        }
        (Application.Current.MainWindow as IslandWindow)?.Collapse();
        _shown = new FullscreenPlayer(false);
        _shown.Closed += (_, _) => _shown = null;
        _shown.ShowOnCursorScreen();
    }

    internal FullscreenPlayer(bool snapshot)
    {
        _snapshot = snapshot;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Brushes.Black;
        FontFamily = U.Font("UiFont");
        Content = BuildRoot();
        if (snapshot) return;
        PreviewKeyDown += OnKey;
        _tick.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            Tick();
            _tick.Start();
        };
        Closed += (_, _) => _tick.Stop();
    }

    private void ShowOnCursorScreen()
    {
        // Окно встаёт на монитор под курсором и раскрывается на весь экран, поверх панели задач.
        var scale = Monitors.Scale(Application.Current.MainWindow);
        var cursor = Monitors.Cursor(scale);
        var screens = Monitors.All(scale);
        var screen = screens[Placement.ScreenAt(screens.Select(s => s.Work).ToList(), cursor.X, cursor.Y)].Work;
        Left = screen.X;
        Top = screen.Y;
        Width = screen.Width;
        Height = screen.Height;
        Opacity = 0;
        base.Show();
        WindowState = WindowState.Maximized;
        Activate();
    }

    private void FadeOutAndClose()
    {
        _tick.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: FadeOutAndClose(); break;
            case Key.Space: _ = S.Media.TogglePlay(); break;
            case Key.Left: Skip(-10); break;
            case Key.Right: Skip(10); break;
            default: return;
        }
        e.Handled = true;
    }

    // Раскладка

    private static TextBlock Small() => new() { FontSize = 12, Foreground = U.Hex("#99FFFFFF"), FontWeight = FontWeights.SemiBold };

    /// <summary>«Жидкое стекло»: полупрозрачная заливка и светлая кромка сверху, без теней.</summary>
    private static Border Glass(UIElement child, double radius, Thickness padding) => new()
    {
        Child = child, CornerRadius = new CornerRadius(radius), Padding = padding,
        Background = new LinearGradientBrush(Color.FromArgb(0x2E, 255, 255, 255), Color.FromArgb(0x14, 255, 255, 255), 90),
        BorderBrush = new LinearGradientBrush(Color.FromArgb(0x59, 255, 255, 255), Color.FromArgb(0x1A, 255, 255, 255), 90),
        BorderThickness = new Thickness(1),
    };

    private UIElement BuildRoot()
    {
        var root = new Grid { ClipToBounds = true };
        _backdrop.Effect = new BlurEffect { Radius = 90, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
        _backdrop.RenderTransformOrigin = new Point(0.5, 0.5);
        _backdrop.RenderTransform = new ScaleTransform(1.3, 1.3);
        _backdrop.Opacity = 0.9;
        root.Children.Add(_backdrop);
        root.Children.Add(new Border
        {
            Background = new LinearGradientBrush(
                [new GradientStop(Color.FromArgb(0x8C, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0x40, 0, 0, 0), 0.5), new GradientStop(Color.FromArgb(0x73, 0, 0, 0), 1)],
                new Point(0, 0.5), new Point(1, 0.5)),
        });

        var columns = new Grid { Margin = new Thickness(110, 0, 80, 0), VerticalAlignment = VerticalAlignment.Center };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_lyrics, 2);
        _lyrics.Height = LineGap * 4;
        _lyrics.VerticalAlignment = VerticalAlignment.Center;
        columns.Children.Add(_left);
        columns.Children.Add(_lyrics);
        root.Children.Add(columns);

        var close = new Button
        {
            Content = U.Icon("", 15, Brushes.White), Style = U.Style("RoundButton"), Tag = "Flat", Width = 42, Height = 42,
            Background = Brushes.Transparent, Cursor = Cursors.Hand,
        };
        close.Click += (_, _) => FadeOutAndClose();
        U.AutomationName(close, L.T("Выйти (Esc)"));
        close.ToolTip = L.T("Выйти (Esc)");
        var closeGlass = Glass(close, 21, new Thickness(0));
        closeGlass.HorizontalAlignment = HorizontalAlignment.Right;
        closeGlass.VerticalAlignment = VerticalAlignment.Top;
        closeGlass.Margin = new Thickness(0, 28, 28, 0);
        root.Children.Add(closeGlass);
        root.SizeChanged += (_, e) =>
        {
            var width = Math.Min(760, e.NewSize.Width * 0.5);
            if (width == _width) return;
            _width = width;
            if (_rows.Count == 0) return;
            // Места слов отмерены под прежнюю ширину: строки собираются заново.
            _active = int.MinValue;
            ClearRows();
        };
        return root;
    }

    /// <summary>Левая колонка: сервис, название, исполнитель, обложка, время и кнопки. Перестраивается при смене песни.</summary>
    private void BuildLeft(TrackInfo? track, BitmapImage? cover)
    {
        _left.Children.Clear();
        if (track == null)
        {
            _left.Children.Add(new TextBlock { Text = L.T("Ничего не играет"), FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = U.Hex("#B3FFFFFF") });
            return;
        }
        var art = Math.Clamp(Math.Min(ActualHeight > 0 ? ActualHeight * 0.44 : 430, ActualWidth > 0 ? ActualWidth * 0.27 : 430), 220, 460);
        var stack = new StackPanel { Width = art };
        var chip = Glass(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = U.Hex(track.Source.Tint), VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = L.Exact(track.Source.Name), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = U.Hex("#E6FFFFFF"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center },
            },
        }, 16, new Thickness(12, 7, 14, 7));
        chip.HorizontalAlignment = HorizontalAlignment.Left;
        stack.Children.Add(chip);
        stack.Children.Add(new TextBlock
        {
            Text = track.Title, FontSize = 34, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            MaxHeight = 92, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 22, 0, 0),
        });
        if (track.Artist.Length > 0)
            stack.Children.Add(new TextBlock { Text = track.Artist, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = U.Hex("#ADFFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) });
        var artBox = new Border
        {
            Width = art, Height = art, CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 22, 0, 0),
            Background = cover != null ? new ImageBrush(cover) { Stretch = Stretch.UniformToFill } : U.Hex("#14FFFFFF"),
            BorderBrush = U.Hex("#1FFFFFFF"), BorderThickness = new Thickness(1),
        };
        if (cover == null)
            artBox.Child = U.Icon("", art * 0.22, U.Hex("#4DFFFFFF")).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; });
        stack.Children.Add(artBox);
        _seekArea = null;
        _scrub = null;
        // Полоса и время переезжают в новую колонку: сначала их надо отцепить от прежней.
        foreach (var reused in new FrameworkElement[] { _progressFill, _elapsed, _remaining })
            (reused.Parent as Panel)?.Children.Remove(reused);
        if (track is { Duration: > 0, Position: not null })
        {
            var bar = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(new Border { Background = U.Hex("#2EFFFFFF"), CornerRadius = new CornerRadius(2) });
            bar.Children.Add(_progressFill);
            // Полоса тонкая, а ловит курсор на 8 точек выше и ниже: попасть в неё легко. Отступы те же, что у полосы в 4 точки.
            var area = new Grid { Height = 20, Margin = new Thickness(0, 14, 0, -8), Background = Brushes.Transparent };
            area.Children.Add(bar);
            if (track.CanSeek) Seekable(area, track);
            _seekArea = area;
            stack.Children.Add(area);
            stack.Children.Add(U.Row(_elapsed, _remaining).Margin(0, 7, 0, 0));
        }
        if (track.Live)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(Control(Vec.Icon("backward", 26, Brushes.White), () => _ = S.Media.Previous(), L.T("Предыдущая песня")));
            ShowPlay(track.IsPlaying == true);
            buttons.Children.Add(Control(_playIcon, () => _ = S.Media.TogglePlay(), L.T("Играть или пауза (пробел)")).Margin(26, 0, 26, 0));
            buttons.Children.Add(Control(Vec.Icon("forward", 26, Brushes.White), () => _ = S.Media.Next(), L.T("Следующая песня")));
            stack.Children.Add(Glass(buttons, 29, new Thickness(26, 7, 26, 7)).Margin(0, 22, 0, 0));
        }
        _left.Children.Add(stack);
    }

    /// <summary>Полоса тянется или нажимается в нужное место. Новая позиция уходит плееру, когда кнопку отпустили.</summary>
    private void Seekable(Grid area, TrackInfo track)
    {
        area.Cursor = Cursors.Hand;
        U.AutomationName(area, L.T("Перемотка"));
        double At(MouseEventArgs e) => (area.ActualWidth > 0 ? Math.Clamp(e.GetPosition(area).X / area.ActualWidth, 0, 1) : 0) * (track.Duration ?? 0);
        area.MouseLeftButtonDown += (_, e) =>
        {
            area.CaptureMouse();
            _scrub = At(e);
            DrawProgress(track, _scrub.Value);
            e.Handled = true;
        };
        area.MouseMove += (_, e) =>
        {
            if (!area.IsMouseCaptured) return;
            _scrub = At(e);
            DrawProgress(track, _scrub.Value);
        };
        area.MouseLeftButtonUp += (_, e) =>
        {
            if (!area.IsMouseCaptured) return;
            var target = At(e);
            area.ReleaseMouseCapture();
            _ = S.Media.Seek(target);
            _scrub = null;
            DrawProgress(track, target);
        };
        area.LostMouseCapture += (_, _) => _scrub = null;
    }

    private void DrawProgress(TrackInfo track, double position)
    {
        if (track.Duration is not { } duration || duration <= 0) return;
        var width = _seekArea?.ActualWidth > 0 ? _seekArea.ActualWidth : _left.ActualWidth > 0 ? _left.ActualWidth : 430;
        _progressFill.Width = Math.Max(0, width * Math.Clamp(position / duration, 0, 1));
        _elapsed.Text = TrackInfo.Format(position);
        _remaining.Text = "−" + TrackInfo.Format(Math.Max(0, duration - position));
    }

    /// <summary>Клавиши ← →: на 10 секунд назад или вперёд. Где перематывать нельзя, они переключают песни. Кнопки на экране всегда переключают песни.</summary>
    private static void Skip(double delta)
    {
        if (S.Media.Track is { CanSeek: true, Duration: { } duration } track)
            _ = S.Media.Seek(Math.Clamp(track.PositionAt(DateTimeOffset.UtcNow) + delta, 0, duration));
        else if (delta < 0) _ = S.Media.Previous();
        else _ = S.Media.Next();
    }

    /// <summary>«Играть» или «пауза» на средней кнопке: те же нарисованные значки, что на Mac.</summary>
    private void ShowPlay(bool playing)
    {
        if (_playShown == playing) return;
        _playShown = playing;
        _playIcon.Children.Clear();
        _playIcon.Children.Add(Vec.Icon(playing ? "pause" : "play", 30, Brushes.White));
    }

    private static Button Control(FrameworkElement glyph, Action click, string name)
    {
        if (glyph.Parent is ContentControl old) old.Content = null;
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        var b = new Button { Content = glyph, Width = 44, Height = 44, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Style = U.Style("RoundButton"), Tag = "Flat" };
        U.AutomationName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    // Обновление

    private void Tick()
    {
        // Пока экран открыт, плеер опрашивается раз в секунду: строка текста не отстаёт от песни.
        if (DateTime.UtcNow - _refreshedAt > TimeSpan.FromSeconds(1))
        {
            _refreshedAt = DateTime.UtcNow;
            _ = S.Media.Refresh();
        }
        Render(S.Media.Track, S.Media.Cover, DateTimeOffset.UtcNow);
    }

    /// <summary>Отрисовка состояния: песня, обложка, время. Строки текста едут, только когда сменилась звучащая.
    /// lines — готовый текст (снимки самопроверки); без него текст загружается с lrclib.net.</summary>
    internal void Render(TrackInfo? track, BitmapImage? cover, DateTimeOffset now, List<LyricLine>? lines = null)
    {
        // Длина песни и своя позиция могут появиться позже самой песни (из каталога): левая колонка перестраивается и тогда.
        var key = (track?.Key ?? "") + "|" + (cover != null) + "|" + (track is { Duration: > 0, Position: not null });
        if (key != _trackKey)
        {
            var songChanged = !_trackKey.StartsWith((track?.Key ?? "") + "|", StringComparison.Ordinal) || _trackKey.Length == 0;
            _trackKey = key;
            _backdrop.Source = cover;
            BuildLeft(track, cover);
            if (songChanged)
            {
                _active = int.MinValue;
                ClearRows();
                if (lines != null) _lines = lines;
                else if (track != null) LoadLyrics(track);
            }
        }
        if (track == null) return;
        ShowPlay(track.IsPlaying == true);
        var position = track.PositionAt(now);
        // Пока полосу тянут, она и время идут за курсором; текст песни — за тем, что звучит.
        DrawProgress(track, _scrub ?? position);
        // Строка по тому, что слышно: поправка на Bluetooth и сдвиг текста этой песни (в снимках их нет).
        UpdateLyrics(track, _clock.Steady(S.LyricsSync is { } sync ? sync.Position(track.Key, position) : position, track.Key));
    }

    private void LoadLyrics(TrackInfo track)
    {
        _lines = null;
        _failed = false;
        _loading = true;
        var key = track.Key;
        _ = Lyrics.Fetch(S.Http, track.Title, track.Artist, track.Album, track.Duration).ContinueWith(t =>
        {
            if (!_trackKey.StartsWith(key + "|", StringComparison.Ordinal)) return;
            _loading = false;
            if (t.IsCompletedSuccessfully) _lines = t.Result ?? [];
            else _failed = true;
            _active = int.MinValue;
            ClearRows();
            if (_lines is { Count: > 0 } lines && lines[0].Time >= 0 && lines.All(l => l.Words == null)) LoadWords(track, lines);
        }, Visor.Core.Ui.Scheduler());
    }

    /// <summary>Время каждого слова ищется в других записях той же песни. Строки уже на экране, и меняется только момент,
    /// когда слово загорается.</summary>
    private void LoadWords(TrackInfo track, List<LyricLine> lines) =>
        _ = Lyrics.FetchWords(S.Http, lines, track.Title, track.Artist, track.Duration).ContinueWith(t =>
        {
            if (ReferenceEquals(_lines, lines) && t.IsCompletedSuccessfully && t.Result is { } timed) _lines = timed;
        }, Visor.Core.Ui.Scheduler());

    private void ClearRows()
    {
        _lyrics.Children.Clear();
        _rows.Clear();
    }

    private void ShowNote(string note)
    {
        if (_lyrics.Children.Count == 1 && _lyrics.Children[0] is TextBlock { Tag: "note" } shown && shown.Text == L.T(note)) return;
        ClearRows();
        _lyrics.Height = LineGap * 4;
        _lyrics.Children.Add(new TextBlock
        {
            Text = L.T(note), Tag = "note", FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = U.Hex("#8CFFFFFF"),
            TextWrapping = TextWrapping.Wrap, MaxWidth = _width, VerticalAlignment = VerticalAlignment.Center,
        });
    }

    /// <summary>Текст целиком, с прокруткой: у песни нет разметки по времени или Visor не знает, где она сейчас
    /// (программа не сообщает позицию, а песню он застал уже идущей). Во втором случае нажатие на звучащую строку
    /// запускает текст от неё.</summary>
    private void ShowList(List<LyricLine> lines, bool synced, TrackInfo track)
    {
        var key = track.Key + "|" + synced;
        if (_lyrics.Children.Count == 1 && _lyrics.Children[0] is ScrollViewer { Tag: string shown } && shown == key) return;
        ClearRows();
        _active = int.MinValue;
        var text = new StackPanel { Width = _width, HorizontalAlignment = HorizontalAlignment.Left };
        text.Children.Add(new TextBlock
        {
            Text = synced
                ? L.F("{0} не сообщает, где сейчас песня. Нажмите на строку, которая звучит, и текст пойдёт за песней. Следующая песня пойдёт сама.", L.Exact(track.Source.Name))
                : L.T("У этой песни в каталоге нет разметки по времени: текст показан целиком, строки не подсвечиваются и не перематывают."),
            FontSize = 13, Foreground = U.Hex("#80FFFFFF"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
        });
        foreach (var line in lines)
        {
            var row = new TextBlock
            {
                Text = line.Text.Trim().Length == 0 ? (synced ? "♪" : " ") : line.Text.Trim(), FontSize = 26, FontWeight = FontWeights.SemiBold,
                Foreground = U.Hex("#D9FFFFFF"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            };
            if (synced)
            {
                var at = line.Time;
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (_, _) => S.Media.Anchor(at);
            }
            text.Children.Add(row);
        }
        _lyrics.Height = Math.Min(640, ActualHeight > 0 ? ActualHeight * 0.7 : 640);
        _lyrics.Children.Add(new ScrollViewer
        {
            Content = text, Tag = key, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalAlignment = HorizontalAlignment.Left, Focusable = false,
        });
    }

    private void UpdateLyrics(TrackInfo track, double position)
    {
        if (_lines is not { Count: > 0 } lines)
        {
            ShowNote(_loading ? "Ищу текст…" : _failed ? "Не получилось загрузить текст. Проверьте интернет." : "Текста этой песни нет в каталоге.");
            return;
        }
        var synced = lines[0].Time >= 0;
        if (!synced || track.Position == null)
        {
            ShowList(lines, synced, track);
            return;
        }
        var active = Lyrics.ActiveIndex(lines, position);
        MoveRows(lines, active);
        foreach (var (index, row) in _rows)
        {
            var times = Karaoke.Times(lines, index);
            // У ноты в паузе слов нет: она горит сразу.
            row.Light(index == (active ?? -1), times.Length == 0 ? int.MaxValue : Karaoke.Sung(times, position), _snapshot);
        }
    }

    /// <summary>Строки едут, только когда сменилась звучащая.</summary>
    private void MoveRows(List<LyricLine> lines, int? active)
    {
        if (active == _active) return;
        var first = _active == int.MinValue;
        _active = active;
        if (_lyrics.Children.Count > 0 && _lyrics.Children[0] is TextBlock { Tag: "note" } or ScrollViewer) ClearRows();
        _lyrics.Height = LineGap * 4;
        var wanted = Lyrics.Window(lines, active);
        var keep = wanted.Select(r => r.Index).ToHashSet();
        foreach (var gone in _rows.Keys.Where(i => !keep.Contains(i)).ToList())
        {
            var row = _rows[gone];
            _rows.Remove(gone);
            Animate(row, -3, first, () => _lyrics.Children.Remove(row));
        }
        foreach (var r in wanted)
        {
            if (!_rows.TryGetValue(r.Index, out var row))
            {
                row = NewRow(r.Text);
                if (r.Index >= 0)
                {
                    // Нажатие на строку: программа перематывает песню к ней; если позицию считает Visor, текст идёт от неё.
                    var at = lines[r.Index].Time;
                    row.Cursor = Cursors.Hand;
                    row.MouseLeftButtonUp += (_, _) =>
                    {
                        if (S.Media.Track is { CanSeek: true }) _ = S.Media.Seek(at);
                        else S.Media.Anchor(at);
                    };
                }
                _rows[r.Index] = row;
                _lyrics.Children.Add(row);
                Place(row, first ? r.Offset : 3);
            }
            Animate(row, r.Offset, first);
        }
    }

    private LyricRow NewRow(string text)
    {
        var row = new LyricRow(text, _width, FontFamily, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransformOrigin = new Point(0, 0.5), Effect = new BlurEffect { Radius = 0 },
        };
        var transforms = new TransformGroup();
        transforms.Children.Add(new ScaleTransform(1, 1));
        transforms.Children.Add(new TranslateTransform(0, 0));
        row.RenderTransform = transforms;
        return row;
    }

    /// <summary>Строка песни из отдельных слов: спетые жирные и белые, остальные обычные и бледнее. Место каждого слова
    /// отмерено по жирному шрифту, поэтому строка не прыгает, когда слово загорается.</summary>
    private sealed class LyricRow : Canvas
    {
        private readonly List<(TextBlock Bold, TextBlock Plain)> _words = [];
        private readonly string _text;
        private (bool Current, int Sung)? _shown;

        public LyricRow(string text, double width, FontFamily family, double dpi)
        {
            _text = text;
            double Measure(string word, double size, FontWeight weight) => new FormattedText(word, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, dpi).WidthIncludingTrailingWhitespace;
            var layout = Karaoke.Layout(text, width, (word, size) => Measure(word, size, FontWeights.Bold));
            var line = family.LineSpacing * layout.Size;
            Width = width;
            Height = line * layout.Rows;
            // Прозрачный фон ловит нажатия и между словами.
            Background = Brushes.Transparent;
            foreach (var place in layout.Places)
            {
                var bold = new TextBlock { Text = place.Text, FontSize = layout.Size, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Opacity = 0 };
                // Обычное слово растянуто до ширины жирного: пробелы между словами остаются ровными.
                var plain = new TextBlock
                {
                    Text = place.Text, FontSize = layout.Size, FontWeight = FontWeights.Normal, Foreground = Brushes.White,
                    RenderTransform = new ScaleTransform(place.Width / Math.Max(1, Measure(place.Text, layout.Size, FontWeights.Normal)), 1),
                };
                foreach (var word in new[] { bold, plain })
                {
                    SetLeft(word, place.X);
                    SetTop(word, place.Row * line);
                    Children.Add(word);
                }
                _words.Add((bold, plain));
            }
        }

        /// <summary>Слова загораются только в звучащей строке; у соседних все обычные.</summary>
        public void Light(bool current, int sung, bool instant)
        {
            if (_shown == (current, sung)) return;
            instant |= _shown == null;
            _shown = (current, sung);
            for (var i = 0; i < _words.Count; i++)
            {
                var lit = current && i < sung;
                Fade(_words[i].Bold, lit ? 1 : 0, instant);
                Fade(_words[i].Plain, lit ? 0 : current ? 0.5 : 1, instant);
            }
        }

        private static void Fade(TextBlock word, double opacity, bool instant)
        {
            if (instant)
            {
                word.BeginAnimation(OpacityProperty, null);
                word.Opacity = opacity;
                return;
            }
            word.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(160)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>Экранный диктор читает строку целиком, а не каждое слово по два раза.</summary>
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(LyricRow row) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(row)
        {
            protected override string GetNameCore() => row._text;
            protected override List<System.Windows.Automation.Peers.AutomationPeer>? GetChildrenCore() => null;
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Text;
        }
    }

    /// <summary>Вид строки по её месту: звучащая крупно и ярко, соседние мельче, бледнее и чуть размыты, дальние невидимы.</summary>
    private static (double Scale, double Opacity, double Blur, double Y) Look(int offset)
    {
        var d = Math.Abs(offset);
        var scale = d == 0 ? 1 : d == 1 ? 0.64 : 0.5;
        var opacity = d == 0 ? 1 : d == 1 ? (offset < 0 ? 0.32 : 0.5) : 0;
        var blur = d == 0 ? 0 : d == 1 ? 1.4 : 8;
        return (scale, opacity, blur, offset * LineGap);
    }

    private static void Place(LyricRow row, int offset)
    {
        var (scale, opacity, blur, y) = Look(offset);
        var group = (TransformGroup)row.RenderTransform;
        var s = (ScaleTransform)group.Children[0];
        s.ScaleX = s.ScaleY = scale;
        ((TranslateTransform)group.Children[1]).Y = y;
        row.Opacity = opacity;
        ((BlurEffect)row.Effect).Radius = blur;
    }

    private void Animate(LyricRow row, int offset, bool instant, Action? done = null)
    {
        if (instant || _snapshot)
        {
            Place(row, offset);
            done?.Invoke();
            return;
        }
        var (scale, opacity, blur, y) = Look(offset);
        var duration = TimeSpan.FromMilliseconds(560);
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var group = (TransformGroup)row.RenderTransform;
        var s = (ScaleTransform)group.Children[0];
        s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, duration) { EasingFunction = ease });
        s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, duration) { EasingFunction = ease });
        ((TranslateTransform)group.Children[1]).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, duration) { EasingFunction = ease });
        ((BlurEffect)row.Effect).BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(blur, duration) { EasingFunction = ease });
        var fade = new DoubleAnimation(opacity, duration) { EasingFunction = ease };
        if (done != null) fade.Completed += (_, _) => done();
        row.BeginAnimation(OpacityProperty, fade);
    }
}
