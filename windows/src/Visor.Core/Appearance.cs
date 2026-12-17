using System.Globalization;

namespace Visor.Core;

public enum IslandSize { Compact, Normal, Large }

/// <summary>Фон острова: тёмное «стекло» (как было), чистый чёрный или свой цвет.</summary>
public enum IslandBackground { Glass, Black, Custom }

/// <summary>Раздел «Оформление»: цвет акцента, фон, прозрачность, размер, место плашки. Всё применяется сразу и сохраняется.</summary>
public sealed class Appearance
{
    public const int MinOpacity = 40;
    public const int MaxOpacity = 100;
    public const string DefaultAccent = "#FFFFFF";
    public const string DefaultCustomBackground = "#1B2233";

    public static readonly (string Name, string Hex)[] Accents =
    [
        ("Белый", "#FFFFFF"), ("Синий", "#70B0FF"), ("Зелёный", "#5ED499"), ("Янтарный", "#FFB554"),
        ("Красный", "#FF6B6B"), ("Фиолетовый", "#B18CFF"), ("Розовый", "#FF8FC7"),
    ];

    private readonly Defaults _d;

    public Appearance(Defaults defaults)
    {
        _d = defaults;
        Accent = NormalizeHex(_d.String("look.accent")) ?? DefaultAccent;
        Background = Enum.TryParse<IslandBackground>(_d.String("look.background"), true, out var b) && Enum.IsDefined(b) ? b : IslandBackground.Glass;
        CustomBackground = NormalizeHex(_d.String("look.customBackground")) ?? DefaultCustomBackground;
        Opacity = ClampOpacity(_d.Int("look.opacity") ?? MaxOpacity);
        Size = Enum.TryParse<IslandSize>(_d.String("look.size"), true, out var s) && Enum.IsDefined(s) ? s : IslandSize.Normal;
        Dock = IslandDock.Parse(_d.String("dock.place"));
        DockScreen = _d.String("dock.screen");
    }

    public event Action? Changed;

    public string Accent { get; private set; }
    public IslandBackground Background { get; private set; }
    public string CustomBackground { get; private set; }
    /// <summary>Непрозрачность фона плашки и раскрытого острова в процентах, 40–100.</summary>
    public int Opacity { get; private set; }
    public IslandSize Size { get; private set; }
    public IslandDock Dock { get; private set; }
    /// <summary>Имя монитора, на котором оставили плашку (\\.\DISPLAY2). null: основной.</summary>
    public string? DockScreen { get; private set; }

    public double Scale => Size switch { IslandSize.Compact => 0.88, IslandSize.Large => 1.14, _ => 1 };

    public bool AccentIsPreset => Accents.Any(a => a.Hex == Accent);

    public static int ClampOpacity(int value) => Math.Clamp(value, MinOpacity, MaxOpacity);

    /// <summary>Возвращает false, если строка не цвет: настройка тогда не меняется.</summary>
    public bool SetAccent(string hex)
    {
        if (NormalizeHex(hex) is not { } clean) return false;
        Accent = clean;
        _d.Set("look.accent", clean);
        Changed?.Invoke();
        return true;
    }

    public void SetBackground(IslandBackground value)
    {
        Background = value;
        _d.Set("look.background", value.ToString());
        Changed?.Invoke();
    }

    public bool SetCustomBackground(string hex)
    {
        if (NormalizeHex(hex) is not { } clean) return false;
        CustomBackground = clean;
        Background = IslandBackground.Custom;
        _d.Set("look.customBackground", clean);
        _d.Set("look.background", Background.ToString());
        Changed?.Invoke();
        return true;
    }

    public void SetOpacity(int percent)
    {
        var value = ClampOpacity(percent);
        if (value == Opacity) return;
        Opacity = value;
        _d.Set("look.opacity", value);
        Changed?.Invoke();
    }

    public void SetSize(IslandSize value)
    {
        Size = value;
        _d.Set("look.size", value.ToString());
        Changed?.Invoke();
    }

    public void SetDock(IslandDock dock, string? screen)
    {
        Dock = dock;
        DockScreen = screen;
        _d.Set("dock.place", dock.Key);
        _d.Set("dock.screen", screen);
        Changed?.Invoke();
    }

    public void ResetDock() => SetDock(IslandDock.Default, null);

    public bool DockIsDefault => Dock == IslandDock.Default && DockScreen == null;

    /// <summary>«abc», «#AABBCC», «aabbcc» → «#AABBCC». Не цвет → null.</summary>
    public static string? NormalizeHex(string? input)
    {
        var text = (input ?? "").Trim().TrimStart('#');
        if (text.Length == 3) text = string.Concat(text.Select(c => $"{c}{c}"));
        if (text.Length != 6 || !text.All(Uri.IsHexDigit)) return null;
        return "#" + text.ToUpperInvariant();
    }

    public static (int R, int G, int B) Rgb(string hex)
    {
        var clean = NormalizeHex(hex) ?? "#000000";
        int Part(int at) => int.Parse(clean.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (Part(1), Part(3), Part(5));
    }

    /// <summary>Светлый ли цвет: на светлом акценте текст кнопки чёрный, на тёмном белый.</summary>
    public static bool IsLight(string hex)
    {
        var (r, g, b) = Rgb(hex);
        return (0.299 * r + 0.587 * g + 0.114 * b) / 255 > 0.6;
    }

    /// <summary>Цвета фона раскрытого острова от края экрана вглубь: у края, переход, основной. Без альфа-канала.</summary>
    public (string Edge, string Middle, string Base) PanelColors => Background switch
    {
        IslandBackground.Black => ("#000000", "#000000", "#0B0B0C"),
        IslandBackground.Custom => (Darker(CustomBackground, 0.45), Darker(CustomBackground, 0.75), CustomBackground),
        // Нейтральный тёмный, как стекло острова на Mac поверх рабочего стола (там выходит #181716–#1F1F1E).
        // Раньше здесь был сине-серый #212633 из заглушки для снимков, и остров на Windows выглядел синим.
        _ => ("#000000", "#0B0B0B", "#1A1A1A"),
    };

    /// <summary>Цвет свёрнутой плашки.</summary>
    public string BarColor => Background == IslandBackground.Custom ? Darker(CustomBackground, 0.45) : "#000000";

    public static string Darker(string hex, double factor)
    {
        var (r, g, b) = Rgb(hex);
        return $"#{(int)(r * factor):X2}{(int)(g * factor):X2}{(int)(b * factor):X2}";
    }

    /// <summary>«#RRGGBB» с непрозрачностью percent → «#AARRGGBB». scale дополнительно ослабляет (у стекла основной слой 98 %).</summary>
    public static string WithAlpha(string hex, int percent, double scale = 1)
    {
        var alpha = (int)Math.Round(255 * Math.Clamp(percent, 0, 100) / 100.0 * scale);
        return "#" + alpha.ToString("X2", CultureInfo.InvariantCulture) + (NormalizeHex(hex) ?? "#000000")[1..];
    }
}

/// <summary>Вопросы первого запуска.</summary>
public static class FirstRun
{
    public const string AutostartAskedKey = "autostart.asked";

    /// <summary>Один раз после установки автозапуск включается сам, как на Mac: без него Visor не появляется после
    /// перезагрузки, а вопрос в острове легко пропустить. Только у Visor из своей папки (не из архива или «Загрузок»)
    /// и только если раньше не решали. Выключенный вручную потом остаётся выключенным.</summary>
    public static bool ShouldEnableAutostart(Defaults defaults, bool enabled, bool installed) =>
        installed && !enabled && defaults.Bool(AutostartAskedKey) != true;

    public static void MarkAutostartAsked(Defaults defaults) => defaults.Set(AutostartAskedKey, true);
}

/// <summary>Где живёт Visor. Скачанный Visor.exe, запущенный из «Загрузок», с Рабочего стола или прямо из архива,
/// переезжает в свою папку (как после install.ps1): иначе автозапуск указывал бы на файл, который потом удаляют,
/// и после перезагрузки Visor не появлялся.</summary>
public static class InstallRules
{
    public const string ExeName = "Visor.exe";

    /// <summary>%LOCALAPPDATA%\Programs\Visor, туда же ставит install.ps1.</summary>
    public static string Dir(string localAppData) => Path.Combine(localAppData, "Programs", "Visor");

    private static string Norm(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static bool IsInside(string path, string dir)
    {
        var full = Norm(path);
        var root = Norm(dir);
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
               || string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Запущен из временного места: переехать. Из своей папки и из любой другой (переносная установка,
    /// сборка разработчика) не переезжает.</summary>
    public static bool ShouldMove(string exe, string installDir, IEnumerable<string> transientDirs) =>
        !IsInside(exe, installDir) && transientDirs.Any(d => !string.IsNullOrEmpty(d) && IsInside(exe, d));

    /// <summary>Значение в автозапуске для этого файла.</summary>
    public static string RunValue(string exe) => $"\"{exe}\"";

    /// <summary>Автозапуск включён, но ведёт не на этот Visor (его переместили или запускали из архива): поправить.</summary>
    public static bool NeedsRepair(string? runValue, string exe) =>
        runValue != null && !string.Equals(runValue.Trim().Trim('"'), exe, StringComparison.OrdinalIgnoreCase);
}
