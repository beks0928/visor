using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Visor.Core;

namespace Visor.App;

/// <summary>Настройки: основные, вкладки, клавиши, звук, агенты, календари, «не засыпать», чат.</summary>
internal sealed class SettingsPage(IslandWindow window) : Page
{
    private SettingsTab _tab = SettingsTab.General;
    private InstallPlan? _plan;
    private string? _planError;
    private ChatProvider? _openProvider;
    private readonly PasswordBox _chatKey = U.Secret("Ключ");
    private readonly TextBox _chatModel = U.Field("Модель");
    private readonly TextBox _calendarUrl = U.Field("Ссылка .ics или webcal://");
    private readonly TextBox _calendarName = U.Field("Название");

    public SettingsTab Current => _tab;

    public void Select(SettingsTab tab)
    {
        _tab = tab;
        _plan = null;
        _planError = null;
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
        grid.Children.Add(nav);
        grid.Children.Add(scroll);
        Host.Content = grid;
    }

    private static StackPanel Section(params UIElement?[] rows) => U.V(6, rows);

    private static ComboBox Choice<T>(IEnumerable<T> items, T selected, Func<T, string> title, Action<T> choose, double width = 140)
    {
        var box = new ComboBox { Width = width };
        foreach (var item in items) box.Items.Add(new ComboBoxItem { Content = title(item), Tag = item, IsSelected = EqualityComparer<T>.Default.Equals(item, selected) });
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem { Tag: T value }) choose(value); };
        return box;
    }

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
        return Section(
            U.Card(U.V(8, U.T("Что показывать у верхнего края"), U.Muted("У Windows-ноутбуков нет чёлки, поэтому вместо острова — глазик, таблетка или оба.", 11.5, wrap: true), looks), 12),
            U.SettingRow("Поменять стороны", "Таблетка слева, глазик справа", U.Switch(p.SwapSides, p.SetSwapSides, "Поменять стороны")),
            U.SettingRow("Сворачивать сам", "Через сколько секунд без курсора остров сворачивается",
                Choice(IslandPrefs.AutoCloseOptions, p.AutoCloseSeconds, s => s == 0 ? "Никогда" : $"{s} с", p.SetAutoClose, 110)),
            U.SettingRow("Клик мимо сворачивает", "Сам клик не перехватывается: окно, на которое нажали, получает его", U.Switch(p.CloseOnOutsideClick, p.SetCloseOnOutsideClick, "Клик мимо сворачивает")),
            U.SettingRow("Менять таблетку каждые", null, Choice(IslandPrefs.RotationOptions, p.RotationSeconds, s => $"{s} с", p.SetRotation, 80)),
            U.SettingRow("Запускать при входе в Windows", null, U.Switch(Autostart.Enabled, Autostart.Set, "Автозапуск")),
            U.SettingRow("Снимки экрана на полку", $"Новые снимки из «{ScreenshotWatcher.Folder}» переезжают на полку", U.Switch(p.WatchScreenshots, v =>
            {
                p.SetWatchScreenshots(v);
                S.ApplyScreenshots();
            }, "Снимки экрана на полку")),
            U.SettingRow("Папка данных", VisorPaths.SupportDir, U.Btn("Открыть", () => U.Open(VisorPaths.SupportDir))),
            U.SettingRow("Обновления", Updater.Status,
                Updater.Available && Updater.Page is { } page ? U.Btn("Что нового", () => U.Open(page)) : null,
                Updater.Available ? U.Btn(Updater.Installing ? "Обновляю…" : "Обновить", Updater.Install, "Primary")
                    : U.Btn("Проверить", () => _ = Updater.Check()).Also(b => b.IsEnabled = !Updater.Checking)),
            U.SettingRow("Visor для Windows", "Версия " + typeof(SettingsPage).Assembly.GetName().Version?.ToString(3), U.Btn("Выйти из Visor", window.Quit, "Danger")));
    }

    // Вкладки

    private UIElement Tabs()
    {
        var p = S.Prefs;
        var rows = new List<UIElement?> { U.Muted("Включённые вкладки видны в рейке в этом порядке. «Агенты» выключить нельзя.", 11.5, wrap: true) };
        foreach (var tab in p.TabOrder)
        {
            var t = tab;
            rows.Add(U.SettingRow(tab.Title(), tab.Detail(),
                U.IconBtn("", () => p.MoveTab(t, -1), "Левее", size: 26),
                U.IconBtn("", () => p.MoveTab(t, 1), "Правее", size: 26),
                U.Switch(p.EnabledTabs.Contains(tab), v => p.SetTab(t, v), tab.Title()).Also(c => c.IsEnabled = tab != IslandTab.Agents)));
        }
        rows.Add(U.Btn("Порядок по умолчанию", p.ResetTabOrder).Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
        return Section(rows.ToArray());
    }

    // Клавиши

    private UIElement Keys()
    {
        var p = S.Prefs;
        return Section(
            U.SettingRow("Открыть и закрыть остров", window.HotKeyBusy ? "Эту клавишу уже заняла другая программа: выберите другую" : "Работает из любой программы",
                Choice(HotKeys.All, p.HotKey, h => h.Title(), p.SetHotKey, 190)),
            U.SettingRow("Управление с клавиатуры", "Стрелки ← → меняют вкладки, цифры 1–9 открывают вкладку по номеру", U.Switch(p.KeyboardControl, p.SetKeyboardControl, "Управление с клавиатуры")),
            U.Card(U.V(4,
                U.Title("Клавиши в раскрытом острове"),
                U.Muted("Esc — свернуть · ↑ ↓ — подвкладки", 12),
                U.Muted("Агенты: Y или Enter — разрешить, N или Backspace — запретить, A — всегда", 12),
                U.Muted("Время: пробел — старт и пауза, R — сброс, L — круг секундомера", 12),
                U.Muted("Инструменты: Enter — скопировать ответ · Медиа: пробел — играть и пауза", 12),
                U.Muted("Полка: Ctrl+A — выбрать все, Delete — убрать", 12)), 12));
    }

    // Звук

    private UIElement Sound()
    {
        var s = S.Sound;
        var volume = new Slider { Minimum = 0, Maximum = 1, Value = s.Volume, Width = 180 };
        volume.PreviewMouseLeftButtonUp += (_, _) => s.SetVolume(volume.Value);
        U.AutomationName(volume, "Громкость");
        static ComboBox Hour(int minutes, Action<int> set)
        {
            var hours = Enumerable.Range(0, 48).Select(i => i * 30).ToList();
            return Choice(hours, minutes - minutes % 30, m => $"{m / 60:00}:{m % 60:00}", set, 80);
        }
        var rows = new List<UIElement?>
        {
            U.SettingRow("Без звука", "Выключает и звенящий сигнал таймера", U.Switch(s.Muted, s.SetMuted, "Без звука")),
            U.SettingRow("Громкость", "Сигнал таймера начинает с 60 % от неё и за 40 с дорастает до максимума", volume),
            U.SettingRow("Тихие часы", "В это время агенты молчат. Таймер звенит всегда: его ставили вы",
                U.Switch(s.QuietHoursEnabled, s.SetQuietHours, "Тихие часы"), Hour(s.QuietStart, s.SetQuietStart), U.Muted("—"), Hour(s.QuietEnd, s.SetQuietEnd)),
        };
        foreach (var e in SoundEventInfo.All)
            rows.Add(U.SettingRow(e.Title(), e.KindName(), U.Btn("Проверить", () => Sounds.Play(e, S.Sound, preview: true))));
        rows.Add(U.SettingRow("Свои звуки", "Файл finish.wav, approval.wav, error.wav или timer.wav в папке Sounds заменяет встроенный", U.Btn("Открыть папку", Sounds.RevealFolder)));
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
            rows.Add(U.SettingRow(t.Title(), t.DisplayPath() + (on ? " · хуки установлены" : ""),
                U.Muted("во вкладке", 11), U.Switch(S.PinnedAgents.Contains(t), v => S.SetPinned(target, v), "Во вкладке «Агенты»"),
                U.Btn(on ? "Отключить" : "Подключить", () => MakePlan(target, !on, InstallFeature.Hooks), on ? null : "Primary")));
        }
        rows.Add(U.Title("Лимиты плана").Margin(0, 8, 0, 0));
        rows.Add(U.SettingRow("Строка состояния Claude Code", "Claude Code сам присылает лимиты 5 часов и недели, пока работает в терминале. Ваша прежняя строка состояния продолжит печататься.",
            U.Btn(S.LimitsInstalled ? "Отключить" : "Подключить", () => MakePlan(AgentTarget.Claude, !S.LimitsInstalled, InstallFeature.Limits), S.LimitsInstalled ? null : "Primary")));
        rows.Add(U.SettingRow("Спрашивать у Anthropic", "По вашему входу в claude (файл .claude\\.credentials.json, только чтение) раз в 5 минут, как /usage",
            U.Switch(S.ClaudeUsageOn, S.SetClaudeUsage, "Спрашивать у Anthropic"), U.Btn("Войти", () => _ = S.LoginForClaudeUsage())));
        if (S.ClaudeUsageError != null) rows.Add(U.Muted(S.ClaudeUsageError, 11.5, wrap: true));
        rows.Add(U.SettingRow("Codex", LimitSources.CodexPath() is { } codex ? "Лимиты берутся у codex app-server: " + codex : "codex не найден в PATH: лимиты Codex не показываются"));
        return Section(rows.ToArray());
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
        var what = plan.Feature == InstallFeature.Limits ? "строку состояния" : "хуки";
        var title = $"{(plan.Install ? "Подключить" : "Отключить")} {what}: {plan.Target.Title()}";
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
            U.Muted($"Файл {plan.Target.DisplayPath()}. " + (plan.HasBackup ? "Перед записью Visor сделает копию рядом (.bak-дата)." : "Файла ещё нет: Visor создаст его."), 11.5, wrap: true),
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
            }, "Primary")),
        };
        if (c.Error != null) rows.Add(U.T(c.Error, 12, U.Res("Waiting"), wrap: true));
        foreach (var sub in c.Subscriptions)
        {
            var id = sub.Id;
            rows.Add(U.SettingRow(sub.Name, sub.Url.Length > 60 ? sub.Url[..60] + "…" : sub.Url,
                U.Switch(sub.Visible, v => c.SetVisible(id, v), "Показывать"), U.IconBtn("", () => c.Unsubscribe(id), "Удалить подписку", size: 26)));
        }
        rows.Add(U.SettingRow("Календарь Visor", "События со временем из «Планов». Файл Visor.ics можно открыть в Outlook", U.Btn("Открыть папку", () => U.Open(VisorPaths.SupportDir))));
        rows.Add(U.Btn("Обновить сейчас", () => _ = c.Refresh()).Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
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
                U.T(a.Active ? "Компьютер не засыпает" + (a.Until is { } u ? $" до {u.ToLocalTime():HH:mm}" : ", пока не выключите") : "Компьютер засыпает как обычно", 14, weight: FontWeights.SemiBold),
                U.Muted("Удобно, пока агент работает или идёт загрузка. При закрытой крышке ноутбук всё равно может уснуть: это решает схема питания Windows («Действие при закрытии крышки»).", 11.5, wrap: true),
                a.Active ? U.Btn("Выключить", a.Disable, "Primary").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left) : buttons), 14),
            U.SettingRow("Не гасить экран", "Экран тоже остаётся включённым", U.Switch(AwakeOptions.Display, v =>
            {
                S.Defaults.Set("awake.display", v);
                if (a.Active) a.Enable(a.Until is { } until ? Math.Max(1, (int)(until - DateTimeOffset.UtcNow).TotalSeconds) : 0, v);
            }, "Не гасить экран")),
            U.SettingRow("Схема питания Windows", null, U.Btn("Открыть", () => U.Open("ms-settings:powersleep"))));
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
                }, "Primary"), chat.Keys.Contains(p) ? U.Btn("Убрать ключ", () => chat.RemoveKey(provider)) : null, U.Btn("Создать ключ", () => U.Open(provider.KeyPage()))),
                U.H(8, U.Muted("Модель"), U.Reuse(_chatModel).Width(280), U.Btn("Применить", () =>
                {
                    chat.SetModel(_chatModel.Text, provider);
                    Refresh();
                }))), 10));
        }
        return Section(rows.ToArray());
    }
}
