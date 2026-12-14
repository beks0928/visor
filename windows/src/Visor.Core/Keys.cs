namespace Visor.Core;

public enum MediaSub { Player, Teleprompter, Notes }

/// <summary>Модули со страницы «+» (как IslandModule на Mac): разделы «Dev», наушники и фокус. По умолчанию выключены.</summary>
public enum IslandModule { Ports, GitHub, Vercel, Headphones, Focus }

public static class IslandModules
{
    public static readonly IslandModule[] All = Enum.GetValues<IslandModule>();

    public static string Key(this IslandModule m) => m.ToString().ToLowerInvariant();

    public static string Title(this IslandModule m) => m switch
    {
        IslandModule.Ports => "Порты",
        IslandModule.GitHub => "GitHub",
        IslandModule.Vercel => "Vercel",
        IslandModule.Headphones => "Наушники",
        _ => "Фокус",
    };

    public static string Subtitle(this IslandModule m) => m switch
    {
        IslandModule.Ports => "локальные серверы",
        IslandModule.GitHub => "PR и проверки CI",
        IslandModule.Vercel => "деплои",
        IslandModule.Headphones => "имя и заряд при подключении",
        _ => "напоминание о соцсетях во время помидора, итог дня",
    };

    /// <summary>Раздел «Dev» модуля. null: модуль не про «Dev» (наушники, фокус).</summary>
    public static DevSub? Sub(this IslandModule m) => m switch
    {
        IslandModule.Ports => DevSub.Ports,
        IslandModule.GitHub => DevSub.GitHub,
        IslandModule.Vercel => DevSub.Vercel,
        _ => null,
    };

    /// <summary>Разделы «Dev»: «Система» всегда, остальные по включённым модулям.</summary>
    public static List<DevSub> DevSubs(ISet<IslandModule> enabled) =>
        [DevSub.System, .. All.Where(enabled.Contains).Select(m => m.Sub()).Where(s => s != null).Select(s => s!.Value)];
}

/// <summary>Клавиша без привязки к WPF: раскладка не важна, приложение переводит в неё свой Key.</summary>
public enum IslandKey
{
    Other, Escape, Left, Right, Up, Down, Space, Enter, Backspace, Delete, Comma, Slash, Equal,
    A, L, M, N, P, R, Y, D1, D2, D3, D4, D5, D6, D7, D8, D9,
}

[Flags]
public enum KeyMods { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

/// <summary>Страница поверх вкладок: настройки или «+».</summary>
public enum IslandPageKind { None, Settings, Add }

public enum IslandCommand
{
    None, Swallow, Close, ClosePage, MediaBack,
    SettingsPrev, SettingsNext, TabPrev, TabNext, SelectTab, SubPrev, SubNext,
    ToggleSettings, ToggleAdd, ToggleMute, OpenKeys,
    Allow, Always, Deny, OpenOffer,
    PlayPause, NextTrack, PreviousTrack, SeekForward, SeekBack,
    PrompterToggle, PrompterRewind, PrompterFaster, PrompterSlower,
    TimerMain, TimerReset, TimerLap, StopwatchToggle, StopwatchLap, StopwatchReset,
    ShelfSelectAll, ShelfRemove, ShelfOpen,
}

/// <summary>Что сейчас открыто: от этого зависит, что значит клавиша.</summary>
public sealed record KeyContext(
    IslandPageKind Page,
    IslandTab Tab,
    int VisibleTabs,
    bool KeyboardControl = true,
    bool HasPermission = false,
    bool PermissionAlways = false,
    MediaSub MediaSub = MediaSub.Player,
    bool MediaLayerOpen = false,
    TimeSub TimeSub = TimeSub.Pomodoro,
    bool ShelfHasSelection = false,
    bool HasOffer = false);

public readonly record struct KeyResult(IslandCommand Command, int Number = 0)
{
    public bool Handled => Command != IslandCommand.None;
    public static implicit operator KeyResult(IslandCommand command) => new(command);
}

/// <summary>Клавиатурное управление раскрытым островом (IslandKeys.swift на Mac). Вызывается только для клавиш,
/// которые не взяло поле ввода, поэтому набор текста никогда не превращается в команды. Вместо ⌘ на Windows Ctrl.</summary>
public static class KeyRouter
{
    public static KeyResult Route(IslandKey key, KeyMods mods, bool repeat, KeyContext c)
    {
        var shift = mods.HasFlag(KeyMods.Shift);
        var ctrl = mods.HasFlag(KeyMods.Ctrl);
        var arrow = key is IslandKey.Left or IslandKey.Right or IslandKey.Up or IslandKey.Down;

        // Удерживаемая клавиша повторяется: пробел не должен переключать воспроизведение десять раз подряд.
        if (repeat && !arrow) return key == IslandKey.Other ? IslandCommand.None : IslandCommand.Swallow;

        if (key == IslandKey.Escape)
        {
            // Esc идёт на шаг назад: страница, потом текст песни или обложка, и только потом сам остров.
            if (c.Page != IslandPageKind.None) return IslandCommand.ClosePage;
            return c.Tab == IslandTab.Media && c.MediaLayerOpen ? IslandCommand.MediaBack : IslandCommand.Close;
        }
        if (!c.KeyboardControl || mods.HasFlag(KeyMods.Alt)) return IslandCommand.None;

        // Страница настроек: стрелки листают разделы настроек.
        if (c.Page == IslandPageKind.Settings && key is IslandKey.Left or IslandKey.Right)
            return key == IslandKey.Right ? IslandCommand.SettingsNext : IslandCommand.SettingsPrev;
        if (c.Page != IslandPageKind.None && key == IslandKey.Comma && !ctrl) return IslandCommand.ClosePage;

        // Особые клавиши текущей вкладки идут раньше общих.
        if (c.Page == IslandPageKind.None && TabKey(key, shift, ctrl, c) is { Handled: true } own) return own;

        if (arrow)
        {
            if (c.Page != IslandPageKind.None) return IslandCommand.None;
            if (key is IslandKey.Left or IslandKey.Right) return key == IslandKey.Right ? IslandCommand.TabNext : IslandCommand.TabPrev;
            return c.Tab is IslandTab.Time or IslandTab.Media or IslandTab.Tools or IslandTab.Plans or IslandTab.Dev
                ? (key == IslandKey.Down ? IslandCommand.SubNext : IslandCommand.SubPrev) : IslandCommand.None;
        }
        // Сочетания с Ctrl остаются системе и полям ввода.
        if (ctrl) return IslandCommand.None;
        switch (key)
        {
            case IslandKey.Comma: return IslandCommand.ToggleSettings;
            case IslandKey.Equal: return IslandCommand.ToggleAdd;
            case IslandKey.M: return IslandCommand.ToggleMute;
            case IslandKey.Slash when shift: return IslandCommand.OpenKeys;
            case >= IslandKey.D1 and <= IslandKey.D9:
                var number = key - IslandKey.D1 + 1;
                return number <= c.VisibleTabs ? new KeyResult(IslandCommand.SelectTab, number) : IslandCommand.None;
            default: return IslandCommand.None;
        }
    }

    private static KeyResult TabKey(IslandKey key, bool shift, bool ctrl, KeyContext c)
    {
        switch (c.Tab)
        {
            case IslandTab.Agents:
                if (ctrl) return IslandCommand.None;
                // Карточка новой сессии отвечается в приложении Claude: Enter выводит его вперёд.
                if (!c.HasPermission) return c.HasOffer && key == IslandKey.Enter ? IslandCommand.OpenOffer : IslandCommand.None;
                return key switch
                {
                    IslandKey.Y or IslandKey.Enter => IslandCommand.Allow,
                    IslandKey.A when c.PermissionAlways => IslandCommand.Always,
                    IslandKey.N or IslandKey.Backspace or IslandKey.Delete => IslandCommand.Deny,
                    _ => IslandCommand.None,
                };
            case IslandTab.Media when c.MediaSub == MediaSub.Player:
                return key switch
                {
                    IslandKey.Space when !ctrl => IslandCommand.PlayPause,
                    IslandKey.N when !ctrl => IslandCommand.NextTrack,
                    IslandKey.Right when ctrl => IslandCommand.NextTrack,
                    IslandKey.P when !ctrl => IslandCommand.PreviousTrack,
                    IslandKey.Left when ctrl => IslandCommand.PreviousTrack,
                    // Shift со стрелками перематывает на 10 секунд.
                    IslandKey.Right when shift => IslandCommand.SeekForward,
                    IslandKey.Left when shift => IslandCommand.SeekBack,
                    _ => IslandCommand.None,
                };
            case IslandTab.Media when c.MediaSub == MediaSub.Teleprompter:
                return key switch
                {
                    IslandKey.Space when !ctrl => IslandCommand.PrompterToggle,
                    IslandKey.R when !ctrl => IslandCommand.PrompterRewind,
                    IslandKey.Up when ctrl => IslandCommand.PrompterFaster,
                    IslandKey.Down when ctrl => IslandCommand.PrompterSlower,
                    _ => IslandCommand.None,
                };
            case IslandTab.Time when !ctrl:
                return c.TimeSub switch
                {
                    TimeSub.Pomodoro or TimeSub.Timer => key switch
                    {
                        IslandKey.Space => IslandCommand.TimerMain,
                        IslandKey.R => IslandCommand.TimerReset,
                        IslandKey.L => IslandCommand.TimerLap,
                        _ => IslandCommand.None,
                    },
                    TimeSub.Stopwatch => key switch
                    {
                        IslandKey.Space => IslandCommand.StopwatchToggle,
                        IslandKey.L => IslandCommand.StopwatchLap,
                        IslandKey.R => IslandCommand.StopwatchReset,
                        _ => IslandCommand.None,
                    },
                    _ => IslandCommand.None,
                };
            case IslandTab.Shelf:
                return key switch
                {
                    IslandKey.A when ctrl => IslandCommand.ShelfSelectAll,
                    IslandKey.Delete or IslandKey.Backspace when !ctrl => IslandCommand.ShelfRemove,
                    IslandKey.Enter when c.ShelfHasSelection && !ctrl => IslandCommand.ShelfOpen,
                    _ => IslandCommand.None,
                };
            default:
                return IslandCommand.None;
        }
    }

    /// <summary>Следующий или предыдущий элемент по кругу.</summary>
    public static T Cycle<T>(IReadOnlyList<T> all, T current, int step)
    {
        var index = -1;
        for (var i = 0; i < all.Count; i++)
            if (EqualityComparer<T>.Default.Equals(all[i], current)) index = i;
        return index < 0 || all.Count == 0 ? current : all[((index + step) % all.Count + all.Count) % all.Count];
    }
}

/// <summary>Памятка «Все клавиши» (Shift+/): раздел настроек «Клавиши».</summary>
public static class KeyHelp
{
    public static readonly (string Title, (string Keys, string Text)[] Items)[] Groups =
    [
        ("Везде",
        [
            ("← →", "соседняя вкладка"), ("↑ ↓", "раздел внутри вкладки"), ("1 … 9", "вкладка по номеру"),
            ("Esc", "закрыть страницу или свернуть остров"), (",", "настройки"), ("=", "вкладки и модули"),
            ("M", "звук вкл/выкл"), ("?", "эта памятка"),
        ]),
        ("Агенты, когда ждут ответа", [("Y  или  Enter", "разрешить"), ("A", "всегда разрешать (Claude Code)"), ("N  или  Backspace", "запретить")]),
        ("Медиа: плеер",
        [
            ("Пробел", "пауза и воспроизведение"), ("N  или  Ctrl+→", "следующий трек"), ("P  или  Ctrl+←", "предыдущий трек"),
            ("Shift+←  Shift+→", "перемотка на 10 секунд"), ("Esc", "закрыть текст песни или обложку"),
        ]),
        ("Медиа: телесуфлёр", [("Пробел", "старт и пауза"), ("R", "в начало"), ("Ctrl+↑  Ctrl+↓", "скорость")]),
        ("Время", [("Пробел", "старт, пауза, продолжить"), ("R", "сброс"), ("L", "круг на секундомере")]),
        ("Инструменты", [("Enter", "скопировать ответ"), ("Ctrl+Enter", "перевести текст")]),
        ("Полка", [("Ctrl+A", "выбрать всё"), ("Delete", "удалить выбранное"), ("Enter", "открыть выбранный файл")]),
    ];
}
