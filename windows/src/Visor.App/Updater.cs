using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Visor.Core;

namespace Visor.App;

/// <summary>Проверка новой версии, как UpdateChecker на Mac: через 5 секунд после каждого запуска и потом раз в сутки Visor
/// спрашивает последний релиз на GitHub. Без спроса ничего не скачивает: если вышла версия новее, остров раскрывается
/// со строкой «Вышла версия X. Обновить?». «Позже» откладывает вопрос до следующего запуска. «Обновить» — Visor сам скачивает
/// архив для этого компьютера, сверяет SHA-256 с SHA256SUMS-windows, заменяет Visor.exe (текущий остаётся рядом как .old)
/// и перезапускается. Окно PowerShell не открывается.</summary>
internal static class Updater
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromHours(1) };
    private static DateTimeOffset _flashUntil;
    private static string? _announced;
    private static Updates.Release? _release;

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
    /// <summary>Доля скачанного архива, 0–1.</summary>
    public static double Progress { get; private set; }
    public static string? Error { get; private set; }
    /// <summary>«Позже»: до следующего запуска Visor про эту версию не спрашивает.</summary>
    public static bool Postponed { get; private set; }
    public static bool Available => Latest != null && Updates.IsNewer(Latest, Current);

    /// <summary>Показывать ли в острове строку «Вышла версия X. Обновить?». Сама она не исчезает.</summary>
    public static bool PromptVisible => Installing || Updates.ShouldPrompt(Latest, Current, Postponed);

    /// <summary>Новая версия найдена при запуске: остров раскрывается сам, чтобы вопрос увидели.</summary>
    public static event Action? PromptRequested;

    /// <summary>Таблетка «Вышла версия X» в первые полминуты после того, как нашлась новая версия.</summary>
    public static PillState? Flash => Available && DateTimeOffset.UtcNow < _flashUntil ? new PillState(PillKind.Update, L.T($"Вышла версия {Latest}")) : null;

    private static string Asset => Updates.Asset(RuntimeInformation.OSArchitecture == Architecture.Arm64);

    public static void Start()
    {
        Latest = S.Defaults.String("updates.latest");
        if (Environment.ProcessPath is { } exe) UpdateInstaller.CleanUp(exe);
        Timer.Tick += (_, _) => _ = CheckIfDue();
        Timer.Start();
        // Проверка при каждом запуске, через 5 секунд, когда остров уже на месте.
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        first.Tick += (_, _) =>
        {
            first.Stop();
            _ = Check(atLaunch: true);
        };
        first.Start();
    }

    /// <summary>Для снимков: как выглядит вопрос, когда вышла версия latest.</summary>
    public static void Preview(string? latest)
    {
        Latest = latest;
        Postponed = false;
    }

    private static DateTimeOffset? CheckedAt =>
        DateTimeOffset.TryParse(S.Defaults.String("updates.checkedAt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;

    public static async Task CheckIfDue()
    {
        if (Updates.Due(CheckedAt, DateTimeOffset.UtcNow)) await Check();
    }

    public static void Postpone()
    {
        Postponed = true;
        S.Notify();
    }

    /// <param name="atLaunch">Проверка при запуске Visor: найдя новую версию, она раскрывает остров с вопросом.</param>
    public static async Task Check(bool atLaunch = false)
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
                Error = status == 404 ? null : L.T($"GitHub ответил {status}.");
                return;
            }
            // Нет архива для этой архитектуры (например, в релизе только Mac-версия): тишина.
            if (Updates.Parse(await response.Content.ReadAsStringAsync(), Asset) is not { } release)
            {
                Error = null;
                return;
            }
            Error = null;
            _release = release;
            Latest = release.Version;
            Page = release.Page;
            S.Defaults.Set("updates.latest", release.Version);
            // Сообщение один раз за запуск на каждую версию: таблетка на полминуты, а при запуске ещё и раскрытый остров с вопросом.
            if (PromptVisible && _announced != release.Version)
            {
                _announced = release.Version;
                _flashUntil = DateTimeOffset.UtcNow.AddSeconds(30);
                if (atLaunch) PromptRequested?.Invoke();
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

    /// <summary>Скачать, проверить, заменить, перезапустить. Любая неудача остаётся текстом в строке обновления; Visor при этом не трогается.</summary>
    public static async void Install()
    {
        if (Installing) return;
        Installing = true;
        Progress = 0;
        Error = null;
        S.Notify();
        var zip = Path.Combine(Path.GetTempPath(), $"visor-update-{Environment.ProcessId}.zip");
        try
        {
            // Версия известна из прошлого запуска, а ссылок ещё нет: спросить GitHub заново.
            if (_release?.AssetUrl == null) await Check();
            if (_release is not { AssetUrl: { } assetUrl } release)
                throw new UpdateInstaller.Failure(Error ?? "В релизе нет архива для этого компьютера.");
            if (release.SumsUrl is not { } sumsUrl)
                throw new UpdateInstaller.Failure(L.T($"В релизе нет файла {Updates.SumsName}: проверить архив нечем. Обновление не поставлено."));
            if (Environment.ProcessPath is not { } exe || !string.Equals(Path.GetFileName(exe), UpdateInstaller.ExeName, StringComparison.OrdinalIgnoreCase))
                throw new UpdateInstaller.Failure("Visor запущен не из Visor.exe: обновите командой из README.");

            var sums = await GetText(sumsUrl);
            await Download(assetUrl, zip);
            // Сверка суммы и замена файла идут не в потоке интерфейса: архив весит десятки мегабайт.
            await Task.Run(() => UpdateInstaller.Apply(zip, sums, Asset, exe));
            Process.Start(new ProcessStartInfo(exe, App.UpdatedFlag) { UseShellExecute = false })?.Dispose();
            (Application.Current.MainWindow as IslandWindow)?.Quit();
        }
        catch (Exception e) when (e is UpdateInstaller.Failure or HttpRequestException or TaskCanceledException or IOException
                                      or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Error = e is UpdateInstaller.Failure ? e.Message
                : e is HttpRequestException or TaskCanceledException ? "Не удалось скачать обновление: нет связи с GitHub."
                : L.T("Не удалось поставить обновление: ") + e.Message;
            Installing = false;
            S.Notify();
        }
        finally
        {
            try { File.Delete(zip); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<string> GetText(string url)
    {
        if (!Updates.Trusted(url)) throw new UpdateInstaller.Failure("Ссылка на файл релиза ведёт не на GitHub. Обновление не поставлено.");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Visor");
        using var response = await Downloads.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>Архив качается дольше обычных запросов: у него свой клиент без 20-секундного предела.</summary>
    private static readonly HttpClient Downloads = new() { Timeout = TimeSpan.FromMinutes(10) };

    private static async Task Download(string url, string path)
    {
        if (!Updates.Trusted(url)) throw new UpdateInstaller.Failure("Ссылка на архив ведёт не на GitHub. Обновление не поставлено.");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Visor");
        using var response = await Downloads.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response.Content.ReadAsStreamAsync();
        await using var target = File.Create(path);
        var buffer = new byte[81920];
        long done = 0;
        var shown = -1;
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read));
            done += read;
            if (total <= 0) continue;
            Progress = (double)done / total;
            // Строка в острове обновляется раз в процент, а не на каждый кусок.
            var percent = (int)(Progress * 100);
            if (percent == shown) continue;
            shown = percent;
            S.Notify();
        }
    }

    /// <summary>Подпись для строки настроек.</summary>
    public static string Status =>
        Installing ? L.T($"скачиваю и ставлю версию {Latest}: {(int)(Progress * 100)} %")
        : Error != null && Available ? Error
        : Available ? L.T($"вышла версия {Latest}, у вас {Current}")
        : Checking ? "проверяю…"
        : Error ?? L.T($"у вас последняя версия {Current}");
}
