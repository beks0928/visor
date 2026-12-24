using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

public sealed record LyricLine(double Time, string Text)
{
    /// <summary>Когда звучит каждое слово (Karaoke.Pieces); null, если в каталоге есть только время строк.</summary>
    public double[]? Words { get; init; }
}

/// <summary>Тексты песен с lrclib.net: с метками времени, если они есть, иначе просто строки.</summary>
public static class Lyrics
{
    /// <summary>LRC: «[01:23.45] строка». Несколько меток на строке дают несколько строк.</summary>
    public static List<LyricLine> Parse(string text)
    {
        var lines = new List<LyricLine>();
        foreach (var raw in text.Split('\n'))
        {
            var rest = raw.TrimEnd('\r');
            var times = new List<double>();
            while (Rx.Match(@"^\[(\d+):(\d+(?:[.,]\d+)?)\]", rest) is { } m)
            {
                times.Add(int.Parse(m[1]) * 60 + (Num.Parse(m[2].Replace(',', '.')) ?? 0));
                rest = rest[m[0].Length..];
            }
            foreach (var t in times) lines.Add(new LyricLine(t, rest.Trim()));
        }
        return lines.OrderBy(l => l.Time).ToList();
    }

    public static List<LyricLine> Plain(string text) =>
        text.Split('\n').Select(l => l.TrimEnd('\r')).Select((l, i) => new LyricLine(-1, l)).ToList();

    /// <summary>Строка песни на весь экран: номер (-1 — пауза до первой строки), место относительно звучащей и текст.</summary>
    public sealed record WindowRow(int Index, int Offset, string Text);

    /// <summary>Три строки вокруг звучащей (предыдущая, текущая, следующая) и по одной невидимой с каждой стороны:
    /// новая строка въезжает снизу, ушедшая уезжает вверх. До первой строки и в проигрышах вместо текста нота.</summary>
    public static List<WindowRow> Window(IReadOnlyList<LyricLine> lines, int? active)
    {
        var current = active ?? -1;
        var rows = new List<WindowRow>();
        for (var index = current - 2; index <= current + 2; index++)
        {
            if (index < -1 || index >= lines.Count) continue;
            var text = index < 0 ? "♪" : lines[index].Text.Trim();
            rows.Add(new WindowRow(index, index - current, text.Length == 0 ? "♪" : text));
        }
        return rows;
    }

    /// <summary>На сколько раньше строка загорается: полшага обновления экрана. Прежние 0,25 с давали заметное
    /// опережение, особенно в Bluetooth-наушниках, где звук доходит ещё позже (как на Mac).</summary>
    public const double Lead = 0.05;

    /// <summary>Строка, которая звучит сейчас: последняя с меткой не позже позиции.</summary>
    public static int? ActiveIndex(IReadOnlyList<LyricLine> lines, double position)
    {
        if (lines.Count == 0 || lines[0].Time < 0) return null;
        int? found = null;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Time <= position + Lead) found = i; else break;
        }
        return found;
    }

    /// <summary>Сравнение без регистра, ё/е, скобок и «feat.».</summary>
    public static string Fold(string text)
    {
        var lower = text.ToLowerInvariant().Replace('ё', 'е');
        lower = Rx.Replace(lower, @"\s*[\(\[].*?[\)\]]", "");
        lower = Rx.Replace(lower, @"\s+(?:feat\.?|ft\.?)\s+.*$", "");
        var sb = new StringBuilder();
        foreach (var c in lower) if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    public static bool SameSong(JsonObject item, string title, string artist)
    {
        var t = item["trackName"]?.GetValue<string>() ?? "";
        var a = item["artistName"]?.GetValue<string>() ?? "";
        var ft = Fold(title);
        var fa = Fold(artist);
        return Fold(t) == ft && (fa.Length == 0 || Fold(a).Contains(fa) || fa.Contains(Fold(a)));
    }

    public static List<LyricLine>? Pick(JsonObject obj)
    {
        if (obj["syncedLyrics"] is JsonValue s && s.TryGetValue<string>(out var synced) && synced.Trim().Length > 0)
        {
            var parsed = Parse(synced);
            if (parsed.Count > 0) return WordsFile(obj) is { } file ? Karaoke.Attach(file, parsed)?.Lines ?? parsed : parsed;
        }
        if (obj["plainLyrics"] is JsonValue p && p.TryGetValue<string>(out var plain) && plain.Trim().Length > 0) return Plain(plain);
        return null;
    }

    /// <summary>Время каждого слова в записи каталога, если оно там есть.</summary>
    private static string? WordsFile(JsonObject obj) =>
        obj["hasWordSync"] is JsonValue w && w.TryGetValue<bool>(out var has) && has && obj["lyricsfile"] is JsonValue f && f.TryGetValue<string>(out var file) ? file : null;

    /// <summary>Строкам, у которых есть только своё время, добавляется время слов из других записей той же песни.</summary>
    public static List<LyricLine>? WithWords(List<JsonObject> candidates, List<LyricLine> lines, double? duration, string title, string artist) =>
        Karaoke.AttachBest(candidates.Where(c => SameSong(c, title, artist)
            && (duration is not { } d || c["duration"] is not JsonValue v || !v.TryGetValue<double>(out var cd) || Math.Abs(cd - d) <= 3))
            .Select(WordsFile).OfType<string>(), lines);

    /// <summary>Точное совпадение важнее; среди кандидатов — та же песня, длительность в пределах 3 с, с метками времени.</summary>
    public static List<LyricLine>? Choose(JsonObject? exact, List<JsonObject> candidates, double? duration, string title, string artist)
    {
        if (exact != null && Pick(exact) is { } direct) return direct;
        var same = candidates.Where(c => SameSong(c, title, artist)).ToList();
        if (duration is { } d)
        {
            var close = same.Where(c => c["duration"] is JsonValue v && v.TryGetValue<double>(out var cd) && Math.Abs(cd - d) <= 3).ToList();
            if (close.Count > 0) same = close;
        }
        var synced = same.FirstOrDefault(c => c["syncedLyrics"] is JsonValue v && v.TryGetValue<string>(out var x) && x.Length > 0);
        return Pick(synced ?? same.FirstOrDefault() ?? new JsonObject());
    }

    public static async Task<List<LyricLine>?> Fetch(HttpClient http, string title, string artist, string album, double? duration)
    {
        string Q(string s) => Uri.EscapeDataString(s);
        JsonObject? exact = null;
        try
        {
            var url = $"https://lrclib.net/api/get?track_name={Q(title)}&artist_name={Q(artist)}&album_name={Q(album)}" +
                      (duration is { } d ? "&duration=" + Math.Round(d).ToString(CultureInfo.InvariantCulture) : "");
            using var response = await http.GetAsync(url);
            if (response.IsSuccessStatusCode) exact = JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { }
        if (exact != null && Pick(exact) is { } found) return found;
        return Choose(null, await Search(http, title, artist), duration, title, artist);
    }

    /// <summary>Для караоке: те же строки, но со временем каждого слова. null — в каталоге его нет.</summary>
    public static async Task<List<LyricLine>?> FetchWords(HttpClient http, List<LyricLine> lines, string title, string artist, double? duration)
    {
        var candidates = await Search(http, title, artist);
        return await Task.Run(() => WithWords(candidates, lines, duration, title, artist));
    }

    private static async Task<List<JsonObject>> Search(HttpClient http, string title, string artist)
    {
        try
        {
            var text = await http.GetStringAsync($"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}");
            if (JsonNode.Parse(text) is JsonArray list) return list.OfType<JsonObject>().ToList();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { }
        return [];
    }
}

/// <summary>Когда загорается строка (как на Mac). Плеер сообщает, где он в песне, а слышно это позже: в Bluetooth-наушниках
/// звук идёт ещё около 0,2 с. Плюс своя поправка для песни, у которой разметка в каталоге сдвинута.</summary>
public sealed class LyricsSync
{
    /// <summary>Задержка звука в Bluetooth-наушниках: Windows её не сообщает, берётся типичная.</summary>
    public const double BluetoothDelay = 0.2;
    public const double Step = 0.25;
    public const double Limit = 5;
    public const string Key = "lyrics.offsets";
    private const int Remembered = 300;

    private readonly Defaults _defaults;
    private readonly Dictionary<string, double> _offsets;

    /// <summary>Звук идёт в Bluetooth-наушники или колонку.</summary>
    public bool Bluetooth { get; set; }

    public LyricsSync(Defaults defaults)
    {
        _defaults = defaults;
        try { _offsets = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double>>(defaults.String(Key) ?? "{}") ?? []; }
        catch (System.Text.Json.JsonException) { _offsets = []; }
    }

    /// <summary>Что слышно сейчас: позиция плеера минус задержка звука и поправка песни. По ней выбирается строка.</summary>
    public static double Heard(double position, bool bluetooth, double offset) => position - (bluetooth ? BluetoothDelay : 0) - offset;

    public double Position(string trackKey, double position) => Heard(position, Bluetooth, Offset(trackKey));

    public double Offset(string trackKey) => _offsets.GetValueOrDefault(trackKey);

    /// <summary>Новая поправка: по шагу 0,25 с, не дальше 5 с в любую сторону.</summary>
    public static double Nudged(double value, double delta) => Math.Clamp(Math.Round((value + delta) / Step) * Step, -Limit, Limit);

    public void Nudge(string trackKey, double delta) => Set(trackKey, Nudged(Offset(trackKey), delta));

    public void Reset(string trackKey) => Set(trackKey, 0);

    private void Set(string trackKey, double value)
    {
        if (value == 0) _offsets.Remove(trackKey); else _offsets[trackKey] = value;
        if (_offsets.Count > Remembered) _offsets.Remove(_offsets.Keys.First(k => k != trackKey));
        _defaults.Set(Key, System.Text.Json.JsonSerializer.Serialize(_offsets));
    }

    /// <summary>«+0,25 с» или «−0,5 с» на языке интерфейса.</summary>
    public static string Label(double value)
    {
        var number = Math.Abs(value).ToString("0.##", L.Culture);
        return (value > 0 ? "+" : "−") + L.F("{0} с", number);
    }
}
