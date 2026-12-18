using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

public enum AgentKind { Claude, Codex, Gemini, Qwen, Custom }

/// <summary>Цвет точки: что сейчас с агентом.</summary>
public enum AgentState { Idle, Working, Waiting, Done, Error }

public enum SessionState { Working, Waiting, Done, Error }

public static class AgentInfo
{
    public static readonly AgentKind[] All = [AgentKind.Claude, AgentKind.Codex, AgentKind.Gemini, AgentKind.Qwen, AgentKind.Custom];

    public static string Key(this AgentKind a) => a.ToString().ToLowerInvariant();

    public static AgentKind? Parse(string raw) => All.Cast<AgentKind?>().FirstOrDefault(a => a!.Value.Key() == raw);

    public static string Name(this AgentKind a) => a switch
    {
        AgentKind.Claude => "Claude Code",
        AgentKind.Codex => "Codex",
        AgentKind.Gemini => "Gemini CLI",
        AgentKind.Qwen => "Qwen Code",
        _ => "Другой агент",
    };

    /// <summary>Цвет агента, #RRGGBB.</summary>
    public static string Color(this AgentKind a) => a switch
    {
        AgentKind.Claude => "#D98F6B",
        AgentKind.Codex => "#80D1C2",
        AgentKind.Gemini => "#8CA6FA",
        AgentKind.Qwen => "#B88CF2",
        _ => "#B3B3B3",
    };

    public static string Color(this AgentState s) => s switch
    {
        AgentState.Working => "#70B0FF",
        AgentState.Waiting => "#FFB554",
        AgentState.Done => "#5ED499",
        AgentState.Error => "#FF6B6B",
        _ => "#737373",
    };

    public static AgentState ToAgentState(this SessionState s) => s switch
    {
        SessionState.Working => AgentState.Working,
        SessionState.Waiting => AgentState.Waiting,
        SessionState.Done => AgentState.Done,
        _ => AgentState.Error,
    };

    public static string Title(this SessionState s) => s switch
    {
        SessionState.Working => "работает",
        SessionState.Waiting => "ждёт вас",
        SessionState.Done => "готово",
        _ => "ошибка",
    };

    /// <summary>Названия событий у разных агентов приводятся к общим: Gemini CLI зовёт их BeforeTool, AfterTool, BeforeAgent, AfterAgent.</summary>
    public static string CanonicalEvent(string name) => name switch
    {
        "BeforeTool" => "PreToolUse",
        "AfterTool" => "PostToolUse",
        "BeforeAgent" => "UserPromptSubmit",
        "AfterAgent" => "Stop",
        _ => name,
    };

    /// <summary>«4:07», «1:02:15».</summary>
    public static string RunTime(DateTimeOffset since, DateTimeOffset now)
    {
        var s = Math.Max(0, (int)(now - since).TotalSeconds);
        return s >= 3600
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", s / 3600, s % 3600 / 60, s % 60)
            : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", s / 60, s % 60);
    }
}

/// <summary>Карточка, на которую отвечают только в самом приложении Claude: «Начать в отдельной сессии?»
/// или доступ к компьютеру (computer-use), на который Claude Code не принимает ответ хука.</summary>
public enum OfferKind { Session, Access }

public sealed class AgentSession
{
    public required string Id { get; init; }
    public required AgentKind Agent { get; init; }
    public string Cwd { get; set; } = "";
    public SessionState State { get; set; }
    public string? Tool { get; set; }
    public DateTimeOffset Updated { get; set; }
    public DateTimeOffset? WorkingSince { get; set; }
    /// <summary>Название сессии, которое дал ей Claude Code. Известно только у найденных по файлам.</summary>
    public string? Name { get; set; }
    /// <summary>Найдена по файлу процесса, а не по событиям хуков.</summary>
    public bool Discovered { get; set; }
    /// <summary>Итог последнего задания: файлы, строки, тесты. Появляется, когда агент закончил.</summary>
    public AgentReport? Report { get; set; }
    /// <summary>Приложение Claude показало карточку «Начать в отдельной сессии?» с этой задачей и ждёт клика.</summary>
    public string? Offer { get; set; }
    public OfferKind OfferKind { get; set; } = OfferKind.Session;

    public string Project
    {
        get
        {
            if (!string.IsNullOrEmpty(Name)) return Name;
            var folder = Cwd.TrimEnd('/', '\\').Split('/', '\\').LastOrDefault() ?? "";
            return folder.Length == 0 ? "сессия" : folder;
        }
    }
}

/// <summary>Ответ агенту. Отправляется ровно один раз.</summary>
public interface IHookReply
{
    /// <summary>Строка уходит агенту как есть. null значит «ничего не отвечать»: агент спросит сам, в терминале.</summary>
    void Send(string? line);
}

public sealed class NoReply : IHookReply
{
    public static readonly NoReply Instance = new();
    public void Send(string? line) { }
}

/// <param name="Wait">Сколько секунд ретранслятор ждёт ответа. null: старый ретранслятор, который этого не сообщал.</param>
public sealed record HookRequest(string Agent, string Body, IHookReply Reply, int? Wait = null);

public sealed class AgentPermission
{
    public Guid Id { get; } = Guid.NewGuid();
    public required string SessionKey { get; init; }
    public required AgentKind Agent { get; init; }
    public required string Tool { get; init; }
    public required string Summary { get; init; }
    /// <summary>Правила, которые агент предлагает запомнить при «Всегда».</summary>
    public JsonNode? Suggestions { get; init; }
    public required IHookReply Reply { get; init; }
    public DateTimeOffset Created { get; init; }
    /// <summary>Сколько карточка ждёт ответа в острове; потом хук отвечает пусто и спрашивает сам агент.</summary>
    public TimeSpan WaitLimit { get; init; } = TimeSpan.FromSeconds(110);
    /// <summary>Вопросы агента с вариантами (AskUserQuestion). Пусто у обычного разрешения.</summary>
    public List<AgentQuestion> Questions { get; init; } = [];
    /// <summary>План, который агент просит принять (ExitPlanMode).</summary>
    public string? Plan { get; init; }
    /// <summary>Исходные параметры инструмента: ответ на вопрос или план обязан вернуть их целиком.</summary>
    public JsonObject? Input { get; init; }
}

/// <summary>Один вопрос агента (AskUserQuestion): короткий заголовок, текст и варианты ответа.</summary>
public sealed record AgentQuestion(string Question, string Header, List<AgentQuestion.Option> Options, bool MultiSelect)
{
    public sealed record Option(string Label, string Detail);
}

public enum PermissionDecision { Allow, Always, Deny }

public readonly record struct AgentSummary(AgentKind Agent, AgentState State);

/// <summary>Всё, что приложение знает об агентах: сессии, их состояния и ждущие запросы прав.
/// Ничего не разрешается само: ответ уходит агенту только после явного нажатия кнопки.</summary>
public sealed class AgentCenter
{
    public static readonly TimeSpan DoneLifetime = TimeSpan.FromSeconds(120);
    private const int MaxPending = 5;

    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, AgentSession> _sessions = new();
    private readonly List<AgentPermission> _permissions = new();

    public AgentCenter(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public IReadOnlyDictionary<string, AgentSession> Sessions => _sessions;
    public IReadOnlyList<AgentPermission> Permissions => _permissions;
    public Dictionary<AgentKind, PlanUsage> Usage { get; } = new();

    /// <summary>Звук события (готово, нужен ответ, ошибка).</summary>
    public event Action<SoundEvent>? Sound;
    /// <summary>Агент ждёт ответа на запрос прав: остров раскрывается.</summary>
    public event Action? NeedsAnswer;
    public event Action? Changed;
    /// <summary>Агент закончил задание (сессия, путь к журналу): приложение считает отчёт и шлёт итог в Telegram.</summary>
    public event Action<AgentSession, string?>? Finished;
    /// <summary>Новый запрос разрешения (для Telegram).</summary>
    public event Action<AgentPermission, string>? PermissionAdded;
    /// <summary>Задание закончилось, упало или прервано: сколько секунд агент работал (для итогов дня).</summary>
    public event Action<int, DateTimeOffset>? Worked;
    /// <summary>Следующее задание ушло агенту.</summary>
    public event Action<AgentSession, string>? TaskSent;

    private readonly Dictionary<string, string> _queued = new();

    /// <summary>Следующее задание для занятой сессии: уходит агенту, когда он закончит.</summary>
    public IReadOnlyDictionary<string, string> QueuedTasks => _queued;

    public void QueueTask(string text, string key)
    {
        var clean = NextTask.Clean(text);
        if (clean.Length == 0) _queued.Remove(key); else _queued[key] = clean;
        Changed?.Invoke();
    }

    public void CancelTask(string key)
    {
        if (_queued.Remove(key)) Changed?.Invoke();
    }

    private bool IsLit(AgentSession s) => s.State is SessionState.Working or SessionState.Waiting || _clock() - s.Updated < DoneLifetime;

    /// <summary>Сессии, которые ещё должны гореть на острове, свежие сверху.</summary>
    public List<AgentSession> LitSessions => _sessions.Values.Where(IsLit).OrderByDescending(s => s.Updated).ToList();

    /// <summary>Сессия, у которой в приложении Claude ждёт карточка «Начать в отдельной сессии?».</summary>
    public AgentSession? OfferSession => LitSessions.FirstOrDefault(s => s.Offer != null);

    public List<AgentSession> OrderedSessions => _sessions.Values.OrderByDescending(s => s.Updated).ToList();

    public AgentSummary Summary
    {
        get
        {
            if (_permissions.Count > 0) return new(_permissions[0].Agent, AgentState.Waiting);
            var pick = FocusSession;
            return pick == null ? new(AgentKind.Claude, AgentState.Idle) : new(pick.Agent, pick.State.ToAgentState());
        }
    }

    /// <summary>Сессия, о которой говорит таблетка.</summary>
    public AgentSession? FocusSession
    {
        get
        {
            var lit = LitSessions;
            return lit.FirstOrDefault(s => s.State == SessionState.Waiting) ?? lit.FirstOrDefault(s => s.State == SessionState.Working) ?? lit.FirstOrDefault();
        }
    }

    public List<AgentKind> UsageAgents => AgentInfo.All.Where(a => Usage.TryGetValue(a, out var u) && u.DominantPct(_clock()) != null).ToList();

    public void SetUsage(AgentKind agent, PlanUsage value)
    {
        // Строка состояния Claude Code про модели не знает: лимит модели из прежнего ответа Anthropic остаётся.
        if (value.Models == null && Usage.TryGetValue(agent, out var old)) value = value with { Models = old.Models };
        Usage[agent] = value;
        Changed?.Invoke();
    }

    /// <summary>Сессии без вестей полчаса убираются: терминал могли закрыть без SessionEnd.</summary>
    public void Prune()
    {
        var cutoff = _clock().AddMinutes(-30);
        foreach (var key in _sessions.Where(p => p.Value.Updated < cutoff && p.Value.State != SessionState.Waiting && !p.Value.Discovered)
                     .Select(p => p.Key).ToList())
            _sessions.Remove(key);
        Changed?.Invoke();
    }

    /// <summary>Подхватывает живые сессии Claude Code по файлам процессов.</summary>
    public void Rescan(IEnumerable<ClaudeSessionEntry> found)
    {
        var seen = new HashSet<string>();
        foreach (var entry in found)
        {
            var key = "claude:" + entry.SessionId;
            seen.Add(key);
            if (_sessions.TryGetValue(key, out var existing) && !existing.Discovered)
            {
                if (existing.Name == null && entry.Name.Length > 0) existing.Name = entry.Name;
                continue;
            }
            var isNew = existing == null;
            var session = existing ?? new AgentSession { Id = key, Agent = AgentKind.Claude, Cwd = entry.Cwd, State = SessionState.Done, Updated = entry.Updated };
            session.Cwd = entry.Cwd;
            session.Name = entry.Name.Length == 0 ? null : entry.Name;
            session.Discovered = true;
            var state = entry.Status == "busy" ? SessionState.Working : SessionState.Done;
            if (session.State != state || isNew)
            {
                session.State = state;
                session.Updated = entry.Updated;
                session.WorkingSince = state == SessionState.Working ? entry.Updated : null;
            }
            _sessions[key] = session;
        }
        foreach (var key in _sessions.Where(p => p.Value.Discovered && !seen.Contains(p.Key)).Select(p => p.Key).ToList())
            _sessions.Remove(key);
        Changed?.Invoke();
    }

    // События

    public void Handle(HookRequest request)
    {
        JsonObject? obj;
        try { obj = JsonNode.Parse(request.Body) as JsonObject; } catch (JsonException) { obj = null; }

        // Строка состояния Claude Code присылает лимиты плана, это не событие сессии.
        if (request.Agent == "claude-status")
        {
            if (obj != null && PlanParser.Claude(obj, _clock()) is { } parsed) SetUsage(AgentKind.Claude, parsed);
            request.Reply.Send(null);
            return;
        }
        if (obj == null)
        {
            request.Reply.Send(null);
            return;
        }
        var agent = AgentInfo.Parse(request.Agent) ?? AgentKind.Claude;
        var ev = AgentInfo.CanonicalEvent(Str(obj, "hook_event_name"));
        var sessionId = Str(obj, "session_id", "default");
        var key = agent.Key() + ":" + sessionId;
        var tool = Str(obj, "tool_name");
        var input = obj["tool_input"] as JsonObject ?? new JsonObject();
        var now = _clock();

        if (!_sessions.TryGetValue(key, out var session))
            session = new AgentSession { Id = key, Agent = agent, Cwd = Str(obj, "cwd"), State = SessionState.Done, Updated = now };
        var cwd = Str(obj, "cwd");
        if (cwd.Length > 0) session.Cwd = cwd;
        session.Discovered = false; // события хуков точнее файлов процесса
        session.Updated = now;
        var before = session.State;
        // Время работы агента копится в итогах дня, когда задание закончилось, упало или его прервали.
        if (ev is "Stop" or "StopFailure" or "Interrupt" && session.WorkingSince is { } since)
            Worked?.Invoke(Math.Max(0, (int)(now - since).TotalSeconds), now);

        switch (ev)
        {
            case "SessionStart":
                session.State = SessionState.Done;
                break;
            case "UserPromptSubmit":
                session.State = SessionState.Working;
                session.WorkingSince = now;
                session.Tool = null;
                session.Report = null;
                session.Offer = null;
                DropPermissions(key);
                break;
            case "PreToolUse":
                if (SessionOffer(tool, input) is { } offer)
                {
                    // Карточку рисует само приложение Claude и ждёт клика. Хука прав на неё нет,
                    // поэтому сессия «ждёт вас» уже с этого события, а не «работает».
                    session.Offer = offer;
                    session.OfferKind = OfferKind.Session;
                    session.State = SessionState.Waiting;
                    session.Tool = null;
                    _sessions[key] = session;
                    if (before != SessionState.Waiting) Sound?.Invoke(SoundEvent.Approval);
                    NeedsAnswer?.Invoke();
                    request.Reply.Send(null);
                    Changed?.Invoke();
                    return;
                }
                session.Offer = null;
                if (!HasPermission(key))
                {
                    session.State = SessionState.Working;
                    session.WorkingSince ??= now;
                }
                session.Tool = Describe(tool, input);
                break;
            case "PostToolUse":
                // Ответили в терминале или разрешили заранее: карточка в острове больше не нужна.
                session.Offer = null;
                DropPermissions(key, tool);
                if (!HasPermission(key)) session.State = SessionState.Working;
                break;
            case "PermissionRequest":
                if (AppOnlyAccess(tool, input) is { } access)
                {
                    // Доступ к компьютеру Claude Code разрешает только по клику человека в самом приложении:
                    // «Разрешить» из острова он молча пропустил бы. Остров показывает, что Claude ждёт, и отпускает хук.
                    session.Offer = access;
                    session.OfferKind = OfferKind.Access;
                    session.State = SessionState.Waiting;
                    session.Tool = null;
                    _sessions[key] = session;
                    if (before != SessionState.Waiting) Sound?.Invoke(SoundEvent.Approval);
                    NeedsAnswer?.Invoke();
                    request.Reply.Send(null);
                    Changed?.Invoke();
                    return;
                }
                session.State = SessionState.Waiting;
                _sessions[key] = session;
                HandlePermission(obj, key, agent, tool, input, request);
                if (before != SessionState.Waiting) Sound?.Invoke(SoundEvent.Approval);
                Changed?.Invoke();
                return;
            case "Notification":
                var type = Str(obj, "notification_type");
                var message = Str(obj, "message").ToLowerInvariant();
                if (type != "idle_prompt" && !message.Contains("waiting for your input"))
                {
                    session.State = SessionState.Waiting;
                    if (before != SessionState.Waiting) Sound?.Invoke(SoundEvent.Approval);
                }
                break;
            case "Stop":
                session.Offer = null;
                DropPermissions(key);
                // Задание из очереди уходит в ответе хука Stop: Claude Code не останавливается и берётся за него.
                if (agent == AgentKind.Claude && _queued.Remove(key, out var task))
                {
                    session.State = SessionState.Working;
                    session.WorkingSince = now;
                    session.Tool = null;
                    session.Report = null;
                    _sessions[key] = session;
                    request.Reply.Send(StopOutput(task));
                    TaskSent?.Invoke(session, task);
                    Changed?.Invoke();
                    return;
                }
                session.State = SessionState.Done;
                session.WorkingSince = null;
                session.Tool = null;
                if (before is SessionState.Working or SessionState.Waiting)
                {
                    Sound?.Invoke(SoundEvent.Finish);
                    _sessions[key] = session;
                    Finished?.Invoke(session, obj["transcript_path"] is JsonValue tp && tp.TryGetValue<string>(out var path) ? path : null);
                }
                break;
            case "StopFailure":
                session.State = SessionState.Error;
                session.WorkingSince = null;
                session.Offer = null;
                DropPermissions(key);
                Sound?.Invoke(SoundEvent.Error);
                break;
            case "Interrupt":
                session.State = SessionState.Done;
                session.WorkingSince = null;
                session.Offer = null;
                DropPermissions(key);
                break;
            case "SessionEnd":
                DropPermissions(key);
                _queued.Remove(key);
                _sessions.Remove(key);
                request.Reply.Send(null);
                Changed?.Invoke();
                return;
        }
        _sessions[key] = session;
        request.Reply.Send(null);
        Changed?.Invoke();
    }

    private static string Str(JsonObject obj, string key, string fallback = "") =>
        obj[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : fallback;

    // Запросы прав

    private void HandlePermission(JsonObject obj, string key, AgentKind agent, string tool, JsonObject input, HookRequest request)
    {
        // Вопрос агента и план отвечаются из острова: хук возвращает allow и updatedInput с ответом
        // (так описано в справке по хукам Claude Code). Вопрос без вариантов или пустой план показать нечем:
        // тогда, как и раньше, агент спрашивает в терминале.
        var questions = tool == "AskUserQuestion" ? Questions(input) : [];
        var plan = tool == "ExitPlanMode" && input["plan"] is JsonValue pv && pv.TryGetValue<string>(out var p) && p.Length > 0 ? p : null;
        var asksUser = tool is "AskUserQuestion" or "ExitPlanMode";
        if (_permissions.Count >= MaxPending || asksUser && questions.Count == 0 && plan == null)
        {
            request.Reply.Send(null);
            return;
        }
        var permission = new AgentPermission
        {
            SessionKey = key, Agent = agent, Tool = tool, Summary = Describe(tool, input),
            Suggestions = obj["permission_suggestions"]?.DeepClone(), Reply = request.Reply, Created = _clock(), WaitLimit = WaitLimitFor(request.Wait),
            Questions = questions, Plan = plan, Input = asksUser ? input.DeepClone() as JsonObject : null,
        };
        _permissions.Add(permission);
        NeedsAnswer?.Invoke();
        PermissionAdded?.Invoke(permission, _sessions.TryGetValue(key, out var s) ? s.Project : "");
    }

    public void Decide(Guid id, PermissionDecision decision)
    {
        if (_permissions.FirstOrDefault(p => p.Id == id) is { } permission) Finish(id, HookOutput(permission, decision));
    }

    /// <summary>Ответ на вопросы агента: «текст вопроса → выбранный вариант».</summary>
    public void Answer(Guid id, Dictionary<string, string> answers)
    {
        if (_permissions.FirstOrDefault(p => p.Id == id) is { } permission) Finish(id, AnswerOutput(permission.Input, answers));
    }

    public void AcceptPlan(Guid id)
    {
        if (_permissions.FirstOrDefault(p => p.Id == id) is { } permission) Finish(id, PlanOutput(permission.Input));
    }

    /// <summary>Ответить в терминале: хук отвечает пусто, и Claude Code сам показывает свой вопрос в окне агента.</summary>
    public AgentSession? AnswerInTerminal(Guid id)
    {
        var session = _permissions.FirstOrDefault(p => p.Id == id) is { } p && _sessions.TryGetValue(p.SessionKey, out var s) ? s : null;
        Finish(id, null, working: false);
        return session;
    }

    private void Finish(Guid id, string? output, bool working = true)
    {
        var index = _permissions.FindIndex(p => p.Id == id);
        if (index < 0) return;
        var permission = _permissions[index];
        _permissions.RemoveAt(index);
        permission.Reply.Send(output);
        if (working && _sessions.TryGetValue(permission.SessionKey, out var session))
        {
            session.State = SessionState.Working;
            session.Updated = _clock();
        }
        Changed?.Invoke();
    }

    /// <summary>Не дождались ответа: агент сам спросит в терминале.</summary>
    public void Expire(Guid id)
    {
        var index = _permissions.FindIndex(p => p.Id == id);
        if (index < 0) return;
        var permission = _permissions[index];
        _permissions.RemoveAt(index);
        permission.Reply.Send(null);
        Changed?.Invoke();
    }

    /// <summary>Сколько карточка ждёт ответа: на 8 секунд меньше, чем ждёт ретранслятор, чтобы пустой ответ успел дойти.
    /// В приложении Claude ретранслятор ждёт до часа: раньше там карточка пропадала через 110 секунд, на середине ответа,
    /// и ответ из острова уже не доходил. Старый ретранслятор ждёт не больше 118 секунд: 110.</summary>
    public static TimeSpan WaitLimitFor(int? relayWait) => TimeSpan.FromSeconds(relayWait is { } w ? Math.Max(10, w - 8) : 110);

    /// <summary>Не дождались ответа: агент сам спросит в терминале или в приложении.</summary>
    public void ExpireOld()
    {
        foreach (var p in _permissions.Where(p => _clock() - p.Created > p.WaitLimit).ToList()) Expire(p.Id);
    }

    private bool HasPermission(string key) => _permissions.Any(p => p.SessionKey == key);

    private void DropPermissions(string key, string? tool = null)
    {
        var gone = _permissions.Where(p => p.SessionKey == key && (tool == null || p.Tool == tool)).ToList();
        foreach (var p in gone)
        {
            _permissions.Remove(p);
            p.Reply.Send(null);
        }
    }

    /// <summary>Ответ в формате хука PermissionRequest: его понимают и Claude Code, и Codex.</summary>
    public static string HookOutput(AgentPermission permission, PermissionDecision decision)
    {
        var verdict = new JsonObject();
        switch (decision)
        {
            case PermissionDecision.Allow:
                verdict["behavior"] = "allow";
                break;
            case PermissionDecision.Always:
                verdict["behavior"] = "allow";
                if (permission.Agent == AgentKind.Claude && permission.Suggestions != null)
                    verdict["updatedPermissions"] = permission.Suggestions.DeepClone();
                break;
            default:
                verdict["behavior"] = "deny";
                verdict["message"] = L.T("Отклонено в Visor");
                break;
        }
        var root = new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PermissionRequest", ["decision"] = verdict },
        };
        return root.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Вопросы из параметров AskUserQuestion. Вопрос без текста или без вариантов пропускается.</summary>
    public static List<AgentQuestion> Questions(JsonObject input)
    {
        var result = new List<AgentQuestion>();
        if (input["questions"] is not JsonArray list) return result;
        foreach (var raw in list.OfType<JsonObject>())
        {
            if (raw["question"] is not JsonValue q || !q.TryGetValue<string>(out var text) || text.Length == 0) continue;
            var options = new List<AgentQuestion.Option>();
            foreach (var option in (raw["options"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (option["label"] is not JsonValue l || !l.TryGetValue<string>(out var label) || label.Length == 0) continue;
                options.Add(new AgentQuestion.Option(label, option["description"] is JsonValue d && d.TryGetValue<string>(out var detail) ? detail : ""));
            }
            if (options.Count == 0) continue;
            var header = raw["header"] is JsonValue h && h.TryGetValue<string>(out var hs) ? hs : "";
            var multi = raw["multiSelect"] is JsonValue m && m.TryGetValue<bool>(out var mb) && mb;
            result.Add(new AgentQuestion(text, header, options, multi));
        }
        return result;
    }

    /// <summary>Несколько выбранных вариантов одного вопроса склеиваются через запятую, как просит справка.</summary>
    public static string Joined(IEnumerable<string> labels) => string.Join(", ", labels);

    /// <summary>Ответ хука на AskUserQuestion: allow и updatedInput с исходными вопросами и answers.</summary>
    public static string? AnswerOutput(JsonObject? input, Dictionary<string, string> answers)
    {
        if (input?.DeepClone() is not JsonObject updated || answers.Count == 0) return null;
        var map = new JsonObject();
        foreach (var (q, a) in answers) map[q] = a;
        updated["answers"] = map;
        return AllowOutput(updated);
    }

    /// <summary>Ответ хука на ExitPlanMode: план принят, параметры возвращаются как пришли.</summary>
    public static string? PlanOutput(JsonObject? input) => input?.DeepClone() is JsonObject updated ? AllowOutput(updated) : null;

    private static string AllowOutput(JsonObject updatedInput)
    {
        var root = new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PermissionRequest",
                ["decision"] = new JsonObject { ["behavior"] = "allow", ["updatedInput"] = updatedInput },
            },
        };
        return root.ToJsonString(Relaxed);
    }

    /// <summary>Ответ хука Stop с заданием из очереди: Claude Code продолжает работу и получает текст как указание.</summary>
    public static string StopOutput(string task)
    {
        var root = new JsonObject { ["decision"] = "block", ["reason"] = NextTask.Reason(task) };
        return root.ToJsonString(Relaxed);
    }

    /// <summary>Карточка «Начать в отдельной сессии?» приложения Claude: его инструмент start_session с initiation "offer".
    /// Возвращает название задачи. Запуск уже выбранной сессии (proposal_id) и запуск без вопроса карточки не показывают.</summary>
    public static string? SessionOffer(string tool, JsonObject input)
    {
        if (!tool.StartsWith("mcp__ccd_session", StringComparison.Ordinal) || !tool.EndsWith("__start_session", StringComparison.Ordinal)) return null;
        if (Str(input, "initiation") != "offer") return null;
        var title = Text.OneLine(Str(input, "title"), 120);
        return title.Length == 0 ? L.T("Новая задача") : title;
    }

    /// <summary>Запрос прав на инструмент computer-use. Claude Code не принимает на него ответ хука
    /// («allow rules, hooks and plugins cannot approve it»), отвечают только в приложении Claude.
    /// Возвращает, к чему просят доступ: программы и причину.</summary>
    public static string? AppOnlyAccess(string tool, JsonObject input)
    {
        const string prefix = "mcp__computer-use__";
        if (!tool.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var apps = input["apps"] is JsonArray list
            ? string.Join(", ", list.Select(a => a is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).Where(s => !string.IsNullOrEmpty(s)))
            : "";
        var reason = Text.OneLine(Str(input, "reason"), 120);
        return (apps.Length > 0, reason.Length > 0) switch
        {
            (true, true) => $"{apps}: {reason}",
            (true, false) => apps,
            (false, true) => reason,
            _ => tool[prefix.Length..],
        };
    }

    public static string Describe(string tool, JsonObject input)
    {
        string? S(string k) => input[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (S("command") is { } command) return tool + " · " + Text.OneLine(command);
        if ((S("file_path") ?? S("path")) is { } path) return tool + " · " + path.Replace('\\', '/').Split('/').Last();
        if (S("query") is { } query) return tool + " · " + Text.OneLine(query);
        return tool.Length == 0 ? "—" : tool;
    }
}

// Лимиты плана

public sealed record PlanWindow(double UsedPct, DateTimeOffset ResetsAt)
{
    /// <summary>После времени сброса окно пустое, даже если новых данных ещё нет.</summary>
    public double EffectivePct(DateTimeOffset now) => ResetsAt <= now ? 0 : UsedPct;
}

public sealed record ModelLimit(string Name, PlanWindow Window);

public sealed record PlanUsage(PlanWindow? FiveHour, PlanWindow? SevenDay, DateTimeOffset Updated, List<ModelLimit>? Models = null)
{
    public double? DominantPct(DateTimeOffset now)
    {
        var values = new[] { FiveHour, SevenDay }.Where(w => w != null).Select(w => w!.EffectivePct(now)).ToList();
        return values.Count == 0 ? null : values.Max();
    }

    /// <summary>«5ч 42% · н 18%» для таблетки.</summary>
    public string PillText(DateTimeOffset now)
    {
        var parts = new List<string>();
        if (FiveHour != null) parts.Add(L.T($"5ч {Math.Round(FiveHour.EffectivePct(now))}%"));
        if (SevenDay != null) parts.Add(L.T($"н {Math.Round(SevenDay.EffectivePct(now))}%"));
        foreach (var m in Models ?? []) parts.Add($"{m.Name} {Math.Round(m.Window.EffectivePct(now))}%");
        return string.Join(" · ", parts);
    }
}

public static class PlanStyle
{
    public static string Reset(DateTimeOffset date, DateTimeOffset now)
    {
        var seconds = (int)(date - now).TotalSeconds;
        if (seconds <= 0) return "уже сброшено";
        int days = seconds / 86400, hours = seconds % 86400 / 3600, minutes = seconds % 3600 / 60;
        if (days > 0) return L.T($"сброс через {days} д {hours} ч");
        if (hours > 0) return L.T($"сброс через {hours} ч {minutes} мин");
        return L.T($"сброс через {Math.Max(minutes, 1)} мин");
    }

    /// <summary>«25 мин назад» для цифр старше 10 минут.</summary>
    public static string? Age(DateTimeOffset updated, DateTimeOffset now)
    {
        var minutes = (int)((now - updated).TotalMinutes);
        if (minutes < 10) return null;
        if (minutes < 60) return L.T($"{minutes} мин назад");
        var hours = minutes / 60;
        return hours < 24 ? L.T($"{hours} ч назад") : L.T($"{hours / 24} д назад");
    }

    /// <summary>Белый, янтарный от 70 %, красный от 90 %.</summary>
    public static string Color(double pct) => pct >= 90 ? AgentState.Error.Color() : pct >= 70 ? AgentState.Waiting.Color() : "#FFFFFF";
}

public static class PlanParser
{
    private static double? Number(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }

    /// <summary>Claude Code кладёт лимиты в JSON строки состояния: rate_limits.five_hour и rate_limits.seven_day.</summary>
    public static PlanUsage? Claude(JsonObject payload, DateTimeOffset now)
    {
        if (payload["rate_limits"] is not JsonObject limits) return null;
        var five = Window(limits["five_hour"], now);
        var seven = Window(limits["seven_day"], now);
        return five == null && seven == null ? null : new PlanUsage(five, seven, now);
    }

    private static PlanWindow? Window(JsonNode? raw, DateTimeOffset now)
    {
        if (raw is not JsonObject dict || Number(dict["used_percentage"]) is not { } pct || pct is < 0 or > 200
            || Number(dict["resets_at"]) is not { } epoch || epoch <= 0
            // дальше 400 суток вперёд это скорее миллисекунды, чем секунды
            || epoch > now.ToUnixTimeSeconds() + 400 * 86400) return null;
        return new PlanWindow(Math.Min(100, pct), DateTimeOffset.FromUnixTimeMilliseconds((long)(epoch * 1000)));
    }

    /// <summary>Ответ account/rateLimits/read из codex app-server.</summary>
    public static PlanUsage? Codex(JsonObject result, DateTimeOffset now)
    {
        if (result["rateLimits"] is not JsonObject limits) return null;
        PlanWindow? five = null, seven = null;
        foreach (var key in new[] { "primary", "secondary" })
        {
            if (limits[key] is not JsonObject w || Number(w["usedPercent"]) is not { } pct || Number(w["resetsAt"]) is not { } resets) continue;
            var value = new PlanWindow(Math.Clamp(pct, 0, 100), DateTimeOffset.FromUnixTimeMilliseconds((long)(resets * 1000)));
            if (Number(w["windowDurationMins"]) is { } minutes && minutes <= 24 * 60) five = value; else seven = value;
        }
        List<ModelLimit>? models = null;
        if (result["rateLimitsByLimitId"] is JsonObject byId)
        {
            models = [];
            foreach (var (id, raw) in byId.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (raw is not JsonObject snapshot || id == "codex") continue;
                var windows = new[] { "primary", "secondary" }.Select(k => snapshot[k] as JsonObject)
                    .Where(w => w != null && Number(w["usedPercent"]) != null && Number(w["resetsAt"]) != null)
                    .Select(w => new PlanWindow(Math.Clamp(Number(w!["usedPercent"])!.Value, 0, 100),
                        DateTimeOffset.FromUnixTimeMilliseconds((long)(Number(w["resetsAt"])!.Value * 1000)))).ToList();
                if (windows.Count == 0) continue;
                var worst = windows.MaxBy(w => w.UsedPct)!;
                var name = snapshot["limitName"] is JsonValue n && n.TryGetValue<string>(out var s) && s.Length > 0 ? s : id;
                models.Add(new ModelLimit(name, worst));
            }
            if (models.Count == 0) models = null;
        }
        return five != null || seven != null || models != null ? new PlanUsage(five, seven, now, models) : null;
    }
}

/// <summary>Лимиты Claude напрямую у Anthropic: тот же запрос, что делает /usage в Claude Code.
/// На Windows вход claude лежит в %USERPROFILE%\.claude\.credentials.json. Visor его только читает.</summary>
public static class ClaudeUsage
{
    public const string Endpoint = "https://api.anthropic.com/api/oauth/usage";

    public static string CredentialsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");

    public enum Failure { NotSignedIn, Expired, Network, Rejected }

    public static string Text(Failure f, int code = 0) => f switch
    {
        Failure.NotSignedIn => "Вход в приложении Claude сюда не подходит: нужен отдельный вход в claude в терминале.",
        Failure.Expired => "Вход в claude устарел. Нажмите «Войти» или запустите claude в терминале.",
        Failure.Network => "Нет связи с Anthropic, попробую позже.",
        _ => L.T($"Anthropic ответил {code}. Попробуйте войти заново: claude auth login"),
    };

    public static (string Token, DateTimeOffset? Expires)? ParseCredentials(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["claudeAiOauth"] is not JsonObject oauth) return null;
            if (oauth["accessToken"] is not JsonValue t || !t.TryGetValue<string>(out var token) || token.Length == 0) return null;
            DateTimeOffset? expires = oauth["expiresAt"] is JsonValue e && e.TryGetValue<double>(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;
            return (token, expires);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Ответ /api/oauth/usage: five_hour и seven_day с utilization и resets_at (ISO 8601).</summary>
    public static PlanUsage? Parse(string json, DateTimeOffset now)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; } catch (JsonException) { return null; }
        if (root == null) return null;
        var five = Window(root["five_hour"], now, TimeSpan.FromHours(5));
        var seven = Window(root["seven_day"], now, TimeSpan.FromDays(7));
        if (five == null && seven == null) return null;
        return new PlanUsage(five, seven, now, Models(root, now));
    }

    public static List<ModelLimit> Models(JsonObject root, DateTimeOffset now)
    {
        var result = new List<ModelLimit>();
        if (root["limits"] is JsonArray items)
        {
            foreach (var item in items.OfType<JsonObject>())
            {
                if (item["kind"]?.GetValue<string>() != "weekly_scoped") continue;
                var model = item["scope"]?["model"];
                var name = (model?["display_name"] as JsonValue)?.GetValue<string>() ?? (model?["id"] as JsonValue)?.GetValue<string>();
                var pct = Num(item["percent_precise"]) ?? Num(item["percent"]);
                if (string.IsNullOrEmpty(name) || pct is not { } p || p is < 0 or > 200) continue;
                var resets = Date(item["resets_at"]) ?? now.AddDays(7);
                result.Add(new ModelLimit(name, new PlanWindow(Math.Min(100, p), resets)));
            }
        }
        foreach (var (key, name) in new[] { ("seven_day_opus", "Opus"), ("seven_day_sonnet", "Sonnet") })
        {
            if (result.Any(m => m.Name == name)) continue;
            if (Window(root[key], now, TimeSpan.FromDays(7)) is { } w) result.Add(new ModelLimit(name, w));
        }
        return result;
    }

    private static double? Num(JsonNode? n) =>
        n is JsonValue v ? (v.TryGetValue<double>(out var d) ? d : v.TryGetValue<int>(out var i) ? i : null) : null;

    private static DateTimeOffset? Date(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) &&
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    private static PlanWindow? Window(JsonNode? raw, DateTimeOffset now, TimeSpan emptyLength)
    {
        if (raw is not JsonObject dict || Num(dict["utilization"]) is not { } pct || pct is < 0 or > 200) return null;
        // Пустое окно приходит без времени сброса: оно начнётся с первого запроса.
        return new PlanWindow(Math.Min(100, pct), Date(dict["resets_at"]) ?? now.Add(emptyLength));
    }
}

/// <summary>Живая сессия Claude Code по файлу процесса ~/.claude/sessions/&lt;pid&gt;.json.</summary>
public sealed record ClaudeSessionEntry(int Pid, string SessionId, string Cwd, string Name, string Status, DateTimeOffset Updated);

public static class ClaudeSessionFiles
{
    public static string Directory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "sessions");

    public static ClaudeSessionEntry? Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return null;
            if (o["pid"] is not JsonValue p || !p.TryGetValue<int>(out var pid)) return null;
            var id = o["sessionId"] is JsonValue s && s.TryGetValue<string>(out var sid) ? sid : "";
            if (id.Length == 0) return null;
            string Str(string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var x) ? x : "";
            var updated = o["updatedAt"] is JsonValue u && u.TryGetValue<double>(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : DateTimeOffset.UtcNow;
            return new ClaudeSessionEntry(pid, id, Str("cwd"), Str("name"), Str("status"), updated);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Файлы процессов, у которых процесс жив и это действительно claude.</summary>
    public static List<ClaudeSessionEntry> Scan(string? directory, Func<int, bool> isAlive)
    {
        var dir = directory ?? Directory;
        if (!System.IO.Directory.Exists(dir)) return [];
        var result = new List<ClaudeSessionEntry>();
        foreach (var file in System.IO.Directory.EnumerateFiles(dir, "*.json"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out _)) continue;
            string text;
            try { text = File.ReadAllText(file); } catch (IOException) { continue; }
            if (Parse(text) is { } entry && isAlive(entry.Pid)) result.Add(entry);
        }
        return result;
    }
}
