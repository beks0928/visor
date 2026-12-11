using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Media;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Visor.Core;
using Windows.Media.Control;

namespace Visor.App;

/// <summary>Сигнал таймера через встроенный SoundPlayer: WAV из памяти. Громкость зашита в отсчёты, общий уровень — громкость Windows.</summary>
internal sealed class SoundPlayerOutput : IWavOutput
{
    private SoundPlayer? _player;
    private MemoryStream? _stream;

    public void Play(byte[] wav)
    {
        Stop();
        _stream = new MemoryStream(wav);
        _player = new SoundPlayer(_stream);
        try { _player.Play(); } catch (InvalidOperationException) { }
    }

    public void Stop()
    {
        _player?.Stop();
        _player?.Dispose();
        _player = null;
        _stream?.Dispose();
        _stream = null;
    }
}

/// <summary>Звуки событий. Свой файл finish.wav, approval.wav, error.wav или timer.wav в папке Sounds заменяет встроенный.</summary>
internal static class Sounds
{
    private static readonly SoundPlayerOutput Output = new();

    public static byte[] Wav(SoundEvent e)
    {
        var custom = Path.Combine(VisorPaths.SoundsDir, e.Key() + ".wav");
        try { if (File.Exists(custom)) return File.ReadAllBytes(custom); } catch (IOException) { }
        return Synth.Wav(e);
    }

    public static void Play(SoundEvent e, SoundSettings settings, bool preview = false)
    {
        if (!settings.ShouldPlay(DateTime.Now, preview)) return;
        Output.Play(Synth.Scaled(Wav(e), settings.Volume));
    }

    public static void RevealFolder()
    {
        Directory.CreateDirectory(VisorPaths.SoundsDir);
        U.Open(VisorPaths.SoundsDir);
    }
}

/// <summary>Ключи чата и токены зашифрованы DPAPI под вашей учётной записью Windows: другой пользователь их не прочтёт.</summary>
internal sealed class DpapiSecrets : ISecretStore
{
    private static string Dir => Path.Combine(VisorPaths.SupportDir, "secrets");
    private static string PathOf(string account) => Path.Combine(Dir, account + ".bin");

    public string? Get(string account)
    {
        try
        {
            var path = PathOf(account);
            if (!File.Exists(path)) return null;
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is IOException or CryptographicException) { return null; }
    }

    public bool Set(string account, string value)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(PathOf(account), ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
            return true;
        }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException) { return false; }
    }

    public void Delete(string account)
    {
        try { File.Delete(PathOf(account)); } catch (IOException) { }
    }
}

/// <summary>Буфер обмена Windows. Номер изменения — GetClipboardSequenceNumber, секреты помечены форматом
/// «ExcludeClipboardContentFromMonitorProcessing», как делают менеджеры паролей.</summary>
internal sealed class WinClipboard : IClipboard
{
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    public uint ChangeCount => GetClipboardSequenceNumber();

    public bool IsSecret
    {
        get
        {
            try
            {
                return Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || Clipboard.ContainsData("Clipboard Viewer Ignore");
            }
            catch (COMException) { return true; }
        }
    }

    public string? ReadText()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (COMException) { Thread.Sleep(30); }
        }
        return null;
    }

    public void WriteText(string text)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return;
            }
            catch (COMException) { Thread.Sleep(30); }
        }
    }
}

/// <summary>Что играет: системные медиа-сессии Windows (Spotify, браузер, «Медиаплеер», Яндекс Музыка и т. п.) с управлением.</summary>
internal sealed class MediaSession
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _busy;
    private string _thumbKey = "";
    private string _state = "";

    public string? Title { get; private set; }
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public bool Playing { get; private set; }
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public DateTimeOffset PositionAt { get; private set; }
    public string Source { get; private set; } = "";
    public BitmapImage? Cover { get; private set; }
    public event Action? Changed;

    /// <summary>Позиция сейчас: между опросами она идёт сама, пока играет.</summary>
    public double LivePosition
    {
        get
        {
            if (!Playing) return Position;
            var live = Position + (DateTimeOffset.UtcNow - PositionAt).TotalSeconds;
            return Duration > 0 ? Math.Min(Duration, live) : live;
        }
    }

    public async Task Refresh()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _session = _manager.GetCurrentSession();
            if (_session == null)
            {
                Title = null;
                Playing = false;
                Cover = null;
                _thumbKey = "";
                return;
            }
            var properties = await _session.TryGetMediaPropertiesAsync();
            Title = string.IsNullOrWhiteSpace(properties?.Title) ? null : properties.Title;
            Artist = properties?.Artist ?? "";
            Album = properties?.AlbumTitle ?? "";
            Source = _session.SourceAppUserModelId ?? "";
            Playing = _session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var timeline = _session.GetTimelineProperties();
            Duration = (timeline.EndTime - timeline.StartTime).TotalSeconds;
            Position = timeline.Position.TotalSeconds;
            PositionAt = timeline.LastUpdatedTime.Year > 2000 ? timeline.LastUpdatedTime : DateTimeOffset.UtcNow;
            var key = Title + "|" + Artist;
            if (key != _thumbKey)
            {
                _thumbKey = key;
                Cover = null;
                if (properties?.Thumbnail != null)
                {
                    using var stream = (await properties.Thumbnail.OpenReadAsync()).AsStreamForRead();
                    var memory = new MemoryStream();
                    await stream.CopyToAsync(memory);
                    memory.Position = 0;
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = memory;
                    image.EndInit();
                    image.Freeze();
                    Cover = image;
                }
            }
        }
        catch (Exception)
        {
            // Нет медиа-сессий или служба недоступна: просто не показываем песню.
            Title = null;
            Playing = false;
        }
        finally
        {
            _busy = false;
            // Позиция идёт сама, поэтому перерисовка нужна только при смене песни, паузы или обложки.
            var state = $"{Title}|{Artist}|{Album}|{Playing}|{Duration:F0}|{Cover != null}|{Math.Round(Position)}";
            if (state != _state)
            {
                var seekedOrChanged = !_state.StartsWith($"{Title}|{Artist}|{Album}|{Playing}|{Duration:F0}|{Cover != null}|") || !Playing;
                _state = state;
                if (seekedOrChanged) Changed?.Invoke();
            }
        }
    }

    public async Task TogglePlay()
    {
        if (_session != null) await _session.TryTogglePlayPauseAsync();
        await Refresh();
    }

    public async Task Next()
    {
        if (_session != null) await _session.TrySkipNextAsync();
        await Refresh();
    }

    public async Task Previous()
    {
        if (_session != null) await _session.TrySkipPreviousAsync();
        await Refresh();
    }

    public async Task Seek(double seconds)
    {
        if (_session != null) await _session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(seconds).Ticks);
        await Refresh();
    }
}

/// <summary>Сервер хуков на именованном канале \\.\pipe\visor-&lt;пользователь&gt;: первая строка — заголовок
/// {"visor_agent":"…"}, вторая — JSON события. Ответ — одна строка.</summary>
internal sealed class HookServer
{
    private CancellationTokenSource? _cts;

    private sealed class PipeReply(NamedPipeServerStream pipe) : IHookReply
    {
        private int _finished;

        public void Send(string? line)
        {
            if (Interlocked.Exchange(ref _finished, 1) == 1) return;
            try
            {
                if (line != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(line + "\n");
                    pipe.Write(bytes, 0, bytes.Length);
                    pipe.Flush();
                }
            }
            catch (IOException) { }
            finally { pipe.Dispose(); }
        }
    }

    public void Start(Action<HookRequest> handle)
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var dispatcher = Application.Current.Dispatcher;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                NamedPipeServerStream pipe;
                try
                {
                    pipe = new NamedPipeServerStream(VisorPaths.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(token);
                }
                catch (OperationCanceledException) { return; }
                catch (IOException)
                {
                    try { await Task.Delay(500, token); } catch (OperationCanceledException) { return; }
                    continue;
                }
                _ = Task.Run(() => Read(pipe, handle, dispatcher));
            }
        }, token);
    }

    private static async Task Read(NamedPipeServerStream pipe, Action<HookRequest> handle, Dispatcher dispatcher)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 65536, leaveOpen: true);
            var header = await reader.ReadLineAsync(timeout.Token);
            var body = await reader.ReadLineAsync(timeout.Token);
            if (header == null || body == null)
            {
                pipe.Dispose();
                return;
            }
            var agent = "claude";
            try { agent = JsonNode.Parse(header)?["visor_agent"]?.GetValue<string>() ?? "claude"; } catch (Exception) { }
            var request = new HookRequest(agent, body, new PipeReply(pipe));
            await dispatcher.InvokeAsync(() => handle(request));
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            pipe.Dispose();
        }
    }

    public void Stop() => _cts?.Cancel();
}

/// <summary>Нагрузка компьютера: процессор, память, заряд, самые тяжёлые процессы.</summary>
internal sealed class SystemInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low, High;
        public readonly ulong Value => (ulong)High << 32 | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryLife, SystemStatus;
        public int LifeTime, FullLifeTime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);

    private ulong _idle, _total;
    private readonly Dictionary<int, TimeSpan> _cpuTimes = new();
    private DateTime _sampledAt = DateTime.UtcNow;

    public SystemSnapshot? Last { get; private set; }
    public List<HotProcess> Hot { get; private set; } = [];

    public SystemSnapshot Sample()
    {
        double cpu = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel.Value + user.Value;
            if (_total > 0 && total > _total) cpu = 100.0 * (1 - (double)(idle.Value - _idle) / (total - _total));
            _idle = idle.Value;
            _total = total;
        }
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        GlobalMemoryStatusEx(ref memory);
        int? battery = null;
        var onPower = true;
        var charging = false;
        int? minutes = null;
        if (GetSystemPowerStatus(out var power) && power.BatteryFlag != 128 && power.BatteryLife <= 100)
        {
            battery = power.BatteryLife;
            onPower = power.AcLine == 1;
            charging = (power.BatteryFlag & 8) != 0;
            minutes = power.LifeTime > 0 ? power.LifeTime / 60 : null;
        }
        return Last = new SystemSnapshot(Math.Clamp(cpu, 0, 100), memory.TotalPhys - memory.AvailPhys, memory.TotalPhys, battery, onPower, charging, minutes);
    }

    /// <summary>Что греет: процессы с наибольшей нагрузкой на процессор с прошлого замера.</summary>
    public void SampleProcesses()
    {
        var now = DateTime.UtcNow;
        var seconds = Math.Max(0.5, (now - _sampledAt).TotalSeconds);
        _sampledAt = now;
        var list = new List<HotProcess>();
        var seen = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var time = p.TotalProcessorTime;
                seen.Add(p.Id);
                var cpu = _cpuTimes.TryGetValue(p.Id, out var before) ? (time - before).TotalSeconds / seconds / Environment.ProcessorCount * 100 : 0;
                _cpuTimes[p.Id] = time;
                list.Add(new HotProcess(p.Id, p.ProcessName, cpu, (ulong)p.WorkingSet64));
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        foreach (var gone in _cpuTimes.Keys.Where(k => !seen.Contains(k)).ToList()) _cpuTimes.Remove(gone);
        Hot = list.OrderByDescending(h => h.Cpu).ThenByDescending(h => h.Memory).Take(6).ToList();
    }

    public static string ProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch (Exception) { return "?"; }
    }

    /// <summary>Процесс жив и это действительно Claude Code (claude.exe или node с claude).</summary>
    public static bool IsClaude(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            var name = p.ProcessName.ToLowerInvariant();
            return name.Contains("claude") || name is "node" or "bun";
        }
        catch (Exception) { return false; }
    }

    public static async Task<string> Netstat()
    {
        try
        {
            var info = new ProcessStartInfo("netstat", "-ano -p TCP") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(info)!;
            var text = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            return text;
        }
        catch (Exception) { return ""; }
    }

    public static void Kill(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
        }
        catch (Exception) { }
    }
}

/// <summary>«Не засыпать»: SetThreadExecutionState держит компьютер (и, если нужно, экран) включённым до срока.</summary>
internal sealed class KeepAwake
{
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
    private const uint Continuous = 0x80000000, SystemRequired = 0x00000001, DisplayRequired = 0x00000002;

    public DateTimeOffset? Until { get; private set; }
    public bool Active { get; private set; }
    public bool KeepDisplay { get; private set; }
    public event Action? Changed;

    /// <summary>seconds = 0 — пока не выключат.</summary>
    public void Enable(int seconds, bool display)
    {
        Active = true;
        KeepDisplay = display;
        Until = seconds > 0 ? DateTimeOffset.UtcNow.AddSeconds(seconds) : null;
        SetThreadExecutionState(Continuous | SystemRequired | (display ? DisplayRequired : 0));
        Changed?.Invoke();
    }

    public void Disable()
    {
        Active = false;
        Until = null;
        SetThreadExecutionState(Continuous);
        Changed?.Invoke();
    }

    public void Tick()
    {
        if (Active && Until is { } until && until <= DateTimeOffset.UtcNow) Disable();
    }
}

/// <summary>Автозапуск при входе: строка в HKCU\...\Run.</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("Visor") is string;
        }
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (on) key.SetValue("Visor", $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue("Visor", false);
    }
}

/// <summary>Глобальная клавиша: RegisterHotKey на окне острова.</summary>
internal static class GlobalHotKey
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hWnd, int id);

    public const int Id = 0x5649;
    public const int Message = 0x0312;
    private const uint Alt = 1, Ctrl = 2, Shift = 4, NoRepeat = 0x4000, Space = 0x20;

    public static bool Register(nint hwnd, HotKeyChoice choice)
    {
        UnregisterHotKey(hwnd, Id);
        var mods = choice switch
        {
            HotKeyChoice.AltSpace => Alt,
            HotKeyChoice.AltShiftSpace => Alt | Shift,
            _ => Ctrl | Shift,
        };
        return RegisterHotKey(hwnd, Id, mods | NoRepeat, Space);
    }
}

/// <summary>Лимиты Codex у самого Codex (codex app-server), лимиты Claude по входу claude.</summary>
internal static class LimitSources
{
    public static string? CodexPath()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var dirs = path.Split(';').Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
        foreach (var dir in dirs)
        {
            foreach (var name in new[] { "codex.cmd", "codex.exe" })
            {
                try
                {
                    var full = Path.Combine(dir.Trim(), name);
                    if (File.Exists(full)) return full;
                }
                catch (ArgumentException) { }
            }
        }
        return null;
    }

    public static async Task<PlanUsage?> Codex()
    {
        if (CodexPath() is not { } codex) return null;
        try
        {
            var info = new ProcessStartInfo("cmd.exe", $"/c \"\"{codex}\" app-server\"")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(info)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await p.StandardInput.WriteAsync(
                "{\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"visor\",\"version\":\"1\"}}}\n" +
                "{\"method\":\"initialized\"}\n{\"id\":2,\"method\":\"account/rateLimits/read\"}\n");
            await p.StandardInput.FlushAsync();
            try
            {
                while (await p.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
                {
                    JsonNode? node;
                    try { node = JsonNode.Parse(line); } catch (Exception) { continue; }
                    if (node?["id"] is not JsonValue id || !id.TryGetValue<int>(out var n) || n != 2) continue;
                    return node["result"] is JsonObject result ? PlanParser.Codex(result, DateTimeOffset.UtcNow) : null;
                }
            }
            finally
            {
                try { p.Kill(true); } catch (Exception) { }
            }
        }
        catch (Exception) { }
        return null;
    }

    public static async Task<(PlanUsage? Usage, string? Error)> Claude(HttpClient http)
    {
        string json;
        try { json = await File.ReadAllTextAsync(ClaudeUsage.CredentialsPath); }
        catch (Exception) { return (null, ClaudeUsage.Text(ClaudeUsage.Failure.NotSignedIn)); }
        if (ClaudeUsage.ParseCredentials(json) is not { } creds) return (null, ClaudeUsage.Text(ClaudeUsage.Failure.NotSignedIn));
        if (creds.Expires is { } exp && exp < DateTimeOffset.UtcNow) return (null, ClaudeUsage.Text(ClaudeUsage.Failure.Expired));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ClaudeUsage.Endpoint);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", creds.Token);
            request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
            using var response = await http.SendAsync(request);
            if ((int)response.StatusCode == 401) return (null, ClaudeUsage.Text(ClaudeUsage.Failure.Expired));
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode || ClaudeUsage.Parse(body, DateTimeOffset.UtcNow) is not { } usage)
                return (null, ClaudeUsage.Text(ClaudeUsage.Failure.Rejected, (int)response.StatusCode));
            return (usage, null);
        }
        catch (Exception) { return (null, ClaudeUsage.Text(ClaudeUsage.Failure.Network)); }
    }

    /// <summary>Открывает терминал с claude auth login: браузер попросит подтвердить вход, это делает сам пользователь.</summary>
    public static void OpenLogin()
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", "/k echo Вход в claude для лимитов Visor. Подтвердите вход в браузере. && claude auth login") { UseShellExecute = true });
        }
        catch (Exception) { }
    }
}

/// <summary>Пипетка: прозрачное окно на весь рабочий стол, клик берёт цвет пикселя под курсором.</summary>
internal static class ColorPicker
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);

    public static void Pick(Action<(int R, int G, int B)> picked)
    {
        var overlay = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, ShowInTaskbar = false, Topmost = true,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0)),
            Cursor = System.Windows.Input.Cursors.Cross,
            Left = SystemParameters.VirtualScreenLeft, Top = SystemParameters.VirtualScreenTop,
            Width = SystemParameters.VirtualScreenWidth, Height = SystemParameters.VirtualScreenHeight,
        };
        overlay.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) overlay.Close(); };
        overlay.MouseLeftButtonUp += (_, _) =>
        {
            overlay.Hide();
            GetCursorPos(out var p);
            var dc = GetDC(0);
            var color = GetPixel(dc, p.X, p.Y);
            ReleaseDC(0, dc);
            overlay.Close();
            picked(((int)(color & 0xFF), (int)(color >> 8 & 0xFF), (int)(color >> 16 & 0xFF)));
        };
        overlay.Show();
        overlay.Activate();
    }
}

/// <summary>Новые снимки экрана (Win+PrtScn, «Ножницы») из папки «Изображения\Screenshots» сами ложатся на полку.</summary>
internal sealed class ScreenshotWatcher
{
    private FileSystemWatcher? _watcher;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    public void Start(Action<string> found)
    {
        Stop();
        if (!Directory.Exists(Folder)) return;
        _watcher = new FileSystemWatcher(Folder) { EnableRaisingEvents = true, IncludeSubdirectories = false };
        var dispatcher = Application.Current.Dispatcher;
        _watcher.Created += async (_, e) =>
        {
            if (!ShelfStore.ScreenshotExtensions.Contains(Path.GetExtension(e.FullPath).ToLowerInvariant())) return;
            await Task.Delay(700); // снимок дописывается
            await dispatcher.InvokeAsync(() => found(e.FullPath));
        };
    }

    public void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
    }
}
