using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

public enum DevSub { System, Ports, GitHub, Vercel }

public static class DevSubs
{
    public static string Title(this DevSub s) => s switch
    {
        DevSub.System => "Система",
        DevSub.Ports => "Порты",
        DevSub.GitHub => "GitHub",
        _ => "Vercel",
    };
}

public sealed record ListeningPort(int Port, int Pid, string Process, string Address);

public enum CIState { Unknown, Pending, Success, Failure }

public sealed record PullRequest(int Number, string Title, string Repo, string Url, string Sha, CIState CI = CIState.Unknown);

public enum DeployState { Building, Ready, Error, Canceled, Queued, Unknown }

public sealed record Deployment(string Id, string Name, string Url, DeployState State, DateTimeOffset Created);

/// <summary>Снимок системы для вкладки Dev.</summary>
public sealed record SystemSnapshot(double Cpu, ulong MemoryUsed, ulong MemoryTotal, int? Battery, bool OnPower, bool Charging, int? MinutesLeft);

public sealed record HotProcess(int Pid, string Name, double Cpu, ulong Memory);

public static class DevApi
{
    /// <summary>Вывод «netstat -ano -p TCP»: строки LISTENING, порт из локального адреса, PID в конце.</summary>
    public static List<ListeningPort> ParsePorts(string text, Func<int, string> processName)
    {
        var seen = new HashSet<int>();
        var result = new List<ListeningPort>();
        foreach (var raw in text.Split('\n'))
        {
            var parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5 || !parts[0].StartsWith("TCP", StringComparison.OrdinalIgnoreCase)) continue;
            if (!parts[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
            var local = parts[1];
            var colon = local.LastIndexOf(':');
            if (colon < 0 || !int.TryParse(local[(colon + 1)..], out var port) || !int.TryParse(parts[4], out var pid)) continue;
            // Системные службы на 135, 445 и прочих низких портах к разработке не относятся.
            if (port < 1024 || pid <= 4 || !seen.Add(port)) continue;
            result.Add(new ListeningPort(port, pid, processName(pid), local[..colon]));
        }
        return result.OrderBy(p => p.Port).ToList();
    }

    public static List<PullRequest> ParsePulls(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["items"] is not JsonArray items) return [];
            return items.OfType<JsonObject>().Select(i =>
            {
                var repoUrl = i["repository_url"]?.GetValue<string>() ?? "";
                var repo = string.Join('/', repoUrl.Split('/').TakeLast(2));
                return new PullRequest(i["number"]?.GetValue<int>() ?? 0, i["title"]?.GetValue<string>() ?? "", repo,
                    i["html_url"]?.GetValue<string>() ?? "", "");
            }).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    public static string? ParseHeadSha(string json)
    {
        try { return JsonNode.Parse(json)?["head"]?["sha"]?.GetValue<string>(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Проверки коммита: хоть одна упала — красный, хоть одна идёт — жёлтый, все прошли — зелёный.</summary>
    public static CIState ParseChecks(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["check_runs"] is not JsonArray runs || runs.Count == 0) return CIState.Unknown;
            var list = runs.OfType<JsonObject>().ToList();
            if (list.Any(r => r["conclusion"]?.GetValue<string>() is "failure" or "timed_out" or "cancelled" or "action_required")) return CIState.Failure;
            if (list.Any(r => r["status"]?.GetValue<string>() != "completed")) return CIState.Pending;
            return CIState.Success;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return CIState.Unknown; }
    }

    public static List<Deployment> ParseDeployments(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["deployments"] is not JsonArray items) return [];
            return items.OfType<JsonObject>().Select(d =>
            {
                var state = (d["state"] ?? d["readyState"])?.GetValue<string>()?.ToUpperInvariant() switch
                {
                    "BUILDING" or "INITIALIZING" => DeployState.Building,
                    "READY" => DeployState.Ready,
                    "ERROR" => DeployState.Error,
                    "CANCELED" => DeployState.Canceled,
                    "QUEUED" => DeployState.Queued,
                    _ => DeployState.Unknown,
                };
                var created = d["created"] is JsonValue c && c.TryGetValue<long>(out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : DateTimeOffset.UtcNow;
                var url = d["url"]?.GetValue<string>() ?? "";
                return new Deployment(d["uid"]?.GetValue<string>() ?? url, d["name"]?.GetValue<string>() ?? "", url.Length > 0 ? "https://" + url : "", state, created);
            }).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    public sealed class TokenFailure() : Exception("token");

    public static async Task<string> Get(HttpClient http, string url, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.UserAgent.ParseAdd("Visor");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await http.SendAsync(request);
        if ((int)response.StatusCode is 401 or 403) throw new TokenFailure();
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    public static async Task<List<PullRequest>> FetchPulls(HttpClient http, string token)
    {
        var list = ParsePulls(await Get(http, "https://api.github.com/search/issues?q=is:pr+is:open+author:@me&per_page=10", token));
        var result = new List<PullRequest>();
        foreach (var pr in list)
        {
            var ci = CIState.Unknown;
            var sha = "";
            try
            {
                sha = ParseHeadSha(await Get(http, $"https://api.github.com/repos/{pr.Repo}/pulls/{pr.Number}", token)) ?? "";
                if (sha.Length > 0) ci = ParseChecks(await Get(http, $"https://api.github.com/repos/{pr.Repo}/commits/{sha}/check-runs", token));
            }
            catch (HttpRequestException) { }
            result.Add(pr with { Sha = sha, CI = ci });
        }
        return result;
    }

    public static async Task<List<Deployment>> FetchDeployments(HttpClient http, string token) =>
        ParseDeployments(await Get(http, "https://api.vercel.com/v6/deployments?limit=10", token));
}
