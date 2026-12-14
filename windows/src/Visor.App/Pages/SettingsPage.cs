using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Visor.Core;

namespace Visor.App;

/// <summary>Настройки: основные, оформление, вкладки, клавиши, звук, агенты, календари, «не засыпать», чат.</summary>
internal sealed class SettingsPage(IslandWindow window) : Page
{
    private SettingsTab _tab = SettingsTab.General;
    private InstallPlan? _plan;
    private string? _planError;
    private ChatProvider? _openProvider;
    private string? _colorError;
    private readonly TabList _tabList = new();
    private readonly PasswordBox _chatKey = U.Secret("Ключ");
    private readonly TextBox _chatModel = U.Field("Модель");
    private readonly TextBox _calendarUrl = U.Field("Ссылка .ics или webcal://");
    private readonly TextBox _calendarName = U.Field("Название");
    private readonly TextBox _accentHex = U.Field("#70B0FF");
    private readonly TextBox _backgroundHex = U.Field("#1B2233");
    private readonly PasswordBox _telegramToken = U.Secret("Токен бота от BotFather");
    /// <summary>Карточка недели сохранена: путь к картинке.</summary>
    private string? _weeklySaved;
    private bool? _cliInstalled;

    public SettingsTab Current => _tab;

    public void Select(SettingsTab tab)
    {
        _tab = tab;
        _plan = null;
        _planError = null;
        _colorError = null;
    }

    public override void Refresh()
    {
        var nav = new StackPanel();
        foreach (var t in SettingsTabs.All)
        {
            var b = U.Btn(t.Title(), () =>
            {
                Select(t);
                Refresh();
            }, t == _tab ? "Selected" : "Flat");
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Margin = new Thickness(0, 0, 0, 2);
            nav.Children.Add(b);
        }
        UIElement content = _tab switch
        {
            SettingsTab.General => General(),
            SettingsTab.Look => Look(),
            SettingsTab.Tabs => Tabs(),
            SettingsTab.Keys => Keys(),
            SettingsTab.Sound => Sound(),
            SettingsTab.Agents => Agents(),
            SettingsTab.Calendars => Calendars(),
            SettingsTab.Awake => Awake(),
            _ => Chat(),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var scroll = U.Scroll(content);
        Grid.SetColumn(scroll, 2);
        grid.Children.Add(U.Scroll(nav));
        grid.Children.Add(scroll);
        Host.Content = grid;
    }

    private static StackPanel Section(params UIElement?[] rows) => U.V(6, rows);

    // Основные

    private UIElement General()
    {
        var p = S.Prefs;
        var looks = new StackPanel();
        foreach (var look in IslandLookText.All)
        {
            var b = U.Btn(look.Title(), () => p.SetLook(look), p.Look == look ? "Selected" : null);
            b.Margin = new Thickness(0, 0, 6, 0);
            looks.Children.Add(b);
        }
        looks.Orientation = Orientation.Horizontal;
        // Язык: как на Mac, смена действует после перезапуска, кнопка «Перезапустить» появляется сразу после выбора.
        var saved = L.Saved(S.Defaults);
        var language = U.SettingRow("Язык", saved == L.AtLaunch ? L.T("интерфейс Visor") : L.T("заработает после перезапуска"),
            U.Choice(L.Languages, saved, l => l.Title(), l =>
            {
                L.Save(S.Defaults, l);
                Refresh();
            }, 150, "Язык", translate: false),
            saved != L.AtLaunch ? U.Btn("Перезапустить", () => Relaunch.Now(window), "Primary", "Visor закроется и откроется снова на выбранном языке.") : null);
        var weekly = U.SettingRow("Карточка недели", _weeklySaved == null ? "картинка с итогами 7 дней для соцсетей" : "сохранена в «Изображения\\Visor»",
            U.Btn("Сделать картинку", () =>
            {
                _weeklySaved = WeeklyCard.Export(WeeklyCard.Current());
                if (_weeklySaved == null) S.Say(L.T("Не удалось сохранить картинку недели."));
                Refresh();
            }, tip: "Часы работы агентов, помидоры и песни за 7 дней. Картинка 1080×1350 откроется в Проводнике."));
        var cliOn = _cliInstalled ?? VisorCli.Installed;
        var cli = U.SettingRow("Команда visor", cliOn ? "visor notify \"текст\" · visor pomodoro 25 · visor awake 2 (в новом окне терминала)" : "сообщение на острове, Pomodoro и «не засыпать» из терминала",
            U.Btn(cliOn ? "Переустановить" : "Установить", () =>
            {
                _cliInstalled = CliInstaller.Install();
                if (_cliInstalled != true) S.Say(L.T("Не удалось установить команду visor."));
                Refresh();
            }, cliOn ? null : "Primary", "Скрипт ляжет в %APPDATA%\\Visor\\cli, эта папка добавится в PATH вашей учётной записи."));
        return Section(
            language,
            U.Card(U.V(8, U.T("Что показывать у края экрана"), U.Muted("У Windows-ноутбуков нет чёлки, поэтому вместо острова — глазик, таблетка или оба. Плашку можно перетащить мышью к любому краю.", 11.5, wrap: true), looks), 12),
            U.SettingRow("Поменять стороны", "Таблетка слева, глазик справа", U.Switch(p.SwapSides, p.SetSwapSides, "Поменять стороны")),
            U.SettingRow("Сворачивать сам", "Через сколько секунд без курсора остров сворачивается",
                U.Choice(IslandPrefs.AutoCloseOptions, p.AutoCloseSeconds, s => s == 0 ? "Никогда" : L.T($"{s} с"), p.SetAutoClose, 110, "Сворачивать сам")),
            U.SettingRow("Клик мимо сворачивает", "Сам клик не перехватывается: окно, на которое нажали, получает его", U.Switch(p.CloseOnOutsideClick, p.SetCloseOnOutsideClick, "Клик мимо сворачивает")),
            U.SettingRow("Менять таблетку каждые", null, U.Choice(IslandPrefs.RotationOptions, p.RotationSeconds, s => L.T($"{s} с"), p.SetRotation, 80, "Менять таблетку каждые")),
            U.SettingRow("Запускать при входе в Windows", null, U.Switch(Autostart.EnabledSafe, Autostart.TrySet, "Автозапуск")),
            U.SettingRow("Снимки экрана на полку", L.T($"Новые снимки из «{ScreenshotWatcher.Folder}» переезжают на полку"), U.Switch(p.WatchScreenshots, v =>
            {
                p.SetWatchScreenshots(v);
                S.ApplyScreenshots();
            }, "Снимки экрана на полку")),
            weekly,
            cli,
            U.SettingRow("Папка данных", VisorPaths.SupportDir, U.Btn("Открыть", () => U.Open(VisorPaths.SupportDir), tip: "Настройки, полка, звуки и история лежат здесь.")),
            U.SettingRow("Отзыв", "Форма на GitHub, версия Visor и Windows подставятся сами",
                U.Btn("Сообщить об ошибке", () => U.Open(Updates.FeedbackUrl(true, "Visor " + Updater.Current + " (Windows)", Environment.OSVersion.VersionString)),
                    tip: "Откроется форма отчёта об ошибке на GitHub."),
                U.Btn("Предложить идею", () => U.Open(Updates.FeedbackUrl(false, "", "")), tip: "Откроется форма предложения на GitHub.")),
            U.SettingRow("Обновления", Updater.Status,
                Updater.Available && Updater.Page is { } page ? U.Btn("Что нового", () => U.Open(page), tip: "Открыть страницу версии на GitHub.") : null,
                Updater.Available
                    ? U.Btn(Updater.Installing ? "Обновляю…" : "Обновить", Updater.Install, "Primary", "Visor сам скачает новую версию, сверит контрольную сумму и перезапустится.")
                        .Also(b => b.IsEnabled = !Updater.Installing)
                    : U.Btn("Проверить", () => _ = Updater.Check(), tip: "Спросить у GitHub, вышла ли новая версия. Сама проверка идёт при запуске и раз в сутки.")
                        .Also(b => b.IsEnabled = !Updater.Checking)),
            U.SettingRow("Visor для Windows", L.F("Версия {0}", Updater.Current), U.Btn("Выйти из Visor", window.Quit, "Danger", "Закрыть Visor. Хуки агентов без него ничего не делают и не мешают.")));
    }

    // Оформление

    private static string BackgroundTitle(IslandBackground b) => b switch
    {
        IslandBackground.Glass => "Тёмно-серый",
        IslandBackground.Black => "Чёрный",
        _ => "Свой",
    };

    private static string SizeTitle(IslandSize s) => s switch
    {
        IslandSize.Compact => "Компактный",
        IslandSize.Large => "Крупный",
        _ => "Обычный",
    };

    private static Border Swatch(string hex, string name, bool selected, Action choose)
    {
        var dot = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = U.Hex("#FF" + hex[1..]),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var ring = new Border
        {
            Child = dot, Width = 30, Height = 30, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(2),
            BorderBrush = selected ? U.Res("Text") : Brushes.Transparent, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 4, 0),
        };
        U.AutomationName(ring, name);
        return ring.OnClick(choose).Hint(name, "Цвет главных кнопок, переключателей и кольца таймера.");
    }

    private UIElement Look()
    {
        var look = S.Look;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, hex) in Appearance.Accents) swatches.Children.Add(Swatch(hex, name, look.Accent == hex, () => look.SetAccent(hex)));
        if (!look.AccentIsPreset) swatches.Children.Add(Swatch(look.Accent, L.F("Свой цвет {0}", look.Accent), true, () => { }));

        void Apply(TextBox field, Func<string, bool> set, string what)
        {
            _colorError = set(field.Text) ? null : L.T($"«{field.Text.Trim()}» не цвет. Нужен код вида #70B0FF.");
            if (_colorError == null) field.Text = "";
            Refresh();
        }
        _accentHex.Width = 110;
        _backgroundHex.Width = 110;

        var percent = U.T($"{look.Opacity} %", 12.5);
        percent.MinWidth = 46;
        percent.TextAlignment = TextAlignment.Right;
        var opacity = new Slider
        {
            Minimum = Appearance.MinOpacity, Maximum = Appearance.MaxOpacity, Value = look.Opacity, Width = 200,
            IsSnapToTickEnabled = true, TickFrequency = 1, SmallChange = 1, LargeChange = 10, IsMoveToPointEnabled = true,
        };
        // Применяется сразу, пока ползунок тянут: остров меняется под рукой.
        opacity.ValueChanged += (_, e) =>
        {
            var value = (int)Math.Round(e.NewValue);
            percent.Text = $"{value} %";
            look.SetOpacity(value);
        };
        U.AutomationName(opacity, "Прозрачность");

        return Section(
            U.SettingRow("Цвет акцента", "Главные кнопки, переключатели, кольцо таймера", swatches),
            U.SettingRow("Свой цвет акцента", "Код цвета, например #70B0FF", U.Reuse(_accentHex),
                U.Btn("Применить", () => Apply(_accentHex, look.SetAccent, "акцент"), tip: "Поставить введённый цвет акцентом.")),
            U.SettingRow("Фон острова", null, U.Segments(Enum.GetValues<IslandBackground>(), look.Background, BackgroundTitle, look.SetBackground, center: false)),
            U.SettingRow("Свой фон", L.T($"Сейчас {look.CustomBackground}. Край у экрана остаётся темнее"), U.Reuse(_backgroundHex),
                U.Btn("Применить", () => Apply(_backgroundHex, look.SetCustomBackground, "фон"), tip: "Поставить введённый цвет фоном острова и плашки.")),
            _colorError != null ? U.T(_colorError, 12, U.Res("Waiting"), wrap: true) : null,
            U.SettingRow("Прозрачность", "Фон плашки и раскрытого острова, 40–100 %. Текст остаётся чётким", opacity, percent),
            U.SettingRow("Размер", null, U.Segments(Enum.GetValues<IslandSize>(), look.Size, SizeTitle, look.SetSize, center: false)),
            U.SettingRow("Место плашки", L.T($"Сейчас {look.Dock.Title}{(look.DockScreen != null ? ", не основной монитор" : "")}. Перетащите плашку мышью в любое место экрана: она останется там. Вплотную к краю прилипает к нему"),
                U.Btn("Вернуть наверх по центру", look.ResetDock, tip: "Плашка вернётся к верхнему краю основного монитора.").Also(b => b.IsEnabled = !look.DockIsDefault)));
    }

    // Вкладки

    private UIElement Tabs()
    {
        var p = S.Prefs;
        return Section(
            U.Muted("Порядок значков в верхней строке. Возьмите вкладку за строку и перетащите или двигайте кнопками справа: две крайние отправляют в начало и в конец. Значки можно перетаскивать и прямо в верхней строке. «Агенты» выключить нельзя.", 11.5, wrap: true),
            _tabList.Build(),
            U.Btn("Сбросить порядок", p.ResetTabOrder, tip: "Вернуть порядок вкладок, каким он был при установке.")
                .Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.IsEnabled = !p.TabOrderIsDefault; }));
    }

    // Клавиши

    private UIElement Keys()
    {
        var p = S.Prefs;
        var rows = new List<UIElement?>
        {
            U.SettingRow("Открыть и закрыть остров", window.HotKeyBusy ? "Эту клавишу уже заняла другая программа: выберите другую" : "Работает из любой программы",
                U.Choice(HotKeys.All, p.HotKey, h => h.Title(), p.SetHotKey, 190, "Глобальная клавиша")),
            U.SettingRow("Управление с клавиатуры", "Все клавиши ниже, кроме Esc. В полях ввода они не действуют: там вы просто печатаете", U.Switch(p.KeyboardControl, p.SetKeyboardControl, "Управление с клавиатуры")),
        };
        foreach (var (title, items) in KeyHelp.Groups)
        {
            rows.Add(U.Title(title).Margin(0, 8, 0, 0));
            foreach (var (keys, text) in items)
            {
                var cap = new Border
                {
                    Child = U.T(keys, 12, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                    MinWidth = 120, MinHeight = 24, Padding = new Thickness(9, 0, 9, 0), Background = U.Res("Hover"), CornerRadius = new CornerRadius(7),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                rows.Add(U.H(12, cap, U.T(text, 12.5)));
            }
        }
        return Section(rows.ToArray());
    }

    // Звук

    private UIElement Sound()
    {
        var s = S.Sound;
        var volume = new Slider { Minimum = 0, Maximum = 1, Value = s.Volume, Width = 180, IsMoveToPointEnabled = true };
        volume.PreviewMouseLeftButtonUp += (_, _) => s.SetVolume(volume.Value);
        U.AutomationName(volume, "Громкость");
        static ComboBox Hour(int minutes, Action<int> set, string name)
        {
            var hours = Enumerable.Range(0, 48).Select(i => i * 30).ToList();
            return U.Choice(hours, minutes - minutes % 30, m => $"{m / 60:00}:{m % 60:00}", set, 84, name);
        }
        var rows = new List<UIElement?>
        {
            U.SettingRow("Без звука", "Выключает и звенящий сигнал таймера", U.Switch(s.Muted, s.SetMuted, "Без звука")),
            U.SettingRow("Громкость", "Сигнал таймера начинает с 60 % от неё и за 40 с дорастает до максимума", volume),
            U.SettingRow("Тихие часы", "В это время агенты молчат. Таймер звенит всегда: его ставили вы",
                U.Switch(s.QuietHoursEnabled, s.SetQuietHours, "Тихие часы"), Hour(s.QuietStart, s.SetQuietStart, "Начало тихих часов"), U.Muted("—"),
                Hour(s.QuietEnd, s.SetQuietEnd, "Конец тихих часов")),
        };
        foreach (var e in SoundEventInfo.All)
            rows.Add(U.SettingRow(e.Title(), e.KindName(), U.Btn("Проверить", () => Sounds.Play(e, S.Sound, preview: true), tip: "Проиграть этот звук сейчас, даже в тихие часы.")));
        rows.Add(U.SettingRow("Не играть, если терминал в фокусе", "Звуки агентов молчат, пока на переднем плане окно терминала: вы и так на него смотрите",
            U.Switch(s.SkipWhenTerminalFocused, s.SetSkipWhenTerminalFocused, "Не играть, если терминал в фокусе")));
        rows.Add(U.SettingRow("Плавно гасить музыку, когда включается микрофон", "Диктовка, звонок, голосовое: музыка медленно стихает и потом играет дальше",
            U.Switch(S.Defaults.Bool(PlaybackRules.FadeOnMicKey) ?? true, v => S.Defaults.Set(PlaybackRules.FadeOnMicKey, v), "Плавно гасить музыку, когда включается микрофон")));
        rows.Add(U.SettingRow("Свои звуки", "Файл finish.wav, approval.wav, error.wav или timer.wav в папке Sounds заменяет встроенный",
            U.Btn("Открыть папку", Sounds.RevealFolder, tip: "Папка Sounds в данных Visor.")));
        return Section(rows.ToArray());
    }

    // Агенты

    private UIElement Agents()
    {
        if (_plan != null) return PlanView(_plan);
        var rows = new List<UIElement?>
        {
            U.Muted("Visor добавляет в настройки агента свои хуки (PowerShell-скрипт в %APPDATA%\\Visor\\bin) и показывает, что изменится, до записи. Перед записью делается копия файла. Чужие хуки не трогаются.", 11.5, wrap: true),
        };
        if (_planError != null) rows.Add(U.T(_planError, 12, U.Res("Error"), wrap: true));
        foreach (var t in AgentTargets.All)
        {
            var target = t;
            var on = S.Installed.GetValueOrDefault(t);
            var found = S.Found.Contains(t);
            rows.Add(U.SettingRow(t.Title(), t.DisplayPath() + (on ? " · хуки установлены" : "") + (found ? "" : L.T($" · программа {t.Command()} на компьютере не найдена")),
                U.Muted("во вкладке", 11), U.Switch(S.PinnedAgents.Contains(t), v => S.SetPinned(target, v), "Во вкладке «Агенты»"),
                U.Btn(on ? "Отключить" : "Подключить", () => MakePlan(target, !on, InstallFeature.Hooks), on ? null : "Primary",
                    "Сначала Visor покажет, какие строки изменятся в файле настроек агента. Запись только после вашего «Записать».")));
        }
        rows.Add(TelegramRow());
        rows.Add(U.Title("Лимиты плана").Margin(0, 8, 0, 0));
        rows.Add(U.SettingRow("Строка состояния Claude Code", "Claude Code сам присылает лимиты 5 часов и недели, пока работает в терминале. Ваша прежняя строка состояния продолжит печататься.",
            U.Btn(S.LimitsInstalled ? "Отключить" : "Подключить", () => MakePlan(AgentTarget.Claude, !S.LimitsInstalled, InstallFeature.Limits), S.LimitsInstalled ? null : "Primary",
                "Сначала Visor покажет, что изменится в ~/.claude/settings.json.")));

        // Вход в claude: кнопка никогда не заканчивается пустым окном. Нет программы — об этом сказано и есть ссылка на загрузку.
        var claudeFound = S.Found.Contains(AgentTarget.Claude);
        var login = S.ClaudeLogin;
        UIElement claudeButton = !claudeFound
            ? U.Btn("Скачать Claude Code", () => U.Open(AgentTarget.Claude.InstallPage()), "Primary", "Откроется страница claude.com/claude-code. После установки нажмите «Войти».")
            : U.Btn(login.Busy ? "Жду входа…" : "Войти", () => _ = S.LoginClaude(), null,
                "Откроется окно консоли с claude auth login и браузер. Лимиты появятся сами, как только вход пройдёт.").Also(b => b.IsEnabled = !login.Busy);
        rows.Add(U.SettingRow("Спрашивать у Anthropic", "По вашему входу в claude (файл .claude\\.credentials.json, только чтение) раз в 5 минут, как /usage",
            U.Switch(S.ClaudeUsageOn, S.SetClaudeUsage, "Спрашивать у Anthropic"), claudeButton));
        var claudeNote = !claudeFound ? "Claude Code не установлен: программа claude не найдена ни в PATH, ни в папках установщиков."
            : login.Phase is LoginPhase.Waiting or LoginPhase.Failed ? login.Message
            : S.ClaudeUsageOn ? S.ClaudeUsageError : null;
        if (claudeNote != null) rows.Add(U.Muted(claudeNote, 11.5, wrap: true));

        var codexFound = S.Found.Contains(AgentTarget.Codex);
        var codexNote = !codexFound ? "Codex не найден: программа codex не найдена ни в PATH, ни в папках установщиков. Лимиты Codex не показываются"
            : S.CodexLogin.Busy ? S.CodexLogin.Message
            : S.Codex switch
            {
                CodexState.Ok => "Лимиты берутся у codex app-server",
                CodexState.Unknown => "Спрашиваю лимиты у codex app-server…",
                _ => S.CodexError ?? "Codex не ответил на запрос лимитов",
            };
        rows.Add(U.SettingRow("Codex", codexNote,
            !codexFound ? U.Btn("Скачать Codex", () => U.Open(AgentTarget.Codex.InstallPage()), tip: "Откроется страница установки Codex CLI.")
            : S.Codex == CodexState.NotSignedIn ? U.Btn(S.CodexLogin.Busy ? "Жду входа…" : "Войти в Codex", () => _ = S.LoginCodex(), "Primary",
                "Откроется окно консоли с codex login и браузер. После входа лимиты запросятся сами.").Also(b => b.IsEnabled = !S.CodexLogin.Busy)
            : U.Btn("Проверить", () => _ = S.RefreshCodex(), tip: "Запросить лимиты у Codex сейчас.")));
        rows.Add(U.SettingRow("Gemini CLI и Qwen Code", "Лимиты не сообщают: у них нет ни файла, ни команды, откуда их можно взять. Сессии и запросы разрешений работают через хуки"));
        return Section(rows.ToArray());
    }

    /// <summary>Строка «Telegram» (TelegramSettings на Mac): свой бот из @BotFather, токен зашифрован DPAPI.</summary>
    private Border TelegramRow()
    {
        var status = S.Telegram.Current;
        var subtitle = status.Phase switch
        {
            TelegramRelay.Phase.Checking => L.T("проверяю токен…"),
            TelegramRelay.Phase.WaitingStart => L.F("напишите /start боту @{0}, чтобы Visor узнал ваш чат", status.Bot),
            TelegramRelay.Phase.Connected => L.F("подключён: @{0}", status.Bot),
            TelegramRelay.Phase.Failed => status.Error ?? "",
            _ => L.T("запросы разрешения и «агент закончил» в вашем боте"),
        };
        if (status.Phase is TelegramRelay.Phase.Connected or TelegramRelay.Phase.WaitingStart)
            return U.SettingRow("Telegram", subtitle, U.Btn("Отключить", () => S.Telegram.Disconnect(), tip: "Visor перестанет слушать бота и удалит токен."));
        var field = U.Reuse(_telegramToken);
        field.Width = 210;
        var connect = U.Btn("Подключить", () =>
        {
            var value = _telegramToken.Password;
            _telegramToken.Password = "";
            _ = S.Telegram.Connect(value);
        }, "Primary", "Нужен отдельный бот: создайте его в @BotFather и вставьте токен. Токен хранится зашифрованным в папке Visor.");
        connect.IsEnabled = status.Phase != TelegramRelay.Phase.Checking;
        return U.SettingRow("Telegram", subtitle, field, connect);
    }

    private void MakePlan(AgentTarget target, bool install, InstallFeature feature)
    {
        try
        {
            _plan = AgentInstaller.Plan(target, install, feature);
            _planError = null;
        }
        catch (SafeJsonFile.Failure e)
        {
            _plan = null;
            _planError = e.Message;
        }
        Refresh();
    }

    private UIElement PlanView(InstallPlan plan)
    {
        var what = L.T(plan.Feature == InstallFeature.Limits ? "строку состояния" : "хуки");
        var title = plan.Install ? L.F("Подключить {0}: {1}", what, plan.Target.Title()) : L.F("Отключить {0}: {1}", what, plan.Target.Title());
        var diff = new StackPanel();
        if (plan.IsNoop) diff.Children.Add(U.Muted("Ничего менять не нужно.", 12));
        foreach (var line in plan.Diff.Take(400))
        {
            var t = U.T((line.Added ? "+ " : "− ") + line.Text, 11.5, line.Added ? U.Res("Done") : U.Res("Error"), mono: true);
            diff.Children.Add(t);
        }
        var scroll = U.Scroll(diff);
        scroll.MaxHeight = 200;
        scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        return Section(
            U.T(title, 14, weight: FontWeights.SemiBold),
            U.Muted(L.F("Файл {0}.", plan.Target.DisplayPath()) + " " + L.T(plan.HasBackup ? "Перед записью Visor сделает копию рядом (.bak-дата)." : "Файла ещё нет: Visor создаст его."), 11.5, wrap: true),
            U.Card(scroll, 10),
            U.H(8, U.Btn(plan.IsNoop ? "Закрыть" : "Записать", () =>
            {
                try
                {
                    if (!plan.IsNoop) AgentInstaller.Apply(plan);
                    _planError = null;
                }
                catch (Exception e) when (e is SafeJsonFile.Failure or IOException or UnauthorizedAccessException)
                {
                    _planError = e.Message;
                }
                _plan = null;
                S.RefreshInstalled();
                Refresh();
            }, "Primary"), plan.IsNoop ? null : U.Btn("Отмена", () =>
            {
                _plan = null;
                Refresh();
            })));
    }

    // Календари

    private UIElement Calendars()
    {
        var c = S.Calendar;
        var rows = new List<UIElement?>
        {
            U.Muted("Google: Настройки календаря → «Секретный адрес в формате iCal». Outlook: Календарь → Опубликовать → ссылка ICS. iCloud: Общий доступ → Публичный календарь. Ссылка хранится только на этом компьютере.", 11.5, wrap: true),
            U.Row(U.Reuse(_calendarUrl), U.Reuse(_calendarName).Width(150), U.Btn("Добавить", () =>
            {
                if (!c.Subscribe(_calendarUrl.Text, _calendarName.Text)) return;
                _calendarUrl.Text = "";
                _calendarName.Text = "";
                _ = c.Refresh();
            }, "Primary", "Подписаться на календарь по ссылке. События появятся в «Планах».")),
        };
        if (c.Error != null) rows.Add(U.T(c.Error, 12, U.Res("Waiting"), wrap: true));
        foreach (var sub in c.Subscriptions)
        {
            var id = sub.Id;
            rows.Add(U.SettingRow(sub.Name, sub.Url.Length > 60 ? sub.Url[..60] + "…" : sub.Url,
                U.Switch(sub.Visible, v => c.SetVisible(id, v), "Показывать"), U.IconBtn("", () => c.Unsubscribe(id), "Удалить подписку", size: 26)));
        }
        rows.Add(U.SettingRow("Календарь Visor", "События со временем из «Планов». Файл Visor.ics можно открыть в Outlook",
            U.Btn("Открыть папку", () => U.Open(VisorPaths.SupportDir), tip: "Папка данных Visor, в ней лежит Visor.ics.")));
        rows.Add(U.Btn("Обновить сейчас", () => _ = c.Refresh(), tip: "Скачать подписанные календари заново. Само обновление идёт раз в 15 минут.")
            .Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
        return Section(rows.ToArray());
    }

    // Не засыпать

    private UIElement Awake()
    {
        var a = S.Awake;
        var buttons = new WrapPanel();
        foreach (var (seconds, title) in AwakeOptions.All)
            buttons.Children.Add(U.Btn(seconds == 0 ? "Пока не выключу" : title, () => a.Enable(seconds, AwakeOptions.Display)).Margin(0, 0, 6, 6));
        return Section(
            U.Card(U.V(8,
                U.T(!a.Active ? L.T("Компьютер засыпает как обычно") : a.Until is { } u ? L.F("Компьютер не засыпает до {0}", u.ToLocalTime().ToString("HH:mm")) : L.T("Компьютер не засыпает, пока не выключите"), 14, weight: FontWeights.SemiBold),
                U.Muted("Удобно, пока агент работает или идёт загрузка. С переключателем «И при закрытой крышке» ноутбук не уснёт и с закрытой крышкой. Закроете и снова откроете крышку — режим выключится.", 11.5, wrap: true),
                a.Active ? U.Btn("Выключить", a.Disable, "Primary").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left) : buttons), 14),
            U.SettingRow("Не гасить экран", "Экран тоже остаётся включённым", U.Switch(AwakeOptions.Display, v =>
            {
                S.Defaults.Set("awake.display", v);
                if (a.Active) a.Enable(a.Until is { } until ? Math.Max(1, (int)(until - DateTimeOffset.UtcNow).TotalSeconds) : 0, v);
            }, "Не гасить экран")),
            U.SettingRow("И при закрытой крышке", "Пока режим включён, закрытие крышки ничего не делает. Потом Windows снова поступает как раньше",
                U.Switch(LidAwake.Wanted, v =>
                {
                    LidAwake.Wanted = v;
                    if (!a.Active) return;
                    if (v) LidAwake.Hold(); else LidAwake.Restore();
                }, "И при закрытой крышке")),
            U.SettingRow("Схема питания Windows", null, U.Btn("Открыть", () => U.Open("ms-settings:powersleep"), tip: "Параметры Windows: питание и спящий режим.")));
    }

    // Чат

    private UIElement Chat()
    {
        var chat = S.Chat;
        var rows = new List<UIElement?> { U.Muted("Включите до трёх моделей: только они видны во вкладке «Чат». Ключ хранится зашифрованным в вашей учётной записи Windows и уходит только на сервер этой модели.", 11.5, wrap: true) };
        foreach (var p in ChatProviders.All)
        {
            var provider = p;
            var open = _openProvider == p;
            rows.Add(U.SettingRow(p.Title(), (chat.Keys.Contains(p) ? "ключ есть" : "нет ключа") + " · " + chat.Model(p),
                U.Muted("во вкладке", 11), U.Switch(chat.Pinned.Contains(p), v => chat.SetPinned(provider, v), "Во вкладке «Чат»"),
                U.IconBtn(open ? "" : "", () =>
                {
                    _openProvider = open ? null : provider;
                    _chatKey.Password = "";
                    _chatModel.Text = chat.Model(provider) == provider.Model() ? "" : chat.Model(provider);
                    _chatModel.Tag = provider.Model();
                    Refresh();
                }, open ? "Свернуть" : "Ключ и модель", size: 26)));
            if (!open) continue;
            rows.Add(U.Card(U.V(8,
                U.H(8, U.Reuse(_chatKey).Width(280), U.Btn("Сохранить ключ", () =>
                {
                    chat.SaveKey(_chatKey.Password, provider);
                    _chatKey.Password = "";
                    Refresh();
                }, "Primary", "Ключ шифруется под вашей учётной записью Windows."),
                chat.Keys.Contains(p) ? U.Btn("Убрать ключ", () => chat.RemoveKey(provider), tip: "Удалить сохранённый ключ с этого компьютера.") : null,
                U.Btn("Создать ключ", () => U.Open(provider.KeyPage()), tip: L.T($"Откроется страница ключей {p.Title()} в браузере."))),
                U.H(8, U.Muted("Модель"), U.Reuse(_chatModel).Width(280), U.Btn("Применить", () =>
                {
                    chat.SetModel(_chatModel.Text, provider);
                    Refresh();
                }, tip: "Пустое поле возвращает модель по умолчанию."))), 10));
        }
        return Section(rows.ToArray());
    }
}
