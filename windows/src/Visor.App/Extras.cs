using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Visor.Core;

// l10n: язык выбирается в коде (L.Russian), английские строки рядом с русскими.
namespace Visor.App;

/// <summary>Модуль «Фокус» (FocusGuard на Mac): раз в 5 секунд, пока идёт помидор, смотрит заголовки видимых окон браузеров.
/// В заголовке окна браузера название открытой вкладки: «… - YouTube - Google Chrome». Вечером один раз итог дня.</summary>
internal sealed class FocusWatch
{
    private DispatcherTimer? _timer;
    private DateTimeOffset _lastReminder = DateTimeOffset.MinValue;
    private DateTimeOffset _lastTick = DateTimeOffset.UtcNow;

    public void Sync(bool enabled)
    {
        if (S.Snapshot) return;
        if (enabled && _timer == null)
        {
            _lastTick = DateTimeOffset.UtcNow;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }
        else if (!enabled && _timer != null)
        {
            _timer.Stop();
            _timer = null;
        }
    }

    private void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        var elapsed = (int)Math.Min(30, (now - _lastTick).TotalSeconds);
        _lastTick = now;
        if (S.Timer.IsRunning && S.Timer.Countdown is { } c && DayStats.IsFocusLabel(c.Label) && FocusRules.Distraction(BrowserTitles()) is { } site)
        {
            S.Stats.AddDistraction(elapsed, DateTime.Now);
            if (FocusRules.ShouldRemind(now, _lastReminder))
            {
                _lastReminder = now;
                S.FlashPill(FocusRules.ReminderText(site), "\uE823", 6, AgentState.Waiting.Color(), IslandTab.Time);
            }
        }
        if (FocusRules.SummaryDue(DateTime.Now, S.Defaults.String(FocusRules.ShownKey)))
        {
            S.Defaults.Set(FocusRules.ShownKey, DayStats.DayKey(DateTime.Now));
            if (FocusRules.SummaryText(S.Stats.Record(DateTime.Now)) is { } text) S.FlashPill(text, "\uE930", 15, AgentState.Done.Color(), IslandTab.Time);
        }
    }

    /// <summary>Заголовки видимых, не свёрнутых окон браузеров.</summary>
    public static List<string> BrowserTitles()
    {
        var titles = new List<string>();
        var names = new Dictionary<uint, string?>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            var length = GetWindowTextLength(hwnd);
            if (length == 0) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (!names.TryGetValue(pid, out var name))
            {
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    name = p.ProcessName;
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException) { name = null; }
                names[pid] = name;
            }
            if (name == null || !FocusRules.Browsers.Contains(name)) return true;
            var text = new StringBuilder(length + 1);
            GetWindowText(hwnd, text, text.Capacity);
            titles.Add(text.ToString());
            return true;
        }, 0);
        return titles;
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
}

/// <summary>Модуль «Наушники» (HeadphonesWatch на Mac): раз в 3 секунды список подключённых Bluetooth-устройств
/// аудиокласса. Новое устройство — строка в таблетке с именем и зарядом (если Windows его знает).</summary>
internal sealed class HeadphonesWatch
{
    private DispatcherTimer? _timer;
    private HashSet<string> _known = [];
    private bool _busy;

    public void Sync(bool enabled)
    {
        if (S.Snapshot) return;
        if (enabled && _timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += (_, _) => _ = Check(announce: true);
            _timer.Start();
            // Уже подключённые наушники новостью не считаются.
            _ = Check(announce: false);
        }
        else if (!enabled && _timer != null)
        {
            _timer.Stop();
            _timer = null;
            _known = [];
        }
    }

    private async Task Check(bool announce)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var current = await ConnectedAudio();
            if (current == null) return;
            var fresh = HeadphoneRules.Appeared(_known, current);
            _known = current;
            if (!announce) return;
            foreach (var name in fresh) S.FlashPill(HeadphoneRules.Text(name, await Battery(name)), "\uE7F6", 6, AgentState.Done.Color(), IslandTab.Media);
        }
        finally { _busy = false; }
    }

    /// <summary>Имена подключённых Bluetooth-устройств класса «Аудио/видео». null — Windows не ответил.</summary>
    private static async Task<HashSet<string>?> ConnectedAudio()
    {
        try
        {
            var selector = Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected);
            var found = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(selector);
            var names = new HashSet<string>();
            foreach (var info in found)
            {
                using var device = await Windows.Devices.Bluetooth.BluetoothDevice.FromIdAsync(info.Id);
                if (device?.ClassOfDevice.MajorClass == Windows.Devices.Bluetooth.BluetoothMajorClass.AudioVideo && device.Name.Length > 0) names.Add(device.Name);
            }
            return names;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Заряд из свойства Bluetooth-устройства Windows (DEVPKEY_Bluetooth_Battery). Появляется не сразу: до 4 попыток.</summary>
    private static async Task<int?> Battery(string name)
    {
        const string key = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (attempt > 0) await Task.Delay(2000);
            try
            {
                var all = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync("", [key], Windows.Devices.Enumeration.DeviceInformationKind.Device);
                foreach (var d in all)
                {
                    if (!string.Equals(d.Name?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                    if (d.Properties.TryGetValue(key, out var value) && value != null) return Convert.ToInt32(value);
                }
            }
            catch (Exception) { return null; }
        }
        return null;
    }
}

/// <summary>Переход к окну агента (TerminalJump на Mac): от процесса claude вверх по родителям до первого с окном
/// (Windows Terminal, консоль, VS Code) и это окно выходит вперёд. Вкладку внутри Windows Terminal выбрать нельзя.</summary>
internal static class TerminalJump
{
    /// <summary>true — окно нашлось и вышло вперёд.</summary>
    public static bool Focus(AgentSession session)
    {
        if (Pid(session) is not { } pid) return false;
        var parents = Parents();
        for (var current = pid; current > 4 && parents.ContainsKey(current); current = parents[current])
        {
            try
            {
                using var p = Process.GetProcessById(current);
                var hwnd = p.MainWindowHandle;
                if (hwnd != 0 && Bring(hwnd)) return true;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (parents[current] == current) break;
        }
        return false;
    }

    /// <summary>Выводит вперёд приложение Claude: карточка «Начать в отдельной сессии?» отвечается только в нём.
    /// Сначала окно ищется вверх по родителям процесса сессии, потом среди окон claude.exe.</summary>
    public static bool OpenClaude(AgentSession session)
    {
        if (Focus(session)) return true;
        foreach (var p in Process.GetProcessesByName("claude"))
        {
            using (p)
            {
                try
                {
                    if (p.MainWindowHandle != 0 && Bring(p.MainWindowHandle)) return true;
                }
                catch (InvalidOperationException) { }
            }
        }
        return false;
    }

    /// <summary>Процесс claude этой сессии: по файлам процессов ~/.claude/sessions/&lt;pid&gt;.json.</summary>
    private static int? Pid(AgentSession session)
    {
        if (session.Agent != AgentKind.Claude) return null;
        var id = session.Id.Split(':', 2).LastOrDefault() ?? "";
        return ClaudeSessionFiles.Scan(null, SystemInfo.IsClaude).FirstOrDefault(e => e.SessionId == id)?.Pid;
    }

    private static bool Bring(nint hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
        // Windows отдаёт фокус чужому окну только после ввода с клавиатуры: короткое нажатие Alt снимает запрет.
        keybd_event(0x12, 0, 0, 0);
        keybd_event(0x12, 0, 2, 0);
        return SetForegroundWindow(hwnd);
    }

    /// <summary>Родитель каждого процесса (снимок Toolhelp).</summary>
    private static Dictionary<int, int> Parents()
    {
        var map = new Dictionary<int, int>();
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == -1) return map;
        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (var ok = Process32First(snapshot, ref entry); ok; ok = Process32Next(snapshot, ref entry))
                map[(int)entry.ProcessId] = (int)entry.ParentProcessId;
        }
        finally { CloseHandle(snapshot); }
        return map;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public nint DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int PriClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
}

/// <summary>Микрофон (MicWatch на Mac): раз в 0,7 с смотрит, пишет ли какая-то программа с микрофона по умолчанию.
/// Включился — музыка медленно стихает и встаёт на паузу, выключился — играет дальше.</summary>
internal sealed class MicWatch
{
    private DispatcherTimer? _timer;
    private bool _on;
    private bool _busy;

    public void Start()
    {
        if (S.Snapshot || _timer != null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _timer.Tick += (_, _) => _ = Check();
        _timer.Start();
        // Микрофон, уже включённый при запуске Visor, поводом для паузы не считается.
        _ = Task.Run(AudioFade.CaptureActive).ContinueWith(t => _on = t.Result, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    private async Task Check()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var on = await Task.Run(AudioFade.CaptureActive);
            if (on == _on) return;
            _on = on;
            await S.Media.MicChanged(on);
        }
        finally { _busy = false; }
    }
}

/// <summary>Громкость звука отдельной программы (микшер Windows, WASAPI): так музыка стихает плавно, а не обрывается.
/// Меняется только громкость программы в микшере, общая громкость Windows не трогается.</summary>
internal static class AudioFade
{
    /// <summary>Гасит звук программ за steps шагов и возвращает функцию, которая вернёт прежнюю громкость.
    /// null — сессий звука у этих программ нет (тогда пауза идёт без затухания).</summary>
    public static async Task<Action?> FadeOut(string[] processNames, int steps, int stepMs)
    {
        var volumes = Volumes(processNames);
        if (volumes.Count == 0) return null;
        var start = volumes.Select(v => (Volume: v, Level: Get(v))).ToList();
        for (var i = 1; i <= steps; i++)
        {
            foreach (var (volume, level) in start) Set(volume, level * (1 - (double)i / steps));
            await Task.Delay(stepMs);
        }
        return () =>
        {
            foreach (var (volume, level) in start) Set(volume, level);
        };
    }

    private static float Get(ISimpleAudioVolume volume)
    {
        try { return volume.GetMasterVolume(out var level) == 0 ? level : 1; }
        catch (Exception) { return 1; }
    }

    private static void Set(ISimpleAudioVolume volume, double level)
    {
        try
        {
            var context = Guid.Empty;
            volume.SetMasterVolume((float)Math.Clamp(level, 0, 1), ref context);
        }
        catch (Exception) { }
    }

    /// <summary>Пишет ли сейчас какая-то программа (кроме Visor) с микрофона по умолчанию: для звонков или для остального.</summary>
    public static bool CaptureActive()
    {
        var own = (uint)Environment.ProcessId;
        var seen = new HashSet<string>();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            foreach (var role in new[] { 0, 2 }) // eConsole, eCommunications
            {
                if (enumerator.GetDefaultAudioEndpoint(1, role, out var device) != 0) continue; // eCapture
                if (device.GetId(out var id) == 0 && !seen.Add(id)) continue;
                var iid = typeof(IAudioSessionManager2).GUID;
                if (device.Activate(ref iid, 23, 0, out var managerObject) != 0) continue;
                var manager = (IAudioSessionManager2)managerObject;
                if (manager.GetSessionEnumerator(out var sessions) != 0) continue;
                sessions.GetCount(out var count);
                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var control) != 0 || control is not IAudioSessionControl2 control2) continue;
                    // AudioSessionStateActive: программа сейчас пишет звук, а не просто держит микрофон открытым.
                    if (control2.GetState(out var state) != 0 || state != 1) continue;
                    if (control2.GetProcessId(out var pid) == 0 && pid == own) continue;
                    return true;
                }
            }
        }
        catch (Exception) { }
        return false;
    }

    /// <summary>Звук идёт в Bluetooth-наушники или колонку: у устройства вывода по умолчанию перечислитель BTHENUM / BTHLE.</summary>
    public static bool OutputIsBluetooth()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return false; // eRender, eMultimedia
            if (device.OpenPropertyStore(0, out var store) != 0) return false; // STGM_READ
            var key = new PropertyKey { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 24 }; // PKEY_Device_EnumeratorName
            if (store.GetValue(ref key, out var value) != 0) return false;
            try
            {
                var name = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; // VT_LPWSTR
                return name != null && name.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);
            }
            finally { PropVariantClear(ref value); }
        }
        catch (Exception) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Fmtid; public int Pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant { public ushort Type; public ushort R1, R2, R3; public nint Pointer; public nint Pointer2; }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    /// <summary>Громкости сессий звука на устройстве по умолчанию, чей процесс называется одним из имён.</summary>
    private static List<ISimpleAudioVolume> Volumes(string[] processNames)
    {
        var result = new List<ISimpleAudioVolume>();
        if (processNames.Length == 0) return result;
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return result; // eRender, eMultimedia
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, 23, 0, out var managerObject) != 0) return result; // CLSCTX_ALL
            var manager = (IAudioSessionManager2)managerObject;
            if (manager.GetSessionEnumerator(out var sessions) != 0) return result;
            sessions.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var control) != 0) continue;
                if (control is not IAudioSessionControl2 control2 || control2.GetProcessId(out var pid) != 0 || pid == 0) continue;
                string name;
                try
                {
                    using var process = Process.GetProcessById((int)pid);
                    name = process.ProcessName;
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException) { continue; }
                if (!processNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) continue;
                if (control is ISimpleAudioVolume volume) result.Add(volume);
            }
        }
        catch (Exception) { }
        return result;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(nint client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(nint client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(nint sessionGuid, int streamFlags, out nint control);
        [PreserveSig] int GetSimpleAudioVolume(nint sessionGuid, int streamFlags, out nint volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        [PreserveSig] int RegisterSessionNotification(nint client);
        [PreserveSig] int UnregisterSessionNotification(nint client);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, nint client);
        [PreserveSig] int UnregisterDuckNotification(nint client);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(ref Guid grouping, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(nint client);
        [PreserveSig] int UnregisterAudioSessionNotification(nint client);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}

/// <summary>Недельная карточка (WeeklyCardView на Mac): картинка 1080×1350 в «Изображения\Visor», без теней.</summary>
internal static class WeeklyCard
{
    public static WeekSummary Current()
    {
        var now = DateTime.Now;
        return WeeklyCards.Summary(S.Stats.Records(7, now), S.History.Entries.Select(e => (e.Artist, e.Date.LocalDateTime)), now);
    }

    /// <summary>Сохраняет PNG и показывает его в Проводнике. null — не получилось.</summary>
    public static string? Export(WeekSummary week)
    {
        try
        {
            var root = View(week);
            root.Measure(new Size(1080, 1350));
            root.Arrange(new Rect(0, 0, 1080, 1350));
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1080, 1350, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Visor");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, WeeklyCards.FileName(week));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    internal static FrameworkElement View(WeekSummary week)
    {
        var ru = L.Russian;
        TextBlock Text(string text, double size, double opacity = 1, FontWeight? weight = null) => new()
        {
            Text = text, FontSize = size, Foreground = new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), 255, 255, 255)),
            FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
        };
        StackPanel Stat(string value, string caption)
        {
            var big = Text(value, 120, 1, FontWeights.Bold);
            big.TextWrapping = TextWrapping.NoWrap;
            var box = new Viewbox { Child = big, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = 160 };
            var panel = new StackPanel();
            panel.Children.Add(box);
            panel.Children.Add(Text(caption, 36, 0.7).Margin(0, 8, 0, 0));
            return panel;
        }
        var stats = new StackPanel();
        stats.Children.Add(Stat(WeeklyCards.Hours(week.AgentSeconds, ru), ru ? "агенты работали за меня" : "agents worked for me"));
        stats.Children.Add(Stat(week.Pomodoros.ToString(), WeeklyCards.PomodoroCaption(week)).Margin(0, 56, 0, 0));
        stats.Children.Add(Stat(week.Songs.ToString(), WeeklyCards.SongsCaption(week)).Margin(0, 56, 0, 0));
        var grid = new Grid { Width = 1080, Height = 1350, Background = new SolidColorBrush(Color.FromRgb(18, 18, 20)) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new StackPanel { Margin = new Thickness(90, 90, 90, 0) };
        head.Children.Add(Text(ru ? "Неделя в Visor" : "My week in Visor", 64, 1, FontWeights.Bold));
        head.Children.Add(Text(WeeklyCards.Range(week.Start, week.End), 34, 0.6).Margin(0, 10, 0, 0));
        stats.Margin = new Thickness(90, 0, 90, 0);
        stats.VerticalAlignment = VerticalAlignment.Center;
        var brand = Text("Visor", 30, 0.5, FontWeights.SemiBold).Margin(90, 0, 90, 90);
        Grid.SetRow(stats, 1);
        Grid.SetRow(brand, 2);
        grid.Children.Add(head);
        grid.Children.Add(stats);
        grid.Children.Add(brand);
        return grid;
    }
}

/// <summary>Команда visor для терминала: скрипт и visor.cmd в %APPDATA%\Visor\cli, папка добавляется в PATH пользователя.</summary>
internal static class CliInstaller
{
    /// <summary>false — не получилось записать файлы или PATH.</summary>
    public static bool Install()
    {
        try
        {
            VisorCli.Key();
            Directory.CreateDirectory(VisorCli.Dir);
            File.WriteAllText(VisorCli.ScriptPath, VisorCli.Script(VisorPaths.PipeName), new UTF8Encoding(true));
            File.WriteAllText(VisorCli.CmdPath, VisorCli.Cmd, new UTF8Encoding(false));
            using var env = Registry.CurrentUser.CreateSubKey("Environment");
            var current = env.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            if (VisorCli.WithDirectory(current, VisorCli.Dir) is { } updated)
            {
                env.SetValue("Path", updated, current != null && current.Contains('%') ? RegistryValueKind.ExpandString : RegistryValueKind.String);
                // Новые окна терминала увидят PATH сразу.
                SendMessageTimeout(0xFFFF, 0x001A, 0, "Environment", 2, 2000, out _);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);
}

internal static class Relaunch
{
    /// <summary>Закрывает Visor и запускает его снова: новый процесс ждёт, пока старый отпустит замок одного экземпляра.</summary>
    public static void Now(IslandWindow window)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe != null) Process.Start(new ProcessStartInfo(exe, App.UpdatedFlag) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            S.Say(L.T("Не удалось перезапустить Visor: ") + e.Message);
            return;
        }
        window.Quit();
    }
}
