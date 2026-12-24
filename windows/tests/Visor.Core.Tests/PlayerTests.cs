using Visor.Core;

namespace Visor.Core.Tests;

public sealed class PlayerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "visor-player-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    public PlayerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private TrackInfo Track(string app, string title, bool? playing, string artist = "Артист", double position = 30) =>
        new(MediaSourceInfo.Detect(app), title, artist, "Альбом", 200, position, _now, playing);

    /// <summary>Источник и плитка выбора описаны отдельно: цвет у них один, белый с чёрными значками, как у новой иконки Apple Music.</summary>
    [Fact]
    public void AppleMusicIsBlackAndWhite()
    {
        Assert.Equal("#FFFFFF", MediaSourceInfo.AppleMusic.Tint);
        Assert.True(MediaSourceInfo.AppleMusic.DarkGlyph);
        Assert.Equal(MediaSourceInfo.AppleMusic.Tint, MusicApp.ForSource(MediaSourceInfo.AppleMusic.Id)!.Tint);
        Assert.True(IconShapes.Has("notes"));
    }

    [Fact]
    public void EmptyPlayerShowsSourceChoice()
    {
        var model = new PlayerModel(_dir, new ListeningHistory(_dir));
        model.Update([], null, _now);
        Assert.Null(model.NowPlaying);
        Assert.True(model.SourcesVisible);
        Assert.Equal(["Spotify", "Apple Music", "Яндекс Музыка", "YouTube Music", "SoundCloud"], MusicApp.All.Select(a => a.Name));
    }

    [Fact]
    public void LastSongStaysAfterTheAppIsClosed()
    {
        var model = new PlayerModel(_dir, new ListeningHistory(_dir));
        model.Update([Track("Spotify.exe", "Песня", true)], "Spotify.exe", _now);
        Assert.True(model.NowPlaying!.Live);
        Assert.False(model.SourcesVisible);

        // Пауза: сессия ещё есть.
        _now = _now.AddSeconds(5);
        model.Update([Track("Spotify.exe", "Песня", false)], "Spotify.exe", _now);
        Assert.False(model.NowPlaying!.IsPlaying);

        // Spotify закрыли: сессии нет, песня остаётся без живого управления.
        model.Update([], null, _now);
        Assert.Equal("Песня", model.NowPlaying!.Title);
        Assert.False(model.NowPlaying.Live);
        Assert.False(model.NowPlaying.IsPlaying);
        Assert.False(model.SourcesVisible);
        Assert.Equal("spotify", model.NowPlaying.Source.Id);

        // И после перезапуска Visor.
        var again = new PlayerModel(_dir, new ListeningHistory(_dir));
        Assert.Equal("Песня", again.NowPlaying!.Title);
        again.Update([], null, _now);
        Assert.Equal("Песня", again.NowPlaying!.Title);
        Assert.Equal("Песня", new ListeningHistory(_dir).Entries.Single().Title);
    }

    [Fact]
    public void ChangeShowsSourcesAndPlayingHidesThem()
    {
        var model = new PlayerModel(_dir, new ListeningHistory(_dir));
        model.Update([Track("Spotify.exe", "Песня", false)], null, _now);
        model.ShowSources = true;
        Assert.True(model.SourcesVisible);
        model.Update([Track("Spotify.exe", "Песня", true)], null, _now);
        Assert.False(model.SourcesVisible);
    }

    [Fact]
    public void NewestPlayingSourceWins()
    {
        var model = new PlayerModel(null, new ListeningHistory(null));
        model.Update([Track("Spotify.exe", "А", true), Track("Chrome", "Б", false)], "Spotify.exe", _now);
        Assert.Equal("А", model.NowPlaying!.Title);
        _now = _now.AddSeconds(2);
        model.Update([Track("Spotify.exe", "А", true), Track("Chrome", "Б", true)], "Chrome", _now);
        Assert.Equal("Б", model.NowPlaying!.Title);
        // Всё на паузе: показывается то, что играло последним.
        _now = _now.AddSeconds(2);
        model.Update([Track("Spotify.exe", "А", false), Track("Chrome", "Б", false)], "Spotify.exe", _now);
        Assert.Equal("Б", model.NowPlaying!.Title);
    }

    [Fact]
    public void PreferredAppHoldsUntilAnotherPlays()
    {
        var model = new PlayerModel(null, new ListeningHistory(null)) { PreferredApp = "spotify" };
        model.Update([Track("Spotify.exe", "А", false), Track("Chrome", "Б", false)], "Chrome", _now);
        Assert.Equal("А", model.NowPlaying!.Title);
        model.Update([Track("Spotify.exe", "А", false), Track("Chrome", "Б", true)], "Chrome", _now.AddSeconds(1));
        Assert.Null(model.PreferredApp);
        Assert.Equal("Б", model.NowPlaying!.Title);
    }

    private TrackInfo Silent(string title, bool playing) =>
        new(MediaSourceInfo.Yandex, title, "Артист", "", null, null, _now, playing);

    [Fact]
    public void ClockCountsPositionForAppsWithoutTimeline()
    {
        // Приложение Яндекс Музыки не сообщает Windows позицию: её считает Visor, иначе текст песни стоит на первой строке.
        var model = new PlayerModel(null, new ListeningHistory(null));
        // Visor застал песню уже идущей: где она, неизвестно.
        model.Update([Silent("А", true)], null, _now);
        Assert.True(model.NowPlaying!.Estimated);
        Assert.Null(model.NowPlaying.Position);
        Assert.False(model.NowPlaying.CanSeek);
        // Песня сменилась на глазах: началась сейчас, дальше время идёт само.
        _now = _now.AddSeconds(40);
        model.Update([Silent("Б", true)], null, _now);
        Assert.Equal(0, model.NowPlaying!.Position);
        _now = _now.AddSeconds(30);
        model.Update([Silent("Б", true)], null, _now);
        Assert.Equal(30, model.NowPlaying!.Position!.Value, 6);
        Assert.Equal(35, model.NowPlaying.PositionAt(_now.AddSeconds(5)), 6);
        // На паузе время стоит.
        model.Update([Silent("Б", false)], null, _now);
        _now = _now.AddSeconds(60);
        model.Update([Silent("Б", false)], null, _now);
        Assert.Equal(30, model.NowPlaying!.Position!.Value, 6);
        model.Update([Silent("Б", true)], null, _now);
        _now = _now.AddSeconds(10);
        model.Update([Silent("Б", true)], null, _now);
        Assert.Equal(40, model.NowPlaying!.Position!.Value, 6);
        // Длина из каталога даёт полосу времени, но не перемотку.
        model.SetDuration(model.NowPlaying.Key, 200);
        model.Update([Silent("Б", true)], null, _now);
        Assert.Equal(200, model.NowPlaying!.Duration);
        Assert.False(model.NowPlaying.CanSeek);
        // Нажали на строку текста: часы идут от неё.
        Assert.True(model.Anchor(95, _now));
        Assert.Equal(95, model.NowPlaying!.Position);
        _now = _now.AddSeconds(5);
        model.Update([Silent("Б", true)], null, _now);
        Assert.Equal(100, model.NowPlaying!.Position!.Value, 6);
        // Та же песня пошла заново (повтор): часы начинают с начала.
        _now = _now.AddSeconds(110);
        model.Update([Silent("Б", true)], null, _now);
        Assert.Equal(10, model.NowPlaying!.Position!.Value, 6);
    }

    [Fact]
    public void ClockLeavesAppsWithTimelineAloneAndStartsNewAppFromZero()
    {
        var model = new PlayerModel(null, new ListeningHistory(null));
        model.Update([Track("Spotify.exe", "А", true)], null, _now);
        Assert.False(model.NowPlaying!.Estimated);
        Assert.True(model.NowPlaying.CanSeek);
        Assert.False(model.Anchor(10, _now));
        // Программа без позиции открылась при работающем Visor: её песня только начинается.
        _now = _now.AddSeconds(5);
        model.Update([Track("Spotify.exe", "А", false), Silent("В", true)], null, _now);
        Assert.Equal("В", model.NowPlaying!.Title);
        Assert.Equal(0, model.NowPlaying.Position);
        Assert.Equal(120.0, Deezer.ParseTrackDuration("""{"data":[{"title":"x","duration":120,"album":{"cover_big":"u"}}]}"""));
        Assert.Null(Deezer.ParseTrackDuration("""{"data":[]}"""));
        Assert.Null(Deezer.ParseTrackDuration("мусор"));
    }

    [Fact]
    public void ServiceOpensInstalledProgramNotSite()
    {
        // Программа сервиса находится по ярлыку в «Пуске», где бы она ни стояла: иначе Visor открывал сайт при установленном приложении.
        string[] shortcuts =
        [
            @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Удалить Яндекс Музыка.lnk",
            @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Яндекс Музыка.lnk",
            @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Spotify Installer.lnk",
            @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Chrome Apps\YouTube Music.lnk",
            @"C:\Users\u\Desktop\SoundCloud (1).lnk",
        ];
        MusicApp App(string id) => MusicApp.All.First(a => a.Id == id);
        Assert.EndsWith(@"Programs\Яндекс Музыка.lnk", App("yandex").FindShortcut(shortcuts));
        Assert.EndsWith("YouTube Music.lnk", App("ytmusic").FindShortcut(shortcuts));
        Assert.EndsWith("SoundCloud (1).lnk", App("soundcloud").FindShortcut(shortcuts));
        Assert.Null(App("spotify").FindShortcut(shortcuts));
        Assert.Null(App("music").FindShortcut(shortcuts));
    }

    [Fact]
    public void ChosenServiceWaitsInsteadOfPausedOther()
    {
        // Выбрали Яндекс Музыку, а она ещё молчит: плеер ждёт её и не показывает Spotify на паузе.
        var model = new PlayerModel(null, new ListeningHistory(null)) { PreferredApp = "yandex" };
        model.Update([Track("Spotify.exe", "А", false)], "Spotify.exe", _now);
        Assert.Null(model.NowPlaying);
        Assert.Equal("yandex", model.WaitingApp?.Id);
        Assert.True(model.SourcesVisible);
        // Заиграл Spotify: выбор снимается, плеер показывает его.
        model.Update([Track("Spotify.exe", "А", true)], "Spotify.exe", _now.AddSeconds(1));
        Assert.Null(model.PreferredApp);
        Assert.Null(model.WaitingApp);
        Assert.Equal("А", model.NowPlaying!.Title);
    }

    [Theory]
    [InlineData("Spotify.exe", "spotify", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "spotify", "Spotify")]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "music", "Apple Music")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "system-media", "Медиаплеер")]
    [InlineData("MSEdge", "web-msedge", "Edge")]
    [InlineData("Chrome", "web-chrome", "Chrome")]
    [InlineData("C:\\Program Files\\AIMP\\AIMP.exe", "app-aimp", "AIMP")]
    public void DetectsSources(string appId, string id, string name)
    {
        var s = MediaSourceInfo.Detect(appId);
        Assert.Equal(id, s.Id);
        Assert.Equal(name, s.Name);
    }

    [Fact]
    public void PositionRunsWhilePlaying()
    {
        var t = Track("Spotify.exe", "А", true, position: 10);
        Assert.Equal(15, t.PositionAt(_now.AddSeconds(5)), 3);
        Assert.Equal(10, (t with { IsPlaying = false }).PositionAt(_now.AddSeconds(5)), 3);
        Assert.Equal(200, t.PositionAt(_now.AddHours(1)), 3);
        Assert.Equal("3:07", TrackInfo.Format(187.9));
        Assert.False((t with { Live = false }).CanSeek);
    }

    [Fact]
    public void HistorySearchAndCatalogs()
    {
        var history = new ListeningHistory(null);
        history.Record(Track("Spotify.exe", "Ёлочка", true, "Детский хор"), _now);
        history.Record(Track("Spotify.exe", "Другая", true, "Beyoncé"), _now);
        Assert.Equal("Ёлочка", history.Search("елоч").Single().Title);
        Assert.Equal("Другая", history.Search("beyonce").Single().Title);
        Assert.Empty(history.Search("е"));

        var hits = ITunesSearch.Parse("""{"results":[{"trackId":1,"trackName":"Song","artistName":"Band","collectionName":"LP","artworkUrl60":"http://a/60.jpg","trackViewUrl":"http://page"}]}""");
        Assert.Equal("Song", hits.Single().Title);
        Assert.Equal("http://page", hits[0].PageUrl);

        Assert.Equal("Band", Deezer.PrimaryArtist("Band feat. Other"));
        Assert.Equal("http://p", Deezer.ParseArtistPicture("""{"data":[{"name":"Other","picture_medium":"x"},{"name":"BÄND","picture_medium":"http://p"}]}""", "Bänd"));
        Assert.Equal("http://c", Deezer.ParseTrackCover("""{"data":[{"album":{"cover_big":"http://c"}}]}"""));
        Assert.Null(Deezer.ParseTrackCover("""{"data":[]}"""));
        Assert.Equal("spotify:search:a%20b", MusicApp.All[0].SearchUrl("a b"));
    }

    [Fact]
    public void CoverIsRetriedAndNotRestartedByPolls()
    {
        var gate = new ArtGate();
        Assert.True(gate.Begin("a", _now));
        // Опросы во время загрузки её не запускают заново.
        for (var i = 1; i <= 20; i++) Assert.False(gate.Begin("a", _now.AddSeconds(i * 0.2)));
        gate.Finish("a", false, _now);
        Assert.False(gate.Begin("a", _now.AddSeconds(1.9)));
        Assert.True(gate.Begin("a", _now.AddSeconds(2.1)));
        // Новая песня ищется сразу, опоздавший итог прежней её не касается.
        Assert.True(gate.Begin("b", _now.AddSeconds(2.2)));
        gate.Finish("a", true, _now.AddSeconds(3));
        gate.Finish("b", true, _now.AddSeconds(3));
        Assert.False(gate.Begin("b", _now.AddSeconds(9000)));
        Assert.Equal("b", gate.Key);
    }

    [Fact]
    public void ITunesCoverOnlyForTheSameSong()
    {
        var hits = ITunesSearch.Parse("""{"results":[{"trackName":"Runaway","artistName":"Другой","artworkUrl60":"https://i/x/60x60bb.jpg"},{"trackName":"Runaway (feat. Pusha T)","artistName":"Kanye West","artworkUrl60":"https://i/y/60x60bb.jpg"}]}""");
        Assert.Equal("https://i/y/600x600bb.jpg", ITunesSearch.Cover(hits, "Runaway", "Kanye West"));
        Assert.Null(ITunesSearch.Cover(hits, "Stronger", "Kanye West"));
    }

    [Fact]
    public void NotesLikeMac()
    {
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "Старая заметка\nтекст");
        var store = new NotesStore(_dir, () => _now);
        Assert.Equal("Старая заметка", store.Notes.Single().Title);
        _now = _now.AddMinutes(1);
        var second = store.Add("");
        Assert.Equal("Пустая заметка", second.Title);
        Assert.Equal(second.Id, store.Ordered[0].Id);
        store.TogglePin(store.Notes[0].Id);
        Assert.Equal("Старая заметка", store.Ordered[0].Title);
        store.Update(second.Id, "  Список покупок  \nмолоко");
        Assert.Equal("Список покупок", new NotesStore(_dir).Find(second.Id)!.Title);
        store.Delete(second.Id);
        Assert.Single(new NotesStore(_dir).Notes);
    }

    [Fact]
    public void TeleprompterScrollsAndStopsAtEnd()
    {
        var t = new TeleprompterStore(Defaults.InMemory());
        t.Start();
        Assert.False(t.IsRunning); // без текста не запускается
        t.SetText("Текст");
        t.SetSpeed(50);
        t.ContentHeight = 100;
        t.Start();
        t.Advance(1);
        Assert.Equal(50, t.Offset);
        t.Advance(5);
        Assert.Equal(100, t.Offset);
        Assert.False(t.IsRunning);
        t.Rewind();
        Assert.Equal(0, t.Offset);
        t.SetSpeed(1000);
        Assert.Equal(150, t.Speed);
    }
}
