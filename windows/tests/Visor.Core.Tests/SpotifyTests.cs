using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Visor.Core;

namespace Visor.Core.Tests;

/// <summary>Кнопка «Где играет»: вход в Spotify (PKCE) и перенос песни на другое устройство, как на Mac.</summary>
public sealed class SpotifyTests
{
    private const string ClientId = "0123456789abcdef0123456789abcdef";

    private sealed class Router(Func<HttpRequestMessage, string?, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body, string? Auth)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(token);
            lock (Seen) Seen.Add((request.Method, request.RequestUri!.ToString(), body, request.Headers.Authorization?.ToString()));
            var (status, text) = answer(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(text) };
        }
    }

    private const string Devices = """
        {"devices":[
          {"id":"pc","name":"Ноутбук","type":"Computer","is_active":true},
          {"id":null,"name":"Закрытая колонка","type":"Speaker","is_active":false},
          {"id":"phone","name":"iPhone","type":"Smartphone","is_active":false}
        ]}
        """;

    private static (SpotifyConnect Connect, Router Http, MemorySecrets Secrets, Defaults Defaults) Make(
        Func<HttpRequestMessage, string?, (HttpStatusCode, string)>? answer = null, bool signedIn = true)
    {
        var secrets = new MemorySecrets();
        secrets.Set(SpotifyConnect.ClientIdAccount, ClientId);
        if (signedIn) secrets.Set(SpotifyConnect.RefreshAccount, "R0");
        var router = new Router(answer ?? ((request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/api/token" => (HttpStatusCode.OK, """{"access_token":"A1","expires_in":3600}"""),
            "/v1/me/player/devices" => (HttpStatusCode.OK, Devices),
            _ => (HttpStatusCode.NoContent, ""),
        }));
        var defaults = Defaults.InMemory();
        return (new SpotifyConnect(secrets, defaults, new HttpClient(router)) { SettleDelay = TimeSpan.Zero }, router, secrets, defaults);
    }

    [Fact]
    public void PkceChallengeMatchesTheStandardExample()
    {
        // base64url(SHA-256) без «=»; ожидаемое значение посчитано отдельно, hashlib в Python.
        Assert.Equal("b9x5Ybgtt41iVcISl8p7tylax-m6-HRih7vAJM1jcfE", SpotifyConnect.Challenge("dBjftJeZ4CVP-mJ92IGrDvJyk5Y7rCt3ZRYdUjb9QpY"));
        var verifier = SpotifyConnect.NewVerifier();
        Assert.InRange(verifier.Length, 43, 128);
        Assert.DoesNotContain('=', verifier);
        Assert.DoesNotContain('+', verifier);
    }

    [Fact]
    public void AuthorizeUrlAsksSpotifyForControlWithTheMacRedirect()
    {
        var url = new Uri(SpotifyConnect.AuthorizeUrl(ClientId, "CH", "ST"));
        Assert.Equal("accounts.spotify.com", url.Host);
        var query = url.Query;
        Assert.Contains("client_id=" + ClientId, query);
        Assert.Contains("redirect_uri=" + Uri.EscapeDataString("http://127.0.0.1:8888/callback"), query);
        Assert.Contains("code_challenge_method=S256", query);
        Assert.Contains("code_challenge=CH", query);
        Assert.Contains("state=ST", query);
        Assert.Contains("show_dialog=true", query);
        Assert.Contains(Uri.EscapeDataString("user-modify-playback-state"), query);
    }

    [Fact]
    public void CallbackLineGivesCodeStateAndError()
    {
        Assert.Equal(("abc", "x-y", null), SpotifyConnect.ParseCallback("GET /callback?code=abc&state=x-y HTTP/1.1\r\nHost: 127.0.0.1:8888\r\n\r\n"));
        Assert.Equal((null, "s", "access_denied"), SpotifyConnect.ParseCallback("GET /callback?error=access_denied&state=s HTTP/1.1\r\n"));
        Assert.Equal((null, null, null), SpotifyConnect.ParseCallback("GET /favicon.ico HTTP/1.1\r\n"));
    }

    [Fact]
    public void DevicesPutPhonesFirstAndSkipOnesWithoutId()
    {
        var devices = SpotifyDevice.Parse(Devices);
        Assert.Equal(["phone", "pc"], devices.Select(d => d.Id));
        Assert.True(devices[0].IsPhone);
        Assert.True(devices[1].IsActive);
        Assert.Empty(SpotifyDevice.Parse("не json"));
        Assert.Empty(SpotifyDevice.Parse("{}"));
    }

    [Fact]
    public void ClientIdMustBe32HexCharacters()
    {
        var (connect, _, secrets, _) = Make(signedIn: false);
        secrets.Delete(SpotifyConnect.ClientIdAccount);
        Assert.False(connect.SetClientId("my-app"));
        Assert.NotNull(connect.Message);
        Assert.Null(connect.ClientId);
        Assert.True(connect.SetClientId("  " + ClientId.ToUpperInvariant() + " "));
        Assert.Equal(ClientId.ToUpperInvariant(), connect.ClientId);
        Assert.Null(connect.Message);
    }

    [Fact]
    public async Task SignInCatchesTheBrowserReturnAndLoadsDevices()
    {
        string? verifierSent = null;
        var (connect, http, secrets, _) = Make((request, body) =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/token")
            {
                verifierSent = body;
                return (HttpStatusCode.OK, """{"access_token":"A1","expires_in":3600,"refresh_token":"R1"}""");
            }
            return (HttpStatusCode.OK, Devices);
        }, signedIn: false);
        var port = FreePort();
        string? opened = null;
        Task? browser = null;
        await connect.SignIn(url =>
        {
            opened = url;
            var state = Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]);
            // Браузер сначала просит значок сайта, потом возвращается на /callback.
            browser = Task.Run(async () =>
            {
                using var client = new HttpClient();
                await client.GetAsync($"http://127.0.0.1:{port}/favicon.ico");
                var page = await client.GetStringAsync($"http://127.0.0.1:{port}/callback?code=C1&state={Uri.EscapeDataString(state)}");
                Assert.Contains("Visor", page);
            });
        }, port, TimeSpan.FromSeconds(10));
        await browser!;

        Assert.NotNull(opened);
        Assert.Contains("redirect_uri=" + Uri.EscapeDataString($"http://127.0.0.1:{port}/callback"), opened);
        Assert.True(connect.SignedIn);
        Assert.Equal("R1", secrets.Get(SpotifyConnect.RefreshAccount));
        Assert.Contains("grant_type=authorization_code", verifierSent);
        Assert.Contains("code=C1", verifierSent);
        Assert.Contains("code_verifier=", verifierSent);
        Assert.Equal(["phone", "pc"], connect.Devices.Select(d => d.Id));
        Assert.Null(connect.Message);
        Assert.False(connect.Busy);
        Assert.Contains(http.Seen, s => s.Url.EndsWith("/me/player/devices") && s.Auth == "Bearer A1");
    }

    [Fact]
    public async Task WrongStateIsRefused()
    {
        var (connect, _, _, _) = Make(signedIn: false);
        var port = FreePort();
        Task? browser = null;
        await connect.SignIn(_ => browser = Task.Run(() => new HttpClient().GetAsync($"http://127.0.0.1:{port}/callback?code=C&state=чужой")), port, TimeSpan.FromSeconds(10));
        await browser!;
        Assert.False(connect.SignedIn);
        Assert.Contains("127.0.0.1:8888/callback", connect.Message);
    }

    [Fact]
    public async Task SignInWithoutClientIdAsksForIt()
    {
        var (connect, http, secrets, _) = Make(signedIn: false);
        secrets.Delete(SpotifyConnect.ClientIdAccount);
        var opened = false;
        await connect.SignIn(_ => opened = true, FreePort());
        Assert.False(opened);
        Assert.Empty(http.Seen);
        Assert.Contains("Client ID", connect.Message);
    }

    [Fact]
    public async Task TransferMovesThePlayingSongToTheDevice()
    {
        var (connect, http, _, _) = Make();
        await connect.LoadDevices();
        var phone = connect.Devices[0];
        await connect.Transfer(phone);
        var put = http.Seen.Single(s => s.Method == HttpMethod.Put);
        Assert.EndsWith("/v1/me/player", put.Url);
        var body = JsonNode.Parse(put.Body!)!;
        Assert.Equal("phone", body["device_ids"]![0]!.GetValue<string>());
        Assert.True(body["play"]!.GetValue<bool>());
        Assert.Contains("iPhone", connect.Message);
        // Токен обновлён один раз и дальше берётся из памяти.
        Assert.Single(http.Seen, s => s.Url.Contains("/api/token"));
    }

    [Fact]
    public async Task WithoutPremiumSpotifySaysSo()
    {
        var (connect, _, _, _) = Make((request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/api/token" => (HttpStatusCode.OK, """{"access_token":"A1","expires_in":3600}"""),
            "/v1/me/player" => (HttpStatusCode.Forbidden, """{"error":{"status":403,"message":"Premium required"}}"""),
            _ => (HttpStatusCode.OK, Devices),
        });
        await connect.Transfer(new SpotifyDevice("phone", "iPhone", "Smartphone", false));
        Assert.Contains("Premium", connect.Message);
    }

    [Fact]
    public async Task RevokedRefreshTokenSignsOut()
    {
        var (connect, _, secrets, _) = Make((_, _) => (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}"""));
        Assert.True(connect.SignedIn);
        await connect.LoadDevices();
        Assert.False(connect.SignedIn);
        Assert.Null(secrets.Get(SpotifyConnect.RefreshAccount));
        Assert.Contains("Войти в Spotify", connect.Message);
    }

    [Fact]
    public async Task NoNetworkIsReportedNotThrown()
    {
        var (connect, _, _, _) = Make((_, _) => throw new HttpRequestException("offline"));
        await connect.LoadDevices();
        Assert.Contains("интернет", connect.Message);
        Assert.False(connect.Busy);
    }

    [Fact]
    public async Task SleepHandoffOnlyWhenTurnedOnAndPhoneKnown()
    {
        var (connect, http, _, _) = Make();
        await connect.HandoffBeforeSleep(spotifyPlaying: true);
        Assert.DoesNotContain(http.Seen, s => s.Method == HttpMethod.Put);

        await connect.LoadDevices();
        connect.SetAutoHandoff(true);
        await connect.HandoffBeforeSleep(spotifyPlaying: false);
        Assert.DoesNotContain(http.Seen, s => s.Method == HttpMethod.Put);

        await connect.HandoffBeforeSleep(spotifyPlaying: true);
        var put = http.Seen.Single(s => s.Method == HttpMethod.Put);
        Assert.Contains("\"phone\"", put.Body);
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
