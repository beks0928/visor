using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

public enum ChatProvider { Claude, Gemini, OpenAI, DeepSeek, Qwen, Mistral, Groq, XAI, OpenRouter, Kimi }

/// <summary>Хранилище ключей. На Windows ключи шифруются DPAPI под вашей учётной записью, в тестах лежат в памяти.</summary>
public interface ISecretStore
{
    string? Get(string account);
    bool Set(string account, string value);
    void Delete(string account);
}

public sealed class MemorySecrets : ISecretStore
{
    private readonly Dictionary<string, string> _values = new();
    public string? Get(string account) => _values.GetValueOrDefault(account);
    public bool Set(string account, string value) { _values[account] = value; return true; }
    public void Delete(string account) => _values.Remove(account);
}

public static class ChatProviders
{
    public static readonly ChatProvider[] All = Enum.GetValues<ChatProvider>();
    public static readonly ChatProvider[] DefaultPinned = [ChatProvider.Claude, ChatProvider.Gemini, ChatProvider.OpenAI];

    public static string Key(this ChatProvider p) => p.ToString().ToLowerInvariant();
    public static string KeyAccount(this ChatProvider p) => "chat-" + p.Key();

    public static string Title(this ChatProvider p) => p switch
    {
        ChatProvider.Claude => "Claude",
        ChatProvider.Gemini => "Gemini",
        ChatProvider.OpenAI => "OpenAI",
        ChatProvider.DeepSeek => "DeepSeek",
        ChatProvider.Qwen => "Qwen",
        ChatProvider.Mistral => "Mistral",
        ChatProvider.Groq => "Groq",
        ChatProvider.XAI => "Grok (xAI)",
        ChatProvider.OpenRouter => "OpenRouter",
        _ => "Kimi",
    };

    /// <summary>Модель по умолчанию. В настройках её можно заменить: названия моделей у сервисов меняются.</summary>
    public static string Model(this ChatProvider p) => p switch
    {
        ChatProvider.Claude => "claude-sonnet-5-5",
        ChatProvider.Gemini => "gemini-2.5-flash",
        ChatProvider.OpenAI => "gpt-4.1-mini",
        ChatProvider.DeepSeek => "deepseek-chat",
        ChatProvider.Qwen => "qwen-plus",
        ChatProvider.Mistral => "mistral-small-latest",
        ChatProvider.Groq => "llama-3.3-70b-versatile",
        ChatProvider.XAI => "grok-3-mini",
        ChatProvider.OpenRouter => "openai/gpt-4o-mini",
        _ => "moonshot-v1-8k",
    };

    public static string KeyPage(this ChatProvider p) => p switch
    {
        ChatProvider.Claude => "https://console.anthropic.com/settings/keys",
        ChatProvider.Gemini => "https://aistudio.google.com/apikey",
        ChatProvider.OpenAI => "https://platform.openai.com/api-keys",
        ChatProvider.DeepSeek => "https://platform.deepseek.com/api_keys",
        ChatProvider.Qwen => "https://bailian.console.alibabacloud.com/?apiKey=1",
        ChatProvider.Mistral => "https://console.mistral.ai/api-keys",
        ChatProvider.Groq => "https://console.groq.com/keys",
        ChatProvider.XAI => "https://console.x.ai",
        ChatProvider.OpenRouter => "https://openrouter.ai/keys",
        _ => "https://platform.moonshot.ai/console/api-keys",
    };

    /// <summary>Адрес сервиса с интерфейсом, как у OpenAI. null у Claude и Gemini: у них свой формат.</summary>
    public static string? CompatibleBase(this ChatProvider p) => p switch
    {
        ChatProvider.OpenAI => "https://api.openai.com/v1",
        ChatProvider.DeepSeek => "https://api.deepseek.com",
        ChatProvider.Qwen => "https://dashscope-intl.aliyuncs.com/compatible-mode/v1",
        ChatProvider.Mistral => "https://api.mistral.ai/v1",
        ChatProvider.Groq => "https://api.groq.com/openai/v1",
        ChatProvider.XAI => "https://api.x.ai/v1",
        ChatProvider.OpenRouter => "https://openrouter.ai/api/v1",
        ChatProvider.Kimi => "https://api.moonshot.ai/v1",
        _ => null,
    };
}

public sealed record ChatMessage(Guid Id, string Role, string Text, DateTimeOffset Date)
{
    public static ChatMessage User(string text) => new(Guid.NewGuid(), "user", text, DateTimeOffset.UtcNow);
    public static ChatMessage Assistant(string text) => new(Guid.NewGuid(), "assistant", text, DateTimeOffset.UtcNow);
}

/// <summary>Выбор «что показывать во вкладке»: не больше трёх пунктов.</summary>
public static class PinRules
{
    public const int Limit = 3;

    public static List<T> Normalize<T>(IEnumerable<string>? saved, IReadOnlyList<T> all, Func<T, string> key, IReadOnlyList<T> defaults)
    {
        var items = (saved ?? []).SelectMany(raw => all.Where(a => key(a) == raw).Take(1)).Distinct().Take(Limit).ToList();
        return items.Count == 0 ? defaults.Take(Limit).ToList() : items;
    }

    /// <summary>Включение добавляет пункт, пока их меньше трёх. Выключить последний нельзя.</summary>
    public static List<T> Toggled<T>(List<T> current, T item, bool on)
    {
        if (on) return current.Contains(item) || current.Count >= Limit ? current : [.. current, item];
        return !current.Contains(item) || current.Count <= 1 ? current : current.Where(x => !EqualityComparer<T>.Default.Equals(x, item)).ToList();
    }
}

public static class ChatApi
{
    public const string System = "Отвечай по-русски, коротко и по делу, если не просят иначе.";
    public const int ContextLimit = 20;

    public sealed class Failure(string kind, string message) : Exception(message)
    {
        public string Kind { get; } = kind;
    }

    public static HttpRequestMessage Request(ChatProvider provider, string key, IReadOnlyList<ChatMessage> messages, string? model = null)
    {
        var recent = messages.Skip(Math.Max(0, messages.Count - ContextLimit)).ToList();
        var modelName = string.IsNullOrWhiteSpace(model) ? provider.Model() : model;
        JsonObject body;
        string url;
        var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost");
        switch (provider)
        {
            case ChatProvider.Claude:
                url = "https://api.anthropic.com/v1/messages";
                request.Headers.Add("x-api-key", key);
                request.Headers.Add("anthropic-version", "2023-06-01");
                body = new JsonObject
                {
                    ["model"] = modelName, ["max_tokens"] = 2048, ["system"] = System,
                    ["messages"] = new JsonArray(recent.Select(m => (JsonNode)new JsonObject { ["role"] = m.Role, ["content"] = m.Text }).ToArray()),
                };
                break;
            case ChatProvider.Gemini:
                url = $"https://generativelanguage.googleapis.com/v1beta/models/{modelName}:generateContent";
                request.Headers.Add("x-goog-api-key", key);
                body = new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = System }) },
                    ["contents"] = new JsonArray(recent.Select(m => (JsonNode)new JsonObject
                    {
                        ["role"] = m.Role == "user" ? "user" : "model",
                        ["parts"] = new JsonArray(new JsonObject { ["text"] = m.Text }),
                    }).ToArray()),
                };
                break;
            default:
                url = provider.CompatibleBase() + "/chat/completions";
                request.Headers.Add("Authorization", "Bearer " + key);
                var list = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = System });
                foreach (var m in recent) list.Add(new JsonObject { ["role"] = m.Role, ["content"] = m.Text });
                body = new JsonObject { ["model"] = modelName, ["messages"] = list };
                break;
        }
        request.RequestUri = new Uri(url);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return request;
    }

    public static string? Parse(ChatProvider provider, string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); } catch (JsonException) { return null; }
        IEnumerable<JsonNode?> parts;
        switch (provider)
        {
            case ChatProvider.Claude:
                parts = root?["content"] as JsonArray ?? [];
                break;
            case ChatProvider.Gemini:
                parts = root?["candidates"]?[0]?["content"]?["parts"] as JsonArray ?? [];
                break;
            default:
                var content = root?["choices"]?[0]?["message"]?["content"];
                return content is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
        }
        var text = string.Concat(parts.Select(p => p?["text"] is JsonValue t && t.TryGetValue<string>(out var x) ? x : ""));
        return text.Length == 0 ? null : text;
    }

    public static string? ErrorMessage(string json)
    {
        try { return JsonNode.Parse(json)?["error"]?["message"]?.GetValue<string>(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    public static async Task<string> Send(HttpClient http, ChatProvider provider, string key, IReadOnlyList<ChatMessage> messages, string? model)
    {
        HttpResponseMessage response;
        string text;
        try
        {
            response = await http.SendAsync(Request(provider, key, messages, model));
            text = await response.Content.ReadAsStringAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new Failure("network", "Нет связи"); }
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new Failure("key", "Ключ не принят");
        if (response.StatusCode != HttpStatusCode.OK) throw new Failure("api", ErrorMessage(text) ?? L.T($"Ошибка {(int)response.StatusCode}"));
        return Parse(provider, text) ?? throw new Failure("api", "Пустой ответ");
    }
}

/// <summary>Чат с несколькими моделями. Ключи в хранилище секретов, переписка по каждой модели хранится отдельно.</summary>
public sealed class ChatStore
{
    private readonly string? _dir;
    private readonly Defaults _d;
    private readonly ISecretStore _secrets;
    private readonly HttpClient _http;
    private Dictionary<string, List<ChatMessage>> _conversations = new();

    public ChatStore(string? directory, Defaults defaults, ISecretStore secrets, HttpClient? http = null)
    {
        _dir = directory;
        _d = defaults;
        _secrets = secrets;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        Pinned = PinRules.Normalize(_d.Strings("chat.pinned"), ChatProviders.All, p => p.Key(), ChatProviders.DefaultPinned);
        var saved = ChatProviders.All.Cast<ChatProvider?>().FirstOrDefault(p => p!.Value.Key() == _d.String("chat.provider"));
        Provider = saved is { } s && Pinned.Contains(s) ? s : Pinned[0];
        Keys = ChatProviders.All.Where(p => _secrets.Get(p.KeyAccount()) != null).ToHashSet();
        if (_dir != null) _conversations = Files.ReadJson<Dictionary<string, List<ChatMessage>>>(Path.Combine(_dir, "chat.json")) ?? new();
    }

    public ChatProvider Provider { get; private set; }
    public List<ChatProvider> Pinned { get; private set; }
    public HashSet<ChatProvider> Keys { get; }
    public bool IsSending { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    public List<ChatMessage> Messages => _conversations.GetValueOrDefault(Provider.Key()) ?? [];
    public bool HasKey => Keys.Contains(Provider);

    public void Select(ChatProvider provider)
    {
        Provider = provider;
        _d.Set("chat.provider", provider.Key());
        Error = null;
        Changed?.Invoke();
    }

    public string Model(ChatProvider p)
    {
        var custom = _d.String("chat.model." + p.Key())?.Trim() ?? "";
        return custom.Length == 0 ? p.Model() : custom;
    }

    public void SetModel(string name, ChatProvider p)
    {
        var clean = name.Trim();
        if (clean.Length == 0) _d.Remove("chat.model." + p.Key()); else _d.Set("chat.model." + p.Key(), clean);
    }

    public void SetPinned(ChatProvider item, bool on)
    {
        Pinned = PinRules.Toggled(Pinned, item, on);
        _d.Set("chat.pinned", Pinned.Select(p => p.Key()).ToList());
        if (!Pinned.Contains(Provider)) Provider = Pinned[0];
        Changed?.Invoke();
    }

    public void SaveKey(string key, ChatProvider target)
    {
        var clean = key.Trim();
        if (clean.Length == 0 || !_secrets.Set(target.KeyAccount(), clean)) return;
        Keys.Add(target);
        Error = null;
        Changed?.Invoke();
    }

    public void RemoveKey(ChatProvider target)
    {
        _secrets.Delete(target.KeyAccount());
        Keys.Remove(target);
        Changed?.Invoke();
    }

    public void Clear()
    {
        _conversations[Provider.Key()] = [];
        Error = null;
        Save();
        Changed?.Invoke();
    }

    public async Task Send(string text)
    {
        var clean = text.Trim();
        if (clean.Length == 0 || IsSending || _secrets.Get(Provider.KeyAccount()) is not { } key) return;
        var target = Provider;
        var list = _conversations.TryGetValue(target.Key(), out var l) ? l : _conversations[target.Key()] = [];
        list.Add(ChatMessage.User(clean));
        IsSending = true;
        Error = null;
        Changed?.Invoke();
        try
        {
            var reply = await ChatApi.Send(_http, target, key, list, Model(target));
            list.Add(ChatMessage.Assistant(reply));
        }
        catch (ChatApi.Failure f)
        {
            Error = f.Kind switch
            {
                "key" => L.T($"{target.Title()} не принял ключ. Вставьте новый."),
                "api" => $"{target.Title()}: {f.Message}",
                _ => L.T($"Нет связи с {target.Title()}."),
            };
        }
        finally
        {
            IsSending = false;
            Save();
            Changed?.Invoke();
        }
    }

    private void Save()
    {
        if (_dir != null) Files.WriteJson(Path.Combine(_dir, "chat.json"), _conversations);
    }
}
