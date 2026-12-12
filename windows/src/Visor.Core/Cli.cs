using System.Text.Json;
using System.Text.Json.Nodes;

namespace Visor.Core;

/// <summary>Окружение Windows, в котором ищутся программы агентов. Тесты подставляют свой набор файлов.</summary>
public sealed record CliEnv(
    string PathVar,
    string UserProfile,
    string AppData,
    string LocalAppData,
    string ProgramFiles,
    string? NvmHome,
    string? NvmSymlink,
    Func<string, bool> FileExists,
    Func<string, IEnumerable<string>> SubDirectories);

/// <summary>Где лежит claude, codex, gemini или qwen. Visor запускается из Проводника, и его PATH бывает короче,
/// чем в терминале, поэтому кроме PATH проверяются папки, куда программы ставят npm, родной установщик Claude,
/// Volta, Bun, Scoop, pnpm, WinGet и nvm-windows.</summary>
public static class CliLocator
{
    /// <summary>Сначала настоящие программы и .cmd, скрипт PowerShell в последнюю очередь.</summary>
    public static readonly string[] Extensions = [".exe", ".cmd", ".bat", ".ps1"];

    public static string Join(string dir, string name) => dir.TrimEnd('\\', '/') + "\\" + name;

    public static List<string> Directories(CliEnv env)
    {
        var dirs = new List<string>();
        void Add(string? dir)
        {
            var clean = dir?.Trim().Trim('"').TrimEnd('\\', '/');
            if (!string.IsNullOrEmpty(clean) && !dirs.Contains(clean, StringComparer.OrdinalIgnoreCase)) dirs.Add(clean);
        }
        foreach (var part in env.PathVar.Split(';', StringSplitOptions.RemoveEmptyEntries)) Add(part);
        Add(Join(env.UserProfile, ".local\\bin"));
        Add(Join(env.AppData, "npm"));
        Add(Join(env.LocalAppData, "Volta\\bin"));
        Add(Join(env.UserProfile, ".bun\\bin"));
        Add(Join(env.UserProfile, "scoop\\shims"));
        Add(Join(env.LocalAppData, "pnpm"));
        Add(Join(env.LocalAppData, "Microsoft\\WinGet\\Links"));
        Add(env.NvmSymlink);
        Add(Join(env.ProgramFiles, "nodejs"));
        if (!string.IsNullOrWhiteSpace(env.NvmHome))
        {
            IEnumerable<string> versions;
            try { versions = env.SubDirectories(env.NvmHome).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { versions = []; }
            // Новые версии Node раньше старых.
            foreach (var version in versions.OrderByDescending(VersionKey)) Add(version);
        }
        return dirs;
    }

    private static string VersionKey(string dir)
    {
        var name = dir.TrimEnd('\\', '/').Split('\\', '/').Last().TrimStart('v', 'V');
        return string.Join('.', name.Split('.').Select(p => p.PadLeft(6, '0')));
    }

    /// <summary>Полный путь к программе или null, если её нигде нет.</summary>
    public static string? Find(string name, CliEnv env)
    {
        foreach (var dir in Directories(env))
        {
            foreach (var extension in Extensions)
            {
                var full = Join(dir, name + extension);
                bool exists;
                try { exists = env.FileExists(full); }
                catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { exists = false; }
                if (exists) return full;
            }
        }
        return null;
    }

    public static string Command(this AgentTarget target) => target switch
    {
        AgentTarget.Claude => "claude",
        AgentTarget.Codex => "codex",
        AgentTarget.Gemini => "gemini",
        _ => "qwen",
    };

    /// <summary>Страница, где программу скачивают.</summary>
    public static string InstallPage(this AgentTarget target) => target switch
    {
        AgentTarget.Claude => "https://claude.com/claude-code",
        AgentTarget.Codex => "https://developers.openai.com/codex/cli",
        AgentTarget.Gemini => "https://github.com/google-gemini/gemini-cli",
        _ => "https://github.com/QwenLM/qwen-code",
    };
}

/// <summary>Чем и с какими аргументами запускать найденную программу: .exe напрямую, .cmd через cmd.exe, .ps1 через PowerShell.</summary>
public sealed record CliCommand(string File, string Arguments);

public static class CliLaunch
{
    private static string Extension(string path) => path.Length >= 4 ? path[^4..].ToLowerInvariant() : "";

    /// <summary>Запуск без окна, с перенаправленным вводом и выводом (codex app-server).</summary>
    public static CliCommand Hidden(string path, string arguments) => Extension(path) switch
    {
        ".exe" => new CliCommand(path, arguments),
        ".ps1" => new CliCommand("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{path}\" {arguments}"),
        // /s: cmd снимает только крайние кавычки, путь с пробелами остаётся целым.
        _ => new CliCommand("cmd.exe", $"/d /s /c \"\"{path}\" {arguments}\""),
    };

    /// <summary>Запуск в видимом окне консоли. Если программа завершилась с ошибкой, окно не закрывается, пока не нажмут клавишу:
    /// причину видно. Текста на кириллице в команде нет, поэтому кодовая страница консоли ничего не портит.</summary>
    public static CliCommand Console(string path, string arguments) => Extension(path) == ".ps1"
        ? new CliCommand("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"& '{path.Replace("'", "''")}' {arguments}; if ($LASTEXITCODE -ne 0) {{ pause }}\"")
        : new CliCommand("cmd.exe", $"/d /s /c \"title Visor & \"{path}\" {arguments} || pause\"");
}

public enum LoginPhase { Idle, NotInstalled, Waiting, Done, Failed }

/// <summary>Что показывать рядом с кнопкой «Войти».</summary>
public sealed record LoginStatus(LoginPhase Phase, string? Message = null)
{
    public static readonly LoginStatus Idle = new(LoginPhase.Idle);
    public bool Busy => Phase == LoginPhase.Waiting;
}

/// <summary>Ожидание входа в claude: Visor следит за файлом входа и за окном консоли.</summary>
public static class LoginWatch
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <summary>Отпечаток входа: меняется, когда claude записал новый токен.</summary>
    public static string? Fingerprint(string? credentialsJson)
    {
        if (credentialsJson == null || ClaudeUsage.ParseCredentials(credentialsJson) is not { } creds) return null;
        return creds.Token + "|" + creds.Expires?.ToUnixTimeSeconds();
    }

    private static bool Usable(string? json, DateTimeOffset now) =>
        json != null && ClaudeUsage.ParseCredentials(json) is { } c && (c.Expires is not { } exp || exp > now);

    /// <summary>Один шаг ожидания. before — отпечаток до нажатия «Войти», consoleClosed — окно входа уже закрыто.</summary>
    public static LoginStatus Step(string agent, string? before, string? currentJson, DateTimeOffset started, DateTimeOffset now, bool consoleClosed)
    {
        var usable = Usable(currentJson, now);
        if (usable && Fingerprint(currentJson) != before) return new LoginStatus(LoginPhase.Done, "Вход выполнен.");
        if (consoleClosed)
        {
            // Окно закрылось без нового токена: прежний вход ещё годится, значит входить и не требовалось.
            return usable ? new LoginStatus(LoginPhase.Done, "Вход уже был выполнен.")
                : new LoginStatus(LoginPhase.Failed, "Окно входа закрылось, а вход не выполнен. Нажмите «Войти» ещё раз и подтвердите вход в браузере.");
        }
        if (now - started > Timeout)
            return new LoginStatus(LoginPhase.Failed, L.T($"Вход в {agent} не подтверждён за {(int)Timeout.TotalMinutes} минут. Нажмите «Войти» ещё раз."));
        return new LoginStatus(LoginPhase.Waiting, "Жду входа… Подтвердите его в окне консоли и в браузере.");
    }

    public static LoginStatus NotInstalled(AgentTarget target) =>
        new(LoginPhase.NotInstalled, L.T($"{target.Title()} не установлен"));
}

public enum CodexState { Unknown, NotFound, NotSignedIn, Unavailable, Failed, Ok }

/// <summary>Лимиты Codex у самого Codex: codex app-server отвечает на account/rateLimits/read.</summary>
public static class CodexLimits
{
    public const string Request =
        "{\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"visor\",\"version\":\"1\"}}}\n" +
        "{\"method\":\"initialized\"}\n{\"id\":2,\"method\":\"account/rateLimits/read\"}\n";

    public sealed record Reply(CodexState State, PlanUsage? Usage = null, string? Error = null);

    /// <summary>Вход Codex хранит в %USERPROFILE%\.codex\auth.json (или в CODEX_HOME).</summary>
    public static string AuthPath(string userProfile, string? codexHome) =>
        CliLocator.Join(string.IsNullOrWhiteSpace(codexHome) ? CliLocator.Join(userProfile, ".codex") : codexHome, "auth.json");

    /// <summary>Строка вывода app-server. null: это не ответ на наш запрос (уведомление, ответ на initialize), читаем дальше.</summary>
    public static Reply? Read(string line, DateTimeOffset now)
    {
        JsonObject? node;
        try { node = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { return null; }
        if (node?["id"] is not JsonValue id || !id.TryGetValue<int>(out var n)) return null;
        if (node["error"] is JsonObject error)
        {
            var message = error["message"] is JsonValue m && m.TryGetValue<string>(out var text) ? text : "";
            var reason = error["data"] is JsonObject data && data["reason"] is JsonValue r && r.TryGetValue<string>(out var why) ? why : "";
            if (reason == "usageUnavailable")
                return new Reply(CodexState.Unavailable, Error: "Codex: для этого входа лимиты недоступны (вход по ключу API или свой провайдер).");
            if (LooksLikeAuth(message + " " + reason)) return new Reply(CodexState.NotSignedIn, Error: "Codex: войдите в аккаунт");
            return new Reply(CodexState.Failed, Error: (message.Length > 0 ? L.T("Codex ответил ошибкой: ") + Text.OneLine(message, 90) : L.T("Codex ответил ошибкой.")));
        }
        if (n != 2) return null;
        if (node["result"] is JsonObject result && PlanParser.Codex(result, now) is { } usage) return new Reply(CodexState.Ok, usage);
        return new Reply(CodexState.Unavailable, Error: "Codex не сообщил лимиты: окна 5 часов и недели пустые.");
    }

    private static bool LooksLikeAuth(string text)
    {
        var t = text.ToLowerInvariant();
        return t.Contains("auth") || t.Contains("log in") || t.Contains("login") || t.Contains("logged") || t.Contains("401") || t.Contains("token");
    }
}

public enum LimitAction { None, InstallClaude, EnableClaude, LoginClaude, LoginCodex, InstallCodex }

/// <summary>Строка карточки «Лимиты плана»: либо цифры, либо понятная причина, почему их нет.</summary>
public sealed record LimitRow(AgentKind Agent, PlanUsage? Usage, string? Note = null, LimitAction Action = LimitAction.None, bool Busy = false);

public sealed record LimitInputs(
    IReadOnlyCollection<AgentTarget> Shown,
    IReadOnlyCollection<AgentTarget> Found,
    IReadOnlyDictionary<AgentKind, PlanUsage> Usage,
    bool ClaudeUsageOn,
    string? ClaudeError,
    LoginStatus ClaudeLogin,
    CodexState Codex,
    string? CodexError,
    LoginStatus CodexLogin);

public static class LimitRows
{
    /// <summary>По строке на каждого агента, который закреплён во вкладке или установлен на компьютере.
    /// У Gemini CLI и Qwen Code источника лимитов нет: об этом сказано прямо, чтобы не казалось, что Visor сломан.</summary>
    public static List<LimitRow> Build(LimitInputs x)
    {
        var rows = new List<LimitRow>();
        foreach (var target in AgentTargets.All)
        {
            var found = x.Found.Contains(target);
            x.Usage.TryGetValue(target.Kind(), out var usage);
            if (!found && usage == null && !x.Shown.Contains(target)) continue;
            rows.Add(target switch
            {
                AgentTarget.Claude => Claude(x, found, usage),
                AgentTarget.Codex => Codex(x, found, usage),
                AgentTarget.Gemini => new LimitRow(AgentKind.Gemini, null, found ? "Gemini CLI лимиты не сообщает" : "Gemini CLI не найден. Лимиты он не сообщает"),
                _ => new LimitRow(AgentKind.Qwen, null, found ? "Qwen Code лимиты не сообщает" : "Qwen Code не найден. Лимиты он не сообщает"),
            });
        }
        return rows;
    }

    private static LimitRow Claude(LimitInputs x, bool found, PlanUsage? usage)
    {
        if (x.ClaudeLogin.Phase == LoginPhase.Waiting) return new LimitRow(AgentKind.Claude, usage, x.ClaudeLogin.Message, Busy: true);
        if (x.ClaudeLogin.Phase == LoginPhase.Failed) return new LimitRow(AgentKind.Claude, usage, x.ClaudeLogin.Message, LimitAction.LoginClaude);
        if (usage != null)
            return x.ClaudeUsageOn && x.ClaudeError != null ? new LimitRow(AgentKind.Claude, usage, x.ClaudeError, LimitAction.LoginClaude) : new LimitRow(AgentKind.Claude, usage);
        if (!found) return new LimitRow(AgentKind.Claude, null, "Claude Code не установлен", LimitAction.InstallClaude);
        if (!x.ClaudeUsageOn)
            return new LimitRow(AgentKind.Claude, null, "Лимиты приходят из claude в терминале. Visor может спрашивать их у Anthropic по вашему входу в claude.", LimitAction.EnableClaude);
        return x.ClaudeError != null ? new LimitRow(AgentKind.Claude, null, x.ClaudeError, LimitAction.LoginClaude)
            : new LimitRow(AgentKind.Claude, null, "Спрашиваю у Anthropic…", Busy: true);
    }

    private static LimitRow Codex(LimitInputs x, bool found, PlanUsage? usage)
    {
        if (x.CodexLogin.Phase == LoginPhase.Waiting) return new LimitRow(AgentKind.Codex, usage, x.CodexLogin.Message, Busy: true);
        if (!found) return new LimitRow(AgentKind.Codex, usage, usage == null ? "Codex не найден" : null, usage == null ? LimitAction.InstallCodex : LimitAction.None);
        if (x.Codex == CodexState.NotSignedIn) return new LimitRow(AgentKind.Codex, null, "Codex: войдите в аккаунт", LimitAction.LoginCodex);
        if (usage != null) return new LimitRow(AgentKind.Codex, usage);
        return x.Codex switch
        {
            CodexState.Unavailable or CodexState.Failed => new LimitRow(AgentKind.Codex, null, x.CodexError ?? "Codex не ответил на запрос лимитов."),
            _ => new LimitRow(AgentKind.Codex, null, "Спрашиваю у Codex…", Busy: true),
        };
    }
}
