namespace Visor.Core;

/// <summary>Значки острова, нарисованные на сетке 24×24: те же образы, что у значков Mac-версии (дом, облачко, часы,
/// список дел, буфер, «+/−», лоток, «&lt;/&gt;», нота, кнопки плеера). Шрифт значков Windows рисует их иначе, и остров
/// на Windows выглядел другой программой. Каждый значок — слои: контур (линия толщиной 1,8 со скруглёнными концами)
/// или заливка. Запись путей строгая (команда, затем числа через пробел): её одинаково читают WPF и проверка в тестах.</summary>
public static class IconShapes
{
    public const double Grid = 24;
    public const double Stroke = 1.8;

    public static readonly IReadOnlyDictionary<string, (string Data, bool Fill)[]> All = new Dictionary<string, (string Data, bool Fill)[]>
    {
        ["house"] = [("M 3.4 11.4 L 12 4.1 L 20.6 11.4", false), ("M 5.6 9.9 V 18.7 A 1.3 1.3 0 0 0 6.9 20 H 9.9 V 14.6 H 14.1 V 20 H 17.1 A 1.3 1.3 0 0 0 18.4 18.7 V 9.9", false)],
        ["bubble"] = [("M 6.4 4.6 H 17.6 A 3 3 0 0 1 20.6 7.6 V 13.8 A 3 3 0 0 1 17.6 16.8 H 11.2 L 7.3 20 C 6.8 20.4 6.1 20.1 6.1 19.4 V 16.8 A 3 3 0 0 1 3.4 13.8 V 7.6 A 3 3 0 0 1 6.4 4.6 Z", false)],
        ["clock"] = [("M 20.4 12 A 8.4 8.4 0 1 1 3.6 12 A 8.4 8.4 0 1 1 20.4 12 Z", false), ("M 12 7.2 V 12 L 15.3 14.1", false)],
        ["checklist"] = [("M 3.6 6.4 L 5.3 8.1 L 8.2 4.8", false), ("M 11.4 6.4 H 20.4", false), ("M 3.6 12.4 L 5.3 14.1 L 8.2 10.8", false), ("M 11.4 12.4 H 20.4", false), ("M 7.9 18.4 A 2 2 0 1 1 3.9 18.4 A 2 2 0 1 1 7.9 18.4 Z", false), ("M 11.4 18.4 H 20.4", false)],
        ["clipboard"] = [("M 8.6 5 H 7 A 2 2 0 0 0 5 7 V 18.6 A 2 2 0 0 0 7 20.6 H 9.6", false), ("M 15.4 5 H 17 A 2 2 0 0 1 19 7 V 8.4", false), ("M 9.6 3.4 H 14.4 A 1 1 0 0 1 15.4 4.4 V 5.6 A 1 1 0 0 1 14.4 6.6 H 9.6 A 1 1 0 0 1 8.6 5.6 V 4.4 A 1 1 0 0 1 9.6 3.4 Z", false), ("M 13.4 11.2 H 18.8 A 1.6 1.6 0 0 1 20.4 12.8 V 19.4 A 1.6 1.6 0 0 1 18.8 21 H 13.4 A 1.6 1.6 0 0 1 11.8 19.4 V 12.8 A 1.6 1.6 0 0 1 13.4 11.2 Z", false)],
        ["plusminus"] = [("M 3.8 8 H 10.2", false), ("M 7 4.8 V 11.2", false), ("M 17.2 4.2 L 6.8 19.8", false), ("M 13.8 16.6 H 20.2", false)],
        ["tray"] = [("M 3.4 13.6 L 6 6.2 A 1.6 1.6 0 0 1 7.5 5.2 H 16.5 A 1.6 1.6 0 0 1 18 6.2 L 20.6 13.6 V 17.6 A 1.6 1.6 0 0 1 19 19.2 H 5 A 1.6 1.6 0 0 1 3.4 17.6 Z", false), ("M 3.4 13.6 H 8.4 C 8.4 15.6 10 16.6 12 16.6 C 14 16.6 15.6 15.6 15.6 13.6 H 20.6", false)],
        ["code"] = [("M 7.8 7.4 L 3.2 12 L 7.8 16.6", false), ("M 16.2 7.4 L 20.8 12 L 16.2 16.6", false), ("M 14 4.8 L 10 19.2", false)],
        ["note"] = [("M 11.2 17.7 A 3.3 2.7 0 1 1 4.6 17.7 A 3.3 2.7 0 1 1 11.2 17.7 Z", true), ("M 9.4 17.7 V 5.4 C 9.4 4.8 9.8 4.3 10.4 4.1 L 17.5 2.3 C 18.3 2.1 19 2.7 19 3.5 V 6.4 C 19 7 18.6 7.5 18 7.6 L 11.2 9.4 V 17.7 Z", true)],
        // Две ноты под ребром для знака Apple Music: те же числа, что в BeamedNote на Mac.
        ["notes"] = [("M 10.2 18 A 3.2 2.6 0 1 1 3.8 18 A 3.2 2.6 0 1 1 10.2 18 Z", true), ("M 20.4 15.6 A 3.2 2.6 0 1 1 14 15.6 A 3.2 2.6 0 1 1 20.4 15.6 Z", true),
            ("M 8.4 18 V 6.9 C 8.4 6.2 8.9 5.6 9.6 5.4 L 19 3 C 19.7 2.8 20.4 3.3 20.4 4.1 V 15.6 H 18.6 V 8.2 L 10.2 10.4 V 18 Z", true)],
        ["plus"] = [("M 12 4.8 V 19.2", false), ("M 4.8 12 H 19.2", false)],
        // Плейлисты: три строки и нота, как music.note.list на Mac.
        ["playlist"] = [("M 3.4 6 H 14.2", false), ("M 3.4 11 H 14.2", false), ("M 3.4 16 H 9.8", false),
            ("M 18.4 17.6 V 5.4 L 21.2 6.6", false), ("M 18.6 17.6 A 2.4 2 0 1 1 13.8 17.6 A 2.4 2 0 1 1 18.6 17.6 Z", true)],
        // «Где играет»: телефон с волнами по бокам, как iphone.radiowaves.left.and.right на Mac.
        ["devices"] = [("M 10.4 3.6 H 13.6 A 1.8 1.8 0 0 1 15.4 5.4 V 18.6 A 1.8 1.8 0 0 1 13.6 20.4 H 10.4 A 1.8 1.8 0 0 1 8.6 18.6 V 5.4 A 1.8 1.8 0 0 1 10.4 3.6 Z", false),
            ("M 11.2 6.2 H 12.8", false), ("M 5.9 8.6 A 5 5 0 0 0 5.9 15.4", false), ("M 3.2 6.4 A 7.6 7.6 0 0 0 3.2 17.6", false),
            ("M 18.1 8.6 A 5 5 0 0 1 18.1 15.4", false), ("M 20.8 6.4 A 7.6 7.6 0 0 1 20.8 17.6", false)],
        // Облако для знака SoundCloud: сплошное, как cloud.fill на Mac.
        ["cloud"] = [("M 7.2 18.6 A 4.2 4.2 0 0 1 6.6 10.3 A 5.4 5.4 0 0 1 17 9.4 A 4.6 4.6 0 0 1 17.2 18.6 Z", true)],
        ["backward"] = [("M 11.6 6.3 V 17.7 C 11.6 18.5 10.7 18.9 10.1 18.4 L 2.9 12.8 A 1 1 0 0 1 2.9 11.2 L 10.1 5.6 C 10.7 5.1 11.6 5.5 11.6 6.3 Z", true), ("M 21.4 6.3 V 17.7 C 21.4 18.5 20.5 18.9 19.9 18.4 L 12.7 12.8 A 1 1 0 0 1 12.7 11.2 L 19.9 5.6 C 20.5 5.1 21.4 5.5 21.4 6.3 Z", true)],
        ["forward"] = [("M 12.4 6.3 V 17.7 C 12.4 18.5 13.3 18.9 13.9 18.4 L 21.1 12.8 A 1 1 0 0 0 21.1 11.2 L 13.9 5.6 C 13.3 5.1 12.4 5.5 12.4 6.3 Z", true), ("M 2.6 6.3 V 17.7 C 2.6 18.5 3.5 18.9 4.1 18.4 L 11.3 12.8 A 1 1 0 0 0 11.3 11.2 L 4.1 5.6 C 3.5 5.1 2.6 5.5 2.6 6.3 Z", true)],
        ["play"] = [("M 7 4.9 V 19.1 C 7 20.1 8.1 20.7 8.9 20.1 L 19.6 13 A 1.2 1.2 0 0 0 19.6 11 L 8.9 3.9 C 8.1 3.3 7 3.9 7 4.9 Z", true)],
        ["pause"] = [("M 6.9 4.4 H 9.3 A 1.3 1.3 0 0 1 10.6 5.7 V 18.3 A 1.3 1.3 0 0 1 9.3 19.6 H 6.9 A 1.3 1.3 0 0 1 5.6 18.3 V 5.7 A 1.3 1.3 0 0 1 6.9 4.4 Z", true), ("M 14.7 4.4 H 17.1 A 1.3 1.3 0 0 1 18.4 5.7 V 18.3 A 1.3 1.3 0 0 1 17.1 19.6 H 14.7 A 1.3 1.3 0 0 1 13.4 18.3 V 5.7 A 1.3 1.3 0 0 1 14.7 4.4 Z", true)],
        ["lyrics"] = [("M 6.4 4.6 H 17.6 A 3 3 0 0 1 20.6 7.6 V 13.8 A 3 3 0 0 1 17.6 16.8 H 11.2 L 7.3 20 C 6.8 20.4 6.1 20.1 6.1 19.4 V 16.8 A 3 3 0 0 1 3.4 13.8 V 7.6 A 3 3 0 0 1 6.4 4.6 Z", false), ("M 10.9 9.7 A 1.5 1.5 0 1 1 7.9 9.7 A 1.5 1.5 0 1 1 10.9 9.7 Z", true), ("M 10.9 9.7 C 10.9 11.4 10.2 12.5 8.9 13", false), ("M 16.1 9.7 A 1.5 1.5 0 1 1 13.1 9.7 A 1.5 1.5 0 1 1 16.1 9.7 Z", true), ("M 16.1 9.7 C 16.1 11.4 15.4 12.5 14.1 13", false)],
        ["fullscreen"] = [("M 5.2 5 H 18.8 A 2.2 2.2 0 0 1 21 7.2 V 16.8 A 2.2 2.2 0 0 1 18.8 19 H 5.2 A 2.2 2.2 0 0 1 3 16.8 V 7.2 A 2.2 2.2 0 0 1 5.2 5 Z", false), ("M 6.9 7.9 H 17.1 A 0.9 0.9 0 0 1 18 8.8 V 15.2 A 0.9 0.9 0 0 1 17.1 16.1 H 6.9 A 0.9 0.9 0 0 1 6 15.2 V 8.8 A 0.9 0.9 0 0 1 6.9 7.9 Z", true)],
    };

    public static bool Has(string name) => All.ContainsKey(name);

    /// <summary>Значок вкладки острова.</summary>
    public static string Icon(this IslandTab tab) => tab switch
    {
        IslandTab.Agents => "house",
        IslandTab.Chat => "bubble",
        IslandTab.Time => "clock",
        IslandTab.Plans => "checklist",
        IslandTab.Clipboard => "clipboard",
        IslandTab.Tools => "plusminus",
        IslandTab.Shelf => "tray",
        IslandTab.Dev => "code",
        _ => "note",
    };

    /// <summary>Путь записан строго: буква команды и ровно столько чисел, сколько ей положено, всё через один пробел.</summary>
    public static bool IsStrict(string data)
    {
        var tokens = data.Split(' ');
        var i = 0;
        if (tokens.Length == 0 || tokens[0] != "M") return false;
        while (i < tokens.Length)
        {
            var count = tokens[i] switch { "M" or "L" => 2, "H" or "V" => 1, "C" => 6, "A" => 7, "Z" => 0, _ => -1 };
            if (count < 0) return false;
            for (var n = 1; n <= count; n++)
                if (i + n >= tokens.Length || !double.TryParse(tokens[i + n], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) return false;
            // У дуги пятое и шестое числа — флаги 0 или 1.
            if (tokens[i] == "A" && (tokens[i + 4] is not ("0" or "1") || tokens[i + 5] is not ("0" or "1"))) return false;
            i += count + 1;
        }
        return true;
    }
}
