using System.Windows;

namespace Visor.App;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Второй запуск ничего не открывает: Visor уже висит у верхнего края.
        _single = new Mutex(true, "Visor.Windows.SingleInstance", out var first);
        if (!first)
        {
            Shutdown();
            return;
        }
        base.OnStartup(e);
        S.Start();
        Updater.Start();
        MainWindow = new IslandWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        S.Stop();
        _single?.Dispose();
        base.OnExit(e);
    }
}
