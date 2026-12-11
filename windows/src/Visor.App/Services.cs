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
    public static ListeningHistory History = null!;
    public static NotesStore Notes = null!;
    public static TeleprompterStore Teleprompter = null!;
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
        Directory.CreateDirectory(dir);
        Defaults = new Defaults(Path.Combine(dir, "settings.json"));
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
        Notes = new NotesStore(dir);
        Teleprompter = new TeleprompterStore(Defaults);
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
        Awake.Changed += Notify;
        Prefs.Changed += Notify;
        Look.Changed += Notify;
        Sound.Changed += Notify;
        if (!live) return;

        try { HookRelay.Install(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        RefreshInstalled();
        Hooks.Start(Agents.Handle);

        Every(TimeSpan.FromMilliseconds(700), Clipboard.Poll);
        Every(TimeSpan.FromSeconds(1), () =>
        {
            Timer.Tick();
            Awake.Tick();
            Agents.ExpireOld();
        });
        Every(TimeSpan.FromSeconds(2), () => _ = Media.Refresh());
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

    public static void Stop()
    {
        foreach (var t in Timers) t.Stop();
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
            ClaudeLogin = new LoginStatus(LoginPhase.Failed, "Не удалось открыть окно входа: " + e.Message);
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
            CodexError = "Не удалось открыть окно входа в Codex: " + e.Message;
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
