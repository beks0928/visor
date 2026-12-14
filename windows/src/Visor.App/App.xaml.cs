using System.Windows;
using Visor.Core;

namespace Visor.App;

public partial class App : Application
{
    /// <summary>Visor запущен самим собой после обновления: прежний процесс ещё закрывается.</summary>
    public const string UpdatedFlag = "--updated";

    /// <summary>Visor.exe --snapshot &lt;папка&gt;: нарисовать все экраны в PNG и выйти.</summary>
    public const string SnapshotFlag = "--snapshot";

    private Mutex? _single;
    private bool _owner;
    /// <summary>Службы запущены. Копия, которая только переехала в свою папку, их не запускала и не останавливает.</summary>
    private bool _started;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var snapshot = Array.IndexOf(e.Args, SnapshotFlag);
        if (snapshot >= 0)
        {
            // Код выхода 1, если какой-то экран нарисовать не удалось: по нему падает шаг в GitHub Actions.
            var lang = Array.IndexOf(e.Args, "--lang");
            var english = lang >= 0 && lang + 1 < e.Args.Length && e.Args[lang + 1].StartsWith("en", StringComparison.OrdinalIgnoreCase);
            var code = Snapshot.Run(snapshot + 1 < e.Args.Length && !e.Args[snapshot + 1].StartsWith("--") ? e.Args[snapshot + 1] : "snapshots", english);
            Environment.ExitCode = code;
            Shutdown(code);
            return;
        }
        // Второй запуск ничего не открывает: Visor уже висит у края экрана.
        _single = new Mutex(true, "Visor.Windows.SingleInstance", out _owner);
        if (!_owner && e.Args.Contains(UpdatedFlag))
        {
            // После обновления новая версия стартует, пока старая ещё закрывается: ждём, пока она отпустит замок.
            try { _owner = _single.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { _owner = true; }
        }
        if (!_owner)
        {
            Shutdown();
            return;
        }
        // Ошибка в одной кнопке или службе не роняет остров: она пишется в crash.log, Visor работает дальше.
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write("ui", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error) CrashLog.Write("fatal", error);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLog.Write("task", args.Exception);
            args.SetObserved();
        };
        try
        {
            // Скачанный Visor.exe из «Загрузок» или архива сначала переезжает в свою папку и запускается оттуда.
            if (Install.MoveIfTransient())
            {
                Shutdown();
                return;
            }
            S.Start();
            _started = true;
            Updater.Start();
            MainWindow = new IslandWindow();
            MainWindow.Show();
            Autostart.Repair();
        }
        catch (Exception error)
        {
            // Прежде здесь Visor молча закрывался, и было непонятно, почему он «не открывается».
            CrashLog.Write("start", error);
            MessageBox.Show(L.T($"Visor не запустился: {error.Message}\n\nПодробности записаны в {CrashLog.FilePath}"),
                "Visor", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Замок «один Visor» отпускается всегда, даже если остановка служб упала: иначе новая копия (после переезда или
        // обновления) ждала бы его и закрывалась, и Visor не запускался вовсе.
        try
        {
            if (_started) S.Stop();
        }
        catch (Exception error)
        {
            CrashLog.Write("exit", error);
        }
        finally
        {
            if (_owner) _single?.ReleaseMutex();
            _single?.Dispose();
        }
        base.OnExit(e);
    }
}
