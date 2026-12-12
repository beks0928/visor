using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

// l10n: язык выбирается в коде — русские слова здесь словарь разбора, надписей почти нет.
namespace Visor.Core;

public enum ToolsSub { Line, Translate }

public enum ToolKind { Math, Percent, Units, Currency }

public sealed record CurrencyPair(string From, string To, double Amount)
{
    public string Key => From + ">" + To;
}

/// <summary>Результат строки ввода: что показать и что скопировать.</summary>
public sealed record ToolResult(ToolKind Kind, string Headline, string Value, string? Detail = null, List<string>? Extras = null, CurrencyPair? Pair = null);

/// <summary>Курсы валют: сколько единиц валюты в одном долларе США.</summary>
public sealed record RateTable(Dictionary<string, double> PerUSD, DateTimeOffset Updated)
{
    /// <summary>Снимок на 31.10.2026: на нём приложение работает, пока нет сети и нет свежего кеша.</summary>
    public static readonly RateTable BuiltIn = new(new Dictionary<string, double>
    {
        ["USD"] = 1, ["EUR"] = 0.8956, ["KZT"] = 453.3469, ["RUB"] = 80.4089, ["GBP"] = 0.7471, ["CNY"] = 6.6696, ["JPY"] = 157.4944,
        ["TRY"] = 49.9539, ["KRW"] = 1334.5069, ["AED"] = 3.6725, ["UAH"] = 45.4013, ["CHF"] = 0.8245, ["INR"] = 95.0736,
        ["PLN"] = 3.9411, ["UZS"] = 11994.6415, ["CAD"] = 1.3966, ["AUD"] = 1.4223, ["GEL"] = 2.5963, ["KGS"] = 87.46,
    }, DateTimeOffset.FromUnixTimeSeconds(1_793_404_951));
}

/// <summary>Калькулятор, проценты, единицы и валюты в одной строке: «310$ в тенге», «15% от 84 000», «5 миль в км». Перенос ToolsEngine.swift.</summary>
public static class ToolsEngine
{
    public static ToolResult? Evaluate(string text, RateTable rates, string defaultCurrency)
    {
        var input = text.Trim();
        if (input.Length == 0 || input.Length > 300) return null;
        // Единицы идут первыми: «фунты в кг» это вес, а «100 фунтов в рубли» уже валюта.
        if (Units(input) is { } units) return units;
        if (UnitsEngine.StartsWithUnit(input)) return null;
        if (Currency(input, rates, defaultCurrency) is { } money) return money;
        return Math(input);
    }

    private static int MoneyDigits(double v) => System.Math.Abs(v) >= 1000 ? 0 : System.Math.Abs(v) >= 1 ? 2 : 4;

    public static ToolResult? Math(string input)
    {
        if (MathEngine.Evaluate(input) is not { } answer) return null;
        if (answer.IsPercent)
        {
            var p = Num.Local(answer.Value, 4) + " %";
            return new ToolResult(ToolKind.Percent, "= " + p, p);
        }
        var text = MathEngine.Format(answer.Value);
        var percent = input.Contains('%') || input.ToLowerInvariant().Contains("процент");
        return new ToolResult(percent ? ToolKind.Percent : ToolKind.Math, "= " + text, text);
    }

    public static ToolResult? Units(string input)
    {
        if (UnitsEngine.Convert(input) is not { } found) return null;
        var text = UnitsEngine.Text(found.Result, found.To);
        string? detail = found.From.Ratio(found.To) is { } ratio ? $"1 {found.From.Shown} = {UnitsEngine.Format(ratio)} {found.To.Shown}" : null;
        return new ToolResult(ToolKind.Units, $"{UnitsEngine.Text(found.Amount, found.From)} = {text}", text, detail);
    }

    // Валюты

    private static readonly Dictionary<string, string> Symbols = new()
    {
        ["USD"] = "$", ["EUR"] = "€", ["KZT"] = "₸", ["RUB"] = "₽", ["GBP"] = "£", ["TRY"] = "₺", ["UAH"] = "₴", ["INR"] = "₹", ["KRW"] = "₩",
    };

    private static readonly Dictionary<string, string> SymbolCodes = new()
    {
        ["$"] = "USD", ["€"] = "EUR", ["₸"] = "KZT", ["₽"] = "RUB", ["£"] = "GBP", ["¥"] = "JPY", ["₺"] = "TRY", ["₩"] = "KRW", ["₴"] = "UAH", ["₹"] = "INR",
    };

    private static readonly (string Code, HashSet<string> Exact, string[] Stems)[] CurrencyWords =
    [
        ("USD", ["usd", "dollar", "dollars", "buck", "bucks", "долл", "дол"], ["доллар", "долар", "бакс"]),
        ("EUR", ["eur", "евро", "euro", "euros"], []),
        ("KZT", ["kzt", "тенге", "теңге", "тг", "тнг", "tenge"], []),
        ("RUB", ["rub", "rur", "руб", "ruble", "rubles", "rouble", "roubles"], ["рубл"]),
        ("GBP", ["gbp", "pound", "pounds"], ["фунт", "стерлинг"]),
        ("CNY", ["cny", "rmb", "yuan"], ["юан"]),
        ("JPY", ["jpy", "yen", "yens"], ["иен", "йен"]),
        ("TRY", ["lira", "liras"], ["лир"]),
        ("KRW", ["krw", "won", "вон", "вона", "воны", "вону", "воне", "вонах", "вонам"], []),
        ("AED", ["aed", "dirham", "dirhams"], ["дирхам"]),
        ("UAH", ["uah", "hryvnia", "hryvnias", "гривен", "грн"], ["гривн"]),
        ("CHF", ["chf", "franc", "francs"], ["франк"]),
        ("INR", ["inr", "rupee", "rupees"], ["рупи"]),
        ("PLN", ["pln", "zloty", "zlotys"], ["злот"]),
        ("UZS", ["uzs"], ["сум"]),
        ("CAD", ["cad"], []), ("AUD", ["aud"], []),
        ("GEL", ["gel", "лари", "lari"], []),
        ("KGS", ["kgs", "som"], ["сом"]),
    ];

    private static readonly HashSet<string> MoneyEndings =
    [
        "", "а", "у", "е", "ы", "и", "ь", "я", "ю", "й", "ов", "ев", "ей", "ам", "ям", "ах", "ях", "ом", "ем", "ой", "ами", "ями",
        "ый", "ых", "ого", "ым", "ые", "ию", "ия", "ий", "ии",
    ];

    private enum MoneyForm { Unknown, Subject, Single, Counted }

    private static (string Code, MoneyForm Form)? CurrencyCode(string word)
    {
        foreach (var (code, exact, stems) in CurrencyWords)
        {
            if (exact.Contains(word))
            {
                var english = word.All(c => c < 128) && word.Length > 3 && word is not ("tenge" or "yuan" or "zloty" or "lari" or "hryvnia" or "euro");
                return (code, english ? (word.EndsWith('s') ? MoneyForm.Counted : MoneyForm.Subject) : MoneyForm.Unknown);
            }
            foreach (var stem in stems)
            {
                if (!word.StartsWith(stem, StringComparison.Ordinal)) continue;
                var ending = word[stem.Length..];
                if (!MoneyEndings.Contains(ending)) continue;
                return (code, ending is "" or "ь" ? MoneyForm.Subject : ending == "е" ? MoneyForm.Single : MoneyForm.Counted);
            }
        }
        return null;
    }

    private enum T { Number, Currency, Separator, Noise, Adjective, Math, Unknown }

    private sealed record Tok(T Kind, double Value = 0, string Code = "", bool Symbol = false, MoneyForm Form = MoneyForm.Unknown, string Word = "")
    {
        public bool Is(T kind) => Kind == kind;
    }

    private static readonly HashSet<string> MoneySeparators = ["в", "во", "на", "to", "in", "into", "к"];

    private static readonly HashSet<string> MoneyNoise =
    [
        "сколько", "будет", "это", "стоит", "стоят", "курс", "курса", "курсу", "по", "перевести", "переведи", "конвертировать", "convert", "rate",
        "price", "цена", "сегодня", "сейчас", "примерно", "равно", "what", "is", "how", "much", "many", "are", "the", "a", "of", "for", "за", "а", "и",
        "сша", "us", "американских", "американский", "российских", "российский", "казахстанских", "узбекских", "узбекский", "киргизских",
        "кыргызских", "турецких", "китайских", "японских", "швейцарских", "индийских", "польских", "грузинских", "украинских",
        "какой", "какая", "у", "почем", "чему", "равен", "из", "ну", "подскажи", "скажи", "пожалуйста", "пж",
    ];

    private static readonly HashSet<string> MoneyMath =
        ["от", "плюс", "минус", "plus", "minus", "times", "x", "х", "умножить", "разделить", "делить", "поделить", "процентов", "процента", "процент"];

    private static readonly HashSet<string> CodeLookalikes =
        ["all", "top", "cup", "mad", "pen", "bob", "cop", "sos", "mop", "lak", "try", "ron", "bam", "dop", "the", "for"];

    private const string MoneyNumber = @"(?:\d{1,3}(?:[  ]\d{3})+(?!\d)|\d+)(?:[.,]\d{3})*(?:[.,]\d+)?(?:e[-+]?\d+(?![a-zа-яё\d]))?|[.,]\d+";
    private const string MoneyMultiplier = @"млрд\.?|миллиард[а-я]*|billion|bn|млн\.?|mln|миллион[а-я]*|million|лям[а-я]*|кк|тыс\.?|тысяч[а-я]*|thousand|м|m";

    private static double MoneyFactor(string multiplier)
    {
        var word = multiplier.ToLowerInvariant();
        if (word.Length == 0) return 1;
        if (word.StartsWith("млрд") || word.StartsWith("миллиард") || word is "billion" or "bn") return 1e9;
        if (word.StartsWith("тыс") || word is "thousand" or "k" or "к") return 1e3;
        return 1e6;
    }

    private static double? MoneyValue(string raw)
    {
        var text = raw.Replace(" ", "").Replace(" ", "");
        if (Rx.Has(@"^[1-9]\d{0,2}(,\d{3})+(\.\d+)?$", text)) text = text.Replace(",", "");
        else if (Rx.Has(@"^[1-9]\d{0,2}(\.\d{3})+,\d+$", text) || Rx.Has(@"^[1-9]\d{0,2}(\.\d{3}){2,}$", text))
            text = text.Replace(".", "").Replace(',', '.');
        else text = text.Replace(',', '.');
        if (text.StartsWith('.')) text = "0" + text;
        return Num.Parse(text);
    }

    /// <summary>Строка по частям: числа, валюты, связки, знаки действий. null, если упомянута валюта, которой нет в таблице.</summary>
    private static (List<Tok> Tokens, List<string> Pieces)? MoneyParts(string input, HashSet<string> known)
    {
        var text = input.Replace('ё', 'е').Replace('Ё', 'Е');
        (string, string)[] wordNumbers =
        [
            (@"(?<![а-я])пол\s?миллиона", "500000"), (@"(?<![а-я])полтора\s+миллиона", "1500000"), (@"(?<![а-я])полторы\s+тысячи", "1500"),
            (@"(?<![а-я])полтор[аы](?![а-я])", "1,5"), (@"(?<![\dа-я.,]\s)(?<![а-я])тысяча(?![а-я])", "1000"),
            (@"(?<![\dа-я.,]\s)(?<![а-я])миллион(?![а-я])", "1000000"), (@"(?<![\dа-я.,]\s)(?<![а-я])миллиард(?![а-я])", "1000000000"),
            (@"(?<![а-я])сто(?![а-я])", "100"),
        ];
        foreach (var (pattern, value) in wordNumbers) text = Rx.Replace(text, pattern, value, true);
        var regex = Rx.Get($@"({MoneyNumber})(?:(к|k)(?![a-zа-яё])|\s*({MoneyMultiplier})(?![a-zа-яё]))?|([$€₸₽£¥₺₩₴₹])|([\p{{L}}]+)|(->|→|=>|[-+*/()%^=×÷−–:,])");
        var tokens = new List<Tok>();
        var pieces = new List<string>();
        var matches = regex.Matches(text);
        var wordCount = matches.Count(m => m.Groups[5].Success);
        var lastFactor = 1.0;
        void Add(Tok t, string piece) { tokens.Add(t); pieces.Add(piece); }
        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            string? G(int i) => match.Groups[i].Success ? match.Groups[i].Value : null;
            if (G(1) is { } raw)
            {
                if (MoneyValue(raw) is not { } plain) return null;
                var factor = MoneyFactor(G(2) ?? G(3) ?? "");
                var value = plain * factor;
                if (tokens.Count > 0 && tokens[^1].Is(T.Number) && lastFactor > 1 && value < lastFactor && factor < lastFactor)
                {
                    var sum = tokens[^1].Value + value;
                    tokens[^1] = new Tok(T.Number, sum);
                    pieces[^1] = Num.G12(sum);
                }
                else Add(new Tok(T.Number, value), Num.G12(value));
                lastFactor = factor;
                continue;
            }
            lastFactor = 1;
            if (G(4) is { } symbol)
            {
                if (SymbolCodes.TryGetValue(symbol, out var code)) Add(new Tok(T.Currency, Code: code, Symbol: true), "");
            }
            else if (G(5) is { } original)
            {
                var word = original.ToLowerInvariant();
                var afterNumber = tokens.Count > 0 && tokens[^1].Is(T.Number);
                var afterLink = tokens.Count > 0 && tokens[^1].Is(T.Separator) || afterNumber;
                (string Code, MoneyForm Form)? found = null;
                if (original.Length == 3 && original == original.ToUpperInvariant() && known.Contains(original)) found = (original, MoneyForm.Unknown);
                else if (word == "try") found = tokens.Count == 0 && wordCount > 2 ? null : ("TRY", MoneyForm.Unknown);
                else if (word == "р") found = afterLink ? ("RUB", MoneyForm.Unknown) : null;
                else if (word is "won" or "som" or "вон" && !afterLink) found = null;
                else if (CurrencyCode(word) is { } c) found = c;
                else if (word.Length == 3 && afterLink && !CodeLookalikes.Contains(word) && known.Contains(word.ToUpperInvariant()) && word.All(ch => ch < 128))
                    found = (word.ToUpperInvariant(), MoneyForm.Unknown);
                if (found is { } f)
                {
                    if (tokens.Count > 0 && tokens[^1].Is(T.Adjective))
                    {
                        var special = tokens[^1].Code;
                        tokens.RemoveAt(tokens.Count - 1);
                        pieces.RemoveAt(pieces.Count - 1);
                        Add(new Tok(T.Currency, Code: f.Code == "USD" ? special : f.Code, Form: f.Form), "");
                    }
                    else if (tokens.Count > 0 && tokens[^1].Is(T.Currency) && tokens[^1].Code == f.Code) continue;
                    else Add(new Tok(T.Currency, Code: f.Code, Form: f.Form), "");
                }
                else if (word.StartsWith("канадск") || word == "canadian") Add(new Tok(T.Adjective, Code: "CAD"), "");
                else if (word.StartsWith("австралийск") || word == "australian") Add(new Tok(T.Adjective, Code: "AUD"), "");
                else if (new[] { "гонконгск", "белорусск", "сингапурск", "новозеландск", "тайваньск" }.Any(word.StartsWith)
                         || word is "hong" or "singapore" or "belarusian" or "zealand" or "taiwan") return null;
                else if (MoneySeparators.Contains(word)) Add(new Tok(T.Separator), word);
                else if (MoneyMath.Contains(word)) Add(new Tok(T.Math, Word: word), word);
                else if (MoneyNoise.Contains(word)) Add(new Tok(T.Noise), word);
                else Add(new Tok(T.Unknown), word);
            }
            else if (G(6) is { } sign)
            {
                if (sign is "->" or "→" or "=>" or "=") Add(new Tok(T.Separator), "");
                else if (sign == ",") Add(new Tok(T.Unknown), ",");
                else Add(new Tok(T.Math, Word: sign), sign);
            }
        }
        return (tokens, pieces);
    }

    public static ToolResult? Currency(string input, RateTable rates, string defaultCurrency)
    {
        var known = rates.PerUSD.Keys.ToHashSet();
        if (MoneyParts(input, known) is not { } parts) return null;
        var tokens = parts.Tokens.Select(t => t.Is(T.Currency) && !known.Contains(t.Code) ? new Tok(T.Unknown) : t).ToList();
        var pieces = parts.Pieces.ToList();
        // «в долларах и рублях»: считается первая из названных.
        var last = tokens.Count - 1;
        if (last >= 3 && tokens[last].Is(T.Currency) && pieces[last - 1] == "и" && tokens[last - 2].Is(T.Currency) && tokens[last - 3].Is(T.Separator))
        {
            tokens.RemoveRange(tokens.Count - 2, 2);
            pieces.RemoveRange(pieces.Count - 2, 2);
        }
        // «usd/kzt»: косая черта между валютами это связка, а не деление.
        for (var i = 1; i < tokens.Count - 1; i++)
            if (tokens[i].Is(T.Math) && tokens[i].Word == "/" && tokens[i - 1].Is(T.Currency) && tokens[i + 1].Is(T.Currency)) tokens[i] = new Tok(T.Separator);

        var hits = tokens.Select((t, i) => (Index: i, Tok: t)).Where(p => p.Tok.Is(T.Currency))
            .Select(p => (p.Index, p.Tok.Code, p.Tok.Symbol, p.Tok.Form)).ToList();
        var codes = new List<string>();
        foreach (var h in hits) if (!codes.Contains(h.Code)) codes.Add(h.Code);
        if (codes.Count == 0 || codes.Count > 2) return null;
        bool IsNumber(int i) => i >= 0 && i < tokens.Count && tokens[i].Is(T.Number);
        bool IsCurrency(int i) => i >= 0 && i < tokens.Count && tokens[i].Is(T.Currency);
        Tok? At(int i) => i >= 0 && i < tokens.Count ? tokens[i] : null;
        bool HasAmount((int Index, string Code, bool Symbol, MoneyForm Form) h) =>
            IsNumber(h.Index - 1) || h.Symbol && IsNumber(h.Index + 1) && !IsCurrency(h.Index + 2);
        bool IsTarget((int Index, string Code, bool Symbol, MoneyForm Form) h) => At(h.Index - 1)?.Is(T.Separator) == true;
        var numbers = tokens.Select((t, i) => (Index: i, t.Value, t.Kind)).Where(p => p.Kind == T.Number).Select(p => (p.Index, p.Value)).ToList();
        HashSet<string> operators = ["+", "-", "*", "/", "%", "^", "(", ")", "×", "÷", "−", "–", ":"];
        var hasMath = tokens.Any(t => t.Is(T.Math));
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Is(T.Separator) && At(i + 1)?.Is(T.Unknown) == true) return null;
            var afterMathWord = At(i - 1) is { Kind: T.Math } prev && prev.Word.Length > 1;
            if (tokens[i].Is(T.Separator) && !afterMathWord && IsNumber(i + 1) && (IsNumber(i - 1) || !IsCurrency(i + 2))) return null;
            if (tokens[i].Is(T.Separator) && IsCurrency(i + 1) && At(i + 2) is { Kind: T.Math } op && op.Word.Length == 1) return null;
            if (i < pieces.Count && pieces[i] == "до" && numbers.Count >= 2) return null;
        }
        var amounts = hits.Where(HasAmount).ToList();
        if (codes.Count == 2 && codes.All(code => amounts.Any(a => a.Code == code))) return null;
        if (amounts.Count >= 2 && !hasMath) return null;
        if (codes.Count == 1 && hits.Count >= 2 && hits.Skip(1).Any(IsTarget)) return null;

        double value;
        if (numbers.Count == 0)
        {
            if (tokens.Any(t => t.Is(T.Unknown)) || hasMath) return null;
            value = 1;
        }
        else
        {
            var expression = new List<string>();
            for (var i = 0; i < tokens.Count; i++)
            {
                if (IsCurrency(i)) continue;
                if (tokens[i].Is(T.Separator) && IsCurrency(i + 1)) continue;
                if (tokens[i].Is(T.Adjective)) continue;
                expression.Add(pieces[i]);
            }
            var text = string.Join(' ', expression).Trim();
            var single = numbers.Count == 1 && !hasMath && !tokens.Any(t => t.Is(T.Unknown));
            if (single || numbers.Count == 1 && Num.Parse(text) != null) value = numbers[0].Value;
            else if (MathEngine.Evaluate(text) is { } answer)
            {
                if (answer.IsPercent || !(answer.Value >= 0 || numbers.Count == 1)) return null;
                value = answer.Value;
            }
            else if (numbers.Count == 1 && expression.Count == 2 && expression[0] is "-" or "−" or "минус") value = -numbers[0].Value;
            else if (tokens.Any(t => t.Is(T.Math) && operators.Contains(t.Word))) return null;
            else if (amounts.Count > 0)
            {
                var near = amounts[0];
                var chosen = IsNumber(near.Index - 1) ? near.Index - 1 : near.Index + 1;
                if (numbers.Any(n => n.Index > chosen || System.Math.Abs(n.Index - chosen) == 1 && n.Index != chosen)) return null;
                value = numbers.First(n => n.Index == chosen).Value;
            }
            else if (numbers.Count == 1) value = numbers[0].Value;
            else return null;

            if (numbers.Count == 1)
            {
                var index = numbers[0].Index;
                var next = At(index + 1);
                var attached = next?.Kind switch
                {
                    T.Currency or T.Separator or T.Adjective or T.Noise or T.Math => true,
                    T.Unknown => expression.Count > 1,
                    _ => false,
                } || At(index - 1) is { Kind: T.Currency, Symbol: true };
                if (!attached) return null;
                if (next?.Is(T.Unknown) == true && MathEngine.Evaluate(text) == null) return null;
            }
        }
        string Other(string code) => code == defaultCurrency ? (code == "USD" ? "KZT" : "USD") : defaultCurrency;
        string source, target;
        if (codes.Count == 2)
        {
            var first = hits.First(h => h.Code == codes[0]);
            var second = hits.First(h => h.Code == codes[1]);
            var firstHasAmount = amounts.Any(a => a.Code == codes[0]);
            var secondHasAmount = amounts.Any(a => a.Code == codes[1]);
            var reversed = secondHasAmount && !firstHasAmount || !firstHasAmount && !secondHasAmount && IsTarget(first) && !IsTarget(second);
            HashSet<string> askWords = ["сколько", "how", "many", "much"];
            var asked = first.Index > 0 && pieces.Take(first.Index).All(askWords.Contains);
            if (numbers.Count == 0 && asked && !firstHasAmount && !secondHasAmount)
            {
                reversed = first.Form switch
                {
                    MoneyForm.Subject => false,
                    MoneyForm.Counted or MoneyForm.Single => true,
                    _ => second.Form is MoneyForm.Subject or MoneyForm.Single || second.Form == MoneyForm.Unknown && IsTarget(second),
                };
            }
            (source, target) = reversed ? (codes[1], codes[0]) : (codes[0], codes[1]);
        }
        else if (hits.Count > 0 && IsTarget(hits[0]) && amounts.Count == 0)
        {
            target = hits[0].Code;
            source = defaultCurrency;
            if (source == target) target = Other(source);
        }
        else
        {
            source = codes[0];
            target = Other(source);
        }
        if (source == target || !rates.PerUSD.TryGetValue(source, out var sourceRate) || !rates.PerUSD.TryGetValue(target, out var targetRate) || sourceRate <= 0) return null;
        var rate = targetRate / sourceRate;
        string Shown(string code) => Symbols.GetValueOrDefault(code, code);
        string Money(double v, string code) => $"{Num.Local(v, MoneyDigits(v))} {Shown(code)}";
        var result = value * rate;
        var rateText = rate < 1 ? Num.Local(rate, 6) : Num.Local(rate, MoneyDigits(rate));
        var extras = new[] { "USD", "EUR", "KZT", "RUB" }.Where(c => c != source && c != target).Take(3)
            .Where(rates.PerUSD.ContainsKey).Select(c => Money(value * rates.PerUSD[c] / sourceRate, c)).ToList();
        return new ToolResult(ToolKind.Currency, $"{Money(value, source)} = {Money(result, target)}", Money(result, target),
            (L.Russian ? "Курс" : "Rate") + $": 1 {source} = {rateText} {target}", extras, new CurrencyPair(source, target, value));
    }
}

/// <summary>Курсы валют с open.er-api.com раз в час, кеш на диске, без сети — встроенный снимок.</summary>
public sealed class RatesStore
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);
    private readonly string? _path;
    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _clock;

    public RatesStore(string? directory, HttpClient? http = null, Func<DateTimeOffset>? clock = null)
    {
        _path = directory == null ? null : Path.Combine(directory, "rates.json");
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        if (_path != null && Files.ReadJson<RateTable>(_path) is { } cached && cached.PerUSD.ContainsKey("USD"))
        {
            Table = cached;
            FetchedAt = File.GetLastWriteTimeUtc(_path);
        }
    }

    public RateTable Table { get; private set; } = RateTable.BuiltIn;
    public DateTimeOffset? FetchedAt { get; private set; }
    public bool IsRefreshing { get; private set; }
    public string? LastError { get; private set; }
    public event Action? Changed;

    public bool IsStale => FetchedAt is not { } f || _clock() - f > MaxAge;

    public static RateTable? Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject obj || obj["result"]?.GetValue<string>() != "success" || obj["rates"] is not JsonObject rates) return null;
            var perUsd = new Dictionary<string, double>();
            foreach (var (code, value) in rates)
                if (value is JsonValue v && v.TryGetValue<double>(out var d) && d > 0) perUsd[code] = d;
            if (!perUsd.ContainsKey("USD") || perUsd.Count <= 20) return null;
            var stamp = obj["time_last_update_unix"] is JsonValue s && s.TryGetValue<long>(out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix) : DateTimeOffset.UtcNow;
            return new RateTable(perUsd, stamp);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    public async Task RefreshIfNeeded()
    {
        if (IsStale) await Refresh();
    }

    public async Task Refresh()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try
        {
            var parsed = Parse(await _http.GetStringAsync("https://open.er-api.com/v6/latest/USD")) ?? throw new HttpRequestException("format");
            Table = parsed;
            FetchedAt = _clock();
            LastError = null;
            if (_path != null) Files.WriteJson(_path, Table);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            LastError = "Нет сети или источник не отвечает. Показан последний курс.";
        }
        finally
        {
            IsRefreshing = false;
            Changed?.Invoke();
        }
    }
}

/// <summary>История курса за 30 дней из открытого архива fawazahmed0/currency-api. Прошлые дни не меняются и хранятся на диске.</summary>
public sealed class RateHistory
{
    public const int SpanDays = 30;
    public const int StepDays = 3;
    private readonly string? _path;
    private readonly HttpClient _http;
    private Dictionary<string, double> _stored;

    public RateHistory(string? directory, HttpClient? http = null)
    {
        _path = directory == null ? null : Path.Combine(directory, "rate-history.json");
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        _stored = _path == null ? new() : Files.ReadJson<Dictionary<string, double>>(_path) ?? new();
    }

    public sealed record Point(DateTimeOffset Date, double Rate);

    /// <summary>Дни сетки за последние 30 суток, кроме сегодняшнего: он приходит из живого курса.</summary>
    public static List<(DateTimeOffset Date, string Text)> GridDays(DateTimeOffset now)
    {
        var today = (int)(now.ToUnixTimeSeconds() / 86400);
        return Enumerable.Range(today - SpanDays, SpanDays).Where(d => d % StepDays == 0)
            .Select(d => DateTimeOffset.FromUnixTimeSeconds(d * 86400L + 43200)).Select(d => (d, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).ToList();
    }

    public static Dictionary<string, double>? Parse(string json, string baseCode)
    {
        try
        {
            if (JsonNode.Parse(json)?[baseCode.ToLowerInvariant()] is not JsonObject table) return null;
            var rates = new Dictionary<string, double>();
            foreach (var (code, value) in table) if (value is JsonValue v && v.TryGetValue<double>(out var d) && d > 0) rates[code] = d;
            return rates.Count == 0 ? null : rates;
        }
        catch (JsonException) { return null; }
    }

    private async Task<Dictionary<string, double>?> Fetch(string baseCode, string date)
    {
        var code = baseCode.ToLowerInvariant();
        foreach (var url in new[]
                 {
                     $"https://cdn.jsdelivr.net/npm/@fawazahmed0/currency-api@{date}/v1/currencies/{code}.json",
                     $"https://{date}.currency-api.pages.dev/v1/currencies/{code}.json",
                 })
        {
            try
            {
                if (Parse(await _http.GetStringAsync(url), baseCode) is { } rates) return rates;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
        }
        return null;
    }

    public async Task<List<Point>> Load(CurrencyPair pair, double? live, DateTimeOffset now)
    {
        var days = GridDays(now);
        var missing = days.Where(d => !_stored.ContainsKey(pair.Key + "|" + d.Text)).ToList();
        if (missing.Count > 0)
        {
            var target = pair.To.ToLowerInvariant();
            var results = await Task.WhenAll(missing.Select(async d => (d.Text, Rates: await Fetch(pair.From, d.Text))));
            foreach (var (text, rates) in results)
                if (rates != null && rates.TryGetValue(target, out var r)) _stored[pair.Key + "|" + text] = r;
            var oldest = now.AddDays(-40).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _stored = _stored.Where(p => string.CompareOrdinal(p.Key.Split('|').Last(), oldest) >= 0).ToDictionary(p => p.Key, p => p.Value);
            if (_path != null) Files.WriteJson(_path, _stored);
        }
        var points = days.Where(d => _stored.ContainsKey(pair.Key + "|" + d.Text)).Select(d => new Point(d.Date, _stored[pair.Key + "|" + d.Text])).ToList();
        if (live is { } l && points.Count > 0) points.Add(new Point(now, l));
        return points;
    }
}

/// <summary>Геометрия графика курса (RateChart на Mac): поля сверху и снизу, точки линии, ближайшая точка под курсором.</summary>
public static class RateChartMath
{
    public sealed record Layout(double Low, double High, IReadOnlyList<(double X, double Y)> Points);

    /// <summary>Точки линии в прямоугольнике width×height. Сверху и снизу поле 15 % размаха, чтобы линия не липла к краям.</summary>
    public static Layout Build(IReadOnlyList<double> values, double width, double height)
    {
        if (values.Count == 0) return new Layout(0, 1, []);
        double low = values.Min(), high = values.Max();
        var pad = Math.Max((high - low) * 0.15, Math.Abs(high) * 0.002);
        if (pad <= 0) pad = 1;
        double bottom = low - pad, top = high + pad;
        var points = new List<(double, double)>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            var x = values.Count == 1 ? width / 2 : i * width / (values.Count - 1);
            points.Add((x, height - (values[i] - bottom) / (top - bottom) * height));
        }
        return new Layout(bottom, top, points);
    }

    /// <summary>Номер точки, ближайшей к курсору по горизонтали.</summary>
    public static int Nearest(int count, double width, double x)
    {
        if (count <= 1 || width <= 0) return 0;
        return Math.Clamp((int)Math.Round(x / width * (count - 1)), 0, count - 1);
    }

    /// <summary>Изменение за период: «+1,2 %» или «−0,4 %».</summary>
    public static string Change(double first, double last)
    {
        if (first <= 0) return "0 %";
        var change = (last / first - 1) * 100;
        return (change >= 0 ? "+" : "−") + Num.Local(Math.Abs(change), 1) + " %";
    }

    /// <summary>Значение с четырьмя значащими цифрами: 0,0021 · 5,432 · 512,3 · 12 345.</summary>
    public static string Value(double value)
    {
        var abs = Math.Abs(value);
        var digits = abs >= 1000 ? 0 : abs >= 100 ? 1 : abs >= 10 ? 2 : abs >= 1 ? 3 : abs >= 0.01 ? 4 : 6;
        return Num.Local(value, digits);
    }
}

/// <summary>Перевод из основной строки «Инструментов», как на Mac: «перевод hello», «translate привет».</summary>
public static class LineTranslation
{
    /// <summary>Слова, с которых начинается просьба перевести. После слова идёт пробел или двоеточие и сам текст.</summary>
    public static readonly string[] Keywords = ["перевод", "переведи", "перевести", "translate"];

    /// <summary>Текст для перевода из строки. null: это не просьба перевести («переводчик», пустой текст).</summary>
    public static string? Request(string input)
    {
        var trimmed = input.Trim();
        var lower = trimmed.ToLowerInvariant();
        foreach (var word in Keywords)
        {
            if (!lower.StartsWith(word, StringComparison.Ordinal) || trimmed.Length <= word.Length) continue;
            if (trimmed[word.Length] is not (' ' or ':')) continue;
            var text = trimmed[word.Length..].TrimStart(':', ' ').Trim();
            return text.Length == 0 ? null : text;
        }
        return null;
    }

    /// <summary>Кириллица переводится на английский, всё остальное на русский: как «Авто» на вкладке «Перевод».</summary>
    public static string AutoTarget(string text) => text.Any(c => c is >= 'Ѐ' and <= 'ӿ') ? "en" : "ru";
}

/// <summary>Перевод через публичный веб-адрес Google Переводчика (без ключа, нужна сеть).</summary>
public static class GoogleTranslate
{
    public sealed record Result(string Text, string Detected);

    public static readonly (string Code, string Title)[] Languages =
    [
        ("ru", "Русский"), ("en", "Английский"), ("kk", "Казахский"), ("tr", "Турецкий"), ("de", "Немецкий"), ("fr", "Французский"),
        ("es", "Испанский"), ("zh-CN", "Китайский"), ("ja", "Японский"), ("ko", "Корейский"), ("uk", "Украинский"), ("uz", "Узбекский"),
    ];

    public static Result? Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonArray root || root.Count == 0 || root[0] is not JsonArray segments) return null;
            var text = string.Concat(segments.OfType<JsonArray>().Select(s => s.Count > 0 && s[0] is JsonValue v && v.TryGetValue<string>(out var t) ? t : ""));
            if (text.Length == 0) return null;
            var detected = root.Count > 2 && root[2] is JsonValue d && d.TryGetValue<string>(out var lang) ? lang : "";
            return new Result(text, detected);
        }
        catch (JsonException) { return null; }
    }

    public static async Task<Result> Translate(HttpClient http, string text, string target)
    {
        var body = new FormUrlEncodedContent(new Dictionary<string, string> { ["client"] = "gtx", ["sl"] = "auto", ["tl"] = target, ["dt"] = "t", ["q"] = text });
        using var response = await http.PostAsync("https://translate.googleapis.com/translate_a/single", body);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("status");
        return Parse(await response.Content.ReadAsStringAsync()) ?? throw new FormatException("format");
    }
}
