using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

/// <summary>Чтение и запись чужого файла настроек (settings.json, hooks.json). Непонятный файл не считается пустым,
/// перед записью всегда датированная копия, записывается только то, что человеку показали, и только если файл с тех пор не менялся.</summary>
public static class SafeJsonFile
{
    public sealed class Failure(string message) : Exception(message);

    public static Failure Unreadable(string n) => new(L.T($"Файл {n} не читается. Visor его не трогал."));
    public static Failure Invalid(string n) => new(L.T($"Файл {n} не является корректным JSON. Visor его не трогал."));
    public static Failure Changed(string n) => new(L.T($"Файл {n} изменился после показа. Ничего не записано: посмотрите изменения ещё раз."));
    public static Failure BackupFailed(string n) => new(L.T($"Не удалось сделать копию {n}. Ничего не записано."));
    public static Failure WriteFailed(string n) => new(L.T($"Не удалось записать {n}. Оригинал не тронут."));
    public static Failure Unexpected(string n) => new(L.T($"В {n} раздел hooks имеет неожиданный вид. Visor его не трогал."));

    /// <summary>Объект и байты, из которых он прочитан. Нет файла: пустой объект и null.</summary>
    public static (JsonObject Object, byte[]? Bytes) Read(string path)
    {
        if (!File.Exists(path)) return (new JsonObject(), null);
        var name = Path.GetFileName(path);
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); } catch (Exception) { throw Unreadable(name); }
        if (bytes.All(b => b is 0x20 or 0x09 or 0x0A or 0x0D)) return (new JsonObject(), bytes);
        try
        {
            var text = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
            if (JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is JsonObject obj)
                return (obj, bytes);
        }
        catch (JsonException) { }
        throw Invalid(name);
    }

    /// <summary>Возвращает путь копии, либо null, если файла ещё не было.</summary>
    public static string? Write(byte[] data, string path, byte[]? original, Func<DateTime>? now = null)
    {
        var name = Path.GetFileName(path);
        var exists = File.Exists(path);
        byte[]? current = null;
        if (exists)
        {
            try { current = File.ReadAllBytes(path); } catch (Exception) { throw Unreadable(name); }
        }
        if (!(current == null && original == null || current != null && original != null && current.AsSpan().SequenceEqual(original)))
            throw Changed(name);

        string? backup = null;
        if (exists)
        {
            backup = FreeBackupPath(path, (now ?? (() => DateTime.Now))());
            try { File.Copy(path, backup); } catch (Exception) { throw BackupFailed(name); }
        }
        else Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Пишем рядом и переименовываем: сбой посреди записи не оставит половину файла.
        var temp = path + ".visor-" + Environment.ProcessId;
        try
        {
            File.WriteAllBytes(temp, data);
            File.Move(temp, path, true);
        }
        catch (Exception)
        {
            try { File.Delete(temp); } catch (IOException) { }
            throw WriteFailed(name);
        }
        return backup;
    }

    private static string FreeBackupPath(string path, DateTime now)
    {
        var baseName = $"{path}.bak-{now:yyyyMMdd-HHmmss}";
        var candidate = baseName;
        for (var n = 2; File.Exists(candidate); n++) candidate = $"{baseName}-{n}";
        return candidate;
    }
}

public sealed record HookEvent(string Name, int Timeout, int Wait, string? Status = null, string? Matcher = null);

public enum AgentTarget { Claude, Codex, Gemini, Qwen }

public static class AgentTargets
{
    public static readonly AgentTarget[] All = [AgentTarget.Claude, AgentTarget.Codex, AgentTarget.Gemini, AgentTarget.Qwen];
    public static readonly AgentTarget[] DefaultPinned = [AgentTarget.Claude, AgentTarget.Codex, AgentTarget.Gemini];

    /// <summary>Тесты подменяют домашнюю папку.</summary>
    public static string? HomeOverride { get; set; }
    private static string Home => HomeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string Key(this AgentTarget t) => t.ToString().ToLowerInvariant();

    public static AgentKind Kind(this AgentTarget t) => t switch
    {
        AgentTarget.Claude => AgentKind.Claude,
        AgentTarget.Codex => AgentKind.Codex,
        AgentTarget.Gemini => AgentKind.Gemini,
        _ => AgentKind.Qwen,
    };

    public static string Title(this AgentTarget t) => t.Kind().Name();

    private static string Relative(this AgentTarget t) => t switch
    {
        AgentTarget.Claude => ".claude/settings.json",
        AgentTarget.Codex => ".codex/hooks.json",
        AgentTarget.Gemini => ".gemini/settings.json",
        _ => ".qwen/settings.json",
    };

    public static string DisplayPath(this AgentTarget t) => "~/" + t.Relative();
    public static string FilePath(this AgentTarget t) => Path.Combine(Home, t.Relative().Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Gemini CLI считает тайм-аут хука в миллисекундах, остальные в секундах.</summary>
    public static int TimeoutScale(this AgentTarget t) => t == AgentTarget.Gemini ? 1000 : 1;

    public static HookEvent[] Events(this AgentTarget t) => t switch
    {
        AgentTarget.Gemini =>
        [
            new("SessionStart", 10, 3), new("SessionEnd", 10, 3), new("BeforeAgent", 10, 3),
            new("BeforeTool", 10, 3, Matcher: "*"), new("AfterTool", 10, 3, Matcher: "*"), new("Notification", 10, 3), new("AfterAgent", 10, 3),
        ],
        AgentTarget.Qwen =>
        [
            new("SessionStart", 10, 3), new("SessionEnd", 10, 3), new("UserPromptSubmit", 10, 3), new("PreToolUse", 10, 3),
            new("PostToolUse", 10, 3), new("Notification", 10, 3), new("Stop", 10, 3),
        ],
        AgentTarget.Claude =>
        [
            new("SessionStart", 10, 3), new("SessionEnd", 10, 3), new("UserPromptSubmit", 10, 3), new("PreToolUse", 10, 3),
            new("PostToolUse", 10, 3), new("PermissionRequest", 120, 118), new("Notification", 10, 3), new("Stop", 10, 3), new("StopFailure", 10, 3),
        ],
        _ =>
        [
            new("SessionStart", 10, 3), new("UserPromptSubmit", 10, 3), new("PreToolUse", 10, 3),
            new("PermissionRequest", 120, 118, Status: "Ждёт ответа в Visor"), new("PostToolUse", 10, 3), new("Stop", 10, 3),
            new("Interrupt", 3, 2), new("SessionEnd", 3, 2),
        ],
    };
}

public sealed record DiffLine(bool Added, string Text);

public enum InstallFeature { Hooks, Limits }

public sealed record InstallPlan(AgentTarget Target, bool Install, byte[]? Original, byte[] After, List<DiffLine> Diff,
    InstallFeature Feature = InstallFeature.Hooks, string? PreviousStatusLine = null, bool RestoresPrevious = false)
{
    public bool IsNoop => Diff.Count == 0;
    public bool HasBackup => Original != null;
}

/// <summary>Скрипты, которые агент вызывает как хук. Они только перекладывают JSON агента в канал приложения
/// и печатают ответ. Если приложение не запущено, выходят сразу и всегда с кодом 0: агента они не задерживают.</summary>
public static class HookRelay
{
    public static string Script(string pipe) => $$"""
        # Visor: ретранслятор хуков. Аргументы: агент (claude, codex…) и сколько секунд ждать ответа.
        param([string]$Agent = 'claude', [int]$Wait = 3)
        $ErrorActionPreference = 'SilentlyContinue'
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $body = [Console]::In.ReadToEnd() -replace "[`r`n]", ''
        $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', '{{pipe}}', [IO.Pipes.PipeDirection]::InOut)
        try { $pipe.Connect(300) } catch { exit 0 }
        $utf8 = [Text.UTF8Encoding]::new($false)
        $writer = [IO.StreamWriter]::new($pipe, $utf8)
        $writer.AutoFlush = $true
        $writer.Write('{"visor_agent":"' + $Agent + '"}' + "`n" + $body + "`n")
        $reader = [IO.StreamReader]::new($pipe, $utf8)
        $line = $reader.ReadLineAsync()
        if ($line.Wait($Wait * 1000) -and $line.Result) { [Console]::Out.Write($line.Result) }
        $pipe.Dispose()
        exit 0
        """;

    /// <summary>Строка состояния Claude Code. Отдаёт лимиты приложению и печатает вывод прежней строки, если она была.</summary>
    public static string StatusScript(string pipe) => $$"""
        # Visor: строка состояния Claude Code. Всегда выходит с кодом 0.
        $ErrorActionPreference = 'SilentlyContinue'
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $in = [Console]::In.ReadToEnd()
        $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', '{{pipe}}', [IO.Pipes.PipeDirection]::Out)
        try {
          $pipe.Connect(200)
          $writer = [IO.StreamWriter]::new($pipe, [Text.UTF8Encoding]::new($false))
          $writer.Write('{"visor_agent":"claude-status"}' + "`n" + ($in -replace "[`r`n]", '') + "`n")
          $writer.Flush()
        } catch {}
        $pipe.Dispose()
        $prev = Join-Path $env:APPDATA 'Visor\statusline-previous.txt'
        if ((Test-Path $prev) -and ((Get-Item $prev).Length -gt 0)) {
          $cmd = Get-Content $prev -Raw
          if (Get-Command bash -ErrorAction SilentlyContinue) { $in | bash -c $cmd } else { $in | cmd /c $cmd }
        }
        exit 0
        """;

    public static void Install()
    {
        Directory.CreateDirectory(VisorPaths.BinDir);
        File.WriteAllText(VisorPaths.RelayPath, Script(VisorPaths.PipeName), new UTF8Encoding(true));
        File.WriteAllText(VisorPaths.StatusRelayPath, StatusScript(VisorPaths.PipeName), new UTF8Encoding(true));
    }

    public static string Command(string script, params string[] args) =>
        $"powershell -NoProfile -ExecutionPolicy Bypass -File \"{VisorPaths.Slashed(script)}\"" + (args.Length > 0 ? " " + string.Join(' ', args) : "");
}

public static class AgentInstaller
{
    /// <summary>Признак нашей записи: путь к нашему ретранслятору (visor-hook или visor-statusline).</summary>
    private const string Marker = "/Visor/bin/visor-";

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static bool IsOurs(JsonNode? command) =>
        command is JsonValue v && v.TryGetValue<string>(out var s) && s.Replace('\\', '/').Contains(Marker, StringComparison.OrdinalIgnoreCase);

    public static bool IsInstalled(AgentTarget target, InstallFeature feature = InstallFeature.Hooks)
    {
        JsonObject obj;
        try { obj = SafeJsonFile.Read(target.FilePath()).Object; } catch (SafeJsonFile.Failure) { return false; }
        if (feature == InstallFeature.Limits) return IsOurs(obj["statusLine"]?["command"]);
        if (obj["hooks"] is not JsonObject hooks) return false;
        return hooks.Any(p => p.Value is JsonArray groups && groups.OfType<JsonObject>()
            .Any(g => g["hooks"] is JsonArray inner && inner.OfType<JsonObject>().Any(h => IsOurs(h["command"]))));
    }

    /// <summary>Только наши записи: чужие хуки остаются нетронутыми.</summary>
    private static JsonArray RemovingOurs(JsonArray groups)
    {
        var result = new JsonArray();
        foreach (var node in groups)
        {
            if (node is not JsonObject group || group["hooks"] is not JsonArray inner)
            {
                result.Add(node?.DeepClone());
                continue;
            }
            var kept = inner.Where(h => !(h is JsonObject o && IsOurs(o["command"]))).Select(h => h?.DeepClone()).ToList();
            if (kept.Count == inner.Count) { result.Add(group.DeepClone()); continue; }
            if (kept.Count == 0) continue;
            var copy = (JsonObject)group.DeepClone();
            copy["hooks"] = new JsonArray(kept.ToArray());
            result.Add(copy);
        }
        return result;
    }

    private static byte[] Serialize(JsonObject obj) => Encoding.UTF8.GetBytes(obj.ToJsonString(Pretty) + "\n");

    /// <summary>Считает, что изменится, ничего не записывая.</summary>
    public static InstallPlan Plan(AgentTarget target, bool install, InstallFeature feature = InstallFeature.Hooks)
    {
        var path = target.FilePath();
        var snapshot = SafeJsonFile.Read(path);
        if (feature == InstallFeature.Limits) return LimitsPlan(target, install, snapshot);
        var root = (JsonObject)snapshot.Object.DeepClone();
        var name = Path.GetFileName(path);

        JsonObject hooks;
        if (root["hooks"] == null) hooks = new JsonObject();
        else if (root["hooks"] is JsonObject h) hooks = h;
        else throw SafeJsonFile.Unexpected(name);

        if (install)
        {
            foreach (var ev in target.Events())
            {
                JsonArray groups;
                if (hooks[ev.Name] == null) groups = new JsonArray();
                else if (hooks[ev.Name] is JsonArray existing) groups = RemovingOurs(existing);
                else throw SafeJsonFile.Unexpected(name);
                var entry = new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = HookRelay.Command(VisorPaths.RelayPath, target.Kind().Key(), ev.Wait.ToString()),
                    ["timeout"] = ev.Timeout * target.TimeoutScale(),
                };
                if (ev.Status != null) entry["statusMessage"] = ev.Status;
                var group = new JsonObject();
                if (ev.Matcher != null) group["matcher"] = ev.Matcher;
                group["hooks"] = new JsonArray(entry);
                groups.Add(group);
                hooks[ev.Name] = groups;
            }
        }
        else
        {
            foreach (var key in hooks.Select(p => p.Key).ToList())
            {
                if (hooks[key] is not JsonArray groups) continue;
                var cleaned = RemovingOurs(groups);
                if (cleaned.Count == 0) hooks.Remove(key); else hooks[key] = cleaned;
            }
        }
        // Раздел hooks правится на месте и остаётся там же, где был в файле.
        if (hooks.Count == 0) root.Remove("hooks");
        else if (root["hooks"] == null) root["hooks"] = hooks;
        var after = Serialize(root);
        // Сравниваем с тем же файлом, записанным тем же способом: видны только настоящие правки.
        var before = Serialize(snapshot.Object);
        return new InstallPlan(target, install, snapshot.Bytes, after, Diff(before, after));
    }

    /// <summary>Строка состояния для лимитов. Если у пользователя уже была своя, она запоминается и продолжает работать.</summary>
    private static InstallPlan LimitsPlan(AgentTarget target, bool install, (JsonObject Object, byte[]? Bytes) snapshot)
    {
        var root = (JsonObject)snapshot.Object.DeepClone();
        var name = Path.GetFileName(target.FilePath());
        var ours = HookRelay.Command(VisorPaths.StatusRelayPath);
        string? previous = null;
        var restores = false;
        var existing = root["statusLine"];

        if (install)
        {
            var entry = new JsonObject { ["type"] = "command", ["command"] = ours };
            if (existing != null)
            {
                if (existing is not JsonObject dict) throw SafeJsonFile.Unexpected(name);
                if (IsOurs(dict["command"])) entry = (JsonObject)dict.DeepClone();
                else
                {
                    if (dict["type"]?.GetValue<string>() != "command" || dict["command"] is not JsonValue c || !c.TryGetValue<string>(out var command))
                        throw SafeJsonFile.Unexpected(name);
                    previous = command;
                    foreach (var (k, v) in dict) if (k != "command" && k != "type") entry[k] = v?.DeepClone();
                }
            }
            root["statusLine"] = entry;
        }
        else if (existing is JsonObject dict && IsOurs(dict["command"]))
        {
            var saved = File.Exists(VisorPaths.PreviousStatusLinePath) ? File.ReadAllText(VisorPaths.PreviousStatusLinePath) : "";
            if (saved.Length > 0)
            {
                root["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = saved };
                restores = true;
            }
            else root.Remove("statusLine");
        }

        var after = Serialize(root);
        var before = Serialize(snapshot.Object);
        return new InstallPlan(target, install, snapshot.Bytes, after, Diff(before, after), InstallFeature.Limits, previous, restores);
    }

    /// <summary>Записывает рассчитанные правки. Возвращает путь резервной копии.</summary>
    public static string? Apply(InstallPlan plan)
    {
        var wrotePrevious = false;
        if (plan.Feature == InstallFeature.Limits && plan.Install && plan.PreviousStatusLine != null)
        {
            Directory.CreateDirectory(VisorPaths.SupportDir);
            File.WriteAllText(VisorPaths.PreviousStatusLinePath, plan.PreviousStatusLine);
            wrotePrevious = true;
        }
        try
        {
            if (plan.Install) HookRelay.Install();
            var backup = SafeJsonFile.Write(plan.After, plan.Target.FilePath(), plan.Original);
            if (plan.Feature == InstallFeature.Limits && !plan.Install) File.Delete(VisorPaths.PreviousStatusLinePath);
            return backup;
        }
        catch
        {
            if (wrotePrevious) File.Delete(VisorPaths.PreviousStatusLinePath);
            throw;
        }
    }

    /// <summary>Строки, которых нет в другой версии (сначала убранные, потом добавленные).</summary>
    public static List<DiffLine> Diff(byte[] oldBytes, byte[] newBytes)
    {
        var a = Encoding.UTF8.GetString(oldBytes).Split('\n');
        var b = Encoding.UTF8.GetString(newBytes).Split('\n');
        // Наибольшая общая подпоследовательность.
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var removed = new List<DiffLine>();
        var added = new List<DiffLine>();
        int x = 0, y = 0;
        while (x < a.Length && y < b.Length)
        {
            if (a[x] == b[y]) { x++; y++; }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) removed.Add(new DiffLine(false, a[x++]));
            else added.Add(new DiffLine(true, b[y++]));
        }
        while (x < a.Length) removed.Add(new DiffLine(false, a[x++]));
        while (y < b.Length) added.Add(new DiffLine(true, b[y++]));
        return removed.Concat(added).ToList();
    }
}
