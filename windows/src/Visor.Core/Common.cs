using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Visor.Core;

/// <summary>Пути приложения. Всё лежит в %APPDATA%\Visor (на Mac — ~/Library/Application Support/Visor).</summary>
public static class VisorPaths
{
    private static string? _override;

    /// <summary>Тесты подменяют папку данных.</summary>
    public static void UseDirectory(string? path) => _override = path;

    public static string SupportDir => _override ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Visor");

    public static string BinDir => Path.Combine(SupportDir, "bin");
    public static string RelayPath => Path.Combine(BinDir, "visor-hook.ps1");
    public static string StatusRelayPath => Path.Combine(BinDir, "visor-statusline.ps1");
    public static string PreviousStatusLinePath => Path.Combine(SupportDir, "statusline-previous.txt");
    public static string SoundsDir => Path.Combine(SupportDir, "Sounds");
    public static string ShelfDir => Path.Combine(SupportDir, "Shelf");

    /// <summary>Канал, через который хуки агентов передают события.</summary>
    public static string PipeName => "visor-" + Environment.UserName.ToLowerInvariant();

    /// <summary>Путь с прямыми косыми: так его понимают и PowerShell, и Git Bash, в котором Claude Code на Windows запускает хуки.</summary>
    public static string Slashed(string path) => path.Replace('\\', '/');
}

/// <summary>Настройки «ключ — значение» в одном JSON-файле, как UserDefaults на Mac.</summary>
public sealed class Defaults
{
    private readonly string? _path;
    private readonly JsonObject _root;
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public Defaults(string? path)
    {
        _path = path;
        _root = Load(path);
    }

    /// <summary>Настройки только в памяти (тесты).</summary>
    public static Defaults InMemory() => new(null);

    private static JsonObject Load(string? path)
    {
        if (path == null || !File.Exists(path)) return new JsonObject();
        try { return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject(); }
        catch (Exception e) when (e is JsonException or IOException) { return new JsonObject(); }
    }

    public bool Has(string key) => _root.ContainsKey(key);

    /// <summary>Все сохранённые ключи.</summary>
    public List<string> Keys => _root.Select(p => p.Key).ToList();

    public string? String(string key) => _root[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public bool? Bool(string key) => _root[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    public int? Int(string key) => _root[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    public double? Double(string key) => _root[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    public List<string>? Strings(string key) =>
        _root[key] is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : null)
            .Where(x => x != null).Cast<string>().ToList() : null;

    public T? Get<T>(string key)
    {
        if (_root[key] is not { } node) return default;
        try { return node.Deserialize<T>(); } catch (JsonException) { return default; }
    }

    public void Set(string key, object? value)
    {
        if (value == null) _root.Remove(key);
        else _root[key] = JsonSerializer.SerializeToNode(value);
        Save();
    }

    public void Remove(string key)
    {
        _root.Remove(key);
        Save();
    }

    private void Save()
    {
        if (_path == null) return;
        Files.WriteAtomic(_path, _root.ToJsonString(Pretty));
    }
}

public static class Files
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Пишет рядом и переименовывает: сбой посреди записи не оставит половину файла.</summary>
    public static void WriteAtomic(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp-" + Environment.ProcessId;
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            File.Move(temp, path, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static T? ReadJson<T>(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : default; }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { return default; }
    }

    public static void WriteJson<T>(string path, T value) => WriteAtomic(path, JsonSerializer.Serialize(value, Json));
}

/// <summary>Регулярки в стиле NSRegularExpression из Mac-версии.</summary>
public static class Rx
{
    private static readonly Dictionary<string, Regex> Cache = new();

    public static Regex Get(string pattern, bool ignoreCase = true)
    {
        var key = (ignoreCase ? "i:" : "c:") + pattern;
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var regex))
            {
                regex = new Regex(pattern, (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.CultureInvariant);
                Cache[key] = regex;
            }
            return regex;
        }
    }

    /// <summary>Все группы первого совпадения; пустая строка у несовпавшей группы. null — совпадения нет.</summary>
    public static string[]? Match(string pattern, string text, bool ignoreCase = true)
    {
        var m = Get(pattern, ignoreCase).Match(text);
        if (!m.Success) return null;
        var result = new string[m.Groups.Count];
        for (var i = 0; i < m.Groups.Count; i++) result[i] = m.Groups[i].Success ? m.Groups[i].Value : "";
        return result;
    }

    public static bool Has(string pattern, string text, bool ignoreCase = false) => Get(pattern, ignoreCase).IsMatch(text);

    public static string Replace(string text, string pattern, string replacement, bool ignoreCase = false) =>
        Get(pattern, ignoreCase).Replace(text, replacement);
}

public static class Num
{
    /// <summary>Число по-русски: неразрывный пробел между тысячами, запятая в дробной части, не больше maxFraction знаков.
    /// Половина округляется к чётному, как NumberFormatter на Mac.</summary>
    public static string Ru(double value, int maxFraction)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return value.ToString(CultureInfo.InvariantCulture);
        var digits = Math.Clamp(maxFraction, 0, 15);
        var rounded = Math.Abs(value) < 1e15 ? Math.Round(value, digits, MidpointRounding.ToEven) : value;
        if (rounded == 0) rounded = 0; // без «-0»
        var text = rounded.ToString("F" + digits, CultureInfo.InvariantCulture);
        var negative = text.StartsWith('-');
        if (negative) text = text[1..];
        var parts = text.Split('.');
        var whole = parts[0];
        var fraction = parts.Length > 1 ? parts[1].TrimEnd('0') : "";
        var grouped = new StringBuilder();
        for (var i = 0; i < whole.Length; i++)
        {
            if (i > 0 && (whole.Length - i) % 3 == 0) grouped.Append(' ');
            grouped.Append(whole[i]);
        }
        var result = grouped + (fraction.Length > 0 ? "," + fraction : "");
        return negative && result.Any(c => c is >= '1' and <= '9') ? "-" + result : result;
    }

    /// <summary>Число на языке интерфейса: по-русски «1 234,5», по-английски «1,234.5» (ответы калькулятора и единиц, как на Mac).</summary>
    public static string Local(double value, int maxFraction)
    {
        var ru = Ru(value, maxFraction);
        return L.Russian ? ru : EnglishFromRu(ru);
    }

    private static string EnglishFromRu(string ru)
    {
        // «1 234,5» → «1,234.5»: сначала дробная запятая в точку, потом пробелы тысяч в запятые.
        var comma = ru.LastIndexOf(',');
        var text = comma >= 0 ? ru[..comma] + "." + ru[(comma + 1)..] : ru;
        return text.Replace(' ', ',').Replace(' ', ',').Replace(' ', ',');
    }

    /// <summary>Как %.12g в Swift: для сборки выражений.</summary>
    public static string G12(double value) => value.ToString("G12", CultureInfo.InvariantCulture);

    public static double? Parse(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
}

public static class Text
{
    public static bool IsCyrillicLower(char c) => c is >= 'а' and <= 'я';
    public static bool IsAsciiLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
    public static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    /// <summary>Строка в одну строку, не длиннее limit.</summary>
    public static string OneLine(string text, int limit = 70)
    {
        var flat = string.Join(' ', text.Split(['\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return flat.Length > limit ? flat[..limit] + "…" : flat;
    }

    /// <summary>«1 дело», «2 дела», «5 дел».</summary>
    public static string Plural(int n, string one, string few, string many)
    {
        // По-английски две формы: «1 task», «5 tasks».
        if (!L.Russian && L.EnglishPlural(one, few, many) is { } en) return Math.Abs(n) == 1 ? en.One : en.Other;
        var m = Math.Abs(n) % 100;
        var last = m % 10;
        if (m is >= 11 and <= 14) return many;
        return last == 1 ? one : last is >= 2 and <= 4 ? few : many;
    }
}
