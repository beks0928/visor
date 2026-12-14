using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Visor.Core;

namespace Visor.App;

/// <summary>Журнал сбоев: %APPDATA%\Visor\crash.log. Прежде Windows-версия падала молча, и понять причину было нельзя.</summary>
internal static class CrashLog
{
    public static string FilePath => Path.Combine(VisorPaths.SupportDir, "crash.log");
    private const long MaxBytes = 256 * 1024;

    public static void Write(string where, Exception error)
    {
        try
        {
            Directory.CreateDirectory(VisorPaths.SupportDir);
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes) File.Delete(FilePath);
            var version = typeof(CrashLog).Assembly.GetName().Version?.ToString(3) ?? "?";
            File.AppendAllText(FilePath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] Visor {version}, Windows {Environment.OSVersion.Version}, {RuntimeInformation.OSArchitecture}\n" +
                $"{Environment.ProcessPath}\n{error}\n\n");
        }
        catch (Exception) { }
    }
}

/// <summary>Своя папка Visor: %LOCALAPPDATA%\Programs\Visor, как после install.ps1. Скачанный Visor.exe, запущенный из
/// «Загрузок», с Рабочего стола или прямо из архива, один раз переезжает туда, получает ярлык в «Пуске» и запускается
/// уже оттуда. Иначе автозапуск вёл на файл, который потом удаляли, и после перезагрузки Visor не появлялся.</summary>
internal static class Install
{
    public static string Dir => InstallRules.Dir(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public static bool IsInstalled => Environment.ProcessPath is { } exe && InstallRules.IsInside(exe, Dir);

    private static IEnumerable<string> TransientDirs()
    {
        yield return Path.GetTempPath();
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B")) // «Загрузки»
                     ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// <summary>Переехать, если Visor запущен из временного места. true: новая копия запущена, этот процесс выходит.
    /// Любая неудача остаётся в crash.log, а Visor работает с того места, откуда его запустили.</summary>
    public static bool MoveIfTransient()
    {
        if (Environment.ProcessPath is not { } exe) return false;
        try
        {
            if (!InstallRules.ShouldMove(exe, Dir, TransientDirs())) return false;
            Directory.CreateDirectory(Dir);
            var target = Path.Combine(Dir, InstallRules.ExeName);
            File.Copy(exe, target, overwrite: true);
            Unblock(target);
            Shortcut(target);
            // Новая копия ждёт, пока этот процесс отпустит замок «один Visor» (как после обновления).
            Process.Start(new ProcessStartInfo(target, App.UpdatedFlag) { UseShellExecute = false })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            CrashLog.Write("install", e);
            return false;
        }
    }

    /// <summary>Снять метку «скачано из интернета» (как Unblock-File): с ней Windows при входе в систему спрашивала
    /// «Открыть файл?» или не запускала Visor вовсе.</summary>
    public static void Unblock(string exe)
    {
        try { File.Delete(exe + ":Zone.Identifier"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    /// <summary>Ярлык в меню «Пуск», как у install.ps1.</summary>
    private static void Shortcut(string target)
    {
        try
        {
            var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Visor.lnk");
            if (Type.GetTypeFromProgID("WScript.Shell") is not { } type) return;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = target;
            shortcut.Save();
        }
        catch (Exception e)
        {
            CrashLog.Write("shortcut", e);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, nint token, out nint path);

    private static string? KnownFolder(Guid id)
    {
        try
        {
            if (SHGetKnownFolderPath(id, 0, 0, out var pointer) != 0) return null;
            var path = Marshal.PtrToStringUni(pointer);
            Marshal.FreeCoTaskMem(pointer);
            return path;
        }
        catch (Exception) { return null; }
    }
}
