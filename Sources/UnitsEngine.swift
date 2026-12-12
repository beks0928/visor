import Foundation

/// Перевод единиц для «Инструментов»: «5 миль в км», «100 килокалорий в калории», «72 фаренгейта в градусы»,
/// «10 метров в секунду в км/ч», «3 м2 в см2», «сколько грамм в унции», «5 футов 10 дюймов в см».
///
/// Как устроен разбор. Текст после числа делится на слова. Каждое слово приводится к короткому обозначению:
/// «километров» → «км», «часа» → «ч», «квадратных» → «кв». Получившаяся фраза («кв м», «км/ч») ищется в таблице.
/// Слово-связка («в», «to», «=») может стоять и внутри единицы («метров в секунду»), поэтому перебираются все связки,
/// пока слева и справа не окажутся единицы одной величины. У одного обозначения бывает несколько значений
/// («с» это градус Цельсия и секунда, «г» это грамм и год): выбирается то, которое подходит к соседней единице.
enum UnitsEngine {
    enum Dimension: Sendable {
        case length, mass, volume, speed, data, dataRate, temperature, energy, time, area, pressure, power, force, frequency, angle, fuel,
             density, current, resistance, charge
    }

    enum Scale: Sendable {
        /// Сколько базовых единиц в одной этой.
        case linear(Double)
        /// 0 это °C, 1 это °F, 2 это K.
        case temperature(Int)
        /// Расход топлива: значение в л/100 км равно `k / x`.
        case reciprocal(Double)
    }

    struct Unit: Sendable {
        let dimension: Dimension
        let scale: Scale
        let symbol: String

        func toBase(_ value: Double) -> Double? {
            switch scale {
            case .linear(let factor): return value * factor
            case .temperature(let kind): return kind == 1 ? (value - 32) * 5 / 9 : kind == 2 ? value - 273.15 : value
            case .reciprocal(let k): return value == 0 ? nil : k / value
            }
        }

        func fromBase(_ value: Double) -> Double? {
            switch scale {
            case .linear(let factor): return value / factor
            case .temperature(let kind): return kind == 1 ? value * 9 / 5 + 32 : kind == 2 ? value + 273.15 : value
            case .reciprocal(let k): return value == 0 ? nil : k / value
            }
        }

        /// Обозначение для ответа: по-английски, когда интерфейс английский.
        var shown: String {
            guard UnitsEngine.english else { return symbol }
            if let english = UnitsEngine.englishSymbols[symbol] { return english }
            // Площадь и объём из длины: «км²» → «km²».
            if let power = symbol.last, power == "²" || power == "³", let base = UnitsEngine.englishSymbols[String(symbol.dropLast())] {
                return base + String(power)
            }
            return symbol
        }

        /// Подпись по числу: «1 год», «2 года», «5 лет». У дробных и у остальных единиц подпись одна.
        func label(for value: Double) -> String {
            if UnitsEngine.english {
                guard let forms = UnitsEngine.englishPlurals[symbol] else { return shown }
                return value == 1 ? forms.0 : forms.1
            }
            guard let forms = UnitsEngine.plurals[symbol], value == value.rounded(), abs(value) < 1e9 else { return symbol }
            let n = Int(abs(value)) % 100, last = n % 10
            if n >= 11, n <= 14 { return forms.2 }
            return last == 1 ? forms.0 : (2...4).contains(last) ? forms.1 : forms.2
        }

        /// Сколько целевых единиц в одной этой; nil у температуры и расхода, где одного множителя нет.
        func ratio(to other: Unit) -> Double? {
            guard case .linear(let mine) = scale, case .linear(let theirs) = other.scale else { return nil }
            return mine / theirs
        }
    }

    struct Conversion: Sendable {
        let amount: Double
        let from: Unit
        let to: Unit
        let result: Double
    }

    /// Ответы по-английски, когда интерфейс английский. Самопроверка в Snapshot включает русский принудительно,
    /// потому что её ожидаемые ответы записаны по-русски.
    nonisolated(unsafe) static var forceRussian = false
    nonisolated static var english: Bool { !forceRussian && !L10n.russian }

    /// Английские обозначения. Чего здесь нет, показывается как есть (°C, psi, mpg, hp).
    fileprivate static let englishSymbols: [String: String] = [
        "нм": "nm", "мкм": "µm", "мм": "mm", "см": "cm", "дм": "dm", "м": "m", "км": "km", "дюйм": "in", "фут": "ft", "ярд": "yd",
        "миль": "mi", "мор. миль": "nmi", "а. е.": "au", "св. лет": "ly", "пк": "pc",
        "мкг": "µg", "мг": "mg", "г": "g", "кг": "kg", "ц": "q", "т": "t", "кар": "ct", "унц": "oz", "тр. унц": "oz t", "фунт": "lb",
        "стоун": "st", "пуд": "pood",
        "мл": "ml", "сл": "cl", "дл": "dl", "л": "L", "ч. л.": "tsp", "ст. л.": "tbsp", "ч. л. (США)": "tsp (US)", "ст. л. (США)": "tbsp (US)",
        "чашек": "cups", "стак": "glasses", "жидк. унц": "fl oz", "пинт": "pt", "кварт": "qt", "галл": "gal", "барр": "bbl",
        "м/с": "m/s", "см/с": "cm/s", "км/мин": "km/min", "км/ч": "km/h", "км/с": "km/s", "м/мин": "m/min", "миль/ч": "mph", "фут/с": "ft/s",
        "уз": "kn", "Мах": "Mach",
        "бит": "bit", "кбит": "kbit", "Мбит": "Mbit", "Гбит": "Gbit", "Б": "B", "КБ": "KB", "МБ": "MB", "ГБ": "GB", "ТБ": "TB", "ПБ": "PB",
        "КиБ": "KiB", "МиБ": "MiB", "ГиБ": "GiB", "ТиБ": "TiB",
        "бит/с": "bit/s", "кбит/с": "kbit/s", "Мбит/с": "Mbit/s", "Гбит/с": "Gbit/s", "Б/с": "B/s", "КБ/с": "KB/s", "МБ/с": "MB/s", "ГБ/с": "GB/s",
        "Дж": "J", "кДж": "kJ", "МДж": "MJ", "ГДж": "GJ", "кал": "cal", "ккал": "kcal", "Вт·ч": "Wh", "кВт·ч": "kWh",
        "эВ": "eV", "кэВ": "keV", "МэВ": "MeV", "ГэВ": "GeV", "БТЕ": "BTU",
        "нс": "ns", "мкс": "µs", "мс": "ms", "с": "s", "мин": "min", "ч": "h", "сут": "days", "нед": "weeks", "мес": "months", "лет": "years",
        "век": "centuries", "сот.": "ares", "га": "ha", "акр": "acres",
        "Па": "Pa", "гПа": "hPa", "кПа": "kPa", "МПа": "MPa", "мПа": "mPa", "ГПа": "GPa", "бар": "bar", "мбар": "mbar", "атм": "atm",
        "ат": "at", "мм рт. ст.": "mmHg", "торр": "Torr",
        "Вт": "W", "кВт": "kW", "МВт": "MW", "мВт": "mW", "ГВт": "GW", "л. с.": "PS",
        "Н": "N", "мН": "mN", "кН": "kN", "МН": "MN", "кгс": "kgf", "тс": "tf", "дин": "dyn",
        "Гц": "Hz", "кГц": "kHz", "МГц": "MHz", "ГГц": "GHz", "ТГц": "THz", "об/мин": "rpm", "об/с": "rps", "рад": "rad", "об": "rev",
        "кг/м³": "kg/m³", "г/см³": "g/cm³", "г/л": "g/L",
        "мА": "mA", "А": "A", "кА": "kA", "Ом": "Ω", "кОм": "kΩ", "МОм": "MΩ", "мА·ч": "mAh", "А·ч": "Ah", "л/100 км": "L/100 km", "км/л": "km/L",
    ]

    /// Английские слова с числом: «1 year», «2 years».
    fileprivate static let englishPlurals: [String: (String, String)] = [
        "лет": ("year", "years"), "мес": ("month", "months"), "нед": ("week", "weeks"), "сут": ("day", "days"), "век": ("century", "centuries"),
        "чашек": ("cup", "cups"), "стак": ("glass", "glasses"), "сот.": ("are", "ares"), "акр": ("acre", "acres"),
    ]

    fileprivate static let plurals: [String: (String, String, String)] = [
        "лет": ("год", "года", "лет"), "миль": ("миля", "мили", "миль"), "чашек": ("чашка", "чашки", "чашек"),
        "св. лет": ("св. год", "св. года", "св. лет"), "мор. миль": ("мор. миля", "мор. мили", "мор. миль"),
        "век": ("век", "века", "веков"),
    ]

    // MARK: Таблица

    /// `aliases`: точные обозначения через «|», первое главное (в него превращаются слова по основам).
    /// `stems`: основы русских слов через «|»: «калори» покрывает «калория», «калорий», «калориях».
    /// `cased`: обозначения, где важен регистр: «Mb» это мегабит, «мПа» это миллипаскаль.
    private struct Entry {
        let unit: Unit
        let aliases: [String]
        let stems: [String]
        let cased: [String]
    }

    private static func u(_ dimension: Dimension, _ factor: Double, _ symbol: String, _ aliases: String, stems: String = "", cased: String = "") -> Entry {
        Entry(unit: Unit(dimension: dimension, scale: .linear(factor), symbol: symbol),
              aliases: aliases.split(separator: "|").map(String.init), stems: stems.split(separator: "|").map(String.init),
              cased: cased.split(separator: "|").map(String.init))
    }

    private static func special(_ dimension: Dimension, _ scale: Scale, _ symbol: String, _ aliases: String, stems: String = "") -> Entry {
        Entry(unit: Unit(dimension: dimension, scale: scale, symbol: symbol),
              aliases: aliases.split(separator: "|").map(String.init), stems: stems.split(separator: "|").map(String.init), cased: [])
    }

    private static let year = 365.0 * 86400

    /// Порядок важен: у обозначения с несколькими значениями первым идёт то, что выбирается по умолчанию.
    private static let entries: [Entry] = {
        var list: [Entry] = [
            // Длина, база метр.
            u(.length, 1e-10, "Å", "å|angstrom", stems: "ангстрем"),
            u(.length, 1e-9, "нм", "нм|nm|nanometer|nanometre", stems: "нанометр"),
            u(.length, 1e-6, "мкм", "мкм|um|micron|micrometer|micrometre|мк", stems: "микрометр|микрон"),
            u(.length, 0.001, "мм", "мм|mm|millimeter|millimetre", stems: "миллиметр|милиметр"),
            u(.length, 0.01, "см", "см|cm|centimeter|centimetre", stems: "сантиметр"),
            u(.length, 0.1, "дм", "дм|dm|decimeter|decimetre", stems: "дециметр"),
            u(.length, 1, "м", "м|m|meter|metre", stems: "метр"),
            u(.length, 1000, "км", "км|km|kilometer|kilometre", stems: "километр|киллометр|километ"),
            u(.length, 0.0254, "дюйм", "дюйм|inch|inches|in|″|\"", stems: "дюйм"),
            u(.length, 0.3048, "фут", "фут|ft|foot|feet|'|фт", stems: "фут"),
            u(.length, 0.9144, "ярд", "ярд|yd|yard", stems: "ярд"),
            u(.length, 1609.344, "миль", "миля|mi|mile|мили|миль|милю|миле|милях|милей|милям|милями"),
            u(.length, 1852, "мор. миль", "морск миля|миля морск|nmi|nautical миля|м миля", cased: "NM"),
            u(.length, 149_597_870_700, "а. е.", "а е|ае|au|ua|astronomical unit"),
            u(.length, 9_460_730_472_580_800, "св. лет", "св год|св г|ly|light год|lightyear"),
            u(.length, 3.0856775814913673e16, "пк", "пк|pc|parsec", stems: "парсек"),
            // Масса, база килограмм.
            u(.mass, 1e-9, "мкг", "мкг|mcg|ug|microgram", stems: "микрограмм"),
            u(.mass, 1e-6, "мг", "мг|mg|milligram", stems: "миллиграмм|милиграмм|миллиграм|милиграм"),
            u(.mass, 0.001, "г", "г|g|гр|gram|gramme", stems: "грамм|грам"),
            u(.mass, 1, "кг", "кг|kg|kilogram|кило|kilo", stems: "килограмм|килограм"),
            u(.mass, 100, "ц", "ц|q|quintal", stems: "центнер"),
            u(.mass, 1000, "т", "т|t|ton|tonne|тонн|тон", stems: "тонн"),
            u(.mass, 0.0002, "кар", "кар|ct|carat|карат", stems: "карат"),
            u(.mass, 0.028349523125, "унц", "унция|oz|ounce|унц", stems: "унци"),
            u(.mass, 0.0311034768, "тр. унц", "тройск унция|унция тройск|ozt|oz t|troy унция|troy oz"),
            u(.mass, 0.45359237, "фунт", "фунт|lb|lbs|pound", stems: "фунт"),
            u(.mass, 6.35029318, "стоун", "стоун|st|stone", stems: "стоун"),
            u(.mass, 16.3804964, "пуд", "пуд", stems: "пуд"),
            // Объём, база литр.
            u(.volume, 0.001, "мл", "мл|ml|milliliter|millilitre", stems: "миллилитр|милилитр"),
            u(.volume, 0.01, "сл", "сл|cl"),
            u(.volume, 0.1, "дл", "дл|dl", stems: "децилитр"),
            u(.volume, 1, "л", "л|l|liter|litre|ltr", stems: "литр"),
            u(.volume, 1000, "м³", "м3|куб|m3|cbm|кубов|куба|кубе|кубах|кубы", stems: "кубометр"),
            u(.volume, 0.005, "ч. л.", "ч л|чл"),
            u(.volume, 0.015, "ст. л.", "ст л"),
            u(.volume, 0.00492892159375, "ч. л. (США)", "tsp|teaspoon"),
            u(.volume, 0.01478676478125, "ст. л. (США)", "tbsp|tablespoon"),
            u(.volume, 0.2365882365, "чашек", "чашка|cup|чашек", stems: "чашк"),
            u(.volume, 0.2, "стак", "стакан|ст", stems: "стакан"),
            u(.volume, 0.0295735295625, "жидк. унц", "жидк унция|fl oz|floz|fluid ounce|fluid унция|унция|oz"),
            u(.volume, 0.473176473, "пинт", "пинта|pt|pint", stems: "пинт"),
            u(.volume, 0.946352946, "кварт", "кварта|qt|quart", stems: "кварт"),
            u(.volume, 3.785411784, "галл", "галлон|gal|gallon|галл", stems: "галлон|галон"),
            u(.volume, 158.987294928, "барр", "баррель|bbl|barrel", stems: "баррел"),
            // Скорость, база м/с.
            u(.speed, 1, "м/с", "м/с|m/s|m/с|м/c|mps|м с"),
            u(.speed, 0.01, "см/с", "см/с|cm/s|см/c"),
            u(.speed, 1000.0 / 60, "км/мин", "км/мин|km/min"),
            u(.speed, 1000.0 / 3600, "км/ч", "км/ч|km/h|kmh|kph|kmph|км ч|кмч"),
            u(.speed, 1000, "км/с", "км/с|km/s|км/c"),
            u(.speed, 1.0 / 60, "м/мин", "м/мин|m/min|m/мин"),
            u(.speed, 0.44704, "миль/ч", "миля/ч|mph|миль/ч|mi/h"),
            u(.speed, 0.3048, "фут/с", "фут/с|ft/s|fps|фут/c"),
            u(.speed, 1852.0 / 3600, "уз", "узел|kn|kt|knot|узла|узлов|узлы|узлах|узлам|уз"),
            u(.speed, 340.29, "Мах", "мах|mach|маха|махов"),
            u(.speed, 299_792_458, "c", "скорость света|speed of light|lightspeed|c|с"),
            // Данные, база байт.
            u(.data, 0.125, "бит", "бит|bit|бита|битов|битах|биты", cased: "b"),
            u(.data, 125, "кбит", "кбит|kbit", stems: "килобит", cased: "Kb"),
            u(.data, 125_000, "Мбит", "мбит|mbit", stems: "мегабит", cased: "Mb"),
            u(.data, 1.25e8, "Гбит", "гбит|gbit", stems: "гигабит", cased: "Gb"),
            u(.data, 1, "Б", "байт|b|byte|б", stems: "байт"),
            u(.data, 1e3, "КБ", "кб|kb|kbyte|kilobyte|кбайт", stems: "килобайт"),
            u(.data, 1e6, "МБ", "мб|mb|mbyte|megabyte|мбайт|мег|мега|мегов", stems: "мегабайт"),
            u(.data, 1e9, "ГБ", "гб|gb|gbyte|gigabyte|гбайт|гиг|гига|гигов", stems: "гигабайт"),
            u(.data, 1e12, "ТБ", "тб|tb|tbyte|terabyte|тбайт", stems: "терабайт"),
            u(.data, 1e15, "ПБ", "пб|pb|petabyte", stems: "петабайт"),
            u(.data, 1024, "КиБ", "киб|kib|kibibyte", stems: "кибибайт"),
            u(.data, 1_048_576, "МиБ", "миб|mib|mebibyte", stems: "мебибайт"),
            u(.data, 1_073_741_824, "ГиБ", "гиб|gib|gibibyte", stems: "гибибайт"),
            u(.data, 1_099_511_627_776, "ТиБ", "тиб|tib|tebibyte", stems: "тебибайт"),
            // Скорость передачи, база бит/с.
            u(.dataRate, 1, "бит/с", "бит/с|bps|бит/c"),
            u(.dataRate, 1e3, "кбит/с", "кбит/с|kbps|кбит/c"),
            u(.dataRate, 1e6, "Мбит/с", "мбит/с|mbps|мбит/c"),
            u(.dataRate, 1e9, "Гбит/с", "гбит/с|gbps|гбит/c"),
            u(.dataRate, 8, "Б/с", "байт/с|б/с|b/с"),
            u(.dataRate, 8e3, "КБ/с", "кб/с|кб/c"),
            u(.dataRate, 8e6, "МБ/с", "мб/с|мб/c"),
            u(.dataRate, 8e9, "ГБ/с", "гб/с|гб/c"),
            // Температура.
            special(.temperature, .temperature(0), "°C", "цельсий|c|с|°c|°с|celsius|centigrade", stems: "цельси"),
            special(.temperature, .temperature(1), "°F", "фаренгейт|f|°f|fahrenheit|farenheit|ф", stems: "фаренгейт|фарингейт|фаренгет"),
            special(.temperature, .temperature(2), "K", "кельвин|k|°k|kelvin|к", stems: "кельвин"),
            // Энергия, база джоуль. Калория термохимическая, 4,184 Дж: как на этикетках и в поисковиках.
            u(.energy, 1, "Дж", "дж|j|joule", stems: "джоул"),
            u(.energy, 1e3, "кДж", "кдж|kj|kilojoule", stems: "килоджоул"),
            u(.energy, 1e6, "МДж", "мдж|mj|megajoule", stems: "мегаджоул"),
            u(.energy, 1e9, "ГДж", "гдж|gj", stems: "гигаджоул"),
            u(.energy, 4.184, "кал", "кал|cal|calorie", stems: "калори"),
            u(.energy, 4184, "ккал", "ккал|kcal|kilocalorie", stems: "килокалори"),
            u(.energy, 3600, "Вт·ч", "вт ч|втч|wh|вт/ч"),
            u(.energy, 3.6e6, "кВт·ч", "квт ч|квтч|kwh|kw h|квт/ч"),
            u(.energy, 1.602176634e-19, "эВ", "эв|ev|electronvolt", stems: "электронвольт"),
            u(.energy, 1.602176634e-16, "кэВ", "кэв|kev"),
            u(.energy, 1.602176634e-13, "МэВ", "мэв|mev"),
            u(.energy, 1.602176634e-10, "ГэВ", "гэв|gev"),
            u(.energy, 1055.05585262, "БТЕ", "бте|btu"),
            // Время, база секунда. Год 365 суток, месяц двенадцатая часть года.
            u(.time, 1e-9, "нс", "нс|ns|nanosecond", stems: "наносекунд"),
            u(.time, 1e-6, "мкс", "мкс|us|microsecond", stems: "микросекунд"),
            u(.time, 1e-3, "мс", "мс|ms|millisecond|msec", stems: "миллисекунд|милисекунд"),
            u(.time, 1, "с", "с|сек|s|sec|second|c", stems: "секунд"),
            u(.time, 60, "мин", "мин|min|minute", stems: "минут"),
            u(.time, 3600, "ч", "ч|h|hr|hour", stems: "час"),
            u(.time, 86400, "сут", "сут|д|дн|d|day|день|дня|дней|дни|дням|днях|дне|дню|сутки|суток|суткам|сутках"),
            u(.time, 604_800, "нед", "нед|wk|week", stems: "недел"),
            u(.time, year / 12, "мес", "мес|mo|month", stems: "месяц"),
            u(.time, year, "лет", "год|г|y|yr|year|лет|года|годы|годов|году|годах"),
            u(.time, year * 100, "век", "век|century|centuries|века|веков|веке", stems: "столети"),
            // Площадь, база м². Единицы вида «м2», «кв м», «квадратных метров» добавляются ниже.
            u(.area, 100, "сот.", "сотка|ар|are|а|соток", stems: "сотк"),
            u(.area, 10_000, "га", "га|ha|hectare", stems: "гектар"),
            u(.area, 4046.8564224, "акр", "акр|ac|acre", stems: "акр"),
            u(.area, 0.09290304, "фут²", "sqft"),
            u(.area, 1, "м²", "квадрат|квадратов|квадрата"),
            // Давление, база паскаль.
            u(.pressure, 1, "Па", "па|pa|pascal", stems: "паскал"),
            u(.pressure, 100, "гПа", "гпа|hpa", stems: "гектопаскал", cased: "гПа"),
            u(.pressure, 1e3, "кПа", "кпа|kpa", stems: "килопаскал"),
            u(.pressure, 1e6, "МПа", "мпа|mpa", stems: "мегапаскал", cased: "МПа"),
            u(.pressure, 1e-3, "мПа", "", stems: "миллипаскал", cased: "мПа"),
            u(.pressure, 1e9, "ГПа", "gpa", stems: "гигапаскал", cased: "ГПа"),
            u(.pressure, 1e5, "бар", "бар|bar|бара|баров|барах"),
            u(.pressure, 100, "мбар", "мбар|mbar", stems: "миллибар"),
            u(.pressure, 101_325, "атм", "атм|atm|atmosphere", stems: "атмосфер"),
            u(.pressure, 98_066.5, "ат", "ат|at|кгс/см2"),
            u(.pressure, 133.322387415, "мм рт. ст.", "мм рт ст|ммртст|mmhg|мм hg"),
            u(.pressure, 101_325.0 / 760, "торр", "торр|torr"),
            u(.pressure, 6894.757293168, "psi", "psi|фунт/дюйм2|lbf/in2"),
            // Мощность, база ватт.
            u(.power, 1, "Вт", "вт|w|watt", stems: "ватт"),
            u(.power, 1e3, "кВт", "квт|kw|kilowatt", stems: "киловатт"),
            u(.power, 1e6, "МВт", "мвт|megawatt", stems: "мегаватт", cased: "МВт|MW"),
            u(.power, 1e-3, "мВт", "", stems: "милливатт", cased: "мВт|mW"),
            u(.power, 1e9, "ГВт", "гвт|gw", stems: "гигаватт"),
            u(.power, 735.49875, "л. с.", "л с|лс|лошадин сил|лошадин л с|ps|cv|сил|лошадей"),
            u(.power, 745.69987158227022, "hp", "hp|bhp|horsepower"),
            // Сила, база ньютон.
            u(.force, 1, "Н", "н|n|newton", stems: "ньютон"),
            u(.force, 1e-3, "мН", "", stems: "миллиньютон", cased: "мН|mN"),
            u(.force, 1e3, "кН", "кн|kn", stems: "килоньютон"),
            u(.force, 1e6, "МН", "", stems: "меганьютон", cased: "МН|MN"),
            u(.force, 9.80665, "кгс", "кгс|kgf|кг сил"),
            u(.force, 9806.65, "тс", "тс|tf|т сил"),
            u(.force, 1e-5, "дин", "дин|dyn|дина|дины"),
            u(.force, 4.4482216152605, "lbf", "lbf|фунт сил"),
            // Частота, база герц.
            u(.frequency, 1, "Гц", "гц|hz|hertz", stems: "герц"),
            u(.frequency, 1e3, "кГц", "кгц|khz", stems: "килогерц"),
            u(.frequency, 1e6, "МГц", "мгц|mhz", stems: "мегагерц"),
            u(.frequency, 1e9, "ГГц", "ггц|ghz", stems: "гигагерц"),
            u(.frequency, 1e12, "ТГц", "тгц|thz", stems: "терагерц"),
            u(.frequency, 1.0 / 60, "об/мин", "оборот/мин|rpm|об/мин"),
            u(.frequency, 1, "об/с", "оборот/с|rps|об/с|оборот/c"),
            // Угол, база радиан.
            u(.angle, .pi / 180, "°", "°|угл градус"),
            u(.angle, 1, "рад", "рад|rad|radian", stems: "радиан"),
            u(.angle, .pi / 10800, "′", "угл мин|arcmin|′"),
            u(.angle, .pi / 648_000, "″", "угл с|arcsec|угл сек"),
            u(.angle, 2 * .pi, "об", "оборот|об|rev|turn|оборота|оборотов|обороты"),
            // Плотность, база кг/м³.
            u(.density, 1, "кг/м³", "кг/м3|kg/m3|кг/куб м"),
            u(.density, 1000, "г/см³", "г/см3|g/cm3|г/мл|g/ml|кг/л|kg/l|г/куб см|т/м3"),
            u(.density, 1, "г/л", "г/л|g/l"),
            // Ток, сопротивление, заряд.
            u(.current, 1e-3, "мА", "ма|ma", stems: "миллиампер"),
            u(.current, 1, "А", "ампер|a|а|amp", stems: "ампер"),
            u(.current, 1e3, "кА", "ка|ka", stems: "килоампер"),
            u(.resistance, 1, "Ом", "ом|ohm|ома|омов|омах"),
            u(.resistance, 1e3, "кОм", "ком|kohm", stems: "килоом"),
            u(.resistance, 1e6, "МОм", "мом|mohm", stems: "мегаом"),
            u(.charge, 1, "мА·ч", "мач|ма ч|mah"),
            u(.charge, 1e3, "А·ч", "ач|а ч|ah"),
            // Расход топлива, база л/100 км.
            special(.fuel, .linear(1), "л/100 км", "л/100 км|л/100км|l/100km|l/100 км|л/100"),
            special(.fuel, .reciprocal(100), "км/л", "км/л|km/l|kmpl"),
            special(.fuel, .reciprocal(235.214583), "mpg", "mpg|миля/галлон|миль/галлон"),
        ]
        // Площадь и объём из длины: «м2», «кв м», «м кв», «sq m», «м3», «куб м», «м куб», «cc».
        let lengths: [(names: [String], factor: Double, symbol: String)] = [
            (["мм", "mm"], 0.001, "мм"), (["см", "cm"], 0.01, "см"), (["дм", "dm"], 0.1, "дм"), (["м", "m"], 1, "м"),
            (["км", "km"], 1000, "км"), (["дюйм", "in"], 0.0254, "дюйм"), (["фут", "ft"], 0.3048, "фут"), (["миля", "mi"], 1609.344, "миль"),
        ]
        for length in lengths {
            var square: [String] = [], cube: [String] = []
            for name in length.names {
                square += ["\(name)2", "кв \(name)", "\(name) кв", "sq \(name)", "square \(name)"]
                cube += ["\(name)3", "куб \(name)", "\(name) куб", "cubic \(name)", "cu \(name)"]
            }
            if length.symbol == "см" { cube += ["cc"] }
            if length.symbol == "м" { square += ["sqm"] }
            list.append(Entry(unit: Unit(dimension: .area, scale: .linear(length.factor * length.factor), symbol: length.symbol + "²"),
                              aliases: square, stems: [], cased: []))
            // Объём хранится в литрах: 1 м³ = 1000 л.
            list.append(Entry(unit: Unit(dimension: .volume, scale: .linear(pow(length.factor, 3) * 1000), symbol: length.symbol + "³"),
                              aliases: cube, stems: [], cased: []))
        }
        return list
    }()

    private static let aliasMap: [String: [Unit]] = {
        var map: [String: [Unit]] = [:]
        for entry in entries {
            for alias in entry.aliases where !alias.isEmpty { map[alias, default: []].append(entry.unit) }
        }
        return map
    }()

    private static let casedMap: [String: Unit] = {
        var map: [String: Unit] = [:]
        for entry in entries { for alias in entry.cased { map[alias] = entry.unit } }
        return map
    }()

    private static let primaries: [String: String] = {
        var map: [String: String] = [:]
        for entry in entries {
            guard let first = entry.aliases.first(where: { !$0.isEmpty }) else { continue }
            for alias in entry.aliases where map[alias] == nil { map[alias] = first }
        }
        return map
    }()

    /// Основа слова и короткое обозначение, длинные основы первыми: «миллиметр» раньше «метр».
    private static let stemList: [(stem: String, token: String, unit: Unit)] = {
        var list: [(String, String, Unit)] = []
        for entry in entries {
            guard let primary = entry.aliases.first(where: { !$0.isEmpty }) ?? entry.cased.first else { continue }
            for stem in entry.stems { list.append((stem, primary.lowercased(), entry.unit)) }
        }
        return list.sorted { $0.0.count > $1.0.count }
    }()

    /// Единица полного слова: «метры» это только метр, хотя сокращение «м» бывает и минутой.
    private static func stemUnit(_ word: String) -> Unit? {
        guard word.count >= 3, aliasMap[word] == nil else { return nil }
        return stemList.first { word.hasPrefix($0.stem) && nounEndings.contains(String(word.dropFirst($0.stem.count))) }?.unit
    }

    /// Слова, которые единицей не являются, но входят в её название: «квадратных», «лошадиных», «ртутного».
    private static let modifiers: [(stem: String, token: String)] = [
        ("астрономическ", "а"), ("квадратн", "кв"), ("кубическ", "куб"), ("лошадин", "лошадин"), ("столов", "ст"),
        ("чайн", "ч"), ("морск", "морск"), ("светов", "св"), ("тройск", "тройск"), ("золот", "тройск"), ("серебр", "тройск"),
        ("ртутн", "рт"), ("столб", "ст"), ("углов", "угл"), ("жидк", "жидк"), ("единиц", "е"), ("скорост", "скорость"),
    ]

    private static let nounEndings: Set<String> = [
        "", "а", "у", "е", "ы", "и", "ь", "я", "ю", "й", "ов", "ев", "ей", "ам", "ям", "ах", "ях", "ом", "ем", "ой", "ою",
        "ами", "ями", "ию", "ия", "ий", "ии", "иях", "иям", "ием", "ью",
    ]

    /// Слова, которые отделяют одну единицу от другой.
    private static let separators: Set<String> = ["в", "во", "to", "in", "into", "is", "are", "как"]
    /// Единица времени в единственном числе после «в» означает «за этот срок», а не цель перевода.
    private static let rateWords: Set<String> = ["день", "неделю", "час", "минуту", "секунду", "год", "месяц", "сутки",
                                                 "day", "week", "hour", "minute", "second", "month", "year"]
    /// «5 метров в секунду», «литров на 100 км», “miles per hour”: то же, что косая черта.
    private static let perWords: Set<String> = ["в", "на", "per", "за"]
    private static let fillers: Set<String> = [
        "сколько", "будет", "это", "равно", "равняется", "равен", "равна", "равны", "чему", "перевести", "переведи", "перевод",
        "конвертировать", "convert", "how", "many", "much", "what", "скок", "скока", "посчитай", "а", "a", "an", "the", "и", "примерно", "около", "one",
        "ну", "подскажи", "скажи", "пожалуйста", "пж", "плиз", "плз", "всего", "из",
        // Школьная запись: «скорость 72 км/ч в м/с», «масса 5 кг в граммах».
        "скорость", "масса", "вес", "рост", "длина", "расстояние", "время", "объем", "площадь", "давление", "температура", "энергия",
        "мощность", "частота", "расход", "диагональ", "ширина", "высота", "путь",
    ]

    // MARK: Слова

    /// Одно слово в коротком обозначении.
    private static func token(_ word: String) -> String {
        if word.contains("/") {
            return word.split(separator: "/", omittingEmptySubsequences: false).map { token(String($0)) }.joined(separator: "/")
        }
        if let units = aliasMap[word] {
            // Слово с одним значением («hour», «миль») заменяется главным обозначением, чтобы собирать «км/ч».
            return units.count == 1 ? (primaries[word] ?? word) : word
        }
        // “meters”, “inches”, “kgs”.
        if word.allSatisfy(\.isASCII) {
            for ending in ["es", "s"] where word.count > ending.count + 1 && word.hasSuffix(ending) {
                let single = String(word.dropLast(ending.count))
                if aliasMap[single] != nil { return primaries[single] ?? single }
            }
        }
        if word.count >= 3 {
            for (stem, short, _) in stemList where word.hasPrefix(stem) && nounEndings.contains(String(word.dropFirst(stem.count))) { return short }
            for (stem, short) in modifiers where word.hasPrefix(stem) && word.count - stem.count <= 3 { return short }
            if ["сил", "сила", "силы", "силу", "силе", "силах", "силами"].contains(word) { return "сил" }
            if ["ложка", "ложки", "ложек", "ложку", "ложке", "ложкам", "ложках"].contains(word) { return "л" }
            if ["света", "свет"].contains(word) { return "света" }
        }
        return word
    }

    /// Приводит запись единицы к виду таблицы: «кВт·ч» → «квт ч», «м²» → «м2», «кв. м» → «кв м», «км / ч» → «км/ч».
    private static func clean(_ text: String, lowercased: Bool = true) -> String {
        var result = lowercased ? text.lowercased() : text
        for (from, to) in [("²", "2"), ("³", "3"), ("^", ""), ("µ", "u"), ("μ", "u"), ("·", " "), ("*", " "), ("⋅", " "), ("×", " "),
                           (".", " "), ("-", " "), ("‑", " "), ("–", " "), ("ё", "е"), ("’", "'"), ("º", "°"), ("˚", "°"), ("\u{00A0}", " ")] {
            result = result.replacingOccurrences(of: from, with: to)
        }
        result = result.replacingOccurrences(of: #"\s*/\s*"#, with: "/", options: .regularExpression)
        return result.split(separator: " ").joined(separator: " ")
    }

    /// Все значения фразы-единицы, первым то, что по умолчанию.
    static func lookup(_ phrase: String, original: String? = nil) -> [Unit] {
        if let original, let exact = casedMap[clean(original, lowercased: false)] { return [exact] }
        let words = clean(phrase).split(separator: " ").map(String.init)
        guard !words.isEmpty, words.count <= 6 else { return [] }
        return lookup(words: words)
    }

    private static func lookup(words: [String]) -> [Unit] {
        if words.count == 1, let unit = stemUnit(words[0]) { return [unit] }
        let tokens = words.map(token)
        // Сначала как написано («куб м», «мм рт ст», «а е»), потом с заменой слов на обозначения.
        var candidates = [words.joined(separator: " "), tokens.joined(separator: " ")]
        // «метров в секунду» → «м/с», «литров на 100 км» → «л/100 км».
        if let index = tokens.firstIndex(where: perWords.contains), index > 0, index < tokens.count - 1 {
            let left = tokens[..<index].joined(separator: " ")
            let right = tokens[(index + 1)...].joined(separator: " ")
            candidates.append(left + "/" + right)
            candidates.append(left + "/" + right.replacingOccurrences(of: "сто", with: "100"))
        }
        for candidate in candidates {
            if let found = aliasMap[candidate] { return found }
        }
        // «градусов Цельсия», «градусы по Фаренгейту», “degrees f”, «град. цельсия». Просто «градусы» это Цельсий или угол.
        func degree(_ word: String) -> Bool {
            word.hasPrefix("градус") || ["по", "of", "град", "deg", "degree", "degrees", "°"].contains(word) || (word == "гр" && words.count > 1)
        }
        // Одни предлоги («по», «of») ещё не градусы: «5 по 2000» это не температура.
        if words.contains(where: { degree($0) && $0 != "по" && $0 != "of" }) || (words.count > 1 && words.contains(where: degree)) {
            let rest = words.filter { !degree($0) }
            if rest.isEmpty { return words.allSatisfy({ $0 == "по" || $0 == "of" }) ? [] : (aliasMap["цельсий"] ?? []) + (aliasMap["°"] ?? []) }
            return lookup(words: rest).filter { $0.dimension == .temperature || $0.dimension == .angle }
        }
        return []
    }

    // MARK: Число

    private static let multipliers: [(pattern: String, factor: Double)] = [
        (#"^(?:тыс\.?|тысяч[а-я]*)(?=\s|$)"#, 1e3), (#"^(?:млн\.?|миллион[а-я]*)(?=\s|$)"#, 1e6), (#"^(?:млрд\.?|миллиард[а-я]*)(?=\s|$)"#, 1e9),
    ]

    /// Число в начале: «1,5», «1 000», «1/2», «-40», «минус 5», «полтора», «5 тыс». Возвращает число и остаток строки.
    static func leadingNumber(_ source: String, englishThousands: Bool) -> (value: Double, rest: String)? {
        var text = source.trimmingCharacters(in: .whitespaces)
        var sign = 1.0
        for word in ["минус ", "minus "] where text.hasPrefix(word) {
            sign = -1
            text = String(text.dropFirst(word.count))
        }
        if text.hasPrefix("плюс ") { text = String(text.dropFirst(5)) }
        let words: [(String, Double)] = [("полтора ", 1.5), ("полторы ", 1.5), ("пол ", 0.5), ("половина ", 0.5), ("половину ", 0.5),
                                         ("один ", 1), ("одна ", 1), ("одну ", 1), ("одно ", 1), ("три четверти ", 0.75), ("четверть ", 0.25),
                                         ("треть ", 1.0 / 3), ("два ", 2), ("две ", 2), ("три ", 3), ("четыре ", 4), ("пять ", 5), ("шесть ", 6),
                                         ("семь ", 7), ("восемь ", 8), ("девять ", 9), ("десять ", 10), ("двадцать ", 20), ("тридцать ", 30),
                                         ("сто ", 100), ("тысяча ", 1000)]
        func groups(_ pattern: String) -> (parts: [String], rest: String)? {
            guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]),
                  let match = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)), let range = Range(match.range, in: text) else { return nil }
            let ns = text as NSString
            let parts = (1..<match.numberOfRanges).map { match.range(at: $0).location == NSNotFound ? "" : ns.substring(with: match.range(at: $0)) }
            return (parts, String(text[range.upperBound...]))
        }
        func plain(_ raw: String) -> Double? {
            Double(raw.replacingOccurrences(of: ",", with: ".").replacingOccurrences(of: "−", with: "-").replacingOccurrences(of: "–", with: "-"))
        }
        // Запись из учебника физики: «3*10^8», «1,6·10^-19», «10^5».
        if let found = groups(#"^(?:([-−–]?\d+(?:[.,]\d+)?)\s*[*·×⋅xх]\s*)?10\s*\^\s*\(?([-−–]?\d+)\)?"#), let power = plain(found.parts[1]) {
            let mantissa = found.parts[0].isEmpty ? 1 : (plain(found.parts[0]) ?? 1)
            return (sign * mantissa * pow(10, power), found.rest)
        }
        // «пи радиан», «2пи рад», «π/2 рад».
        if let found = groups(#"^(?:(\d+(?:[.,]\d+)?)\s*\*?\s*)?(?:пи|π|pi)(?:\s*/\s*(\d+))?(?=\s|$)"#) {
            let factor = found.parts[0].isEmpty ? 1 : (plain(found.parts[0]) ?? 1)
            let divisor = found.parts[1].isEmpty ? 1 : (plain(found.parts[1]) ?? 1)
            if divisor != 0 { return (sign * factor * .pi / divisor, found.rest) }
        }
        for (word, value) in words where text.hasPrefix(word) {
            let rest = String(text.dropFirst(word.count))
            // «два с половиной часа».
            if rest.hasPrefix("с половиной ") { return (sign * (value + 0.5), String(rest.dropFirst(12))) }
            return (sign * value, rest)
        }
        // «полкило», «поллитра», «полкилограмма».
        if text.hasPrefix("пол"), text.count > 5, let first = text.dropFirst(3).split(separator: " ").first, !lookup(String(first)).isEmpty {
            return (sign * 0.5, String(text.dropFirst(3)))
        }
        let pattern = #"^([-−–+]?\s*\d+\s*/\s*\d+(?=\s)|[-−–+]?\s*(?:(?:\d{1,3}(?:[  ]\d{3})+(?!\d)|\d+)(?:[.,]\d+)*|[.,]\d+)(?:e[-+]?\d+(?![a-zа-я]))?)"#
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]),
              let match = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)), let range = Range(match.range, in: text) else { return nil }
        var raw = String(text[range]).replacingOccurrences(of: " ", with: "").replacingOccurrences(of: "\u{00A0}", with: "")
        for minus in ["−", "–"] { raw = raw.replacingOccurrences(of: minus, with: "-") }
        var rest = String(text[range.upperBound...])
        var value: Double
        if raw.contains("/") {
            let parts = raw.split(separator: "/").compactMap { Double($0) }
            guard parts.count == 2, parts[1] != 0 else { return nil }
            value = parts[0] / parts[1]
        } else {
            // «1,000,000» и «1.000.000» это разделители тысяч, «1,5» и «1.5» это дробь.
            // «1,000 m» разделитель тысяч только в английском запросе: по-русски «1,500 м» это полтора метра.
            // «0,125» всегда дробь.
            if raw.range(of: #"^[-+]?[1-9]\d{0,2}(,\d{3}){2,}(\.\d+)?$"#, options: .regularExpression) != nil
                || raw.range(of: #"^[-+]?[1-9]\d{0,2}(,\d{3})+\.\d+$"#, options: .regularExpression) != nil
                || (englishThousands && raw.range(of: #"^[-+]?[1-9]\d{0,2}(,\d{3})+$"#, options: .regularExpression) != nil) {
                raw = raw.replacingOccurrences(of: ",", with: "")
            } else if raw.range(of: #"^[-+]?\d{1,3}(\.\d{3}){2,}(,\d+)?$"#, options: .regularExpression) != nil {
                raw = raw.replacingOccurrences(of: ".", with: "").replacingOccurrences(of: ",", with: ".")
            } else {
                raw = raw.replacingOccurrences(of: ",", with: ".")
            }
            if raw.hasPrefix(".") { raw = "0" + raw }
            guard let parsed = Double(raw) else { return nil }
            value = parsed
        }
        // «5 тыс метров», «2 миллиона метров».
        let trimmed = rest.trimmingCharacters(in: .whitespaces)
        for (pattern, factor) in multipliers {
            if let found = trimmed.range(of: pattern, options: .regularExpression) {
                value *= factor
                rest = String(trimmed[found.upperBound...])
                break
            }
        }
        return (sign * value, rest)
    }

    // MARK: Разбор

    /// Строка без вопросов и вводных слов, связки вида «это сколько» и «=» заменены на «в».
    private static func prepared(_ input: String) -> String {
        var text = input.lowercased().replacingOccurrences(of: "ё", with: "е").replacingOccurrences(of: "\u{00A0}", with: " ")
            .replacingOccurrences(of: "\t", with: " ").trimmingCharacters(in: .whitespacesAndNewlines)
        func replace(_ pattern: String, _ with: String) { text = text.replacingOccurrences(of: pattern, with: with, options: .regularExpression) }
        replace(#"[?!.\s]+$"#, "")
        replace(#"\s*=\s*\??\s*$"#, "")
        // Вводные слова в начале: «сколько это 5 миль в км», “what is 5 miles in km”.
        replace(#"\\"#, "/")
        replace(#"^(?:(?:а|ну|подскажи|скажи|пожалуйста|посчитай)\s+)+"#, "")
        // «v = 72 км/ч в м/с».
        replace(#"^[a-zа-я]\s*=\s*(?=\d)"#, "")
        // Хвост: «… в км пж», «… в км сколько будет», «… в км это сколько».
        replace(#"(?:\s+(?:пж|плиз|плз|пожалуйста|сколько\s+будет|это\s+сколько|сколько\s+это|сколько|будет|перевести|переведи))+$"#, "")
        replace(#"\s+(?:перевести|переведи)\s+"#, " ")
        replace(#"(\d)\s+с\s+половиной"#, "$1,5")
        replace(#"полутора"#, "1,5")
        replace(#"получас[а-я]*"#, "0,5 часа")
        // «5км», «100ккал», «1ч 30мин»: число и единица слитно.
        replace(#"(\d)(?!e[-+]?\d)(?=[a-zа-я])"#, "$1 ")
        replace(#"^(?:(?:сколько|скок|скока|это|будет|чему|равен|равна|равно|перевести|переведи|перевод|конвертировать|convert|what|is|are|а|ну|подскажи|скажи|пожалуйста|посчитай|из|скорость|масса|вес|рост|длина|расстояние|время|объем|площадь|давление|температура|энергия|мощность|частота|расход|диагональ|ширина|высота|путь)\s+)+(?=[-−–+.,]?\s*\d|минус\s|плюс\s)"#, "")
        // Рост и размеры: 5'10", 6'2, 27".
        replace(#"(\d)\s*['’′]\s*(\d+(?:[.,]\d+)?)\s*(?:["”″]|'')?"#, "$1 ft $2 in ")
        replace(#"(\d)\s*["”″]"#, "$1 in ")
        replace(#"(\d)\s*['’′]"#, "$1 ft ")
        replace(#"\s*(=>|->|→|=)\s*\??\s*"#, " в ")
        replace(#"\s+[-–—]\s+(?=это|сколько)"#, " ")
        replace(#"\s+(?:is\s+|are\s+)?how\s+(?:many|much)\s+"#, " в ")
        replace(#"\s+(?:это\s+)?(?:сколько|скок)(?:\s+это)?(?:\s+будет)?(?:\s+в)?\s+"#, " в ")
        replace(#"\s+это\s+"#, " в ")
        replace(#"\s+в(?:\s+в)+\s+"#, " в ")
        replace(#"(^|\s)пол-"#, "$1пол ")
        return text.trimmingCharacters(in: .whitespaces)
    }

    static func convert(_ input: String) -> Conversion? {
        // Английский запрос: есть латинские буквы и нет русских. Только в нём «1,000 m» это тысяча.
        let english = input.contains { $0.isASCII && $0.isLetter } && !input.lowercased().contains { ("а"..."я").contains($0) }
        var leadWords = prepared(input).split(separator: " ").map(String.init)
        // Вводные слова в начале: «сколько будет 5 миль в км», «а сколько км в миле».
        var askedHowMany = false
        while let first = leadWords.first, fillers.contains(first), leadWords.count > 1 {
            if ["сколько", "скок", "скока", "how"].contains(first) { askedHowMany = true }
            leadWords.removeFirst()
        }
        let text = leadWords.joined(separator: " ")
        var amount = 1.0
        var body = text
        var hasNumber = false
        if let number = leadingNumber(text, englishThousands: english) {
            amount = number.value
            body = number.rest
            hasNumber = true
        }
        // Знак градуса сразу после числа остаётся частью единицы: «90° в рад», «5 °C в °F».
        let words = body.replacingOccurrences(of: "º", with: "°").replacingOccurrences(of: "˚", with: "°").replacingOccurrences(of: "°", with: " ° ")
            .split(separator: " ").map(String.init)
        let joined = mergeDegrees(words)
        guard !joined.isEmpty else { return nil }
        // Исходное написание нужно там, где важен регистр: «Mb», «мПа».
        let originals = originalWords(input, count: joined.count)

        /// Единицы фразы: сначала как есть («а е» это астрономическая единица), потом без вводных слов по краям.
        func phrase(_ source: [String], original: String? = nil) -> [Unit] {
            let direct = lookup(source.joined(separator: " "), original: original)
            if !direct.isEmpty { return direct }
            var trimmed = source
            while let last = trimmed.last, fillers.contains(last), trimmed.count > 1 { trimmed.removeLast() }
            while trimmed.count > 1, let first = trimmed.first,
                  fillers.contains(first) || (separators.contains(first) && (first != "in" || trimmed[1].first?.isNumber == true)) { trimmed.removeFirst() }
            return trimmed.count == source.count ? [] : lookup(trimmed.joined(separator: " "))
        }
        func trimmedText(_ source: [String]) -> String {
            var trimmed = source
            while trimmed.count > 1, let first = trimmed.first, fillers.contains(first) || separators.contains(first) { trimmed.removeFirst() }
            return trimmed.joined(separator: " ")
        }

        // Одна температура без второй шкалы: «100 по фаренгейту», «72 f», «36,6 в фаренгейтах».
        if hasNumber, !joined.dropFirst().contains(where: separators.contains) {
            let toScale = joined.count > 1 && separators.contains(joined[0])
            let only = toScale ? Array(joined.dropFirst()) : joined
            let clear = only.count > 1 || (only.first.map { $0.count >= 3 || ["f", "°f", "°c", "°с", "°k"].contains($0) } ?? false)
            if !only.contains(where: separators.contains), clear, let unit = phrase(only).first, unit.dimension == .temperature,
               let celsius = aliasMap["цельсий"]?.first, let fahrenheit = aliasMap["фаренгейт"]?.first {
                let isCelsius = unit.symbol == celsius.symbol
                // «36,6 в фаренгейтах»: число в градусах Цельсия, если просят не их.
                let (from, to) = toScale ? (isCelsius ? fahrenheit : celsius, unit) : (unit, isCelsius ? fahrenheit : celsius)
                if let found = pair([from], [to], amount: amount) { return found }
            }
        }
        guard joined.count >= 2 else { return nil }

        // Цель впереди: «в км 5 миль», «сколько в 5 милях км», «сколько в часе минут».
        if !hasNumber, joined.count >= 3, ["в", "во", "in"].contains(joined[0]) {
            let rest = Array(joined.dropFirst())
            for cut in 1..<rest.count {
                let head = Array(rest[..<cut]), tail = Array(rest[cut...])
                if let number = leadingNumber(tail.joined(separator: " "), englishThousands: english) {
                    if let found = pair(lookup(number.rest), phrase(head), amount: number.value) { return found }
                } else if let number = leadingNumber(head.joined(separator: " "), englishThousands: english) {
                    if let found = pair(lookup(number.rest), phrase(tail), amount: number.value) { return found }
                } else if let found = pair(phrase(head), phrase(tail), amount: 1) {
                    return found
                }
            }
        }

        for index in joined.indices where separators.contains(joined[index]) && index > 0 && index < joined.count - 1 {
            let leftWords = Array(joined[..<index]), rightWords = Array(joined[(index + 1)...])
            // «3 часа в день», «2 дня в неделю», «5 г в сутки»: это частота, а не перевод единиц.
            let target = rightWords.filter { !["a", "an", "the"].contains($0) }
            if hasNumber, !askedHowMany, target.count == 1, rateWords.contains(target[0]) { continue }
            // «сколько км в 5 милях», “how many km is 5 miles”: число стоит у второй единицы.
            if !hasNumber, let number = leadingNumber(trimmedText(rightWords), englishThousands: english) {
                if let found = pair(lookup(number.rest), phrase(leftWords), amount: number.value) { return found }
                continue
            }
            var left = phrase(leftWords, original: originals.map { $0[..<index].joined(separator: " ") })
            let right = phrase(rightWords, original: originals.map { $0[(index + 1)...].joined(separator: " ") })
            guard !right.isEmpty else { continue }
            var total = amount
            var compound = false
            // «5 футов 10 дюймов в см», «2 ч 30 мин в часах», «5 ft 9 в см»: вторая часть прибавляется к первой.
            let signs: [String: Double] = ["+": 1, "плюс": 1, "-": -1, "−": -1, "–": -1, "минус": -1]
            if left.isEmpty, hasNumber, let split = leftWords.firstIndex(where: { $0.first?.isNumber == true || signs[$0] != nil }), split > 0,
               let second = leadingNumber(leftWords[(signs[leftWords[split]] == nil ? split : split + 1)...].joined(separator: " "), englishThousands: english) {
                // «1 кг - 200 г» вычитает, «5 км + 300 м» и «5 км 300 м» складывают; у «-5 м 10 см» обе части отрицательные.
                let direction = signs[leftWords[split]] ?? (amount < 0 ? -1 : 1)
                let big = lookup(leftWords[..<split].joined(separator: " "))
                let restText = second.rest.trimmingCharacters(in: .whitespaces)
                // После футов без единицы идут дюймы.
                var small = restText.isEmpty ? (big.first?.symbol == "фут" ? (aliasMap["дюйм"] ?? []) : []) : lookup(restText)
                // «1ч 30м»: после часов «м» это минуты.
                if ["м", "m"].contains(restText), big.contains(where: { $0.dimension == .time }) { small = aliasMap["мин"] ?? [] }
                for first in big {
                    guard let other = small.first(where: { $0.dimension == first.dimension }), let ratio = other.ratio(to: first) else { continue }
                    left = [first]
                    total = amount + direction * second.value * ratio
                    compound = true
                    break
                }
            }
            guard !left.isEmpty else { continue }
            // Без числа: «сколько грамм в унции» спрашивает про одну унцию, «миль в км» про одну милю.
            if !hasNumber, askedHowMany, let found = pair(right, left, amount: 1) { return found }
            if let found = pair(left, right, amount: total, allowSame: compound) { return found }
        }
        return nil
    }

    private static func pair(_ from: [Unit], _ to: [Unit], amount: Double, allowSame: Bool = false) -> Conversion? {
        for source in from {
            // «10 фунтов в фунты стерлингов»: перевод единицы в саму себя это не про единицы. «2 ч 30 мин в часах» можно.
            guard let target = to.first(where: { $0.dimension == source.dimension }), allowSame || target.symbol != source.symbol,
                  let base = source.toBase(amount), let result = target.fromBase(base), result.isFinite else { continue }
            return Conversion(amount: amount, from: source, to: target, result: result)
        }
        return nil
    }

    /// «°» перед буквой шкалы склеивается обратно: «° c» → «°c».
    private static func mergeDegrees(_ words: [String]) -> [String] {
        var result: [String] = []
        var index = 0
        while index < words.count {
            if words[index] == "°", index + 1 < words.count, ["c", "с", "f", "k", "ф", "к"].contains(words[index + 1]) {
                result.append("°" + words[index + 1])
                index += 2
            } else {
                result.append(words[index])
                index += 1
            }
        }
        return result
    }

    /// Последние `count` слов исходной строки в исходном регистре, если разбиение на слова совпало.
    private static func originalWords(_ source: String, count: Int) -> [String]? {
        let all = source.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: #"[?!.\s]+$"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(\d)(?=[A-Za-zА-Яа-я])"#, with: "$1 ", options: .regularExpression)
            .split(separator: " ").map(String.init)
        guard all.count >= count else { return nil }
        return Array(all.suffix(count))
    }

    /// Начинается ли текст после числа с единицы: тогда это не валюта («1 час в рублях», «100 кал в тг»).
    static func startsWithUnit(_ input: String) -> Bool {
        guard let number = leadingNumber(prepared(input), englishThousands: false) else { return false }
        let all = clean(number.rest).split(separator: " ").map(String.init)
        guard let first = all.first, first.count >= 2 else { return false }
        // До связки должна стоять только единица: «12 месяцев по 100$ в тенге» это уже про деньги.
        let phrase = Array(all.prefix { !separators.contains($0) })
        guard phrase.count <= 4, !lookup(words: phrase).isEmpty else { return false }
        // «1 фунт силы в кг»: единица из нескольких слов уже точно не деньги.
        if phrase.count > 1 { return true }
        // Слова, которые бывают и деньгами, и сокращениями сумм.
        let money: Set<String> = ["фунт", "унция", "oz", "lb", "lbs", "pound", "pounds", "ст", "кар", "тонн", "тон", "лет", "ат", "at", "st",
                                  "in", "mi", "pc", "us", "ms", "mo", "ар", "га", "мк", "an", "one", "the", "are", "is", "to"]
        if money.contains(first) || money.contains(token(first)) { return false }
        return !lookup(words: [first]).isEmpty
    }

    // MARK: Показ

    private static let superscripts: [Character: Character] = ["-": "⁻", "0": "⁰", "1": "¹", "2": "²", "3": "³", "4": "⁴", "5": "⁵",
                                                               "6": "⁶", "7": "⁷", "8": "⁸", "9": "⁹"]

    /// Запись «1,6·10⁻¹⁹» для очень больших и очень малых чисел.
    @MainActor
    static func scientific(_ value: Double, digits: Int) -> String {
        var exponent = Int(floor(log10(abs(value))))
        var mantissa = value / pow(10, Double(exponent))
        // 9,9999 округляется до 10: порядок сдвигается.
        if abs(mantissa) >= 10 - pow(10, Double(-digits)) / 2 { mantissa /= 10; exponent += 1 }
        let power = String(String(exponent).map { superscripts[$0] ?? $0 })
        return "\(ToolsEngine.number(mantissa, maxFraction: digits))·10\(power)"
    }

    /// Число для ответа: 2 знака после запятой у больших, 4 у обычных, 4 значащие цифры у малых, степень десяти у крайних.
    @MainActor
    static func format(_ value: Double) -> String {
        // 101,325 в двоичной записи чуть меньше себя и округлялось бы вниз: крошечная поправка возвращает школьное округление.
        let value = abs(value) < 1e6 ? value * (1 + 1e-13) : value
        let size = abs(value)
        if size == 0 { return "0" }
        if size >= 1e15 || size < 1e-9 { return scientific(value, digits: 4) }
        if size >= 100 { return ToolsEngine.number(value, maxFraction: 2) }
        if size >= 0.01 { return ToolsEngine.number(value, maxFraction: 4) }
        return ToolsEngine.number(value, maxFraction: min(12, 3 - Int(floor(log10(size)))))
    }

    @MainActor
    static func text(_ value: Double, _ unit: Unit) -> String {
        ["°", "′", "″"].contains(unit.symbol) ? format(value) + unit.symbol : "\(format(value)) \(unit.label(for: value))"
    }
}
