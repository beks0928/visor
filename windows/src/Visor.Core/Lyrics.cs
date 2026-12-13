using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

public sealed record LyricLine(double Time, string Text);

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
            if (parsed.Count > 0) return parsed;
        }
        if (obj["plainLyrics"] is JsonValue p && p.TryGetValue<string>(out var plain) && plain.Trim().Length > 0) return Plain(plain);
        return null;
    }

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
        var candidates = new List<JsonObject>();
        try
        {
            var text = await http.GetStringAsync($"https://lrclib.net/api/search?track_name={Q(title)}&artist_name={Q(artist)}");
            if (JsonNode.Parse(text) is JsonArray list) candidates = list.OfType<JsonObject>().ToList();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { }
        return Choose(null, candidates, duration, title, artist);
    }
}
