using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Самопроверка без экрана: Visor.exe --snapshot &lt;папка&gt; рисует плашку, каждую вкладку, страницу «+», разделы настроек,
/// подсказку и вопросы об обновлении и автозапуске в PNG (RenderTargetBitmap), окно при этом не показывается.
/// Данные берутся из пустой временной папки: настоящие настройки не читаются и не меняются, сети и таймеров нет.
/// Что не удалось нарисовать, записывается в errors.txt, и процесс завершается с кодом 1.</summary>
internal static class Snapshot
{
    private const double Margin = 24;
    private static readonly List<string> Errors = [];
    private static readonly List<string> Done = [];

    public static int Run(string folder)
    {
        string? data = null;
        try
        {
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
            data = Path.Combine(Path.GetTempPath(), "visor-snapshot-" + Environment.ProcessId);
            Directory.CreateDirectory(data);
            VisorPaths.UseDirectory(data);
            // «Хуки установлены» и прочее не должно зависеть от того, что стоит на этой машине.
            AgentTargets.HomeOverride = data;
            S.Start(live: false);
            var window = new IslandWindow(snapshot: true);

            Shot(window, folder, "01-pill", window.SnapshotClosed);
            var number = 10;
            foreach (var tab in IslandTabs.All)
            {
                var t = tab;
                Shot(window, folder, $"{number++}-tab-{tab.Key()}", () => window.SnapshotOpen(t));
            }
            Shot(window, folder, "20-hint", () => window.SnapshotOpen(IslandTab.Agents), window.SnapshotHint);
            Shot(window, folder, "21-add-page", () => window.SnapshotOpen(IslandTab.Agents, IslandPageKind.Add));
            number = 30;
            foreach (var settings in SettingsTabs.All)
            {
                var s = settings;
                Shot(window, folder, $"{number++}-settings-{settings.ToString().ToLowerInvariant()}", () => window.SnapshotOpen(IslandTab.Agents, IslandPageKind.Settings, s));
            }
            Shot(window, folder, "50-update-question", () =>
            {
                Updater.Preview("9.9.9");
                window.SnapshotOpen(IslandTab.Media);
            });
            Updater.Preview(null);
            Shot(window, folder, "51-autostart-question", () => window.SnapshotOpen(IslandTab.Time, askAutostart: true));
            // Оформление: синий акцент, свой фон, 70 %, крупный размер, плашка снизу (скругление сверху).
            S.Look.SetAccent("#70B0FF");
            S.Look.SetCustomBackground("#1B2A3D");
            S.Look.SetOpacity(70);
            S.Look.SetSize(IslandSize.Large);
            S.Look.SetDock(new IslandDock(DockEdge.Bottom, DockAlign.Center), null);
            Shot(window, folder, "60-look-custom-settings", () => window.SnapshotOpen(IslandTab.Agents, IslandPageKind.Settings, SettingsTab.Look));
            Shot(window, folder, "61-look-custom-pill", window.SnapshotClosed);
        }
        catch (Exception e)
        {
            Errors.Add("Запуск: " + e);
        }
        try
        {
            File.WriteAllLines(Path.Combine(folder, "index.txt"), Done);
            if (Errors.Count > 0) File.WriteAllLines(Path.Combine(folder, "errors.txt"), Errors);
            if (data != null) Directory.Delete(data, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Errors.Count == 0 ? 0 : 1;
    }

    /// <summary>Отложенные операции интерфейса (раскладка, перенос прокрутки) выполняются до снимка.</summary>
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Layout(FrameworkElement root)
    {
        Pump();
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        Pump();
    }

    /// <param name="after">Что сделать после первой раскладки (подсказке нужны готовые координаты кнопки).</param>
    private static void Shot(IslandWindow window, string folder, string name, Action prepare, Action? after = null)
    {
        try
        {
            prepare();
            var root = window.SnapshotRoot;
            Layout(root);
            if (after != null)
            {
                after();
                Layout(root);
            }
            Save(root, Path.Combine(folder, name + ".png"));
            Done.Add(name + ".png");
        }
        catch (Exception e)
        {
            Errors.Add($"{name}: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>PNG в двойном разрешении на сером фоне: на нём видны и скругления, и прозрачность острова.</summary>
    private static void Save(FrameworkElement root, string path)
    {
        const double scale = 2;
        var width = Math.Max(1, root.ActualWidth);
        var height = Math.Max(1, root.ActualHeight);
        var island = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        island.Render(root);

        var frame = new DrawingVisual();
        using (var dc = frame.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x64, 0x72)), null, new Rect(0, 0, width + Margin * 2, height + Margin * 2));
            dc.DrawImage(island, new Rect(Margin, Margin, width, height));
        }
        var picture = new RenderTargetBitmap((int)Math.Ceiling((width + Margin * 2) * scale), (int)Math.Ceiling((height + Margin * 2) * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
