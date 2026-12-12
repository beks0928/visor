using System.IO.Compression;
using System.Security.Cryptography;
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

    /// <summary>Файл с контрольными суммами архивов Windows в том же релизе.</summary>
    public const string SumsName = "SHA256SUMS-windows";

    /// <summary>Архивы принимаются только со страницы релизов этого репозитория.</summary>
    public const string DownloadPrefix = "https://github.com/" + Repository + "/releases/download/";

    public sealed record Release(string Version, string? Page, string? AssetUrl = null, string? SumsUrl = null);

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
            var files = (o["assets"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var assets = files.Select(a => a["name"]?.GetValue<string>()).ToList();
            if (!assets.Contains(asset)) return null;
            string? Url(string file) => files.FirstOrDefault(a => a["name"]?.GetValue<string>() == file)?["browser_download_url"] is JsonValue u
                && u.TryGetValue<string>(out var url) && Trusted(url) ? url : null;
            return new Release(Version(name), o["html_url"]?.GetValue<string>(), Url(asset), Url(SumsName));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    public static bool Trusted(string? url) => url != null && url.StartsWith(DownloadPrefix, StringComparison.Ordinal);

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

    /// <summary>Показывать ли вопрос «Вышла версия X. Обновить?»: версия новее установленной и её не отложили кнопкой «Позже».</summary>
    public static bool ShouldPrompt(string? latest, string current, bool postponed) =>
        latest != null && !postponed && IsNewer(latest, current);

    /// <summary>Сумма архива из файла SHA256SUMS-windows (строки «сумма  имя», как печатает shasum).</summary>
    public static string? ExpectedSum(string sums, string asset)
    {
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[^1].TrimStart('*') != asset) continue;
            var sum = parts[0].ToLowerInvariant();
            return sum.Length == 64 && sum.All(Uri.IsHexDigit) ? sum : null;
        }
        return null;
    }

    public static string Sha256(Stream stream) => Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();

    /// <summary>Форма отзыва на GitHub (как Feedback.swift на Mac): в отчёт об ошибке подставляются версия Visor и система.
    /// Поле формы для системы называется macos: форма общая для обеих версий.</summary>
    public static string FeedbackUrl(bool bug, string version, string system)
    {
        var url = $"https://github.com/{Repository}/issues/new?template={(bug ? "bug" : "feature")}.yml";
        return bug ? $"{url}&version={Uri.EscapeDataString(version)}&macos={Uri.EscapeDataString(system)}" : url;
    }
}

/// <summary>Установка новой версии на место текущей: сверка суммы, распаковка, текущий exe → .old, новый на его место.</summary>
public static class UpdateInstaller
{
    public sealed class Failure(string message) : Exception(message);

    public const string ExeName = "Visor.exe";

    public static string OldPath(string exePath) => exePath + ".old";

    /// <summary>Ставит архив zipPath. Если сумма не сошлась или архив не тот, бросает Failure и ничего не меняет.</summary>
    public static void Apply(string zipPath, string sums, string asset, string exePath)
    {
        if (Updates.ExpectedSum(sums, asset) is not { } expected)
            throw new Failure(L.T($"В релизе нет контрольной суммы для {asset}. Обновление не поставлено."));
        string actual;
        try
        {
            using var file = File.OpenRead(zipPath);
            actual = Updates.Sha256(file);
        }
        catch (IOException e) { throw new Failure(L.T("Не удалось прочитать скачанный архив: ") + e.Message); }
        if (actual != expected)
            throw new Failure("Контрольная сумма архива не сошлась: файл повреждён или подменён. Обновление не поставлено.");

        var fresh = exePath + ".new";
        var old = OldPath(exePath);
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, ExeName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new Failure(L.T($"В архиве нет {ExeName}. Обновление не поставлено."));
                if (entry.Length == 0) throw new Failure(L.T($"{ExeName} в архиве пустой. Обновление не поставлено."));
                entry.ExtractToFile(fresh, true);
            }
            // Работающий exe в Windows нельзя перезаписать, но можно переименовать.
            if (File.Exists(old)) File.Delete(old);
            File.Move(exePath, old);
            try { File.Move(fresh, exePath); }
            catch (Exception)
            {
                File.Move(old, exePath);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            try { if (File.Exists(fresh)) File.Delete(fresh); } catch (Exception) { }
            throw new Failure(e is UnauthorizedAccessException
                ? "Нет прав на запись в папку Visor. Обновите командой из README."
                : L.T("Не удалось заменить Visor.exe: ") + e.Message);
        }
        catch (Failure)
        {
            try { if (File.Exists(fresh)) File.Delete(fresh); } catch (Exception) { }
            throw;
        }
    }

    /// <summary>Прежняя версия после обновления удаляется при следующем запуске.</summary>
    public static void CleanUp(string exePath)
    {
        try { if (File.Exists(OldPath(exePath))) File.Delete(OldPath(exePath)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
