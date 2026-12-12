using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

// l10n: язык выбирается в коде (L.Russian), английские строки рядом с русскими.
namespace Visor.Core;

/// <summary>Одна запись расхода: ответ модели в журнале агента.</summary>
public sealed record UsageEntry(DateTimeOffset Date, AgentKind Agent, string Session, string Project, string Model,
    int Input, int Output, int CacheWrite, int CacheRead, int CacheWriteHour)
{
    public long Tokens => (long)Input + Output + CacheWrite + CacheRead;
}

/// <summary>Строка карточки: название, токены и цена (null: посчитать нечем, как у Codex).</summary>
public sealed record UsageLine(string Title, long Tokens, double? Cost);

public sealed record UsageSummary(UsageLine Today, UsageLine Week, List<UsageLine> Agents, List<UsageLine> Sessions);

/// <summary>Расход по дням, как UsageStats на Mac: токены и примерная цена за сегодня и неделю, по агентам и сессиям.
/// Claude Code пишет %USERPROFILE%\.claude\projects\*\&lt;сессия&gt;.jsonl с полем usage у каждого ответа,
/// Codex — %USERPROFILE%\.codex\sessions\**\rollout-*.jsonl с событиями token_count.
/// Цена только для Claude по тарифам API Anthropic: подписка столько не списывает.</summary>
public static class UsageStats
{
    /// <summary>Доллары за миллион токенов: вход, выход, чтение кеша.</summary>
    public static readonly (string Prefix, double Input, double Output, double CacheRead)[] Prices =
    [
        ("claude-fable-5-2", 8, 40, 0.20), ("claude-mythos-5-2", 8, 40, 0.20),
        ("claude-fable-5", 10, 50, 1.0), ("claude-mythos-5", 10, 50, 1.0),
        ("claude-opus-5-5", 4, 20, 0.20), ("claude-opus", 5, 25, 0.50),
        ("claude-sonnet-5-5", 2, 10, 0.10), ("claude-sonnet-5", 2, 10, 0.20), ("claude-sonnet", 3, 15, 0.30),
        ("claude-haiku-5-5", 0.10, 0.50, 0.01), ("claude-haiku", 1, 5, 0.10),
    ];

    /// <summary>Цена записи в долларах. Запись кеша на 5 минут стоит 1,25 входа, на час — 2 входа. null: модель не Claude.</summary>
    public static double? Cost(UsageEntry e)
    {
        var price = Prices.FirstOrDefault(p => e.Model.StartsWith(p.Prefix, StringComparison.Ordinal));
        if (price.Prefix == null) return null;
        double hour = e.CacheWriteHour, five = Math.Max(0, e.CacheWrite - e.CacheWriteHour);
        var dollars = e.Input * price.Input + e.Output * price.Output + five * price.Input * 1.25 + hour * price.Input * 2 + e.CacheRead * price.CacheRead;
        return dollars / 1_000_000;
    }

    private static int Int(JsonNode? n) =>
        n is JsonValue v ? (v.TryGetValue<int>(out var i) ? i : v.TryGetValue<long>(out var l) ? (int)Math.Min(l, int.MaxValue) : v.TryGetValue<double>(out var d) ? (int)d : 0) : 0;

    private static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static DateTimeOffset? Date(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    private static string Folder(string path) => path.TrimEnd('/', '\\').Split('/', '\\').LastOrDefault() ?? "";

    /// <summary>Строка журнала Claude Code. Ответ модели записывается несколькими строками с одним message.id:
    /// id возвращается, чтобы считать каждый ответ один раз.</summary>
    public static (string Id, UsageEntry Entry)? ClaudeLine(string line, string session)
    {
        if (!line.Contains("\"usage\"", StringComparison.Ordinal)) return null;
        JsonObject? obj;
        try { obj = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { return null; }
        if (obj?["message"] is not JsonObject message || message["usage"] is not JsonObject usage || Date(Str(obj["timestamp"])) is not { } stamp) return null;
        var id = Str(message["id"]) is { Length: > 0 } mid ? mid : Str(obj["requestId"]) is { Length: > 0 } rid ? rid : Guid.NewGuid().ToString();
        var entry = new UsageEntry(stamp, AgentKind.Claude, session, Folder(Str(obj["cwd"])), Str(message["model"]),
            Int(usage["input_tokens"]), Int(usage["output_tokens"]), Int(usage["cache_creation_input_tokens"]),
            Int(usage["cache_read_input_tokens"]), Int(usage["cache_creation"]?["ephemeral_1h_input_tokens"]));
        return (id, entry);
    }

    /// <summary>Журнал Codex: модель из turn_context, расход каждого ответа из token_count (last_token_usage).</summary>
    public static List<UsageEntry> CodexLines(IEnumerable<string> lines, string session)
    {
        string model = "", project = "";
        var entries = new List<UsageEntry>();
        foreach (var line in lines)
        {
            if (line.Length < 2) continue;
            JsonObject? obj;
            try { obj = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { continue; }
            if (obj?["payload"] is not JsonObject payload) continue;
            if (Str(payload["model"]) is { Length: > 0 } name) model = name;
            if (Str(payload["cwd"]) is { Length: > 0 } cwd) project = Folder(cwd);
            if (Str(payload["type"]) != "token_count" || Date(Str(obj["timestamp"])) is not { } stamp
                || payload["info"]?["last_token_usage"] is not JsonObject last) continue;
            var cached = Int(last["cached_input_tokens"]);
            entries.Add(new UsageEntry(stamp, AgentKind.Codex, session, project, model,
                Math.Max(0, Int(last["input_tokens"]) - cached), Int(last["output_tokens"]), 0, cached, 0));
        }
        return entries;
    }

    /// <summary>Итоги: сегодня, последние 7 дней, по агентам и по сессиям (3 самые расходные за неделю).</summary>
    public static UsageSummary Summarize(List<UsageEntry> entries, DateTimeOffset now, TimeZoneInfo? zone = null, bool? russian = null)
    {
        var ru = russian ?? L.Russian;
        var tz = zone ?? TimeZoneInfo.Local;
        var localNow = TimeZoneInfo.ConvertTime(now, tz);
        var dayStart = new DateTimeOffset(localNow.Date, localNow.Offset);
        var weekStart = dayStart.AddDays(-6);
        UsageLine Line(string title, List<UsageEntry> items)
        {
            var costs = items.Select(Cost).ToList();
            var known = costs.Where(c => c != null).Select(c => c!.Value).ToList();
            return new UsageLine(title, items.Sum(i => i.Tokens), known.Count == 0 && items.Count > 0 ? null : known.Sum());
        }
        var week = entries.Where(e => e.Date >= weekStart && e.Date <= now).ToList();
        var agents = week.GroupBy(e => e.Agent).Select(g => Line(g.Key.Name(), g.ToList())).OrderByDescending(l => l.Tokens).ToList();
        var sessions = week.GroupBy(e => e.Session).Select(g =>
            {
                var project = g.Last().Project;
                return Line(project.Length > 0 ? project : ru ? "сессия" : "session", g.ToList());
            })
            .OrderByDescending(l => l.Cost ?? 0).ThenByDescending(l => l.Tokens).Take(3).ToList();
        return new UsageSummary(Line(ru ? "Сегодня" : "Today", week.Where(e => e.Date >= dayStart).ToList()),
            Line(ru ? "7 дней" : "7 days", week), agents, sessions);
    }

    /// <summary>«1,2 млн», «340 тыс.» / «1.2M», «340K».</summary>
    public static string TokensText(long count, bool? russian = null)
    {
        var ru = russian ?? L.Russian;
        double value = count;
        var (number, unit) = value >= 1_000_000 ? (value / 1_000_000, ru ? " млн" : "M") : value >= 1_000 ? (value / 1_000, ru ? " тыс." : "K") : (value, "");
        var text = number.ToString(number >= 100 || unit.Length == 0 ? "F0" : "F1", CultureInfo.InvariantCulture);
        if (ru) text = text.Replace('.', ',');
        return text + unit;
    }

    public static string CostText(double? cost)
    {
        if (cost is not { } c) return "—";
        return c is > 0 and < 0.01 ? "≈ <$0.01" : "≈ $" + c.ToString("F2", CultureInfo.InvariantCulture);
    }

    /// <summary>Читает журналы за последние 8 дней. Старые файлы пропускаются по дате изменения.
    /// Журналы Claude Code бывают по сотне мегабайт: разбираются только строки с «"usage"».</summary>
    public static List<UsageEntry> Load(DateTimeOffset now, string? home = null)
    {
        var root = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cutoff = now.AddDays(-8);
        IEnumerable<string> Recent(string folder)
        {
            if (!Directory.Exists(folder)) return [];
            try
            {
                return Directory.EnumerateFiles(folder, "*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(f => File.GetLastWriteTimeUtc(f) >= cutoff.UtcDateTime).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
        var entries = new List<UsageEntry>();
        var seen = new HashSet<string>();
        foreach (var file in Recent(Path.Combine(root, ".claude", "projects")))
        {
            var session = Path.GetFileNameWithoutExtension(file);
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                {
                    if (ClaudeLine(line, session) is not { } parsed || parsed.Entry.Date < cutoff || !seen.Add(parsed.Id)) continue;
                    entries.Add(parsed.Entry);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var file in Recent(Path.Combine(root, ".codex", "sessions")))
        {
            try
            {
                var lines = ReadShared(file);
                entries.AddRange(CodexLines(lines, Path.GetFileNameWithoutExtension(file)).Where(e => e.Date >= cutoff));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return entries;
    }

    private static List<string> ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines;
    }
}
