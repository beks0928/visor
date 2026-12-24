using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

/// <summary>Откуда играет музыка: свой цвет и цвет значка на главной кнопке (как MediaSource на Mac).</summary>
public sealed record MediaSourceInfo(string Id, string Name, string Tint, bool DarkGlyph)
{
    public static readonly MediaSourceInfo Spotify = new("spotify", "Spotify", "#1DB954", true);
    /// <summary>С iOS и macOS 27.2 Apple Music чёрно-белый: на тёмном острове белый цвет и чёрные значки, красного больше нет.</summary>
    public static readonly MediaSourceInfo AppleMusic = new("music", "Apple Music", "#FFFFFF", true);
    public static readonly MediaSourceInfo Yandex = new("yandex-app", "Яндекс Музыка", "#FFDD00", true);

    /// <summary>Источник по AppUserModelId сессии Windows: «Spotify.exe», «AppleInc.AppleMusicWin_…!App», «Chrome», «MSEdge»…</summary>
    public static MediaSourceInfo Detect(string appId)
    {
        var id = appId.ToLowerInvariant();
        if (id.Contains("spotify")) return Spotify;
        if (id.Contains("applemusic") || id.Contains("itunes")) return AppleMusic;
        if (id.Contains("yandex.music") || id.Contains("yandexmusic") || id.Contains("яндекс музыка")) return Yandex;
        if (id.Contains("zunemusic") || id.Contains("windows.media")) return new("system-media", "Медиаплеер", "#FFFFFF", true);
        (string Key, string Name)[] browsers =
        [
            ("msedge", "Edge"), ("chrome", "Chrome"), ("firefox", "Firefox"), ("opera", "Opera"), ("brave", "Brave"),
            ("browser", "Яндекс Браузер"), ("vivaldi", "Vivaldi"), ("arc", "Arc"),
        ];
        foreach (var (key, name) in browsers)
            if (id.Contains(key)) return new("web-" + key, name, "#FFFFFF", true);
        var plain = appId.Split('!')[0].Split('\\', '/').Last();
        if (plain.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) plain = plain[..^4];
        var underscore = plain.IndexOf('_');
        if (underscore > 0) plain = plain[..underscore];
        if (plain.Contains('.')) plain = plain.Split('.').Last();
        return new("app-" + plain.ToLowerInvariant(), plain.Length == 0 ? "Приложение" : plain, "#FFFFFF", true);
    }

    public static bool IsWeb(string id) => id.StartsWith("web-", StringComparison.Ordinal);
}

/// <summary>Песня в плеере. Live = есть живая сессия Windows, которой можно управлять; иначе это запомненная последняя песня.</summary>
public sealed record TrackInfo(
    MediaSourceInfo Source, string Title, string Artist, string Album,
    double? Duration, double? Position, DateTimeOffset FetchedAt, bool? IsPlaying, bool Live = true, bool Estimated = false)
{
    public string Key => Title + "|" + Artist;
    /// <summary>Estimated: программа не сообщает Windows позицию песни, её считает сам Visor (PositionClock). Перематывать нельзя.</summary>
    public bool CanSeek => Live && Duration is > 0 && !Estimated;

    /// <summary>Позиция в момент now: между опросами она идёт сама, пока песня играет.</summary>
    public double PositionAt(DateTimeOffset now)
    {
        if (Position is not { } p) return 0;
        var moved = IsPlaying == true ? (now - FetchedAt).TotalSeconds : 0;
        return Math.Min(Duration ?? double.MaxValue, Math.Max(0, p + moved));
    }

    /// <summary>«3:07».</summary>
    public static string Format(double seconds)
    {
        var total = (int)Math.Floor(Math.Max(0, seconds));
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", total / 60, total % 60);
    }
}

/// <summary>Сервис, который Visor показывает в плеере. Кнопка открывает приложение, а если его нет, то сайт.</summary>
public sealed record MusicApp(string Id, string Name, string Tint, string Site, string[] SourceIds)
{
    public static readonly MusicApp[] All =
    [
        new("spotify", "Spotify", "#1DB954", "https://open.spotify.com", ["spotify"]),
        new("music", "Apple Music", "#FFFFFF", "https://music.apple.com", ["music"]),
        new("yandex", "Яндекс Музыка", "#FFDD00", "https://music.yandex.ru", ["yandex-app"]),
        new("ytmusic", "YouTube Music", "#FF0033", "https://music.youtube.com", []),
        new("soundcloud", "SoundCloud", "#FF5500", "https://soundcloud.com", []),
    ];

    public static MusicApp? ForSource(string sourceId) => All.FirstOrDefault(a => a.SourceIds.Contains(sourceId));

    /// <summary>Как программа сервиса называется в Windows: по этим именам ищется её ярлык в «Пуске» и на рабочем столе.
    /// У YouTube Music и SoundCloud своих программ нет, но сайт можно установить как приложение из браузера: ярлык тот же.</summary>
    public string[] ShortcutNames => Id switch
    {
        "spotify" => ["Spotify"],
        "music" => ["Apple Music", "iTunes"],
        "yandex" => ["Яндекс Музыка", "Yandex Music", "YandexMusic", "Яндекс.Музыка"],
        "ytmusic" => ["YouTube Music"],
        "soundcloud" => ["SoundCloud"],
        _ => [],
    };

    /// <summary>Ярлык программы сервиса среди ярлыков Windows: имя файла совпадает с именем сервиса (точное совпадение важнее
    /// начала имени). Ярлыки удаления и установки не подходят. null — программы нет, откроется сайт.</summary>
    public string? FindShortcut(IEnumerable<string> shortcuts)
    {
        string? loose = null;
        foreach (var path in shortcuts)
        {
            var name = Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
            var lower = name.ToLowerInvariant();
            if (lower.Contains("uninstall") || lower.Contains("удал") || lower.Contains("install") || lower.Contains("установ")) continue;
            foreach (var wanted in ShortcutNames)
            {
                if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return path;
                if (loose == null && name.StartsWith(wanted + " ", StringComparison.OrdinalIgnoreCase)) loose = path;
            }
        }
        return loose;
    }

    /// <summary>Страница поиска песни в этом сервисе.</summary>
    public string SearchUrl(string query)
    {
        var q = Uri.EscapeDataString(query);
        return Id switch
        {
            "spotify" => "spotify:search:" + q,
            "music" => "https://music.apple.com/search?term=" + q,
            "yandex" => "https://music.yandex.ru/search?text=" + q,
            "ytmusic" => "https://music.youtube.com/search?q=" + q,
            _ => "https://soundcloud.com/search?q=" + q,
        };
    }
}

/// <summary>Правила кнопок плеера и плавной паузы, как на Mac (CommandHold, затухание, пауза музыки при видео).</summary>
public static class PlaybackRules
{
    /// <summary>После нажатия «Играть» или «Пауза» кнопка сразу показывает новое состояние и держит его,
    /// пока плеер не догонит, но не дольше Until.</summary>
    public sealed record CommandHold(string SourceId, bool Playing, DateTimeOffset Until);

    /// <summary>Что показывать у источника при удержании. Release: плеер подтвердил новое состояние или срок вышел.</summary>
    public static (bool? Playing, bool Release) Held(bool? reported, string sourceId, CommandHold? hold, DateTimeOffset now)
    {
        if (hold == null) return (reported, false);
        if (hold.SourceId != sourceId || hold.Until <= now) return (reported, hold.Until <= now);
        if (reported == null) return (null, false);
        return reported == hold.Playing ? (reported, true) : (hold.Playing, false);
    }

    /// <summary>Затухание по кнопке: 5 шагов за ~0,2 с, всё вместе с возвратом громкости ~0,7 с.</summary>
    public const int ManualFadeSteps = 5;
    public const int ManualFadeStepMs = 40;
    /// <summary>Затухание, когда музыку прерывает другое (видео в браузере, диктовка, звонок): 10 шагов по 0,1 с,
    /// медленнее кнопки, как на Mac.</summary>
    public const int AutoFadeSteps = 10;
    public const int AutoFadeStepMs = 100;
    /// <summary>Сколько держать кнопку после команды.</summary>
    public static readonly TimeSpan HoldFor = TimeSpan.FromSeconds(1.9);

    /// <summary>Музыкальные программы: их Visor гасит и ставит на паузу, когда начинает играть другое.
    /// Вкладки браузера не трогаются: по сессии Windows не отличить музыку от видео.</summary>
    public static readonly HashSet<string> Pausable = ["spotify", "music", "yandex-app"];

    /// <summary>Процессы, чей звук принадлежит источнику: громкость гасится у них.</summary>
    public static string[] ProcessNames(string sourceId) => sourceId switch
    {
        "spotify" => ["Spotify"],
        "music" => ["AppleMusic", "iTunes"],
        "yandex-app" => ["Яндекс Музыка", "YandexMusic", "Yandex Music"],
        "system-media" => ["Microsoft.Media.Player", "Music.UI", "wmplayer"],
        "web-msedge" => ["msedge"],
        "web-chrome" => ["chrome"],
        "web-firefox" => ["firefox"],
        "web-opera" => ["opera", "opera_gx"],
        "web-brave" => ["brave"],
        "web-browser" => ["browser"],
        "web-vivaldi" => ["vivaldi"],
        "web-arc" => ["Arc"],
        _ => sourceId.StartsWith("app-", StringComparison.Ordinal) ? [sourceId[4..]] : [],
    };

    /// <summary>Настройка «Плавно гасить музыку, когда включается микрофон». По умолчанию включена.</summary>
    public const string FadeOnMicKey = "media.fadeOnMic";

    public enum MicAction { None, FadeOut, Resume }

    /// <summary>Микрофон включился или выключился (MicWatch на Mac). Гасим только музыку, которая играет на этом компьютере;
    /// включаем обратно только ту, что сами поставили на паузу.</summary>
    public static MicAction OnMic(bool micOn, bool playingHere, bool pausedByUs, bool enabled)
    {
        if (!enabled) return MicAction.None;
        if (micOn) return playingHere ? MicAction.FadeOut : MicAction.None;
        return pausedByUs ? MicAction.Resume : MicAction.None;
    }

    /// <summary>Кого поставить на паузу: кто-то только что заиграл, а музыкальная программа ещё играет.
    /// previous — кто играл при прошлом опросе (null: первый опрос после запуска, ничего не трогаем).</summary>
    public static List<string> ToPause(IReadOnlySet<string>? previous, IReadOnlyDictionary<string, bool> playing)
    {
        if (previous == null) return [];
        var started = playing.Where(p => p.Value && !previous.Contains(p.Key)).Select(p => p.Key).ToList();
        if (started.Count == 0) return [];
        return playing.Where(p => p.Value && previous.Contains(p.Key) && Pausable.Contains(p.Key) && !started.Contains(p.Key))
            .Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }
}

/// <summary>Какой источник показывать, когда их несколько: тот, что заиграл последним (перенос SourceArbiter.swift).</summary>
public sealed class SourceArbiter
{
    private sealed class Seen
    {
        public string Key = "";
        public bool? Playing;
        public DateTimeOffset Active;
        public int Missed;
    }

    public const int ForgetAfter = 3;
    private readonly Dictionary<string, Seen> _seen = new();
    private bool _primed;

    public void Update(IReadOnlyList<TrackInfo> found, DateTimeOffset now)
    {
        foreach (var track in found)
        {
            var id = track.Source.Id;
            var playing = track.IsPlaying == true;
            if (!_seen.TryGetValue(id, out var before))
            {
                // На первом опросе всё, что уже играло, не считается «только что заигравшим».
                _seen[id] = new Seen { Key = track.Key, Playing = track.IsPlaying, Active = _primed && playing ? now : DateTimeOffset.MinValue };
                continue;
            }
            before.Missed = 0;
            if (playing && (before.Playing != true || track.Key != before.Key)) before.Active = now;
            before.Key = track.Key;
            before.Playing = track.IsPlaying;
        }
        var present = found.Select(f => f.Source.Id).ToHashSet();
        foreach (var id in _seen.Keys.Where(k => !present.Contains(k)).ToList())
            if (++_seen[id].Missed >= ForgetAfter) _seen.Remove(id);
        _primed = true;
    }

    public DateTimeOffset Active(string id) => _seen.TryGetValue(id, out var s) ? s.Active : DateTimeOffset.MinValue;

    /// <summary>Играющие первыми, среди них заигравший последним; при равенстве — текущая сессия Windows.
    /// Если ничего не играет: заигравший последним, потом сервис последней песни, потом текущая сессия.</summary>
    public TrackInfo? Pick(IReadOnlyList<TrackInfo> found, string? current = null, string? last = null)
    {
        var playing = found.Where(t => t.IsPlaying == true).ToList();
        var pool = playing.Count > 0 ? playing : found.ToList();
        return pool.OrderByDescending(t => Active(t.Source.Id))
            .ThenByDescending(t => playing.Count == 0 && t.Source.Id == last)
            .ThenByDescending(t => t.Source.Id == current)
            .FirstOrDefault();
    }
}

/// <summary>Что слушали: название, откуда играло. По истории ищется песня и вспоминается последний сервис.</summary>
public sealed record HistoryEntry(string Title, string Artist, string Album, string SourceId, DateTimeOffset Date)
{
    public string Key => Title + "|" + Artist;
}

public sealed class ListeningHistory
{
    public const int Limit = 300;
    private readonly string? _path;

    public ListeningHistory(string? directory)
    {
        _path = directory == null ? null : Path.Combine(directory, "listening-history.json");
        if (_path != null) Entries = Files.ReadJson<List<HistoryEntry>>(_path) ?? [];
    }

    public List<HistoryEntry> Entries { get; private set; } = [];

    /// <summary>Новая песня попадает в начало; повтор только поднимает её наверх.</summary>
    public void Record(TrackInfo track, DateTimeOffset now)
    {
        if (track.Title.Trim().Length == 0) return;
        Entries.RemoveAll(e => e.Key == track.Key);
        Entries.Insert(0, new HistoryEntry(track.Title, track.Artist, track.Album, track.Source.Id, now));
        if (Entries.Count > Limit) Entries.RemoveRange(Limit, Entries.Count - Limit);
        if (_path != null) Files.WriteJson(_path, Entries);
    }

    public void Clear()
    {
        Entries = [];
        if (_path != null) Files.WriteJson(_path, Entries);
    }

    public static string Fold(string text)
    {
        var normalized = text.ToLowerInvariant().Replace('ё', 'е').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in normalized)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Совпадения по названию и артисту, без различия регистра и диакритики.</summary>
    public List<SearchHit> Search(string query, int limit = 4)
    {
        var needle = Fold(query.Trim());
        if (needle.Length < 2) return [];
        return Entries.Where(e => Fold(e.Title).Contains(needle) || Fold(e.Artist).Contains(needle)).Take(limit)
            .Select(e => new SearchHit("history:" + e.Key, e.Title, e.Artist, e.Album, null, "history", null, e.SourceId)).ToList();
    }
}

/// <summary>Вариант в выпадающем списке поиска плеера.</summary>
public sealed record SearchHit(string Id, string Title, string Artist, string Album, string? CoverUrl, string Origin, string? PageUrl, string? SourceId = null);

/// <summary>Открытый каталог iTunes без ключа: список песен по запросу.</summary>
public static class ITunesSearch
{
    public static string Url(string query) =>
        "https://itunes.apple.com/search?term=" + Uri.EscapeDataString(query) + "&media=music&entity=song&limit=8";

    public static List<SearchHit> Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["results"] is not JsonArray results) return [];
            return results.OfType<JsonObject>().Where(r => r["trackName"] is JsonValue).Select(r => new SearchHit(
                "apple:" + (r["trackId"]?.ToString() ?? r["trackName"]!.GetValue<string>()),
                r["trackName"]!.GetValue<string>(),
                r["artistName"]?.GetValue<string>() ?? "",
                r["collectionName"]?.GetValue<string>() ?? "",
                r["artworkUrl60"]?.GetValue<string>(),
                "apple",
                r["trackViewUrl"]?.GetValue<string>())).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    /// <summary>Обложка той же песни, крупно: каталог отдаёт ссылку на 60 точек, размер задаётся в ней самой.</summary>
    public static string? Cover(IEnumerable<SearchHit> hits, string title, string artist) =>
        hits.FirstOrDefault(h => h.CoverUrl != null && Lyrics.SameSong(new JsonObject { ["trackName"] = h.Title, ["artistName"] = h.Artist }, title, artist))
            ?.CoverUrl!.Replace("60x60", "600x600");
}

/// <summary>Когда искать обложку: для новой песни сразу, после неудачи снова, с растущей паузой (как на Mac).
/// Пока поиск идёт или обложка найдена, опросы ничего не запускают.</summary>
public sealed class ArtGate
{
    /// <summary>Паузы между попытками, секунды; последняя повторяется.</summary>
    public static readonly double[] Pauses = [2, 5, 15, 60, 300];
    private bool _loading;
    private bool _complete;
    private int _failures;
    private DateTimeOffset _retryAt;

    public string Key { get; private set; } = "";

    /// <summary>Пора ли начать поиск для песни next.</summary>
    public bool Begin(string next, DateTimeOffset now)
    {
        if (next != Key)
        {
            Key = next;
            _complete = false;
            _failures = 0;
        }
        else if (_loading || _complete || now < _retryAt) return false;
        _loading = true;
        return true;
    }

    public void Finish(string done, bool complete, DateTimeOffset now)
    {
        if (done != Key) return;
        _loading = false;
        _complete = complete;
        if (!complete) _retryAt = now.AddSeconds(Pauses[Math.Min(_failures++, Pauses.Length - 1)]);
    }
}

/// <summary>Публичный каталог Deezer без ключа: обложки и фото артистов для любого плеера.</summary>
public static class Deezer
{
    public static string ArtistUrl(string name) => "https://api.deezer.com/search/artist?q=" + Uri.EscapeDataString(name) + "&limit=5";

    public static string TrackUrl(string title, string artist) =>
        "https://api.deezer.com/search?q=" + Uri.EscapeDataString($"artist:\"{artist}\" track:\"{title}\"") + "&limit=1";

    /// <summary>Первый артист из строки «A, B &amp; C feat. D»: фото ищется по нему.</summary>
    public static string PrimaryArtist(string text)
    {
        var name = text;
        foreach (var separator in new[] { ", ", " & ", " feat. ", " feat ", " ft. ", " x ", " × ", "; " })
        {
            var i = name.IndexOf(separator, StringComparison.OrdinalIgnoreCase);
            if (i >= 0) name = name[..i];
        }
        return name.Trim();
    }

    /// <summary>Фото артиста, только если имя совпало: иначе Deezer подсунул бы чужого.</summary>
    public static string? ParseArtistPicture(string json, string name)
    {
        try
        {
            if (JsonNode.Parse(json)?["data"] is not JsonArray items) return null;
            var match = items.OfType<JsonObject>().FirstOrDefault(i => ListeningHistory.Fold(i["name"]?.GetValue<string>() ?? "") == ListeningHistory.Fold(name));
            return match?["picture_medium"]?.GetValue<string>();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    public static string? ParseTrackCover(string json)
    {
        try
        {
            return JsonNode.Parse(json)?["data"] is JsonArray { Count: > 0 } data ? data[0]?["album"]?["cover_big"]?.GetValue<string>() : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Длина песни в секундах из того же ответа поиска: для программ, которые не сообщают её Windows.</summary>
    public static double? ParseTrackDuration(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["data"] is not JsonArray { Count: > 0 } data || data[0]?["duration"] is not JsonValue value) return null;
            return value.TryGetValue<double>(out var seconds) && seconds > 0 ? seconds : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }
}

/// <summary>Своя позиция песни для программ, которые не сообщают её Windows (приложение Яндекс Музыки): без неё текст песни
/// стоял бы на первой строке. Песня сменилась на глазах у Visor, значит, она началась сейчас; дальше время идёт, пока
/// программа играет, и стоит на паузе. Песню, которую Visor застал уже идущей, он не знает, где искать: позиции нет,
/// пока человек не нажмёт на строку, которая звучит (Anchor).</summary>
public sealed class PositionClock
{
    private sealed class Entry
    {
        public string Key = "";
        public double? Position;
        public DateTimeOffset At;
        public bool Playing;
        public int Missed;
    }

    private readonly Dictionary<string, Entry> _entries = new();
    private bool _primed;

    /// <summary>Песня с позицией Visor. duration — длина из каталога, если программа не сообщила и её.</summary>
    public TrackInfo Apply(TrackInfo track, DateTimeOffset now, double? duration = null)
    {
        var id = track.Source.Id;
        if (track.Position != null)
        {
            // Программа сама сообщает позицию: свои часы ей не нужны.
            _entries.Remove(id);
            return track;
        }
        var playing = track.IsPlaying == true;
        if (!_entries.TryGetValue(id, out var entry))
        {
            // Программа появилась при работающем Visor: её песня только начинается. На первом опросе после запуска
            // Visor песня могла идти давно: позиция неизвестна.
            entry = _entries[id] = new Entry { Key = track.Key, Position = _primed ? 0 : null, At = now, Playing = playing };
        }
        else if (entry.Key != track.Key)
        {
            entry.Key = track.Key;
            entry.Position = 0;
            entry.At = now;
            entry.Playing = playing;
        }
        else
        {
            if (entry.Position is { } before && entry.Playing) entry.Position = before + Math.Max(0, (now - entry.At).TotalSeconds);
            entry.At = now;
            entry.Playing = playing;
        }
        entry.Missed = 0;
        var length = track.Duration ?? duration;
        // Та же песня пошла заново (повтор одной песни): часы начинают с начала.
        if (entry.Position is { } position && length is > 0 && position > length + 1) entry.Position = position % length.Value;
        return track with { Position = entry.Position, Duration = length, FetchedAt = now, Estimated = true };
    }

    /// <summary>Конец опроса: программа, которой нет три опроса подряд, забывается, и её следующая песня начнётся с нуля.</summary>
    public void Sweep(IReadOnlySet<string> present)
    {
        foreach (var id in _entries.Keys.ToList())
        {
            if (present.Contains(id)) continue;
            if (++_entries[id].Missed >= SourceArbiter.ForgetAfter) _entries.Remove(id);
        }
        _primed = true;
    }

    /// <summary>Человек показал, где сейчас песня (нажал на звучащую строку): часы идут от этого места.</summary>
    public bool Anchor(string sourceId, string key, double position, DateTimeOffset now)
    {
        if (!_entries.TryGetValue(sourceId, out var entry) || entry.Key != key) return false;
        entry.Position = Math.Max(0, position);
        entry.At = now;
        return true;
    }
}

/// <summary>Состояние плеера: что показывать. Сессии Windows пропадают, когда программа молчит или закрыта,
/// поэтому последняя песня запоминается на диске и остаётся в плеере с кнопкой «играть».</summary>
public sealed class PlayerModel
{
    private readonly string? _lastPath;
    private readonly ListeningHistory _history;
    private readonly SourceArbiter _arbiter = new();
    private readonly PositionClock _clock = new();
    /// <summary>Длины песен из каталога для программ, которые не сообщают их Windows.</summary>
    private readonly Dictionary<string, double> _durations = new();

    public PlayerModel(string? directory, ListeningHistory history)
    {
        _history = history;
        _lastPath = directory == null ? null : Path.Combine(directory, "player-last.json");
        if (_lastPath != null && Files.ReadJson<TrackInfo>(_lastPath) is { } saved)
        {
            Last = saved with { Live = false, IsPlaying = false };
            NowPlaying = Last;
        }
    }

    /// <summary>Что показывать сейчас: живая песня или запомненная последняя.</summary>
    public TrackInfo? NowPlaying { get; private set; }
    /// <summary>Последняя песня, даже если источник закрыт.</summary>
    public TrackInfo? Last { get; private set; }
    /// <summary>Нажали «Сменить»: виден выбор сервиса.</summary>
    public bool ShowSources { get; set; }
    /// <summary>Сервис, выбранный плиткой: показывается он, пока другой не заиграет.</summary>
    public string? PreferredApp { get; set; }

    /// <summary>Сервис, выбранный плиткой, который пока ничего не играет: плеер ждёт его и говорит, где включить песню.</summary>
    public MusicApp? WaitingApp => NowPlaying == null && PreferredApp != null ? MusicApp.All.FirstOrDefault(a => a.Id == PreferredApp) : null;

    /// <summary>Пустой плеер не пустой: без песни или по кнопке «Сменить» виден выбор, откуда играть.</summary>
    public bool SourcesVisible => ShowSources || NowPlaying == null;

    /// <summary>Свежий опрос сессий Windows. current — сессия, которую Windows считает текущей.</summary>
    public void Update(IReadOnlyList<TrackInfo> sessions, string? current, DateTimeOffset now)
    {
        // Программам без своей позиции её считает Visor: иначе текст песни стоит на месте.
        var live = sessions.Where(s => s.Title.Trim().Length > 0)
            .Select(s => _clock.Apply(s, now, _durations.TryGetValue(s.Key, out var known) ? known : null)).ToList();
        _clock.Sweep(live.Select(s => s.Source.Id).ToHashSet());
        _arbiter.Update(live, now);
        TrackInfo? chosen = null;
        if (PreferredApp != null && MusicApp.All.FirstOrDefault(a => a.Id == PreferredApp) is { } app)
        {
            var mine = live.Where(t => app.SourceIds.Contains(t.Source.Id)).ToList();
            if (live.Any(t => t.IsPlaying == true && !app.SourceIds.Contains(t.Source.Id))) PreferredApp = null;
            else chosen = _arbiter.Pick(mine);
            // Выбранный сервис ещё молчит, а больше ничего не играет: плеер ждёт его, а не возвращается к прежнему
            // сервису на паузе. Только у сервисов со своей программой: вкладку браузера по сессии не отличить.
            if (PreferredApp != null && chosen == null && app.SourceIds.Length > 0)
            {
                NowPlaying = null;
                return;
            }
        }
        chosen ??= _arbiter.Pick(live, current, _history.Entries.FirstOrDefault()?.SourceId);
        if (chosen != null)
        {
            if (chosen.IsPlaying == true && _history.Entries.FirstOrDefault()?.Key != chosen.Key) _history.Record(chosen, now);
            if (chosen.IsPlaying == true) ShowSources = false;
            NowPlaying = chosen;
            Remember(chosen);
            return;
        }
        // Сессий нет: программа закрыта или долго молчит. Последняя песня остаётся, но уже без живого управления.
        NowPlaying = Last == null ? null : Last with { Live = false, IsPlaying = false };
    }

    /// <summary>Длина песни нашлась в каталоге: со следующего опроса у песни без своей позиции появится полоса времени.</summary>
    public void SetDuration(string key, double seconds)
    {
        if (seconds <= 0) return;
        if (_durations.Count > 200) _durations.Clear();
        _durations[key] = seconds;
    }

    public bool KnowsDuration(string key) => _durations.ContainsKey(key);

    /// <summary>Нажали на строку текста у песни, чью позицию считает Visor: текст идёт от этой строки.</summary>
    public bool Anchor(double position, DateTimeOffset now)
    {
        if (NowPlaying is not { Live: true, Estimated: true } track || !_clock.Anchor(track.Source.Id, track.Key, position, now)) return false;
        NowPlaying = track with { Position = Math.Max(0, position), FetchedAt = now };
        return true;
    }

    private void Remember(TrackInfo track)
    {
        var changed = Last == null || Last.Key != track.Key || Last.IsPlaying != track.IsPlaying || Last.Source.Id != track.Source.Id
                      || Math.Abs((Last.Position ?? 0) - (track.Position ?? 0)) > 15;
        Last = track;
        if (changed && _lastPath != null) Files.WriteJson(_lastPath, track with { Live = false });
    }

    public void Forget()
    {
        Last = null;
        NowPlaying = null;
        if (_lastPath == null) return;
        try { File.Delete(_lastPath); } catch (IOException) { }
    }
}

// Заметки и телесуфлёр, как на Mac

public sealed class Note
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Body { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTimeOffset Updated { get; set; }

    public string Title
    {
        get
        {
            var first = Body.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            return first.Length == 0 ? "Пустая заметка" : first[..Math.Min(40, first.Length)];
        }
    }
}

public sealed class NotesStore
{
    private readonly string? _path;
    private readonly Func<DateTimeOffset> _clock;

    public NotesStore(string? directory, Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _path = directory == null ? null : Path.Combine(directory, "notes.json");
        if (_path == null) return;
        Notes = Files.ReadJson<List<Note>>(_path) ?? [];
        // Заметка первой версии лежала в notes.txt: она становится обычной заметкой.
        var legacy = Path.Combine(directory!, "notes.txt");
        if (Notes.Count == 0 && File.Exists(legacy) && File.ReadAllText(legacy).Trim().Length > 0)
        {
            Add(File.ReadAllText(legacy));
            try { File.Move(legacy, legacy + ".old", true); } catch (IOException) { }
        }
    }

    public List<Note> Notes { get; private set; } = [];

    /// <summary>Закреплённые сверху, затем по времени изменения.</summary>
    public List<Note> Ordered => Notes.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.Updated).ToList();

    public Note Add(string body = "")
    {
        var note = new Note { Body = body, Updated = _clock() };
        Notes.Add(note);
        Save();
        return note;
    }

    public void Update(Guid id, string body)
    {
        if (Notes.FirstOrDefault(n => n.Id == id) is not { } note || note.Body == body) return;
        note.Body = body;
        note.Updated = _clock();
        Save();
    }

    public void TogglePin(Guid id)
    {
        if (Notes.FirstOrDefault(n => n.Id == id) is not { } note) return;
        note.Pinned = !note.Pinned;
        Save();
    }

    public void Delete(Guid id)
    {
        Notes.RemoveAll(n => n.Id == id);
        Save();
    }

    public Note? Find(Guid? id) => Notes.FirstOrDefault(n => n.Id == id);

    private void Save()
    {
        if (_path != null) Files.WriteJson(_path, Notes);
    }
}

/// <summary>Телесуфлёр: скорость в пунктах в секунду, размер шрифта, зеркало. Прокрутка останавливается в конце текста.</summary>
public sealed class TeleprompterStore
{
    private readonly Defaults _d;

    public TeleprompterStore(Defaults defaults)
    {
        _d = defaults;
        Text = _d.String("teleprompter.text") ?? "";
        Speed = _d.Double("teleprompter.speed") is { } s && s > 0 ? s : 40;
        FontSize = _d.Double("teleprompter.font") is { } f && f > 0 ? f : 26;
        Mirrored = _d.Bool("teleprompter.mirrored") ?? false;
    }

    public string Text { get; private set; }
    public double Speed { get; private set; }
    public double FontSize { get; private set; }
    public bool Mirrored { get; private set; }
    public double Offset { get; private set; }
    public bool IsRunning { get; private set; }
    /// <summary>Высоту текста сообщает вид: по ней прокрутка останавливается в конце.</summary>
    public double ContentHeight { get; set; }

    public void SetText(string v) { Text = v; _d.Set("teleprompter.text", v); }
    public void SetSpeed(double v) { Speed = Math.Clamp(v, 10, 150); _d.Set("teleprompter.speed", Speed); }
    public void SetFontSize(double v) { FontSize = Math.Clamp(v, 16, 60); _d.Set("teleprompter.font", FontSize); }
    public void SetMirrored(bool v) { Mirrored = v; _d.Set("teleprompter.mirrored", v); }

    public void Start()
    {
        if (IsRunning || Text.Length == 0) return;
        IsRunning = true;
    }

    public void Pause() => IsRunning = false;

    public void Toggle()
    {
        if (IsRunning) Pause(); else Start();
    }

    public void Rewind() => Offset = 0;

    public void Advance(double seconds)
    {
        if (!IsRunning) return;
        Offset += Speed * seconds;
        if (ContentHeight > 0 && Offset >= ContentHeight)
        {
            Offset = ContentHeight;
            Pause();
        }
    }
}
