using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Core;

namespace Visor.App;

public enum MediaSub { Player, Teleprompter, Notes }

/// <summary>Вкладка «Медиа»: плеер любой программы через системные медиа-сессии Windows, текст песни, телесуфлёр и заметки.</summary>
internal sealed class MediaPage : Page
{
    private MediaSub _sub = Enum.TryParse<MediaSub>(S.Defaults.String("media.sub"), out var s) ? s : MediaSub.Player;
    private readonly TextBox _notes = U.Field("Заметки сохраняются сами", multiline: true);
    private readonly TextBox _script = U.Field("Текст для телесуфлёра", multiline: true);
    private readonly ScrollViewer _prompter = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly TextBlock _prompterText = new() { FontSize = 26, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, LineHeight = 38 };
    private readonly System.Windows.Threading.DispatcherTimer _scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private List<LyricLine>? _lyrics;
    private string _lyricsKey = "";
    private bool _lyricsLoading;
    private bool _showLyrics = S.Defaults.Bool("media.lyrics") ?? true;
    private bool _prompting;
    private double _speed = S.Defaults.Double("prompter.speed") ?? 1.0;
    private bool _wired;

    private static string NotesPath => Path.Combine(VisorPaths.SupportDir, "notes.txt");
    private static string ScriptPath => Path.Combine(VisorPaths.SupportDir, "teleprompter.txt");

    public override void Shown()
    {
        if (!_wired)
        {
            _wired = true;
            _notes.Text = File.Exists(NotesPath) ? File.ReadAllText(NotesPath) : "";
            _script.Text = File.Exists(ScriptPath) ? File.ReadAllText(ScriptPath) : "";
            _notes.TextChanged += (_, _) => Files.WriteAtomic(NotesPath, _notes.Text);
            _script.TextChanged += (_, _) => Files.WriteAtomic(ScriptPath, _script.Text);
            _prompter.Content = _prompterText;
            _scrollTimer.Tick += (_, _) => _prompter.ScrollToVerticalOffset(_prompter.VerticalOffset + _speed);
        }
        Refresh();
    }

    public override void Tick()
    {
        if (_sub == MediaSub.Player) Refresh();
    }

    public override bool Key(Key key)
    {
        if (_sub == MediaSub.Player && key == System.Windows.Input.Key.Space)
        {
            _ = S.Media.TogglePlay();
            return true;
        }
        if (_sub == MediaSub.Teleprompter && _prompting && key == System.Windows.Input.Key.Space)
        {
            if (_scrollTimer.IsEnabled) _scrollTimer.Stop(); else _scrollTimer.Start();
            return true;
        }
        return false;
    }

    private void Switch(MediaSub sub)
    {
        _sub = sub;
        S.Defaults.Set("media.sub", sub.ToString());
        _scrollTimer.Stop();
        _prompting = false;
        Refresh();
    }

    public override void Refresh()
    {
        var subs = U.Segments(Enum.GetValues<MediaSub>(), _sub, m => m switch
        {
            MediaSub.Player => "Плеер",
            MediaSub.Teleprompter => "Телесуфлёр",
            _ => "Заметки",
        }, Switch);
        UIElement body = _sub switch
        {
            MediaSub.Player => Player(),
            MediaSub.Teleprompter => Teleprompter(),
            _ => U.Reuse(_notes),
        };
        Host.Content = U.TopFill(subs, body, 12);
    }

    // Плеер

    private UIElement Player()
    {
        var m = S.Media;
        if (m.Title == null)
            return U.Empty("Ничего не играет",
                "Включите музыку в Spotify, браузере, «Медиаплеере» или любой программе, которая показывает песню в регуляторе громкости Windows: она появится здесь.");
        var cover = new Border
        {
            Width = 150, Height = 150, CornerRadius = new CornerRadius(14), ClipToBounds = true, Background = U.Res("Card"),
            Child = m.Cover != null ? new Image { Source = m.Cover, Stretch = Stretch.UniformToFill } : U.Icon("", 40, U.Res("Muted")).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center),
        };
        var position = m.LivePosition;
        var slider = new Slider { Minimum = 0, Maximum = Math.Max(1, m.Duration), Value = Math.Min(position, Math.Max(1, m.Duration)), IsEnabled = m.Duration > 0 };
        slider.PreviewMouseLeftButtonUp += (_, _) => _ = m.Seek(slider.Value);
        U.AutomationName(slider, "Перемотка");
        var controls = U.H(6,
            U.IconBtn("", () => _ = m.Previous(), "Предыдущая", null, 36),
            U.IconBtn(m.Playing ? "" : "", () => _ = m.TogglePlay(), m.Playing ? "Пауза (пробел)" : "Играть (пробел)", "Primary", 40),
            U.IconBtn("", () => _ = m.Next(), "Следующая", null, 36),
            U.Btn(_showLyrics ? "Скрыть текст" : "Текст песни", () =>
            {
                _showLyrics = !_showLyrics;
                S.Defaults.Set("media.lyrics", _showLyrics);
                Refresh();
            }, "Flat"));
        var info = U.V(6,
            U.T(m.Title, 18, weight: FontWeights.SemiBold),
            U.Muted(string.Join(" · ", new[] { m.Artist, m.Album }.Where(x => x.Length > 0)), 12.5),
            U.Muted(Source(m.Source), 11),
            slider.Margin(0, 8, 0, 0),
            U.Row(U.Muted(Time(position), 11), U.Muted(m.Duration > 0 ? Time(m.Duration) : "", 11)),
            controls);
        var left = U.H(16, cover, info.Width(270));
        if (!_showLyrics) return left;
        LoadLyrics(m);
        return U.Columns(left, LyricsView(position), 270, 14);
    }

    private static string Time(double seconds) => TimeFormat.Clock(Math.Floor(seconds));

    private static string Source(string id)
    {
        var lower = id.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("zunemusic") || lower.Contains("media")) return "Медиаплеер";
        if (lower.Contains("yandex")) return "Яндекс";
        return id.Split('!', '\\').Last().Replace(".exe", "");
    }

    private void LoadLyrics(MediaSession m)
    {
        var key = m.Title + "|" + m.Artist;
        if (key == _lyricsKey || _lyricsLoading) return;
        _lyricsKey = key;
        _lyrics = null;
        _lyricsLoading = true;
        var duration = m.Duration > 0 ? m.Duration : (double?)null;
        _ = Lyrics.Fetch(S.Http, m.Title!, m.Artist, m.Album, duration).ContinueWith(t =>
        {
            _lyricsLoading = false;
            if (_lyricsKey == key) _lyrics = t.IsCompletedSuccessfully ? t.Result : null;
            Refresh();
        }, Visor.Core.Ui.Scheduler());
    }

    private UIElement LyricsView(double position)
    {
        if (_lyricsLoading) return U.Muted("Ищу текст…", 12);
        if (_lyrics is not { Count: > 0 } lines) return U.Muted("Текста этой песни нет на lrclib.net.", 12, wrap: true);
        var active = Lyrics.ActiveIndex(lines, position);
        var panel = new StackPanel();
        var start = Math.Max(0, (active ?? 0) - 2);
        for (var i = start; i < Math.Min(lines.Count, start + 9); i++)
        {
            var line = U.T(lines[i].Text.Length == 0 ? "♪" : lines[i].Text, i == active ? 15 : 13, i == active ? Brushes.White : U.Res("Muted"),
                i == active ? FontWeights.SemiBold : FontWeights.Normal, wrap: true);
            line.Margin = new Thickness(0, 0, 0, 6);
            if (lines[i].Time >= 0)
            {
                var at = lines[i].Time;
                line.OnClick(() => _ = S.Media.Seek(at));
            }
            panel.Children.Add(line);
        }
        return active == null && lines[0].Time >= 0 ? U.Scroll(panel) : panel;
    }

    // Телесуфлёр

    private UIElement Teleprompter()
    {
        if (_prompting)
        {
            _prompterText.Text = _script.Text;
            var bar = U.Row(U.Muted("Пробел — пауза", 11), U.Muted("Скорость", 11),
                new Slider { Minimum = 0.3, Maximum = 4, Value = _speed, Width = 120 }.Also(sl => sl.ValueChanged += (_, e) =>
                {
                    _speed = e.NewValue;
                    S.Defaults.Set("prompter.speed", _speed);
                }),
                U.Btn("Сначала", () => _prompter.ScrollToTop()),
                U.Btn("Стоп", () =>
                {
                    _scrollTimer.Stop();
                    _prompting = false;
                    Refresh();
                }, "Primary"));
            return U.TopFill(bar, U.Reuse(_prompter), 8);
        }
        return U.TopFill(U.Row(U.Muted("Текст бежит снизу вверх с постоянной скоростью: удобно читать с камеры.", 12),
            U.Btn("Запустить", () =>
            {
                if (_script.Text.Trim().Length == 0) return;
                _prompting = true;
                Refresh();
                _prompter.ScrollToTop();
                _scrollTimer.Start();
            }, "Primary")), U.Reuse(_script), 8);
    }
}
