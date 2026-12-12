using System.Globalization;
using System.Text;

namespace Visor.Core;

/// <summary>Калькулятор «Инструментов»: «12*(3+4)», «15% от 84 000», «корень из 16», «2 в степени 10», «5 умножить на 6»,
/// «5000 со скидкой 20%», «сколько процентов 30 от 200», «sin 30», «2pi», «5!», «1 млн / 8».
/// Ответ даётся только на выражение: одно число, дата или телефон ответа не получают. Перенос MathEngine.swift.</summary>
public static class MathEngine
{
    public readonly record struct Answer(double Value, bool IsPercent = false);

    private static string[]? M(string pattern, string text) => Rx.Match(pattern, text);
    private static double Round(double x) => Math.Round(x, MidpointRounding.AwayFromZero);

    public static Answer? Evaluate(string input)
    {
        var text = input.ToLowerInvariant().Replace('ё', 'е');
        foreach (var space in new[] { " ", " ", "\t" }) text = text.Replace(space, " ");
        text = text.Trim();
        void Replace(string pattern, string with) => text = Rx.Replace(text, pattern, with);
        if (text.Length > 300) return null;
        Replace(@"^(?:(?:а|ну|подскажи|скажи|пожалуйста)\s+)+", "");
        Replace(@"(?:\s*(?:=\s*\??|\?+|равно|сколько\s+будет|это\s+сколько|сколько\s+это|сколько|будет|пж|плиз|плз|пожалуйста))+$", "");
        if (text.Length == 0 || LooksLikeNotMath(text)) return null;
        // «84,000» это 84 тысячи только в английском запросе: в нём есть латинские буквы и нет русских.
        var english = text.Any(Text.IsAsciiLetter) && !text.Any(Text.IsCyrillicLower);
        double? Number(string source) => Compute(source, english)?.Value;

        const string pw = @"(?:процентов|процента|процентах|проценты|процент|%)";
        {
            var m = M($@"^(?:сколько\s+{pw}|какой\s+процент)\s+(?:составляет\s+)?(.+?)\s+(?:от|из)\s+(.+)$", text)
                    ?? M($@"^(.+?)\s+(?:это\s+)?сколько\s+{pw}\s+(?:от|из)\s+(.+)$", text)
                    ?? M($@"^(.+?)\s+(?:из|от)\s+(.+?)\s+в\s+{pw}$", text);
            if (m != null && Number(m[1]) is { } part && Number(m[2]) is { } whole && whole != 0) return new Answer(part / whole * 100, true);
        }
        {
            var m = M($@"^(.+?)\s+(?:[а-я]+\s+)?(?:от|из)\s+(.+?)\s+(?:это\s+)?сколько\s+{pw}$", text)
                    ?? M($@"^(.+?)\s+[а-я]+\s+(?:из|от)\s+(.+?)\s+в\s+{pw}$", text)
                    ?? M(@"^процент\s+(.+?)\s+от\s+(.+)$", text);
            if (m != null && Number(m[1]) is { } part && Number(m[2]) is { } whole && whole != 0) return new Answer(part / whole * 100, true);
        }
        {
            var m = M($@"^(?:[а-я]+\s+)?с\s+(.+?)\s+до\s+(.+?)\s+(?:(?:на\s+)?сколько\s+{pw}|в\s+{pw})$", text)
                    ?? M($@"^(.+?)\s+до\s+(.+?)\s+в\s+{pw}$", text)
                    ?? M($@"^разница\s+между\s+(.+?)\s+и\s+(.+?)\s+в\s+{pw}$", text);
            if (m != null && Number(m[1]) is { } a && Number(m[2]) is { } b && a != 0) return new Answer((b - a) / a * 100, true);
        }
        if (M($@"^(.+?)\s+(больше|меньше)\s+(.+?)\s+на\s+сколько\s+{pw}$", text) is { } m1 && Number(m1[1]) is { } a1 && Number(m1[3]) is { } b1 && b1 != 0)
            return new Answer(Math.Abs(a1 - b1) / b1 * 100, true);
        if (M(@"^во\s+сколько\s+раз\s+(.+?)\s+(больше|меньше)(?:\s+чем)?\s+(.+)$", text) is { } m2 && Number(m2[1]) is { } a2 && Number(m2[3]) is { } b2 && a2 != 0 && b2 != 0)
            return new Answer(m2[2] == "больше" ? a2 / b2 : b2 / a2);
        if (M(@"^на\s+сколько\s+(.+?)\s+(?:больше|меньше)(?:\s+чем)?\s+(.+)$", text) is { } m3 && Number(m3[1]) is { } a3 && Number(m3[2]) is { } b3)
            return new Answer(Math.Abs(a3 - b3));
        if (M($@"^(.+?)\s+в\s+{pw}$", text) is { } m4 && Number(m4[1]) is { } v4) return new Answer(v4 * 100, true);
        if (M($@"^на\s+сколько\s+{pw}\s+(.+?)\s+(больше|меньше)(?:\s+чем)?\s+(.+)$", text) is { } m5 && Number(m5[1]) is { } a5 && Number(m5[3]) is { } b5 && a5 != 0 && b5 != 0)
            return new Answer(m5[2] == "больше" ? (a5 - b5) / b5 * 100 : (b5 - a5) / b5 * 100, true);
        if (M($@"^было\s+(.+?)\s+стало\s+(.+?)(?:\s+сколько\s+{pw})?$", text) is { } m6 && Number(m6[1]) is { } a6 && Number(m6[2]) is { } b6 && a6 != 0)
            return new Answer((b6 - a6) / a6 * 100, true);
        if (M(@"^(.+?)\s+это\s+(.+?)\s*(?:%|процент\w*)\s+от\s+(?:чего|какого\s+числа|скольки)$", text) is { } m7 && Number(m7[1]) is { } a7 && Number(m7[2]) is { } p7 && p7 != 0)
            return new Answer(a7 / p7 * 100);

        // Вводные слова: «сколько будет 2+2», «посчитай 15*4», “what is 2+2”.
        Replace(@"^(?:(?:сколько\s+будет|сколько\s+это|сколько\s+составляет|сколько|посчитай|посчитать|вычисли|вычислить|чему\s+равно|чему\s+равен|найти|найди|реши|пожалуйста|число|what\s+is|what's|calculate|calc|compute|=)\s*)+", "");
        if (text.Length == 0) return null;

        // Скидки, наценки, НДС, чаевые. P это число процентов.
        const string p = @"(\d[\d\s.,]*?)\s*(?:%|процент\w*)";
        Func<double, double, double> minus = (x, q) => x * (1 - q / 100), plus = (x, q) => x * (1 + q / 100), share = (x, q) => x * q / 100;
        (string Pattern, Func<double, double, double> Formula, bool BaseFirst)[] rules =
        [
            ($@"^(.+?)\s+со\s+скидкой\s+(?:в\s+)?{p}$", minus, true),
            ($@"^(?:цена\s+)?(.+?)\s+скидк\w*\s+{p}$", minus, true),
            ($@"^(.+?)\s*-\s*{p}\s+скидк\w*$", minus, true),
            ($@"^скидк\w*\s+{p}\s+(?:на|от|с)\s+(.+)$", minus, false),
            ($@"^{p}\s+скидк\w*\s+(?:на|от|с)\s+(.+)$", minus, false),
            ($@"^наценк\w*\s+{p}\s+(?:на|к|от)\s+(.+)$", plus, false),
            ($@"^(.+?)\s+с\s+наценкой\s+(?:в\s+)?{p}$", plus, true),
            ($@"^чаевые\s+{p}\s+(?:от|с|на)\s+(.+)$", share, false),
            ($@"^(.+?)\s*\+\s*чаевые\s+{p}$", plus, true),
            ($@"^выделить\s+ндс\s+{p}\s+из\s+(.+)$", (x, q) => x - x / (1 + q / 100), false),
            ($@"^ндс\s+{p}\s+(?:от|с|на)\s+(.+)$", share, false),
            ($@"^(.+?)\s*\+\s*ндс\s+{p}$", plus, true),
            ($@"^(.+?)\s*\+\s*{p}\s+ндс$", plus, true),
            ($@"^(.+?)\s+без\s+ндс\s+{p}$", (x, q) => x / (1 + q / 100), true),
            ($@"^увеличить\s+(.+?)\s+на\s+{p}$", plus, true),
            ($@"^уменьшить\s+(.+?)\s+на\s+{p}$", minus, true),
            ($@"^прибавить\s+{p}\s+к\s+(.+)$", plus, false),
            ($@"^вычесть\s+{p}\s+из\s+(.+)$", minus, false),
            ($@"^(?:число\s+)?(.+?)\s+увелич\w+\s+на\s+{p}$", plus, true),
            ($@"^(?:число\s+)?(.+?)\s+уменьш\w+\s+на\s+{p}$", minus, true),
            ($@"^цена\s+(.+?)\s+минус\s+{p}$", minus, true),
            ($@"^(.+?)\s+с\s+(?:учетом\s+)?ндс\s+{p}$", plus, true),
            ($@"^{p}\s+ндс\s+(?:от|с)\s+(.+)$", share, false),
            ($@"^(.+?)\s*\+?\s*наценк\w*\s+{p}$", plus, true),
            ($@"^скидк\w*\s+{p}\s+(\d.*)$", minus, false),
            ($@"^{p}\s+скидк\w*\s+(\d.*)$", minus, false),
            ($@"^ндс\s+{p}\s+(\d.*)$", share, false),
            ($@"^наценк\w*\s+{p}\s+(\d.*)$", plus, false),
        ];
        if (M(@"^(.+?)\s+со\s+скидкой\s+(\d+(?:[.,]\d+)?)$", text) is { } ms && Number(ms[1]) is { } xs && Number(ms[2]) is { } ps)
            return new Answer(xs * (1 - ps / 100));
        foreach (var (pattern, formula, baseFirst) in rules)
        {
            if (M(pattern, text) is not { } m || Number(baseFirst ? m[1] : m[2]) is not { } x || Number(baseFirst ? m[2] : m[1]) is not { } percent) continue;
            return new Answer(formula(x, percent));
        }

        // Доли.
        (string, double)[] shares = [("половина", 0.5), ("треть", 1.0 / 3), ("четверть", 0.25), ("две трети", 2.0 / 3), ("три четверти", 0.75)];
        foreach (var (word, part) in shares)
            if (M($@"^{word}\s+(?:от\s+)?(.+)$", text) is { } m && Number(m[1]) is { } x) return new Answer(x * part);

        // Списки чисел: среднее, сумма, произведение, НОД, НОК.
        const string listHead = @"среднее\s+арифметическое|среднее\s+значение|средний\s+балл|среднее|average|avg|mean|сумма|sum|произведение|разность|частное|наибольший\s+общий\s+делитель|наименьшее\s+общее\s+кратное|нод|нок|gcd|lcm";
        if (M($@"^({listHead})\s*\(?\s*(?:чисел\s+)?(.+?)\)?$", text) is { } ml)
        {
            var head = ml[1];
            var numeric = head is "нод" or "нок" or "gcd" or "lcm" || head.StartsWith("наи");
            var parts = (numeric ? ml[2].Replace(",", " ") : ml[2]).Replace(" и ", " ").Split([' ', ';'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim(',')).Where(s => s.Length > 0).ToList();
            var values = parts.Select(s => Num.Parse(s.Replace(',', '.'))).Where(v => v != null).Select(v => v!.Value).ToList();
            if (values.Count >= 2 && values.Count == parts.Count)
            {
                var total = values.Sum();
                if (head.StartsWith("сред") || head is "average" or "avg" or "mean") return new Answer(total / values.Count);
                if (head is "сумма" or "sum") return new Answer(total);
                if (head == "произведение") return new Answer(values.Aggregate(1.0, (a, b) => a * b));
                if (head == "разность" && values.Count == 2) return new Answer(values[0] - values[1]);
                if (head == "частное" && values.Count == 2 && values[1] != 0) return new Answer(values[0] / values[1]);
                if (Parser.Common(head.StartsWith("наиб") || head is "нод" or "gcd" ? "gcd" : "lcm", values) is { } common) return new Answer(common);
            }
            else if (head is "сумма" or "sum" && Number(ml[2]) is { } single) return new Answer(single);
        }
        // «5 штук по 2000», «3 раза по 4», «по 2000 5 штук».
        if (M(@"^(\d+)\s+(?:[а-яa-z]+\s+)?по\s+(\d.*)$", text) is { } mp && Number(mp[1]) is { } count && Number(mp[2]) is { } each) return new Answer(count * each);
        if (M(@"^по\s+(\d.*?)\s+(\d+)\s*(?:штук\w*|шт\.?|раз\w*)?$", text) is { } mp2 && Number(mp2[1]) is { } each2 && Number(mp2[2]) is { } count2) return new Answer(count2 * each2);
        if ((M(@"^остаток\s+(?:от\s+)?(?:деления\s+)?(.+?)\s+на\s+(.+)$", text) ?? M(@"^(.+?)\s+по\s+модулю\s+(.+)$", text)) is { } mm
            && Number(mm[1]) is { } am && Number(mm[2]) is { } bm && bm != 0) return new Answer(am % bm);
        if (M(@"^целая\s+часть\s+(?:от\s+)?(.+)$", text) is { } mi && Number(mi[1]) is { } xi) return new Answer(Math.Truncate(xi));
        if (M(@"^округли(?:ть)?\s+(.+?)(?:\s+до\s+(?:(\d+)\s+знак\w*|(десятых|сотых|тысячных|целых|десятков|сотен|тысяч)))?$", text) is { } mr && Number(mr[1]) is { } xr)
        {
            double places = mr[2].Length > 0 ? Num.Parse(mr[2]) ?? 0 : mr[3] switch
            {
                "десятых" => 1, "сотых" => 2, "тысячных" => 3, "целых" => 0, "десятков" => -1, "сотен" => -2, "тысяч" => -3, _ => 0,
            };
            var scale = Math.Pow(10, places);
            return new Answer(Round(xr * scale) / scale);
        }
        if (M(@"^(\d+\s*/\s*\d+)\s+от\s+(.+)$", text) is { } mf && Number(mf[1]) is { } fr && Number(mf[2]) is { } xf) return new Answer(fr * xf);
        if (M(@"^умножь\s+(.+?)\s+на\s+(.+)$", text) is { } mu && Number(mu[1]) is { } au && Number(mu[2]) is { } bu) return new Answer(au * bu);
        if (M(@"^раздели\s+(.+?)\s+на\s+(.+)$", text) is { } md && Number(md[1]) is { } ad && Number(md[2]) is { } bd && bd != 0) return new Answer(ad / bd);
        if (M(@"^корень\s+(\d+|[а-я]+)(?:-?[а-я]{1,2})?\s+степени\s+из\s+(.+)$", text) is { } mk
            && (Num.Parse(mk[1]) ?? (Ordinals.TryGetValue(mk[1], out var o) ? o : null)) is { } nk && nk != 0 && Number(mk[2]) is { } xk)
            return new Answer(Math.Pow(xk, 1 / nk));
        if (M(@"^квадрат\s+(?:числа\s+)?(.+)$", text) is { } mq && Number(mq[1]) is { } xq) return new Answer(xq * xq);
        if (M(@"^куб\s+(?:числа\s+)?(.+)$", text) is { } mc && Number(mc[1]) is { } xc) return new Answer(xc * xc * xc);
        if (Compute(text, english) is not { } result || !result.Used) return null;
        return new Answer(result.Value);
    }

    private static readonly Dictionary<string, double> Ordinals = new()
    {
        ["первой"] = 1, ["второй"] = 2, ["третьей"] = 3, ["четвертой"] = 4, ["пятой"] = 5, ["шестой"] = 6, ["седьмой"] = 7,
        ["восьмой"] = 8, ["девятой"] = 9, ["десятой"] = 10,
    };

    /// <summary>Выражение со словами: «5 умножить на 6», «2 в степени 10», «корень из 16».</summary>
    private static (double Value, bool Used)? Compute(string source, bool english)
    {
        var text = source;
        void Replace(string pattern, string with) => text = Rx.Replace(text, pattern, with);
        Replace(@"\s*градус[а-я]*", "");
        foreach (var (pattern, name) in new[]
                 {
                     ("арксинус", "asin "), ("арккосинус", "acos "), ("арктангенс", "atan "), ("arcsin", "asin"), ("arccos", "acos"),
                     ("arctg", "atan"), ("arctan", "atan"), ("косинус", "cos "), ("синус", "sin "), ("котангенс", "ctg "),
                     ("тангенс", "tg "), (@"натуральный\s+логарифм", "ln "), (@"десятичный\s+логарифм", "lg "), (@"двоичный\s+логарифм", "log2 "),
                 })
            Replace(pattern, name);
        Replace(@"(?:логарифм|лог|log)\s+по\s+основанию\s+(\S+)\s+(?:от\s+)?(\S+)", "log($2; $1)");
        Replace(@"(?:логарифм|лог|log)\s+(\S+)\s+по\s+основанию\s+(\S+)", "log($1; $2)");
        Replace(@"log_(\d+)\s*\(?([\d.,]+)\)?", "log($2; $1)");
        Replace("логарифм", "lg ");
        Replace(@"модуль\s+(?:числа\s+|от\s+)?", "abs ");
        Replace(@"факториал\s+(?:числа\s+)?(\d+)", "$1!");
        Replace(@"(\d+)\s+факториал", "$1!");
        Replace(@"\s+пополам", "/2");
        foreach (var (word, digit) in new[] { ("дважды", "2*"), ("трижды", "3*"), ("четырежды", "4*"), ("пятью", "5*"), ("шестью", "6*"), ("семью", "7*"), ("восемью", "8*"), ("девятью", "9*") })
            Replace($@"(?<![а-я]){word}\s+", digit);
        foreach (var (word, digit) in new[] { ("один", "1"), ("два", "2"), ("три", "3"), ("четыре", "4"), ("пять", "5"), ("шесть", "6"), ("семь", "7"), ("восемь", "8"), ("девять", "9"), ("десять", "10") })
            Replace($@"(?<![а-я]){word}(?![а-я])", digit);
        Replace(@"(\d+)\s+раза?\s+по\s+", "$1*");
        Replace(@"\s*(?:умножить|умноженное|помножить|умножаем)\s+на\s*", "*");
        Replace(@"\s*умножить\s+(?=\d)", "*");
        Replace(@"\s*(?:разделить|делить|поделить|деленное|разделенное|делим|поделим)\s+на\s*", "/");
        Replace(@"(\d)\s+:\s+(?=\d)", "$1/");
        Replace(@"(?<![\d:])(\d{3,}|2[4-9]|[3-9]\d):(?=\d+(?![\d:]))", "$1/");
        Replace(@"\s*//\s*", " div ");
        foreach (var (word, ordinal) in Ordinals)
        {
            Replace($@"\s*во?\s+минус\s+{word}\s+степени", $"^(-{ordinal})");
            Replace($@"\s*во?\s+{word}\s+степени", $"^{ordinal}");
        }
        Replace(@"\s*во?\s+минус\s+(\d+)(?:-?[а-я]{1,2})?\s+степени", "^(-$1)");
        Replace(@"\s*в\s+степени\s+(\d+\s*/\s*\d+)", "^($1)");
        Replace(@"корень\s+квадратный(?:\s+из)?\s*", "sqrt ");
        Replace(@"корень\s+кубический(?:\s+из)?\s*", "cbrt ");
        Replace(@"(\d)\s+корн(?:я|ей)\s+из\s*", "$1*sqrt ");
        Replace(@"\s+(?:плюс|plus|прибавить)\s+", "+");
        Replace(@"\s+(?:минус|minus|отнять|вычесть)\s+", "-");
        Replace(@"\s+(?:times|multiplied\s+by)\s+", "*");
        Replace(@"\s+divided\s+by\s+", "/");
        Replace(@"\s*в\s+квадрате", "^2");
        Replace(@"\s*в\s+кубе", "^3");
        Replace(@"\s*во?\s+(-?\d+)(?:-?[а-я]{1,2})?\s+степени", "^$1");
        Replace(@"\s*в\s+степени\s*", "^");
        Replace(@"кубический\s+корень(?:\s+из)?\s*", "cbrt ");
        Replace(@"(?:квадратный\s+)?корень(?:\s+из)?\s*", "sqrt ");
        Replace(@"(\d)\s*(?:процентов|процента|процент|проц\.?|percent)(?![a-zа-я])", "$1%");
        Replace(@"(?<![a-zа-я])пи(?![a-zа-я])", "pi");
        Replace(@"(?<=[\d)])(?<!(?<![\d.,])0)\s*[xх]\s*(?=[\d(])", "*");
        foreach (var (from, to) in new[]
                 {
                     ("²", "^2"), ("³", "^3"), ("√", "sqrt "), ("∛", "cbrt "), ("π", "pi"), ("×", "*"), ("·", "*"), ("⋅", "*"), ("•", "*"),
                     ("÷", "/"), ("**", "^"), ("−", "-"), ("–", "-"), ("—", "-"), ("[", "("), ("]", ")"), ("{", "("), ("}", ")"),
                 })
            text = text.Replace(from, to);
        var parser = new Parser(text, english);
        if (parser.Parse() is not { } value || !double.IsFinite(value)) return null;
        // Шум двоичной арифметики: 0.1 + 0.2 - 0.3 это ноль, а не 5,55·10⁻¹⁷.
        var tidy = Math.Abs(value) < 1e9 ? Num.Parse(Num.G12(value)) ?? value : value;
        return (Math.Abs(tidy) < 1e-13 && Math.Abs(value) < 1e-13 ? 0 : tidy, parser.Used);
    }

    /// <summary>Даты, телефоны и диапазоны выглядят как примеры, но ими не являются.</summary>
    private static bool LooksLikeNotMath(string text)
    {
        bool Has(string pattern) => Rx.Has(pattern, text);
        if (Has(@"^\d{1,4}([-/.])\d{1,2}\1\d{1,4}$")) return true;
        if (Has(@"^\d{1,2}\.\d{1,2}\s*-\s*\d{1,2}\.\d{1,2}$")) return true;
        if (Has(@"^(1[89]|20)\d\d\s*[-/]\s*(1[89]|20)\d\d$")) return true;
        var digits = text.Count(char.IsDigit);
        if (digits >= 10 && Has(@"^\+?[\d\s()-]+$") && (text.StartsWith('+') || text.Count(c => c == '-') >= 2)) return true;
        if (M(@"^(\d+)-(\d+)%?$", text) is { } m && Num.Parse(m[1]) is { } a && Num.Parse(m[2]) is { } b && a < b) return true;
        if (Has(@"^(1[89]|20)\d\d\s*-\s*\d{1,2}$") || Has(@"^\d{1,2}/(1[89]|20)\d\d$")) return true;
        if (text == "24/7") return true;
        if (M(@"^(\d+)/(\d+)$", text) is { } m2 && m2[1] == m2[2]) return true;
        return false;
    }

    // Разбор выражения

    private sealed class Parser(string text, bool english)
    {
        private readonly record struct Val(double Value, bool Percent = false);

        private readonly string _c = text;
        private int _pos;
        private int _piCount;
        private int _depth;
        private bool _listArguments;
        private bool _insideFunction;

        /// <summary>Было действие, функция, константа или запись в другой системе счисления: иначе это просто число.</summary>
        public bool Used { get; private set; }

        public double? Parse()
        {
            if (Expr() is not { } value) return null;
            Skip();
            return _pos == _c.Length ? value.Value : null;
        }

        private void Skip() { while (_pos < _c.Length && _c[_pos] == ' ') _pos++; }
        private char? Peek(int offset = 0) => _pos + offset < _c.Length ? _c[_pos + offset] : null;

        private bool Accept(char ch)
        {
            Skip();
            if (Peek() != ch) return false;
            _pos++;
            return true;
        }

        private string? AcceptWord(params string[] words)
        {
            Skip();
            foreach (var word in words)
            {
                if (_pos + word.Length > _c.Length || string.CompareOrdinal(_c, _pos, word, 0, word.Length) != 0) continue;
                if (Peek(word.Length) is { } next && char.IsLetter(next)) continue;
                _pos += word.Length;
                return word;
            }
            return null;
        }

        private Val? Expr()
        {
            if (Term() is not { } left) return null;
            while (true)
            {
                bool plus;
                if (Accept('+')) plus = true;
                else if (Accept('-')) plus = false;
                else break;
                if (Term() is not { } right) return null;
                Used = true;
                if (left.Percent && right.Percent) left = new Val(plus ? left.Value + right.Value : left.Value - right.Value, true);
                else
                {
                    // «84000 + 15%» это прибавить 15% от 84000.
                    var amount = right.Percent ? left.Value * right.Value : right.Value;
                    left = new Val(plus ? left.Value + amount : left.Value - amount);
                }
            }
            return left;
        }

        private Val? Term()
        {
            if (Unary() is not { } left) return null;
            while (true)
            {
                Skip();
                if (left.Percent && AcceptWord("от", "of", "из") != null)
                {
                    AcceptWord("суммы", "числа", "стоимости", "цены");
                    if (Unary() is not { } r) return null;
                    left = new Val(left.Value * r.Value);
                }
                else if (Accept('*'))
                {
                    if (Unary() is not { } r) return null;
                    left = new Val(left.Value * r.Value);
                }
                else if (Accept('/'))
                {
                    if (Unary() is not { } r || r.Value == 0) return null;
                    left = new Val(left.Value / r.Value);
                }
                else if (AcceptWord("mod") != null || AcceptModulo())
                {
                    if (Unary() is not { } r || r.Value == 0) return null;
                    left = new Val(left.Value % r.Value);
                }
                else if (AcceptWord("div") != null)
                {
                    if (Unary() is not { } r || r.Value == 0) return null;
                    left = new Val(Math.Truncate(left.Value / r.Value));
                }
                else if (Peek() is { } next && (next == '(' || StartsKnownName()))
                {
                    if (Unary() is not { } r) return null;
                    left = new Val(left.Value * r.Value);
                }
                else break;
                Used = true;
            }
            return left;
        }

        /// <summary>«10 % 3» это остаток от деления: знак процента, после которого сразу идёт число.</summary>
        private bool AcceptModulo()
        {
            Skip();
            if (Peek() != '%') return false;
            var ahead = _pos + 1;
            while (ahead < _c.Length && _c[ahead] == ' ') ahead++;
            if (ahead >= _c.Length || !(char.IsDigit(_c[ahead]) || _c[ahead] == '(')) return false;
            _pos++;
            return true;
        }

        private Val? Unary()
        {
            _depth++;
            try
            {
                if (_depth >= 200) return null;
                if (Accept('-'))
                {
                    if (Unary() is not { } v) return null;
                    return new Val(-v.Value, v.Percent);
                }
                return Power();
            }
            finally { _depth--; }
        }

        private Val? Power()
        {
            if (Postfix() is not { } b) return null;
            if (Accept('^'))
            {
                if (Unary() is not { } e) return null;
                Used = true;
                return new Val(Math.Pow(b.Value, e.Value));
            }
            return b;
        }

        private Val? Postfix()
        {
            if (Primary() is not { } value) return null;
            while (true)
            {
                Skip();
                if (Peek() == '°') { _pos++; continue; }
                if (Peek() == '!')
                {
                    if (value.Value < 0 || value.Value > 170 || value.Value != Round(value.Value)) return null;
                    _pos++;
                    var f = 1.0;
                    for (var i = 2; i <= (int)value.Value; i++) f *= i;
                    value = new Val(f);
                    Used = true;
                }
                else if (Peek() == '%')
                {
                    var ahead = _pos + 1;
                    while (ahead < _c.Length && _c[ahead] == ' ') ahead++;
                    if (ahead < _c.Length && (char.IsDigit(_c[ahead]) || _c[ahead] == '(')) break;
                    _pos++;
                    value = new Val(value.Value / 100, true);
                }
                else break;
            }
            return value;
        }

        private static readonly HashSet<string> Functions =
            ["sqrt", "cbrt", "sin", "cos", "tg", "tan", "ctg", "cot", "ln", "log", "lg", "log10", "log2", "abs", "exp", "round", "floor", "ceil", "min", "max", "asin", "acos", "atan", "gcd", "lcm"];

        private static readonly HashSet<string> ListFunctions = ["min", "max", "gcd", "lcm"];

        /// <summary>НОД и НОК целых чисел.</summary>
        public static double? Common(string name, List<double> values)
        {
            if (values.Count < 2 || !values.All(v => v == Round(v) && Math.Abs(v) < 1e15 && v != 0)) return null;
            static long Gcd(long a, long b) => b == 0 ? Math.Abs(a) : Gcd(b, a % b);
            var numbers = values.Select(v => (long)v).ToList();
            if (name == "gcd") return numbers.Skip(1).Aggregate(numbers[0], Gcd);
            var result = Math.Abs(numbers[0]);
            foreach (var value in numbers.Skip(1))
            {
                try { result = checked(result * Math.Abs(value)) / Gcd(result, value); }
                catch (OverflowException) { return null; }
            }
            return result;
        }

        private string Name(int start)
        {
            var end = start;
            while (end < _c.Length && Text.IsAsciiLetter(_c[end])) end++;
            if (end > start && _c[start..end] == "log") while (end < _c.Length && char.IsDigit(_c[end])) end++;
            return _c[start..end];
        }

        private bool StartsKnownName()
        {
            var word = Name(_pos);
            return Functions.Contains(word) || word is "pi" or "e";
        }

        private Val? Primary()
        {
            Skip();
            if (Peek() is not { } first) return null;
            if (first == '(')
            {
                _pos++;
                if (Expr() is not { } inner) return null;
                Skip();
                // Незакрытая скобка в конце строки считается закрытой.
                if (Peek() == ')') _pos++;
                else if (_pos < _c.Length) return null;
                return new Val(inner.Value);
            }
            if (first == '|')
            {
                _pos++;
                if (Expr() is not { } inner || !Accept('|')) return null;
                Used = true;
                return new Val(Math.Abs(inner.Value));
            }
            if (char.IsLetter(first))
            {
                var word = Name(_pos);
                if (word is "pi" or "e")
                {
                    _pos += word.Length;
                    Used = true;
                    if (word == "pi") _piCount++;
                    return new Val(word == "pi" ? Math.PI : Math.E);
                }
                if (!Functions.Contains(word)) return null;
                _pos += word.Length;
                Used = true;
                var arguments = new List<double>();
                var piBefore = _piCount;
                Skip();
                if (Peek() == '(')
                {
                    _pos++;
                    var wasList = _listArguments;
                    var wasInside = _insideFunction;
                    _listArguments = ListFunctions.Contains(word);
                    _insideFunction = true;
                    try
                    {
                        do
                        {
                            if (Expr() is not { } argument) return null;
                            arguments.Add(argument.Value);
                            Skip();
                        } while (Accept(';') || AcceptArgumentComma());
                        Skip();
                        if (Peek() == ')') _pos++;
                        else if (_pos < _c.Length) return null;
                    }
                    finally
                    {
                        _listArguments = wasList;
                        _insideFunction = wasInside;
                    }
                }
                else
                {
                    // «sin 30», «sqrt 16 + 1»: аргумент без скобок это ближайшее число. Дробь входит целиком.
                    if (Unary() is not { } argument) return null;
                    while (true)
                    {
                        Skip();
                        if (Peek() != '/' || Peek(1) is not { } next || !char.IsDigit(next)) break;
                        _pos++;
                        if (Number() is not { } divisor || divisor == 0) return null;
                        argument = new Val(argument.Value / divisor);
                    }
                    arguments.Add(argument.Value);
                }
                if (Apply(word, arguments, _piCount > piBefore) is not { } result || !double.IsFinite(result)) return null;
                return new Val(result);
            }
            return Number() is { } n ? new Val(n) : null;
        }

        /// <summary>Запятая с пробелом после неё разделяет аргументы: «round(2.567, 2)». Без пробела это дробная часть.</summary>
        private bool AcceptArgumentComma()
        {
            if (Peek() != ',' || !(Peek(1) == ' ' || _listArguments)) return false;
            _pos++;
            return true;
        }

        /// <summary>Школьная тригонометрия: углы в градусах. Если в аргументе есть пи, то в радианах.</summary>
        private static double? Apply(string name, List<double> a, bool radians)
        {
            if (a.Count == 0) return null;
            var x = a[0];
            var limit = name is "round" or "log" ? 2 : ListFunctions.Contains(name) ? int.MaxValue : 1;
            if (a.Count > limit) return null;
            static double R(double v) => Round(v * 1e12) / 1e12;
            var angle = radians ? x : x * Math.PI / 180;
            return name switch
            {
                "sqrt" => x < 0 ? null : Math.Sqrt(x),
                "cbrt" => Math.Cbrt(x),
                "sin" => R(Math.Sin(angle)),
                "cos" => R(Math.Cos(angle)),
                "tg" or "tan" => Math.Abs(Math.Cos(angle)) < 1e-12 ? null : R(Math.Tan(angle)),
                "ctg" or "cot" => Math.Abs(Math.Sin(angle)) < 1e-12 ? null : R(1 / Math.Tan(angle)),
                "asin" => Math.Abs(x) > 1 ? null : R(Math.Asin(x) * 180 / Math.PI),
                "acos" => Math.Abs(x) > 1 ? null : R(Math.Acos(x) * 180 / Math.PI),
                "atan" => R(Math.Atan(x) * 180 / Math.PI),
                "gcd" or "lcm" => Common(name, a),
                "ln" => x <= 0 ? null : Math.Log(x),
                "log" when a.Count == 2 => x <= 0 || a[1] <= 0 || a[1] == 1 ? null : R(Math.Log(x) / Math.Log(a[1])),
                "log" or "lg" or "log10" => x <= 0 ? null : R(Math.Log10(x)),
                "log2" => x <= 0 ? null : R(Math.Log2(x)),
                "abs" => Math.Abs(x),
                "exp" => Math.Exp(x),
                "round" => Round(x * Math.Pow(10, a.Count > 1 ? a[1] : 0)) / Math.Pow(10, a.Count > 1 ? a[1] : 0),
                "floor" => Math.Floor(x),
                "ceil" => Math.Ceiling(x),
                "min" => a.Min(),
                "max" => a.Max(),
                _ => null,
            };
        }

        private bool IsDigit(int index) => index < _c.Length && Text.IsAsciiDigit(_c[index]);

        /// <summary>Число: «84 000», «1,5», «.5», «1,000,000», «1e6», «0xFF», «0b1010», «2к», «5 тыс», «1,5 млн».</summary>
        private double? Number()
        {
            if (Peek() is not { } first) return null;
            if (first == '0' && Peek(1) is { } kind && "xbo".Contains(kind))
            {
                var radix = kind == 'x' ? 16 : kind == 'b' ? 2 : 8;
                var e = _pos + 2;
                while (e < _c.Length && (Uri.IsHexDigit(_c[e]) || char.IsDigit(_c[e]))) e++;
                if (e <= _pos + 2) return null;
                try
                {
                    var v = Convert.ToInt64(_c[(_pos + 2)..e], radix);
                    _pos = e;
                    Used = true;
                    return v;
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException) { return null; }
            }
            var digits = new StringBuilder();
            var end = _pos;
            while (end < _c.Length && Text.IsAsciiDigit(_c[end])) digits.Append(_c[end++]);
            // «84 000», «1 000 000»: группы ровно по три цифры.
            if (digits.Length is > 0 and <= 3)
            {
                while (end < _c.Length && _c[end] == ' ' && IsDigit(end + 1) && IsDigit(end + 2) && IsDigit(end + 3) && !IsDigit(end + 4))
                {
                    digits.Append(_c, end + 1, 3);
                    end += 4;
                }
            }
            // «1,000,000» всегда тысячи; «84,000» тысячи только в английском запросе.
            if (digits.Length is > 0 and <= 3 && end < _c.Length && _c[end] == ',')
            {
                var groups = 0;
                var scan = end;
                var grouped = new StringBuilder(digits.ToString());
                while (scan < _c.Length && _c[scan] == ',' && IsDigit(scan + 1) && IsDigit(scan + 2) && IsDigit(scan + 3) && !IsDigit(scan + 4))
                {
                    grouped.Append(_c, scan + 1, 3);
                    scan += 4;
                    groups++;
                }
                if (digits.ToString() != "0" && !_listArguments && !_insideFunction && (groups >= 2 || groups == 1 && english))
                {
                    digits = grouped;
                    end = scan;
                }
            }
            if (end < _c.Length && (_c[end] == '.' || _c[end] == ',' && !_listArguments) && IsDigit(end + 1))
            {
                digits.Append('.');
                end++;
                while (IsDigit(end)) digits.Append(_c[end++]);
            }
            if (digits.Length == 0 || digits.ToString() == ".") return null;
            if (end < _c.Length && _c[end] == 'e')
            {
                var scan = end + 1;
                if (scan < _c.Length && _c[scan] is '-' or '+') scan++;
                if (IsDigit(scan))
                {
                    while (IsDigit(scan)) scan++;
                    if (!(scan < _c.Length && char.IsLetter(_c[scan])))
                    {
                        digits.Append(_c, end, scan - end);
                        end = scan;
                        Used = true;
                    }
                }
            }
            if (Num.Parse(digits.ToString()) is not { } value) return null;
            _pos = end;
            (string, double)[] suffixes = [("миллиард", 1e9), ("млрд", 1e9), ("миллион", 1e6), ("млн", 1e6), ("тысяч", 1e3), ("тыс", 1e3), ("к", 1e3), ("k", 1e3)];
            var at = _pos;
            while (at < _c.Length && _c[at] == ' ') at++;
            foreach (var (suffix, factor) in suffixes)
            {
                if (at + suffix.Length > _c.Length || string.CompareOrdinal(_c, at, suffix, 0, suffix.Length) != 0) continue;
                if (suffix.Length == 1 && at != _pos) continue;
                var after = at + suffix.Length;
                if (suffix.Length > 3) while (after < _c.Length && char.IsLetter(_c[after])) after++;
                if (after < _c.Length && _c[after] == '.') after++;
                if (after < _c.Length && char.IsLetter(_c[after])) continue;
                value *= factor;
                _pos = after;
                break;
            }
            return value;
        }
    }

    /// <summary>Ответ калькулятора: до 8 знаков после запятой, степень десяти у очень больших и очень малых.</summary>
    public static string Format(double value)
    {
        var size = Math.Abs(value);
        if (size == 0) return "0";
        if (size >= 1e16 || size < 1e-8) return UnitsEngine.Scientific(value, 6);
        return Num.Local(value, 8);
    }
}
