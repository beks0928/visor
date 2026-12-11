using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Проверка новой версии: раз в сутки спрашивает последний релиз на GitHub. Само ничего не скачивает:
/// один раз на версию таблетка «Вышла версия X» (12 с), в «Настройки → Основные» и в меню по правому клику — «Обновить».
/// Кнопка запускает тот же установщик, что и команда из README (install.ps1): проверка суммы, закрыть Visor, поставить, открыть.</summary>
internal static class Updater
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromHours(1) };
    private static DateTimeOffset _flashUntil;

    public static string Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version;
            return v == null ? "0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    public static string? Latest { get; private set; }
    public static string? Page { get; private set; }
    public static bool Checking { get; private set; }
    public static bool Installing { get; private set; }
    public static string? Error { get; private set; }
    public static bool Available => Latest != null && Updates.IsNewer(Latest, Current);

    /// <summary>Таблетка «Вышла версия X» в первые 12 секунд после того, как нашлась новая версия.</summary>
    public static PillState? Flash => Available && DateTimeOffset.UtcNow < _flashUntil ? new PillState(PillKind.Update, $"Вышла версия {Latest}") : null;

    private static string Asset => Updates.Asset(RuntimeInformation.OSArchitecture == Architecture.Arm64);

    public static void Start()
    {
        Latest = S.Defaults.String("updates.latest");
        Timer.Tick += (_, _) => _ = CheckIfDue();
        Timer.Start();
        // Первая проверка через минуту после запуска, чтобы не мешать старту.
        var first = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        first.Tick += (_, _) =>
        {
            first.Stop();
            _ = CheckIfDue();
        };
        first.Start();
    }

    private static DateTimeOffset? CheckedAt =>
        DateTimeOffset.TryParse(S.Defaults.String("updates.checkedAt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;

    public static async Task CheckIfDue()
    {
        if (Updates.Due(CheckedAt, DateTimeOffset.UtcNow)) await Check();
    }

    public static async Task Check()
    {
        if (Checking) return;
        Checking = true;
        S.Notify();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Updates.LatestUrl);
            request.Headers.UserAgent.ParseAdd("Visor");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await S.Http.SendAsync(request);
            S.Defaults.Set("updates.checkedAt", DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            var status = (int)response.StatusCode;
            // 404: опубликованных релизов нет (есть только черновик).
            if (status != 200)
            {
                Error = status == 404 ? null : $"GitHub ответил {status}.";
                return;
            }
            if (Updates.Parse(await response.Content.ReadAsStringAsync(), Asset) is not { } release)
            {
                Error = null;
                return;
            }
            Error = null;
            Latest = release.Version;
            Page = release.Page;
            S.Defaults.Set("updates.latest", release.Version);
            // Таблетка один раз на каждую новую версию, без напоминаний каждый день.
            if (Available && S.Defaults.String("updates.announced") != release.Version)
            {
                S.Defaults.Set("updates.announced", release.Version);
                _flashUntil = DateTimeOffset.UtcNow.AddSeconds(12);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Error = "Нет связи с GitHub, проверю позже.";
        }
        finally
        {
            Checking = false;
            S.Notify();
        }
    }

    /// <summary>Окно PowerShell с установщиком из README: он закроет Visor, поставит новую версию и откроет её.</summary>
    public static void Install()
    {
        if (Installing) return;
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -Command \"irm {Updates.InstallScript} | iex\"") { UseShellExecute = true });
            Installing = true;
        }
        catch (Exception)
        {
            Error = "Не удалось запустить обновление. Выполните команду из README в PowerShell.";
        }
        S.Notify();
    }

    /// <summary>Подпись для строки настроек.</summary>
    public static string Status =>
        Installing ? "ставлю новую версию, Visor перезапустится сам"
        : Available ? $"вышла версия {Latest}, у вас {Current}"
        : Checking ? "проверяю…"
        : Error ?? $"у вас последняя версия {Current}";
}
