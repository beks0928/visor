namespace Visor.Core;

/// <summary>Край экрана, к которому прилипла плашка. Free: плашку поставили в любое место экрана, не у края.</summary>
public enum DockEdge { Top, Bottom, Left, Right, Free }

public enum DockAlign { Start, Center, End }

/// <summary>Куда прилипла плашка: край экрана и место вдоль него (слева, по центру, справа; у боковых краёв сверху, по центру, снизу).
/// У свободного места (Free) X и Y — середина плашки в долях рабочей области монитора (0…1).
/// Along — точное место середины плашки вдоль края (0…1), если её поставили не в угол и не по центру: как на Mac,
/// вдоль края плашка стоит там, где её отпустили, а не в одном из трёх мест.</summary>
public readonly record struct IslandDock(DockEdge Edge, DockAlign Align, double X = 0.5, double Y = 0.5, double? Along = null)
{
    public static readonly IslandDock Default = new(DockEdge.Top, DockAlign.Center);

    /// <summary>У края edge, серединой в доле along его длины. Треть края (Align) остаётся для названия места.</summary>
    public static IslandDock At(DockEdge edge, double along)
    {
        var a = Math.Clamp(along, 0, 1);
        return new IslandDock(edge, a < 1.0 / 3 ? DockAlign.Start : a < 2.0 / 3 ? DockAlign.Center : DockAlign.End, Along: a);
    }

    /// <summary>Плашка стоит там, куда её отпустили.</summary>
    public static IslandDock Floating(double x, double y) => new(DockEdge.Free, DockAlign.Center, Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));

    public bool IsFree => Edge == DockEdge.Free;

    public string Key => IsFree
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Free:{X:0.####}:{Y:0.####}")
        : Along is { } along ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Edge}@{along:0.####}")
        : $"{Edge}:{Align}";

    public static IslandDock Parse(string? raw)
    {
        var exact = (raw ?? "").Split('@');
        if (exact.Length == 2 && Enum.TryParse<DockEdge>(exact[0], true, out var side) && Enum.IsDefined(side) && side != DockEdge.Free
            && double.TryParse(exact[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var place)
            && double.IsFinite(place))
            return At(side, place);
        var parts = (raw ?? "").Split(':');
        if (parts.Length == 3 && parts[0].Equals("Free", StringComparison.OrdinalIgnoreCase)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fx)
            && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fy)
            && double.IsFinite(fx) && double.IsFinite(fy))
            return Floating(fx, fy);
        return parts.Length == 2 && Enum.TryParse<DockEdge>(parts[0], true, out var edge) && Enum.TryParse<DockAlign>(parts[1], true, out var align)
            && Enum.IsDefined(edge) && Enum.IsDefined(align) && edge != DockEdge.Free
            ? new IslandDock(edge, align) : Default;
    }

    public string Title => Edge switch
    {
        DockEdge.Free => "там, куда вы её поставили",
        DockEdge.Top => Align switch { DockAlign.Start => "сверху слева", DockAlign.End => "сверху справа", _ => "сверху по центру" },
        DockEdge.Bottom => Align switch { DockAlign.Start => "снизу слева", DockAlign.End => "снизу справа", _ => "снизу по центру" },
        DockEdge.Left => Align switch { DockAlign.Start => "слева сверху", DockAlign.End => "слева снизу", _ => "слева по центру" },
        _ => Align switch { DockAlign.Start => "справа сверху", DockAlign.End => "справа снизу", _ => "справа по центру" },
    };
}

/// <summary>Рабочая область монитора в тех же единицах, что и положение окна.</summary>
public readonly record struct ScreenRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>Положение плашки и раскрытого острова на экране. Чистая геометрия: проверяется тестами.</summary>
public static class Placement
{
    /// <summary>Отступ от угла экрана для плашки у начала или конца края.</summary>
    public const double CornerGap = 24;

    /// <summary>Монитор под точкой; если точка вне всех мониторов, ближайший.</summary>
    public static int ScreenAt(IReadOnlyList<ScreenRect> screens, double x, double y)
    {
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < screens.Count; i++)
        {
            var s = screens[i];
            if (s.Contains(x, y)) return i;
            var dx = Math.Max(Math.Max(s.X - x, 0), x - s.Right);
            var dy = Math.Max(Math.Max(s.Y - y, 0), y - s.Bottom);
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    /// <summary>Ближайший край экрана к точке и треть этого края, в которую она попала. При равенстве побеждает верх.</summary>
    public static IslandDock Snap(ScreenRect screen, double x, double y)
    {
        var top = y - screen.Y;
        var bottom = screen.Bottom - y;
        var left = x - screen.X;
        var right = screen.Right - x;
        var edge = DockEdge.Top;
        var nearest = top;
        if (bottom < nearest) { edge = DockEdge.Bottom; nearest = bottom; }
        if (left < nearest) { edge = DockEdge.Left; nearest = left; }
        if (right < nearest) edge = DockEdge.Right;
        var along = edge is DockEdge.Top or DockEdge.Bottom
            ? (x - screen.X) / Math.Max(screen.Width, 1)
            : (y - screen.Y) / Math.Max(screen.Height, 1);
        var align = along < 1.0 / 3 ? DockAlign.Start : along < 2.0 / 3 ? DockAlign.Center : DockAlign.End;
        return new IslandDock(edge, align);
    }

    private static double Along(DockAlign align, double start, double length, double size, double gap) => align switch
    {
        DockAlign.Start => start + gap,
        DockAlign.End => start + length - size - gap,
        _ => start + (length - size) / 2,
    };

    private static double Clamp(double value, double start, double length, double size) =>
        Math.Max(start, Math.Min(value, start + length - size));

    /// <summary>Ближе этого к краю плашку отпустили — она прилипает к краю.</summary>
    public const double EdgeSnap = 14;
    /// <summary>Ближе этого к середине края — плашка встаёт ровно по центру.</summary>
    public const double CenterMagnet = 24;
    /// <summary>Отпустили у верха по центру — плашка возвращается на место по умолчанию.</summary>
    public const double HomeRadius = 48;

    /// <summary>Куда встаёт плашка, которую отпустили: (cx, cy) — её середина, width×height — её размер.
    /// У верха по центру — домой, вплотную к краю — прилипает к краю и остаётся вдоль него там, где её отпустили
    /// (у середины края — ровно по центру), иначе остаётся ровно там, где её отпустили.</summary>
    public static IslandDock Drop(ScreenRect screen, double cx, double cy, double width, double height)
    {
        var top = cy - height / 2 - screen.Y;
        if (Math.Abs(cx - (screen.X + screen.Width / 2)) <= HomeRadius && top <= HomeRadius / 2) return IslandDock.Default;
        var nearest = Math.Min(Math.Min(top, screen.Bottom - (cy + height / 2)), Math.Min(cx - width / 2 - screen.X, screen.Right - (cx + width / 2)));
        if (nearest <= EdgeSnap)
        {
            var edge = Snap(screen, cx, cy).Edge;
            var horizontal = edge is DockEdge.Top or DockEdge.Bottom;
            var length = Math.Max(horizontal ? screen.Width : screen.Height, 1);
            var along = horizontal ? (cx - screen.X) / length : (cy - screen.Y) / length;
            return Math.Abs(along - 0.5) * length <= CenterMagnet ? new IslandDock(edge, DockAlign.Center) : IslandDock.At(edge, along);
        }
        return IslandDock.Floating((cx - screen.X) / Math.Max(screen.Width, 1), (cy - screen.Y) / Math.Max(screen.Height, 1));
    }

    /// <summary>Левый верхний угол окна размером width×height, прижатого к месту dock. Окно не выходит за экран.
    /// Свободная плашка стоит серединой на своём месте; раскрытый остров (open) открывается от неё: в верхней половине экрана
    /// вниз, в нижней вверх. barHeight — высота свёрнутой плашки.</summary>
    public static (double X, double Y) Position(IslandDock dock, ScreenRect screen, double width, double height, bool open = false, double barHeight = 0)
    {
        double x, y;
        if (dock.IsFree)
        {
            var cx = screen.X + dock.X * screen.Width;
            var cy = screen.Y + dock.Y * screen.Height;
            x = cx - width / 2;
            y = !open ? cy - height / 2 : cy <= screen.Y + screen.Height / 2 ? cy - barHeight / 2 : cy + barHeight / 2 - height;
            return (Clamp(x, screen.X, screen.Width, width), Clamp(y, screen.Y, screen.Height, height));
        }
        switch (dock.Edge)
        {
            case DockEdge.Top:
            case DockEdge.Bottom:
                // Точное место вдоль края: середина окна стоит на нём, раскрытый остров открывается от того же места.
                x = dock.Along is { } ax ? screen.X + ax * screen.Width - width / 2 : Along(dock.Align, screen.X, screen.Width, width, CornerGap);
                y = dock.Edge == DockEdge.Top ? screen.Y : screen.Bottom - height;
                break;
            default:
                x = dock.Edge == DockEdge.Left ? screen.X : screen.Right - width;
                y = dock.Along is { } ay ? screen.Y + ay * screen.Height - height / 2 : Along(dock.Align, screen.Y, screen.Height, height, CornerGap);
                break;
        }
        return (Clamp(x, screen.X, screen.Width, width), Clamp(y, screen.Y, screen.Height, height));
    }

    /// <summary>Скругления углов (левый верхний, правый верхний, правый нижний, левый нижний): сторона у края экрана прямая.</summary>
    public static (double TopLeft, double TopRight, double BottomRight, double BottomLeft) Corners(DockEdge edge, double radius) => edge switch
    {
        DockEdge.Top => (0, 0, radius, radius),
        DockEdge.Bottom => (radius, radius, 0, 0),
        DockEdge.Left => (0, radius, radius, 0),
        DockEdge.Right => (radius, 0, 0, radius),
        // Не у края: скруглены все углы.
        _ => (radius, radius, radius, radius),
    };

    /// <summary>Индекс сохранённого монитора по имени; если его отключили, основной (первый).</summary>
    public static int ScreenByName(IReadOnlyList<string> names, string? saved)
    {
        for (var i = 0; i < names.Count; i++)
            if (string.Equals(names[i], saved, StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }
}
