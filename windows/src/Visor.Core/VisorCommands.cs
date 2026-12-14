using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

// l10n: язык выбирается в коде (L.Russian), английские строки рядом с русскими.
namespace Visor.Core;

/// <summary>Visor снаружи, как VisorCommand на Mac: команда visor в терминале показывает сообщение на острове, запускает
/// Pomodoro или «не засыпать». На Mac команда открывает адрес visor://, на Windows — пишет в тот же канал, что и хуки агентов,
/// с личным ключом из файла в папке Visor.</summary>
public abstract record VisorCommand
{
    public sealed record Notify(string Text) : VisorCommand;
    public sealed record Pomodoro(int Minutes) : VisorCommand;
    public sealed record Awake(double Hours) : VisorCommand;

    /// <summary>Имя «агента» в канале: так команда отличается от событий хуков.</summary>
    public const string Channel = "visor-command";

    /// <summary>{"command":"notify","text":"…","key":"…"}, {"command":"pomodoro","minutes":25,…}, {"command":"awake","hours":2,…}.
    /// Без верного ключа null.</summary>
    public static VisorCommand? Parse(string body, string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        JsonObject? obj;
        try { obj = JsonNode.Parse(body) as JsonObject; } catch (JsonException) { return null; }
        if (obj == null || Str(obj["key"]) != key) return null;
        switch (Str(obj["command"]))
        {
            case "notify":
                var text = (Str(obj["text"]) ?? "").Trim();
                return text.Length == 0 ? null : new Notify(text.Length > 140 ? text[..140] : text);
            case "pomodoro":
                var minutes = Number(obj["minutes"]) is { } m ? (int)m : 25;
                return minutes is >= 1 and <= 240 ? new Pomodoro(minutes) : null;
            case "awake":
                return Number(obj["hours"]) is { } h && h > 0 && h <= 12 ? new Awake(h) : null;
            default:
                return null;
        }
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static double? Number(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        // Скрипт передаёт числа строкой: «2», «1.5», «1,5», «2h».
        return v.TryGetValue<string>(out var s) && double.TryParse(s.Trim().TrimEnd('h', 'ч').Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null;
    }

    /// <summary>Секунды для «не засыпать»: кратно 5 минутам и не больше 12 часов.</summary>
    public static int AwakeSeconds(double hours)
    {
        var minutes = Math.Max(5, Math.Min(720, (int)Math.Round(hours * 60 / 5) * 5));
        return minutes * 60;
    }
}

/// <summary>Файлы команды visor: ключ, скрипт PowerShell и обёртка visor.cmd в своей папке, которая добавляется в PATH.</summary>
public static class VisorCli
{
    public static string KeyPath => Path.Combine(VisorPaths.SupportDir, "cli-key");
    public static string Dir => Path.Combine(VisorPaths.SupportDir, "cli");
    public static string ScriptPath => Path.Combine(Dir, "visor.ps1");
    public static string CmdPath => Path.Combine(Dir, "visor.cmd");

    /// <summary>Ключ создаётся один раз и лежит в папке данных вашей учётной записи.</summary>
    public static string Key()
    {
        try
        {
            if (File.Exists(KeyPath) && File.ReadAllText(KeyPath).Trim() is { Length: > 0 } saved) return saved;
        }
        catch (IOException) { }
        var fresh = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        Files.WriteAtomic(KeyPath, fresh);
        return fresh;
    }

    public static string Script(string pipe) => $$"""
        # Команда Visor для терминала. Ставится из «Настройки → Основные».
        #   visor notify "текст"     сообщение на острове
        #   visor pomodoro [минуты]  Pomodoro, по умолчанию 25 минут
        #   visor awake <часы>       компьютер не засыпает
        $ErrorActionPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $keyFile = Join-Path $env:APPDATA 'Visor\cli-key'
        if (-not (Test-Path $keyFile)) { Write-Output 'Visor is not set up on this computer yet. / Visor ещё не запускался.'; exit 1 }
        $key = (Get-Content $keyFile -Raw).Trim()
        $cmd = if ($args.Count -gt 0) { [string]$args[0] } else { '' }
        $arg = if ($args.Count -gt 1) { [string]$args[1] } else { '' }
        switch ($cmd) {
          'notify'   { if (-not $arg) { Write-Output 'visor notify "text"'; exit 1 }; $body = @{ command = 'notify'; text = $arg; key = $key } }
          'pomodoro' { $body = @{ command = 'pomodoro'; minutes = $(if ($arg) { $arg } else { '25' }); key = $key } }
          'awake'    { if (-not $arg) { Write-Output 'visor awake 2'; exit 1 }; $body = @{ command = 'awake'; hours = $arg; key = $key } }
          default    { Write-Output 'visor notify "text" | visor pomodoro [minutes] | visor awake <hours>'; exit 1 }
        }
        $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', '{{pipe}}', [IO.Pipes.PipeDirection]::InOut)
        try { $pipe.Connect(1000) } catch { Write-Output 'Visor is not running. / Visor не запущен.'; exit 1 }
        $utf8 = [Text.UTF8Encoding]::new($false)
        $writer = [IO.StreamWriter]::new($pipe, $utf8)
        $writer.AutoFlush = $true
        $writer.Write('{"visor_agent":"{{VisorCommand.Channel}}"}' + "`n" + ($body | ConvertTo-Json -Compress) + "`n")
        $reader = [IO.StreamReader]::new($pipe, $utf8)
        $line = $reader.ReadLineAsync()
        if ($line.Wait(5000) -and $line.Result) { Write-Output $line.Result }
        $pipe.Dispose()
        exit 0
        """;

    public const string Cmd = "@echo off\r\npowershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0visor.ps1\" %*\r\n";

    public static bool Installed => File.Exists(CmdPath) && File.Exists(ScriptPath);

    /// <summary>Добавляет папку в список PATH пользователя. Возвращает новый список или null, если папка там уже есть.</summary>
    public static string? WithDirectory(string? path, string dir)
    {
        var parts = (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Any(p => string.Equals(p.Trim().TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return null;
        parts.Add(dir);
        return string.Join(';', parts);
    }
}

/// <summary>Awake выключается, когда крышку закрыли и снова открыли (как на Mac): режим своё отработал.
/// Windows сообщает состояние крышки сразу при подписке и при каждой перемене.</summary>
public sealed class LidCycle
{
    /// <summary>Последнее известное состояние крышки, null — ещё не сообщали.</summary>
    public bool? Closed { get; private set; }
    private bool _closedWhileOn;

    /// <summary>Крышку закрыли или открыли. true — пора выключить Awake.</summary>
    public bool Lid(bool closed, bool awakeOn)
    {
        Closed = closed;
        return Check(awakeOn);
    }

    /// <summary>Awake включили или выключили. Включили при закрытой крышке — откроете, и он выключится.</summary>
    public void Awake(bool awakeOn) => Check(awakeOn);

    private bool Check(bool on)
    {
        if (!on) { _closedWhileOn = false; return false; }
        if (Closed == true) { _closedWhileOn = true; return false; }
        if (!_closedWhileOn) return false;
        _closedWhileOn = false;
        return true;
    }
}
