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

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    /// <summary>На переднем плане окно терминала (Windows Terminal, cmd, PowerShell…).</summary>
    private static bool TerminalFocused()
    {
        try
        {
            var window = GetForegroundWindow();
            if (window == 0 || GetWindowThreadProcessId(window, out var pid) == 0) return false;
            using var process = Process.GetProcessById((int)pid);
            return SoundSettings.IsTerminal(process.ProcessName);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    public static void Play(SoundEvent e, SoundSettings settings, bool preview = false)
    {
        var terminal = !preview && settings.SkipWhenTerminalFocused && e != SoundEvent.Timer && TerminalFocused();
        if (!settings.ShouldPlay(DateTime.Now, preview, terminal)) return;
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

/// <summary>Что играет: все медиа-сессии Windows (Spotify, Apple Music, Яндекс Музыка, браузер, «Медиаплеер»…).
/// Какую показать, решает PlayerModel (заиграла последней); последняя песня с обложкой запоминается на диске.</summary>
internal sealed class MediaSession
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly Dictionary<string, GlobalSystemMediaTransportControlsSession> _sessions = new();
    private bool _busy;
    private readonly ArtGate _coverGate = new();
    private readonly ArtGate _avatarGate = new();
    private string _state = "";
    private readonly Dictionary<string, BitmapImage?> _avatars = new();

    public MediaSession(PlayerModel model) => Model = model;

    public PlayerModel Model { get; }
    public TrackInfo? Track => Model.NowPlaying;
    public BitmapImage? Cover { get; private set; }
    public BitmapImage? Avatar { get; private set; }
    public string? Failure { get; private set; }
    public event Action? Changed;

    /// <summary>Для таблетки «Музыка»: только то, что живо сейчас.</summary>
    public string? Title => Track is { Live: true } t ? t.Title : null;
    public bool Playing => Track is { Live: true, IsPlaying: true };

    private static string CoverPath => Path.Combine(VisorPaths.SupportDir, "player-cover.bin");
    private static string CoverKeyPath => Path.Combine(VisorPaths.SupportDir, "player-cover.txt");

    public async Task Refresh()
    {
        // В режиме снимков песню задаёт сам снимок: опрос Windows (там музыки нет) сбросил бы её в «программа закрыта»,
        // и играющий плеер с кнопками и полосой времени в снимки не попадал.
        if (_busy || S.Snapshot) return;
        _busy = true;
        var found = new List<TrackInfo>();
        string? current = null;
        try
        {
            if (_manager == null)
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                // Смена песни и пауза приходят событием, а не через две секунды опроса: кнопки и текст песни не отстают,
                // а своим часам позиции (PositionClock) важно знать начало песни точно.
                _manager.SessionsChanged += (_, _) => { lock (_watched) _watched.Clear(); Poke(); };
                _manager.CurrentSessionChanged += (_, _) => Poke();
            }
            _sessions.Clear();
            current = _manager.GetCurrentSession() is { } cur ? MediaSourceInfo.Detect(cur.SourceAppUserModelId ?? "").Id : null;
            foreach (var session in _manager.GetSessions())
            {
                try
                {
                    var source = MediaSourceInfo.Detect(session.SourceAppUserModelId ?? "");
                    var properties = await session.TryGetMediaPropertiesAsync();
                    if (string.IsNullOrWhiteSpace(properties?.Title)) continue;
                    var timeline = session.GetTimelineProperties();
                    var duration = (timeline.EndTime - timeline.StartTime).TotalSeconds;
                    var at = timeline.LastUpdatedTime.Year > 2000 ? timeline.LastUpdatedTime : DateTimeOffset.UtcNow;
                    var playing = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    found.Add(new TrackInfo(source, properties.Title, properties.Artist ?? "", properties.AlbumTitle ?? "",
                        duration > 0 ? duration : null, duration > 0 ? timeline.Position.TotalSeconds : null, at, playing));
                    _sessions[source.Id] = session;
                    MusicLauncher.Remember(source.Id, session.SourceAppUserModelId);
                    Watch(session);
                }
                catch (Exception) { }
            }
            Failure = null;
        }
        catch (Exception)
        {
            Failure = "Windows не отдал список медиа-сессий.";
        }
        finally
        {
            if (Failure == null) Arbitrate(found);
            Model.Update(found, current, DateTimeOffset.UtcNow);
            _busy = false;
        }
        await LoadArt();
        var t = Track;
        // Программа не сообщает длину песни: она берётся из каталога, и у песни появляется полоса времени.
        if (t is { Live: true, Estimated: true, Duration: null, Artist.Length: > 0 } && !Model.KnowsDuration(t.Key) && _durationAsked.Add(t.Key))
            _ = LookUpDuration(t);
        var state = $"{t?.Key}|{t?.Source.Id}|{t?.IsPlaying}|{t?.Live}|{t?.Duration:F0}|{t?.Position != null}|{Cover != null}|{Avatar != null}|{Model.SourcesVisible}|{Failure}";
        var paused = t is { IsPlaying: not true };
        if (state != _state || paused && t?.Position != null)
        {
            _state = state;
            Changed?.Invoke();
        }
    }

    private readonly HashSet<string> _watched = new();
    private readonly HashSet<string> _durationAsked = new();

    /// <summary>Событие Windows приходит не в потоке окна: опрос запускается в нём.</summary>
    private void Poke() => Application.Current?.Dispatcher.BeginInvoke(() => { _ = Refresh(); });

    private void Watch(GlobalSystemMediaTransportControlsSession session)
    {
        var id = session.SourceAppUserModelId ?? "";
        lock (_watched)
        {
            if (!_watched.Add(id)) return;
        }
        try
        {
            session.MediaPropertiesChanged += (_, _) => Poke();
            session.PlaybackInfoChanged += (_, _) => Poke();
        }
        catch (Exception) { }
    }

    private async Task LookUpDuration(TrackInfo track)
    {
        if (_durationAsked.Count > 300) _durationAsked.Clear();
        try
        {
            if (Deezer.ParseTrackDuration(await S.Http.GetStringAsync(Deezer.TrackUrl(track.Title, Deezer.PrimaryArtist(track.Artist)))) is { } seconds)
                Model.SetDuration(track.Key, seconds);
        }
        catch (Exception) { }
    }

    /// <summary>Нажали на строку текста у песни, чью позицию считает Visor: текст идёт от этой строки.</summary>
    public void Anchor(double position)
    {
        if (Model.Anchor(position, DateTimeOffset.UtcNow)) Changed?.Invoke();
    }

    /// <summary>Обложка из сессии Windows, без неё — из Deezer или iTunes. Не нашлась — ищется снова с паузами (ArtGate):
    /// программа часто сообщает песню раньше картинки. Последняя хранится на диске и остаётся, когда программа закрыта.</summary>
    private async Task LoadArt()
    {
        if (Track is not { } track) return;
        var another = track.Key != _coverGate.Key;
        if (_coverGate.Begin(track.Key, DateTimeOffset.UtcNow))
        {
            if (another) Cover = null;
            byte[]? bytes = null;
            if (track.Live && _sessions.TryGetValue(track.Source.Id, out var session))
            {
                try
                {
                    if ((await session.TryGetMediaPropertiesAsync())?.Thumbnail is { } thumb)
                    {
                        using var stream = (await thumb.OpenReadAsync()).AsStreamForRead();
                        using var memory = new MemoryStream();
                        await stream.CopyToAsync(memory);
                        bytes = memory.ToArray();
                    }
                }
                catch (Exception) { }
            }
            try
            {
                if (bytes == null && File.Exists(CoverKeyPath) && File.ReadAllText(CoverKeyPath) == track.Key && File.Exists(CoverPath))
                    bytes = File.ReadAllBytes(CoverPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (bytes == null && track.Artist.Length > 0)
            {
                try
                {
                    if (Deezer.ParseTrackCover(await S.Http.GetStringAsync(Deezer.TrackUrl(track.Title, Deezer.PrimaryArtist(track.Artist)))) is { } url)
                        bytes = await S.Http.GetByteArrayAsync(url);
                }
                catch (Exception) { }
            }
            if (bytes == null && track.Artist.Length > 0 && _coverGate.Key == track.Key)
            {
                try
                {
                    var artistName = Deezer.PrimaryArtist(track.Artist);
                    var hits = ITunesSearch.Parse(await S.Http.GetStringAsync(ITunesSearch.Url($"{artistName} {track.Title}")));
                    if (ITunesSearch.Cover(hits, track.Title, artistName) is { } url) bytes = await S.Http.GetByteArrayAsync(url);
                }
                catch (Exception) { }
            }
            var image = bytes != null ? Image(bytes) : null;
            _coverGate.Finish(track.Key, image != null, DateTimeOffset.UtcNow);
            if (bytes != null && image != null && _coverGate.Key == track.Key)
            {
                Cover = image;
                try
                {
                    Directory.CreateDirectory(VisorPaths.SupportDir);
                    File.WriteAllBytes(CoverPath, bytes);
                    File.WriteAllText(CoverKeyPath, track.Key);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        var artist = Deezer.PrimaryArtist(track.Artist);
        var otherArtist = artist != _avatarGate.Key;
        if (_avatarGate.Begin(artist, DateTimeOffset.UtcNow))
        {
            if (otherArtist) Avatar = null;
            BitmapImage? avatar = null;
            if (artist.Length > 0 && !_avatars.TryGetValue(artist, out avatar))
            {
                try
                {
                    if (Deezer.ParseArtistPicture(await S.Http.GetStringAsync(Deezer.ArtistUrl(artist)), artist) is { } url)
                        avatar = Image(await S.Http.GetByteArrayAsync(url));
                }
                catch (Exception) { }
                if (avatar != null) _avatars[artist] = avatar;
            }
            _avatarGate.Finish(artist, avatar != null || artist.Length == 0, DateTimeOffset.UtcNow);
            if (_avatarGate.Key == artist) Avatar = avatar;
        }
    }

    private static BitmapImage? Image(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; }
    }

    private GlobalSystemMediaTransportControlsSession? Live =>
        Track is { Live: true } t && _sessions.TryGetValue(t.Source.Id, out var s) ? s : null;

    /// <summary>Играть или пауза. Команда выбирается по состоянию до нажатия: «Играть» включает, пауза плавно гасит звук
    /// программы (как на Mac). Кнопка сразу показывает новое состояние и держит его, пока плеер не догонит.
    /// Если программа уже закрыта, она открывается, и песня включается, как только появится её сессия.</summary>
    public async Task TogglePlay()
    {
        if (Live is { } session && Track is { } track)
        {
            var wasPlaying = track.IsPlaying == true;
            _hold = new PlaybackRules.CommandHold(track.Source.Id, !wasPlaying, DateTimeOffset.UtcNow + PlaybackRules.HoldFor);
            // Опрос с удержанием: кнопка показывает новое состояние ещё до того, как плеер выполнит команду.
            await Refresh();
            if (wasPlaying) await FadePause(track.Source.Id, session, PlaybackRules.ManualFadeSteps, PlaybackRules.ManualFadeStepMs);
            else await session.TryPlayAsync();
        }
        else if (Track is { } t) await Resume(t.Source.Id);
        await Refresh();
    }

    private PlaybackRules.CommandHold? _hold;
    /// <summary>Кто играл при прошлом опросе. null до первого опроса: при запуске Visor ничего не ставит на паузу.</summary>
    private HashSet<string>? _wasPlaying;
    private readonly HashSet<string> _fading = [];

    /// <summary>Затухание и пауза: громкость программы в микшере за несколько шагов уходит в ноль, плеер встаёт на паузу,
    /// и громкость возвращается, только когда он замолчал: иначе на миг слышен хвост песни.</summary>
    private async Task FadePause(string sourceId, GlobalSystemMediaTransportControlsSession session, int steps, int stepMs)
    {
        if (!_fading.Add(sourceId)) return;
        try
        {
            var restore = await AudioFade.FadeOut(PlaybackRules.ProcessNames(sourceId), steps, stepMs);
            try { await session.TryPauseAsync(); } catch (Exception) { }
            if (restore == null) return;
            for (var i = 0; i < 10; i++)
            {
                try
                {
                    if (session.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) break;
                }
                catch (Exception) { break; }
                await Task.Delay(50);
            }
            await Task.Delay(600);
            restore();
        }
        finally { _fading.Remove(sourceId); }
    }

    /// <summary>Источник, который поставили на паузу из-за микрофона: его и включаем обратно.</summary>
    private string? _micPaused;

    /// <summary>Микрофон включился (диктовка, звонок, голосовое): музыка медленно стихает и встаёт на паузу.
    /// Выключился: включается обратно, если играет то же и оно всё ещё на паузе (вы не включили другое сами).</summary>
    public async Task MicChanged(bool on)
    {
        var enabled = S.Defaults.Bool(PlaybackRules.FadeOnMicKey) ?? true;
        var track = Track;
        var session = Live;
        var playingHere = track is { IsPlaying: true } && session != null;
        switch (PlaybackRules.OnMic(on, playingHere, _micPaused != null, enabled))
        {
            case PlaybackRules.MicAction.FadeOut when track != null && session != null:
                _micPaused = track.Source.Id;
                var hold = PlaybackRules.HoldFor + TimeSpan.FromMilliseconds(PlaybackRules.AutoFadeSteps * PlaybackRules.AutoFadeStepMs);
                _hold = new PlaybackRules.CommandHold(track.Source.Id, false, DateTimeOffset.UtcNow + hold);
                await FadePause(track.Source.Id, session, PlaybackRules.AutoFadeSteps, PlaybackRules.AutoFadeStepMs);
                break;
            case PlaybackRules.MicAction.Resume:
                var paused = _micPaused;
                _micPaused = null;
                if (track is { IsPlaying: false } && track.Source.Id == paused && session != null)
                {
                    try { await session.TryPlayAsync(); } catch (Exception) { }
                }
                break;
            default:
                if (!on) _micPaused = null;
                break;
        }
        await Refresh();
    }

    /// <summary>Удержание кнопки после команды и пауза музыки, когда заиграло другое (видео в браузере, вкладка, программа).</summary>
    private void Arbitrate(List<TrackInfo> found)
    {
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < found.Count; i++)
        {
            var (playing, release) = PlaybackRules.Held(found[i].IsPlaying, found[i].Source.Id, _hold, now);
            if (release) _hold = null;
            if (playing != found[i].IsPlaying) found[i] = found[i] with { IsPlaying = playing };
        }
        var state = found.GroupBy(t => t.Source.Id).ToDictionary(g => g.Key, g => g.Any(t => t.IsPlaying == true));
        foreach (var id in PlaybackRules.ToPause(_wasPlaying, state))
            if (_sessions.TryGetValue(id, out var session)) _ = FadePause(id, session, PlaybackRules.AutoFadeSteps, PlaybackRules.AutoFadeStepMs);
        _wasPlaying = state.Where(p => p.Value).Select(p => p.Key).ToHashSet();
    }

    public async Task Next()
    {
        if (Live is { } session) await session.TrySkipNextAsync();
        await Refresh();
    }

    public async Task Previous()
    {
        if (Live is { } session) await session.TrySkipPreviousAsync();
        await Refresh();
    }

    public async Task Seek(double seconds)
    {
        if (Live is { } session) await session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(seconds).Ticks);
        await Refresh();
    }

    private async Task Resume(string sourceId)
    {
        if (MusicApp.ForSource(sourceId) is not { } app || !MusicLauncher.IsInstalled(app))
        {
            Failure = "Откройте программу, в которой играла песня: Windows управляет только открытыми плеерами.";
            Changed?.Invoke();
            return;
        }
        MusicLauncher.Open(app);
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(750);
            await Refresh();
            if (_sessions.TryGetValue(sourceId, out var session))
            {
                await session.TryPlayAsync();
                return;
            }
        }
    }
}

/// <summary>Открывает сервис: приложение, если оно установлено, иначе сайт.</summary>
internal static class MusicLauncher
{
    private static string Local(params string[] parts) =>
        Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), .. parts]);

    private static bool Protocol(string name)
    {
        using var user = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + name);
        using var machine = Registry.ClassesRoot.OpenSubKey(name);
        return user != null || machine != null;
    }

    private static string? Package(string prefix)
    {
        try
        {
            var dir = Local("Packages");
            return Directory.Exists(dir) ? Directory.EnumerateDirectories(dir, prefix + "*").Select(Path.GetFileName).FirstOrDefault() : null;
        }
        catch (Exception) { return null; }
    }

    private static string? YandexExe()
    {
        var dir = Local("Programs", "YandexMusic");
        try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.exe").FirstOrDefault(f => !Path.GetFileName(f).StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) : null; }
        catch (Exception) { return null; }
    }

    /// <summary>Ярлыки «Пуска» (свои и общие) и рабочего стола: по ним находится программа, куда бы её ни поставили.</summary>
    private static (List<string> Paths, DateTime At) _shortcuts = ([], DateTime.MinValue);

    private static List<string> Shortcuts()
    {
        // Пять плиток сервисов спрашивают подряд: папки читаются один раз на всех.
        if ((DateTime.UtcNow - _shortcuts.At).TotalSeconds < 20) return _shortcuts.Paths;
        var found = new List<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };
        foreach (var folder in new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.DesktopDirectory })
        {
            try
            {
                var root = Environment.GetFolderPath(folder);
                if (root.Length > 0 && Directory.Exists(root)) found.AddRange(Directory.EnumerateFiles(root, "*.lnk", options));
            }
            catch (Exception) { }
        }
        _shortcuts = (found, DateTime.UtcNow);
        return found;
    }

    /// <summary>Открытая сейчас программа сервиса: путь к её файлу.</summary>
    private static string? RunningExe(MusicApp app)
    {
        foreach (var source in app.SourceIds)
        foreach (var name in PlaybackRules.ProcessNames(source))
        {
            try
            {
                foreach (var process in Process.GetProcessesByName(name))
                    using (process)
                    {
                        try { if (process.MainModule?.FileName is { Length: > 0 } path && File.Exists(path)) return path; }
                        catch (Exception) { }
                    }
            }
            catch (Exception) { }
        }
        return null;
    }

    private static readonly Dictionary<string, string> Remembered = new();

    /// <summary>Имя программы в Windows (AppUserModelId) из её медиа-сессии: по нему программа открывается, даже если
    /// стоит не там, где Visor её ищет. Запоминается, как только программа хоть раз что-то сыграла.</summary>
    public static void Remember(string sourceId, string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId) || MusicApp.ForSource(sourceId) == null) return;
        lock (Remembered)
        {
            if (Remembered.GetValueOrDefault(sourceId) == appId) return;
            Remembered[sourceId] = appId;
        }
        if (S.Defaults.String("music.appid." + sourceId) != appId)
        {
            S.Defaults.Set("music.appid." + sourceId, appId);
            lock (Ways) Ways.Clear();
        }
    }

    private static readonly Dictionary<string, (Action? Open, DateTime At)> Ways = new();

    /// <summary>Как открыть программу сервиса; null — её нет, остаётся сайт. Поиск идёт по диску, поэтому ответ живёт 20 секунд.</summary>
    private static Action? Way(MusicApp app)
    {
        lock (Ways)
        {
            if (Ways.TryGetValue(app.Id, out var cached) && (DateTime.UtcNow - cached.At).TotalSeconds < 20) return cached.Open;
        }
        Action? open = null;
        try { open = FindWay(app); }
        catch (Exception) { }
        lock (Ways) Ways[app.Id] = (open, DateTime.UtcNow);
        return open;
    }

    private static Action? FindWay(MusicApp app)
    {
        switch (app.Id)
        {
            case "spotify" when Protocol("spotify"):
                return () => U.Open("spotify:");
            case "spotify" when Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotify", "Spotify.exe") is var exe && File.Exists(exe):
                return () => U.Open(exe);
            case "yandex" when YandexExe() is { } exe:
                return () => U.Open(exe);
        }
        // Программа из Microsoft Store: её папка данных названа семейством пакета.
        string[] packages = app.Id switch
        {
            "spotify" => ["SpotifyAB.SpotifyMusic_"],
            "music" => ["AppleInc.AppleMusicWin_", "AppleInc.iTunes_"],
            "yandex" => ["A025C540.Yandex.Music_"],
            _ => [],
        };
        foreach (var prefix in packages)
            if (Package(prefix) is { } family)
                return () => Process.Start("explorer.exe", $"shell:AppsFolder\\{family}!{(app.Id == "spotify" ? "Spotify" : "App")}");
        if (app.FindShortcut(Shortcuts()) is { } shortcut) return () => U.Open(shortcut);
        if (RunningExe(app) is { } running) return () => U.Open(running);
        foreach (var source in app.SourceIds)
        {
            if (S.Defaults.String("music.appid." + source) is not { Length: > 0 } id) continue;
            if (File.Exists(id)) return () => U.Open(id);
            // Имя вида «ru.yandex.desktop.music» или «Семейство!App»: Windows открывает такую программу из папки приложений.
            if (id.Contains('!') || (id.Contains('.') && !id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                return () => Process.Start("explorer.exe", $"shell:AppsFolder\\{id}");
        }
        return null;
    }

    public static bool IsInstalled(MusicApp app) => Way(app) != null;

    public static void Open(MusicApp app)
    {
        if (Way(app) is not { } open)
        {
            U.Open(app.Site);
            return;
        }
        try { open(); }
        catch (Exception) { U.Open(app.Site); }
    }

    /// <summary>Поиск песни в сервисе: у Spotify в приложении, у остальных на сайте.</summary>
    public static void Search(MusicApp app, string query)
    {
        if (app.Id == "spotify" && !IsInstalled(app)) U.Open("https://open.spotify.com/search/" + Uri.EscapeDataString(query));
        else U.Open(app.SearchUrl(query));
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
            int? wait = null;
            try
            {
                var head = JsonNode.Parse(header);
                agent = head?["visor_agent"]?.GetValue<string>() ?? "claude";
                if (head?["wait"] is JsonValue w && w.TryGetValue<int>(out var seconds)) wait = seconds;
            }
            catch (Exception) { }
            var request = new HookRequest(agent, body, new PipeReply(pipe), wait);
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
        // При закрытой крышке (как на Mac): пока режим включён, закрытие крышки ничего не делает.
        if (LidAwake.Wanted) LidAwake.Hold(); else LidAwake.Restore();
        Changed?.Invoke();
    }

    public void Disable()
    {
        Active = false;
        Until = null;
        SetThreadExecutionState(Continuous);
        LidAwake.Restore();
        Changed?.Invoke();
    }

    public void Tick()
    {
        if (Active && Until is { } until && until <= DateTimeOffset.UtcNow) Disable();
    }
}

/// <summary>Не засыпать при закрытой крышке (LidAwake на Mac). На время режима «Не засыпать» действие при закрытии крышки
/// в текущей схеме питания становится «Ничего не делать» (от сети и от батареи), прежние значения запоминаются и
/// возвращаются, когда режим выключили, его срок вышел или Visor закрыли. Права администратора не нужны: меняется
/// своя схема питания, как в «Параметрах Windows».</summary>
internal static class LidAwake
{
    private const string WantedKey = "awake.lid";
    private const string SavedKey = "awake.lid.saved";
    private static Guid _buttons = new("4f971e89-eebd-4455-a8de-9e59040e7347");
    private static Guid _lidAction = new("5ca83367-6e45-459f-a27b-476b1d01c936");

    /// <summary>Включено в «Настройки → Не засыпать».</summary>
    public static bool Wanted
    {
        get => S.Defaults.Bool(WantedKey) ?? false;
        set => S.Defaults.Set(WantedKey, value);
    }

    /// <summary>Сейчас закрытие крышки ничего не делает по воле Visor.</summary>
    public static bool Holding => S.Defaults.String(SavedKey) != null;

    public static void Hold()
    {
        if (Holding || !ActiveScheme(out var scheme)) return;
        try
        {
            if (PowerReadACValueIndex(0, ref scheme, ref _buttons, ref _lidAction, out var ac) != 0
                || PowerReadDCValueIndex(0, ref scheme, ref _buttons, ref _lidAction, out var dc) != 0) return;
            S.Defaults.Set(SavedKey, $"{scheme}|{ac}|{dc}");
            Write(scheme, 0, 0);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { CrashLog.Write("lid", e); }
    }

    /// <summary>Вернуть прежнее действие при закрытии крышки. Вызывается и при запуске: если Visor закрылся,
    /// не успев вернуть его, это происходит при следующем запуске.</summary>
    public static void Restore()
    {
        if (S.Defaults is null || S.Defaults.String(SavedKey) is not { } saved) return;
        var parts = saved.Split('|');
        if (parts.Length == 3 && Guid.TryParse(parts[0], out var scheme) && uint.TryParse(parts[1], out var ac) && uint.TryParse(parts[2], out var dc))
        {
            try { Write(scheme, ac, dc); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { CrashLog.Write("lid", e); }
        }
        S.Defaults.Set(SavedKey, null);
    }

    private static void Write(Guid scheme, uint ac, uint dc)
    {
        PowerWriteACValueIndex(0, ref scheme, ref _buttons, ref _lidAction, ac);
        PowerWriteDCValueIndex(0, ref scheme, ref _buttons, ref _lidAction, dc);
        PowerSetActiveScheme(0, ref scheme);
    }

    private static bool ActiveScheme(out Guid scheme)
    {
        scheme = Guid.Empty;
        try
        {
            if (PowerGetActiveScheme(0, out var pointer) != 0) return false;
            scheme = Marshal.PtrToStructure<Guid>(pointer);
            LocalFree(pointer);
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, ref Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(nint root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(nint root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(nint root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(nint root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}

/// <summary>Слежение за крышкой: Awake выключается, когда крышку закрыли и снова открыли.</summary>
internal static class LidWatch
{
    private const int WmPowerBroadcast = 0x0218, PbtPowerSettingChange = 0x8013;
    private static Guid _lidSwitch = new("ba3e0f4d-b817-4094-a2d1-d56379e6a0f3");
    private static readonly LidCycle Cycle = new();

    public static void Register(nint hwnd)
    {
        S.Awake.Changed += () => Cycle.Awake(S.Awake.Active);
        try { RegisterPowerSettingNotification(hwnd, ref _lidSwitch, 0); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { CrashLog.Write("lid", e); }
    }

    /// <summary>WM_POWERBROADCAST с состоянием крышки: в Data 0 — закрыта, 1 — открыта.</summary>
    public static bool Handle(int msg, nint wParam, nint lParam)
    {
        if (msg != WmPowerBroadcast || wParam != PbtPowerSettingChange || lParam == 0) return false;
        if (Marshal.PtrToStructure<Guid>(lParam) != _lidSwitch) return false;
        var open = Marshal.ReadInt32(lParam, 20) != 0;
        if (Cycle.Lid(!open, S.Awake.Active)) S.Awake.Disable();
        return true;
    }

    [DllImport("user32.dll")] private static extern nint RegisterPowerSettingNotification(nint recipient, ref Guid setting, int flags);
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
        if (on && Environment.ProcessPath is { } exe)
        {
            key.SetValue("Visor", InstallRules.RunValue(exe));
            // Скачанный из интернета файл помечен Windows: при входе в систему он мог не запуститься или спросить
            // «Открыть файл?». Метка снимается, как в install.ps1 (Unblock-File).
            Install.Unblock(exe);
        }
        else if (!on) key.DeleteValue("Visor", false);
    }

    /// <summary>Автозапуск включён, но ведёт на другой файл (Visor переехал или раньше запускался из архива): поправить.</summary>
    public static void Repair()
    {
        try
        {
            if (Environment.ProcessPath is not { } exe || !Install.IsInstalled) return;
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            if (InstallRules.NeedsRepair(key?.GetValue("Visor") as string, exe)) Set(true);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            CrashLog.Write("autostart", e);
        }
    }

    /// <summary>То же, но отказ Windows (политика, права) не роняет Visor, а показывается строкой в острове.</summary>
    public static void TrySet(bool on)
    {
        try { Set(on); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            S.Say(L.T("Windows не дал изменить автозапуск: ") + e.Message);
        }
    }

    public static bool EnabledSafe
    {
        get
        {
            try { return Enabled; }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
        }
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
    public static string CodexAuthPath => CodexLimits.AuthPath(WinEnv.UserProfile, Environment.GetEnvironmentVariable("CODEX_HOME"));

    /// <summary>Спрашивает лимиты у codex app-server. Всегда возвращает состояние с причиной: не найден, не вошёл, не ответил.</summary>
    public static async Task<CodexLimits.Reply> Codex()
    {
        if (WinEnv.Find(AgentTarget.Codex) is not { } codex) return new CodexLimits.Reply(CodexState.NotFound, Error: "Codex не найден");
        var reply = await AskCodex(codex);
        // Без файла входа любая неудача значит одно: в Codex ещё не вошли.
        if (reply.State != CodexState.Ok && !File.Exists(CodexAuthPath))
            return new CodexLimits.Reply(CodexState.NotSignedIn, Error: "Codex: войдите в аккаунт");
        return reply;
    }

    private static async Task<CodexLimits.Reply> AskCodex(string codex)
    {
        Process p;
        try
        {
            var command = CliLaunch.Hidden(codex, "app-server");
            var info = new ProcessStartInfo(command.File, command.Arguments)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
                WorkingDirectory = WinEnv.UserProfile,
            };
            info.Environment["PATH"] = WinEnv.PathWith(codex);
            p = Process.Start(info) ?? throw new InvalidOperationException("процесс не создан");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new CodexLimits.Reply(CodexState.Failed, Error: L.T("Не удалось запустить codex: ") + e.Message);
        }
        using (p)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                // Ошибки codex пишет в stderr: их нужно вычитывать, иначе он встанет на заполненном канале.
                _ = p.StandardError.ReadToEndAsync(timeout.Token);
                await p.StandardInput.WriteAsync(CodexLimits.Request);
                await p.StandardInput.FlushAsync();
                while (await p.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
                    if (CodexLimits.Read(line, DateTimeOffset.UtcNow) is { } reply) return reply;
                return new CodexLimits.Reply(CodexState.Failed, Error: "Codex закрылся, не ответив на запрос лимитов.");
            }
            catch (OperationCanceledException)
            {
                return new CodexLimits.Reply(CodexState.Failed, Error: "Codex не ответил за 15 секунд.");
            }
            catch (IOException e)
            {
                return new CodexLimits.Reply(CodexState.Failed, Error: L.T("Codex оборвал связь: ") + e.Message);
            }
            finally
            {
                try { if (!p.HasExited) p.Kill(true); } catch (Exception) { }
            }
        }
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

    /// <summary>Видимое окно консоли с командой агента (claude auth login, codex login): браузер попросит подтвердить вход,
    /// это делает сам пользователь. Программа запускается по полному пути, поэтому «не найдена в PATH» здесь не бывает.
    /// Если она завершилась с ошибкой, окно ждёт клавишу: причина остаётся на экране.</summary>
    public static Process OpenConsole(string cliPath, string arguments)
    {
        var command = CliLaunch.Console(cliPath, arguments);
        var info = new ProcessStartInfo(command.File, command.Arguments)
        {
            UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = WinEnv.UserProfile,
        };
        info.Environment["PATH"] = WinEnv.PathWith(cliPath);
        return Process.Start(info) ?? throw new InvalidOperationException("Windows не запустил консоль.");
    }

    public static string? ReadClaudeCredentials()
    {
        try { return File.ReadAllText(ClaudeUsage.CredentialsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>Окружение Windows для поиска программ агентов: PATH процесса, пользователя и системы и известные папки.</summary>
internal static class WinEnv
{
    public static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string? RegistryPath(RegistryKey root, string subKey)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            return key?.GetValue("Path") as string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    /// <summary>Visor запущен из Проводника или автозапуска, и его PATH бывает старее, чем в новом окне терминала:
    /// к нему добавляется PATH пользователя и системы из реестра.</summary>
    public static string PathVar() => string.Join(';', new[]
    {
        Environment.GetEnvironmentVariable("PATH"),
        RegistryPath(Registry.CurrentUser, "Environment"),
        RegistryPath(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"),
    }.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>PATH для запускаемой программы: её папка первой, чтобы .cmd-обёртка npm нашла соседний node.</summary>
    public static string PathWith(string cliPath) => Path.GetDirectoryName(cliPath) + ";" + PathVar();

    public static CliEnv Cli() => new(
        PathVar(), UserProfile,
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetEnvironmentVariable("NVM_HOME"), Environment.GetEnvironmentVariable("NVM_SYMLINK"),
        File.Exists, dir => Directory.Exists(dir) ? Directory.EnumerateDirectories(dir) : []);

    public static string? Find(AgentTarget target) => CliLocator.Find(target.Command(), Cli());

    /// <summary>Какие программы агентов есть на компьютере.</summary>
    public static HashSet<AgentTarget> FindAll()
    {
        var env = Cli();
        return AgentTargets.All.Where(t => CliLocator.Find(t.Command(), env) != null).ToHashSet();
    }
}

/// <summary>Мониторы и их рабочие области (без панели задач) в единицах WPF.</summary>
internal static class Monitors
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    private delegate bool MonitorEnumProc(nint monitor, nint dc, nint rect, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnumProc callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);

    public sealed record Screen(string Name, ScreenRect Work, bool Primary);

    /// <summary>Сколько единиц WPF в одном пикселе экрана (1 при 100 %, 0,8 при 125 %).</summary>
    public static double Scale(System.Windows.Media.Visual visual) =>
        PresentationSource.FromVisual(visual)?.CompositionTarget is { } target ? target.TransformFromDevice.M11 : 1;

    /// <summary>Все мониторы, основной первым. Без ответа Windows — один экран по SystemParameters.</summary>
    public static List<Screen> All(double scale)
    {
        var found = new List<Screen>();
        try
        {
            EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
                if (GetMonitorInfoW(monitor, ref info))
                    found.Add(new Screen(info.Device, new ScreenRect(info.Work.Left * scale, info.Work.Top * scale,
                        (info.Work.Right - info.Work.Left) * scale, (info.Work.Bottom - info.Work.Top) * scale), (info.Flags & 1) != 0));
                return true;
            }, 0);
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { }
        if (found.Count == 0)
        {
            var work = SystemParameters.WorkArea;
            found.Add(new Screen("", new ScreenRect(work.X, work.Y, work.Width, work.Height), true));
        }
        return found.OrderByDescending(s => s.Primary).ToList();
    }

    /// <summary>Курсор в единицах WPF.</summary>
    public static Point Cursor(double scale) => GetCursorPos(out var p) ? new Point(p.X * scale, p.Y * scale) : new Point();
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
