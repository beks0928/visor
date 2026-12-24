using System.Net;
using System.Text.Json.Nodes;
using Visor.Core;

namespace Visor.Core.Tests;

public sealed class StoresTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "visor-stores-" + Guid.NewGuid().ToString("N"));

    public StoresTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    // Планы

    [Fact]
    public void PlansOrderAndPrune()
    {
        var now = new DateTime(2026, 12, 11, 10, 0, 0); // пятница
        var store = new PlansStore(_dir, () => now);
        store.Add("Сделать", PlanHorizon.Day);
        store.Add("Готово", PlanHorizon.Day);
        store.Add("  ", PlanHorizon.Day);
        store.Toggle(store.Tasks[1].Id);
        Assert.Equal(["Сделать", "Готово"], store.In(PlanHorizon.Day).Select(t => t.Title));
        now = now.AddDays(1);
        var again = new PlansStore(_dir, () => now);
        Assert.Equal(["Сделать"], again.Tasks.Select(t => t.Title));
    }

    [Theory]
    [InlineData("завтра 16:00 репетитор 1ч", "Репетитор", "2026-12-12 16:00", 60)]
    [InlineData("в пятницу в 15 робототехника 90 мин", "Робототехника", "2026-12-11 15:00", 90)]
    [InlineData("через 3 дня 18:30 созвон", "Созвон", "2026-12-14 18:30", 60)]
    [InlineData("в 9 зарядка", "Зарядка", "2026-12-12 09:00", 60)]
    [InlineData("в пятницу в 9 зарядка", "Зарядка", "2026-12-18 09:00", 60)]
    public void QuickParserEvents(string input, string title, string start, int minutes)
    {
        var now = new DateTime(2026, 12, 11, 10, 0, 0);
        var e = QuickParser.Parse(input, now)!;
        Assert.Equal(title, e.Title);
        Assert.Equal(start, e.Start!.Value.ToString("yyyy-MM-dd HH:mm"));
        Assert.Equal(minutes, e.DurationMinutes);
    }

    [Fact]
    public void QuickParserTasks()
    {
        var now = new DateTime(2026, 12, 11, 10, 0, 0);
        var birthday = QuickParser.Parse("15 ноября день рождения", now)!;
        Assert.Equal(new DateTime(2027, 11, 15), birthday.Date);
        Assert.False(birthday.IsEvent);
        Assert.Equal(PlanHorizon.Month, birthday.Horizon(now));
        var homework = QuickParser.Parse("завтра сдать домашку", now)!;
        Assert.Equal("Сдать домашку", homework.Title);
        Assert.Equal(PlanHorizon.Week, homework.Horizon(now));
        Assert.Null(QuickParser.Parse("завтра", now));
        Assert.Equal(new DateTime(2026, 12, 25), QuickParser.Parse("25.12 ёлка", now)!.Date);
    }

    [Fact]
    public void IcsParsingAndRepeats()
    {
        const string ics = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:1
            DTSTART:20261211T120000Z
            DTEND:20261211T130000Z
            SUMMARY:Созвон\, важный
            LOCATION:https://meet.google.com/abc-defg-hij
            END:VEVENT
            BEGIN:VEVENT
            UID:2
            DTSTART;VALUE=DATE:20261212
            DTEND;VALUE=DATE:20261213
            SUMMARY:День рождения
            END:VEVENT
            BEGIN:VEVENT
            UID:3
            DTSTART:20261201T090000
            DURATION:PT45M
            RRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=6
            EXDATE:20261209T090000
            SUMMARY:Урок
            END:VEVENT
            BEGIN:VEVENT
            UID:4
            DTSTART:20261211T150000
            SUMMARY:Отменено
            STATUS:CANCELLED
            END:VEVENT
            END:VCALENDAR
            """;
        var events = Ics.Parse(ics, "Школа", new DateTime(2026, 12, 1), new DateTime(2027, 1, 1));
        var call = events.Single(e => e.Id.StartsWith("1@"));
        Assert.Equal("Созвон, важный", call.Title);
        Assert.Equal("https://meet.google.com/abc-defg-hij", call.Url);
        Assert.True(events.Single(e => e.Id.StartsWith("2@")).AllDay);
        var lessons = events.Where(e => e.Title == "Урок").Select(e => e.Start.ToString("MM-dd")).ToList();
        Assert.Equal(["12-02", "12-07", "12-14", "12-16", "12-21"], lessons);
        Assert.DoesNotContain(events, e => e.Title == "Отменено");
        Assert.Equal(TimeSpan.FromMinutes(45), events.First(e => e.Title == "Урок").End - events.First(e => e.Title == "Урок").Start);
    }

    [Fact]
    public void OldDailyRepeatReachesToday()
    {
        const string ics = "BEGIN:VEVENT\nUID:d\nDTSTART:20050101T080000\nDTEND:20050101T083000\nRRULE:FREQ=DAILY\nSUMMARY:Зарядка\nEND:VEVENT";
        var events = Ics.Parse(ics, "c", new DateTime(2026, 12, 11), new DateTime(2026, 12, 14));
        Assert.Equal(["12-11", "12-12", "12-13"], events.Select(e => e.Start.ToString("MM-dd")));
        var weekly = Ics.Parse("BEGIN:VEVENT\nUID:w\nDTSTART:20000103T100000\nRRULE:FREQ=WEEKLY;BYDAY=FR\nSUMMARY:Ф\nEND:VEVENT", "c", new DateTime(2026, 12, 7), new DateTime(2026, 12, 14));
        Assert.Equal(["12-11"], weekly.Select(e => e.Start.ToString("MM-dd")));
    }

    [Fact]
    public void CalendarStoreSubscriptionsAndOwnEvents()
    {
        var now = new DateTime(2026, 12, 11, 11, 50, 0);
        var store = new CalendarStore(new Defaults(Path.Combine(_dir, "settings.json")), _dir, clock: () => now);
        Assert.True(store.Subscribe("webcal://calendar.google.com/calendar/ical/x/basic.ics", "Google"));
        Assert.False(store.Subscribe("webcal://calendar.google.com/calendar/ical/x/basic.ics"));
        Assert.False(store.Subscribe("не ссылка"));
        var sub = store.Subscriptions.Single();
        Assert.StartsWith("https://", sub.Url);
        store.SetCached(sub.Id, $"BEGIN:VEVENT\nUID:m\nDTSTART:{now.AddMinutes(10):yyyyMMdd'T'HHmmss}\nSUMMARY:Встреча\nEND:VEVENT");
        Assert.Equal("Встреча", store.ImminentEvent(now)!.Title);
        store.SetVisible(sub.Id, false);
        Assert.Null(store.ImminentEvent(now));
        var own = store.Create(QuickParser.Parse("завтра 16:00 репетитор 1ч", now)!);
        Assert.True(File.Exists(Path.Combine(_dir, "Visor.ics")));
        var again = new CalendarStore(new Defaults(Path.Combine(_dir, "settings.json")), _dir, clock: () => now);
        Assert.Equal(own.Title, again.Events(now, now.AddDays(2)).Single().Title);
        Assert.False(again.Subscriptions.Single().Visible);
    }

    // Буфер

    private sealed class FakeBoard : IClipboard
    {
        public uint ChangeCount { get; private set; }
        public string? Value { get; private set; }
        public bool IsSecret { get; set; }
        public string? ReadText() => Value;
        public void WriteText(string text) { Value = text; ChangeCount++; }
        public void Copy(string text) => WriteText(text);
    }

    [Fact]
    public void ClipboardHistory()
    {
        var board = new FakeBoard();
        var store = new ClipboardStore(board, _dir, Defaults.InMemory());
        board.Copy("  привет  ");
        store.Poll();
        board.Copy("https://github.com/beks0928/visor");
        store.Poll();
        board.Copy("#5B8CFF");
        store.Poll();
        board.IsSecret = true;
        board.Copy("пароль");
        store.Poll();
        Assert.Equal(["#5B8CFF", "https://github.com/beks0928/visor", "привет"], store.Items.Select(i => i.Text));
        Assert.Equal(ClipKind.Color, store.Items[0].Kind);
        Assert.Equal(ClipKind.Link, store.Items[1].Kind);

        store.SetColorFormat(ColorFormat.Rgb);
        store.Copy(store.Items[0]);
        Assert.Equal("rgb(91, 140, 255)", board.Value);
        var before = store.Items.Count;
        store.Poll(); // своя запись не попадает в историю
        Assert.Equal(before, store.Items.Count);

        store.TogglePin(store.Items[2].Id);
        for (var i = 0; i < 50; i++) store.Record("строка " + i);
        Assert.Equal(ClipboardStore.Limit + 1, store.Items.Count);
        Assert.Contains(store.Items, i => i.Text == "привет");
        var again = new ClipboardStore(new FakeBoard(), _dir, Defaults.InMemory());
        Assert.Equal(["привет"], again.Items.Select(i => i.Text));
    }

    [Fact]
    public void Snippets()
    {
        var store = new ClipboardStore(new FakeBoard(), _dir, Defaults.InMemory());
        Assert.True(store.AddSnippet("", "Очень длинный текст сниппета"));
        Assert.False(store.AddSnippet("x", "Очень длинный текст сниппета"));
        store.AddSnippet("Почта", "me@example.com");
        store.ToggleSnippetPin(store.Snippets[1].Id);
        Assert.Equal("Почта", store.OrderedSnippets[0].Title);
        Assert.Equal("Очень длинный текст ", store.Snippets[0].Title);
        Assert.Equal(2, new ClipboardStore(new FakeBoard(), _dir, Defaults.InMemory()).Snippets.Count);
    }

    [Theory]
    [InlineData("#5B8CFF", ColorFormat.Wpf, "Color.FromRgb(91, 140, 255)")]
    [InlineData("rgb(1, 2, 3)", ColorFormat.Hex, "#010203")]
    public void ColorFormats(string input, ColorFormat format, string expected) =>
        Assert.Equal(expected, ClipColor.Format(ClipColor.Parse(input)!.Value, format));

    // Полка

    [Fact]
    public void ShelfCopiesAndRemoves()
    {
        var source = Path.Combine(_dir, "note.txt");
        File.WriteAllText(source, "x");
        var shelf = new ShelfStore(Path.Combine(_dir, "Shelf"));
        Assert.Equal(1, shelf.Add([source, Path.Combine(_dir, "нет.txt")]));
        Assert.True(File.Exists(source)); // оригинал не тронут
        var item = shelf.Items.Single();
        Assert.True(File.Exists(shelf.PathOf(item)));
        Assert.Equal([shelf.PathOf(item)], shelf.DragPaths(item.Id));
        var shot = Path.Combine(_dir, "Снимок экрана 2026-12-11.png");
        File.WriteAllText(shot, "png");
        shelf.Add([shot], screenshot: true);
        Assert.False(File.Exists(shot)); // снимок переехал
        Assert.True(ShelfStore.IsScreenshotName("Screenshot 2026.png"));
        shelf.Select(shelf.Items[0].Id, false);
        shelf.Select(shelf.Items[1].Id, true);
        shelf.RemoveSelected();
        Assert.Empty(shelf.Items);
        Assert.Empty(new ShelfStore(Path.Combine(_dir, "Shelf")).Items);
    }

    // Чат

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Last = request;
            LastBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(token);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    [Fact]
    public async Task ChatSendsAndKeepsHistory()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, """{"content":[{"type":"text","text":"Привет!"}]}""");
        var secrets = new MemorySecrets();
        var store = new ChatStore(_dir, Defaults.InMemory(), secrets, new HttpClient(handler));
        Assert.Equal(ChatProvider.Claude, store.Provider);
        await store.Send("привет");
        Assert.Empty(store.Messages); // без ключа ничего не уходит
        store.SaveKey("  sk-test  ", ChatProvider.Claude);
        Assert.Equal("sk-test", secrets.Get("chat-claude"));
        await store.Send("привет");
        Assert.Equal(["привет", "Привет!"], store.Messages.Select(m => m.Text));
        Assert.Equal("https://api.anthropic.com/v1/messages", handler.Last!.RequestUri!.ToString());
        Assert.Equal("sk-test", handler.Last.Headers.GetValues("x-api-key").Single());
        Assert.Equal("claude-sonnet-5-5", JsonNode.Parse(handler.LastBody!)!["model"]!.GetValue<string>());
        var again = new ChatStore(_dir, Defaults.InMemory(), secrets, new HttpClient(handler));
        Assert.Equal(2, again.Messages.Count);
    }

    [Fact]
    public async Task ChatErrors()
    {
        var secrets = new MemorySecrets();
        secrets.Set("chat-claude", "bad");
        var store = new ChatStore(null, Defaults.InMemory(), secrets, new HttpClient(new FakeHandler(HttpStatusCode.Unauthorized, "{}")));
        await store.Send("x");
        Assert.Equal("Claude не принял ключ. Вставьте новый.", store.Error);
        var api = new ChatStore(null, Defaults.InMemory(), secrets, new HttpClient(new FakeHandler(HttpStatusCode.BadRequest, """{"error":{"message":"model not found"}}""")));
        await api.Send("x");
        Assert.Equal("Claude: model not found", api.Error);
    }

    [Fact]
    public void ChatFormats()
    {
        var messages = new List<ChatMessage> { ChatMessage.User("q") };
        var openai = ChatApi.Request(ChatProvider.DeepSeek, "k", messages);
        Assert.Equal("https://api.deepseek.com/chat/completions", openai.RequestUri!.ToString());
        Assert.Equal("Bearer k", openai.Headers.Authorization!.ToString());
        var gemini = ChatApi.Request(ChatProvider.Gemini, "k", messages, "gemini-x");
        Assert.Contains("models/gemini-x:generateContent", gemini.RequestUri!.ToString());
        Assert.Equal("ок", ChatApi.Parse(ChatProvider.OpenAI, """{"choices":[{"message":{"content":"ок"}}]}"""));
        Assert.Equal("да", ChatApi.Parse(ChatProvider.Gemini, """{"candidates":[{"content":{"parts":[{"text":"да"}]}}]}"""));
        Assert.Null(ChatApi.Parse(ChatProvider.Claude, "{}"));
    }

    [Fact]
    public void PinRulesKeepThreeAndNeverEmpty()
    {
        var pins = PinRules.Normalize(["gemini", "nope", "gemini", "kimi", "groq", "qwen"], ChatProviders.All, p => p.Key(), ChatProviders.DefaultPinned);
        Assert.Equal([ChatProvider.Gemini, ChatProvider.Kimi, ChatProvider.Groq], pins);
        Assert.Equal(pins, PinRules.Toggled(pins, ChatProvider.Qwen, true));
        Assert.Equal([ChatProvider.Gemini], PinRules.Toggled([ChatProvider.Gemini], ChatProvider.Gemini, false));
    }

    // Dev и тексты песен

    [Fact]
    public void NetstatPorts()
    {
        const string text = """
              Proto  Local Address          Foreign Address        State           PID
              TCP    0.0.0.0:135            0.0.0.0:0              LISTENING       1012
              TCP    0.0.0.0:3000           0.0.0.0:0              LISTENING       8812
              TCP    [::]:3000              [::]:0                 LISTENING       8812
              TCP    127.0.0.1:5173         0.0.0.0:0              LISTENING       9001
              TCP    127.0.0.1:5173         127.0.0.1:50000        ESTABLISHED     9001
            """;
        var ports = DevApi.ParsePorts(text, pid => pid == 8812 ? "node" : "vite");
        Assert.Equal([3000, 5173], ports.Select(p => p.Port));
        Assert.Equal("node", ports[0].Process);
    }

    [Fact]
    public void GitHubAndVercel()
    {
        Assert.Equal("owner/repo", DevApi.ParsePulls("""{"items":[{"number":7,"title":"Fix","repository_url":"https://api.github.com/repos/owner/repo","html_url":"u"}]}""")[0].Repo);
        Assert.Equal(CIState.Failure, DevApi.ParseChecks("""{"check_runs":[{"status":"completed","conclusion":"success"},{"status":"completed","conclusion":"failure"}]}"""));
        Assert.Equal(CIState.Pending, DevApi.ParseChecks("""{"check_runs":[{"status":"in_progress"}]}"""));
        Assert.Equal(CIState.Success, DevApi.ParseChecks("""{"check_runs":[{"status":"completed","conclusion":"success"}]}"""));
        var d = DevApi.ParseDeployments("""{"deployments":[{"uid":"d1","name":"site","url":"site.vercel.app","state":"READY","created":1800000000000}]}""").Single();
        Assert.Equal(DeployState.Ready, d.State);
        Assert.Equal("https://site.vercel.app", d.Url);
    }

    [Fact]
    public void LyricsTiming()
    {
        var lines = Lyrics.Parse("[00:01.00] Первая\n[00:05.50][01:00.00] Припев\nбез метки");
        Assert.Equal(3, lines.Count);
        Assert.Null(Lyrics.ActiveIndex(lines, 0.5));
        Assert.Equal(0, Lyrics.ActiveIndex(lines, 3));
        Assert.Equal(1, Lyrics.ActiveIndex(lines, 10));
        Assert.Equal(2, Lyrics.ActiveIndex(lines, 61));
        // В Bluetooth-наушниках строка ждёт звук, сдвиг песни сдвигает её позже.
        Assert.Equal(0, Lyrics.ActiveIndex(lines, LyricsSync.Heard(5.6, bluetooth: true, offset: 0)));
        Assert.Equal(1, Lyrics.ActiveIndex(lines, LyricsSync.Heard(5.7, bluetooth: true, offset: 0)));
        Assert.Equal(0, Lyrics.ActiveIndex(lines, LyricsSync.Heard(6, bluetooth: false, offset: 0.75)));
        var sync = new LyricsSync(Defaults.InMemory());
        sync.Nudge("Popular|The Weeknd", LyricsSync.Step);
        sync.Nudge("Popular|The Weeknd", LyricsSync.Step);
        Assert.Equal(0.5, sync.Offset("Popular|The Weeknd"));
        Assert.Equal(0, sync.Offset("Other|X"));
        sync.Reset("Popular|The Weeknd");
        Assert.Equal(0, sync.Offset("Popular|The Weeknd"));
        Assert.Equal(5, LyricsSync.Nudged(4.9, 0.25));
        Assert.Equal(-5, LyricsSync.Nudged(-5, -0.25));
        // Строка не загорается раньше времени: за 0,2 с до метки ещё прежняя.
        Assert.Equal(0, Lyrics.ActiveIndex(lines, 5.3));
        Assert.Equal(1, Lyrics.ActiveIndex(lines, 5.46));
        Assert.Equal("песня", Lyrics.Fold("Песня (Remastered 2020) feat. Кто-то"));
        var exact = JsonNode.Parse("""{"trackName":"A","artistName":"B","plainLyrics":"раз\nдва"}""")!.AsObject();
        Assert.Equal(2, Lyrics.Choose(exact, [], null, "A", "B")!.Count);
        var c1 = JsonNode.Parse("""{"trackName":"Song","artistName":"Band","duration":200,"syncedLyrics":"[00:01.00] a"}""")!.AsObject();
        var c2 = JsonNode.Parse("""{"trackName":"Other","artistName":"Band","duration":200,"syncedLyrics":"[00:01.00] b"}""")!.AsObject();
        Assert.Equal("a", Lyrics.Choose(null, [c2, c1], 201, "Song", "Band")!.Single().Text);
    }

    /// <summary>Та же песня в каталоге: две строки слиты в одну, слово по слогам, лишнее слово и сдвиг на секунду. Текст придуман.</summary>
    private const string WordsFile = """
        version: '1.0'
        metadata:
          title: Электричка
        lines:
        - text: 'Фонари плывут как рыбы, о, дыши со мной'
          start_ms: 11000
          end_ms: 16900
          words:
          - text: 'Фона'
            start_ms: 11000
          - text: 'ри '
            start_ms: 11300
          - text: 'плывут '
            start_ms: 11700
          - text: "как "
            start_ms: 12500
          - text: 'рыбы, '
            start_ms: 13000
          - text: 'о, '
            start_ms: 14000
          - text: 'дыши '
            start_ms: 15000
          - text: 'со '
            start_ms: 15800
          - text: мной
            start_ms: 16200
        - text: 'it''s'
          start_ms: 45000
          words:
          - text: 'it''s'
            start_ms: 45000
        plain: |-
          - text: 'мимо'
        """;

    private static void Near(double[] wanted, double[]? values)
    {
        Assert.NotNull(values);
        Assert.Equal(wanted.Length, values.Length);
        for (var i = 0; i < wanted.Length; i++) Assert.Equal(wanted[i], values[i], 3);
    }

    [Fact]
    public void KaraokePiecesAndEstimate()
    {
        static string[] Words(string text) => Karaoke.Pieces(text).Select(p => p.Text).ToArray();
        Assert.Equal(["Фонари", "плывут,", "как", "рыбы"], Words("  Фонари плывут,  как рыбы "));
        Assert.Empty(Words(""));
        Assert.Equal(["夜", "の", "電", "車、", "go"], Words("夜の電車、go"));
        Assert.Equal([false, true, false], Karaoke.Pieces("夜の go").Select(p => p.Glued));
        var lines = Lyrics.Parse("[00:10.00]Фонари плывут, как рыбы\n[00:14.00]Дыши со мной\n[00:40.00]\n[00:44.00]Дыши");
        var first = Karaoke.Times(lines, 0);
        Assert.Equal(4, first.Length);
        Assert.Equal(10, first[0]);
        Assert.Equal(first.Order(), first);
        Assert.True(first[3] < 13);
        // Перед долгим проигрышем слова не растягиваются на весь промежуток.
        Assert.True(Karaoke.Times(lines, 1)[2] < 16);
        Assert.Empty(Karaoke.Times(lines, 2));
        Assert.Empty(Karaoke.Times(lines, -1));
        Assert.Equal([44d], Karaoke.Times(lines, 3));
        Assert.Equal(0, Karaoke.Sung(first, 9.9));
        Assert.Equal(1, Karaoke.Sung(first, 9.96));
        Assert.Equal(4, Karaoke.Sung(first, 14));
    }

    [Fact]
    public void KaraokeWordsFromCatalog()
    {
        var parsed = Karaoke.Parse(WordsFile);
        Assert.Equal(9, parsed.Count);
        Assert.Equal("фонари", parsed[0].Key);
        Assert.Equal(11.7, parsed[1].Time);
        Assert.Equal("its", parsed[^1].Key);
        Assert.Equal(9, Karaoke.Parse(WordsFile.Replace("\r", "").Replace("\n", "\n  ").Replace("\n  lines:", "\nlines:")).Count);
        Assert.Empty(Karaoke.Parse("plain: |-\n  текст"));
        Assert.Empty(Karaoke.Parse("lines: []"));

        var lines = Lyrics.Parse("[00:10.00]Фонари плывут, как рыбы\n[00:14.00]Дыши со мной\n[00:40.00]\n[00:44.00]Дыши");
        var timed = Karaoke.Attach(WordsFile, lines)!.Lines;
        Near([10, 10.7, 11.5, 12], timed[0].Words);
        Near([14, 14.8, 15.2], timed[1].Words);
        Assert.Null(timed[2].Words);
        Assert.Equal(lines.Select(l => l.Time), timed.Select(l => l.Time));
        // Слово, которого в записи нет, встаёт между соседями.
        var filled = Karaoke.Attach(WordsFile, Lyrics.Parse("[00:10.00]Фонари вдруг плывут, как рыбы\n[00:14.00]Дыши со мной"))!.Lines[0].Words!;
        Assert.Equal(5, filled.Length);
        Assert.InRange(filled[1], 10.01, 10.69);
        Assert.Equal(10.7, filled[2], 3);
        // Чужая разметка не берётся: другие слова или другое место песни.
        Assert.Null(Karaoke.Attach(WordsFile, Lyrics.Parse("[00:10.00]Совсем другие слова\n[00:14.00]и песня другая")));
        Assert.Null(Karaoke.Attach(WordsFile, Lyrics.Parse("[01:10.00]Фонари плывут, как рыбы\n[01:14.00]Дыши со мной")));
        Assert.Null(Karaoke.AttachBest([], lines));

        var own = new JsonObject
        {
            ["trackName"] = "Электричка", ["artistName"] = "Образец", ["duration"] = 200.0, ["hasWordSync"] = true, ["lyricsfile"] = WordsFile,
            ["syncedLyrics"] = "[00:10.00]Фонари плывут, как рыбы\n[00:14.00]Дыши со мной",
        };
        Near([10, 10.7, 11.5, 12], Lyrics.Pick(own)![0].Words);
        Assert.NotNull(Lyrics.WithWords([own], lines, 201, "Электричка", "Образец"));
        Assert.Null(Lyrics.WithWords([own], lines, 260, "Электричка", "Образец"));
        Assert.Null(Lyrics.WithWords([own], lines, 201, "Другая", "Образец"));
    }

    [Fact]
    public void KaraokeLayoutAndClock()
    {
        // Ширина буквы 10 при размере 46.
        static Karaoke.Placed Lay(string text, double width) => Karaoke.Layout(text, width, (t, size) => t.Length * size / 4.6);
        var two = Lay("один два три", 90);
        Assert.Equal((2, 46d), (two.Rows, two.Size));
        Near([0, 50, 0], two.Places.Select(p => p.X).ToArray());
        Assert.Equal([0, 0, 1], two.Places.Select(p => p.Row));
        Assert.InRange(Lay("один два три четыре пять", 90).Size, 27, 45);
        Assert.InRange(Lay("длинноеслово", 90).Size, 27, 45);
        Assert.Equal(2, Lay("夜の電車", 25).Rows);
        Near([30, 0], Lay("שלום לך", 200).Places.Select(p => p.X).ToArray());
        // Слово не мигает, а перемотка видна сразу.
        var clock = new Karaoke.Clock();
        Assert.Equal(10, clock.Steady(10, "a"));
        Assert.Equal(10, clock.Steady(9.9, "a"));
        Assert.Equal(10.1, clock.Steady(10.1, "a"));
        Assert.Equal(9.8, clock.Steady(9.8, "a"));
        Assert.Equal(9.7, clock.Steady(9.7, "b"));
    }

    // Время, звук, остров

    [Fact]
    public void StopwatchAndClocks()
    {
        var now = DateTimeOffset.UnixEpoch;
        var sw = new Stopwatch(() => now);
        sw.Toggle();
        now = now.AddSeconds(83.45);
        sw.Lap();
        sw.Toggle();
        now = now.AddHours(1);
        Assert.Equal("01:23.4", Stopwatch.Format(sw.Elapsed(now)));
        Assert.Single(sw.Laps);
        sw.Reset();
        Assert.Equal(0, sw.Elapsed(now));

        var clocks = new WorldClocks(Defaults.InMemory());
        Assert.Contains("Asia/Tokyo", clocks.Zones);
        clocks.Add("Europe/Paris");
        clocks.Add("Nowhere/City");
        Assert.Contains("Europe/Paris", clocks.Zones);
        Assert.DoesNotContain("Nowhere/City", clocks.Zones);
        Assert.Equal("Нью-Йорк", WorldClocks.Name("America/New_York"));
        Assert.Equal("Buenos Aires", WorldClocks.Name("America/Buenos_Aires"));
        Assert.Equal(24, WorldClocks.HoursThere("Asia/Tokyo", DateTime.Today).Length);
    }

    [Fact]
    public void QuietHoursAcrossMidnight()
    {
        Assert.True(SoundSettings.IsQuiet(23 * 60, 22 * 60, 7 * 60));
        Assert.True(SoundSettings.IsQuiet(6 * 60, 22 * 60, 7 * 60));
        Assert.False(SoundSettings.IsQuiet(12 * 60, 22 * 60, 7 * 60));
        var s = new SoundSettings(Defaults.InMemory());
        s.SetQuietHours(true);
        s.SetQuietStart(9 * 60);
        s.SetQuietEnd(10 * 60);
        Assert.False(s.ShouldPlay(new DateTime(2026, 1, 1, 9, 30, 0), preview: false));
        Assert.True(s.ShouldPlay(new DateTime(2026, 1, 1, 9, 30, 0), preview: true));
        s.SetMuted(true);
        Assert.False(s.ShouldPlay(new DateTime(2026, 1, 1, 12, 0, 0), preview: true));
    }

    [Fact]
    public void EventSoundsAreValidWav()
    {
        foreach (var e in SoundEventInfo.All)
        {
            var wav = Synth.Wav(e);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
            Assert.True(wav.Length > 10_000);
        }
        var half = Synth.Scaled(Synth.Wav(SoundEvent.Finish), 0.5);
        Assert.Equal(Synth.Wav(SoundEvent.Finish).Length, half.Length);
    }

    [Fact]
    public void PrefsTabsAndCapsules()
    {
        var d = new Defaults(Path.Combine(_dir, "settings.json"));
        var prefs = new IslandPrefs(d);
        Assert.Equal(IslandLook.Both, prefs.Look);
        Assert.Equal(IslandTabs.All.Length, prefs.VisibleTabs.Count);
        prefs.SetTab(IslandTab.Agents, false); // «Агенты» не выключаются
        prefs.Select(IslandTab.Chat);
        prefs.SetTab(IslandTab.Chat, false);
        Assert.Equal(IslandTab.Agents, prefs.Tab);
        prefs.MoveTab(IslandTab.Media, -100);
        prefs.SetLook(IslandLook.Eye);
        prefs.SetCapsuleHidden("clock", true);
        prefs.SetRotation(5);

        var again = new IslandPrefs(new Defaults(Path.Combine(_dir, "settings.json")));
        Assert.Equal(IslandTab.Media, again.TabOrder[0]);
        Assert.DoesNotContain(IslandTab.Chat, again.VisibleTabs);
        Assert.Equal(IslandLook.Eye, again.Look);
        Assert.Contains("clock", again.HiddenCapsules);
        Assert.Equal(5, again.RotationSeconds);
        again.ResetTabOrder();
        Assert.Equal(IslandTab.Agents, again.TabOrder[0]);
    }

    [Fact]
    public void PillRotation()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var timer = new TimeStore(null, () => now);
        timer.Start(600, "Фокус");
        var meeting = new CalendarEvent("m", "Созвон", new DateTime(2026, 12, 11, 15, 10, 0), new DateTime(2026, 12, 11, 16, 0, 0), false, "c", null, null);
        var inputs = new PillInputs(now, new DateTime(2026, 12, 11, 15, 7, 0), timer, Meeting: meeting, Music: "Song", MusicPlaying: true, TasksLeft: 3, LowBattery: 12);
        var items = Pills.Items(inputs, new HashSet<string>());
        Assert.Equal([PillKind.Clock, PillKind.Timer, PillKind.Meeting, PillKind.Music, PillKind.Tasks, PillKind.Battery], items.Select(i => i.Kind));
        Assert.Equal("Созвон · через 3 мин", items[2].Text);
        Assert.Equal("3 дела", items[4].Text);
        Assert.Equal(PillKind.Meeting, Pills.Current(items, 8, false)!.Kind);
        Assert.Equal(PillKind.Alarm, Pills.Current(items, 0, true)!.Kind);
        var hidden = Pills.Items(inputs, new HashSet<string> { "clock", "music" });
        Assert.DoesNotContain(hidden, i => i.Kind is PillKind.Clock or PillKind.Music);
        Assert.Empty(Pills.Items(inputs, CapsuleKinds.Menu.Select(m => m.Kind).ToHashSet()));
    }

    // Awake и крышка

    [Fact]
    public void AwakeTurnsOffAfterLidClosedAndOpened()
    {
        var lid = new LidCycle();
        Assert.False(lid.Lid(false, false));
        lid.Awake(true);
        Assert.False(lid.Lid(false, true));
        Assert.False(lid.Lid(true, true));
        Assert.True(lid.Lid(false, true));
        // Второе открытие уже ничего не выключает: режим выключен, цикл начинается заново.
        Assert.False(lid.Lid(false, true));

        // Включили при закрытой крышке: откроете — выключится.
        var closed = new LidCycle();
        closed.Lid(true, false);
        closed.Awake(true);
        Assert.True(closed.Lid(false, true));

        // Awake выключили, пока крышка закрыта: открытие ни на что не влияет.
        var off = new LidCycle();
        off.Awake(true);
        off.Lid(true, true);
        off.Awake(false);
        Assert.False(off.Lid(false, false));
    }
}
