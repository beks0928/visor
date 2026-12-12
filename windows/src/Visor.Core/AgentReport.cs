using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// l10n: язык выбирается в коде (L.Russian), английские строки рядом с русскими.
namespace Visor.Core;

/// <summary>Итог работы агента одной строкой: «Готово: 4 файла, +120 −30, тесты прошли». Как AgentReport на Mac:
/// цифры из git в папке сессии (незакоммиченные изменения и новые файлы), тесты — из журнала Claude Code.</summary>
public sealed record AgentReport(int Files, int Insertions, int Deletions, bool? Tests)
{
    public string Text(bool? russian = null)
    {
        var ru = russian ?? L.Russian;
        var parts = new List<string>
        {
            ru ? $"Готово: {Files} {AgentReports.FilesWord(Files, true)}" : $"Done: {Files} {AgentReports.FilesWord(Files, false)}",
            $"+{Insertions} −{Deletions}",
        };
        if (Tests is { } passed) parts.Add(ru ? (passed ? "тесты прошли" : "тесты упали") : (passed ? "tests passed" : "tests failed"));
        return string.Join(", ", parts);
    }
}

public static class AgentReports
{
    /// <summary>«1 файл», «2 файла», «5 файлов».</summary>
    public static string FilesWord(int count, bool russian)
    {
        if (!russian) return count == 1 ? "file" : "files";
        int tens = count % 100, ones = count % 10;
        if (tens is >= 11 and <= 14) return "файлов";
        if (ones == 1) return "файл";
        return ones is >= 2 and <= 4 ? "файла" : "файлов";
    }

    /// <summary>Вывод git diff --numstat: «12\t3\tпуть». У двоичных файлов вместо чисел «-»: файл без строк.</summary>
    public static (int Files, int Insertions, int Deletions) Numstat(string text)
    {
        int files = 0, plus = 0, minus = 0;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\t', 3);
            if (parts.Length != 3) continue;
            files++;
            plus += int.TryParse(parts[0], out var p) ? p : 0;
            minus += int.TryParse(parts[1], out var m) ? m : 0;
        }
        return (files, plus, minus);
    }

    private static readonly string[] TestPatterns =
    [
        @"\b(npm|pnpm|yarn|bun)( run)? test", @"\b(pytest|jest|vitest|mocha|rspec|phpunit|ctest)\b",
        @"\b(swift|go|cargo|dotnet|mix|deno) test\b", @"\bxcodebuild\b.*\btest\b", @"\b(gradlew?|mvn) .*\btest\b",
        @"\bpython3? -m (pytest|unittest)\b", @"\bmake (test|check)\b",
    ];

    /// <summary>Команда похожа на запуск тестов.</summary>
    public static bool IsTestCommand(string command)
    {
        var text = command.ToLowerInvariant();
        return TestPatterns.Any(p => Regex.IsMatch(text, p));
    }

    /// <summary>Результат последней команды тестов в журнале Claude Code (JSON по строке на событие).
    /// Команда идёт в сообщении агента (tool_use), её итог — в следующем (tool_result с is_error).</summary>
    public static bool? TestsPassed(string transcript)
    {
        var testIds = new HashSet<string>();
        bool? last = null;
        foreach (var line in transcript.Split('\n'))
        {
            if (line.Length < 2) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(line); } catch (JsonException) { continue; }
            if (node?["message"]?["content"] is not JsonArray content) continue;
            foreach (var item in content.OfType<JsonObject>())
            {
                switch (Str(item["type"]))
                {
                    case "tool_use" when (Str(item["name"]) is "Bash" or "PowerShell") && Str(item["id"]) is { } id
                                         && Str(item["input"]?["command"]) is { } command && IsTestCommand(command):
                        testIds.Add(id);
                        break;
                    case "tool_result" when Str(item["tool_use_id"]) is { } used && testIds.Contains(used):
                        last = !(item["is_error"] is JsonValue v && v.TryGetValue<bool>(out var error) && error);
                        break;
                }
            }
        }
        return last;
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Где git: в PATH, а если Visor запущен с коротким PATH — в обычной папке Git для Windows.</summary>
    public static string GitPath()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "git.exe", "git" })
            {
                var path = Path.Combine(dir.Trim('"'), name);
                if (File.Exists(path)) return path;
            }
        }
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            var path = Path.Combine(root, "Git", "cmd", "git.exe");
            if (root.Length > 0 && File.Exists(path)) return path;
        }
        return "git";
    }

    /// <summary>Запускает git в папке и возвращает вывод. null: git нет, папки нет или команда упала.</summary>
    public static async Task<string?> Git(string folder, params string[] arguments)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
        var info = new ProcessStartInfo(GitPath())
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = folder,
        };
        info.ArgumentList.Add("-C");
        info.ArgumentList.Add(folder);
        // Пути с русскими буквами без экранирования \320\277.
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("core.quotepath=false");
        foreach (var a in arguments) info.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(info);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                return null;
            }
            // git diff --no-index выходит с кодом 1, когда разница есть: это не ошибка.
            return process.ExitCode is 0 or 1 ? await output : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
    }

    /// <summary>Отчёт по папке сессии. null: это не репозиторий git и тестов не было, или изменений нет.</summary>
    public static async Task<AgentReport?> Make(string cwd, string? transcriptPath)
    {
        if ((await Git(cwd, "rev-parse", "--is-inside-work-tree"))?.Trim() != "true") return null;
        var (files, plus, minus) = Numstat(await Git(cwd, "diff", "HEAD", "--numstat") ?? "");
        // Новые файлы git diff не показывает: считаем их сами, строки только у текстовых до мегабайта.
        foreach (var path in (await Git(cwd, "ls-files", "--others", "--exclude-standard") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            files++;
            var full = Path.Combine(cwd, path.Trim().Replace('/', Path.DirectorySeparatorChar));
            try
            {
                var info = new FileInfo(full);
                if (!info.Exists || info.Length >= 1_000_000) continue;
                var text = await File.ReadAllTextAsync(full);
                if (text.Contains('\0')) continue;
                plus += text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        bool? tests = null;
        if (transcriptPath != null)
        {
            try { tests = File.Exists(transcriptPath) ? TestsPassed(await File.ReadAllTextAsync(transcriptPath)) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (files == 0 && tests == null) return null;
        return new AgentReport(files, plus, minus, tests);
    }

    /// <summary>Полный diff папки вместе с новыми файлами — для «Открыть изменения». null: показать нечего.</summary>
    public static async Task<string?> Changes(string cwd)
    {
        var diff = new StringBuilder(await Git(cwd, "diff", "HEAD") ?? "");
        foreach (var path in (await Git(cwd, "ls-files", "--others", "--exclude-standard") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            diff.Append(await Git(cwd, "diff", "--no-index", "--", "NUL", path.Trim()) ?? "");
        return diff.Length == 0 ? null : diff.ToString();
    }
}
