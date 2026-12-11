using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

/// <summary>Проверка новой версии по последнему релизу на GitHub (как UpdateChecker.swift на Mac).</summary>
public static class Updates
{
    public const string Repository = "beks0928/visor";
    public const string LatestUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";
    public const string InstallScript = "https://raw.githubusercontent.com/" + Repository + "/main/windows/scripts/install.ps1";
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    public sealed record Release(string Version, string? Page);

    /// <summary>Файл релиза для этого компьютера: без него релиз не предлагается (например, если в нём только Mac-версия).</summary>
    public static string Asset(bool arm) => arm ? "Visor-Windows-arm64.zip" : "Visor-Windows-x64.zip";

    /// <summary>Ответ GET /repos/…/releases/latest. Черновики и предварительные выпуски не предлагаются.</summary>
    public static Release? Parse(string json, string asset)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || o["tag_name"] is not JsonValue tag || !tag.TryGetValue<string>(out var name)) return null;
            if (o["draft"] is JsonValue d && d.TryGetValue<bool>(out var draft) && draft) return null;
            if (o["prerelease"] is JsonValue p && p.TryGetValue<bool>(out var pre) && pre) return null;
            var assets = (o["assets"] as JsonArray ?? []).OfType<JsonObject>().Select(a => a["name"]?.GetValue<string>()).ToList();
            if (!assets.Contains(asset)) return null;
            return new Release(Version(name), o["html_url"]?.GetValue<string>());
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>«v0.1.12» → «0.1.12».</summary>
    public static string Version(string tag) => tag.Trim().TrimStart('v', 'V');

    /// <summary>Сравнение по числам: 0.1.10 новее 0.1.9.</summary>
    public static bool IsNewer(string candidate, string installed)
    {
        static int[] Parts(string text) => Version(text).Split('.')
            .Select(p => int.TryParse(new string(p.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : 0).ToArray();
        var a = Parts(candidate);
        var b = Parts(installed);
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    public static bool Due(DateTimeOffset? checkedAt, DateTimeOffset now) => checkedAt is not { } at || now - at >= Interval;
}
