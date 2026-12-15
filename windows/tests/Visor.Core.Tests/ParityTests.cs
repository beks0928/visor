using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Visor.Core;

namespace Visor.Core.Tests;

/// <summary>Язык меняется для всего процесса: такие тесты идут одни, без параллельных.</summary>
[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection;

/// <summary>Английский интерфейс: перенос языка у прежних установок, словарь, шаблоны, множественное число.</summary>
[Collection("Language")]
public sealed class LanguageTests : IDisposable
{
    public void Dispose()
    {
        L.UseDictionary(null);
        L.Use(true);
    }

    [Fact]
    public void ExistingInstallStaysRussianNewFollowsSystem()
    {
        // Прежняя установка: в настройках уже что-то есть, языка нет.
        Assert.Equal(AppLanguage.Russian, L.MigrationChoice(["prefs.look"], migrated: false));
        // Новая: ничего, кроме ключей самого переноса.
        Assert.Null(L.MigrationChoice([], migrated: false));
        Assert.Null(L.MigrationChoice(["language.migrated"], migrated: false));
        // Язык уже выбран или перенос сделан: ничего не трогаем.
        Assert.Null(L.MigrationChoice(["prefs.look", "language"], migrated: false));
        Assert.Null(L.MigrationChoice(["prefs.look"], migrated: true));

        Assert.True(L.Resolve(AppLanguage.System, "ru"));
        Assert.True(L.Resolve(AppLanguage.System, "kk"));
        Assert.False(L.Resolve(AppLanguage.System, "en"));
        Assert.False(L.Resolve(AppLanguage.English, "ru"));
        Assert.True(L.Resolve(AppLanguage.Russian, "en"));

        var old = Defaults.InMemory();
        old.Set("prefs.look", "Both");
        L.Configure(old, "en");
        Assert.True(L.Russian);
        Assert.Equal(AppLanguage.Russian, L.Saved(old));

        var fresh = Defaults.InMemory();
        L.Configure(fresh, "en");
        Assert.False(L.Russian);
        Assert.Equal(AppLanguage.System, L.Saved(fresh));
        Assert.True(fresh.Bool(L.MigratedKey));
    }

    [Fact]
    public void TranslatesExactPatternsAndParts()
    {
        L.UseDictionary(new()
        {
            ["Настройки"] = "Settings",
            ["Вышла версия {0}. Обновить?"] = "Version {0} is out. Update?",
            ["работает {0}"] = "working {0}",
            ["{0} просит разрешение"] = "{0} asks for permission",
            ["готово"] = "done",
            ["Сейчас {0}{1}. Перетащите"] = "Now {0}{1}. Drag",
            ["сверху по центру"] = "top center",
            [", не основной монитор"] = ", not the main monitor",
            ["Нет связи"] = "No connection",
            ["plural:дело|дела|дел"] = "task|tasks",
        });
        // В русском режиме ничего не меняется.
        Assert.Equal("Настройки", L.T("Настройки"));
        L.Use(false);
        Assert.Equal("Settings", L.T("Настройки"));
        Assert.Equal("Settings", L.Exact("Настройки"));
        Assert.Equal("Version 0.1.17 is out. Update?", L.T("Вышла версия 0.1.17. Обновить?"));
        Assert.Equal("working 4:07", L.T("работает 4:07"));
        Assert.Equal("Claude Code asks for permission", L.T("Claude Code просит разрешение"));
        // Вставки переводятся тоже.
        Assert.Equal("Now top center, not the main monitor. Drag", L.T("Сейчас сверху по центру, не основной монитор. Перетащите"));
        // Части через « · ».
        Assert.Equal("done · No connection", L.T("готово · Нет связи"));
        // Шаблоны не применяются к чужому тексту через Exact.
        Assert.Equal("работает 4:07", L.Exact("работает 4:07"));
        // Чего нет в словаре, остаётся как есть.
        Assert.Equal("Привет, мир", L.T("Привет, мир"));
        Assert.Equal("Version 2 is out. Update?", L.F("Вышла версия {0}. Обновить?", 2));
        Assert.Equal("task", Text.Plural(1, "дело", "дела", "дел"));
        Assert.Equal("tasks", Text.Plural(21, "дело", "дела", "дел"));
        L.Use(true);
        Assert.Equal("дело", Text.Plural(21, "дело", "дела", "дел"));
    }

    [Fact]
    public void BuiltInDictionaryKeepsPlaceholders()
    {
        L.UseDictionary(null);
        Assert.True(L.Count > 500, $"в словаре {L.Count} строк");
        using var stream = typeof(L).Assembly.GetManifestResourceStream("Visor.Core.Strings.en.json")!;
        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        foreach (var (ru, en) in entries)
        {
            if (ru.StartsWith("plural:", StringComparison.Ordinal))
            {
                Assert.Equal(2, en.Split('|').Length);
                continue;
            }
            var a = Regex.Matches(ru, @"\{\d+\}").Select(m => m.Value).Order().ToList();
            var b = Regex.Matches(en, @"\{\d+\}").Select(m => m.Value).Order().ToList();
            Assert.True(a.SequenceEqual(b), $"вставки не совпадают: «{ru}» → «{en}»");
            Assert.False(L.HasCyrillic(en) && !en.Contains("привет"), $"в английской строке кириллица: «{en}»");
        }
    }

    [Fact]
    public void EnglishUnitsAndNumbers()
    {
        L.Use(false);
        var result = ToolsEngine.Evaluate("5 миль в км", RateTable.BuiltIn, "KZT");
        Assert.NotNull(result);
        Assert.Contains("km", result!.Headline);
        Assert.Equal("1,234.5", Num.Local(1234.5, 2));
        L.Use(true);
        Assert.Equal("1 234,5", Num.Local(1234.5, 2).Replace('\u00A0', ' ').Replace('\u202F', ' '));
    }

    [Fact]
    public void ReportAndCaptionsInBothLanguages()
    {
        var report = new AgentReport(4, 120, 30, true);
        Assert.Equal("Готово: 4 файла, +120 −30, тесты прошли", report.Text(true));
        Assert.Equal("Done: 4 files, +120 −30, tests passed", report.Text(false));
        Assert.Equal("Готово: 1 файл, +1 −0", new AgentReport(1, 1, 0, null).Text(true));
        Assert.Equal("Итог дня: 4 помидора, 1 ч 40 мин фокуса, 6 мин в соцсетях", FocusRules.SummaryText(new DayRecord(4, 100, 330), true));
        Assert.Equal("Today: 1 focus session, 25 min focused, no social media", FocusRules.SummaryText(new DayRecord(1, 25), false));
        Assert.Null(FocusRules.SummaryText(new DayRecord(), true));
        Assert.Equal("Идёт помидор · отложите YouTube", FocusRules.ReminderText("YouTube", true));
    }
}

public sealed class AgentParityTests
{
    private DateTimeOffset _now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private sealed class Reply : IHookReply
    {
        public List<string?> Sent { get; } = [];
        public void Send(string? line) => Sent.Add(line);
    }

    private static HookRequest Event(string json, Reply? reply = null) => new("claude", json, reply ?? new Reply());

    [Fact]
    public void QuestionAnsweredFromIsland()
    {
        var center = new AgentCenter(() => _now);
        var reply = new Reply();
        center.Handle(Event("""
            {"hook_event_name":"PermissionRequest","session_id":"a","tool_name":"AskUserQuestion","tool_input":{"questions":[
            {"question":"Какую базу?","header":"База","multiSelect":false,"options":[{"label":"SQLite","description":"файл"},{"label":"Postgres"}]},
            {"question":"Без вариантов","options":[]}]}}
            """, reply));
        var p = Assert.Single(center.Permissions);
        var q = Assert.Single(p.Questions);
        Assert.Equal("База", q.Header);
        Assert.Equal(["SQLite", "Postgres"], q.Options.Select(o => o.Label));
        Assert.Empty(reply.Sent);
        center.Answer(p.Id, new() { ["Какую базу?"] = "SQLite" });
        var output = JsonNode.Parse(reply.Sent.Single()!)!;
        Assert.Equal("allow", (string?)output["hookSpecificOutput"]!["decision"]!["behavior"]);
        Assert.Equal("SQLite", (string?)output["hookSpecificOutput"]!["decision"]!["updatedInput"]!["answers"]!["Какую базу?"]);
        Assert.NotNull(output["hookSpecificOutput"]!["decision"]!["updatedInput"]!["questions"]);
        Assert.Equal("SQLite, Postgres", AgentCenter.Joined(["SQLite", "Postgres"]));
    }

    [Fact]
    public void PlanAcceptedOrSentToTerminal()
    {
        var center = new AgentCenter(() => _now);
        var reply = new Reply();
        center.Handle(Event("""{"hook_event_name":"PermissionRequest","session_id":"a","tool_name":"ExitPlanMode","tool_input":{"plan":"1. Шаг"}}""", reply));
        var p = Assert.Single(center.Permissions);
        Assert.Equal("1. Шаг", p.Plan);
        center.AcceptPlan(p.Id);
        Assert.Equal("1. Шаг", (string?)JsonNode.Parse(reply.Sent.Single()!)!["hookSpecificOutput"]!["decision"]!["updatedInput"]!["plan"]);

        var second = new Reply();
        center.Handle(Event("""{"hook_event_name":"PermissionRequest","session_id":"a","tool_name":"ExitPlanMode","tool_input":{"plan":"2"}}""", second));
        var session = center.AnswerInTerminal(center.Permissions[0].Id);
        Assert.Equal("claude:a", session?.Id);
        Assert.Null(second.Sent.Single());

        // Пустой план и вопрос без вариантов показать нечем: агент спрашивает в терминале.
        var empty = new Reply();
        center.Handle(Event("""{"hook_event_name":"PermissionRequest","session_id":"a","tool_name":"ExitPlanMode","tool_input":{"plan":""}}""", empty));
        Assert.Empty(center.Permissions);
        Assert.Null(empty.Sent.Single());
    }

    [Fact]
    public void QueuedTaskGoesInStopReply()
    {
        var center = new AgentCenter(() => _now);
        var sent = new List<string>();
        center.TaskSent += (_, task) => sent.Add(task);
        var worked = new List<int>();
        center.Worked += (s, _) => worked.Add(s);
        center.Handle(Event("""{"hook_event_name":"UserPromptSubmit","session_id":"a","cwd":"C:\\code\\site"}"""));
        center.QueueTask("  Обнови README\nи собери  ", "claude:a");
        Assert.Equal("Обнови README и собери", center.QueuedTasks["claude:a"]);
        _now = _now.AddMinutes(3);
        var stop = new Reply();
        center.Handle(Event("""{"hook_event_name":"Stop","session_id":"a"}""", stop));
        var output = JsonNode.Parse(stop.Sent.Single()!)!;
        Assert.Equal("block", (string?)output["decision"]);
        Assert.EndsWith("Обнови README и собери", (string?)output["reason"]);
        Assert.Equal(SessionState.Working, center.Sessions["claude:a"].State);
        Assert.Equal(["Обнови README и собери"], sent);
        Assert.Equal([180], worked);
        Assert.Empty(center.QueuedTasks);

        // Без очереди Stop заканчивает задание, отчёт просит приложение.
        var finished = new List<string?>();
        center.Finished += (_, transcript) => finished.Add(transcript);
        var plain = new Reply();
        center.Handle(Event("""{"hook_event_name":"Stop","session_id":"a","transcript_path":"C:\\t.jsonl"}""", plain));
        Assert.Null(plain.Sent.Single());
        Assert.Equal(SessionState.Done, center.Sessions["claude:a"].State);
        Assert.Equal(["C:\\t.jsonl"], finished);

        // Пустое задание убирает очередь.
        center.QueueTask("   ", "claude:a");
        Assert.Empty(center.QueuedTasks);
    }

    [Fact]
    public void ReportParsing()
    {
        Assert.Equal((3, 15, 4), AgentReports.Numstat("10\t2\ta.cs\n5\t2\tb.cs\n-\t-\tlogo.png\n"));
        Assert.True(AgentReports.IsTestCommand("dotnet test windows/tests"));
        Assert.True(AgentReports.IsTestCommand("npm run test -- --watch=false"));
        Assert.False(AgentReports.IsTestCommand("git status"));
        var transcript = string.Join('\n',
            """{"message":{"content":[{"type":"tool_use","id":"t1","name":"Bash","input":{"command":"npm test"}}]}}""",
            """{"message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true}]}}""",
            """{"message":{"content":[{"type":"tool_use","id":"t2","name":"Bash","input":{"command":"pytest -q"}}]}}""",
            """{"message":{"content":[{"type":"tool_result","tool_use_id":"t2"}]}}""");
        Assert.True(AgentReports.TestsPassed(transcript));
        Assert.Null(AgentReports.TestsPassed("""{"message":{"content":[{"type":"text","text":"hi"}]}}"""));
        Assert.Equal("файлов", AgentReports.FilesWord(11, true));
        Assert.Equal("files", AgentReports.FilesWord(2, false));
    }
}

public sealed class ParityStoresTests
{
    [Fact]
    public void BarStaysWhereDropped()
    {
        var screen = new ScreenRect(0, 0, 1920, 1040);
        // Отпустили посередине экрана: плашка остаётся там, место переживает перезапуск.
        var free = Placement.Drop(screen, 600, 500, 200, 36);
        Assert.True(free.IsFree);
        Assert.Equal(600 / 1920.0, free.X, 6);
        Assert.Equal(500 / 1040.0, free.Y, 6);
        Assert.Equal(free.Key, IslandDock.Parse(free.Key).Key);
        // Свёрнутая стоит серединой на своём месте, раскрытая открывается вниз (верхняя половина) или вверх (нижняя).
        Assert.Equal((500.0, 482.0), Placement.Position(free, screen, 200, 36));
        Assert.Equal((170.0, 482.0), Placement.Position(free, screen, 860, 380, open: true, barHeight: 36));
        var (_, low) = Placement.Position(IslandDock.Floating(0.5, 0.9), screen, 860, 380, open: true, barHeight: 36);
        Assert.Equal(1040 * 0.9 + 18 - 380, low, 6);
        // Вплотную к краю прилипает к нему, у верха по центру возвращается на место по умолчанию.
        Assert.Equal(new IslandDock(DockEdge.Left, DockAlign.Center), Placement.Drop(screen, 105, 520, 200, 36));
        Assert.Equal(IslandDock.Default, Placement.Drop(screen, 970, 30, 200, 36));
        // Вдоль края плашка стоит там, где её отпустили, а не в одном из трёх мест (как на Mac); у середины края — по центру.
        var alongTop = Placement.Drop(screen, 1400, 18, 200, 36);
        Assert.Equal(DockEdge.Top, alongTop.Edge);
        Assert.Equal(1400 / 1920.0, alongTop.Along!.Value, 6);
        Assert.Equal((1300.0, 0.0), Placement.Position(alongTop, screen, 200, 36));
        // Раскрытый остров открывается от того же места и не выходит за экран.
        Assert.Equal((970.0, 0.0), Placement.Position(alongTop, screen, 860, 380, open: true, barHeight: 36));
        Assert.Equal((1060.0, 0.0), Placement.Position(IslandDock.At(DockEdge.Top, 0.95), screen, 860, 380, open: true, barHeight: 36));
        Assert.Equal(alongTop.Key, IslandDock.Parse(alongTop.Key).Key);
        Assert.Equal("Top@0.7292", alongTop.Key);
        Assert.Equal(new IslandDock(DockEdge.Bottom, DockAlign.Center), Placement.Drop(screen, 975, 1022, 200, 36));
        var alongRight = Placement.Drop(screen, 1815, 300, 200, 36);
        Assert.Equal(DockEdge.Right, alongRight.Edge);
        Assert.Equal((1720.0, 282.0), Placement.Position(alongRight, screen, 200, 36));
        Assert.Equal(IslandDock.Default, IslandDock.Parse("Free@0.5"));
        Assert.Equal(IslandDock.Default, IslandDock.Parse("Top@abc"));
        // За край экрана свободная плашка не выходит.
        Assert.Equal((1720.0, 1004.0), Placement.Position(IslandDock.Floating(1, 1), screen, 200, 36));
        Assert.Equal((12.0, 12.0, 12.0, 12.0), Placement.Corners(DockEdge.Free, 12));
        Assert.Equal(IslandDock.Default, IslandDock.Parse("Free:abc:1"));
        Assert.Equal(new IslandDock(DockEdge.Bottom, DockAlign.End), IslandDock.Parse("Bottom:End"));
    }

    [Fact]
    public void DayStatsKeepsSixtyDays()
    {
        var d = Defaults.InMemory();
        var stats = new DayStats(d);
        var day = new DateTime(2026, 12, 12, 15, 0, 0);
        stats.AddPomodoro(25, day);
        stats.AddPomodoro(25, day);
        stats.AddAgentWork(3600, day);
        stats.AddDistraction(40, day);
        stats.AddAgentWork(0, day);
        Assert.Equal(new DayRecord(2, 50, 40, 3600), stats.Record(day));
        for (var i = 1; i <= 70; i++) stats.AddAgentWork(1, day.AddDays(-i));
        Assert.Equal(60, stats.Days.Count);
        Assert.Equal(new DayRecord(2, 50, 40, 3600), new DayStats(d).Record(day));
        Assert.Equal(7, stats.Records(7, day).Count);
        Assert.True(DayStats.IsFocusLabel("Фокус"));
        Assert.True(DayStats.IsFocusLabel("Focus"));
        Assert.False(DayStats.IsFocusLabel("Таймер"));
    }

    [Fact]
    public void FocusAndWeekRules()
    {
        Assert.Equal("YouTube", FocusRules.Distraction(["Котики - YouTube - Google Chrome", "Почта"]));
        Assert.Null(FocusRules.Distraction(["GitHub - Microsoft Edge"]));
        var t = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        Assert.False(FocusRules.ShouldRemind(t, t.AddSeconds(-100)));
        Assert.True(FocusRules.ShouldRemind(t, t.AddSeconds(-180)));
        Assert.True(FocusRules.SummaryDue(new DateTime(2026, 12, 12, 21, 5, 0), "2026-12-11"));
        Assert.False(FocusRules.SummaryDue(new DateTime(2026, 12, 12, 21, 5, 0), "2026-12-12"));
        Assert.False(FocusRules.SummaryDue(new DateTime(2026, 12, 12, 20, 59, 0), null));

        var end = new DateTime(2026, 12, 12, 18, 0, 0);
        var week = WeeklyCards.Summary([new DayRecord(2, 50, 0, 7200), new DayRecord(1, 25, 0, 1800)],
            [("Adele", end.AddDays(-1)), ("Adele", end.AddDays(-2)), ("Muse", end.AddDays(-3)), ("Old", end.AddDays(-9))], end);
        Assert.Equal((3, 75, 9000, 3, "Adele"), (week.Pomodoros, week.FocusMinutes, week.AgentSeconds, week.Songs, week.TopArtist));
        Assert.Equal("2 ч 30 мин", WeeklyCards.Hours(9000, true));
        Assert.Equal("2 h 30 min", WeeklyCards.Hours(9000, false));
        Assert.Equal("6–12 декабря", WeeklyCards.Range(week.Start, week.End, true));
        Assert.Equal("Dec 6–12", WeeklyCards.Range(week.Start, week.End, false));
        Assert.Equal("29 ноября – 5 декабря", WeeklyCards.Range(new DateTime(2026, 11, 29), new DateTime(2026, 12, 5), true));
        Assert.Equal("песни · чаще всех Adele", WeeklyCards.SongsCaption(week, true));
        Assert.Equal("помидора · 1 ч 15 мин фокуса", WeeklyCards.PomodoroCaption(week, true));
        Assert.Equal("Visor 2026-12-12.png", WeeklyCards.FileName(week));
    }

    [Fact]
    public void UsageFromLogs()
    {
        var line = """{"timestamp":"2026-12-12T09:00:00.000Z","cwd":"C:\\code\\visor","requestId":"r1","message":{"id":"m1","model":"claude-opus-5-5","usage":{"input_tokens":1000,"output_tokens":500,"cache_creation_input_tokens":2000,"cache_read_input_tokens":10000,"cache_creation":{"ephemeral_1h_input_tokens":1000}}}}""";
        var parsed = UsageStats.ClaudeLine(line, "s1")!.Value;
        Assert.Equal("m1", parsed.Id);
        Assert.Equal("visor", parsed.Entry.Project);
        Assert.Equal(13500, parsed.Entry.Tokens);
        // 1000·4 + 500·20 + 1000·4·1,25 + 1000·4·2 + 10000·0,2 = 29 000 / 1 000 000
        Assert.Equal(0.029, UsageStats.Cost(parsed.Entry)!.Value, 6);
        Assert.Null(UsageStats.ClaudeLine("""{"message":{"content":"нет"}}""", "s"));

        var codex = UsageStats.CodexLines(
        [
            """{"timestamp":"2026-12-12T08:00:00Z","payload":{"type":"turn_context","model":"gpt-5","cwd":"/home/u/site"}}""",
            """{"timestamp":"2026-12-12T08:01:00Z","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":900,"cached_input_tokens":400,"output_tokens":100}}}}""",
        ], "c1");
        var c = Assert.Single(codex);
        Assert.Equal(("site", "gpt-5", 500, 400, 100), (c.Project, c.Model, c.Input, c.CacheRead, c.Output));
        Assert.Null(UsageStats.Cost(c));

        var now = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var summary = UsageStats.Summarize([parsed.Entry, c, parsed.Entry with { Date = now.AddDays(-10) }], now, TimeZoneInfo.Utc, true);
        Assert.Equal(13500 + 1000, summary.Week.Tokens);
        Assert.Equal("Сегодня", summary.Today.Title);
        Assert.Equal(2, summary.Agents.Count);
        Assert.Equal("visor", summary.Sessions[0].Title);
        Assert.Equal("1,2 млн", UsageStats.TokensText(1_234_567, true));
        Assert.Equal("340K", UsageStats.TokensText(340_000, false));
        Assert.Equal("≈ $0.03", UsageStats.CostText(0.029));
        Assert.Equal("≈ <$0.01", UsageStats.CostText(0.001));
        Assert.Equal("—", UsageStats.CostText(null));
    }

    [Fact]
    public void TelegramRules()
    {
        var id = Guid.NewGuid();
        Assert.Equal((id, true), TelegramRelay.ParseCallback(TelegramRelay.CallbackData(id, true)));
        Assert.Equal((id, false), TelegramRelay.ParseCallback(TelegramRelay.CallbackData(id, false)));
        Assert.Null(TelegramRelay.ParseCallback("x:" + id));
        var (next, updates) = TelegramRelay.ParseUpdates("""
            {"ok":true,"result":[{"update_id":7,"message":{"chat":{"id":42},"text":"/start"}},
            {"update_id":8,"callback_query":{"id":"q","data":"a:1","message":{"message_id":5,"chat":{"id":42}}}}]}
            """);
        Assert.Equal(9, next);
        Assert.Equal(new TelegramRelay.Update.Message(42, "/start"), updates[0]);
        Assert.Equal(new TelegramRelay.Update.Callback("q", 42, 5, "a:1"), updates[1]);
        Assert.Equal("Claude Code закончил · site\nГотово: 1 файл", TelegramRelay.DoneText("Claude Code", "site", "Готово: 1 файл", true));
        Assert.Equal("Codex asks for permission · api\nBash · ls", TelegramRelay.PermissionText("Codex", "api", "Bash · ls", false));
    }

    [Fact]
    public void CommandsOnboardingTranslationPlayback()
    {
        Assert.Equal(new VisorCommand.Notify("Сборка готова"), VisorCommand.Parse("""{"command":"notify","text":" Сборка готова ","key":"k"}""", "k"));
        Assert.Null(VisorCommand.Parse("""{"command":"notify","text":"x","key":"bad"}""", "k"));
        Assert.Equal(new VisorCommand.Pomodoro(25), VisorCommand.Parse("""{"command":"pomodoro","key":"k"}""", "k"));
        Assert.Equal(new VisorCommand.Pomodoro(50), VisorCommand.Parse("""{"command":"pomodoro","minutes":"50","key":"k"}""", "k"));
        Assert.Null(VisorCommand.Parse("""{"command":"pomodoro","minutes":"500","key":"k"}""", "k"));
        Assert.Equal(new VisorCommand.Awake(1.5), VisorCommand.Parse("""{"command":"awake","hours":"1,5h","key":"k"}""", "k"));
        Assert.Equal(5400, VisorCommand.AwakeSeconds(1.5));
        Assert.Equal(300, VisorCommand.AwakeSeconds(0.01));
        Assert.Equal(@"C:\a;C:\b", VisorCli.WithDirectory(@"C:\a", @"C:\b"));
        Assert.Null(VisorCli.WithDirectory(@"C:\a;C:\B\", @"C:\b"));

        Assert.True(Onboarding.IsFreshInstall(["language", "language.migrated"], supportExisted: false));
        Assert.False(Onboarding.IsFreshInstall(["prefs.look"], supportExisted: false));
        Assert.False(Onboarding.IsFreshInstall([], supportExisted: true));
        Assert.True(Onboarding.ShouldShow(false, false, false, true));
        Assert.True(Onboarding.ShouldShow(false, true, false, false));
        Assert.False(Onboarding.ShouldShow(true, true, false, true));
        Assert.Equal(new HashSet<IslandTab> { IslandTab.Agents, IslandTab.Time, IslandTab.Plans }, Onboarding.TabsFor(["time"]));
        var d = Defaults.InMemory();
        var prefs = new IslandPrefs(d);
        var onboarding = new Onboarding(d);
        onboarding.Detect(fresh: true);
        Assert.True(onboarding.Pending);
        onboarding.Toggle(Onboarding.Cards.First(c => c.Id == "music"));
        onboarding.Toggle(Onboarding.Cards.First(c => c.Id == "agents"));
        onboarding.Finish(prefs);
        Assert.False(onboarding.Pending);
        Assert.Equal([IslandTab.Agents, IslandTab.Media], prefs.VisibleTabs.Order().ToList());
        var again = new Onboarding(d);
        again.Detect(fresh: true);
        Assert.False(again.Pending);

        Assert.Equal("hello world", LineTranslation.Request("перевод hello world"));
        Assert.Equal("привет", LineTranslation.Request("translate: привет"));
        Assert.Null(LineTranslation.Request("переводчик"));
        Assert.Null(LineTranslation.Request("перевод"));
        Assert.Equal("en", LineTranslation.AutoTarget("привет"));
        Assert.Equal("ru", LineTranslation.AutoTarget("hello"));

        var now = DateTimeOffset.UtcNow;
        var hold = new PlaybackRules.CommandHold("spotify", false, now.AddSeconds(2));
        Assert.Equal((false, false), PlaybackRules.Held(true, "spotify", hold, now));
        Assert.Equal((false, true), PlaybackRules.Held(false, "spotify", hold, now));
        Assert.Equal((true, false), PlaybackRules.Held(true, "chrome", hold, now));
        Assert.Equal((true, true), PlaybackRules.Held(true, "spotify", hold, now.AddSeconds(3)));
        Assert.Equal(["spotify"], PlaybackRules.ToPause(new HashSet<string> { "spotify" }, new Dictionary<string, bool> { ["spotify"] = true, ["web-chrome"] = true }));
        Assert.Empty(PlaybackRules.ToPause(new HashSet<string> { "web-chrome" }, new Dictionary<string, bool> { ["spotify"] = true, ["web-chrome"] = true }));
        Assert.Empty(PlaybackRules.ToPause(null, new Dictionary<string, bool> { ["spotify"] = true, ["web-chrome"] = true }));
        // Микрофон: гасим играющую музыку, после включаем только ту, что поставили на паузу сами.
        Assert.Equal(PlaybackRules.MicAction.FadeOut, PlaybackRules.OnMic(true, true, false, true));
        Assert.Equal(PlaybackRules.MicAction.None, PlaybackRules.OnMic(true, false, false, true));
        Assert.Equal(PlaybackRules.MicAction.Resume, PlaybackRules.OnMic(false, false, true, true));
        Assert.Equal(PlaybackRules.MicAction.None, PlaybackRules.OnMic(false, false, false, true));
        Assert.Equal(PlaybackRules.MicAction.None, PlaybackRules.OnMic(true, true, false, false));
        Assert.True(PlaybackRules.AutoFadeSteps * PlaybackRules.AutoFadeStepMs > PlaybackRules.ManualFadeSteps * PlaybackRules.ManualFadeStepMs);
        Assert.Equal(["chrome"], PlaybackRules.ProcessNames("web-chrome"));

        Assert.Equal(["AirPods"], HeadphoneRules.Appeared(new HashSet<string> { "Mouse" }, new HashSet<string> { "Mouse", "AirPods" }));
        Assert.Equal("AirPods Pro · 85%", HeadphoneRules.Text("AirPods Pro", 85));
        Assert.Equal("AirPods Pro", HeadphoneRules.Text("AirPods Pro", null));

        Assert.Equal([DevSub.System, DevSub.GitHub], IslandModules.DevSubs(new HashSet<IslandModule> { IslandModule.GitHub, IslandModule.Focus, IslandModule.Headphones }));
    }
}
