using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Самопроверка без экрана: Visor.exe --snapshot &lt;папка&gt; рисует плашку, каждую вкладку, страницу «+», разделы настроек,
/// подсказку и вопросы об обновлении и автозапуске в PNG (RenderTargetBitmap), окно при этом не показывается.
/// Данные берутся из пустой временной папки: настоящие настройки не читаются и не меняются, сети и таймеров нет.
/// Что не удалось нарисовать, записывается в errors.txt, и процесс завершается с кодом 1.</summary>
internal static class Snapshot
{
    private const double Margin = 24;
    private static readonly List<string> Errors = [];
    private static readonly List<string> Done = [];

    /// <param name="english">--lang en: тот же набор экранов на английском.</param>
    public static int Run(string folder, bool english = false)
    {
        string? data = null;
        try
        {
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
            data = Path.Combine(Path.GetTempPath(), "visor-snapshot-" + Environment.ProcessId);
            Directory.CreateDirectory(data);
            VisorPaths.UseDirectory(data);
            // «Хуки установлены» и прочее не должно зависеть от того, что стоит на этой машине.
            AgentTargets.HomeOverride = data;
            L.Use(!english);
            if (english && L.Count < 100) Errors.Add($"Английский словарь: всего {L.Count} строк");
            S.Start(live: false);
            var window = new IslandWindow(snapshot: true);

            Shot(window, folder, "00-onboarding", () => window.SnapshotOnboarding(true));
            window.SnapshotOnboarding(false);
            Shot(window, folder, "01-pill", window.SnapshotClosed);
            Shot(window, folder, "02-pill-message", () =>
            {
                S.FlashPill(FocusRules.ReminderText("YouTube"), "", 60, AgentState.Waiting.Color(), IslandTab.Time);
                window.SnapshotClosed();
            });
            S.FlashPill("", "", 0);
            var number = 10;
            foreach (var tab in IslandTabs.All)
            {
                var t = tab;
                Shot(window, folder, $"{number++}-tab-{tab.Key()}", () => window.SnapshotOpen(t));
            }
            TimerShots(window, folder);
            AgentShots(window, folder);
            Shot(window, folder, "20-hint", () => window.SnapshotOpen(IslandTab.Agents), window.SnapshotHint);
            var sample = "[02:20.00]Yeah, I been on my way\n[02:26.00]Tell me what did I miss\n[02:31.50]All of the things that I said\n[02:36.00]I would never forget";
            FullscreenShot(folder, "19-media-fullscreen",
                new TrackInfo(MediaSourceInfo.Spotify, "What Did I Miss?", "Drake", "ICEMAN", 194.3, 151, DateTimeOffset.UtcNow, true), sample);
            // Длинная строка уменьшается и встаёт в две строки, а не обрезается многоточием. Позицию считает Visor: полоса есть.
            FullscreenShot(folder, "19b-media-fullscreen-long",
                new TrackInfo(MediaSourceInfo.Yandex, "Длинные строки", "Образец", "", 200, 151, DateTimeOffset.UtcNow, true, Estimated: true),
                "[02:20.00]Короткая строка перед длинной\n[02:26.00]Это очень длинная строка песни, которая раньше обрезалась многоточием, а теперь помещается целиком\n[02:31.50]И следующая за ней тоже совсем не короткая строка, чтобы проверить соседние\n[02:36.00]Конец");
            // Караоке: часть слов строки уже спета (жирные и белые), остальные обычные.
            FullscreenShot(folder, "19d-media-karaoke",
                new TrackInfo(MediaSourceInfo.Spotify, "Последняя электричка", "Образец", "", 200, 151, DateTimeOffset.UtcNow, true),
                "[02:20.00]Город засыпает за окном вагона\n[02:29.80]Фонари плывут, как рыбы в темноте\n[02:36.00]Дыши со мной, дыши\n[02:40.00]");
            // Программа не сообщает позицию, а песню Visor застал уже идущей: текст целиком, нажатие на строку запускает его.
            FullscreenShot(folder, "19c-media-fullscreen-unknown",
                new TrackInfo(MediaSourceInfo.Yandex, "Песня без позиции", "Образец", "", null, null, DateTimeOffset.UtcNow, true, Estimated: true), sample);
            // Плеер с играющей песней: круглые кнопки и обложка. Без песни этот вид в снимки не попадал, и падение
            // при первом показе плеера (шаблон круглой кнопки) нашлось только у пользователя.
            Shot(window, folder, "18-tab-media-playing", () =>
            {
                S.Media.Model.Update([new TrackInfo(MediaSourceInfo.Spotify, "What Did I Miss?", "Drake", "ICEMAN", 194.3, 151, DateTimeOffset.UtcNow, true)],
                    MediaSourceInfo.Spotify.Id, DateTimeOffset.UtcNow);
                window.SnapshotOpen(IslandTab.Media);
            });
            // Apple Music чёрно-белый: белая кнопка с чёрным значком, белая полоса, белая плашка с чёрной нотой.
            Shot(window, folder, "18h-media-apple", () =>
            {
                S.Media.Model.Update([new TrackInfo(MediaSourceInfo.AppleMusic, "Midnight City", "M83", "Hurry Up, We're Dreaming", 243, 40, DateTimeOffset.UtcNow, false)],
                    MediaSourceInfo.AppleMusic.Id, DateTimeOffset.UtcNow);
                window.SnapshotOpen(IslandTab.Media);
            });
            // Приложение Яндекс Музыки не сообщает Windows позицию: её считает Visor, длина берётся из каталога, полосу тянуть нельзя.
            Shot(window, folder, "18b-tab-media-own-clock", () =>
            {
                var silent = new TrackInfo(MediaSourceInfo.Yandex, "Песня без таймлайна", "Образец", "Альбом", null, null, DateTimeOffset.UtcNow, true);
                S.Media.Model.SetDuration(silent.Key, 200);
                S.Media.Model.Update([silent], MediaSourceInfo.Yandex.Id, DateTimeOffset.UtcNow);
                S.Media.Model.Anchor(72, DateTimeOffset.UtcNow);
                window.SnapshotOpen(IslandTab.Media);
            });
            // Программа Spotify закрыта (песня из истории): одна большая «Играть» и кнопки Spotify. В 0.1.27 её здесь не было,
            // а у Яндекс Музыки рядом с паузой стояла вторая большая «Играть».
            Shot(window, folder, "18g-media-spotify-closed", () =>
            {
                S.Media.Model.Update([new TrackInfo(MediaSourceInfo.Spotify, "What Did I Miss?", "Drake", "ICEMAN", 194.3, null, DateTimeOffset.UtcNow, false, Live: false)],
                    MediaSourceInfo.Spotify.Id, DateTimeOffset.UtcNow);
                window.SnapshotOpen(IslandTab.Media);
            });
            // «Где играет»: без Client ID — как подключить Spotify; после входа — устройства, телефон первым.
            var spotify = new TrackInfo(MediaSourceInfo.Spotify, "What Did I Miss?", "Drake", "ICEMAN", 194.3, 151, DateTimeOffset.UtcNow, true);
            Shot(window, folder, "18c-media-devices-setup", () =>
            {
                S.Media.Model.Update([spotify], MediaSourceInfo.Spotify.Id, DateTimeOffset.UtcNow);
                window.SnapshotMediaDevices(true);
                window.SnapshotOpen(IslandTab.Media);
            });
            Shot(window, folder, "18d-media-devices", () =>
            {
                S.Spotify.Preview([new("phone", "iPhone", "Smartphone", false), new("pc", "Этот компьютер", "Computer", true), new("speaker", "Колонка", "Speaker", false)]);
                window.SnapshotMediaDevices(true);
                window.SnapshotOpen(IslandTab.Media);
            });
            window.SnapshotMediaDevices(false);
            // Плейлисты: свои с кнопкой «добавить или убрать» (песня уже в «Вечер»), чужие только включить; затем песни плейлиста.
            SpotifyPlaylist[] lists =
            [
                new("p1", "Вечер", 42, "Я", "me", Snapshot: "a"), new("p2", "Для пробежки", 18, "Я", "me", Snapshot: "b"),
                new("p3", "Общий с другом", 7, "Друг", "friend", Collaborative: true, Snapshot: "c"),
                new("p4", "Новинки недели", 30, "Spotify", "spotify"), new("p5", "Тихая работа", 120, "Spotify", "spotify"),
            ];
            Shot(window, folder, "18e-media-playlists", () =>
            {
                S.Media.Model.Update([spotify], MediaSourceInfo.Spotify.Id, DateTimeOffset.UtcNow);
                S.Playlists.Preview(lists, "me", "t1", spotify.Title, ["p1"]);
                window.SnapshotMediaPlaylists(true);
                window.SnapshotOpen(IslandTab.Media);
            });
            Shot(window, folder, "18f-media-playlist-songs", () =>
            {
                SpotifySong[] songs = [new("s1", "Ночной город", "Образец", 1), new("s2", "What Did I Miss?", "Drake", 2), new("s3", "Дорога домой", "Образец", 3),
                    new("s4", "Тёплый свет", "Образец", 4), new("s5", "Последний трамвай", "Образец", 5)];
                S.Playlists.Preview(lists, "me", "t1", spotify.Title, ["p1"], lists[0], songs);
                window.SnapshotMediaPlaylists(true);
                window.SnapshotOpen(IslandTab.Media);
            });
            window.SnapshotMediaPlaylists(false);
            // Шаблоны кнопок, собранные из XAML-строк, разбираются сразу: ошибка в них видна здесь, а не у пользователя.
            try { _ = MediaPage.RoundTemplate(); }
            catch (Exception e) { Errors.Add("Шаблон круглой кнопки: " + e); }
            Shot(window, folder, "21-add-page", () => window.SnapshotOpen(IslandTab.Agents, IslandPageKind.Add));
            number = 30;
            foreach (var settings in SettingsTabs.All)
            {
                var s = settings;
                Shot(window, folder, $"{number++}-settings-{settings.ToString().ToLowerInvariant()}", () => window.SnapshotOpen(IslandTab.Agents, IslandPageKind.Settings, s));
            }
            Shot(window, folder, "50-update-question", () =>
            {
                Updater.Preview("9.9.9");
                window.SnapshotOpen(IslandTab.Media);
            });
            Updater.Preview(null);
            // Оформление: синий акцент, свой фон, 70 %, крупный размер, плашка снизу (скругление сверху).
            S.Look.SetAccent("#70B0FF");
            S.Look.SetCustomBackground("#1B2A3D");
            S.Look.SetOpacity(70);
            S.Look.SetSize(IslandSize.Large);
            S.Look.SetDock(new IslandDock(DockEdge.Bottom, DockAlign.Center), null);
            Shot(window, folder, "60-look-custom-settings", () => window.SnapshotOpen(IslandTab.Agents, IslandPageKind.Settings, SettingsTab.Look));
            Shot(window, folder, "61-look-custom-pill", window.SnapshotClosed);
            // Плашку поставили в любое место экрана: скруглены все углы.
            S.Look.SetDock(IslandDock.Floating(0.3, 0.5), null);
            Shot(window, folder, "62-free-pill", window.SnapshotClosed);
        }
        catch (Exception e)
        {
            Errors.Add("Запуск: " + e);
        }
        try
        {
            File.WriteAllLines(Path.Combine(folder, "index.txt"), Done);
            if (Errors.Count > 0) File.WriteAllLines(Path.Combine(folder, "errors.txt"), Errors);
            if (data != null) Directory.Delete(data, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Errors.Count == 0 ? 0 : 1;
    }

    /// <summary>Песня на весь экран: образец песни и текста, строка 151 с звучит.</summary>
    private static void FullscreenShot(string folder, string name, TrackInfo track, string lyrics)
    {
        try
        {
            var full = new FullscreenPlayer(snapshot: true);
            var root = (FrameworkElement)full.Content;
            root.Width = 1512;
            root.Height = 982;
            var lines = Lyrics.Parse(lyrics);
            Layout(root);
            full.Render(track, null, DateTimeOffset.UtcNow, lines);
            Layout(root);
            Save(root, Path.Combine(folder, name + ".png"));
            Done.Add(name + ".png");
        }
        catch (Exception e)
        {
            Errors.Add($"{name}: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>Таймер запущен (с кругом), на паузе и когда время вышло; таблетка таймера на острове.</summary>
    private static void TimerShots(IslandWindow window, string folder)
    {
        try
        {
            S.Timer.Start(300, "Таймер", TimeSub.Timer);
            Thread.Sleep(600);
            S.Timer.Lap();
            Shot(window, folder, "12-time-running", () => window.SnapshotOpen(IslandTab.Time));
            // Часы в таблетке на время снимка скрыты: первой идёт таблетка таймера.
            S.Prefs.SetCapsuleHidden("clock", true);
            Shot(window, folder, "03-pill-timer", window.SnapshotClosed);
            S.Prefs.SetCapsuleHidden("clock", false);
            S.Timer.Pause();
            Shot(window, folder, "12-time-paused", () => window.SnapshotOpen(IslandTab.Time));
            S.Timer.Start(0.2, "Таймер", TimeSub.Timer);
            Thread.Sleep(300);
            S.Timer.Tick();
            Shot(window, folder, "12-time-finished", () => window.SnapshotOpen(IslandTab.Time));
            Shot(window, folder, "03-pill-timer-finished", window.SnapshotClosed);
        }
        catch (Exception e)
        {
            Errors.Add("Таймер: " + e);
        }
        finally
        {
            S.Alarm.Stop();
            S.Timer.Reset();
        }
    }

    private static void Hook(string agent, string json) => S.Agents.Handle(new HookRequest(agent, json, NoReply.Instance));

    /// <summary>Вкладка «Агенты» с вопросом агента, планом, отчётом и очередью: события подаются так же, как их шлёт хук.</summary>
    private static void AgentShots(IslandWindow window, string folder)
    {
        var cwd = Path.Combine(Path.GetTempPath(), "visor-demo").Replace('\\', '/');
        Hook("claude", $$"""{"hook_event_name":"UserPromptSubmit","session_id":"s1","cwd":"{{cwd}}/visor"}""");
        Hook("claude", $$"""{"hook_event_name":"UserPromptSubmit","session_id":"s2","cwd":"{{cwd}}/site"}""");
        Hook("claude", """{"hook_event_name":"PreToolUse","session_id":"s2","tool_name":"Bash","tool_input":{"command":"npm test"}}""");
        S.Agents.QueueTask(L.Russian ? "Обнови README и запусти сборку" : "Update the README and run the build", "claude:s2");
        S.Usage = UsageStats.Summarize(
        [
            new UsageEntry(DateTimeOffset.UtcNow.AddHours(-1), AgentKind.Claude, "s1", "visor", "claude-opus-5-5", 120_000, 18_000, 40_000, 900_000, 0),
            new UsageEntry(DateTimeOffset.UtcNow.AddDays(-2), AgentKind.Codex, "c1", "site", "gpt-5", 300_000, 25_000, 0, 120_000, 0),
        ], DateTimeOffset.UtcNow);
        Hook("claude", """
            {"hook_event_name":"PermissionRequest","session_id":"s1","tool_name":"AskUserQuestion","tool_input":{"questions":[
            {"question":"Which database should the app use?","header":"Database","multiSelect":false,"options":[
            {"label":"SQLite","description":"one file, no server"},{"label":"Postgres","description":"for many users"}]}]}}
            """);
        Shot(window, folder, "18-agents-question", () => window.SnapshotOpen(IslandTab.Agents));
        S.Agents.AnswerInTerminal(S.Agents.Permissions[0].Id);
        Hook("claude", """
            {"hook_event_name":"PermissionRequest","session_id":"s1","tool_name":"ExitPlanMode","tool_input":{"plan":"1. Add the settings page\n2. Store the choice\n3. Write tests"}}
            """);
        Shot(window, folder, "19-agents-plan", () => window.SnapshotOpen(IslandTab.Agents));
        S.Agents.AnswerInTerminal(S.Agents.Permissions[0].Id);
        Hook("claude", """{"hook_event_name":"Stop","session_id":"s1"}""");
        if (S.Agents.Sessions.TryGetValue("claude:s1", out var done)) done.Report = new AgentReport(4, 120, 30, true);
        Shot(window, folder, "17-agents-report", () => window.SnapshotOpen(IslandTab.Agents));
    }

    /// <summary>Отложенные операции интерфейса (раскладка, перенос прокрутки) выполняются до снимка.</summary>
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Layout(FrameworkElement root)
    {
        Pump();
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        Pump();
    }

    /// <param name="after">Что сделать после первой раскладки (подсказке нужны готовые координаты кнопки).</param>
    private static void Shot(IslandWindow window, string folder, string name, Action prepare, Action? after = null)
    {
        try
        {
            prepare();
            var root = window.SnapshotRoot;
            Layout(root);
            if (after != null)
            {
                after();
                Layout(root);
            }
            Save(root, Path.Combine(folder, name + ".png"));
            Done.Add(name + ".png");
        }
        catch (Exception e)
        {
            Errors.Add($"{name}: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>PNG в двойном разрешении на сером фоне: на нём видны и скругления, и прозрачность острова.</summary>
    private static void Save(FrameworkElement root, string path)
    {
        const double scale = 2;
        var width = Math.Max(1, root.ActualWidth);
        var height = Math.Max(1, root.ActualHeight);
        var island = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        island.Render(root);

        var frame = new DrawingVisual();
        using (var dc = frame.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x64, 0x72)), null, new Rect(0, 0, width + Margin * 2, height + Margin * 2));
            dc.DrawImage(island, new Rect(Margin, Margin, width, height));
        }
        var picture = new RenderTargetBitmap((int)Math.Ceiling((width + Margin * 2) * scale), (int)Math.Ceiling((height + Margin * 2) * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
