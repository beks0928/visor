using Visor.Core;

namespace Visor.Core.Tests;

/// <summary>Место плашки, оформление, подсказки, перетаскивание вкладок, клавиши, график курса.</summary>
public sealed class IslandUxTests
{
    private static readonly ScreenRect Main = new(0, 0, 1920, 1040);
    private static readonly ScreenRect Second = new(1920, 0, 1280, 984);

    // Перетаскивание плашки к краям

    [Theory]
    [InlineData(960, 5, DockEdge.Top, DockAlign.Center)]
    [InlineData(100, 3, DockEdge.Top, DockAlign.Start)]
    [InlineData(1800, 2, DockEdge.Top, DockAlign.End)]
    [InlineData(960, 1035, DockEdge.Bottom, DockAlign.Center)]
    [InlineData(300, 1030, DockEdge.Bottom, DockAlign.Start)]
    [InlineData(4, 500, DockEdge.Left, DockAlign.Center)]
    [InlineData(1915, 900, DockEdge.Right, DockAlign.End)]
    [InlineData(1916, 100, DockEdge.Right, DockAlign.Start)]
    public void PillSnapsToNearestEdge(double x, double y, DockEdge edge, DockAlign align) =>
        Assert.Equal(new IslandDock(edge, align), Placement.Snap(Main, x, y));

    [Fact]
    public void PillKeepsItsPlaceOnEveryMonitor()
    {
        ScreenRect[] screens = [Main, Second];
        Assert.Equal(0, Placement.ScreenAt(screens, 500, 500));
        Assert.Equal(1, Placement.ScreenAt(screens, 2500, 10));
        Assert.Equal(1, Placement.ScreenAt(screens, 5000, 10));
        Assert.Equal(0, Placement.ScreenAt(screens, -50, -50));

        Assert.Equal((900, 0), Placement.Position(new(DockEdge.Top, DockAlign.Center), Main, 120, 32));
        Assert.Equal((24, 0), Placement.Position(new(DockEdge.Top, DockAlign.Start), Main, 120, 32));
        Assert.Equal((1776, 0), Placement.Position(new(DockEdge.Top, DockAlign.End), Main, 120, 32));
        Assert.Equal((900, 1008), Placement.Position(new(DockEdge.Bottom, DockAlign.Center), Main, 120, 32));
        Assert.Equal((0, 504), Placement.Position(new(DockEdge.Left, DockAlign.Center), Main, 120, 32));
        Assert.Equal((1800, 984), Placement.Position(new(DockEdge.Right, DockAlign.End), Main, 120, 32));
        Assert.Equal((2500, 0), Placement.Position(IslandDock.Default, Second, 120, 32));

        Assert.Equal(1, Placement.ScreenByName([@"\\.\DISPLAY1", @"\\.\DISPLAY2"], @"\\.\display2"));
        Assert.Equal(0, Placement.ScreenByName([@"\\.\DISPLAY1"], @"\\.\DISPLAY2"));
    }

    [Fact]
    public void OpenIslandStaysInsideScreen()
    {
        Assert.Equal((530, 0), Placement.Position(IslandDock.Default, Main, 860, 370));
        Assert.Equal((24, 0), Placement.Position(new(DockEdge.Top, DockAlign.Start), Main, 860, 370));
        Assert.Equal((1036, 670), Placement.Position(new(DockEdge.Bottom, DockAlign.End), Main, 860, 370));
        Assert.Equal((1060, 24), Placement.Position(new(DockEdge.Right, DockAlign.Start), Main, 860, 370));
        Assert.Equal((0, 646), Placement.Position(new(DockEdge.Left, DockAlign.End), Main, 860, 370));
        // Экран уже острова: остров начинается от края экрана, а не уезжает за него.
        var small = new ScreenRect(100, 50, 800, 300);
        Assert.Equal((100, 50), Placement.Position(new(DockEdge.Bottom, DockAlign.End), small, 860, 370));

        foreach (var edge in Enum.GetValues<DockEdge>())
            foreach (var align in Enum.GetValues<DockAlign>())
            {
                var (x, y) = Placement.Position(new(edge, align), Second, 860, 370);
                Assert.True(x >= Second.X && x + 860 <= Second.Right && y >= Second.Y && y + 370 <= Second.Bottom, $"{edge} {align}");
            }
    }

    [Fact]
    public void DockIsStoredAndHasFlatSideAtScreenEdge()
    {
        Assert.Equal((0, 0, 12, 12), Placement.Corners(DockEdge.Top, 12));
        Assert.Equal((12, 12, 0, 0), Placement.Corners(DockEdge.Bottom, 12));
        Assert.Equal((0, 12, 12, 0), Placement.Corners(DockEdge.Left, 12));
        Assert.Equal((12, 0, 0, 12), Placement.Corners(DockEdge.Right, 12));
        var dock = new IslandDock(DockEdge.Bottom, DockAlign.End);
        Assert.Equal(dock, IslandDock.Parse(dock.Key));
        Assert.Equal(IslandDock.Default, IslandDock.Parse("куда-то"));
        Assert.Equal(IslandDock.Default, IslandDock.Parse(null));
        Assert.Equal("снизу справа", dock.Title);
    }

    // Оформление

    [Fact]
    public void AppearanceIsValidatedAndSaved()
    {
        var defaults = Defaults.InMemory();
        var look = new Appearance(defaults);
        Assert.Equal(("#FFFFFF", IslandBackground.Glass, 100, IslandSize.Normal, IslandDock.Default), (look.Accent, look.Background, look.Opacity, look.Size, look.Dock));
        Assert.True(look.DockIsDefault);

        var changes = 0;
        look.Changed += () => changes++;
        look.SetOpacity(10);
        Assert.Equal(40, look.Opacity);
        look.SetOpacity(150);
        Assert.Equal(100, look.Opacity);
        look.SetOpacity(72);
        Assert.True(look.SetAccent("70b0ff"));
        Assert.False(look.SetAccent("синий"));
        Assert.Equal("#70B0FF", look.Accent);
        Assert.True(look.AccentIsPreset);
        Assert.True(look.SetCustomBackground("#123"));
        Assert.False(look.SetCustomBackground("#12345"));
        look.SetSize(IslandSize.Large);
        look.SetDock(new IslandDock(DockEdge.Left, DockAlign.End), @"\\.\DISPLAY2");
        Assert.True(changes >= 6);

        var again = new Appearance(defaults);
        Assert.Equal(("#70B0FF", IslandBackground.Custom, "#112233", 72, IslandSize.Large), (again.Accent, again.Background, again.CustomBackground, again.Opacity, again.Size));
        Assert.Equal((new IslandDock(DockEdge.Left, DockAlign.End), @"\\.\DISPLAY2"), (again.Dock, again.DockScreen));
        Assert.Equal(1.14, again.Scale);
        again.ResetDock();
        Assert.True(new Appearance(defaults).DockIsDefault);
    }

    [Fact]
    public void ColorsAreParsedAndMixed()
    {
        Assert.Equal("#AABBCC", Appearance.NormalizeHex(" #abc "));
        Assert.Equal("#0A1B2C", Appearance.NormalizeHex("0a1b2c"));
        Assert.Null(Appearance.NormalizeHex("#GGGGGG"));
        Assert.Null(Appearance.NormalizeHex(""));
        Assert.True(Appearance.IsLight("#FFFFFF"));
        Assert.True(Appearance.IsLight("#FFB554"));
        Assert.False(Appearance.IsLight("#1B2233"));
        Assert.Equal("#FF212633", Appearance.WithAlpha("#212633", 100));
        Assert.Equal("#66000000", Appearance.WithAlpha("#000000", 40));
        Assert.Equal("#FA212633", Appearance.WithAlpha("#212633", 100, 0.98));
        Assert.Equal("#081119", Appearance.Darker("#112233", 0.5));

        var look = new Appearance(Defaults.InMemory());
        // Стекло нейтрально-тёмное, без синевы: как остров на Mac.
        Assert.Equal(("#000000", "#0B0B0B", "#1A1A1A"), look.PanelColors);
        var (r, g, b) = Appearance.Rgb(look.PanelColors.Base);
        Assert.True(r == g && g == b);
        Assert.Equal("#000000", look.BarColor);
        look.SetBackground(IslandBackground.Black);
        Assert.Equal("#0B0B0C", look.PanelColors.Base);
        look.SetCustomBackground("#204060");
        Assert.Equal("#204060", look.PanelColors.Base);
        Assert.NotEqual("#000000", look.BarColor);
    }

    [Fact]
    public void AutostartTurnsOnOnceAfterInstall()
    {
        var defaults = Defaults.InMemory();
        // Из архива или «Загрузок» не включается: там файл временный.
        Assert.False(FirstRun.ShouldEnableAutostart(defaults, enabled: false, installed: false));
        Assert.True(FirstRun.ShouldEnableAutostart(defaults, enabled: false, installed: true));
        Assert.False(FirstRun.ShouldEnableAutostart(defaults, enabled: true, installed: true));
        FirstRun.MarkAutostartAsked(defaults);
        // Выключили вручную — так и остаётся.
        Assert.False(FirstRun.ShouldEnableAutostart(defaults, enabled: false, installed: true));
    }

    [Fact]
    public void DownloadedVisorMovesToItsFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "visor-install-test");
        var install = InstallRules.Dir(Path.Combine(root, "Local"));
        var downloads = Path.Combine(root, "Downloads");
        var temp = Path.Combine(root, "Temp");
        string[] transient = [temp, downloads, ""];
        Assert.Equal(Path.Combine(root, "Local", "Programs", "Visor"), install);
        Assert.True(InstallRules.ShouldMove(Path.Combine(downloads, "Visor.exe"), install, transient));
        // Прямо из архива: Проводник распаковывает во временную папку.
        Assert.True(InstallRules.ShouldMove(Path.Combine(temp, "Temp1_Visor-Windows-x64.zip", "Visor.exe"), install, transient));
        Assert.False(InstallRules.ShouldMove(Path.Combine(install, "Visor.exe"), install, transient));
        // Переносная установка и сборка разработчика остаются на месте.
        Assert.False(InstallRules.ShouldMove(Path.Combine(root, "Apps", "Visor.exe"), install, transient));
        // Папка с похожим началом имени — не та же папка.
        Assert.False(InstallRules.IsInside(Path.Combine(root, "Downloads2", "Visor.exe"), downloads));

        var exe = Path.Combine(install, "Visor.exe");
        Assert.Equal($"\"{exe}\"", InstallRules.RunValue(exe));
        Assert.False(InstallRules.NeedsRepair(InstallRules.RunValue(exe), exe));
        Assert.False(InstallRules.NeedsRepair(null, exe));
        Assert.True(InstallRules.NeedsRepair($"\"{Path.Combine(downloads, "Visor.exe")}\"", exe));
    }

    // Подсказки

    [Fact]
    public void HintAppearsAfterPauseThenAtOnce()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        Assert.False(HintRules.ShowsAtOnce(visible: false, DateTimeOffset.MinValue, now));
        Assert.True(HintRules.ShowsAtOnce(visible: true, DateTimeOffset.MinValue, now));
        Assert.True(HintRules.ShowsAtOnce(false, now.AddSeconds(-0.5), now));
        Assert.False(HintRules.ShowsAtOnce(false, now.AddSeconds(-1), now));
        Assert.Equal(["1"], new Hint("Агенты", "Что делают агенты", ["1"]).KeyList);
        Assert.Empty(new Hint("Свернуть").KeyList);
    }

    [Fact]
    public void HintBubbleStaysInsideIsland()
    {
        // Под кнопкой по центру; у левого края прижат к полю 8.
        Assert.Equal((8, 50), HintRules.Position(100, 10, 34, 34, 240, 60, 860, 370));
        Assert.Equal((297, 50), HintRules.Position(400, 10, 34, 34, 240, 60, 860, 370));
        // У правого края не выходит за остров.
        Assert.Equal((612, 50), HintRules.Position(830, 10, 34, 34, 240, 60, 860, 370));
        // Внизу места нет: пузырёк над кнопкой.
        Assert.Equal((297, 254), HintRules.Position(400, 320, 34, 30, 240, 60, 860, 370));
    }

    // Перетаскивание вкладок

    private static Dictionary<string, (double Mid, double Length)> Frames => new()
    {
        ["A"] = (17, 34), ["B"] = (53, 34), ["C"] = (89, 34), ["D"] = (125, 34),
    };

    [Fact]
    public void DraggedTabMovesNeighboursAndLandsOnTarget()
    {
        string[] order = ["A", "B", "C", "D"];
        var drag = new ReorderDrag<string>();
        Assert.False(drag.Begin("X", order, Frames, 2));
        Assert.True(drag.Begin("A", order, Frames, 2));
        Assert.False(drag.Begin("B", order, Frames, 2));
        drag.Move(80);
        Assert.Equal(2, drag.Target);
        Assert.Equal((80, -36, -36, 0), (drag.Shift("A"), drag.Shift("B"), drag.Shift("C"), drag.Shift("D")));
        Assert.Equal(("A", "C"), drag.Finish());
        Assert.False(drag.Active);
        Assert.Equal(0, drag.Shift("B"));

        Assert.True(drag.Begin("D", order, Frames, 2));
        drag.Move(-100);
        Assert.Equal((36, 36, 36, -100), (drag.Shift("A"), drag.Shift("B"), drag.Shift("C"), drag.Shift("D")));
        Assert.Equal(("D", "A"), drag.Finish());

        // Чуть сдвинули и отпустили: порядок не меняется.
        Assert.True(drag.Begin("B", order, Frames, 2));
        drag.Move(6);
        Assert.Null(drag.Finish());
        Assert.Null(drag.Finish());
    }

    [Fact]
    public void TabOrderAndModulesAreSaved()
    {
        var defaults = Defaults.InMemory();
        var prefs = new IslandPrefs(defaults);
        Assert.True(prefs.TabOrderIsDefault);
        prefs.MoveTab(IslandTab.Agents, IslandTab.Time);
        Assert.Equal([IslandTab.Chat, IslandTab.Time, IslandTab.Agents, IslandTab.Plans], prefs.TabOrder.Take(4));
        prefs.MoveTab(IslandTab.Media, IslandTab.Chat);
        Assert.Equal(IslandTab.Media, prefs.TabOrder[0]);
        prefs.MoveTab(IslandTab.Media, IslandTab.Media);
        Assert.False(prefs.TabOrderIsDefault);

        // Модули «Dev» по умолчанию выключены, как на Mac.
        Assert.Empty(prefs.EnabledModules);
        Assert.Equal([DevSub.System], IslandModules.DevSubs(prefs.EnabledModules));
        prefs.SetModule(IslandModule.GitHub, true);
        prefs.SetModule(IslandModule.Ports, true);
        prefs.SetModule(IslandModule.Ports, false);

        var again = new IslandPrefs(defaults);
        Assert.Equal(IslandTab.Media, again.TabOrder[0]);
        Assert.Equal([DevSub.System, DevSub.GitHub], IslandModules.DevSubs(again.EnabledModules));
        Assert.Equal("Оформление", SettingsTab.Look.Title());
    }

    // Клавиши

    private static KeyContext On(IslandTab tab, IslandPageKind page = IslandPageKind.None) => new(page, tab, VisibleTabs: 5);

    private static IslandCommand Key(IslandKey key, KeyContext c, KeyMods mods = KeyMods.None, bool repeat = false) =>
        KeyRouter.Route(key, mods, repeat, c).Command;

    [Fact]
    public void EscapeStepsBackBeforeClosing()
    {
        Assert.Equal(IslandCommand.ClosePage, Key(IslandKey.Escape, On(IslandTab.Media, IslandPageKind.Settings)));
        Assert.Equal(IslandCommand.MediaBack, Key(IslandKey.Escape, On(IslandTab.Media) with { MediaLayerOpen = true }));
        Assert.Equal(IslandCommand.Close, Key(IslandKey.Escape, On(IslandTab.Media)));
        // Управление с клавиатуры выключено: работает только Esc.
        var off = On(IslandTab.Agents) with { KeyboardControl = false };
        Assert.Equal(IslandCommand.Close, Key(IslandKey.Escape, off));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Right, off));
        Assert.Equal(IslandCommand.None, Key(IslandKey.D1, off));
    }

    [Fact]
    public void GlobalKeysSwitchTabsAndPages()
    {
        var c = On(IslandTab.Clipboard);
        Assert.Equal(IslandCommand.TabPrev, Key(IslandKey.Left, c));
        Assert.Equal(IslandCommand.TabNext, Key(IslandKey.Right, c));
        Assert.Equal(new KeyResult(IslandCommand.SelectTab, 3), KeyRouter.Route(IslandKey.D3, KeyMods.None, false, c));
        Assert.Equal(IslandCommand.None, Key(IslandKey.D9, c));
        Assert.Equal(IslandCommand.ToggleSettings, Key(IslandKey.Comma, c));
        Assert.Equal(IslandCommand.ToggleAdd, Key(IslandKey.Equal, c));
        Assert.Equal(IslandCommand.ToggleMute, Key(IslandKey.M, c));
        Assert.Equal(IslandCommand.OpenKeys, Key(IslandKey.Slash, c, KeyMods.Shift));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Slash, c));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Up, c));
        Assert.Equal(IslandCommand.None, Key(IslandKey.M, c, KeyMods.Ctrl));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Right, c, KeyMods.Alt));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Other, c));

        foreach (var tab in new[] { IslandTab.Time, IslandTab.Media, IslandTab.Tools, IslandTab.Plans, IslandTab.Dev })
        {
            var sub = On(tab) with { TimeSub = TimeSub.Clocks, MediaSub = MediaSub.Notes };
            Assert.Equal(IslandCommand.SubNext, Key(IslandKey.Down, sub));
            Assert.Equal(IslandCommand.SubPrev, Key(IslandKey.Up, sub));
        }

        var settings = On(IslandTab.Time, IslandPageKind.Settings);
        Assert.Equal(IslandCommand.SettingsNext, Key(IslandKey.Right, settings));
        Assert.Equal(IslandCommand.SettingsPrev, Key(IslandKey.Left, settings));
        Assert.Equal(IslandCommand.ClosePage, Key(IslandKey.Comma, settings));
        Assert.Equal(IslandCommand.ToggleAdd, Key(IslandKey.Equal, settings));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Down, settings));
        // На странице клавиши вкладки не действуют: пробел не запускает таймер под настройками.
        Assert.Equal(IslandCommand.None, Key(IslandKey.Space, settings));
        var add = On(IslandTab.Time, IslandPageKind.Add);
        Assert.Equal(IslandCommand.ClosePage, Key(IslandKey.Comma, add));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Left, add));
    }

    [Fact]
    public void HeldKeyDoesNotRepeatCommands()
    {
        var c = On(IslandTab.Media);
        Assert.Equal(IslandCommand.Swallow, Key(IslandKey.Space, c, repeat: true));
        Assert.Equal(IslandCommand.TabNext, Key(IslandKey.Right, c, repeat: true));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Other, c, repeat: true));
    }

    [Fact]
    public void AgentKeysAnswerPermission()
    {
        var idle = On(IslandTab.Agents);
        Assert.Equal(IslandCommand.None, Key(IslandKey.Y, idle));
        var asking = idle with { HasPermission = true, PermissionAlways = true };
        Assert.Equal(IslandCommand.Allow, Key(IslandKey.Y, asking));
        Assert.Equal(IslandCommand.Allow, Key(IslandKey.Enter, asking));
        Assert.Equal(IslandCommand.Always, Key(IslandKey.A, asking));
        Assert.Equal(IslandCommand.Deny, Key(IslandKey.N, asking));
        Assert.Equal(IslandCommand.Deny, Key(IslandKey.Backspace, asking));
        Assert.Equal(IslandCommand.None, Key(IslandKey.A, asking with { PermissionAlways = false }));
        Assert.Equal(IslandCommand.TabNext, Key(IslandKey.Right, asking));
        // Карточка новой сессии ждёт в приложении Claude: Enter выводит его вперёд, остальные клавиши ничего не делают.
        var offered = idle with { HasOffer = true };
        Assert.Equal(IslandCommand.OpenOffer, Key(IslandKey.Enter, offered));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Y, offered));
        Assert.Equal(IslandCommand.Allow, Key(IslandKey.Enter, asking with { HasOffer = true }));
    }

    [Fact]
    public void MediaTimeAndShelfKeys()
    {
        var player = On(IslandTab.Media);
        Assert.Equal(IslandCommand.PlayPause, Key(IslandKey.Space, player));
        Assert.Equal(IslandCommand.NextTrack, Key(IslandKey.N, player));
        Assert.Equal(IslandCommand.NextTrack, Key(IslandKey.Right, player, KeyMods.Ctrl));
        Assert.Equal(IslandCommand.PreviousTrack, Key(IslandKey.P, player));
        Assert.Equal(IslandCommand.PreviousTrack, Key(IslandKey.Left, player, KeyMods.Ctrl));
        Assert.Equal(IslandCommand.SeekForward, Key(IslandKey.Right, player, KeyMods.Shift));
        Assert.Equal(IslandCommand.SeekBack, Key(IslandKey.Left, player, KeyMods.Shift));
        Assert.Equal(IslandCommand.TabNext, Key(IslandKey.Right, player));
        Assert.Equal(IslandCommand.ToggleMute, Key(IslandKey.M, player));

        var prompter = player with { MediaSub = MediaSub.Teleprompter };
        Assert.Equal(IslandCommand.PrompterToggle, Key(IslandKey.Space, prompter));
        Assert.Equal(IslandCommand.PrompterRewind, Key(IslandKey.R, prompter));
        Assert.Equal(IslandCommand.PrompterFaster, Key(IslandKey.Up, prompter, KeyMods.Ctrl));
        Assert.Equal(IslandCommand.PrompterSlower, Key(IslandKey.Down, prompter, KeyMods.Ctrl));
        Assert.Equal(IslandCommand.SubPrev, Key(IslandKey.Up, prompter));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Space, player with { MediaSub = MediaSub.Notes }));

        var timer = On(IslandTab.Time) with { TimeSub = TimeSub.Timer };
        Assert.Equal(IslandCommand.TimerMain, Key(IslandKey.Space, timer));
        Assert.Equal(IslandCommand.TimerReset, Key(IslandKey.R, timer));
        // L отмечает круг и у таймера, как у секундомера.
        Assert.Equal(IslandCommand.TimerLap, Key(IslandKey.L, timer));
        var stopwatch = timer with { TimeSub = TimeSub.Stopwatch };
        Assert.Equal(IslandCommand.StopwatchToggle, Key(IslandKey.Space, stopwatch));
        Assert.Equal(IslandCommand.StopwatchLap, Key(IslandKey.L, stopwatch));
        Assert.Equal(IslandCommand.StopwatchReset, Key(IslandKey.R, stopwatch));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Space, timer with { TimeSub = TimeSub.Clocks }));

        var shelf = On(IslandTab.Shelf);
        Assert.Equal(IslandCommand.ShelfSelectAll, Key(IslandKey.A, shelf, KeyMods.Ctrl));
        Assert.Equal(IslandCommand.ShelfRemove, Key(IslandKey.Delete, shelf));
        Assert.Equal(IslandCommand.None, Key(IslandKey.Enter, shelf));
        Assert.Equal(IslandCommand.ShelfOpen, Key(IslandKey.Enter, shelf with { ShelfHasSelection = true }));
    }

    [Fact]
    public void KeyHelpListsEveryGroup()
    {
        Assert.Equal(TimeSub.Pomodoro, KeyRouter.Cycle(Enum.GetValues<TimeSub>(), TimeSub.Clocks, 1));
        Assert.Equal(TimeSub.Clocks, KeyRouter.Cycle(Enum.GetValues<TimeSub>(), TimeSub.Pomodoro, -1));
        Assert.Equal(7, KeyHelp.Groups.Length);
        Assert.All(KeyHelp.Groups, g => Assert.NotEmpty(g.Items));
        Assert.Contains(KeyHelp.Groups[0].Items, i => i.Keys == "?");
    }

    // Мелочи из сверки с Mac

    [Fact]
    public void AgentSoundsStayQuietWhileTerminalIsFocused()
    {
        var defaults = Defaults.InMemory();
        var sound = new SoundSettings(defaults);
        var noon = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.True(sound.ShouldPlay(noon, preview: false, terminalFocused: true));
        sound.SetSkipWhenTerminalFocused(true);
        Assert.False(sound.ShouldPlay(noon, false, terminalFocused: true));
        Assert.True(sound.ShouldPlay(noon, false, terminalFocused: false));
        // «Проверить» играет всегда.
        Assert.True(sound.ShouldPlay(noon, preview: true, terminalFocused: true));
        Assert.True(new SoundSettings(defaults).SkipWhenTerminalFocused);
        Assert.True(SoundSettings.IsTerminal("windowsterminal"));
        Assert.True(SoundSettings.IsTerminal("pwsh"));
        Assert.False(SoundSettings.IsTerminal("chrome"));
        Assert.False(SoundSettings.IsTerminal(null));
    }

    [Fact]
    public void FeedbackOpensGitHubFormWithVersion()
    {
        Assert.Equal("https://github.com/beks0928/visor/issues/new?template=bug.yml&version=Visor%200.1.14%20%28Windows%29&macos=Windows%2011",
            Updates.FeedbackUrl(true, "Visor 0.1.14 (Windows)", "Windows 11"));
        Assert.Equal("https://github.com/beks0928/visor/issues/new?template=feature.yml", Updates.FeedbackUrl(false, "x", "y"));
    }

    // График курса

    [Fact]
    public void RateChartScalesAndFindsPointUnderCursor()
    {
        var layout = RateChartMath.Build([10, 20, 15], 200, 100);
        Assert.Equal((8.5, 21.5), (layout.Low, layout.High));
        Assert.Equal([0.0, 100, 200], layout.Points.Select(p => p.X));
        Assert.Equal(88.46, layout.Points[0].Y, 2);
        Assert.Equal(11.54, layout.Points[1].Y, 2);
        Assert.Equal(50, layout.Points[2].Y, 2);
        // Ровный курс не делит на ноль и идёт посередине.
        Assert.Equal(50, RateChartMath.Build([5, 5], 200, 100).Points[0].Y, 2);
        Assert.Equal(50, RateChartMath.Build([0, 0], 200, 100).Points[1].Y, 2);
        Assert.Empty(RateChartMath.Build([], 200, 100).Points);

        Assert.Equal(0, RateChartMath.Nearest(3, 200, -5));
        Assert.Equal(0, RateChartMath.Nearest(3, 200, 40));
        Assert.Equal(1, RateChartMath.Nearest(3, 200, 60));
        Assert.Equal(2, RateChartMath.Nearest(3, 200, 260));
        Assert.Equal(0, RateChartMath.Nearest(1, 200, 100));

        Assert.Equal("+1,2 %", RateChartMath.Change(100, 101.2));
        Assert.Equal("−0,4 %", RateChartMath.Change(100, 99.6));
        Assert.Equal("5,432", RateChartMath.Value(5.4321));
        Assert.Equal("512,3", RateChartMath.Value(512.34));
        Assert.Equal("0,00212", RateChartMath.Value(0.00212));
    }

    [Fact]
    public void IslandIconsAreDrawnLikeOnMac()
    {
        // У каждой вкладки свой нарисованный значок, и все пути записаны так, что WPF их разберёт.
        foreach (var tab in IslandTabs.All) Assert.True(IconShapes.Has(tab.Icon()), tab.ToString());
        Assert.Equal(["house", "bubble", "clock", "checklist", "clipboard", "plusminus", "tray", "code", "note"], IslandTabs.All.Select(t => t.Icon()));
        foreach (var name in new[] { "plus", "backward", "forward", "play", "pause", "lyrics", "fullscreen" }) Assert.True(IconShapes.Has(name), name);
        foreach (var (name, layers) in IconShapes.All)
        {
            Assert.NotEmpty(layers);
            foreach (var layer in layers) Assert.True(IconShapes.IsStrict(layer.Data), name + ": " + layer.Data);
        }
        Assert.False(IconShapes.IsStrict("M 1 2 L 3"));
        Assert.False(IconShapes.IsStrict("M 1 2 A 1 1 0 01 3 4"));
        Assert.False(IconShapes.IsStrict("L 1 2"));
    }
}
