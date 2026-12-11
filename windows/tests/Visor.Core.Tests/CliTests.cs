using Visor.Core;

namespace Visor.Core.Tests;

/// <summary>Кнопка «Войти» и лимиты: поиск программ агентов на Windows, запуск, ожидание входа, строки карточки лимитов.</summary>
public sealed class CliTests
{
    private const string Home = @"C:\Users\Бек";
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private static CliEnv Env(string path, params string[] files)
    {
        var set = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        return new CliEnv(path, Home, Home + @"\AppData\Roaming", Home + @"\AppData\Local", @"C:\Program Files", @"C:\nvm", @"C:\nvm4w\nodejs",
            set.Contains, dir => dir == @"C:\nvm" ? [@"C:\nvm\v18.20.0", @"C:\nvm\v22.3.0", @"C:\nvm\v9.1.0"] : []);
    }

    [Fact]
    public void FindsProgramInPathBeforeKnownFolders()
    {
        var env = Env(@"C:\Windows;""C:\Tools\bin""; ;C:\Other", @"C:\Tools\bin\claude.exe", Home + @"\.local\bin\claude.exe");
        Assert.Equal(@"C:\Tools\bin\claude.exe", CliLocator.Find("claude", env));
    }

    [Theory]
    [InlineData(@"C:\Users\Бек\.local\bin\claude.exe")]
    [InlineData(@"C:\Users\Бек\AppData\Roaming\npm\claude.cmd")]
    [InlineData(@"C:\Users\Бек\AppData\Local\Volta\bin\claude.exe")]
    [InlineData(@"C:\Users\Бек\.bun\bin\claude.exe")]
    [InlineData(@"C:\Users\Бек\scoop\shims\claude.cmd")]
    [InlineData(@"C:\Users\Бек\AppData\Local\pnpm\claude.cmd")]
    [InlineData(@"C:\Users\Бек\AppData\Local\Microsoft\WinGet\Links\claude.exe")]
    [InlineData(@"C:\nvm4w\nodejs\claude.cmd")]
    [InlineData(@"C:\Program Files\nodejs\claude.cmd")]
    public void FindsProgramOutsidePath(string installed)
    {
        // Visor запущен из Проводника: в его PATH этих папок нет.
        Assert.Equal(installed, CliLocator.Find("claude", Env(@"C:\Windows\system32;C:\Windows", installed)));
    }

    [Fact]
    public void PrefersCmdOverPowerShellScriptAndNewestNode()
    {
        var npm = Home + @"\AppData\Roaming\npm";
        Assert.Equal(npm + @"\codex.cmd", CliLocator.Find("codex", Env("", npm + @"\codex.ps1", npm + @"\codex.cmd")));
        Assert.Equal(npm + @"\codex.ps1", CliLocator.Find("codex", Env("", npm + @"\codex.ps1")));
        // nvm-windows: глобальные пакеты лежат в папке версии Node; новая версия раньше старой (22 > 18 > 9).
        Assert.Equal(@"C:\nvm\v22.3.0\codex.cmd", CliLocator.Find("codex", Env("", @"C:\nvm\v9.1.0\codex.cmd", @"C:\nvm\v18.20.0\codex.cmd", @"C:\nvm\v22.3.0\codex.cmd")));
    }

    [Fact]
    public void ReportsMissingProgram()
    {
        Assert.Null(CliLocator.Find("claude", Env(@"C:\Windows", Home + @"\.local\bin\codex.exe")));
        Assert.Equal("https://claude.com/claude-code", AgentTarget.Claude.InstallPage());
        Assert.Equal(["claude", "codex", "gemini", "qwen"], AgentTargets.All.Select(t => t.Command()));
    }

    [Fact]
    public void LaunchesEachKindOfProgram()
    {
        Assert.Equal(new CliCommand(@"C:\x y\codex.exe", "app-server"), CliLaunch.Hidden(@"C:\x y\codex.exe", "app-server"));
        Assert.Equal(new CliCommand("cmd.exe", @"/d /s /c """"C:\x y\codex.cmd"" app-server"""), CliLaunch.Hidden(@"C:\x y\codex.cmd", "app-server"));
        Assert.Equal(new CliCommand("powershell.exe", @"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""C:\x\codex.ps1"" app-server"),
            CliLaunch.Hidden(@"C:\x\codex.ps1", "app-server"));

        var login = CliLaunch.Console(@"C:\Users\me\.local\bin\claude.exe", "auth login");
        Assert.Equal("cmd.exe", login.File);
        Assert.Equal(@"/d /s /c ""title Visor & ""C:\Users\me\.local\bin\claude.exe"" auth login || pause""", login.Arguments);
        // Кодовая страница консоли не испортит команду: кроме пути, в ней только латиница.
        Assert.All(login.Arguments, c => Assert.True(c < 128));
        Assert.Contains("pause", CliLaunch.Console(@"C:\x\claude.ps1", "auth login").Arguments);
    }

    private static string Credentials(string token, DateTimeOffset expires) =>
        "{\"claudeAiOauth\":{\"accessToken\":\"" + token + "\",\"expiresAt\":" + expires.ToUnixTimeMilliseconds() + "}}";

    [Fact]
    public void LoginFinishesWhenNewTokenAppears()
    {
        var old = Credentials("old", Now.AddHours(-1));
        var before = LoginWatch.Fingerprint(old);
        Assert.Equal(LoginPhase.Waiting, LoginWatch.Step("claude", before, old, Now, Now.AddSeconds(20), consoleClosed: false).Phase);
        Assert.Equal(LoginPhase.Waiting, LoginWatch.Step("claude", null, null, Now, Now.AddSeconds(20), false).Phase);
        Assert.Equal(LoginPhase.Done, LoginWatch.Step("claude", before, Credentials("new", Now.AddHours(8)), Now, Now.AddSeconds(40), false).Phase);
        // Файла входа не было вовсе, и он появился.
        Assert.Equal(LoginPhase.Done, LoginWatch.Step("claude", null, Credentials("first", Now.AddHours(8)), Now, Now.AddSeconds(5), false).Phase);
    }

    [Fact]
    public void LoginFailsWithReasonInsteadOfSilence()
    {
        var expired = Credentials("old", Now.AddHours(-1));
        var closed = LoginWatch.Step("claude", LoginWatch.Fingerprint(expired), expired, Now, Now.AddSeconds(30), consoleClosed: true);
        Assert.Equal(LoginPhase.Failed, closed.Phase);
        Assert.Contains("вход не выполнен", closed.Message);

        var late = LoginWatch.Step("claude", null, null, Now, Now.AddMinutes(6), false);
        Assert.Equal(LoginPhase.Failed, late.Phase);
        Assert.Contains("5 минут", late.Message);

        // Окно закрыли, а прежний вход ещё действует: это не ошибка.
        var valid = Credentials("ok", Now.AddHours(5));
        Assert.Equal(LoginPhase.Done, LoginWatch.Step("claude", LoginWatch.Fingerprint(valid), valid, Now, Now.AddSeconds(30), true).Phase);
        Assert.Equal("Claude Code не установлен", LoginWatch.NotInstalled(AgentTarget.Claude).Message);
    }

    private const string CodexAnswer = """{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":42,"windowDurationMins":300,"resetsAt":1797000000},"secondary":{"usedPercent":18.5,"windowDurationMins":10080,"resetsAt":1797500000}},"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":42,"windowDurationMins":300,"resetsAt":1797000000}},"codex_bengalfox":{"limitName":"GPT-5.3-Codex-Spark","primary":{"usedPercent":7,"windowDurationMins":300,"resetsAt":1797000000},"secondary":{"usedPercent":61,"windowDurationMins":10080,"resetsAt":1797500000}},"codex_other":{"primary":{"usedPercent":3,"windowDurationMins":300,"resetsAt":1797000000}}}}}""";

    [Fact]
    public void ReadsCodexLimitsIncludingPerModelLimits()
    {
        Assert.Null(CodexLimits.Read("""{"id":1,"result":{"userAgent":"codex"}}""", Now));
        Assert.Null(CodexLimits.Read("""{"method":"account/rateLimits/updated","params":{}}""", Now));
        Assert.Null(CodexLimits.Read("не json", Now));

        var reply = CodexLimits.Read(CodexAnswer, Now)!;
        Assert.Equal(CodexState.Ok, reply.State);
        Assert.Equal(42, reply.Usage!.FiveHour!.UsedPct);
        Assert.Equal(18.5, reply.Usage.SevenDay!.UsedPct);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797000000), reply.Usage.FiveHour.ResetsAt);
        // Общий лимит «codex» в список моделей не попадает; у модели берётся худшее из двух окон, без имени — её id.
        Assert.Equal(["GPT-5.3-Codex-Spark", "codex_other"], reply.Usage.Models!.Select(m => m.Name));
        Assert.Equal(61, reply.Usage.Models![0].Window.UsedPct);
        Assert.Equal("5ч 42% · н 18% · GPT-5.3-Codex-Spark 61% · codex_other 3%", reply.Usage.PillText(Now));
    }

    [Fact]
    public void ExplainsWhyCodexHasNoLimits()
    {
        var signedOut = CodexLimits.Read("""{"id":2,"error":{"code":-32600,"message":"Not logged in. Run codex login."}}""", Now)!;
        Assert.Equal(CodexState.NotSignedIn, signedOut.State);
        Assert.Equal("Codex: войдите в аккаунт", signedOut.Error);

        var apiKey = CodexLimits.Read("""{"id":2,"error":{"code":-32600,"message":"usage unavailable","data":{"reason":"usageUnavailable"}}}""", Now)!;
        Assert.Equal(CodexState.Unavailable, apiKey.State);

        var broken = CodexLimits.Read("""{"id":1,"error":{"code":-32000,"message":"unsupported client"}}""", Now)!;
        Assert.Equal(CodexState.Failed, broken.State);
        Assert.Contains("unsupported client", broken.Error);

        Assert.Equal(CodexState.Unavailable, CodexLimits.Read("""{"id":2,"result":{"rateLimits":{"primary":null,"secondary":null}}}""", Now)!.State);
        Assert.Equal(Home + @"\.codex\auth.json", CodexLimits.AuthPath(Home, null));
        Assert.Equal(@"D:\codex\auth.json", CodexLimits.AuthPath(Home, @"D:\codex"));
    }

    private static readonly PlanUsage SomeUsage = new(new PlanWindow(40, Now.AddHours(2)), new PlanWindow(10, Now.AddDays(3)), Now);

    private static LimitInputs Inputs(AgentTarget[]? found = null, Dictionary<AgentKind, PlanUsage>? usage = null, bool claudeOn = false,
        string? claudeError = null, LoginStatus? claudeLogin = null, CodexState codex = CodexState.Unknown, string? codexError = null,
        LoginStatus? codexLogin = null) =>
        new(AgentTargets.DefaultPinned, found ?? [], usage ?? new(), claudeOn, claudeError, claudeLogin ?? LoginStatus.Idle, codex, codexError,
            codexLogin ?? LoginStatus.Idle);

    [Fact]
    public void LimitsCardHasRowWithReasonForEveryAgent()
    {
        // Ничего не установлено: три закреплённых агента, у каждого причина; Qwen не закреплён и не установлен — строки нет.
        var rows = LimitRows.Build(Inputs());
        Assert.Equal([AgentKind.Claude, AgentKind.Codex, AgentKind.Gemini], rows.Select(r => r.Agent));
        Assert.Equal(("Claude Code не установлен", LimitAction.InstallClaude), (rows[0].Note, rows[0].Action));
        Assert.Equal(("Codex не найден", LimitAction.InstallCodex), (rows[1].Note, rows[1].Action));
        Assert.Contains("Лимиты он не сообщает", rows[2].Note);

        rows = LimitRows.Build(Inputs(found: AgentTargets.All));
        Assert.Equal(4, rows.Count);
        Assert.Equal(LimitAction.EnableClaude, rows[0].Action);
        Assert.True(rows[1].Busy);
        Assert.Equal("Gemini CLI лимиты не сообщает", rows[2].Note);
        Assert.Equal("Qwen Code лимиты не сообщает", rows[3].Note);
    }

    [Fact]
    public void LimitsCardShowsNumbersOrWorkingAction()
    {
        var usage = new Dictionary<AgentKind, PlanUsage> { [AgentKind.Claude] = SomeUsage, [AgentKind.Codex] = SomeUsage };
        var rows = LimitRows.Build(Inputs(found: [AgentTarget.Claude, AgentTarget.Codex], usage: usage, claudeOn: true, codex: CodexState.Ok));
        Assert.All(rows.Take(2), r => Assert.True(r is { Usage: not null, Note: null, Action: LimitAction.None }));

        // Вход устарел: цифры остаются, рядом причина и «Войти заново».
        rows = LimitRows.Build(Inputs(found: [AgentTarget.Claude], usage: usage, claudeOn: true, claudeError: "Вход в claude устарел."));
        Assert.Equal((LimitAction.LoginClaude, "Вход в claude устарел."), (rows[0].Action, rows[0].Note));
        Assert.NotNull(rows[0].Usage);

        rows = LimitRows.Build(Inputs(found: [AgentTarget.Claude], claudeOn: true, claudeLogin: new LoginStatus(LoginPhase.Waiting, "Жду входа…")));
        Assert.Equal(("Жду входа…", true, LimitAction.None), (rows[0].Note, rows[0].Busy, rows[0].Action));

        rows = LimitRows.Build(Inputs(found: [AgentTarget.Claude], claudeOn: true, claudeLogin: new LoginStatus(LoginPhase.Failed, "Окно входа закрылось")));
        Assert.Equal(("Окно входа закрылось", LimitAction.LoginClaude), (rows[0].Note, rows[0].Action));

        rows = LimitRows.Build(Inputs(found: [AgentTarget.Codex], codex: CodexState.NotSignedIn));
        Assert.Equal(("Codex: войдите в аккаунт", LimitAction.LoginCodex), (rows[1].Note, rows[1].Action));

        rows = LimitRows.Build(Inputs(found: [AgentTarget.Codex], codex: CodexState.Failed, codexError: "Codex ответил ошибкой: x"));
        Assert.Equal("Codex ответил ошибкой: x", rows[1].Note);
    }
}
