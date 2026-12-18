using System.Text;
using System.Text.Json.Nodes;
using Visor.Core;

namespace Visor.Core.Tests;

public sealed class AgentTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "visor-home-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    public AgentTests()
    {
        AgentTargets.HomeOverride = _home;
        VisorPaths.UseDirectory(Path.Combine(_home, "AppData", "Visor"));
    }

    public void Dispose()
    {
        AgentTargets.HomeOverride = null;
        VisorPaths.UseDirectory(null);
        if (Directory.Exists(_home)) Directory.Delete(_home, true);
    }

    private sealed class Reply : IHookReply
    {
        public List<string?> Sent { get; } = [];
        public void Send(string? line) => Sent.Add(line);
    }

    private static HookRequest Event(string agent, string json, Reply? reply = null) => new(agent, json, reply ?? new Reply());

    [Fact]
    public void ClaudeAppSessionOfferWaitsForClick()
    {
        // Карточка приложения Claude «Начать в отдельной сессии?»: прав не просит, но ждёт клика в приложении.
        var center = new AgentCenter(() => _now);
        var sounds = new List<SoundEvent>();
        var opened = 0;
        center.Sound += sounds.Add;
        center.NeedsAnswer += () => opened++;
        center.Handle(Event("claude", """{"hook_event_name":"UserPromptSubmit","session_id":"o"}"""));
        var reply = new Reply();
        center.Handle(Event("claude", """{"hook_event_name":"PreToolUse","session_id":"o","tool_name":"mcp__ccd_session__start_session","tool_input":{"initiation":"offer","title":"5 скинов Capy"}}""", reply));
        Assert.Equal([null], reply.Sent); // хук отвечает сразу: карточку держит приложение, а не Visor
        Assert.Equal(SessionState.Waiting, center.Sessions["claude:o"].State);
        Assert.Equal("5 скинов Capy", center.OfferSession?.Offer);
        Assert.Equal(AgentState.Waiting, center.Summary.State);
        Assert.Empty(center.Permissions);
        Assert.Equal([SoundEvent.Approval], sounds);
        Assert.Equal(1, opened);
        // Выбрали в приложении: инструмент закончился.
        center.Handle(Event("claude", """{"hook_event_name":"PostToolUse","session_id":"o","tool_name":"mcp__ccd_session__start_session"}"""));
        Assert.Null(center.OfferSession);
        Assert.Equal(SessionState.Working, center.Sessions["claude:o"].State);
        // Запуск уже выбранной сессии карточки не показывает.
        center.Handle(Event("claude", """{"hook_event_name":"PreToolUse","session_id":"o","tool_name":"mcp__ccd_session__start_session","tool_input":{"proposal_id":"task_1","prompt":"x"}}"""));
        Assert.Null(center.OfferSession);
        Assert.Equal(SessionState.Working, center.Sessions["claude:o"].State);
        // Карточку бросили и написали новый запрос: она гаснет.
        center.Handle(Event("claude", """{"hook_event_name":"PreToolUse","session_id":"o","tool_name":"mcp__ccd_session__start_session","tool_input":{"initiation":"offer","title":"ещё"}}"""));
        center.Handle(Event("claude", """{"hook_event_name":"UserPromptSubmit","session_id":"o"}"""));
        Assert.Null(center.OfferSession);
    }

    [Theory]
    [InlineData("mcp__ccd_session__start_session", """{"initiation":"offer","title":"Задача"}""", "Задача")]
    [InlineData("mcp__ccd_session__start_session", """{"initiation":"offer"}""", "Новая задача")]
    [InlineData("mcp__ccd_session__start_session", """{"initiation":"user_asked","title":"x"}""", null)]
    [InlineData("mcp__ccd_session__start_session", """{"proposal_id":"task_1"}""", null)]
    [InlineData("Bash", """{"initiation":"offer","title":"x"}""", null)]
    public void SessionOfferNeedsOfferInitiation(string tool, string input, string? expected) =>
        Assert.Equal(expected, AgentCenter.SessionOffer(tool, JsonNode.Parse(input)!.AsObject()));

    [Fact]
    public void ComputerAccessIsAnsweredOnlyInClaudeApp()
    {
        // Claude Code не принимает ответ хука на доступ к компьютеру: «Разрешить» в острове бы не сработало.
        var center = new AgentCenter(() => _now);
        var sounds = new List<SoundEvent>();
        center.Sound += sounds.Add;
        center.Handle(Event("claude", """{"hook_event_name":"UserPromptSubmit","session_id":"c"}"""));
        var reply = new Reply();
        center.Handle(Event("claude", """{"hook_event_name":"PermissionRequest","session_id":"c","tool_name":"mcp__computer-use__request_access","tool_input":{"apps":["RobloxStudio"],"reason":"Открыть место"}}""", reply));
        Assert.Equal([null], reply.Sent); // хук отпущен сразу, решение за приложением Claude
        Assert.Empty(center.Permissions);
        Assert.Equal(SessionState.Waiting, center.Sessions["claude:c"].State);
        Assert.Equal(OfferKind.Access, center.OfferSession?.OfferKind);
        Assert.Equal("RobloxStudio: Открыть место", center.OfferSession?.Offer);
        Assert.Equal([SoundEvent.Approval], sounds);
        // Разрешили в приложении: инструмент выполнился, карточка гаснет.
        center.Handle(Event("claude", """{"hook_event_name":"PostToolUse","session_id":"c","tool_name":"mcp__computer-use__request_access"}"""));
        Assert.Null(center.OfferSession);
        Assert.Equal(SessionState.Working, center.Sessions["claude:c"].State);
    }

    [Theory]
    [InlineData("mcp__computer-use__request_access", """{"apps":["RobloxStudio","Finder"]}""", "RobloxStudio, Finder")]
    [InlineData("mcp__computer-use__request_full_control", """{}""", "request_full_control")]
    [InlineData("mcp__ccd_session__start_session", """{"apps":["x"]}""", null)]
    [InlineData("Bash", """{"command":"ls"}""", null)]
    public void AppOnlyAccessCoversComputerUseOnly(string tool, string input, string? expected) =>
        Assert.Equal(expected, AgentCenter.AppOnlyAccess(tool, JsonNode.Parse(input)!.AsObject()));

    [Fact]
    public void SessionLifecycleAndSounds()
    {
        var center = new AgentCenter(() => _now);
        var sounds = new List<SoundEvent>();
        center.Sound += sounds.Add;
        center.Handle(Event("claude", """{"hook_event_name":"SessionStart","session_id":"a","cwd":"C:\\code\\Visor"}"""));
        Assert.Equal("Visor", center.Sessions["claude:a"].Project);
        center.Handle(Event("claude", """{"hook_event_name":"UserPromptSubmit","session_id":"a"}"""));
        center.Handle(Event("claude", """{"hook_event_name":"PreToolUse","session_id":"a","tool_name":"Bash","tool_input":{"command":"npm run build\nи ещё"}}"""));
        var s = center.Sessions["claude:a"];
        Assert.Equal(SessionState.Working, s.State);
        Assert.Equal("Bash · npm run build и ещё", s.Tool);
        Assert.Equal(AgentState.Working, center.Summary.State);
        _now = _now.AddSeconds(84);
        Assert.Equal("работает 1:24", Pills.Items(new PillInputs(_now, DateTime.Now, new TimeStore(null), Agent: center.FocusSession), new HashSet<string>())
            .Single(p => p.Kind == PillKind.Agent).Text);
        center.Handle(Event("claude", """{"hook_event_name":"Stop","session_id":"a"}"""));
        Assert.Equal([SoundEvent.Finish], sounds);
        Assert.Equal(AgentState.Done, center.Summary.State);
        // «Готово» гаснет через две минуты.
        _now = _now.AddMinutes(3);
        Assert.Equal(AgentState.Idle, center.Summary.State);
        center.Handle(Event("claude", """{"hook_event_name":"SessionEnd","session_id":"a"}"""));
        Assert.Empty(center.Sessions);
    }

    [Fact]
    public void GeminiEventNamesAreCanonical()
    {
        var center = new AgentCenter(() => _now);
        center.Handle(Event("gemini", """{"hook_event_name":"BeforeAgent","session_id":"g"}"""));
        Assert.Equal(SessionState.Working, center.Sessions["gemini:g"].State);
        center.Handle(Event("gemini", """{"hook_event_name":"AfterAgent","session_id":"g"}"""));
        Assert.Equal(SessionState.Done, center.Sessions["gemini:g"].State);
    }

    [Fact]
    public void PermissionWaitsForAnExplicitAnswer()
    {
        var center = new AgentCenter(() => _now);
        var asked = 0;
        center.NeedsAnswer += () => asked++;
        var reply = new Reply();
        center.Handle(Event("claude", """
            {"hook_event_name":"PermissionRequest","session_id":"a","tool_name":"Bash","tool_input":{"command":"rm -rf build"},
             "permission_suggestions":[{"type":"addRules","rules":[{"toolName":"Bash"}]}]}
            """, reply));
        Assert.Empty(reply.Sent); // ничего не отвечено само
        Assert.Equal(1, asked);
        Assert.Equal(AgentState.Waiting, center.Summary.State);
        var permission = center.Permissions.Single();
        center.Decide(permission.Id, PermissionDecision.Always);
        var answer = JsonNode.Parse(reply.Sent.Single()!)!;
        Assert.Equal("allow", answer["hookSpecificOutput"]!["decision"]!["behavior"]!.GetValue<string>());
        Assert.NotNull(answer["hookSpecificOutput"]!["decision"]!["updatedPermissions"]);
        Assert.Empty(center.Permissions);
    }

    [Fact]
    public void DenyAndTerminalOnlyTools()
    {
        var center = new AgentCenter(() => _now);
        var reply = new Reply();
        center.Handle(Event("codex", """{"hook_event_name":"PermissionRequest","session_id":"c","tool_name":"Bash","tool_input":{}}""", reply));
        center.Decide(center.Permissions.Single().Id, PermissionDecision.Deny);
        Assert.Contains("Отклонено в Visor", reply.Sent.Single());

        var question = new Reply();
        center.Handle(Event("claude", """{"hook_event_name":"PermissionRequest","session_id":"q","tool_name":"AskUserQuestion"}""", question));
        Assert.Equal([null], question.Sent);
        Assert.Empty(center.Permissions);
    }

    [Fact]
    public void AnsweredInTerminalDropsTheCard()
    {
        var center = new AgentCenter(() => _now);
        var reply = new Reply();
        center.Handle(Event("claude", """{"hook_event_name":"PermissionRequest","session_id":"a","tool_name":"Edit","tool_input":{"file_path":"C:\\x\\Island.cs"}}""", reply));
        Assert.Equal("Edit · Island.cs", center.Permissions[0].Summary);
        center.Handle(Event("claude", """{"hook_event_name":"PostToolUse","session_id":"a","tool_name":"Edit"}"""));
        Assert.Empty(center.Permissions);
        Assert.Equal([null], reply.Sent);
    }

    [Fact]
    public void StatusLineBringsLimits()
    {
        var center = new AgentCenter(() => _now);
        var reset = _now.AddHours(2).ToUnixTimeSeconds();
        center.Handle(Event("claude-status", "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":42,\"resets_at\":" + reset + "},\"seven_day\":{\"used_percentage\":18.4,\"resets_at\":" + (reset + 86400) + "}}}"));
        var usage = center.Usage[AgentKind.Claude];
        Assert.Equal(42, usage.FiveHour!.UsedPct);
        Assert.Equal("5ч 42% · н 18%", usage.PillText(_now));
        Assert.Equal([AgentKind.Claude], center.UsageAgents);
        // После сброса окно пустое.
        Assert.Equal(0, usage.FiveHour.EffectivePct(_now.AddHours(3)));
    }

    [Fact]
    public void ClaudeOAuthUsageAndCredentials()
    {
        var usage = ClaudeUsage.Parse("""
            {"five_hour":{"utilization":12.5,"resets_at":"2026-12-11T12:00:00.123456+00:00"},"seven_day":{"utilization":60,"resets_at":null},
             "limits":[{"kind":"weekly_scoped","percent":30,"scope":{"model":{"display_name":"Fable"}},"resets_at":"2026-12-15T00:00:00Z"}]}
            """, _now)!;
        Assert.Equal(12.5, usage.FiveHour!.UsedPct);
        Assert.Equal(_now.AddDays(7), usage.SevenDay!.ResetsAt);
        Assert.Equal("Fable", usage.Models!.Single().Name);
        var creds = ClaudeUsage.ParseCredentials("""{"claudeAiOauth":{"accessToken":"tok","expiresAt":1800000000000}}""")!;
        Assert.Equal("tok", creds.Value.Token);
        Assert.Null(ClaudeUsage.ParseCredentials("{}"));
    }

    [Fact]
    public void CodexLimits()
    {
        var result = JsonNode.Parse("""
            {"rateLimits":{"primary":{"usedPercent":12,"resetsAt":1800000000,"windowDurationMins":300},"secondary":{"usedPercent":86,"resetsAt":1800100000,"windowDurationMins":10080}},
             "rateLimitsByLimitId":{"codex":{},"gpt-5":{"limitName":"GPT-5","primary":{"usedPercent":40,"resetsAt":1800000000}}}}
            """)!.AsObject();
        var usage = PlanParser.Codex(result, _now)!;
        Assert.Equal(12, usage.FiveHour!.UsedPct);
        Assert.Equal(86, usage.SevenDay!.UsedPct);
        Assert.Equal("GPT-5", usage.Models!.Single().Name);
    }

    [Fact]
    public void SessionFilesAreFoundAndDropped()
    {
        var dir = Path.Combine(_home, "sessions");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "123.json"), """{"pid":123,"sessionId":"s1","cwd":"C:\\code\\site","name":"Сайт","status":"busy","updatedAt":1800000000000}""");
        File.WriteAllText(Path.Combine(dir, "notes.json"), "{}");
        var center = new AgentCenter(() => _now);
        center.Rescan(ClaudeSessionFiles.Scan(dir, pid => pid == 123));
        Assert.Equal("Сайт", center.Sessions["claude:s1"].Project);
        Assert.Equal(SessionState.Working, center.Sessions["claude:s1"].State);
        center.Rescan(ClaudeSessionFiles.Scan(dir, _ => false));
        Assert.Empty(center.Sessions);
    }

    [Fact]
    public void InstallerAddsOnlyOursAndKeepsForeignHooks()
    {
        var path = AgentTarget.Claude.FilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            {
              "model": "opus",
              "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "say done" } ] } ] }
            }
            """);
        var plan = AgentInstaller.Plan(AgentTarget.Claude, install: true);
        Assert.False(plan.IsNoop);
        Assert.Contains(plan.Diff, d => d.Added && d.Text.Contains("visor-hook.ps1"));
        var backup = AgentInstaller.Apply(plan);
        Assert.NotNull(backup);
        Assert.True(File.Exists(backup));
        Assert.True(File.Exists(VisorPaths.RelayPath));
        Assert.True(AgentInstaller.IsInstalled(AgentTarget.Claude));
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("opus", root["model"]!.GetValue<string>());
        var stop = root["hooks"]!["Stop"]!.AsArray();
        Assert.Equal(2, stop.Count);
        Assert.Equal("say done", stop[0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Contains("claude 3", stop[1]!["hooks"]![0]!["command"]!.GetValue<string>());
        // Вопросы и разрешения: хук живёт час, в терминале ретранслятор ждёт 118 с, в приложении Claude 3590 с.
        var permission = root["hooks"]!["PermissionRequest"]![0]!["hooks"]![0]!;
        Assert.Equal(3600, permission["timeout"]!.GetValue<int>());
        Assert.EndsWith("claude 118 3590", permission["command"]!.GetValue<string>());

        // Повторная установка ничего не меняет.
        Assert.True(AgentInstaller.Plan(AgentTarget.Claude, install: true).IsNoop);

        var remove = AgentInstaller.Plan(AgentTarget.Claude, install: false);
        AgentInstaller.Apply(remove);
        Assert.False(AgentInstaller.IsInstalled(AgentTarget.Claude));
        root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("say done", root["hooks"]!["Stop"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Null(root["hooks"]!["PreToolUse"]);
    }

    [Fact]
    public void QuestionFromClaudeAppWaitsAboutAnHourInTheIsland()
    {
        // 17.12: два вопроса в приложении Claude, карточка в острове пропала через 110 секунд на середине ответа,
        // и ответ из острова до Claude не дошёл. Теперь ретранслятор сообщает, сколько ждёт, и карточка живёт столько же.
        var center = new AgentCenter(() => _now);
        const string ask = """{"hook_event_name":"PermissionRequest","session_id":"d","tool_name":"AskUserQuestion","tool_input":{"questions":[{"question":"Что менять?","header":"Что","multiSelect":true,"options":[{"label":"Постройки","description":""}]}]}}""";
        var desktop = new Reply();
        center.Handle(new HookRequest("claude", ask, desktop, Wait: 3590));
        Assert.Equal(TimeSpan.FromSeconds(3582), center.Permissions.Single().WaitLimit);
        _now = _now.AddMinutes(30);
        center.ExpireOld();
        Assert.Single(center.Permissions);
        Assert.Empty(desktop.Sent);
        _now = _now.AddMinutes(30);
        center.ExpireOld();
        Assert.Empty(center.Permissions);
        Assert.Equal([null], desktop.Sent);

        // Терминал и старый ретранслятор без «wait»: как раньше, 110 секунд.
        Assert.Equal(TimeSpan.FromSeconds(110), AgentCenter.WaitLimitFor(118));
        Assert.Equal(TimeSpan.FromSeconds(110), AgentCenter.WaitLimitFor(null));
        Assert.Equal(TimeSpan.FromSeconds(10), AgentCenter.WaitLimitFor(3));
    }

    [Fact]
    public void RelayWaitsLongerOnlyInTheClaudeApp()
    {
        var script = HookRelay.Script("visor-test");
        Assert.Contains("[int]$DesktopWait = 0", script);
        Assert.Contains("$env:CLAUDE_CODE_ENTRYPOINT -eq 'claude-desktop'", script);
        Assert.Contains("'\",\"wait\":' + $Wait + '}'", script);
    }

    [Fact]
    public void UpgradeTouchesOnlyVisorLinesAndKeepsHookOrder()
    {
        // Хуки, подключённые прежней версией (тайм-аут 120, без ожидания для приложения), а после них чужие.
        var path = AgentTarget.Claude.FilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var relay = HookRelay.Command(VisorPaths.RelayPath, "claude", "3");
        var ask = HookRelay.Command(VisorPaths.RelayPath, "claude", "118");
        var old = new JsonObject { ["hooks"] = new JsonObject() };
        foreach (var ev in AgentTarget.Claude.Events())
        {
            var command = ev.Name == "PermissionRequest" ? ask : relay;
            var groups = new JsonArray(new JsonObject { ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = ev.Name == "PermissionRequest" ? 120 : 10 }) });
            if (ev.Name is "Stop" or "PostToolUse") groups.Add(new JsonObject { ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = "say done" }) });
            old["hooks"]![ev.Name] = groups;
        }
        File.WriteAllText(path, old.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        var plan = AgentInstaller.UpgradePlan(AgentTarget.Claude);
        Assert.NotNull(plan);
        Assert.Equal(4, plan!.Diff.Count);
        Assert.True(AgentInstaller.UpgradeInstalled(AgentTarget.Claude));
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        // Чужие хуки остались после наших, на своих местах.
        Assert.Equal("say done", root["hooks"]!["Stop"]![1]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Equal(3600, root["hooks"]!["PermissionRequest"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>());
        Assert.Null(AgentInstaller.UpgradePlan(AgentTarget.Claude));

        // Файл правили руками так, что меняются не только наши строки: не трогаем.
        var edited = JsonNode.Parse(File.ReadAllText(path))!;
        edited["hooks"]!["PermissionRequest"]![0]!["hooks"]![0]!["timeout"] = 120;
        edited["hooks"]!["PermissionRequest"]![0]!["matcher"] = "Bash";
        File.WriteAllText(path, edited.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Assert.Null(AgentInstaller.UpgradePlan(AgentTarget.Claude));
        Assert.False(AgentInstaller.UpgradeInstalled(AgentTarget.Claude));
    }

    [Fact]
    public void InstallerRefusesBrokenOrChangedFiles()
    {
        var path = AgentTarget.Codex.FilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");
        Assert.Throws<SafeJsonFile.Failure>(() => AgentInstaller.Plan(AgentTarget.Codex, install: true));
        Assert.Equal("{ not json", File.ReadAllText(path));

        File.WriteAllText(path, "{}");
        var plan = AgentInstaller.Plan(AgentTarget.Codex, install: true);
        File.WriteAllText(path, "{\"x\":1}");
        var e = Assert.Throws<SafeJsonFile.Failure>(() => AgentInstaller.Apply(plan));
        Assert.Contains("изменился", e.Message);
        Assert.Equal("{\"x\":1}", File.ReadAllText(path));
    }

    [Fact]
    public void GeminiTimeoutsInMilliseconds()
    {
        var plan = AgentInstaller.Plan(AgentTarget.Gemini, install: true);
        var root = JsonNode.Parse(Encoding.UTF8.GetString(plan.After))!;
        Assert.Equal(10000, root["hooks"]!["BeforeTool"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>());
        Assert.Equal("*", root["hooks"]!["BeforeTool"]![0]!["matcher"]!.GetValue<string>());
    }

    [Fact]
    public void LimitsKeepsPreviousStatusLine()
    {
        var path = AgentTarget.Claude.FilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"statusLine":{"type":"command","command":"my-status","padding":1}}""");
        var plan = AgentInstaller.Plan(AgentTarget.Claude, true, InstallFeature.Limits);
        Assert.Equal("my-status", plan.PreviousStatusLine);
        AgentInstaller.Apply(plan);
        Assert.True(AgentInstaller.IsInstalled(AgentTarget.Claude, InstallFeature.Limits));
        Assert.Equal("my-status", File.ReadAllText(VisorPaths.PreviousStatusLinePath));
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(1, root["statusLine"]!["padding"]!.GetValue<int>());

        var undo = AgentInstaller.Plan(AgentTarget.Claude, false, InstallFeature.Limits);
        Assert.True(undo.RestoresPrevious);
        AgentInstaller.Apply(undo);
        Assert.Equal("my-status", JsonNode.Parse(File.ReadAllText(path))!["statusLine"]!["command"]!.GetValue<string>());
    }

    [Fact]
    public void RelayScriptsTalkToTheRightPipe()
    {
        Assert.Contains("'visor-test'", HookRelay.Script("visor-test"));
        Assert.Contains("exit 0", HookRelay.Script("visor-test"));
        Assert.Contains("claude-status", HookRelay.StatusScript("visor-test"));
        Assert.Contains("/Visor/bin/visor-hook.ps1", HookRelay.Command("C:\\Users\\u\\AppData\\Roaming\\Visor\\bin\\visor-hook.ps1", "claude", "3"));
    }

    [Fact]
    public void PlanStyleTexts()
    {
        Assert.Equal("сброс через 2 ч 10 мин", PlanStyle.Reset(_now.AddMinutes(130), _now));
        Assert.Equal("сброс через 4 д 3 ч", PlanStyle.Reset(_now.AddHours(99), _now));
        Assert.Equal("уже сброшено", PlanStyle.Reset(_now.AddMinutes(-1), _now));
        Assert.Null(PlanStyle.Age(_now.AddMinutes(-5), _now));
        Assert.Equal("25 мин назад", PlanStyle.Age(_now.AddMinutes(-25), _now));
        Assert.Equal("#FF6B6B", PlanStyle.Color(95));
    }
}
