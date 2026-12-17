using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Всё состояние приложения в одном месте: хранилища, таймеры, звук, агенты. Аналог .shared-синглтонов Mac-версии.</summary>
internal static class S
{
    public static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    /// <summary>Для длинного опроса Telegram (50 секунд): срок задаётся у каждого запроса.</summary>
    public static readonly HttpClient LongHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static Defaults Defaults = null!;
    public static IslandPrefs Prefs = null!;
    public static Appearance Look = null!;
    public static SoundSettings Sound = null!;
    public static TimeStore Timer = null!;
    public static Stopwatch Stopwatch = null!;
    public static WorldClocks Clocks = null!;
    public static AlarmLoop Alarm = null!;
    public static AgentCenter Agents = null!;
    public static ChatStore Chat = null!;
    public static PlansStore Plans = null!;
    public static CalendarStore Calendar = null!;
    public static ClipboardStore Clipboard = null!;
    public static RatesStore Rates = null!;
    public static RateHistory RateHistory = null!;
    public static ShelfStore Shelf = null!;
    public static ISecretStore Secrets = null!;
    public static MediaSession Media = null!;
    public static LyricsSync LyricsSync = null!;
    public static ListeningHistory History = null!;
    public static NotesStore Notes = null!;
    public static TeleprompterStore Teleprompter = null!;
    public static DayStats Stats = null!;
    public static Onboarding Onboarding = null!;
    public static TelegramRelay Telegram = null!;
    /// <summary>Кнопка «Где играет»: вход в Spotify и перенос песни на телефон или колонку.</summary>
    public static SpotifyConnect Spotify = null!;
    /// <summary>Плейлисты Spotify в плеере: включить, добавить и убрать играющую песню.</summary>
    public static SpotifyPlaylists Playlists = null!;
    public static readonly FocusWatch Focus = new();
    public static readonly HeadphonesWatch Headphones = new();
    public static readonly MicWatch Mic = new();

    /// <summary>Расход по дням для карточки во вкладке «Агенты». null — ещё не читали.</summary>
    public static UsageSummary? Usage;
    public static bool UsageLoading;

    private static PillState? _flash;
    private static DateTimeOffset _flashUntil;

    /// <summary>Короткая строка в таблетке на несколько секунд (CapsuleAlert на Mac): напоминание фокуса, наушники, visor notify.</summary>
    public static PillState? Flash => _flash != null && DateTimeOffset.UtcNow < _flashUntil ? _flash : null;

    public static void FlashPill(string text, string glyph, double seconds, string? color = null, IslandTab? opens = null)
    {
        _flash = new PillState(PillKind.Message, text, Color: color, Glyph: glyph, Opens: opens);
        _flashUntil = DateTimeOffset.UtcNow.AddSeconds(seconds);
        Notify();
    }
    public static readonly SystemInfo Machine = new();
    public static readonly KeepAwake Awake = new();
    public static readonly HookServer Hooks = new();
    public static readonly ScreenshotWatcher Screenshots = new();

    /// <summary>Пины вкладки «Агенты»: до трёх агентов на виду.</summary>
    public static List<AgentTarget> PinnedAgents = [];
    public static Dictionary<AgentTarget, bool> Installed = new();
    public static bool LimitsInstalled;
    public static bool ClaudeUsageOn;
    public static string? ClaudeUsageError;
    public static string DefaultCurrency = "KZT";

    /// <summary>Какие программы агентов найдены на компьютере (claude, codex, gemini, qwen).</summary>
    public static HashSet<AgentTarget> Found = [];
    public static LoginStatus ClaudeLogin = LoginStatus.Idle;
    public static LoginStatus CodexLogin = LoginStatus.Idle;
    public static CodexState Codex = CodexState.Unknown;
    public static string? CodexError;

    /// <summary>Строка в острове о том, что не получилось (не открылась ссылка, не записался автозапуск). null — нечего сказать.</summary>
    public static string? Message { get; private set; }

    /// <summary>Режим снимков: без таймеров, сети и записи в настоящую папку данных.</summary>
    public static bool Snapshot { get; private set; }

    /// <summary>Что-то изменилось: окно перерисует свёрнутый вид и открытую вкладку.</summary>
    public static event Action? Changed;

    public static void Notify() => Changed?.Invoke();

    /// <summary>Сейчас играет именно Spotify.</summary>
    public static bool SpotifyPlaying => Media.Model.NowPlaying is { IsPlaying: true } t && t.Source.Id == MediaSourceInfo.Spotify.Id;

    public static void Say(string? text)
    {
        Message = text;
        Notify();
    }

    private static readonly List<DispatcherTimer> Timers = [];

    /// <param name="live">false — режим снимков: только хранилища в памяти процесса, без фоновой работы.</param>
    public static void Start(bool live = true)
    {
        Snapshot = !live;
        var dir = VisorPaths.SupportDir;
        // Новая установка узнаётся до того, как Visor создаст папку данных: по ней решается экран первого запуска.
        var supportExisted = Directory.Exists(dir) && File.Exists(Path.Combine(dir, "settings.json"));
        Directory.CreateDirectory(dir);
        Defaults = new Defaults(Path.Combine(dir, "settings.json"));
        // Visor закрылся, не вернув действие при закрытии крышки: возвращаем его сейчас.
        if (live) LidAwake.Restore();
        var keysBefore = Defaults.Keys;
        // Язык выбирается до первой переведённой строки. В режиме снимков его задаёт сам Snapshot.
        if (live) L.Configure(Defaults, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        Onboarding = new Onboarding(Defaults);
        if (live) Onboarding.Detect(Onboarding.IsFreshInstall(keysBefore, supportExisted));
        Stats = new DayStats(Defaults);
        Prefs = new IslandPrefs(Defaults);
        Look = new Appearance(Defaults);
        Sound = new SoundSettings(Defaults);
        Timer = new TimeStore(Path.Combine(dir, "timer.json"));
        Stopwatch = new Stopwatch();
        Clocks = new WorldClocks(Defaults);
        Alarm = new AlarmLoop(new SoundPlayerOutput());
        Agents = new AgentCenter();
        Secrets = new DpapiSecrets();
        Chat = new ChatStore(dir, Defaults, Secrets, Http);
        Plans = new PlansStore(dir);
        Calendar = new CalendarStore(Defaults, dir, Http);
        Clipboard = new ClipboardStore(new WinClipboard(), dir, Defaults);
        Rates = new RatesStore(dir, Http);
        RateHistory = new RateHistory(dir, Http);
        Shelf = new ShelfStore(VisorPaths.ShelfDir);
        History = new ListeningHistory(dir);
        Media = new MediaSession(new PlayerModel(dir, History));
        LyricsSync = new LyricsSync(Defaults);
        Notes = new NotesStore(dir);
        Teleprompter = new TeleprompterStore(Defaults);
        Spotify = new SpotifyConnect(Secrets, Defaults, Http);
        Playlists = new SpotifyPlaylists(Spotify);
        Telegram = new TelegramRelay(Secrets, Defaults, LongHttp)
        {
            IsPending = id => Agents.Permissions.Any(p => p.Id == id),
            Decide = (id, allow) => Agents.Decide(id, allow ? PermissionDecision.Allow : PermissionDecision.Deny),
        };
        PinnedAgents = PinRules.Normalize(Defaults.Strings("agents.pinned"), AgentTargets.All, t => t.Key(), AgentTargets.DefaultPinned);
        ClaudeUsageOn = Defaults.Bool("limits.claudeOAuth") ?? false;
        DefaultCurrency = Defaults.String("tools.defaultCurrency") ?? "KZT";
        if (Defaults.Get<PlanUsage>("plan.usage.claude") is { } saved) Agents.SetUsage(AgentKind.Claude, saved);
        // Модули «Dev» раньше были видны всегда: у кого уже сохранён токен, тот модуль остаётся включённым.
        if (!Defaults.Has("island.modules"))
        {
            if (Secrets.Get("dev-github") != null) Prefs.SetModule(IslandModule.GitHub, true);
            if (Secrets.Get("dev-vercel") != null) Prefs.SetModule(IslandModule.Vercel, true);
        }

        // Звонок таймера: «Время вышло» звенит по кругу и громче, пока его не выключат. Без звука — молчит.
        Timer.Finished += () => { if (!Sound.Muted) Alarm.Start(); };
        // Помидор фокуса копится в итогах дня (для вечернего итога и карточки недели).
        Timer.Finished += () =>
        {
            if (Timer.Countdown is { } c && DayStats.IsFocusLabel(c.Label)) Stats.AddPomodoro((int)Math.Round(c.Total / 60), DateTime.Now);
        };
        Agents.Worked += (seconds, at) => Stats.AddAgentWork(seconds, at.ToLocalTime().DateTime);
        Agents.Finished += (session, transcript) => _ = Finish(session, transcript);
        Agents.PermissionAdded += (permission, project) => Telegram.PermissionRequested(permission, project);
        Agents.TaskSent += (session, _) => FlashPill(NextTask.SentText(session.Project), "\uE73E", 6, AgentState.Done.Color(), IslandTab.Agents);
        Telegram.Changed += Notify;
        Sound.Changed += () => { if (Sound.Muted) Alarm.Stop(); };
        Agents.Sound += e => Sounds.Play(e, Sound);
        Agents.Changed += () =>
        {
            if (Agents.Usage.TryGetValue(AgentKind.Claude, out var u)) Defaults.Set("plan.usage.claude", u);
        };
        Timer.Changed += Notify;
        Alarm.RingingChanged += Notify;
        Stopwatch.Changed += Notify;
        Agents.Changed += Notify;
        Chat.Changed += Notify;
        Plans.Changed += Notify;
        Calendar.Changed += Notify;
        Clipboard.Changed += Notify;
        Rates.Changed += Notify;
        Shelf.Changed += Notify;
        Media.Changed += Notify;
        Spotify.Changed += Notify;
        Playlists.Changed += Notify;
        Awake.Changed += Notify;
        Prefs.Changed += Notify;
        Look.Changed += Notify;
        Sound.Changed += Notify;
        if (!live) return;

        // Перед сном и выключением играющая в Spotify песня уходит на телефон, если это включено в «Где играет».
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend) _ = Spotify.HandoffBeforeSleep(SpotifyPlaying);
        };
        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => _ = Spotify.HandoffBeforeSleep(SpotifyPlaying);

        try { HookRelay.Install(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // Хуки Claude, подключённые прежней версией, получают нынешние тайм-ауты: иначе вопрос в острове
        // жил бы 110 секунд и в приложении Claude.
        AgentInstaller.UpgradeInstalled(AgentTarget.Claude);
        RefreshInstalled();
        Hooks.Start(r =>
        {
            if (r.Agent == VisorCommand.Channel) RunCommand(r);
            else Agents.Handle(r);
        });
        Telegram.Start();
        Prefs.Changed += SyncModules;
        SyncModules();

        Every(TimeSpan.FromMilliseconds(700), Clipboard.Poll);
        Every(TimeSpan.FromSeconds(1), () =>
        {
            Timer.Tick();
            Awake.Tick();
            Agents.ExpireOld();
        });
        Every(TimeSpan.FromSeconds(2), () => _ = Media.Refresh());
        // Куда идёт звук: в Bluetooth-наушниках строки текста ждут, пока звук дойдёт.
        Every(TimeSpan.FromSeconds(5), () => _ = Task.Run(AudioFade.OutputIsBluetooth).ContinueWith(t => LyricsSync.Bluetooth = t.Result));
        // Микрофон включился (диктовка, звонок): музыка стихает медленно, а не обрывается.
        Mic.Start();
        Every(TimeSpan.FromSeconds(10), () => Machine.Sample());
        Every(TimeSpan.FromSeconds(5), () => Agents.Rescan(ClaudeSessionFiles.Scan(null, SystemInfo.IsClaude)));
        Every(TimeSpan.FromMinutes(1), () =>
        {
            Agents.Prune();
            Plans.Prune();
            _ = RefreshFound();
        });
        Every(TimeSpan.FromMinutes(5), () => _ = RefreshClaudeUsage());
        Every(TimeSpan.FromMinutes(10), () => _ = RefreshCodex());
        Every(TimeSpan.FromMinutes(15), () => _ = Calendar.Refresh());

        Agents.Rescan(ClaudeSessionFiles.Scan(null, SystemInfo.IsClaude));
        _ = Media.Refresh();
        Machine.Sample();
        _ = RefreshFound();
        _ = RefreshClaudeUsage();
        _ = RefreshCodex();
        _ = Calendar.Refresh();
        ApplyScreenshots();
    }

    private static void Every(TimeSpan interval, Action action)
    {
        var timer = new DispatcherTimer { Interval = interval };
        timer.Tick += (_, _) => action();
        timer.Start();
        Timers.Add(timer);
    }

    /// <summary>Модули «Наушники» и «Фокус» следят, только пока включены на странице «+».</summary>
    private static void SyncModules()
    {
        Headphones.Sync(Prefs.EnabledModules.Contains(IslandModule.Headphones));
        Focus.Sync(Prefs.EnabledModules.Contains(IslandModule.Focus));
    }

    /// <summary>Агент закончил: отчёт по git и журналу считается в фоне, Telegram получает его вместе с итогом.</summary>
    private static async Task Finish(AgentSession session, string? transcript)
    {
        var key = session.Id;
        var project = session.Project;
        var agent = session.Agent.Name();
        AgentReport? report = null;
        try { report = await Task.Run(() => AgentReports.Make(session.Cwd, transcript)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        Telegram.AgentFinished(agent, project, report?.Text());
        if (report != null && Agents.Sessions.TryGetValue(key, out var current) && current.State == SessionState.Done)
        {
            current.Report = report;
            Notify();
        }
    }

    /// <summary>Команда visor из терминала. Без верного ключа ничего не делает; ответ печатается в терминале.</summary>
    private static void RunCommand(HookRequest request)
    {
        switch (VisorCommand.Parse(request.Body, VisorCli.Key()))
        {
            case VisorCommand.Notify n:
                FlashPill(n.Text, "\uE8BD", 8, AgentState.Done.Color());
                request.Reply.Send(L.T("Показано на острове"));
                break;
            case VisorCommand.Pomodoro p:
                Timer.Start(p.Minutes * 60, L.T("Фокус"));
                request.Reply.Send(L.T("Pomodoro запущен"));
                break;
            case VisorCommand.Awake a:
                Awake.Enable(VisorCommand.AwakeSeconds(a.Hours), AwakeOptions.Display);
                request.Reply.Send(L.T("Awake включён"));
                break;
            default:
                request.Reply.Send(L.T("Команда не понята или ключ не подходит."));
                break;
        }
    }

    /// <summary>Перечитать журналы Claude Code и Codex (в фоне: файлы бывают большими).</summary>
    public static async Task RefreshUsage()
    {
        if (UsageLoading || Snapshot) return;
        UsageLoading = true;
        Notify();
        try
        {
            var entries = await Task.Run(() => UsageStats.Load(DateTimeOffset.UtcNow));
            Usage = UsageStats.Summarize(entries, DateTimeOffset.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        UsageLoading = false;
        Notify();
    }

    public static void Stop()
    {
        foreach (var t in Timers) t.Stop();
        Telegram?.Stop();
        Headphones.Sync(false);
        Focus.Sync(false);
        Mic.Stop();
        Hooks.Stop();
        Alarm?.Stop();
        Awake.Disable();
        Screenshots.Stop();
    }

    public static void RefreshInstalled()
    {
        foreach (var t in AgentTargets.All) Installed[t] = AgentInstaller.IsInstalled(t);
        LimitsInstalled = AgentInstaller.IsInstalled(AgentTarget.Claude, InstallFeature.Limits);
        Notify();
    }

    /// <summary>Ищет программы агентов в PATH и известных папках. Поиск идёт в фоне: это сотни проверок файлов.</summary>
    public static async Task RefreshFound()
    {
        HashSet<AgentTarget> found;
        try { found = await Task.Run(WinEnv.FindAll); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return; }
        if (found.SetEquals(Found)) return;
        Found = found;
        Notify();
    }

    public static void SetPinned(AgentTarget target, bool on)
    {
        PinnedAgents = PinRules.Toggled(PinnedAgents, target, on);
        Defaults.Set("agents.pinned", PinnedAgents.Select(t => t.Key()).ToList());
        Notify();
    }

    public static void SetClaudeUsage(bool on)
    {
        ClaudeUsageOn = on;
        ClaudeUsageError = null;
        Defaults.Set("limits.claudeOAuth", on);
        _ = RefreshClaudeUsage();
        Notify();
    }

    public static async Task RefreshClaudeUsage()
    {
        if (!ClaudeUsageOn) return;
        var (usage, error) = await LimitSources.Claude(Http);
        ClaudeUsageError = error;
        if (usage != null) Agents.SetUsage(AgentKind.Claude, usage);
        Notify();
    }

    /// <summary>Строки карточки «Лимиты плана»: у каждого агента цифры или причина, почему их нет.</summary>
    public static List<LimitRow> LimitRows() => Visor.Core.LimitRows.Build(new LimitInputs(
        PinnedAgents, Found, Agents.Usage, ClaudeUsageOn, ClaudeUsageError, ClaudeLogin, Codex, CodexError, CodexLogin));

    /// <summary>«Войти» в Claude Code. Если claude не установлен, окно не открывается: в карточке появляется «Claude Code не установлен»
    /// и кнопка на страницу загрузки. Иначе открывается консоль с claude auth login, Visor показывает «Жду входа…», следит за файлом
    /// входа и сразу после входа запрашивает лимиты. Неудача тоже показывается текстом.</summary>
    public static async Task LoginClaude()
    {
        if (ClaudeLogin.Busy) return;
        await RefreshFound();
        if (WinEnv.Find(AgentTarget.Claude) is not { } claude)
        {
            ClaudeLogin = LoginWatch.NotInstalled(AgentTarget.Claude);
            Notify();
            return;
        }
        if (!ClaudeUsageOn)
        {
            ClaudeUsageOn = true;
            Defaults.Set("limits.claudeOAuth", true);
        }
        var before = LoginWatch.Fingerprint(LimitSources.ReadClaudeCredentials());
        System.Diagnostics.Process console;
        try { console = LimitSources.OpenConsole(claude, "auth login"); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            ClaudeLogin = new LoginStatus(LoginPhase.Failed, L.T("Не удалось открыть окно входа: ") + e.Message);
            Notify();
            return;
        }
        var started = DateTimeOffset.UtcNow;
        ClaudeLogin = new LoginStatus(LoginPhase.Waiting, "Жду входа… Подтвердите его в окне консоли и в браузере.");
        ClaudeUsageError = null;
        Notify();
        using (console)
        {
            while (true)
            {
                await Task.Delay(1500);
                var closed = console.HasExited;
                // claude дописывает файл входа перед самым выходом: после закрытия окна читаем его ещё раз чуть позже.
                if (closed) await Task.Delay(700);
                var step = LoginWatch.Step("claude", before, LimitSources.ReadClaudeCredentials(), started, DateTimeOffset.UtcNow, closed);
                if (step.Phase == LoginPhase.Waiting) continue;
                ClaudeLogin = step.Phase == LoginPhase.Done ? LoginStatus.Idle : step;
                break;
            }
        }
        if (ClaudeLogin.Phase == LoginPhase.Idle) await RefreshClaudeUsage();
        Notify();
    }

    public static async Task RefreshCodex()
    {
        var reply = await LimitSources.Codex();
        Codex = reply.State;
        CodexError = reply.Error;
        if (reply.Usage != null) Agents.SetUsage(AgentKind.Codex, reply.Usage);
        Notify();
    }

    /// <summary>«Войти» в Codex: консоль с codex login. Когда окно закрылось, лимиты запрашиваются заново; если вход не прошёл,
    /// строка «Codex: войдите в аккаунт» остаётся.</summary>
    public static async Task LoginCodex()
    {
        if (CodexLogin.Busy) return;
        await RefreshFound();
        if (WinEnv.Find(AgentTarget.Codex) is not { } codex)
        {
            Codex = CodexState.NotFound;
            Notify();
            return;
        }
        System.Diagnostics.Process console;
        try { console = LimitSources.OpenConsole(codex, "login"); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Codex = CodexState.Failed;
            CodexError = L.T("Не удалось открыть окно входа в Codex: ") + e.Message;
            Notify();
            return;
        }
        var started = DateTimeOffset.UtcNow;
        CodexLogin = new LoginStatus(LoginPhase.Waiting, "Жду входа в Codex… Подтвердите его в браузере.");
        Notify();
        using (console)
        {
            while (!console.HasExited && DateTimeOffset.UtcNow - started < LoginWatch.Timeout) await Task.Delay(1500);
        }
        CodexLogin = LoginStatus.Idle;
        await RefreshCodex();
    }

    public static void SetDefaultCurrency(string code)
    {
        DefaultCurrency = code;
        Defaults.Set("tools.defaultCurrency", code);
        Notify();
    }

    public static void ApplyScreenshots()
    {
        if (Prefs.WatchScreenshots) Screenshots.Start(path => Shelf.Add([path], screenshot: true));
        else Screenshots.Stop();
    }

    /// <summary>Сколько дел на сегодня ещё не сделано.</summary>
    public static int TasksLeft => Plans.In(PlanHorizon.Day).Count(t => !t.Done);

    /// <summary>Заряд, когда он ниже 20 % и нет зарядки.</summary>
    public static int? LowBattery => Machine.Last is { Battery: { } b, OnPower: false } && b < 20 ? b : null;

    public static PillInputs PillInputs() => new(
        DateTimeOffset.UtcNow, DateTime.Now, Timer, Stopwatch, Calendar.ImminentEvent(DateTime.Now), Agents.FocusSession,
        Media.Title, Media.Playing, TasksLeft, LowBattery, Agents.Usage);
}
