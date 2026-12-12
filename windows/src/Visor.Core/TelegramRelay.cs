using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// l10n: язык выбирается в коде (L.Russian), английские строки рядом с русскими.
namespace Visor.Core;

/// <summary>Ответы агенту с телефона через свой Telegram-бот, как TelegramRelay на Mac: запрос разрешения приходит
/// сообщением с кнопками «Разрешить» и «Отклонить», «агент закончил» — сообщением с отчётом. Токен бота от BotFather
/// хранится зашифрованным (DPAPI), номер чата — в настройках. Visor слушает бота сам (длинный опрос getUpdates),
/// пока он запущен и компьютер не спит. Этот бот не должен одновременно отвечать кому-то ещё: getUpdates отдаёт
/// каждое сообщение только одному слушателю.</summary>
public sealed class TelegramRelay
{
    public const string TokenAccount = "telegram-bot-token";

    public enum Phase { Off, Checking, WaitingStart, Connected, Failed }

    public sealed record Status(Phase Phase, string? Bot = null, string? Error = null);

    public abstract record Update
    {
        public sealed record Message(long Chat, string Text) : Update;
        public sealed record Callback(string Id, long Chat, long MessageId, string Data) : Update;
    }

    private readonly ISecretStore _secrets;
    private readonly Defaults _d;
    private readonly HttpClient _http;
    private CancellationTokenSource? _poller;
    private long _offset;

    /// <summary>Ждёт ли запрос ответа и ответить на него (разрешить/отклонить). Подставляет приложение.</summary>
    public Func<Guid, bool>? IsPending;
    public Action<Guid, bool>? Decide;
    public event Action? Changed;

    public TelegramRelay(ISecretStore secrets, Defaults defaults, HttpClient http)
    {
        _secrets = secrets;
        _d = defaults;
        _http = http;
    }

    public Status Current { get; private set; } = new(Phase.Off);

    private long? ChatId
    {
        get => _d.Get<long?>("telegram.chatId");
        set => _d.Set("telegram.chatId", value);
    }

    private string? BotName
    {
        get => _d.String("telegram.bot");
        set => _d.Set("telegram.bot", value);
    }

    public bool TokenSaved => _secrets.Get(TokenAccount) != null;

    private void Set(Status status)
    {
        Current = status;
        Changed?.Invoke();
    }

    // Правила (проверяются тестами)

    /// <summary>Кнопки: «a:&lt;id&gt;» разрешить, «d:&lt;id&gt;» отклонить.</summary>
    public static string CallbackData(Guid id, bool allow) => (allow ? "a:" : "d:") + id.ToString().ToUpperInvariant();

    public static (Guid Id, bool Allow)? ParseCallback(string data)
    {
        var parts = data.Split(':', 2);
        if (parts.Length != 2 || parts[0] is not ("a" or "d") || !Guid.TryParse(parts[1], out var id)) return null;
        return (id, parts[0] == "a");
    }

    private static long? Long(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<long>(out var l) ? l : v.TryGetValue<int>(out var i) ? i : null) : null;

    /// <summary>Ответ getUpdates: номер следующего обновления и сами обновления.</summary>
    public static (long? Next, List<Update> Updates) ParseUpdates(string json)
    {
        var updates = new List<Update>();
        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; } catch (JsonException) { return (null, updates); }
        if (root?["ok"] is not JsonValue ok || !ok.TryGetValue<bool>(out var good) || !good || root["result"] is not JsonArray list) return (null, updates);
        long? next = null;
        foreach (var item in list.OfType<JsonObject>())
        {
            if (Long(item["update_id"]) is { } id) next = Math.Max(next ?? 0, id + 1);
            if (item["message"] is JsonObject message && Long(message["chat"]?["id"]) is { } chat)
                updates.Add(new Update.Message(chat, message["text"] is JsonValue t && t.TryGetValue<string>(out var text) ? text : ""));
            else if (item["callback_query"] is JsonObject query && query["id"] is JsonValue qid && qid.TryGetValue<string>(out var queryId)
                     && query["message"] is JsonObject m && Long(m["chat"]?["id"]) is { } c && Long(m["message_id"]) is { } mid)
                updates.Add(new Update.Callback(queryId, c, mid, query["data"] is JsonValue d && d.TryGetValue<string>(out var data) ? data : ""));
        }
        return (next, updates);
    }

    public static string PermissionText(string agent, string project, string summary, bool? russian = null) =>
        russian ?? L.Russian ? $"{agent} просит разрешение · {project}\n{summary}" : $"{agent} asks for permission · {project}\n{summary}";

    public static string DoneText(string agent, string project, string? report, bool? russian = null)
    {
        var head = russian ?? L.Russian ? $"{agent} закончил · {project}" : $"{agent} finished · {project}";
        return report == null ? head : head + "\n" + report;
    }

    // Подключение

    /// <summary>Токен проверяется у Telegram (getMe), потом ждём /start, чтобы узнать, куда писать.</summary>
    public async Task Connect(string token)
    {
        token = token.Trim();
        if (token.Length == 0) return;
        Set(new Status(Phase.Checking));
        var me = await Call(token, "getMe", new JsonObject());
        if (me?["result"]?["username"] is not JsonValue u || !u.TryGetValue<string>(out var name))
        {
            Set(new Status(Phase.Failed, Error: L.T("Telegram не принял токен. Скопируйте его из BotFather целиком.")));
            return;
        }
        if (!_secrets.Set(TokenAccount, token))
        {
            Set(new Status(Phase.Failed, Error: L.T("Не получилось сохранить токен.")));
            return;
        }
        BotName = name;
        ChatId = null;
        Set(new Status(Phase.WaitingStart, name));
        StartPolling();
    }

    public void Disconnect()
    {
        _poller?.Cancel();
        _poller = null;
        _secrets.Delete(TokenAccount);
        ChatId = null;
        BotName = null;
        Set(new Status(Phase.Off));
    }

    /// <summary>При запуске Visor: если бот уже подключён, слушаем его снова.</summary>
    public void Start()
    {
        if (_poller != null || BotName is not { } name || !TokenSaved) return;
        Current = new Status(ChatId == null ? Phase.WaitingStart : Phase.Connected, name);
        StartPolling();
    }

    public void Stop()
    {
        _poller?.Cancel();
        _poller = null;
    }

    // Сообщения

    public void PermissionRequested(AgentPermission permission, string project)
    {
        if (Current.Phase != Phase.Connected || ChatId is not { } chat || _secrets.Get(TokenAccount) is not { } token) return;
        var body = new JsonObject
        {
            ["chat_id"] = chat,
            ["text"] = PermissionText(permission.Agent.Name(), project, permission.Summary),
        };
        // Вопросы с вариантами и план отвечаются в острове или в терминале: кнопок у них нет.
        if (permission.Questions.Count == 0 && permission.Plan == null)
            body["reply_markup"] = new JsonObject
            {
                ["inline_keyboard"] = new JsonArray(new JsonArray(
                    new JsonObject { ["text"] = L.T("Разрешить"), ["callback_data"] = CallbackData(permission.Id, true) },
                    new JsonObject { ["text"] = L.T("Отклонить"), ["callback_data"] = CallbackData(permission.Id, false) })),
            };
        _ = Call(token, "sendMessage", body);
    }

    public void AgentFinished(string agent, string project, string? report)
    {
        if (Current.Phase != Phase.Connected || ChatId is not { } chat || _secrets.Get(TokenAccount) is not { } token) return;
        _ = Call(token, "sendMessage", new JsonObject { ["chat_id"] = chat, ["text"] = DoneText(agent, project, report) });
    }

    // Опрос

    private void StartPolling()
    {
        _poller?.Cancel();
        var cancel = new CancellationTokenSource();
        _poller = cancel;
        _ = Poll(cancel.Token);
    }

    private async Task Poll(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            if (_secrets.Get(TokenAccount) is not { } token) return;
            var data = await Raw(token, "getUpdates", new JsonObject { ["timeout"] = 50, ["offset"] = _offset }, TimeSpan.FromSeconds(60), cancel);
            if (cancel.IsCancellationRequested) return;
            if (data == null)
            {
                // Нет сети: пробуем снова чуть позже.
                try { await Task.Delay(TimeSpan.FromSeconds(5), cancel); } catch (TaskCanceledException) { return; }
                continue;
            }
            var (next, updates) = ParseUpdates(data);
            if (next is { } n) _offset = n;
            foreach (var update in updates) await Handle(update, token);
        }
    }

    private async Task Handle(Update update, string token)
    {
        switch (update)
        {
            case Update.Message(var chat, var text):
                // Номер чата узнаётся по первому /start после подключения. Чужие сообщения потом не принимаются.
                if (ChatId != null || !text.StartsWith("/start", StringComparison.Ordinal) || BotName is not { } name) return;
                ChatId = chat;
                Set(new Status(Phase.Connected, name));
                await Call(token, "sendMessage", new JsonObject
                {
                    ["chat_id"] = chat,
                    ["text"] = L.T("Visor подключён. Сюда будут приходить запросы разрешения и сообщения, когда агент закончил."),
                });
                break;
            case Update.Callback(var id, var chat, var messageId, var data):
                if (chat != ChatId || ParseCallback(data) is not { } parsed)
                {
                    await Call(token, "answerCallbackQuery", new JsonObject { ["callback_query_id"] = id });
                    return;
                }
                var pending = IsPending?.Invoke(parsed.Id) ?? false;
                if (pending) Decide?.Invoke(parsed.Id, parsed.Allow);
                var note = pending ? L.T(parsed.Allow ? "Разрешено" : "Отклонено") : L.T("Уже отвечено");
                await Call(token, "answerCallbackQuery", new JsonObject { ["callback_query_id"] = id, ["text"] = note });
                // Кнопки убираются, чтобы не нажать второй раз.
                await Call(token, "editMessageReplyMarkup", new JsonObject
                {
                    ["chat_id"] = chat, ["message_id"] = messageId, ["reply_markup"] = new JsonObject { ["inline_keyboard"] = new JsonArray() },
                });
                break;
        }
    }

    // Сеть

    private async Task<string?> Raw(string token, string method, JsonObject body, TimeSpan? timeout = null, CancellationToken cancel = default)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            linked.CancelAfter(timeout ?? TimeSpan.FromSeconds(15));
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.telegram.org/bot{token}/{method}") { Content = content };
            using var response = await _http.SendAsync(request, linked.Token);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(linked.Token) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException) { return null; }
    }

    private async Task<JsonObject?> Call(string token, string method, JsonObject body)
    {
        if (await Raw(token, method, body) is not { } data) return null;
        try
        {
            return JsonNode.Parse(data) is JsonObject obj && obj["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var good) && good ? obj : null;
        }
        catch (JsonException) { return null; }
    }
}
