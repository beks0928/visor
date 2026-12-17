using System.Net;
using System.Text.Json.Nodes;
using Visor.Core;

namespace Visor.Core.Tests;

/// <summary>Плейлисты Spotify в плеере Windows, как на Mac: включить плейлист или песню, добавить и убрать играющую песню.</summary>
public sealed class SpotifyPlaylistsTests
{
    private sealed class Router(Func<HttpMethod, string, string?, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(token);
            var path = request.RequestUri!.PathAndQuery;
            lock (Seen) Seen.Add((request.Method, path, body));
            if (request.RequestUri.AbsolutePath == "/api/token") return Json(HttpStatusCode.OK, """{"access_token":"A","expires_in":3600}""");
            var (status, text) = answer(request.Method, path, body);
            return Json(status, text);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string text) => new(status) { Content = new StringContent(text) };
    }

    private const string Playlists = """
        {"items":[
          {"id":"mine","name":"Моё","owner":{"id":"me","display_name":"Я"},"snapshot_id":"s1","items":{"total":2}},
          {"id":"shared","name":"Общий","owner":{"id":"friend","display_name":"Друг"},"collaborative":true,"tracks":{"total":1}},
          {"id":"follow","name":"Чужой","owner":{"id":"label","display_name":"Лейбл"},"items":{"total":50}},
          {"id":null,"name":"Сломанный"}
        ],"next":null}
        """;

    private static string Songs(params string[] ids) =>
        new JsonObject { ["items"] = new JsonArray(ids.Select(id => (JsonNode)new JsonObject { ["item"] = new JsonObject { ["id"] = id, ["name"] = "Песня " + id, ["type"] = "track", ["artists"] = new JsonArray(new JsonObject { ["name"] = "Артист" }) } }).ToArray()), ["next"] = null }.ToJsonString();

    private static (SpotifyPlaylists Lists, Router Http) Make(Func<HttpMethod, string, string?, (HttpStatusCode, string)>? answer = null, bool signedIn = true)
    {
        var secrets = new MemorySecrets();
        secrets.Set(SpotifyConnect.ClientIdAccount, "0123456789abcdef0123456789abcdef");
        if (signedIn) secrets.Set(SpotifyConnect.RefreshAccount, "R");
        var router = new Router(answer ?? Default);
        var connect = new SpotifyConnect(secrets, Defaults.InMemory(), new HttpClient(router)) { SettleDelay = TimeSpan.Zero };
        return (new SpotifyPlaylists(connect), router);
    }

    private static (HttpStatusCode, string) Default(HttpMethod method, string path, string? body) => path switch
    {
        "/v1/me" => (HttpStatusCode.OK, """{"id":"me"}"""),
        _ when path.StartsWith("/v1/me/playlists") => (HttpStatusCode.OK, Playlists),
        "/v1/me/player" => (HttpStatusCode.OK, """{"is_playing":true,"item":{"id":"t1","name":"What Did I Miss?","type":"track"}}"""),
        _ when path.StartsWith("/v1/playlists/mine/items") && method == HttpMethod.Get => (HttpStatusCode.OK, Songs("t1", "t2")),
        _ when path.StartsWith("/v1/playlists/shared/items") && method == HttpMethod.Get => (HttpStatusCode.OK, Songs("t9")),
        _ when path.StartsWith("/v1/playlists/") => (HttpStatusCode.Created, """{"snapshot_id":"s2"}"""),
        _ => (HttpStatusCode.NoContent, ""),
    };

    [Fact]
    public void PlaylistsAndSongsAreReadFromSpotifyAnswers()
    {
        var lists = SpotifyPlaylists.ParsePlaylists(Playlists);
        Assert.Equal(["mine", "shared", "follow"], lists.Select(p => p.Id));
        Assert.Equal(2, lists[0].Tracks);
        Assert.Equal(1, lists[1].Tracks);
        Assert.True(lists[1].Collaborative);
        Assert.Equal("Лейбл", lists[2].Owner);

        var page = SpotifyPlaylists.ParseSongs("""
            {"items":[{"item":{"id":"a","name":"Раз","type":"track","artists":[{"name":"X"},{"name":"Y"}]}},
                      {"item":{"id":"p","name":"Подкаст","type":"episode"}},
                      {"track":{"id":"b","name":"Два"}},
                      {"item":null}],
             "next":"https://api.spotify.com/v1/playlists/x/items?offset=50"}
            """)!.Value;
        Assert.Equal(["a", "b"], page.Songs.Select(s => s.Id));
        Assert.Equal("X, Y", page.Songs[0].Artist);
        Assert.True(page.HasNext);
        Assert.Null(SpotifyPlaylists.ParseSongs("не json"));
    }

    [Fact]
    public void PlayingSongCountsOnlyWhenItIsTheOneWindowsShows()
    {
        const string player = """{"item":{"id":"t1","name":"What Did I Miss?","type":"track"}}""";
        Assert.Equal(("t1", "What Did I Miss?"), SpotifyPlaylists.ParsePlaying(player, " what did i miss? "));
        Assert.Null(SpotifyPlaylists.ParsePlaying(player, "Другая песня"));
        Assert.Null(SpotifyPlaylists.ParsePlaying("""{"item":{"id":"e","name":"Выпуск","type":"episode"}}""", null));
        Assert.Null(SpotifyPlaylists.ParsePlaying("", "x"));
    }

    [Fact]
    public async Task WithoutSignInAsksToSignInFirst()
    {
        var (lists, http) = Make(signedIn: false);
        await lists.Load("x");
        Assert.True(lists.NeedsLogin);
        Assert.Contains("Где играет", lists.Message);
        Assert.Empty(http.Seen);
    }

    [Fact]
    public async Task LoadShowsAllPlaylistsAndWhereThePlayingSongIs()
    {
        var (lists, http) = Make();
        await lists.Load("What Did I Miss?");
        Assert.Equal(3, lists.Items.Count);
        Assert.Equal("me", lists.MeId);
        Assert.Equal("t1", lists.TrackId);
        var (mine, shared, follow) = (lists.Items[0], lists.Items[1], lists.Items[2]);
        Assert.True(lists.CanEdit(mine));
        Assert.True(lists.CanEdit(shared));
        Assert.False(lists.CanEdit(follow));
        Assert.True(lists.Contains(mine));
        Assert.False(lists.Contains(shared));
        Assert.Null(lists.Contains(follow));
        Assert.Equal(1, lists.ContainingCount);
        // Состав чужого плейлиста не читается: добавлять туда всё равно нельзя.
        Assert.DoesNotContain(http.Seen, s => s.Path.StartsWith("/v1/playlists/follow"));
        Assert.Null(lists.Message);
        Assert.False(lists.Loading);
    }

    [Fact]
    public async Task OldSignInWithoutPlaylistRightsAsksToSignInAgain()
    {
        var (lists, _) = Make((_, path, _) => path.StartsWith("/v1/me/playlists")
            ? (HttpStatusCode.Forbidden, """{"error":{"status":403,"message":"Insufficient client scope"}}""")
            : Default(HttpMethod.Get, path, null));
        await lists.Load("x");
        Assert.True(lists.NeedsLogin);
        Assert.Contains("Войти в Spotify", lists.Message);
    }

    [Fact]
    public async Task AddAndRemoveThePlayingSong()
    {
        var (lists, http) = Make();
        await lists.Load("What Did I Miss?");
        var shared = lists.Items[1];
        await lists.Toggle(shared);
        var post = http.Seen.Single(s => s.Method == HttpMethod.Post && s.Path.StartsWith("/v1/"));
        Assert.Equal("/v1/playlists/shared/items", post.Path);
        Assert.Equal("spotify:track:t1", JsonNode.Parse(post.Body!)!["uris"]![0]!.GetValue<string>());
        Assert.True(lists.Contains(shared));
        Assert.Contains("Общий", lists.Message);

        await lists.Toggle(shared);
        var delete = http.Seen.Single(s => s.Method == HttpMethod.Delete);
        Assert.Equal("spotify:track:t1", JsonNode.Parse(delete.Body!)!["items"]![0]!["uri"]!.GetValue<string>());
        Assert.False(lists.Contains(shared));

        // В чужой плейлист Spotify писать не даёт: запроса нет.
        var before = http.Seen.Count;
        await lists.Toggle(lists.Items[2]);
        Assert.Equal(before, http.Seen.Count);
    }

    [Fact]
    public async Task OpenListsSongsAcrossPages()
    {
        var (lists, _) = Make((_, path, _) => path switch
        {
            "/v1/playlists/big/items?limit=50&offset=0" => (HttpStatusCode.OK, Songs([.. Enumerable.Range(1, 50).Select(i => "a" + i)]).Replace("\"next\":null", "\"next\":\"more\"")),
            "/v1/playlists/big/items?limit=50&offset=50" => (HttpStatusCode.OK, Songs("b1", "b2")),
            _ => (HttpStatusCode.NotFound, ""),
        });
        var big = new SpotifyPlaylist("big", "Большой", 52, null);
        await lists.Open(big);
        Assert.Equal(big, lists.Opened);
        Assert.Equal(52, lists.Songs.Count);
        Assert.Equal(("b2", 52), (lists.Songs[^1].Id, lists.Songs[^1].Index));
        Assert.False(lists.SongsLoading);
        lists.Close();
        Assert.Null(lists.Opened);
        Assert.Empty(lists.Songs);
    }

    [Fact]
    public async Task PlayStartsThePlaylistFromTheChosenSong()
    {
        var (lists, http) = Make();
        var opened = new List<string>();
        var p = new SpotifyPlaylist("mine", "Моё", 2, "Я");
        Assert.True(await lists.Play(p, new SpotifySong("t2", "Песня t2", "", 2), opened.Add, "DESKTOP"));
        var put = http.Seen.Single(s => s.Method == HttpMethod.Put);
        Assert.Equal("/v1/me/player/play", put.Path);
        var body = JsonNode.Parse(put.Body!)!;
        Assert.Equal("spotify:playlist:mine", body["context_uri"]!.GetValue<string>());
        Assert.Equal("spotify:track:t2", body["offset"]!["uri"]!.GetValue<string>());
        Assert.Equal("mine", lists.PlayingId);
        Assert.Empty(opened);
    }

    [Fact]
    public async Task NothingActivePlaysOnThisComputer()
    {
        var (lists, http) = Make((method, path, _) => path switch
        {
            "/v1/me/player/play" => (HttpStatusCode.NotFound, """{"error":{"status":404,"reason":"NO_ACTIVE_DEVICE"}}"""),
            "/v1/me/player/devices" => (HttpStatusCode.OK, """{"devices":[{"id":"phone","name":"iPhone","type":"Smartphone"},{"id":"other","name":"WORK-PC","type":"Computer"},{"id":"here","name":"DESKTOP","type":"Computer"}]}"""),
            _ when path.StartsWith("/v1/me/player/play?device_id=") => (HttpStatusCode.NoContent, ""),
            _ => (HttpStatusCode.NotFound, ""),
        });
        var opened = new List<string>();
        Assert.True(await lists.Play(new SpotifyPlaylist("mine", "Моё", 2, null), null, opened.Add, "desktop"));
        Assert.Contains(http.Seen, s => s.Method == HttpMethod.Put && s.Path == "/v1/me/player/play?device_id=here");
        Assert.Empty(opened);
    }

    [Fact]
    public async Task NoSpotifyAnywhereOrNoPremiumOpensThePlaylistInTheApp()
    {
        var (noDevice, _) = Make((_, path, _) => path == "/v1/me/player/devices" ? (HttpStatusCode.OK, """{"devices":[]}""") : (HttpStatusCode.NotFound, ""));
        var opened = new List<string>();
        Assert.False(await noDevice.Play(new SpotifyPlaylist("mine", "Моё", 2, null), null, opened.Add, "DESKTOP"));
        Assert.Equal(["spotify:playlist:mine"], opened);
        Assert.Contains("Играть", noDevice.Message);

        var (free, _) = Make((_, _, _) => (HttpStatusCode.Forbidden, """{"error":{"status":403,"reason":"PREMIUM_REQUIRED"}}"""));
        opened.Clear();
        Assert.False(await free.Play(new SpotifyPlaylist("mine", "Моё", 2, null), null, opened.Add, "DESKTOP"));
        Assert.Equal(["spotify:playlist:mine"], opened);
        Assert.Contains("Premium", free.Message);
        Assert.False(free.Busy);
    }

    [Fact]
    public void DetailCountsSongsInRussian()
    {
        Assert.Equal("21 песня · Я", new SpotifyPlaylist("x", "X", 21, "Я").Detail);
        Assert.Equal("3 песни", new SpotifyPlaylist("x", "X", 3, null).Detail);
        Assert.Null(new SpotifyPlaylist("x", "X", null, null).Detail);
    }
}
