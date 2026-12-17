using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Медиа», как на Mac (MediaView.swift): плеер с выбором сервиса, текстом песни и поиском, телесуфлёр, заметки.</summary>
internal sealed class MediaPage : Page
{
    private MediaSub _sub = Enum.TryParse<MediaSub>(S.Defaults.String("media.sub"), out var s) ? s : MediaSub.Player;
    private bool _showLyrics;
    private bool _showCover;
    /// <summary>Экран «Где играет»: устройства Spotify.</summary>
    private bool _showDevices;
    /// <summary>Экран плейлистов Spotify.</summary>
    private bool _showPlaylists;
    private readonly TextBox _spotifyId = U.Field("Client ID");

    // Текст песни
    private List<LyricLine>? _lyrics;
    private string _lyricsKey = "";
    private bool _lyricsLoading;
    private bool _lyricsFailed;
    private bool _lyricsUnknown;
    /// <summary>Сколько пояснений стоит в списке текста перед строками песни.</summary>
    private int _lyricsHead;
    private readonly ScrollViewer _lyricsScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
    private readonly StackPanel _lyricsPanel = new();
    private int? _active = -1;
    private readonly DispatcherTimer _fast = new() { Interval = TimeSpan.FromMilliseconds(250) };

    // Перемотка
    private Grid? _seek;
    private double? _scrub;

    // Поиск
    private readonly TextBox _search = U.Field("Найти песню или строчку из текста");
    private readonly Popup _dropdown = new() { AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.None };
    private List<SearchHit> _hits = [];
    private bool _searching;
    private int? _selected;
    private CancellationTokenSource? _searchCts;

    // Телесуфлёр и заметки
    private readonly TextBox _prompterText = U.Field("Вставьте текст выступления.", multiline: true);
    private readonly Canvas _viewport = new() { ClipToBounds = true, Height = 150 };
    private readonly TextBlock _prompterView = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
    private readonly TextBox _noteEditor = U.Field("", multiline: true);
    private Guid? _note;
    private bool _confirmDelete;
    private bool _wired;
    private DateTime _lastFrame = DateTime.UtcNow;

    private PlayerModel Model => S.Media.Model;

    public override void Shown()
    {
        if (!_wired) Wire();
        _ = S.Media.Refresh();
        Refresh();
    }

    private void Wire()
    {
        _wired = true;
        _lyricsScroll.Content = _lyricsPanel;
        _fast.Tick += (_, _) => FastTick();
        _fast.Start();
        _search.Width = 380;
        _search.MinHeight = 28;
        _search.Height = 28;
        _search.Padding = new Thickness(26, 0, 8, 0);
        _search.FontSize = 12.5;
        _search.TextChanged += (_, _) => _ = RunSearch(_search.Text);
        _search.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case System.Windows.Input.Key.Down: Move(1); e.Handled = true; break;
                case System.Windows.Input.Key.Up: Move(-1); e.Handled = true; break;
                case System.Windows.Input.Key.Enter: PlaySelected(); e.Handled = true; break;
                case System.Windows.Input.Key.Escape when _search.Text.Length > 0: _search.Text = ""; e.Handled = true; break;
            }
        };
        _dropdown.PlacementTarget = _search;
        _dropdown.VerticalOffset = 6;
        _prompterText.Text = S.Teleprompter.Text;
        _prompterText.TextChanged += (_, _) =>
        {
            S.Teleprompter.SetText(_prompterText.Text);
            _prompterView.Text = _prompterText.Text.Length == 0 ? " " : _prompterText.Text;
        };
        _prompterView.Text = S.Teleprompter.Text.Length == 0 ? " " : S.Teleprompter.Text;
        _viewport.Children.Add(_prompterView);
        _viewport.SizeChanged += (_, _) => PlacePrompter();
        _noteEditor.TextChanged += (_, _) =>
        {
            if (_note is { } id) S.Notes.Update(id, _noteEditor.Text);
        };
    }

    /// <summary>Четыре раза в секунду: позиция перемотки, подсвеченная строка текста, прокрутка телесуфлёра. Без перестройки страницы.</summary>
    private void FastTick()
    {
        if (!View.IsVisible) return;
        var now = DateTime.UtcNow;
        var seconds = (now - _lastFrame).TotalSeconds;
        _lastFrame = now;
        if (_sub == MediaSub.Teleprompter)
        {
            S.Teleprompter.ContentHeight = _prompterView.ActualHeight;
            var wasRunning = S.Teleprompter.IsRunning;
            S.Teleprompter.Advance(seconds);
            PlacePrompter();
            if (wasRunning && !S.Teleprompter.IsRunning) Refresh();
            return;
        }
        if (Model.NowPlaying is not { } track) return;
        if (_seek != null && _scrub == null) DrawSeek(_seek, track, track.PositionAt(DateTimeOffset.UtcNow));
        if (_showLyrics) HighlightLyrics(track);
    }

    public override void Tick() { }

    public MediaSub Sub => _sub;

    /// <summary>Открыт текст песни или крупная обложка: Esc сначала закрывает их.</summary>
    public bool LayerOpen => _sub == MediaSub.Player && (_showCover || _showLyrics || _showDevices || _showPlaylists);

    public override bool Run(IslandCommand command)
    {
        var playing = !Model.SourcesVisible && Model.NowPlaying != null;
        switch (command)
        {
            case IslandCommand.SubPrev or IslandCommand.SubNext:
                Switch(KeyRouter.Cycle(Enum.GetValues<MediaSub>(), _sub, command == IslandCommand.SubNext ? 1 : -1));
                return true;
            case IslandCommand.MediaBack:
                _showCover = false;
                _showLyrics = false;
                _showDevices = false;
                if (_showPlaylists) S.Playlists.Close();
                _showPlaylists = false;
                Refresh();
                return true;
            case IslandCommand.PlayPause when playing: _ = S.Media.TogglePlay(); return true;
            case IslandCommand.NextTrack when playing: _ = S.Media.Next(); return true;
            case IslandCommand.PreviousTrack when playing: _ = S.Media.Previous(); return true;
            case IslandCommand.SeekForward or IslandCommand.SeekBack when playing:
                // Shift со стрелками перематывает на 10 секунд, если программа отдаёт позицию.
                if (Model.NowPlaying is { CanSeek: true, Duration: { } duration, Position: not null } track)
                    _ = S.Media.Seek(Math.Clamp(track.PositionAt(DateTimeOffset.UtcNow) + (command == IslandCommand.SeekForward ? 10 : -10), 0, duration));
                return true;
            case IslandCommand.PrompterToggle: S.Teleprompter.Toggle(); Refresh(); return true;
            case IslandCommand.PrompterRewind: S.Teleprompter.Rewind(); PlacePrompter(); return true;
            case IslandCommand.PrompterFaster or IslandCommand.PrompterSlower:
                S.Teleprompter.SetSpeed(S.Teleprompter.Speed + (command == IslandCommand.PrompterFaster ? 10 : -10));
                Refresh();
                return true;
            default:
                return false;
        }
    }

    private void Switch(MediaSub sub)
    {
        _sub = sub;
        S.Defaults.Set("media.sub", sub.ToString());
        if (sub != MediaSub.Teleprompter) S.Teleprompter.Pause();
        Refresh();
    }

    public override void Refresh()
    {
        var head = new DockPanel();
        var subs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in Enum.GetValues<MediaSub>())
        {
            var title = item switch { MediaSub.Player => "Плеер", MediaSub.Teleprompter => "Телесуфлёр", _ => "Заметки" };
            var b = U.Btn(title, () => Switch(item), item == _sub ? "Selected" : "Flat");
            b.Height = 26;
            b.Padding = new Thickness(12, 0, 12, 0);
            b.FontWeight = FontWeights.Normal;
            b.Margin = new Thickness(0, 0, 2, 0);
            subs.Children.Add(b);
        }
        if (_sub == MediaSub.Player)
        {
            var field = new Grid();
            field.Children.Add(U.Reuse(_search));
            field.Children.Add(U.Icon("", 11.5, U.Res("Muted")).Margin(10, 0, 0, 0).Also(t => t.IsHitTestVisible = false));
            DockPanel.SetDock(field, Dock.Right);
            head.Children.Add(field);
        }
        head.Children.Add(subs);
        UIElement body = _sub switch
        {
            MediaSub.Player => Player(),
            MediaSub.Teleprompter => Teleprompter(),
            _ => Notes(),
        };
        // Плеер и телесуфлёр без своей прокрутки листаются целиком; у текста песни и заметок она своя.
        if (_sub == MediaSub.Teleprompter || (_sub == MediaSub.Player && !_showLyrics && !_showPlaylists)) body = U.ScrollFit(body);
        Host.Content = U.TopFill(head, body, 10);
    }

    // Плеер

    private UIElement Player()
    {
        _seek = null;
        if (_showPlaylists) return PlaylistsScreen();
        if (_showDevices) return DevicesScreen();
        if (Model.SourcesVisible || Model.NowPlaying is not { } track) return Sources();
        if (_showLyrics) return LyricsScreen(track);
        if (_showCover) return CoverScreen(track);
        return Layout(track);
    }

    private UIElement Sources()
    {
        var tiles = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var app in MusicApp.All) tiles.Children.Add(AppTile(app));
        TextBlock Center(TextBlock t)
        {
            t.TextAlignment = TextAlignment.Center;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.MaxWidth = 440;
            return t;
        }
        UIElement? waiting = null;
        if (Model.WaitingApp is { } wanted)
        {
            // Выбранный сервис ещё не играет: где включить песню. Без этого плеер показывал бы прежний сервис на паузе.
            var installed = MusicLauncher.IsInstalled(wanted);
            var open = U.Btn(installed ? L.F("Открыть {0}", wanted.Name) : "Открыть сайт", () => MusicLauncher.Open(wanted), "Primary");
            open.HorizontalAlignment = HorizontalAlignment.Center;
            waiting = U.Card(U.V(6,
                Center(U.T(L.F("{0}: пока ничего не играет", wanted.Name), 14, weight: FontWeights.SemiBold)),
                Center(U.Muted("Включите песню там: трек, обложка и кнопки появятся здесь сами.", 12, wrap: true)),
                open), 12);
        }
        var panel = U.V(10,
            waiting,
            Center(U.T(Model.WaitingApp != null ? "Или выберите другой сервис" : Model.NowPlaying == null ? "Ничего не играет" : "Выберите, откуда играть", 17, weight: FontWeights.SemiBold)),
            Center(U.Muted("Visor показывает песню из запущенной программы. Поддерживаются эти сервисы: откройте любой и включите музыку.", 12.5, wrap: true)),
            tiles,
            Center(U.Muted("Нет приложения на компьютере: сервис откроется на сайте в браузере, его песня всё равно появится здесь. Подойдёт и любая другая программа, которая показывает песню в регуляторе громкости Windows.", 11, wrap: true)),
            Model.NowPlaying != null ? LinkButton("Назад к плееру", () =>
            {
                Model.ShowSources = false;
                Refresh();
            }) : null,
            S.Media.Failure != null ? Center(U.T(S.Media.Failure, 11.5, U.Res("Waiting"), wrap: true)) : null);
        panel.VerticalAlignment = VerticalAlignment.Center;
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        return panel;
    }

    private static Button LinkButton(string text, Action click)
    {
        var b = U.Btn(text, click, "Flat");
        b.FontSize = 12;
        b.FontWeight = FontWeights.Normal;
        b.HorizontalAlignment = HorizontalAlignment.Center;
        return b;
    }

    private UIElement AppTile(MusicApp app)
    {
        var installed = MusicLauncher.IsInstalled(app);
        var name = U.T(app.Name, 11, weight: FontWeights.SemiBold);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var sub = U.Muted(installed ? "Открыть" : "Открыть сайт", 10);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        var logo = ServiceLogo(app.Id, app.Tint);
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border
        {
            Width = 92, Height = 88, Margin = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(12),
            Background = U.Res("Card"), BorderBrush = U.Res("CardBorder"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
            Child = U.V(5, logo, name, sub).Also(p => p.VerticalAlignment = VerticalAlignment.Center),
        };
        tile.Hint(app.Name, installed ? "Открыть приложение и показывать его в плеере." : "Приложение не установлено: откроется сайт сервиса.");
        U.AutomationName(tile, app.Name);
        tile.MouseEnter += (_, _) => tile.Background = U.Res("Hover");
        tile.MouseLeave += (_, _) => tile.Background = U.Res("Card");
        return tile.OnClick(() =>
        {
            Model.PreferredApp = app.Id;
            Model.ShowSources = false;
            MusicLauncher.Open(app);
            Refresh();
        });
    }

    /// <summary>Знак сервиса простыми фигурами в его цветах, как ServiceLogo на Mac.</summary>
    private static FrameworkElement ServiceLogo(string id, string tint)
    {
        var color = U.Hex(tint);
        var g = new Grid { Width = 34, Height = 34 };
        switch (id)
        {
            case "ytmusic":
                g.Children.Add(new Ellipse { Fill = color });
                g.Children.Add(new Ellipse { Stroke = Brushes.White, StrokeThickness = 2.2, Margin = new Thickness(8) });
                g.Children.Add(new Polygon { Points = [new(15, 13), new(15, 21), new(21.5, 17)], Fill = Brushes.White });
                break;
            case "soundcloud":
                g.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(8) });
                g.Children.Add(Vec.Icon("cloud", 20, Brushes.White));
                break;
            case "spotify":
                g.Children.Add(new Ellipse { Fill = color });
                double[] widths = [20, 17, 13], strokes = [3.4, 2.8, 2.3];
                for (var row = 0; row < 3; row++)
                {
                    var w = widths[row];
                    var x0 = (34 - w) / 2;
                    var y = 12 + row * 5.5;
                    var arc = new Path
                    {
                        Stroke = Brushes.Black, StrokeThickness = strokes[row], StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                        Data = new PathGeometry([new PathFigure(new Point(x0, y + 3), [new QuadraticBezierSegment(new Point(17, y - 2.4), new Point(x0 + w, y + 3), true)], false)]),
                    };
                    g.Children.Add(arc);
                }
                break;
            case "music":
                g.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#FFFA5C6E"), color.Color, 90),
                });
                g.Children.Add(Vec.Icon("note", 19, Brushes.White));
                break;
            default:
                g.Children.Add(new Ellipse { Fill = color });
                g.Children.Add(Vec.Icon("note", 18, Brushes.Black));
                break;
        }
        return g;
    }

    /// <summary>Обложка: пока её нет, тёмная плитка с нотой. Скругление 7 % от размера, без тени.</summary>
    private static Border CoverArt(ImageSource? image, double size)
    {
        var g = new Grid();
        g.Children.Add(U.Icon("", size * 0.28, U.Hex("#FF474747")).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        if (image != null) g.Children.Add(new Image { Source = image, Stretch = Stretch.UniformToFill });
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.07), ClipToBounds = true,
            Background = U.Res("Card"), BorderBrush = U.Hex("#14FFFFFF"), BorderThickness = new Thickness(1),
            Child = new Border { CornerRadius = new CornerRadius(size * 0.07), ClipToBounds = true, Child = g },
        };
    }

    private UIElement Layout(TrackInfo track)
    {
        var cover = CoverArt(S.Media.Cover, 200).Tip("Открыть обложку").OnClick(() =>
        {
            _showCover = true;
            Refresh();
        });

        // Высота не меньше обложки, но не ровно 200: с альбомом, полосой времени и кнопками колонка выше обложки,
        // и при жёсткой высоте кнопки под полосой обрезались наполовину. Тогда колонка выступает за обложку, как на Mac.
        var right = new DockPanel { Width = 360, MinHeight = 200, LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
        var top = new StackPanel();
        top.Children.Add(SourceLabel(track));
        var title = U.T(track.Title, 24, weight: FontWeights.SemiBold, wrap: true);
        title.MaxHeight = 64;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(0, 10, 0, 0);
        top.Children.Add(title);
        if (track.Artist.Length > 0) top.Children.Add(ArtistRow(track));
        if (track.Album.Length > 0) top.Children.Add(U.Muted(track.Album, 12).Margin(0, 6, 0, 0));
        if (!track.Live)
            top.Children.Add(U.Muted("Программа закрыта. «Играть» откроет её и включит песню.", 11, wrap: true).Margin(0, 6, 0, 0));
        DockPanel.SetDock(top, Dock.Top);
        right.Children.Add(top);

        var bottom = new StackPanel();
        // Полоса времени есть и у песни, чью позицию считает Visor (программа её не сообщает): её видно, но тянуть нельзя.
        var timed = track.CanSeek || track is { Live: true, Estimated: true, Duration: > 0, Position: not null };
        if (timed)
        {
            _seek = SeekBar(track);
            bottom.Children.Add(_seek);
        }
        var controls = Controls(track);
        controls.Margin = new Thickness(0, timed ? 6 : 0, 0, 0);
        bottom.Children.Add(controls);
        if (S.Media.Failure != null && track.Live) bottom.Children.Add(U.T(S.Media.Failure, 11, U.Res("Waiting"), wrap: true).Margin(0, 6, 0, 0));
        DockPanel.SetDock(bottom, Dock.Bottom);
        right.Children.Add(bottom);

        var row = U.H(28, cover, right);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    private UIElement SourceLabel(TrackInfo track)
    {
        // Знак сервиса, как на Mac (там значок программы). У неизвестного источника, например браузера, квадрат его цвета.
        FrameworkElement dot = MusicApp.ForSource(track.Source.Id) is { } service
            ? new Viewbox { Width = 18, Height = 18, Child = ServiceLogo(service.Id, service.Tint) }
            : new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Background = U.Hex(track.Source.Tint) };
        var change = new Border
        {
            Height = 20, Padding = new Thickness(7, 0, 7, 0), CornerRadius = new CornerRadius(10), Background = U.Res("Hover"), Cursor = Cursors.Hand,
            Child = U.H(4, U.Icon("", 9.5, U.Res("Muted")), U.Muted("Сменить", 10.5)),
        };
        change.Hint("Сменить", "Выбрать другой сервис: Spotify, Apple Music, Яндекс Музыка.");
        change.OnClick(() =>
        {
            Model.ShowSources = true;
            Refresh();
        });
        return U.H(7, dot, U.T(track.Source.Name, 12, U.Res("Muted"), FontWeights.SemiBold), change);
    }

    private static UIElement ArtistRow(TrackInfo track)
    {
        UIElement face;
        if (S.Media.Avatar is { } avatar)
            face = new Ellipse { Width = 28, Height = 28, Fill = new ImageBrush(avatar) { Stretch = Stretch.UniformToFill }, Stroke = U.Hex("#1AFFFFFF") };
        else
        {
            var letter = U.T(track.Artist[..1].ToUpperInvariant(), 12, U.Res("Muted"), FontWeights.SemiBold);
            letter.HorizontalAlignment = HorizontalAlignment.Center;
            face = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = U.Res("Card"), Child = letter, BorderBrush = U.Hex("#1AFFFFFF"), BorderThickness = new Thickness(1) };
        }
        return U.H(9, face, U.T(track.Artist, 15, U.Hex("#FFD1D1D1"))).Margin(0, 8, 0, 0);
    }

    /// <summary>Таймлайн: тянется за любую точку полосы, позиция идёт сама между опросами плеера.</summary>
    private Grid SeekBar(TrackInfo track)
    {
        var g = new Grid { Height = 40, Background = Brushes.Transparent, Cursor = track.CanSeek ? Cursors.Hand : Cursors.Arrow };
        if (!track.CanSeek)
        {
            g.Hint(L.F("{0} не сообщает время песни", L.Exact(track.Source.Name)), "Время считает Visor с начала песни. Перемотать отсюда нельзя; если текст разошёлся с песней, нажмите в нём на строку, которая звучит.");
            DrawSeek(g, track, track.PositionAt(DateTimeOffset.UtcNow));
            return g;
        }
        U.AutomationName(g, "Перемотка");
        g.MouseLeftButtonDown += (_, e) =>
        {
            g.CaptureMouse();
            Scrub(g, track, e.GetPosition(g).X);
        };
        g.MouseMove += (_, e) => { if (g.IsMouseCaptured) Scrub(g, track, e.GetPosition(g).X); };
        g.MouseLeftButtonUp += (_, e) =>
        {
            if (!g.IsMouseCaptured) return;
            g.ReleaseMouseCapture();
            var target = Fraction(g, e.GetPosition(g).X) * (track.Duration ?? 0);
            _ = S.Media.Seek(target);
            _scrub = null;
        };
        DrawSeek(g, track, track.PositionAt(DateTimeOffset.UtcNow));
        return g;
    }

    private static double Fraction(FrameworkElement g, double x) => g.ActualWidth > 0 ? Math.Clamp(x / g.ActualWidth, 0, 1) : 0;

    private void Scrub(Grid g, TrackInfo track, double x)
    {
        _scrub = Fraction(g, x) * (track.Duration ?? 0);
        DrawSeek(g, track, _scrub.Value);
    }

    private void DrawSeek(Grid g, TrackInfo track, double value)
    {
        var duration = track.Duration ?? 0;
        var fraction = duration > 0 ? Math.Min(1, value / duration) : 0;
        var width = g.ActualWidth > 0 ? g.ActualWidth : 360;
        var knob = _scrub == null ? 10 : 14;
        var canvas = new Canvas { Height = 22, VerticalAlignment = VerticalAlignment.Top };
        canvas.Children.Add(new Border { Width = width, Height = 4, CornerRadius = new CornerRadius(2), Background = U.Hex("#29FFFFFF") }.Also(b => Canvas.SetTop(b, 9)));
        canvas.Children.Add(new Border { Width = Math.Max(4, width * fraction), Height = 4, CornerRadius = new CornerRadius(2), Background = U.Hex(track.Source.Tint) }.Also(b => Canvas.SetTop(b, 9)));
        var dot = new Ellipse { Width = knob, Height = knob, Fill = Brushes.White };
        Canvas.SetLeft(dot, width * fraction - knob / 2.0);
        Canvas.SetTop(dot, 11 - knob / 2.0);
        canvas.Children.Add(dot);
        var times = U.Row(U.Muted(TrackInfo.Format(value), 11), U.Muted(TrackInfo.Format(duration), 11));
        times.VerticalAlignment = VerticalAlignment.Bottom;
        g.Children.Clear();
        g.Children.Add(canvas);
        g.Children.Add(times);
    }

    /// <summary>icon — нарисованный значок (IconShapes), как на кнопках плеера Mac; без него значок шрифта Windows.</summary>
    private static Button Round(string glyph, double size, Action click, string tip, bool filled = false, Brush? fill = null, Brush? fore = null, string? icon = null)
    {
        var ink = filled ? fore ?? Brushes.Black : Brushes.White;
        var b = new Button
        {
            Width = size, Height = size, Cursor = Cursors.Hand, FocusVisualStyle = null,
            Template = RoundTemplate(),
            Background = filled ? fill ?? Brushes.White : U.Res("Hover"),
            Foreground = filled ? fore ?? Brushes.Black : Brushes.White,
            Content = icon != null ? Vec.Icon(icon, size * 0.46, ink, glyph)
                : U.Icon(glyph, size * 0.36).Also(t => { t.Foreground = ink; t.HorizontalAlignment = HorizontalAlignment.Center; }),
        };
        U.AutomationName(b, tip);
        // «Пауза (пробел)» → название «Пауза» и клавиша «Пробел» в подсказке.
        var open = tip.LastIndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && tip.EndsWith(')'))
        {
            var key = tip[(open + 2)..^1];
            b.Hint(tip[..open], null, char.ToUpperInvariant(key[0]) + key[1..]);
        }
        else b.Hint(tip);
        b.Click += (_, _) => click();
        return b;
    }

    private static ControlTemplate? _round;

    /// <summary>Круг целиком нажимается, при нажатии чуть уменьшается (PressStyle на Mac).
    /// Сеттер шаблона может менять только элементы шаблона, а не преобразование по имени: прежний TargetName="Scale"
    /// ронял Visor при первом показе плеера с песней (KeyNotFoundException 'Scale'). Уменьшение задаётся целиком.</summary>
    internal static ControlTemplate RoundTemplate()
    {
        if (_round != null) return _round;
        var xaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
              <Grid x:Name="G" RenderTransformOrigin="0.5,0.5" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Ellipse Fill="{TemplateBinding Background}" />
                <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property="IsPressed" Value="True">
                  <Setter TargetName="G" Property="Opacity" Value="0.85" />
                  <Setter TargetName="G" Property="RenderTransform">
                    <Setter.Value><ScaleTransform ScaleX="0.93" ScaleY="0.93" /></Setter.Value>
                  </Setter>
                </Trigger>
                <Trigger Property="IsMouseOver" Value="True">
                  <Setter TargetName="G" Property="Opacity" Value="0.92" />
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        return _round = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    private StackPanel Controls(TrackInfo track)
    {
        var tint = U.Hex(track.Source.Tint);
        var glyph = track.Source.DarkGlyph ? Brushes.Black : Brushes.White;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        void Add(UIElement e) => row.Children.Add(((FrameworkElement)e).Margin(row.Children.Count == 0 ? 0 : 16, 0, 0, 0));
        if (track.Live)
        {
            Add(Round("", 38, () => _ = S.Media.Previous(), "Предыдущая песня (P)", icon: "backward"));
            Add(Round(track.IsPlaying == true ? "" : "", 52, () => _ = S.Media.TogglePlay(), track.IsPlaying == true ? "Пауза (пробел)" : "Играть (пробел)", true, tint, glyph, track.IsPlaying == true ? "pause" : "play"));
            Add(Round("", 38, () => _ = S.Media.Next(), "Следующая песня (N)", icon: "forward"));
        }
        else Add(Round("", 52, () => _ = S.Media.TogglePlay(), "Открыть программу и играть", true, tint, glyph, "play"));
        // Кнопки Spotify стоят после «else»: в 0.1.27 они оказались между «if (track.Live)» и «else», и «else» относился к ним.
        // У остальных сервисов тогда появлялась вторая большая кнопка «Играть», а у закрытого Spotify её не было вовсе.
        if (track.Source.Id == MediaSourceInfo.Spotify.Id)
        {
            Add(Round("\uE90B", 38, OpenPlaylists, "Плейлисты", icon: "playlist")
                .Hint("Плейлисты", "Включить плейлист или добавить в него играющую песню."));
            Add(Round("\uE8EA", 38, OpenDevices, "Где играет", icon: "devices")
                .Hint("Где играет", "Перенести Spotify на телефон, колонку или этот компьютер."));
        }
        Add(Round("", 38, () =>
        {
            _showLyrics = !_showLyrics;
            Refresh();
        }, _showLyrics ? "Скрыть текст песни" : "Текст песни: строка, которая звучит сейчас, подсвечивается.", _showLyrics, U.Res("Selected"), Brushes.White, "lyrics"));
        Add(Round("\uE740", 38, FullscreenPlayer.Open, "Песня на весь экран: обложка и текст песни. Выйти: Esc.", icon: "fullscreen"));
        // У Spotify семь кнопок (с плейлистами и «Где играет»): с промежутком 16 ряд шире колонки в 360 и обрезался по краям.
        var gap = row.Children.Count > 5 ? 10 : 16;
        for (var i = 1; i < row.Children.Count; i++) ((FrameworkElement)row.Children[i]).Margin = new Thickness(gap, 0, 0, 0);
        return row;
    }

    // Где играет

    // Плейлисты

    /// <summary>Режим снимков: открыть или закрыть экран плейлистов.</summary>
    internal void SnapshotPlaylists(bool on) => _showPlaylists = on;

    private void OpenPlaylists()
    {
        _showPlaylists = true;
        _showDevices = false;
        Refresh();
        if (!S.Snapshot) _ = S.Playlists.Load(Model.NowPlaying?.Title);
    }

    private void ClosePlaylists()
    {
        _showPlaylists = false;
        S.Playlists.Close();
        Refresh();
    }

    /// <summary>Вход заново (права на плейлисты появились в 0.1.28), затем список перечитывается.</summary>
    private async Task SignInForPlaylists()
    {
        await S.Spotify.SignIn(U.Open);
        if (S.Spotify.SignedIn) await S.Playlists.Load(Model.NowPlaying?.Title, force: true);
    }

    private async Task PlayFromList(SpotifyPlaylist playlist, SpotifySong? song)
    {
        if (await S.Playlists.Play(playlist, song, U.Open, Environment.MachineName)) ClosePlaylists();
    }

    /// <summary>Плейлисты на месте плеера, как PlaylistsScreen на Mac: нажатие на плейлист включает его, кнопка со списком
    /// раскрывает песни, кнопка справа добавляет играющую песню или убирает её (только в своих и общих плейлистах).</summary>
    private UIElement PlaylistsScreen()
    {
        var lib = S.Playlists;
        var track = Model.NowPlaying;
        var close = U.IconBtn("\uE711", ClosePlaylists, "Назад к плееру", null, 28, null, "Esc");
        UIElement title;
        if (lib.Opened is { } opened)
        {
            var back = U.IconBtn("\uE76B", lib.Close, "К плейлистам", null, 28);
            var count = lib.Songs.Count;
            title = U.H(8, back, U.T(opened.Name, 15, weight: FontWeights.SemiBold),
                count > 0 ? U.Muted($"{count} {Text.Plural(count, "песня", "песни", "песен")}", 11.5) : null);
        }
        else
        {
            var summary = lib.TrackTitle is not { } song ? null
                : lib.ContainingCount == 0 ? L.F("«{0}» ещё ни в одном", song) : L.F("«{0}» есть в {1}", song, lib.ContainingCount);
            title = U.H(10, U.T("Плейлисты", 15, weight: FontWeights.SemiBold), summary == null ? null : U.Muted(summary, 11.5));
        }
        var reload = U.Btn("Обновить", () => _ = lib.Load(track?.Title, force: true), "Flat", "Перечитать плейлисты и то, в каких из них есть песня.");
        reload.IsEnabled = !lib.Loading;
        reload.Visibility = lib.Opened == null ? Visibility.Visible : Visibility.Hidden;
        var head = U.Row(title, reload, close);

        UIElement? Login() => !lib.NeedsLogin ? null
            : !S.Spotify.SignedIn ? U.Btn("Где играет", () =>
            {
                _showPlaylists = false;
                _showDevices = true;
                Refresh();
            }, "Primary", "Там подключается Spotify: Client ID и вход.")
            : U.Btn(S.Spotify.Busy ? "Жду входа…" : "Войти в Spotify", () => _ = SignInForPlaylists(), "Primary");

        UIElement Note(string text) => Centered(U.V(10,
            Centered(U.Muted(text, 12, wrap: true).Also(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 440; })),
            Login() is { } login ? Centered((FrameworkElement)login) : null)).Also(v => v.VerticalAlignment = VerticalAlignment.Center);

        UIElement body;
        if (lib.Opened is { } open)
        {
            body = lib.SongsLoading ? Note(L.T("Загружаю песни…"))
                : lib.Songs.Count == 0 ? Note(lib.Message ?? L.T("Песен нет."))
                : U.Scroll(Grid2(lib.Songs.Select(s => SongRow(s, open))));
        }
        else if (lib.Loading && lib.Items.Count == 0) body = Note(L.T("Загружаю плейлисты…"));
        else if (lib.Items.Count == 0) body = Note(lib.Message ?? L.T("Плейлистов нет."));
        else body = U.Scroll(Grid2(lib.Items.Select(PlaylistRow)));

        var grid = new Grid { Margin = new Thickness(6, 0, 6, 0) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.Margin = new Thickness(0, 0, 0, 10);
        grid.Children.Add(head);
        Grid.SetRow((FrameworkElement)body, 1);
        grid.Children.Add(body);
        // Сообщение после действия («Добавлено в …») под списком; без списка оно уже стоит посередине.
        if (lib.Message is { } message && (lib.Opened == null ? lib.Items.Count > 0 : lib.Songs.Count > 0))
        {
            var footer = U.H(10, U.Muted(message, 11), Login());
            footer.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(footer, 2);
            grid.Children.Add(footer);
        }
        return grid;
    }

    private static UniformGrid Grid2(IEnumerable<UIElement> rows)
    {
        var grid = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top };
        foreach (var row in rows) grid.Children.Add(((FrameworkElement)row).Margin(0, 0, 6, 6));
        return grid;
    }

    private UIElement PlaylistRow(SpotifyPlaylist p)
    {
        var lib = S.Playlists;
        var green = U.Hex(MediaSourceInfo.Spotify.Tint);
        var current = lib.PlayingId == p.Id;
        var icon = U.Icon(current ? "\uE767" : "\uE768", 11, current ? green : U.Res("Muted")).Also(t => { t.Width = 18; t.TextAlignment = TextAlignment.Center; });
        var name = U.V(1, U.T(p.Name, 12.5, weight: FontWeights.SemiBold), p.Detail is { } detail ? U.Muted(detail, 10.5) : null);
        var play = new Border { Child = U.H(10, icon, name), Padding = new Thickness(10, 4, 0, 4), MinHeight = 40, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        play.Hint(L.F("Включить «{0}»", p.Name), "Плейлист заиграет с начала.");
        play.OnClick(() => _ = PlayFromList(p, null));
        var songs = U.IconBtn("\uE8FD", () => _ = lib.Open(p), "Песни плейлиста", "Flat", 32, L.F("Открыть «{0}» и включить любую песню из него.", p.Name));
        UIElement? toggle = null;
        if (lib.TrackTitle is { } song && lib.CanEdit(p))
        {
            var inside = lib.Contains(p) == true;
            var b = U.IconBtn(inside ? "\uE73E" : "\uE710", () => _ = lib.Toggle(p), inside ? "Убрать песню" : "Добавить песню", "Flat", 32,
                inside ? L.F("«{0}» уже в «{1}». Нажмите, чтобы убрать.", song, p.Name) : L.F("Добавить «{0}» в «{1}».", song, p.Name));
            if (inside) b.Foreground = green;
            b.IsEnabled = !lib.Busy;
            toggle = b;
        }
        var row = U.Row(play, songs, toggle);
        return new Border { Child = row, CornerRadius = new CornerRadius(10), Background = U.Res("Card"), Padding = new Thickness(0, 0, 4, 0) };
    }

    private UIElement SongRow(SpotifySong song, SpotifyPlaylist playlist)
    {
        var current = Model.NowPlaying is { } t && t.Source.Id == MediaSourceInfo.Spotify.Id && string.Equals(t.Title, song.Title, StringComparison.OrdinalIgnoreCase);
        UIElement mark = current
            ? U.Icon("\uE767", 11, U.Hex(MediaSourceInfo.Spotify.Tint)).Also(i => { i.Width = 24; i.TextAlignment = TextAlignment.Center; })
            : U.Muted(song.Index.ToString(), 11).Also(i => { i.Width = 24; i.TextAlignment = TextAlignment.Center; });
        var text = U.V(1, U.T(song.Title, 12.5, weight: FontWeights.SemiBold), song.Artist.Length > 0 ? U.Muted(song.Artist, 10.5) : null);
        var row = new Border
        {
            Child = U.H(10, mark, text), Padding = new Thickness(8, 4, 8, 4), MinHeight = 40, CornerRadius = new CornerRadius(10),
            Background = U.Res("Card"), Cursor = Cursors.Hand,
        };
        row.Hint(L.F("Включить «{0}»", song.Title), "Дальше пойдут следующие песни плейлиста.");
        row.OnClick(() => _ = PlayFromList(playlist, song));
        return row;
    }

    /// <summary>Режим снимков: открыть или закрыть экран «Где играет».</summary>
    internal void SnapshotDevices(bool on) => _showDevices = on;

    private void OpenDevices()
    {
        _showDevices = true;
        Refresh();
        if (S.Spotify.SignedIn && !S.Snapshot) _ = S.Spotify.LoadDevices();
    }

    /// <summary>Устройства Spotify, как DevicesScreen на Mac: где играть, песня продолжится с того же места.</summary>
    private UIElement DevicesScreen()
    {
        var c = S.Spotify;
        var reload = U.Btn("Обновить", () => _ = c.LoadDevices(), "Flat", "Телефон появится, если на нём открыт Spotify с тем же аккаунтом.");
        reload.IsEnabled = c.SignedIn && !c.Busy;
        var close = U.IconBtn("\uE711", () =>
        {
            _showDevices = false;
            Refresh();
        }, "Назад к плееру", null, 28, null, "Esc");
        var rows = new List<UIElement?> { U.Row(U.T("Играть на устройстве", 15, weight: FontWeights.SemiBold), reload, close) };
        if (c.SignedIn)
        {
            var list = new StackPanel();
            foreach (var device in c.Devices) list.Children.Add(DeviceRow(device).Margin(0, 0, 0, 4));
            rows.Add(U.Scroll(list).Also(v => v.MaxHeight = 150));
            rows.Add(U.H(8, U.Switch(c.AutoHandoff, c.SetAutoHandoff, "Переносить песню на телефон"),
                U.T("Переносить песню на телефон, когда компьютер засыпает или выключается", 12)));
        }
        else if (c.ClientId == null)
        {
            // Тот же Client ID, что у поиска Spotify в Visor на Mac: если приложение уже есть, его и вставить.
            rows.Add(U.V(4,
                U.T("Чтобы переносить песню на телефон, подключите Spotify один раз:", 12, weight: FontWeights.SemiBold),
                U.Muted("1. Откройте developer.spotify.com/dashboard и войдите в свой аккаунт Spotify.", 11, wrap: true),
                U.Muted("2. Create app: любое название, а в Redirect URI впишите http://127.0.0.1:8888/callback. Если приложение уже есть (например, для Visor на Mac), откройте его.", 11, wrap: true),
                U.Muted("3. Settings: скопируйте Client ID и вставьте ниже. Client Secret не нужен.", 11, wrap: true)));
            rows.Add(U.Btn("Открыть developer.spotify.com", () => U.Open("https://developer.spotify.com/dashboard"), "Flat").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
            _spotifyId.Width = 340;
            _spotifyId.MinHeight = _spotifyId.Height = 30;
            _spotifyId.Padding = new Thickness(10, 0, 10, 0);
            rows.Add(U.H(8, U.Reuse(_spotifyId), U.Btn("Сохранить", () =>
            {
                if (c.SetClientId(_spotifyId.Text)) _spotifyId.Text = "";
            }, "Primary")));
        }
        else
        {
            rows.Add(Centered(U.Muted("Чтобы переносить песню на телефон, войдите в Spotify (нужен Premium). Пароль Visor не видит: вход идёт на сайте Spotify.", 12, wrap: true)
                .Also(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 440; })));
            var signIn = U.Btn(c.Busy ? "Жду входа…" : "Войти в Spotify", () => _ = c.SignIn(U.Open), "Primary");
            signIn.IsEnabled = !c.Busy;
            var other = U.Btn("Другой Client ID", c.ForgetClientId, "Flat", "Вставить Client ID другого приложения Spotify.");
            rows.Add(Centered(U.H(6, signIn, other)));
        }
        if (c.Message is { } message)
            rows.Add(Centered(U.T(message, 11.5, U.Res("Waiting"), wrap: true).Also(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 460; })));
        rows.Add(Centered(U.Muted("Телефон появляется в списке, когда на нём открыт Spotify с этим же аккаунтом. Для Apple Music и Яндекс Музыки такого переноса нет: они не дают управлять собой снаружи.", 11, wrap: true)
            .Also(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 460; })));
        return U.V(10, rows.ToArray()).Margin(6, 0, 6, 0);
    }

    private static T Centered<T>(T element) where T : FrameworkElement
    {
        element.HorizontalAlignment = HorizontalAlignment.Center;
        return element;
    }

    private static Border DeviceRow(SpotifyDevice device)
    {
        var green = U.Hex(MediaSourceInfo.Spotify.Tint);
        var glyph = device.Type.ToLowerInvariant() switch
        {
            "smartphone" => "\uE8EA",
            "computer" => "\uE7F8",
            "tablet" => "\uE70A",
            "tv" or "castvideo" => "\uE7F4",
            _ => "\uE7F5",
        };
        var icon = U.Icon(glyph, 16).Also(t => { t.Width = 26; t.TextAlignment = TextAlignment.Center; });
        var kind = U.T(device.IsActive ? "Сейчас играет здесь" : device.IsPhone ? "Телефон" : device.Type, 11, device.IsActive ? green : U.Res("Muted"));
        var left = U.H(10, icon, U.V(1, U.T(device.Name, 12.5, weight: FontWeights.SemiBold), kind));
        var row = new Border
        {
            Child = U.Row(left, device.IsActive ? U.Icon("\uE767", 13, green) : null),
            Padding = new Thickness(10, 0, 10, 0), Height = 44, CornerRadius = new CornerRadius(10), Background = U.Res("Card"), Cursor = Cursors.Hand,
        };
        U.AutomationName(row, device.Name);
        row.Hint(device.Name, device.IsActive ? null : "Песня продолжится здесь с того же места.");
        row.OnClick(() => _ = S.Spotify.Transfer(device));
        return row;
    }

    // Обложка крупно

    private UIElement CoverScreen(TrackInfo track)
    {
        var titles = U.V(2, U.T(track.Title, 22, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            track.Artist.Length > 0 ? U.T(track.Artist, 14.5, U.Res("Muted")).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center) : null);
        var cover = CoverArt(S.Media.Cover, 190).Tip("Вернуться к обычному виду").OnClick(() =>
        {
            _showCover = false;
            Refresh();
        });
        var stack = U.V(12, titles, cover.Also(c => c.HorizontalAlignment = HorizontalAlignment.Center), Controls(track));
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        var grid = new Grid();
        grid.Children.Add(stack);
        grid.Children.Add(Close(() => _showCover = false));
        return grid;
    }

    /// <summary>Подстройка текста под песню, если строки спешат или отстают: только для этой песни, шагом 0,25 с.
    /// Пока поправки нет, видны одни стрелки; с поправкой между ними число, нажатие на него сбрасывает её.</summary>
    private UIElement Nudge(TrackInfo track)
    {
        var offset = S.LyricsSync.Offset(track.Key);
        void Change(Action action) { action(); _active = -1; Refresh(); }
        var earlier = U.IconBtn("\uE76B", () => Change(() => S.LyricsSync.Nudge(track.Key, -LyricsSync.Step)), "Текст отстаёт", "Flat", 28,
            "Показывать строки раньше. Только для этой песни.");
        var later = U.IconBtn("\uE76C", () => Change(() => S.LyricsSync.Nudge(track.Key, LyricsSync.Step)), "Текст спешит", "Flat", 28,
            "Показывать строки позже. Только для этой песни.");
        if (offset == 0) return U.H(0, earlier, later);
        var reset = U.Btn(LyricsSync.Label(offset), () => Change(() => S.LyricsSync.Reset(track.Key)), "Flat", "Сбросить сдвиг текста");
        reset.Height = 28;
        return U.H(0, earlier, reset, later);
    }

    private Button Close(Action closed)
    {
        var b = Round("", 28, () =>
        {
            closed();
            Refresh();
        }, "Закрыть (Esc)");
        b.HorizontalAlignment = HorizontalAlignment.Right;
        b.VerticalAlignment = VerticalAlignment.Top;
        return b;
    }

    // Текст песни на всю вкладку

    private UIElement LyricsScreen(TrackInfo track)
    {
        LoadLyrics(track);
        var head = U.Row(U.H(10, CoverArt(S.Media.Cover, 40),
                U.V(1, U.T(track.Title, 14, weight: FontWeights.SemiBold), U.Muted(track.Artist, 11.5))),
            _lyrics is { Count: > 0 } synced && synced[0].Time >= 0 ? Nudge(track) : null,
            Close(() => _showLyrics = false));
        UIElement body;
        if (_lyricsLoading || _lyrics == null && !_lyricsFailed) body = Note("Ищу текст…");
        else if (_lyricsFailed) body = Note("Не получилось загрузить текст. Проверьте интернет.");
        else if (_lyrics is not { Count: > 0 }) body = Note("Текста этой песни нет в каталоге.");
        else
        {
            BuildLyrics(_lyrics, track);
            body = U.Reuse(_lyricsScroll);
            HighlightLyrics(track, force: true);
        }
        return U.TopFill(head, body, 8);
    }

    private static TextBlock Note(string text) => U.Muted(text, 12.5).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Top; });

    private void LoadLyrics(TrackInfo track)
    {
        if (track.Key == _lyricsKey) return;
        _lyricsKey = track.Key;
        _lyrics = null;
        _lyricsFailed = false;
        _lyricsLoading = true;
        _active = -1;
        var key = track.Key;
        _ = Lyrics.Fetch(S.Http, track.Title, track.Artist, track.Album, track.Duration).ContinueWith(t =>
        {
            if (_lyricsKey != key) return;
            _lyricsLoading = false;
            if (t.IsCompletedSuccessfully) _lyrics = t.Result ?? [];
            else _lyricsFailed = true;
            _lyricsPanel.Tag = null;
            Refresh();
        }, Visor.Core.Ui.Scheduler());
    }

    private void BuildLyrics(List<LyricLine> lines, TrackInfo track)
    {
        var synced = lines.Count > 0 && lines[0].Time >= 0;
        // Программа не сообщает позицию, а песню Visor застал уже идущей: строки не подсвечены, пока не нажмут на звучащую.
        var unknown = synced && track.Position == null;
        if (ReferenceEquals(_lyricsPanel.Tag, lines) && _lyricsUnknown == unknown) return;
        _lyricsPanel.Tag = lines;
        _lyricsUnknown = unknown;
        _lyricsHead = 0;
        _lyricsPanel.Children.Clear();
        _lyricsPanel.Margin = new Thickness(0, 40, 0, 40);
        if (unknown)
        {
            _lyricsHead = 1;
            _lyricsPanel.Children.Add(U.Muted(L.F("{0} не сообщает, где сейчас песня. Нажмите на строку, которая звучит, и текст пойдёт за песней. Следующая песня пойдёт сама.", L.Exact(track.Source.Name)), 10.5, wrap: true)
                .Also(t => { t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 0, 0, 6); }));
        }
        if (!synced)
            _lyricsPanel.Children.Add(U.Muted("У этой песни в каталоге нет разметки по времени: текст показан целиком, строки не подсвечиваются и не перематывают.", 10.5, wrap: true)
                .Also(t => { t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 0, 0, 6); }));
        foreach (var line in lines)
        {
            var t = U.T(line.Text.Length == 0 ? (synced ? "♪" : " ") : line.Text, 24, synced ? U.Hex("#B3A3A3A3") : U.Res("Text"), wrap: true);
            t.TextAlignment = TextAlignment.Center;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 0, 0, 7);
            if (synced)
            {
                var at = line.Time;
                // Программа перематывает песню к строке; если позицию считает Visor, текст идёт от этой строки.
                t.OnClick(() => { if (Model.NowPlaying is { CanSeek: true }) _ = S.Media.Seek(at); else S.Media.Anchor(at); });
            }
            _lyricsPanel.Children.Add(t);
        }
    }

    /// <summary>Звучащая строка подсвечена и держится по центру.</summary>
    private void HighlightLyrics(TrackInfo track, bool force = false)
    {
        if (_lyrics is not { Count: > 0 } lines || lines[0].Time < 0) return;
        var active = track.Position == null ? null : Lyrics.ActiveIndex(lines, S.LyricsSync.Position(track.Key, track.PositionAt(DateTimeOffset.UtcNow)));
        if (active == _active && !force) return;
        _active = active;
        // Перед строками может стоять пояснение (_lyricsHead): строки идут после него.
        for (var i = 0; i + _lyricsHead < _lyricsPanel.Children.Count && i < lines.Count; i++)
        {
            if (_lyricsPanel.Children[i + _lyricsHead] is not TextBlock t) continue;
            t.FontWeight = i == active ? FontWeights.SemiBold : FontWeights.Normal;
            t.Foreground = i == active ? U.Res("Text") : U.Hex("#B3A3A3A3");
        }
        if (active is { } found && found + _lyricsHead < _lyricsPanel.Children.Count)
            _lyricsScroll.Dispatcher.BeginInvoke(() =>
            {
                var index = found + _lyricsHead;
                if (index < _lyricsPanel.Children.Count && _lyricsPanel.Children[index] is FrameworkElement line && line.IsVisible)
                {
                    var y = line.TranslatePoint(new Point(0, 0), _lyricsPanel).Y + _lyricsPanel.Margin.Top;
                    _lyricsScroll.ScrollToVerticalOffset(Math.Max(0, y - _lyricsScroll.ViewportHeight / 2 + line.ActualHeight / 2));
                }
            }, DispatcherPriority.Loaded);
    }

    // Поиск

    private MusicApp ActiveApp => MusicApp.ForSource(Model.NowPlaying?.Source.Id ?? "") ?? MusicApp.All.First(a => a.Id == (Model.PreferredApp ?? "spotify"));

    private async Task RunSearch(string text)
    {
        _searchCts?.Cancel();
        var query = text.Trim();
        _selected = null;
        if (query.Length < 2)
        {
            _hits = [];
            _searching = false;
            _dropdown.IsOpen = false;
            return;
        }
        var cts = _searchCts = new CancellationTokenSource();
        _searching = true;
        _hits = S.History.Search(query);
        ShowDropdown(query);
        try
        {
            await Task.Delay(350, cts.Token);
            var found = ITunesSearch.Parse(await S.Http.GetStringAsync(ITunesSearch.Url(query), cts.Token));
            if (cts.IsCancellationRequested) return;
            _hits = S.History.Search(query).Concat(found).ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException) { if (cts.IsCancellationRequested) return; }
        _searching = false;
        ShowDropdown(query);
    }

    private void Move(int delta)
    {
        if (_hits.Count == 0) return;
        _selected = _selected is { } s ? Math.Clamp(s + delta, 0, _hits.Count - 1) : (delta > 0 ? 0 : _hits.Count - 1);
        ShowDropdown(_search.Text.Trim());
    }

    private void PlaySelected()
    {
        if (_hits.Count == 0) return;
        Play(_hits[_selected ?? 0]);
    }

    /// <summary>Песню из поиска открывает сервис, который играет сейчас: Spotify ищет в приложении, Apple Music по ссылке, остальные на сайте.</summary>
    private void Play(SearchHit hit)
    {
        var app = hit.SourceId != null ? MusicApp.ForSource(hit.SourceId) ?? ActiveApp : ActiveApp;
        if (app.Id == "music" && hit.PageUrl != null) U.Open(hit.PageUrl);
        else MusicLauncher.Search(app, $"{hit.Title} {hit.Artist}".Trim());
        _search.Text = "";
        _dropdown.IsOpen = false;
    }

    private void ShowDropdown(string query)
    {
        var list = new StackPanel { Margin = new Thickness(6) };
        for (var i = 0; i < _hits.Count; i++)
        {
            var hit = _hits[i];
            var badge = hit.Origin switch { "history" => "слушали", "apple" => "iTunes", _ => "" };
            UIElement thumb = hit.CoverUrl != null
                ? new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(hit.CoverUrl)), Stretch = Stretch.UniformToFill } }
                : new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(5), Background = U.Res("Card"), Child = U.Icon("", 12, U.Res("Muted")).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center) };
            var row = new Border
            {
                Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand,
                Background = i == _selected ? U.Res("Selected") : Brushes.Transparent,
                Child = U.Row(U.H(10, thumb, U.V(1, U.T(hit.Title, 12.5, weight: FontWeights.SemiBold), U.Muted(string.Join(" · ", new[] { hit.Artist, hit.Album }.Where(x => x.Length > 0)), 11))), U.Muted(badge, 10)),
            };
            var h = hit;
            row.MouseEnter += (_, _) => { if (row.Background == Brushes.Transparent) row.Background = U.Res("Hover"); };
            row.MouseLeave += (_, _) => { if (row.Background == U.Res("Hover")) row.Background = Brushes.Transparent; };
            list.Children.Add(row.OnClick(() => Play(h)));
        }
        var app = ActiveApp;
        if (_hits.Count == 0)
            list.Children.Add(U.Muted(_searching ? L.T($"Ищу «{query}»…") : "Ничего не нашлось.", 12).Margin(8, 6, 8, 6));
        else list.Children.Add(U.Muted("↑ ↓ выбрать   ·   Enter играть   ·   Esc закрыть", 10).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 6, 0, 0); }));
        list.Children.Add(LinkButton(L.T($"Искать в «{app.Name}»"), () =>
        {
            MusicLauncher.Search(app, query);
            _search.Text = "";
            _dropdown.IsOpen = false;
        }).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.FontSize = 11; }));
        _dropdown.Child = new Border
        {
            Width = 380, MaxHeight = 250, CornerRadius = new CornerRadius(12), Background = U.Hex("#FF1C1C1C"),
            BorderBrush = U.Res("CardBorder"), BorderThickness = new Thickness(1), Child = U.Scroll(list),
        };
        _dropdown.IsOpen = _search.IsKeyboardFocused || _dropdown.IsOpen;
    }

    // Телесуфлёр

    private UIElement Teleprompter()
    {
        var t = S.Teleprompter;
        _prompterText.FontSize = 13;
        var editor = U.Reuse(_prompterText);
        editor.VerticalAlignment = VerticalAlignment.Stretch;
        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition());
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var hint = U.Muted("Диктовка: Win+H, текст появится в поле.", 11).Margin(2, 8, 0, 0);
        Grid.SetRow(hint, 1);
        leftGrid.Children.Add(editor);
        leftGrid.Children.Add(hint);

        _prompterView.FontSize = t.FontSize;
        var frame = new Border
        {
            Height = 150, CornerRadius = new CornerRadius(14), Background = U.Res("Card"), BorderBrush = U.Res("CardBorder"), BorderThickness = new Thickness(1),
            ClipToBounds = true,
        };
        var stage = new Grid();
        stage.Children.Add(U.Reuse(_viewport));
        // Полоска у левого края стоит там, где текст начинает появляться: эту строку и читают.
        stage.Children.Add(new Border { Width = 3, Height = 26, Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 150 * 0.3, 0, 0) });
        frame.Child = stage;
        PlacePrompter();

        Slider Slide(double min, double max, double value, Action<double> set)
        {
            var sl = new Slider { Minimum = min, Maximum = max, Value = value };
            sl.ValueChanged += (_, e) => set(e.NewValue);
            return sl;
        }
        Grid SliderRow(string title, Slider slider, Func<string> value)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            var label = U.Muted(title, 11.5);
            var number = U.Muted(value(), 11.5);
            slider.ValueChanged += (_, _) => number.Text = value();
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(number, 2);
            number.TextAlignment = TextAlignment.Right;
            g.Children.Add(label);
            g.Children.Add(slider);
            g.Children.Add(number);
            return g;
        }
        var speed = Slide(10, 150, t.Speed, t.SetSpeed);
        var size = Slide(16, 60, t.FontSize, v =>
        {
            t.SetFontSize(v);
            _prompterView.FontSize = t.FontSize;
        });
        var buttons = U.H(10,
            Round(t.IsRunning ? "" : "", 38, () => { t.Toggle(); Refresh(); }, t.IsRunning ? "Остановить прокрутку (пробел)" : "Запустить прокрутку (пробел)", true),
            Round("", 30, () => { t.Rewind(); PlacePrompter(); }, "В начало текста (R)"),
            U.H(6, U.Switch(t.Mirrored, v => { t.SetMirrored(v); PlacePrompter(); }, "Зеркало"), U.Muted("Зеркало", 12)));
        var right = U.V(8, frame, buttons, SliderRow("Скорость", speed, () => ((int)t.Speed).ToString()), SliderRow("Размер", size, () => ((int)t.FontSize).ToString()));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 2);
        grid.Children.Add(leftGrid);
        grid.Children.Add(right);
        return grid;
    }

    private void PlacePrompter()
    {
        var t = S.Teleprompter;
        var width = Math.Max(50, _viewport.ActualWidth - 24);
        _prompterView.Width = width;
        Canvas.SetLeft(_prompterView, 12);
        Canvas.SetTop(_prompterView, 150 * 0.3 - t.Offset);
        _prompterView.RenderTransformOrigin = new Point(0.5, 0.5);
        _prompterView.RenderTransform = new ScaleTransform(t.Mirrored ? -1 : 1, 1);
    }

    // Заметки

    private UIElement Notes()
    {
        var store = S.Notes;
        var current = store.Find(_note) ?? store.Ordered.FirstOrDefault();
        var list = new StackPanel();
        foreach (var note in store.Ordered)
        {
            var isCurrent = note.Id == current?.Id;
            var row = new Border
            {
                Height = 30, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand,
                Background = isCurrent ? U.Res("Selected") : Brushes.Transparent,
                Child = U.H(6, note.Pinned ? U.Icon("", 10) : null, U.T(note.Title, 12.5)),
            };
            var n = note;
            list.Children.Add(row.OnClick(() =>
            {
                _note = n.Id;
                _confirmDelete = false;
                Refresh();
            }));
        }
        var add = U.Btn("Новая заметка", () =>
        {
            _note = store.Add().Id;
            _confirmDelete = false;
            Refresh();
            _noteEditor.Focus();
        }, "Primary");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        var left = U.TopFill(add, U.Scroll(list), 6);
        UIElement right;
        if (current == null)
            right = U.Card(U.V(9, U.Title("Заметки"), U.Muted("Заметок пока нет. Нажмите «Новая заметка».", 12.5)), 12);
        else
        {
            if (_note != current.Id || _noteEditor.Text != current.Body)
            {
                _note = current.Id;
                _noteEditor.Text = current.Body;
            }
            _noteEditor.FontSize = 13.5;
            var buttons = U.H(8,
                U.Btn(current.Pinned ? "Открепить" : "Закрепить", () => store.TogglePin(current.Id), tip: "Закреплённая заметка стоит первой в списке."),
                U.Btn(_confirmDelete ? "Точно удалить?" : "Удалить", () =>
                {
                    if (_confirmDelete)
                    {
                        _confirmDelete = false;
                        _note = null;
                        store.Delete(current.Id);
                    }
                    else _confirmDelete = true;
                    Refresh();
                }, _confirmDelete ? "Danger" : null),
                U.Muted("Диктовка: Win+H", 11));
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            buttons.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(buttons, 1);
            g.Children.Add(U.Reuse(_noteEditor));
            g.Children.Add(buttons);
            right = g;
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn((UIElement)right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
}
