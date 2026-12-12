using System.Text;

namespace Visor.Core;

/// <summary>Перевод единиц для «Инструментов»: «5 миль в км», «100 килокалорий в калории», «72 фаренгейта в градусы»,
/// «10 метров в секунду в км/ч», «3 м2 в см2», «сколько грамм в унции», «5 футов 10 дюймов в см». Перенос UnitsEngine.swift.</summary>
public static class UnitsEngine
{
    public enum Dimension
    {
        Length, Mass, Volume, Speed, Data, DataRate, Temperature, Energy, Time, Area, Pressure, Power, Force, Frequency, Angle, Fuel,
        Density, Current, Resistance, Charge,
    }

    public enum ScaleKind { Linear, Temperature, Reciprocal }

    public sealed record Unit(Dimension Dimension, ScaleKind Kind, double Factor, string Symbol)
    {
        public double? ToBase(double value) => Kind switch
        {
            ScaleKind.Linear => value * Factor,
            ScaleKind.Temperature => Factor == 1 ? (value - 32) * 5 / 9 : Factor == 2 ? value - 273.15 : value,
            _ => value == 0 ? null : Factor / value,
        };

        public double? FromBase(double value) => Kind switch
        {
            ScaleKind.Linear => value / Factor,
            ScaleKind.Temperature => Factor == 1 ? value * 9 / 5 + 32 : Factor == 2 ? value + 273.15 : value,
            _ => value == 0 ? null : Factor / value,
        };

        /// <summary>Обозначение на языке интерфейса: по-английски «km» вместо «км» (как на Mac). Чего нет в таблице, как есть.</summary>
        public string Shown
        {
            get
            {
                if (L.Russian) return Symbol;
                if (EnglishSymbols.TryGetValue(Symbol, out var english)) return english;
                if (Symbol.Length > 1 && Symbol[^1] is '²' or '³' && EnglishSymbols.TryGetValue(Symbol[..^1], out var b)) return b + Symbol[^1];
                return Symbol;
            }
        }

        /// <summary>Подпись по числу: «1 год», «2 года», «5 лет»; по-английски «1 year», «2 years».</summary>
        public string Label(double value)
        {
            if (!L.Russian)
                return EnglishPlurals.TryGetValue(Symbol, out var en) ? (value == 1 ? en.Item1 : en.Item2) : Shown;
            if (!Plurals.TryGetValue(Symbol, out var forms) || value != Math.Round(value) || Math.Abs(value) >= 1e9) return Symbol;
            return Visor.Core.Text.Plural((int)Math.Abs(value), forms.Item1, forms.Item2, forms.Item3);
        }

        /// <summary>Сколько целевых единиц в одной этой; null у температуры и расхода.</summary>
        public double? Ratio(Unit other) => Kind == ScaleKind.Linear && other.Kind == ScaleKind.Linear ? Factor / other.Factor : null;
    }

    public sealed record Conversion(double Amount, Unit From, Unit To, double Result);

    /// <summary>Английские обозначения (EnglishSymbols на Mac). Чего здесь нет, показывается как есть (°C, psi, mpg, hp).</summary>
    private static readonly Dictionary<string, string> EnglishSymbols = new()
    {
        ["нм"] = "nm", ["мкм"] = "µm", ["мм"] = "mm", ["см"] = "cm", ["дм"] = "dm", ["м"] = "m", ["км"] = "km", ["дюйм"] = "in", ["фут"] = "ft", ["ярд"] = "yd",
        ["миль"] = "mi", ["мор. миль"] = "nmi", ["а. е."] = "au", ["св. лет"] = "ly", ["пк"] = "pc",
        ["мкг"] = "µg", ["мг"] = "mg", ["г"] = "g", ["кг"] = "kg", ["ц"] = "q", ["т"] = "t", ["кар"] = "ct", ["унц"] = "oz", ["тр. унц"] = "oz t", ["фунт"] = "lb",
        ["стоун"] = "st", ["пуд"] = "pood",
        ["мл"] = "ml", ["сл"] = "cl", ["дл"] = "dl", ["л"] = "L", ["ч. л."] = "tsp", ["ст. л."] = "tbsp", ["ч. л. (США)"] = "tsp (US)", ["ст. л. (США)"] = "tbsp (US)",
        ["чашек"] = "cups", ["стак"] = "glasses", ["жидк. унц"] = "fl oz", ["пинт"] = "pt", ["кварт"] = "qt", ["галл"] = "gal", ["барр"] = "bbl",
        ["м/с"] = "m/s", ["см/с"] = "cm/s", ["км/мин"] = "km/min", ["км/ч"] = "km/h", ["км/с"] = "km/s", ["м/мин"] = "m/min", ["миль/ч"] = "mph", ["фут/с"] = "ft/s",
        ["уз"] = "kn", ["Мах"] = "Mach",
        ["бит"] = "bit", ["кбит"] = "kbit", ["Мбит"] = "Mbit", ["Гбит"] = "Gbit", ["Б"] = "B", ["КБ"] = "KB", ["МБ"] = "MB", ["ГБ"] = "GB", ["ТБ"] = "TB", ["ПБ"] = "PB",
        ["КиБ"] = "KiB", ["МиБ"] = "MiB", ["ГиБ"] = "GiB", ["ТиБ"] = "TiB",
        ["бит/с"] = "bit/s", ["кбит/с"] = "kbit/s", ["Мбит/с"] = "Mbit/s", ["Гбит/с"] = "Gbit/s", ["Б/с"] = "B/s", ["КБ/с"] = "KB/s", ["МБ/с"] = "MB/s", ["ГБ/с"] = "GB/s",
        ["Дж"] = "J", ["кДж"] = "kJ", ["МДж"] = "MJ", ["ГДж"] = "GJ", ["кал"] = "cal", ["ккал"] = "kcal", ["Вт·ч"] = "Wh", ["кВт·ч"] = "kWh",
        ["эВ"] = "eV", ["кэВ"] = "keV", ["МэВ"] = "MeV", ["ГэВ"] = "GeV", ["БТЕ"] = "BTU",
        ["нс"] = "ns", ["мкс"] = "µs", ["мс"] = "ms", ["с"] = "s", ["мин"] = "min", ["ч"] = "h", ["сут"] = "days", ["нед"] = "weeks", ["мес"] = "months", ["лет"] = "years",
        ["век"] = "centuries", ["сот."] = "ares", ["га"] = "ha", ["акр"] = "acres",
        ["Па"] = "Pa", ["гПа"] = "hPa", ["кПа"] = "kPa", ["МПа"] = "MPa", ["мПа"] = "mPa", ["ГПа"] = "GPa", ["бар"] = "bar", ["мбар"] = "mbar", ["атм"] = "atm",
        ["ат"] = "at", ["мм рт. ст."] = "mmHg", ["торр"] = "Torr",
        ["Вт"] = "W", ["кВт"] = "kW", ["МВт"] = "MW", ["мВт"] = "mW", ["ГВт"] = "GW", ["л. с."] = "PS",
        ["Н"] = "N", ["мН"] = "mN", ["кН"] = "kN", ["МН"] = "MN", ["кгс"] = "kgf", ["тс"] = "tf", ["дин"] = "dyn",
        ["Гц"] = "Hz", ["кГц"] = "kHz", ["МГц"] = "MHz", ["ГГц"] = "GHz", ["ТГц"] = "THz", ["об/мин"] = "rpm", ["об/с"] = "rps", ["рад"] = "rad", ["об"] = "rev",
        ["кг/м³"] = "kg/m³", ["г/см³"] = "g/cm³", ["г/л"] = "g/L",
        ["мА"] = "mA", ["А"] = "A", ["кА"] = "kA", ["Ом"] = "Ω", ["кОм"] = "kΩ", ["МОм"] = "MΩ", ["мА·ч"] = "mAh", ["А·ч"] = "Ah", ["л/100 км"] = "L/100 km", ["км/л"] = "km/L",
    };

    /// <summary>Английские слова с числом: «1 year», «2 years».</summary>
    private static readonly Dictionary<string, (string, string)> EnglishPlurals = new()
    {
        ["лет"] = ("year", "years"), ["мес"] = ("month", "months"), ["нед"] = ("week", "weeks"), ["сут"] = ("day", "days"), ["век"] = ("century", "centuries"),
        ["чашек"] = ("cup", "cups"), ["стак"] = ("glass", "glasses"), ["сот."] = ("are", "ares"), ["акр"] = ("acre", "acres"),
    };

    private static readonly Dictionary<string, (string, string, string)> Plurals = new()
    {
        ["лет"] = ("год", "года", "лет"), ["миль"] = ("миля", "мили", "миль"), ["чашек"] = ("чашка", "чашки", "чашек"),
        ["св. лет"] = ("св. год", "св. года", "св. лет"), ["мор. миль"] = ("мор. миля", "мор. мили", "мор. миль"), ["век"] = ("век", "века", "веков"),
    };

    private sealed record Entry(Unit Unit, string[] Aliases, string[] Stems, string[] Cased);

    private static string[] Split(string s) => s.Length == 0 ? [] : s.Split('|');

    private static Entry U(Dimension d, double factor, string symbol, string aliases, string stems = "", string cased = "") =>
        new(new Unit(d, ScaleKind.Linear, factor, symbol), Split(aliases), Split(stems), Split(cased));

    private static Entry Special(Dimension d, ScaleKind kind, double factor, string symbol, string aliases, string stems = "") =>
        new(new Unit(d, kind, factor, symbol), Split(aliases), Split(stems), []);

    private const double Year = 365.0 * 86400;

    /// <summary>Порядок важен: у обозначения с несколькими значениями первым идёт то, что выбирается по умолчанию.</summary>
    private static readonly List<Entry> Entries = BuildEntries();

    private static List<Entry> BuildEntries()
    {
        const Dimension L = Dimension.Length, Ma = Dimension.Mass, V = Dimension.Volume, S = Dimension.Speed, D = Dimension.Data, DR = Dimension.DataRate;
        const Dimension E = Dimension.Energy, T = Dimension.Time, A = Dimension.Area, P = Dimension.Pressure, W = Dimension.Power, F = Dimension.Force;
        const Dimension Hz = Dimension.Frequency, An = Dimension.Angle, De = Dimension.Density;
        var list = new List<Entry>
        {
            U(L, 1e-10, "Å", "å|angstrom", "ангстрем"),
            U(L, 1e-9, "нм", "нм|nm|nanometer|nanometre", "нанометр"),
            U(L, 1e-6, "мкм", "мкм|um|micron|micrometer|micrometre|мк", "микрометр|микрон"),
            U(L, 0.001, "мм", "мм|mm|millimeter|millimetre", "миллиметр|милиметр"),
            U(L, 0.01, "см", "см|cm|centimeter|centimetre", "сантиметр"),
            U(L, 0.1, "дм", "дм|dm|decimeter|decimetre", "дециметр"),
            U(L, 1, "м", "м|m|meter|metre", "метр"),
            U(L, 1000, "км", "км|km|kilometer|kilometre", "километр|киллометр|километ"),
            U(L, 0.0254, "дюйм", "дюйм|inch|inches|in|″|\"", "дюйм"),
            U(L, 0.3048, "фут", "фут|ft|foot|feet|'|фт", "фут"),
            U(L, 0.9144, "ярд", "ярд|yd|yard", "ярд"),
            U(L, 1609.344, "миль", "миля|mi|mile|мили|миль|милю|миле|милях|милей|милям|милями"),
            U(L, 1852, "мор. миль", "морск миля|миля морск|nmi|nautical миля|м миля", cased: "NM"),
            U(L, 149_597_870_700, "а. е.", "а е|ае|au|ua|astronomical unit"),
            U(L, 9_460_730_472_580_800, "св. лет", "св год|св г|ly|light год|lightyear"),
            U(L, 3.0856775814913673e16, "пк", "пк|pc|parsec", "парсек"),
            U(Ma, 1e-9, "мкг", "мкг|mcg|ug|microgram", "микрограмм"),
            U(Ma, 1e-6, "мг", "мг|mg|milligram", "миллиграмм|милиграмм|миллиграм|милиграм"),
            U(Ma, 0.001, "г", "г|g|гр|gram|gramme", "грамм|грам"),
            U(Ma, 1, "кг", "кг|kg|kilogram|кило|kilo", "килограмм|килограм"),
            U(Ma, 100, "ц", "ц|q|quintal", "центнер"),
            U(Ma, 1000, "т", "т|t|ton|tonne|тонн|тон", "тонн"),
            U(Ma, 0.0002, "кар", "кар|ct|carat|карат", "карат"),
            U(Ma, 0.028349523125, "унц", "унция|oz|ounce|унц", "унци"),
            U(Ma, 0.0311034768, "тр. унц", "тройск унция|унция тройск|ozt|oz t|troy унция|troy oz"),
            U(Ma, 0.45359237, "фунт", "фунт|lb|lbs|pound", "фунт"),
            U(Ma, 6.35029318, "стоун", "стоун|st|stone", "стоун"),
            U(Ma, 16.3804964, "пуд", "пуд", "пуд"),
            U(V, 0.001, "мл", "мл|ml|milliliter|millilitre", "миллилитр|милилитр"),
            U(V, 0.01, "сл", "сл|cl"),
            U(V, 0.1, "дл", "дл|dl", "децилитр"),
            U(V, 1, "л", "л|l|liter|litre|ltr", "литр"),
            U(V, 1000, "м³", "м3|куб|m3|cbm|кубов|куба|кубе|кубах|кубы", "кубометр"),
            U(V, 0.005, "ч. л.", "ч л|чл"),
            U(V, 0.015, "ст. л.", "ст л"),
            U(V, 0.00492892159375, "ч. л. (США)", "tsp|teaspoon"),
            U(V, 0.01478676478125, "ст. л. (США)", "tbsp|tablespoon"),
            U(V, 0.2365882365, "чашек", "чашка|cup|чашек", "чашк"),
            U(V, 0.2, "стак", "стакан|ст", "стакан"),
            U(V, 0.0295735295625, "жидк. унц", "жидк унция|fl oz|floz|fluid ounce|fluid унция|унция|oz"),
            U(V, 0.473176473, "пинт", "пинта|pt|pint", "пинт"),
            U(V, 0.946352946, "кварт", "кварта|qt|quart", "кварт"),
            U(V, 3.785411784, "галл", "галлон|gal|gallon|галл", "галлон|галон"),
            U(V, 158.987294928, "барр", "баррель|bbl|barrel", "баррел"),
            U(S, 1, "м/с", "м/с|m/s|m/с|м/c|mps|м с"),
            U(S, 0.01, "см/с", "см/с|cm/s|см/c"),
            U(S, 1000.0 / 60, "км/мин", "км/мин|km/min"),
            U(S, 1000.0 / 3600, "км/ч", "км/ч|km/h|kmh|kph|kmph|км ч|кмч"),
            U(S, 1000, "км/с", "км/с|km/s|км/c"),
            U(S, 1.0 / 60, "м/мин", "м/мин|m/min|m/мин"),
            U(S, 0.44704, "миль/ч", "миля/ч|mph|миль/ч|mi/h"),
            U(S, 0.3048, "фут/с", "фут/с|ft/s|fps|фут/c"),
            U(S, 1852.0 / 3600, "уз", "узел|kn|kt|knot|узла|узлов|узлы|узлах|узлам|уз"),
            U(S, 340.29, "Мах", "мах|mach|маха|махов"),
            U(S, 299_792_458, "c", "скорость света|speed of light|lightspeed|c|с"),
            U(D, 0.125, "бит", "бит|bit|бита|битов|битах|биты", cased: "b"),
            U(D, 125, "кбит", "кбит|kbit", "килобит", "Kb"),
            U(D, 125_000, "Мбит", "мбит|mbit", "мегабит", "Mb"),
            U(D, 1.25e8, "Гбит", "гбит|gbit", "гигабит", "Gb"),
            U(D, 1, "Б", "байт|b|byte|б", "байт"),
            U(D, 1e3, "КБ", "кб|kb|kbyte|kilobyte|кбайт", "килобайт"),
            U(D, 1e6, "МБ", "мб|mb|mbyte|megabyte|мбайт|мег|мега|мегов", "мегабайт"),
            U(D, 1e9, "ГБ", "гб|gb|gbyte|gigabyte|гбайт|гиг|гига|гигов", "гигабайт"),
            U(D, 1e12, "ТБ", "тб|tb|tbyte|terabyte|тбайт", "терабайт"),
            U(D, 1e15, "ПБ", "пб|pb|petabyte", "петабайт"),
            U(D, 1024, "КиБ", "киб|kib|kibibyte", "кибибайт"),
            U(D, 1_048_576, "МиБ", "миб|mib|mebibyte", "мебибайт"),
            U(D, 1_073_741_824, "ГиБ", "гиб|gib|gibibyte", "гибибайт"),
            U(D, 1_099_511_627_776, "ТиБ", "тиб|tib|tebibyte", "тебибайт"),
            U(DR, 1, "бит/с", "бит/с|bps|бит/c"),
            U(DR, 1e3, "кбит/с", "кбит/с|kbps|кбит/c"),
            U(DR, 1e6, "Мбит/с", "мбит/с|mbps|мбит/c"),
            U(DR, 1e9, "Гбит/с", "гбит/с|gbps|гбит/c"),
            U(DR, 8, "Б/с", "байт/с|б/с|b/с"),
            U(DR, 8e3, "КБ/с", "кб/с|кб/c"),
            U(DR, 8e6, "МБ/с", "мб/с|мб/c"),
            U(DR, 8e9, "ГБ/с", "гб/с|гб/c"),
            Special(Dimension.Temperature, ScaleKind.Temperature, 0, "°C", "цельсий|c|с|°c|°с|celsius|centigrade", "цельси"),
            Special(Dimension.Temperature, ScaleKind.Temperature, 1, "°F", "фаренгейт|f|°f|fahrenheit|farenheit|ф", "фаренгейт|фарингейт|фаренгет"),
            Special(Dimension.Temperature, ScaleKind.Temperature, 2, "K", "кельвин|k|°k|kelvin|к", "кельвин"),
            U(E, 1, "Дж", "дж|j|joule", "джоул"),
            U(E, 1e3, "кДж", "кдж|kj|kilojoule", "килоджоул"),
            U(E, 1e6, "МДж", "мдж|mj|megajoule", "мегаджоул"),
            U(E, 1e9, "ГДж", "гдж|gj", "гигаджоул"),
            U(E, 4.184, "кал", "кал|cal|calorie", "калори"),
            U(E, 4184, "ккал", "ккал|kcal|kilocalorie", "килокалори"),
            U(E, 3600, "Вт·ч", "вт ч|втч|wh|вт/ч"),
            U(E, 3.6e6, "кВт·ч", "квт ч|квтч|kwh|kw h|квт/ч"),
            U(E, 1.602176634e-19, "эВ", "эв|ev|electronvolt", "электронвольт"),
            U(E, 1.602176634e-16, "кэВ", "кэв|kev"),
            U(E, 1.602176634e-13, "МэВ", "мэв|mev"),
            U(E, 1.602176634e-10, "ГэВ", "гэв|gev"),
            U(E, 1055.05585262, "БТЕ", "бте|btu"),
            U(T, 1e-9, "нс", "нс|ns|nanosecond", "наносекунд"),
            U(T, 1e-6, "мкс", "мкс|us|microsecond", "микросекунд"),
            U(T, 1e-3, "мс", "мс|ms|millisecond|msec", "миллисекунд|милисекунд"),
            U(T, 1, "с", "с|сек|s|sec|second|c", "секунд"),
            U(T, 60, "мин", "мин|min|minute", "минут"),
            U(T, 3600, "ч", "ч|h|hr|hour", "час"),
            U(T, 86400, "сут", "сут|д|дн|d|day|день|дня|дней|дни|дням|днях|дне|дню|сутки|суток|суткам|сутках"),
            U(T, 604_800, "нед", "нед|wk|week", "недел"),
            U(T, Year / 12, "мес", "мес|mo|month", "месяц"),
            U(T, Year, "лет", "год|г|y|yr|year|лет|года|годы|годов|году|годах"),
            U(T, Year * 100, "век", "век|century|centuries|века|веков|веке", "столети"),
            U(A, 100, "сот.", "сотка|ар|are|а|соток", "сотк"),
            U(A, 10_000, "га", "га|ha|hectare", "гектар"),
            U(A, 4046.8564224, "акр", "акр|ac|acre", "акр"),
            U(A, 0.09290304, "фут²", "sqft"),
            U(A, 1, "м²", "квадрат|квадратов|квадрата"),
            U(P, 1, "Па", "па|pa|pascal", "паскал"),
            U(P, 100, "гПа", "гпа|hpa", "гектопаскал", "гПа"),
            U(P, 1e3, "кПа", "кпа|kpa", "килопаскал"),
            U(P, 1e6, "МПа", "мпа|mpa", "мегапаскал", "МПа"),
            U(P, 1e-3, "мПа", "", "миллипаскал", "мПа"),
            U(P, 1e9, "ГПа", "gpa", "гигапаскал", "ГПа"),
            U(P, 1e5, "бар", "бар|bar|бара|баров|барах"),
            U(P, 100, "мбар", "мбар|mbar", "миллибар"),
            U(P, 101_325, "атм", "атм|atm|atmosphere", "атмосфер"),
            U(P, 98_066.5, "ат", "ат|at|кгс/см2"),
            U(P, 133.322387415, "мм рт. ст.", "мм рт ст|ммртст|mmhg|мм hg"),
            U(P, 101_325.0 / 760, "торр", "торр|torr"),
            U(P, 6894.757293168, "psi", "psi|фунт/дюйм2|lbf/in2"),
            U(W, 1, "Вт", "вт|w|watt", "ватт"),
            U(W, 1e3, "кВт", "квт|kw|kilowatt", "киловатт"),
            U(W, 1e6, "МВт", "мвт|megawatt", "мегаватт", "МВт|MW"),
            U(W, 1e-3, "мВт", "", "милливатт", "мВт|mW"),
            U(W, 1e9, "ГВт", "гвт|gw", "гигаватт"),
            U(W, 735.49875, "л. с.", "л с|лс|лошадин сил|лошадин л с|ps|cv|сил|лошадей"),
            U(W, 745.69987158227022, "hp", "hp|bhp|horsepower"),
            U(F, 1, "Н", "н|n|newton", "ньютон"),
            U(F, 1e-3, "мН", "", "миллиньютон", "мН|mN"),
            U(F, 1e3, "кН", "кн|kn", "килоньютон"),
            U(F, 1e6, "МН", "", "меганьютон", "МН|MN"),
            U(F, 9.80665, "кгс", "кгс|kgf|кг сил"),
            U(F, 9806.65, "тс", "тс|tf|т сил"),
            U(F, 1e-5, "дин", "дин|dyn|дина|дины"),
            U(F, 4.4482216152605, "lbf", "lbf|фунт сил"),
            U(Hz, 1, "Гц", "гц|hz|hertz", "герц"),
            U(Hz, 1e3, "кГц", "кгц|khz", "килогерц"),
            U(Hz, 1e6, "МГц", "мгц|mhz", "мегагерц"),
            U(Hz, 1e9, "ГГц", "ггц|ghz", "гигагерц"),
            U(Hz, 1e12, "ТГц", "тгц|thz", "терагерц"),
            U(Hz, 1.0 / 60, "об/мин", "оборот/мин|rpm|об/мин"),
            U(Hz, 1, "об/с", "оборот/с|rps|об/с|оборот/c"),
            U(An, Math.PI / 180, "°", "°|угл градус"),
            U(An, 1, "рад", "рад|rad|radian", "радиан"),
            U(An, Math.PI / 10800, "′", "угл мин|arcmin|′"),
            U(An, Math.PI / 648_000, "″", "угл с|arcsec|угл сек"),
            U(An, 2 * Math.PI, "об", "оборот|об|rev|turn|оборота|оборотов|обороты"),
            U(De, 1, "кг/м³", "кг/м3|kg/m3|кг/куб м"),
            U(De, 1000, "г/см³", "г/см3|g/cm3|г/мл|g/ml|кг/л|kg/l|г/куб см|т/м3"),
            U(De, 1, "г/л", "г/л|g/l"),
            U(Dimension.Current, 1e-3, "мА", "ма|ma", "миллиампер"),
            U(Dimension.Current, 1, "А", "ампер|a|а|amp", "ампер"),
            U(Dimension.Current, 1e3, "кА", "ка|ka", "килоампер"),
            U(Dimension.Resistance, 1, "Ом", "ом|ohm|ома|омов|омах"),
            U(Dimension.Resistance, 1e3, "кОм", "ком|kohm", "килоом"),
            U(Dimension.Resistance, 1e6, "МОм", "мом|mohm", "мегаом"),
            U(Dimension.Charge, 1, "мА·ч", "мач|ма ч|mah"),
            U(Dimension.Charge, 1e3, "А·ч", "ач|а ч|ah"),
            Special(Dimension.Fuel, ScaleKind.Linear, 1, "л/100 км", "л/100 км|л/100км|l/100km|l/100 км|л/100"),
            Special(Dimension.Fuel, ScaleKind.Reciprocal, 100, "км/л", "км/л|km/l|kmpl"),
            Special(Dimension.Fuel, ScaleKind.Reciprocal, 235.214583, "mpg", "mpg|миля/галлон|миль/галлон"),
        };
        (string[] Names, double Factor, string Symbol)[] lengths =
        [
            (["мм", "mm"], 0.001, "мм"), (["см", "cm"], 0.01, "см"), (["дм", "dm"], 0.1, "дм"), (["м", "m"], 1, "м"),
            (["км", "km"], 1000, "км"), (["дюйм", "in"], 0.0254, "дюйм"), (["фут", "ft"], 0.3048, "фут"), (["миля", "mi"], 1609.344, "миль"),
        ];
        foreach (var length in lengths)
        {
            var square = new List<string>();
            var cube = new List<string>();
            foreach (var name in length.Names)
            {
                square.AddRange([$"{name}2", $"кв {name}", $"{name} кв", $"sq {name}", $"square {name}"]);
                cube.AddRange([$"{name}3", $"куб {name}", $"{name} куб", $"cubic {name}", $"cu {name}"]);
            }
            if (length.Symbol == "см") cube.Add("cc");
            if (length.Symbol == "м") square.Add("sqm");
            list.Add(new Entry(new Unit(Dimension.Area, ScaleKind.Linear, length.Factor * length.Factor, length.Symbol + "²"), square.ToArray(), [], []));
            list.Add(new Entry(new Unit(Dimension.Volume, ScaleKind.Linear, Math.Pow(length.Factor, 3) * 1000, length.Symbol + "³"), cube.ToArray(), [], []));
        }
        return list;
    }

    private static readonly Dictionary<string, List<Unit>> AliasMap = BuildAliasMap();
    private static readonly Dictionary<string, Unit> CasedMap = BuildCasedMap();
    private static readonly Dictionary<string, string> Primaries = BuildPrimaries();
    private static readonly List<(string Stem, string Token, Unit Unit)> StemList = BuildStems();

    private static Dictionary<string, List<Unit>> BuildAliasMap()
    {
        var map = new Dictionary<string, List<Unit>>();
        foreach (var entry in Entries)
            foreach (var alias in entry.Aliases.Where(a => a.Length > 0))
            {
                if (!map.TryGetValue(alias, out var list)) map[alias] = list = [];
                list.Add(entry.Unit);
            }
        return map;
    }

    private static Dictionary<string, Unit> BuildCasedMap()
    {
        var map = new Dictionary<string, Unit>();
        foreach (var entry in Entries) foreach (var alias in entry.Cased) map[alias] = entry.Unit;
        return map;
    }

    private static Dictionary<string, string> BuildPrimaries()
    {
        var map = new Dictionary<string, string>();
        foreach (var entry in Entries)
        {
            var first = entry.Aliases.FirstOrDefault(a => a.Length > 0);
            if (first == null) continue;
            foreach (var alias in entry.Aliases) map.TryAdd(alias, first);
        }
        return map;
    }

    private static List<(string, string, Unit)> BuildStems()
    {
        var list = new List<(string, string, Unit)>();
        foreach (var entry in Entries)
        {
            var primary = entry.Aliases.FirstOrDefault(a => a.Length > 0) ?? entry.Cased.FirstOrDefault();
            if (primary == null) continue;
            foreach (var stem in entry.Stems) list.Add((stem, primary.ToLowerInvariant(), entry.Unit));
        }
        // Стабильная сортировка: длинные основы первыми, при равной длине — порядок таблицы.
        return list.Select((x, i) => (x, i)).OrderByDescending(p => p.x.Item1.Length).ThenBy(p => p.i).Select(p => p.x).ToList();
    }

    private static Unit? StemUnit(string word)
    {
        if (word.Length < 3 || AliasMap.ContainsKey(word)) return null;
        foreach (var (stem, _, unit) in StemList)
            if (word.StartsWith(stem, StringComparison.Ordinal) && NounEndings.Contains(word[stem.Length..])) return unit;
        return null;
    }

    private static readonly (string Stem, string Token)[] Modifiers =
    [
        ("астрономическ", "а"), ("квадратн", "кв"), ("кубическ", "куб"), ("лошадин", "лошадин"), ("столов", "ст"),
        ("чайн", "ч"), ("морск", "морск"), ("светов", "св"), ("тройск", "тройск"), ("золот", "тройск"), ("серебр", "тройск"),
        ("ртутн", "рт"), ("столб", "ст"), ("углов", "угл"), ("жидк", "жидк"), ("единиц", "е"), ("скорост", "скорость"),
    ];

    private static readonly HashSet<string> NounEndings =
    [
        "", "а", "у", "е", "ы", "и", "ь", "я", "ю", "й", "ов", "ев", "ей", "ам", "ям", "ах", "ях", "ом", "ем", "ой", "ою",
        "ами", "ями", "ию", "ия", "ий", "ии", "иях", "иям", "ием", "ью",
    ];

    private static readonly HashSet<string> Separators = ["в", "во", "to", "in", "into", "is", "are", "как"];

    private static readonly HashSet<string> RateWords =
        ["день", "неделю", "час", "минуту", "секунду", "год", "месяц", "сутки", "day", "week", "hour", "minute", "second", "month", "year"];

    private static readonly HashSet<string> PerWords = ["в", "на", "per", "за"];

    private static readonly HashSet<string> Fillers =
    [
        "сколько", "будет", "это", "равно", "равняется", "равен", "равна", "равны", "чему", "перевести", "переведи", "перевод",
        "конвертировать", "convert", "how", "many", "much", "what", "скок", "скока", "посчитай", "а", "a", "an", "the", "и", "примерно", "около", "one",
        "ну", "подскажи", "скажи", "пожалуйста", "пж", "плиз", "плз", "всего", "из",
        "скорость", "масса", "вес", "рост", "длина", "расстояние", "время", "объем", "площадь", "давление", "температура", "энергия",
        "мощность", "частота", "расход", "диагональ", "ширина", "высота", "путь",
    ];

    private static bool IsAscii(string s) => s.All(c => c < 128);

    /// <summary>Одно слово в коротком обозначении.</summary>
    private static string Token(string word)
    {
        if (word.Contains('/')) return string.Join("/", word.Split('/').Select(Token));
        if (AliasMap.TryGetValue(word, out var units)) return units.Count == 1 ? Primaries.GetValueOrDefault(word, word) : word;
        if (IsAscii(word))
        {
            foreach (var ending in new[] { "es", "s" })
            {
                if (word.Length > ending.Length + 1 && word.EndsWith(ending, StringComparison.Ordinal))
                {
                    var single = word[..^ending.Length];
                    if (AliasMap.ContainsKey(single)) return Primaries.GetValueOrDefault(single, single);
                }
            }
        }
        if (word.Length >= 3)
        {
            foreach (var (stem, shortName, _) in StemList)
                if (word.StartsWith(stem, StringComparison.Ordinal) && NounEndings.Contains(word[stem.Length..])) return shortName;
            foreach (var (stem, shortName) in Modifiers)
                if (word.StartsWith(stem, StringComparison.Ordinal) && word.Length - stem.Length <= 3) return shortName;
            if (word is "сил" or "сила" or "силы" or "силу" or "силе" or "силах" or "силами") return "сил";
            if (word is "ложка" or "ложки" or "ложек" or "ложку" or "ложке" or "ложкам" or "ложках") return "л";
            if (word is "света" or "свет") return "света";
        }
        return word;
    }

    /// <summary>Приводит запись единицы к виду таблицы: «кВт·ч» → «квт ч», «м²» → «м2», «км / ч» → «км/ч».</summary>
    private static string Clean(string text, bool lowercased = true)
    {
        var result = lowercased ? text.ToLowerInvariant() : text;
        foreach (var (from, to) in new[]
                 {
                     ("²", "2"), ("³", "3"), ("^", ""), ("µ", "u"), ("μ", "u"), ("·", " "), ("*", " "), ("⋅", " "), ("×", " "),
                     (".", " "), ("-", " "), ("‑", " "), ("–", " "), ("ё", "е"), ("’", "'"), ("º", "°"), ("˚", "°"), (" ", " "),
                 })
            result = result.Replace(from, to);
        result = Rx.Replace(result, @"\s*/\s*", "/");
        return string.Join(' ', result.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static List<Unit> Lookup(string phrase, string? original = null)
    {
        if (original != null && CasedMap.TryGetValue(Clean(original, false), out var exact)) return [exact];
        var words = Clean(phrase).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0 || words.Count > 6) return [];
        return Lookup(words);
    }

    private static List<Unit> Lookup(List<string> words)
    {
        if (words.Count == 1 && StemUnit(words[0]) is { } unit) return [unit];
        var tokens = words.Select(Token).ToList();
        var candidates = new List<string> { string.Join(' ', words), string.Join(' ', tokens) };
        var index = tokens.FindIndex(PerWords.Contains);
        if (index > 0 && index < tokens.Count - 1)
        {
            var left = string.Join(' ', tokens.Take(index));
            var right = string.Join(' ', tokens.Skip(index + 1));
            candidates.Add(left + "/" + right);
            candidates.Add(left + "/" + right.Replace("сто", "100"));
        }
        foreach (var candidate in candidates)
            if (AliasMap.TryGetValue(candidate, out var found)) return found;
        bool Degree(string w) => w.StartsWith("градус", StringComparison.Ordinal) || w is "по" or "of" or "град" or "deg" or "degree" or "degrees" or "°" || w == "гр" && words.Count > 1;
        if (words.Any(w => Degree(w) && w != "по" && w != "of") || words.Count > 1 && words.Any(Degree))
        {
            var rest = words.Where(w => !Degree(w)).ToList();
            if (rest.Count == 0)
                return words.All(w => w is "по" or "of") ? [] : AliasMap.GetValueOrDefault("цельсий", []).Concat(AliasMap.GetValueOrDefault("°", [])).ToList();
            return Lookup(rest).Where(u => u.Dimension is Dimension.Temperature or Dimension.Angle).ToList();
        }
        return [];
    }

    // Число

    private static readonly (string Pattern, double Factor)[] Multipliers =
    [
        (@"^(?:тыс\.?|тысяч[а-я]*)(?=\s|$)", 1e3), (@"^(?:млн\.?|миллион[а-я]*)(?=\s|$)", 1e6), (@"^(?:млрд\.?|миллиард[а-я]*)(?=\s|$)", 1e9),
    ];

    /// <summary>Число в начале: «1,5», «1 000», «1/2», «-40», «минус 5», «полтора», «5 тыс». Возвращает число и остаток строки.</summary>
    public static (double Value, string After)? LeadingNumber(string source, bool englishThousands)
    {
        var text = source.Trim(' ');
        var sign = 1.0;
        foreach (var word in new[] { "минус ", "minus " })
        {
            if (!text.StartsWith(word, StringComparison.Ordinal)) continue;
            sign = -1;
            text = text[word.Length..];
        }
        if (text.StartsWith("плюс ", StringComparison.Ordinal)) text = text[5..];
        (string, double)[] words =
        [
            ("полтора ", 1.5), ("полторы ", 1.5), ("пол ", 0.5), ("половина ", 0.5), ("половину ", 0.5),
            ("один ", 1), ("одна ", 1), ("одну ", 1), ("одно ", 1), ("три четверти ", 0.75), ("четверть ", 0.25),
            ("треть ", 1.0 / 3), ("два ", 2), ("две ", 2), ("три ", 3), ("четыре ", 4), ("пять ", 5), ("шесть ", 6),
            ("семь ", 7), ("восемь ", 8), ("девять ", 9), ("десять ", 10), ("двадцать ", 20), ("тридцать ", 30), ("сто ", 100), ("тысяча ", 1000),
        ];
        (string[] Parts, string Tail)? Groups(string pattern)
        {
            var m = Rx.Get(pattern).Match(text);
            if (!m.Success) return null;
            var parts = Enumerable.Range(1, m.Groups.Count - 1).Select(i => m.Groups[i].Success ? m.Groups[i].Value : "").ToArray();
            return (parts, text[(m.Index + m.Length)..]);
        }
        static double? Plain(string raw) => Num.Parse(raw.Replace(',', '.').Replace('−', '-').Replace('–', '-'));
        if (Groups(@"^(?:([-−–]?\d+(?:[.,]\d+)?)\s*[*·×⋅xх]\s*)?10\s*\^\s*\(?([-−–]?\d+)\)?") is { } sci && Plain(sci.Parts[1]) is { } power)
        {
            var mantissa = sci.Parts[0].Length == 0 ? 1 : Plain(sci.Parts[0]) ?? 1;
            return (sign * mantissa * Math.Pow(10, power), sci.Tail);
        }
        if (Groups(@"^(?:(\d+(?:[.,]\d+)?)\s*\*?\s*)?(?:пи|π|pi)(?:\s*/\s*(\d+))?(?=\s|$)") is { } pi)
        {
            var factor = pi.Parts[0].Length == 0 ? 1 : Plain(pi.Parts[0]) ?? 1;
            var divisor = pi.Parts[1].Length == 0 ? 1 : Plain(pi.Parts[1]) ?? 1;
            if (divisor != 0) return (sign * factor * Math.PI / divisor, pi.Tail);
        }
        foreach (var (word, value) in words)
        {
            if (!text.StartsWith(word, StringComparison.Ordinal)) continue;
            var rest = text[word.Length..];
            if (rest.StartsWith("с половиной ", StringComparison.Ordinal)) return (sign * (value + 0.5), rest[12..]);
            return (sign * value, rest);
        }
        if (text.StartsWith("пол", StringComparison.Ordinal) && text.Length > 5)
        {
            var first = text[3..].Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (first != null && Lookup(first).Count > 0) return (sign * 0.5, text[3..]);
        }
        var number = Rx.Get(@"^([-−–+]?\s*\d+\s*/\s*\d+(?=\s)|[-−–+]?\s*(?:(?:\d{1,3}(?:[  ]\d{3})+(?!\d)|\d+)(?:[.,]\d+)*|[.,]\d+)(?:e[-+]?\d+(?![a-zа-я]))?)").Match(text);
        if (!number.Success) return null;
        var raw = number.Value.Replace(" ", "").Replace(" ", "").Replace('−', '-').Replace('–', '-');
        var tail = text[(number.Index + number.Length)..];
        double result;
        if (raw.Contains('/'))
        {
            var parts = raw.Split('/').Select(Num.Parse).ToList();
            if (parts.Count != 2 || parts[0] is not { } a || parts[1] is not { } b || b == 0) return null;
            result = a / b;
        }
        else
        {
            if (Rx.Has(@"^[-+]?[1-9]\d{0,2}(,\d{3}){2,}(\.\d+)?$", raw) || Rx.Has(@"^[-+]?[1-9]\d{0,2}(,\d{3})+\.\d+$", raw)
                || englishThousands && Rx.Has(@"^[-+]?[1-9]\d{0,2}(,\d{3})+$", raw))
                raw = raw.Replace(",", "");
            else if (Rx.Has(@"^[-+]?\d{1,3}(\.\d{3}){2,}(,\d+)?$", raw))
                raw = raw.Replace(".", "").Replace(',', '.');
            else raw = raw.Replace(',', '.');
            if (raw.StartsWith('.')) raw = "0" + raw;
            if (Num.Parse(raw) is not { } parsed) return null;
            result = parsed;
        }
        var trimmed = tail.Trim(' ');
        foreach (var (pattern, factor) in Multipliers)
        {
            var m = Rx.Get(pattern, false).Match(trimmed);
            if (!m.Success) continue;
            result *= factor;
            tail = trimmed[(m.Index + m.Length)..];
            break;
        }
        return (sign * result, tail);
    }

    /// <summary>Строка без вопросов и вводных слов, связки вида «это сколько» и «=» заменены на «в».</summary>
    private static string Prepared(string input)
    {
        var text = input.ToLowerInvariant().Replace('ё', 'е').Replace(' ', ' ').Replace('\t', ' ').Trim();
        void Replace(string pattern, string with) => text = Rx.Replace(text, pattern, with);
        Replace(@"[?!.\s]+$", "");
        Replace(@"\s*=\s*\??\s*$", "");
        Replace(@"\\", "/");
        Replace(@"^(?:(?:а|ну|подскажи|скажи|пожалуйста|посчитай)\s+)+", "");
        Replace(@"^[a-zа-я]\s*=\s*(?=\d)", "");
        Replace(@"(?:\s+(?:пж|плиз|плз|пожалуйста|сколько\s+будет|это\s+сколько|сколько\s+это|сколько|будет|перевести|переведи))+$", "");
        Replace(@"\s+(?:перевести|переведи)\s+", " ");
        Replace(@"(\d)\s+с\s+половиной", "$1,5");
        Replace("полутора", "1,5");
        Replace(@"получас[а-я]*", "0,5 часа");
        Replace(@"(\d)(?!e[-+]?\d)(?=[a-zа-я])", "$1 ");
        Replace(@"^(?:(?:сколько|скок|скока|это|будет|чему|равен|равна|равно|перевести|переведи|перевод|конвертировать|convert|what|is|are|а|ну|подскажи|скажи|пожалуйста|посчитай|из|скорость|масса|вес|рост|длина|расстояние|время|объем|площадь|давление|температура|энергия|мощность|частота|расход|диагональ|ширина|высота|путь)\s+)+(?=[-−–+.,]?\s*\d|минус\s|плюс\s)", "");
        Replace(@"(\d)\s*['’′]\s*(\d+(?:[.,]\d+)?)\s*(?:[""”″]|'')?", "$1 ft $2 in ");
        Replace(@"(\d)\s*[""”″]", "$1 in ");
        Replace(@"(\d)\s*['’′]", "$1 ft ");
        Replace(@"\s*(=>|->|→|=)\s*\??\s*", " в ");
        Replace(@"\s+[-–—]\s+(?=это|сколько)", " ");
        Replace(@"\s+(?:is\s+|are\s+)?how\s+(?:many|much)\s+", " в ");
        Replace(@"\s+(?:это\s+)?(?:сколько|скок)(?:\s+это)?(?:\s+будет)?(?:\s+в)?\s+", " в ");
        Replace(@"\s+это\s+", " в ");
        Replace(@"\s+в(?:\s+в)+\s+", " в ");
        Replace(@"(^|\s)пол-", "$1пол ");
        return text.Trim(' ');
    }

    public static Conversion? Convert(string input)
    {
        var english = input.Any(Visor.Core.Text.IsAsciiLetter) && !input.ToLowerInvariant().Any(Visor.Core.Text.IsCyrillicLower);
        var leadWords = Prepared(input).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var askedHowMany = false;
        while (leadWords.Count > 1 && Fillers.Contains(leadWords[0]))
        {
            if (leadWords[0] is "сколько" or "скок" or "скока" or "how") askedHowMany = true;
            leadWords.RemoveAt(0);
        }
        var text = string.Join(' ', leadWords);
        var amount = 1.0;
        var body = text;
        var hasNumber = false;
        if (LeadingNumber(text, english) is { } number)
        {
            amount = number.Value;
            body = number.After;
            hasNumber = true;
        }
        var words = body.Replace("º", "°").Replace("˚", "°").Replace("°", " ° ").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var joined = MergeDegrees(words);
        if (joined.Count == 0) return null;
        var originals = OriginalWords(input, joined.Count);

        List<Unit> Phrase(List<string> source, string? original = null)
        {
            var direct = Lookup(string.Join(' ', source), original);
            if (direct.Count > 0) return direct;
            var trimmed = source.ToList();
            while (trimmed.Count > 1 && Fillers.Contains(trimmed[^1])) trimmed.RemoveAt(trimmed.Count - 1);
            while (trimmed.Count > 1 && (Fillers.Contains(trimmed[0]) || Separators.Contains(trimmed[0]) && (trimmed[0] != "in" || trimmed[1].Length > 0 && char.IsDigit(trimmed[1][0]))))
                trimmed.RemoveAt(0);
            return trimmed.Count == source.Count ? [] : Lookup(string.Join(' ', trimmed));
        }
        string TrimmedText(List<string> source)
        {
            var trimmed = source.ToList();
            while (trimmed.Count > 1 && (Fillers.Contains(trimmed[0]) || Separators.Contains(trimmed[0]))) trimmed.RemoveAt(0);
            return string.Join(' ', trimmed);
        }

        // Одна температура без второй шкалы: «100 по фаренгейту», «72 f», «36,6 в фаренгейтах».
        if (hasNumber && !joined.Skip(1).Any(Separators.Contains))
        {
            var toScale = joined.Count > 1 && Separators.Contains(joined[0]);
            var only = toScale ? joined.Skip(1).ToList() : joined;
            var clear = only.Count > 1 || only.FirstOrDefault() is { } f && (f.Length >= 3 || f is "f" or "°f" or "°c" or "°с" or "°k");
            if (!only.Any(Separators.Contains) && clear && Phrase(only).FirstOrDefault() is { Dimension: Dimension.Temperature } unit
                && AliasMap["цельсий"].FirstOrDefault() is { } celsius && AliasMap["фаренгейт"].FirstOrDefault() is { } fahrenheit)
            {
                var isCelsius = unit.Symbol == celsius.Symbol;
                var (from, to) = toScale ? (isCelsius ? fahrenheit : celsius, unit) : (unit, isCelsius ? fahrenheit : celsius);
                if (Pair([from], [to], amount) is { } found) return found;
            }
        }
        if (joined.Count < 2) return null;
        // Цель впереди: «в км 5 миль», «сколько в 5 милях км», «сколько в часе минут».
        if (!hasNumber && joined.Count >= 3 && joined[0] is "в" or "во" or "in")
        {
            var rest = joined.Skip(1).ToList();
            for (var cut = 1; cut < rest.Count; cut++)
            {
                var head = rest.Take(cut).ToList();
                var tail = rest.Skip(cut).ToList();
                if (LeadingNumber(string.Join(' ', tail), english) is { } n1)
                {
                    if (Pair(Lookup(n1.After), Phrase(head), n1.Value) is { } found) return found;
                }
                else if (LeadingNumber(string.Join(' ', head), english) is { } n2)
                {
                    if (Pair(Lookup(n2.After), Phrase(tail), n2.Value) is { } found) return found;
                }
                else if (Pair(Phrase(head), Phrase(tail), 1) is { } found) return found;
            }
        }
        for (var index = 1; index < joined.Count - 1; index++)
        {
            if (!Separators.Contains(joined[index])) continue;
            var leftWords = joined.Take(index).ToList();
            var rightWords = joined.Skip(index + 1).ToList();
            var target = rightWords.Where(w => w is not ("a" or "an" or "the")).ToList();
            if (hasNumber && !askedHowMany && target.Count == 1 && RateWords.Contains(target[0])) continue;
            if (!hasNumber && LeadingNumber(TrimmedText(rightWords), english) is { } n)
            {
                if (Pair(Lookup(n.After), Phrase(leftWords), n.Value) is { } found) return found;
                continue;
            }
            var left = Phrase(leftWords, originals == null ? null : string.Join(' ', originals.Take(index)));
            var right = Phrase(rightWords, originals == null ? null : string.Join(' ', originals.Skip(index + 1)));
            if (right.Count == 0) continue;
            var total = amount;
            var compound = false;
            var signs = new Dictionary<string, double> { ["+"] = 1, ["плюс"] = 1, ["-"] = -1, ["−"] = -1, ["–"] = -1, ["минус"] = -1 };
            if (left.Count == 0 && hasNumber)
            {
                var split = leftWords.FindIndex(w => w.Length > 0 && char.IsDigit(w[0]) || signs.ContainsKey(w));
                if (split > 0)
                {
                    var from = signs.ContainsKey(leftWords[split]) ? split + 1 : split;
                    if (LeadingNumber(string.Join(' ', leftWords.Skip(from)), english) is { } second)
                    {
                        var direction = signs.TryGetValue(leftWords[split], out var sg) ? sg : amount < 0 ? -1 : 1;
                        var big = Lookup(string.Join(' ', leftWords.Take(split)));
                        var restText = second.After.Trim(' ');
                        var small = restText.Length == 0 ? (big.FirstOrDefault()?.Symbol == "фут" ? AliasMap.GetValueOrDefault("дюйм", []) : []) : Lookup(restText);
                        if (restText is "м" or "m" && big.Any(u => u.Dimension == Dimension.Time)) small = AliasMap.GetValueOrDefault("мин", []);
                        foreach (var first in big)
                        {
                            if (small.FirstOrDefault(u => u.Dimension == first.Dimension) is not { } other || other.Ratio(first) is not { } ratio) continue;
                            left = [first];
                            total = amount + direction * second.Value * ratio;
                            compound = true;
                            break;
                        }
                    }
                }
            }
            if (left.Count == 0) continue;
            if (!hasNumber && askedHowMany && Pair(right, left, 1) is { } asked) return asked;
            if (Pair(left, right, total, compound) is { } result) return result;
        }
        return null;
    }

    private static Conversion? Pair(List<Unit> from, List<Unit> to, double amount, bool allowSame = false)
    {
        foreach (var source in from)
        {
            if (to.FirstOrDefault(u => u.Dimension == source.Dimension) is not { } target || !allowSame && target.Symbol == source.Symbol) continue;
            if (source.ToBase(amount) is not { } b || target.FromBase(b) is not { } result || !double.IsFinite(result)) continue;
            return new Conversion(amount, source, target, result);
        }
        return null;
    }

    private static List<string> MergeDegrees(List<string> words)
    {
        var result = new List<string>();
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i] == "°" && i + 1 < words.Count && words[i + 1] is "c" or "с" or "f" or "k" or "ф" or "к")
            {
                result.Add("°" + words[i + 1]);
                i++;
            }
            else result.Add(words[i]);
        }
        return result;
    }

    private static List<string>? OriginalWords(string source, int count)
    {
        var all = Rx.Replace(Rx.Replace(source.Trim(), @"[?!.\s]+$", ""), @"(\d)(?=[A-Za-zА-Яа-я])", "$1 ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        return all.Count >= count ? all.Skip(all.Count - count).ToList() : null;
    }

    /// <summary>Начинается ли текст после числа с единицы: тогда это не валюта («1 час в рублях», «100 кал в тг»).</summary>
    public static bool StartsWithUnit(string input)
    {
        if (LeadingNumber(Prepared(input), false) is not { } number) return false;
        var all = Clean(number.After).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (all.Count == 0 || all[0].Length < 2) return false;
        var first = all[0];
        var phrase = all.TakeWhile(w => !Separators.Contains(w)).ToList();
        if (phrase.Count > 4 || Lookup(phrase).Count == 0) return false;
        if (phrase.Count > 1) return true;
        HashSet<string> money = ["фунт", "унция", "oz", "lb", "lbs", "pound", "pounds", "ст", "кар", "тонн", "тон", "лет", "ат", "at", "st",
            "in", "mi", "pc", "us", "ms", "mo", "ар", "га", "мк", "an", "one", "the", "are", "is", "to"];
        if (money.Contains(first) || money.Contains(Token(first))) return false;
        return Lookup([first]).Count > 0;
    }

    // Показ

    private static readonly Dictionary<char, char> Superscripts = new()
    {
        ['-'] = '⁻', ['0'] = '⁰', ['1'] = '¹', ['2'] = '²', ['3'] = '³', ['4'] = '⁴', ['5'] = '⁵', ['6'] = '⁶', ['7'] = '⁷', ['8'] = '⁸', ['9'] = '⁹',
    };

    /// <summary>Запись «1,6·10⁻¹⁹» для очень больших и очень малых чисел.</summary>
    public static string Scientific(double value, int digits)
    {
        var exponent = (int)Math.Floor(Math.Log10(Math.Abs(value)));
        var mantissa = value / Math.Pow(10, exponent);
        if (Math.Abs(mantissa) >= 10 - Math.Pow(10, -digits) / 2) { mantissa /= 10; exponent++; }
        var power = new string(exponent.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(c => Superscripts.GetValueOrDefault(c, c)).ToArray());
        return Num.Local(mantissa, digits) + "·10" + power;
    }

    /// <summary>Число для ответа: 2 знака у больших, 4 у обычных, 4 значащие цифры у малых, степень десяти у крайних.</summary>
    public static string Format(double value)
    {
        value = Math.Abs(value) < 1e6 ? value * (1 + 1e-13) : value;
        var size = Math.Abs(value);
        if (size == 0) return "0";
        if (size >= 1e15 || size < 1e-9) return Scientific(value, 4);
        if (size >= 100) return Num.Local(value, 2);
        if (size >= 0.01) return Num.Local(value, 4);
        return Num.Local(value, Math.Min(12, 3 - (int)Math.Floor(Math.Log10(size))));
    }

    public static string Text(double value, Unit unit) =>
        unit.Symbol is "°" or "′" or "″" ? Format(value) + unit.Symbol : $"{Format(value)} {unit.Label(value)}";
}
