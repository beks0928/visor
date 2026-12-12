namespace Visor.Core;

/// <summary>Модуль «Наушники» (по умолчанию выключен), как HeadphonesWatch на Mac: когда подключаются Bluetooth-наушники,
/// остров на несколько секунд показывает их имя и заряд.</summary>
public static class HeadphoneRules
{
    /// <summary>Наушники, которых не было в прошлый раз: о них и сообщаем.</summary>
    public static List<string> Appeared(IReadOnlySet<string> previous, IReadOnlySet<string> current) =>
        current.Where(n => !previous.Contains(n)).Order(StringComparer.Ordinal).ToList();

    /// <summary>«AirPods Pro · 85%». Без данных о заряде только имя.</summary>
    public static string Text(string name, int? battery) => battery is { } b and >= 0 and <= 100 ? $"{name} · {b}%" : name;
}
