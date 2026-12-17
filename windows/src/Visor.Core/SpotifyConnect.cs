using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

/// <summary>Устройство Spotify Connect: телефон, компьютер, колонка, телевизор.</summary>
public sealed record SpotifyDevice(string Id, string Name, string Type, bool IsActive)
{
    public bool IsPhone => Type.Equals("smartphone", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ответ GET /me/player/devices. Устройства без id (Spotify так отдаёт закрытые для управления) пропускаются.
    /// Телефоны первыми: ради них экран и открывают.</summary>
    public static List<SpotifyDevice> Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["devices"] is not JsonArray list) return [];
            var devices = new List<SpotifyDevice>();
            foreach (var item in list.OfType<JsonObject>())
            {
                if (Text(item["id"]) is not { Length: > 0 } id || Text(item["name"]) is not { } name) continue;
                devices.Add(new SpotifyDevice(id, name, Text(item["type"]) ?? "", item["is_active"] is JsonValue v && v.TryGetValue<bool>(out var on) && on));
            }
            return devices.OrderByDescending(d => d.IsPhone).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}

/// <summary>Spotify Connect, как на Mac: играющая песня переходит на телефон, колонку или этот компьютер с того же места.
/// Вход в аккаунт по PKCE, без Client Secret: браузер открывает сайт Spotify, а ответ приходит на 127.0.0.1:8888.
/// Нужен Client ID своего приложения с developer.spotify.com (тот же, что для Visor на Mac) и Spotify Premium:
/// без Premium Spotify не даёт управлять воспроизведением.</summary>
public sealed class SpotifyConnect
{
    public const int Port = 8888;
    public const string Redirect = "http://127.0.0.1:8888/callback";
    /// <summary>Устройства, перенос и плейлисты (включить, добавить и убрать песню). Лайков на Windows нет: права на них не просим.</summary>
    public const string Scopes = "user-read-playback-state user-modify-playback-state playlist-read-private playlist-modify-private playlist-modify-public";
    public const string ClientIdAccount = "spotify.client-id";
    public const string RefreshAccount = "spotify.refresh";

    private readonly ISecretStore _secrets;
    private readonly Defaults _defaults;
    private readonly HttpClient _http;
    private (string Value, DateTime Expires)? _access;

    public SpotifyConnect(ISecretStore secrets, Defaults defaults, HttpClient http)
    {
        _secrets = secrets;
        _defaults = defaults;
        _http = http;
        SignedIn = secrets.Get(RefreshAccount) != null;
    }

    public event Action? Changed;

    public IReadOnlyList<SpotifyDevice> Devices { get; private set; } = [];
    public string? Message { get; private set; }
    public bool Busy { get; private set; }
    /// <summary>Сохранён токен обновления: устройства можно запрашивать без нового входа.</summary>
    public bool SignedIn { get; private set; }
    /// <summary>Пауза после переноса, чтобы Spotify успел переключить устройство (в тестах ноль).</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(800);

    public string? ClientId => _secrets.Get(ClientIdAccount);

    /// <summary>Когда компьютер засыпает или выключается, играющая в Spotify песня сама уходит на телефон.</summary>
    public bool AutoHandoff => _defaults.Bool("spotify.autoHandoff") ?? false;

    public void SetAutoHandoff(bool on)
    {
        _defaults.Set("spotify.autoHandoff", on);
        Changed?.Invoke();
    }

    /// <summary>Телефон запоминается, когда его увидели в списке: перед сном перенос идёт сразу, без запроса списка.</summary>
    private string? PhoneId
    {
        get => _defaults.String("spotify.phoneId");
        set => _defaults.Set("spotify.phoneId", value);
    }

    /// <summary>Client ID — 32 знака: цифры и буквы a–f.</summary>
    public static bool IsClientId(string text) => text.Length == 32 && text.All(Uri.IsHexDigit);

    public bool SetClientId(string text)
    {
        var id = text.Trim();
        if (!IsClientId(id))
        {
            Say(L.T("Client ID — 32 знака из цифр и букв a–f. Скопируйте его из Settings приложения целиком."));
            return false;
        }
        if (!_secrets.Set(ClientIdAccount, id))
        {
            Say(L.T("Не получилось сохранить Client ID."));
            return false;
        }
        Say(null);
        return true;
    }

    /// <summary>Другое приложение Spotify: прежний вход к нему не подходит.</summary>
    public void ForgetClientId()
    {
        _secrets.Delete(ClientIdAccount);
        SignOut();
    }

    public void SignOut()
    {
        _secrets.Delete(RefreshAccount);
        _access = null;
        SignedIn = false;
        Devices = [];
        Say(null);
    }

    /// <summary>Права, которые Spotify выдал при последнем входе или обновлении токена. Пусто, пока не спрашивали.</summary>
    public IReadOnlySet<string> GrantedScopes { get; private set; } = new HashSet<string>();

    /// <summary>Каких из нужных прав нет. Пусто, пока Spotify не сообщил выданные права (проверять нечего).</summary>
    public IReadOnlyList<string> MissingScopes(params string[] needed) =>
        GrantedScopes.Count == 0 ? [] : needed.Where(n => !GrantedScopes.Contains(n)).ToList();

    /// <summary>Только для снимков экрана: вход выполнен, в списке такие устройства.</summary>
    public void Preview(IReadOnlyList<SpotifyDevice> devices, string? message = null)
    {
        SignedIn = true;
        Devices = devices;
        Message = message;
    }

    private void Say(string? text)
    {
        Message = text;
        Changed?.Invoke();
    }

    // Вход (PKCE)

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static string NewVerifier() => Base64Url(RandomNumberGenerator.GetBytes(48));

    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Form(IEnumerable<(string Key, string Value)> pairs) =>
        string.Join("&", pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));

    public static string AuthorizeUrl(string clientId, string challenge, string state, string redirect = Redirect) =>
        "https://accounts.spotify.com/authorize?" + Form(
        [
            ("client_id", clientId), ("response_type", "code"), ("redirect_uri", redirect), ("scope", Scopes),
            ("code_challenge_method", "S256"), ("code_challenge", challenge), ("state", state),
            // Окно согласия показывается всегда: иначе Spotify мог молча подтвердить вход со старыми правами.
            ("show_dialog", "true"),
        ]);

    /// <summary>«GET /callback?code=…&amp;state=… HTTP/1.1» → код, state и ошибка.</summary>
    public static (string? Code, string? State, string? Error) ParseCallback(string request)
    {
        var line = request.Split('\n')[0].TrimEnd('\r');
        var parts = line.Split(' ');
        if (parts.Length < 2) return (null, null, null);
        var q = parts[1].IndexOf('?');
        if (q < 0) return (null, null, null);
        var values = new Dictionary<string, string>();
        foreach (var pair in parts[1][(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            values.TryAdd(Uri.UnescapeDataString(kv[0]), kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "");
        }
        return (values.GetValueOrDefault("code"), values.GetValueOrDefault("state"), values.GetValueOrDefault("error"));
    }

    /// <summary>Открывает сайт Spotify и ждёт возврата на 127.0.0.1 до двух минут. port — только для тестов.</summary>
    public Task SignIn(Action<string> open, int port = Port, TimeSpan? wait = null) => Run(async () =>
    {
        if (ClientId is not { } clientId)
        {
            Message = L.T("Сначала вставьте Client ID приложения Spotify.");
            return;
        }
        var redirect = $"http://127.0.0.1:{port}/callback";
        var verifier = NewVerifier();
        var state = Base64Url(RandomNumberGenerator.GetBytes(12));
        var listener = new TcpListener(IPAddress.Loopback, port);
        try { listener.Start(); }
        catch (SocketException)
        {
            Message = L.F("Порт {0} занят. Закройте программу, которая его использует, и повторите.", port);
            return;
        }
        string? request;
        try
        {
            open(AuthorizeUrl(clientId, Challenge(verifier), state, redirect));
            Say(L.T("Откройте браузер и разрешите доступ в Spotify. Жду ответа до двух минут."));
            request = await WaitForCallback(listener, wait ?? TimeSpan.FromMinutes(2));
        }
        finally { listener.Stop(); }
        if (request == null)
        {
            Message = L.T("Вход не завершён: ответа от Spotify не было.");
            return;
        }
        var (code, back, error) = ParseCallback(request);
        if (back != state || code == null)
        {
            Message = error == "access_denied" ? L.T("Доступ отклонён в Spotify.")
                : L.F("Spotify вернул ошибку входа. Проверьте, что в приложении указан Redirect URI {0}.", Redirect);
            return;
        }
        await Exchange([("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirect), ("client_id", clientId), ("code_verifier", verifier)]);
        Message = null;
        await LoadDevicesCore();
    });

    /// <summary>Ждёт запрос браузера на /callback; остальные (значок сайта) получают 404.</summary>
    private static async Task<string?> WaitForCallback(TcpListener listener, TimeSpan wait)
    {
        using var cts = new CancellationTokenSource(wait);
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(cts.Token); }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { return null; }
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[8192];
                int read;
                try { read = await stream.ReadAsync(buffer, cts.Token); }
                catch (Exception e) when (e is IOException or OperationCanceledException) { continue; }
                var request = Encoding.ASCII.GetString(buffer, 0, read);
                var callback = request.StartsWith("GET /callback", StringComparison.Ordinal);
                var page = callback
                    ? "<html><meta charset=utf-8><body style='font-family:Segoe UI,sans-serif;text-align:center;margin-top:80px'>"
                      + $"<h2>{WebUtility.HtmlEncode(L.T("Готово"))}</h2><p>{WebUtility.HtmlEncode(L.T("Вернитесь в Visor, эту вкладку можно закрыть."))}</p></body></html>"
                    : "";
                var body = Encoding.UTF8.GetBytes(page);
                var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {(callback ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\n"
                                                   + $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                try
                {
                    await stream.WriteAsync(head, cts.Token);
                    await stream.WriteAsync(body, cts.Token);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException) { }
                if (callback) return request;
            }
        }
    }

    private async Task Exchange(IEnumerable<(string Key, string Value)> form)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://accounts.spotify.com/api/token")
        {
            Content = new FormUrlEncodedContent(form.Select(p => new KeyValuePair<string, string>(p.Key, p.Value))),
        };
        using var response = await _http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var code = (int)response.StatusCode;
        JsonNode? json = null;
        try { json = JsonNode.Parse(text); } catch (JsonException) { }
        if (code != 200 || json?["access_token"] is not JsonValue tokenValue || !tokenValue.TryGetValue<string>(out var token))
        {
            if (code == 400)
            {
                _secrets.Delete(RefreshAccount);
                _access = null;
                SignedIn = false;
            }
            throw new SpotifyFailure(code == 400 ? L.T("Вход в Spotify устарел. Нажмите «Войти в Spotify».") : L.F("Spotify ответил кодом {0} при входе.", code));
        }
        var seconds = json["expires_in"] is JsonValue e && e.TryGetValue<double>(out var s) ? s : 3600;
        _access = (token, DateTime.UtcNow.AddSeconds(Math.Max(60, seconds - 60)));
        if (json["scope"] is JsonValue sv && sv.TryGetValue<string>(out var scope))
            GrantedScopes = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (json["refresh_token"] is JsonValue r && r.TryGetValue<string>(out var refresh))
        {
            _secrets.Set(RefreshAccount, refresh);
            SignedIn = true;
        }
    }

    private async Task<string> Token()
    {
        if (_access is { } a && a.Expires > DateTime.UtcNow) return a.Value;
        if (ClientId is not { } id || _secrets.Get(RefreshAccount) is not { } refresh) throw new SpotifyFailure(L.T("Войдите в Spotify."));
        await Exchange([("grant_type", "refresh_token"), ("refresh_token", refresh), ("client_id", id)]);
        return _access!.Value.Value;
    }

    /// <summary>Запрос к api.spotify.com с действующим токеном. Без входа бросает SpotifyFailure с текстом для человека.</summary>
    internal async Task<(int Code, string Body)> Call(HttpMethod method, string path, string? json = null)
    {
        using var request = new HttpRequestMessage(method, "https://api.spotify.com/v1" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await Token());
        if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Одна операция за раз; ошибки сети и Spotify превращаются в строку под списком.</summary>
    private async Task Run(Func<Task> work)
    {
        if (Busy) return;
        Busy = true;
        Changed?.Invoke();
        try { await work(); }
        catch (SpotifyFailure f) { Message = f.Message; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { Message = L.T("Нет ответа от Spotify: проверьте интернет."); }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    // Устройства и перенос

    public Task LoadDevices() => Run(LoadDevicesCore);

    private async Task LoadDevicesCore()
    {
        if (!SignedIn)
        {
            Devices = [];
            return;
        }
        var (code, body) = await Call(HttpMethod.Get, "/me/player/devices");
        switch (code)
        {
            case 200:
                Devices = SpotifyDevice.Parse(body);
                if (Devices.FirstOrDefault(d => d.IsPhone) is { } phone) PhoneId = phone.Id;
                Message = Devices.Any(d => d.IsPhone) ? null
                    : L.T("Телефона в списке нет. Откройте Spotify на телефоне (в той же сети или с тем же аккаунтом) и нажмите «Обновить».");
                break;
            case 401 or 403:
                Devices = [];
                Message = L.T("Spotify не дал доступ к устройствам. Нужен Premium и вход с правом управления: нажмите «Войти в Spotify» ещё раз.");
                break;
            default:
                Message = L.F("Spotify ответил кодом {0}.", code);
                break;
        }
    }

    public static string TransferBody(string deviceId) => new JsonObject { ["device_ids"] = new JsonArray(deviceId), ["play"] = true }.ToJsonString();

    /// <summary>Песня продолжается на выбранном устройстве с того же места, а здесь замолкает.</summary>
    public Task Transfer(SpotifyDevice device) => Run(async () =>
    {
        var (code, _) = await Call(HttpMethod.Put, "/me/player", TransferBody(device.Id));
        switch (code)
        {
            case 200 or 202 or 204:
                if (SettleDelay > TimeSpan.Zero) await Task.Delay(SettleDelay);
                await LoadDevicesCore();
                Message = L.F("Играет на «{0}».", device.Name);
                break;
            case 403: Message = L.T("Spotify отказал: перенос играющей песни доступен только с Premium."); break;
            case 404: Message = L.F("Устройство «{0}» сейчас недоступно. Откройте на нём Spotify и повторите.", device.Name); break;
            default: Message = L.F("Spotify ответил кодом {0}.", code); break;
        }
    });

    /// <summary>Перед сном и выключением: только если включено, играет именно Spotify и телефон уже известен.
    /// Один короткий запрос: у компьютера перед сном несколько секунд.</summary>
    public async Task HandoffBeforeSleep(bool spotifyPlaying)
    {
        if (!AutoHandoff || !SignedIn || !spotifyPlaying || PhoneId is not { } id) return;
        try { await Call(HttpMethod.Put, "/me/player", TransferBody(id)); }
        catch (Exception e) when (e is SpotifyFailure or HttpRequestException or TaskCanceledException or IOException) { }
    }
}

/// <summary>Ошибка Spotify, которую показывают человеку как есть: «Войдите в Spotify», «Вход устарел»…</summary>
internal sealed class SpotifyFailure(string text) : Exception(text);
