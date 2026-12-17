using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

/// <summary>Плейлист Spotify: свой, общий или тот, на который вы подписаны.</summary>
public sealed record SpotifyPlaylist(string Id, string Name, int? Tracks, string? Owner, string? OwnerId = null, bool Collaborative = false, string? Snapshot = null)
{
    /// <summary>«42 песни · Имя владельца».</summary>
    public string? Detail
    {
        get
        {
            var parts = new[] { Tracks is { } n ? $"{n} {Text.Plural(n, "песня", "песни", "песен")}" : null, Owner }.OfType<string>().ToList();
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }
    }
}

/// <summary>Песня внутри открытого плейлиста. Index — её место в плейлисте, с единицы.</summary>
public sealed record SpotifySong(string Id, string Title, string Artist, int Index);

/// <summary>Плейлисты Spotify в плеере, как на Mac: включить любой плейлист или песню из него, добавить играющую песню
/// в свой плейлист или убрать её оттуда. Работает через вход «Где играет» (SpotifyConnect).</summary>
public sealed class SpotifyPlaylists(SpotifyConnect connect)
{
    private static readonly string[] Needed = ["playlist-read-private", "playlist-modify-private", "playlist-modify-public"];

    private readonly Dictionary<string, (string? Snapshot, HashSet<string> Ids)> _members = new();
    private DateTime _loadedAt;

    public event Action? Changed;

    public IReadOnlyList<SpotifyPlaylist> Items { get; private set; } = [];
    /// <summary>Плейлист, раскрытый до песен. null: виден список плейлистов.</summary>
    public SpotifyPlaylist? Opened { get; private set; }
    public IReadOnlyList<SpotifySong> Songs { get; private set; } = [];
    public bool Loading { get; private set; }
    public bool SongsLoading { get; private set; }
    public bool Busy { get; private set; }
    public string? Message { get; private set; }
    /// <summary>Нужен новый вход: прав на плейлисты нет (входили до 0.1.28) или вход устарел.</summary>
    public bool NeedsLogin { get; private set; }
    public string? PlayingId { get; private set; }
    /// <summary>Ваш id в Spotify: добавлять песни можно только в свои и общие плейлисты.</summary>
    public string? MeId { get; private set; }
    /// <summary>Играющая песня по данным Spotify, если она та же, что показывает Windows.</summary>
    public string? TrackId { get; private set; }
    public string? TrackTitle { get; private set; }

    private void Notify() => Changed?.Invoke();

    public bool CanEdit(SpotifyPlaylist p) => p.Collaborative || (MeId != null && p.OwnerId == MeId);

    /// <summary>Есть ли играющая песня в плейлисте. null: неизвестно (песня не опознана или состав ещё не прочитан).</summary>
    public bool? Contains(SpotifyPlaylist p) =>
        TrackId is { } id && _members.TryGetValue(p.Id, out var m) ? m.Ids.Contains(id) : null;

    public int ContainingCount => Items.Count(p => Contains(p) == true);

    // Разбор ответов

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static JsonObject? Root(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>Ответ /me/playlists. Число песен Spotify отдаёт в items.total (раньше в tracks.total).</summary>
    public static List<SpotifyPlaylist> ParsePlaylists(string json)
    {
        if (Root(json)?["items"] is not JsonArray list) return [];
        var result = new List<SpotifyPlaylist>();
        foreach (var e in list.OfType<JsonObject>())
        {
            if (Str(e["id"]) is not { Length: > 0 } id || Str(e["name"]) is not { } name) continue;
            var total = Int(e["items"]?["total"]) ?? Int(e["tracks"]?["total"]);
            var collaborative = e["collaborative"] is JsonValue c && c.TryGetValue<bool>(out var on) && on;
            result.Add(new SpotifyPlaylist(id, name, total, Str(e["owner"]?["display_name"]), Str(e["owner"]?["id"]), collaborative, Str(e["snapshot_id"])));
        }
        return result;
    }

    /// <summary>Ответ /playlists/{id}/items: песни и есть ли следующая страница. Подкасты и удалённые песни пропускаются.</summary>
    public static (List<(string Id, string Title, string Artist)> Songs, bool HasNext)? ParseSongs(string json)
    {
        if (Root(json) is not { } root || root["items"] is not JsonArray list) return null;
        var songs = new List<(string, string, string)>();
        foreach (var e in list.OfType<JsonObject>())
        {
            if ((e["item"] ?? e["track"]) is not JsonObject item) continue;
            if (Str(item["id"]) is not { Length: > 0 } id || Str(item["name"]) is not { Length: > 0 } title) continue;
            if ((Str(item["type"]) ?? "track") != "track") continue;
            var artists = item["artists"] is JsonArray a ? string.Join(", ", a.Select(x => Str(x?["name"])).OfType<string>()) : "";
            songs.Add((id, title, artists));
        }
        return (songs, Str(root["next"]) != null);
    }

    /// <summary>Id песни из /me/player, если её название совпадает с тем, что играет по данным Windows.
    /// Иначе (Spotify играет на телефоне другую песню) добавлять нечего: так в плейлист не попадёт чужая песня.</summary>
    public static (string Id, string Title)? ParsePlaying(string json, string? shownTitle)
    {
        if (Root(json)?["item"] is not JsonObject item || Str(item["id"]) is not { Length: > 0 } id || Str(item["name"]) is not { } name) return null;
        if ((Str(item["type"]) ?? "track") != "track") return null;
        if (shownTitle is { Length: > 0 } shown && !string.Equals(shown.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
        return (id, name);
    }

    // Загрузка

    /// <summary>Список плейлистов (до 200) и состав своих. Список запоминается на 5 минут.</summary>
    public async Task Load(string? shownTitle, bool force = false)
    {
        if (Loading) return;
        if (!connect.SignedIn)
        {
            Items = [];
            NeedsLogin = true;
            Message = L.T("Чтобы видеть плейлисты Spotify, войдите в Spotify: кнопка «Где играет».");
            Notify();
            return;
        }
        Loading = true;
        Message = null;
        NeedsLogin = false;
        Notify();
        try
        {
            if (force || Items.Count == 0 || DateTime.UtcNow - _loadedAt > TimeSpan.FromMinutes(5))
            {
                if (MeId == null)
                {
                    var (meCode, me) = await connect.Call(HttpMethod.Get, "/me");
                    if (meCode == 200) MeId = Str(Root(me)?["id"]);
                }
                var all = new List<SpotifyPlaylist>();
                for (var offset = 0; offset < 200; offset += 50)
                {
                    var (code, body) = await connect.Call(HttpMethod.Get, $"/me/playlists?limit=50&offset={offset}");
                    if (code != 200)
                    {
                        if (all.Count == 0) Refused(code);
                        break;
                    }
                    var page = ParsePlaylists(body);
                    all.AddRange(page);
                    if (page.Count < 50) break;
                }
                if (all.Count > 0 || Message == null) Items = all;
                _loadedAt = DateTime.UtcNow;
                if (Items.Count == 0 && Message == null) Message = L.T("Плейлистов нет.");
            }
            // Какая песня играет и в каких своих плейлистах она уже есть.
            var (playCode, playing) = await connect.Call(HttpMethod.Get, "/me/player");
            var found = playCode == 200 ? ParsePlaying(playing, shownTitle) : null;
            TrackId = found?.Id;
            TrackTitle = found?.Title;
            if (TrackId != null) await LoadMembership(force);
        }
        catch (SpotifyFailure f) { Fail(f.Message); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { Message = L.T("Нет ответа от Spotify: проверьте интернет."); }
        finally
        {
            Loading = false;
            Notify();
        }
    }

    private void Fail(string text)
    {
        Message = text;
        NeedsLogin = !connect.SignedIn;
    }

    /// <summary>401/403 у плейлистов: обычно входили до появления прав на плейлисты.</summary>
    private void Refused(int code)
    {
        if (code is 401 or 403 || connect.MissingScopes(Needed).Count > 0)
        {
            NeedsLogin = true;
            Message = L.T("Нажмите «Войти в Spotify» ещё раз: Visor теперь показывает и плейлисты, на них нужно разрешение.");
        }
        else Message = L.T("Spotify не отдал список плейлистов. Попробуйте «Обновить».");
    }

    /// <summary>Состав своих и общих плейлистов, до 500 песен в каждом. Плейлист с той же версией не перечитывается.</summary>
    private async Task LoadMembership(bool force)
    {
        foreach (var p in Items.Where(CanEdit).ToList())
        {
            if (!force && p.Snapshot != null && _members.TryGetValue(p.Id, out var known) && known.Snapshot == p.Snapshot) continue;
            var ids = new HashSet<string>();
            var complete = false;
            for (var offset = 0; offset < 500; offset += 50)
            {
                var (code, body) = await connect.Call(HttpMethod.Get, $"/playlists/{p.Id}/items?limit=50&offset={offset}");
                if (code != 200 || ParseSongs(body) is not { } page) break;
                foreach (var song in page.Songs) ids.Add(song.Id);
                if (!page.HasNext)
                {
                    complete = true;
                    break;
                }
            }
            // Недочитанный плейлист не запоминается по версии: в следующий раз его прочтут снова.
            _members[p.Id] = (complete ? p.Snapshot : null, ids);
        }
    }

    /// <summary>Раскрывает плейлист до песен (до 500), чтобы включить любую из них.</summary>
    public async Task Open(SpotifyPlaylist p)
    {
        Opened = p;
        Songs = [];
        Message = null;
        SongsLoading = true;
        Notify();
        var found = new List<(string Id, string Title, string Artist)>();
        try
        {
            for (var offset = 0; offset < 500; offset += 50)
            {
                var (code, body) = await connect.Call(HttpMethod.Get, $"/playlists/{p.Id}/items?limit=50&offset={offset}");
                if (code != 200 || ParseSongs(body) is not { } page)
                {
                    if (found.Count == 0) Message = code is 401 or 403 ? L.T("Spotify не дал прочитать плейлист: он закрыт для вашего аккаунта.")
                        : L.T("Spotify не отдал песни плейлиста. Попробуйте ещё раз.");
                    break;
                }
                found.AddRange(page.Songs);
                if (!page.HasNext) break;
            }
        }
        catch (SpotifyFailure f) { Fail(f.Message); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { Message = L.T("Нет ответа от Spotify: проверьте интернет."); }
        finally
        {
            // Пока шла загрузка, могли открыть другой плейлист или вернуться к списку.
            if (Opened == p)
            {
                Songs = found.Select((s, i) => new SpotifySong(s.Id, s.Title, s.Artist, i + 1)).ToList();
                if (Songs.Count == 0 && Message == null) Message = L.T("В плейлисте нет песен, или Spotify их не отдал.");
                SongsLoading = false;
            }
            Notify();
        }
    }

    public void Close()
    {
        Opened = null;
        Songs = [];
        SongsLoading = false;
        Message = null;
        Notify();
    }

    public static string PlayBody(string playlistId, string? songId)
    {
        var body = new JsonObject { ["context_uri"] = "spotify:playlist:" + playlistId };
        if (songId != null) body["offset"] = new JsonObject { ["uri"] = "spotify:track:" + songId };
        return body.ToJsonString();
    }

    /// <summary>Устройство для включения, когда в Spotify сейчас ничего не активно: этот компьютер, иначе любой компьютер.</summary>
    public static SpotifyDevice? ThisComputer(IReadOnlyList<SpotifyDevice> devices, string machineName) =>
        devices.FirstOrDefault(d => d.Type.Equals("computer", StringComparison.OrdinalIgnoreCase) && d.Name.Equals(machineName, StringComparison.OrdinalIgnoreCase))
        ?? devices.FirstOrDefault(d => d.Type.Equals("computer", StringComparison.OrdinalIgnoreCase));

    /// <summary>Включает плейлист с начала или с выбранной песни; дальше идут его следующие песни.
    /// Нет активного устройства: включает на этом компьютере. Нет Spotify на компьютере или нет Premium:
    /// открывает плейлист в программе Spotify (openUri), чтобы включить его там. Возвращает true, если заиграло.</summary>
    public async Task<bool> Play(SpotifyPlaylist p, SpotifySong? song, Action<string> openUri, string machineName)
    {
        if (Busy) return false;
        Busy = true;
        Message = null;
        Notify();
        try
        {
            var body = PlayBody(p.Id, song?.Id);
            var (code, _) = await connect.Call(HttpMethod.Put, "/me/player/play", body);
            if (code == 404)
            {
                var (devicesCode, list) = await connect.Call(HttpMethod.Get, "/me/player/devices");
                if (devicesCode == 200 && ThisComputer(SpotifyDevice.Parse(list), machineName) is { } device)
                    (code, _) = await connect.Call(HttpMethod.Put, "/me/player/play?device_id=" + Uri.EscapeDataString(device.Id), body);
            }
            switch (code)
            {
                case 200 or 202 or 204:
                    PlayingId = p.Id;
                    return true;
                case 403:
                    openUri("spotify:playlist:" + p.Id);
                    Message = L.T("Без Premium Spotify не даёт включать музыку снаружи: плейлист открыт в Spotify, включите его там.");
                    return false;
                case 404:
                    openUri("spotify:playlist:" + p.Id);
                    Message = L.T("Spotify не запущен ни на одном устройстве: плейлист открыт в программе Spotify, нажмите там «Играть».");
                    return false;
                default:
                    Message = L.F("Spotify ответил кодом {0}.", code);
                    return false;
            }
        }
        catch (SpotifyFailure f)
        {
            Fail(f.Message);
            return false;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            Message = L.T("Нет ответа от Spotify: проверьте интернет.");
            return false;
        }
        finally
        {
            Busy = false;
            Notify();
        }
    }

    /// <summary>Добавляет играющую песню в свой плейлист или убирает её оттуда.</summary>
    public async Task Toggle(SpotifyPlaylist p)
    {
        if (Busy || TrackId is not { } id || !CanEdit(p)) return;
        var inside = Contains(p) == true;
        Busy = true;
        Message = null;
        Notify();
        try
        {
            var (code, _) = inside
                ? await connect.Call(HttpMethod.Delete, $"/playlists/{p.Id}/items", new JsonObject { ["items"] = new JsonArray(new JsonObject { ["uri"] = "spotify:track:" + id }) }.ToJsonString())
                : await connect.Call(HttpMethod.Post, $"/playlists/{p.Id}/items", new JsonObject { ["uris"] = new JsonArray("spotify:track:" + id) }.ToJsonString());
            if (code is >= 200 and <= 204)
            {
                if (!_members.TryGetValue(p.Id, out var m)) m = (null, []);
                if (inside) m.Ids.Remove(id); else m.Ids.Add(id);
                // Версия плейлиста сменилась: при следующем «Обновить» он перечитается.
                _members[p.Id] = (null, m.Ids);
                Message = inside ? L.F("Убрано из «{0}».", p.Name) : L.F("Добавлено в «{0}».", p.Name);
            }
            else if (code is 401 or 403)
            {
                NeedsLogin = true;
                Message = L.T("Нажмите «Войти в Spotify» ещё раз: Visor теперь показывает и плейлисты, на них нужно разрешение.");
            }
            else Message = L.F("Spotify ответил кодом {0}.", code);
        }
        catch (SpotifyFailure f) { Fail(f.Message); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { Message = L.T("Нет ответа от Spotify: проверьте интернет."); }
        finally
        {
            Busy = false;
            Notify();
        }
    }

    /// <summary>Только для снимков экрана: такие плейлисты, играющая песня и в каких она уже есть.</summary>
    public void Preview(IReadOnlyList<SpotifyPlaylist> items, string meId, string? trackId, string? trackTitle, IEnumerable<string> containing,
        SpotifyPlaylist? opened = null, IReadOnlyList<SpotifySong>? songs = null)
    {
        Items = items;
        MeId = meId;
        TrackId = trackId;
        TrackTitle = trackTitle;
        _members.Clear();
        var inside = containing.ToHashSet();
        if (trackId != null)
            foreach (var p in items.Where(CanEdit)) _members[p.Id] = (p.Snapshot, inside.Contains(p.Id) ? [trackId] : []);
        Opened = opened;
        Songs = songs ?? [];
        Message = null;
        NeedsLogin = false;
    }
}
