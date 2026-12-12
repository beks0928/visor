import Foundation

/// Результат строки ввода: что показать и что скопировать.
struct ToolResult: Equatable {
    enum Kind { case math, percent, units, currency }

    var kind: Kind
    /// «310 $ = 140 538 ₸».
    var headline: String
    /// То, что копируется по клику: «140 538 ₸».
    var value: String
    var detail: String?
    var extras: [String] = []
    /// Для валют: из чего во что и сколько. По нему рисуется график курса.
    var pair: CurrencyPair?
}

/// Курсы валют: сколько единиц валюты в одном долларе США.
struct RateTable: Codable, Equatable, Sendable {
    var perUSD: [String: Double]
    var updated: Date

    /// Снимок на 31.10.2026: на нём приложение работает, пока нет сети и нет свежего кеша.
    static let builtIn = RateTable(
        perUSD: ["USD": 1, "EUR": 0.8956, "KZT": 453.3469, "RUB": 80.4089, "GBP": 0.7471, "CNY": 6.6696, "JPY": 157.4944,
                 "TRY": 49.9539, "KRW": 1334.5069, "AED": 3.6725, "UAH": 45.4013, "CHF": 0.8245, "INR": 95.0736,
                 "PLN": 3.9411, "UZS": 11994.6415, "CAD": 1.3966, "AUD": 1.4223, "GEL": 2.5963, "KGS": 87.46],
        updated: Date(timeIntervalSince1970: 1_793_404_951) // 2026-10-31 00:02 UTC
    )
}

/// Калькулятор, проценты, единицы и валюты в одной строке: «310$ в тенге», «15% от 84 000», «5 миль в км», «72 f в c».
@MainActor
enum ToolsEngine {
    static func evaluate(_ text: String, rates: RateTable, defaultCurrency: String) -> ToolResult? {
        let input = text.trimmingCharacters(in: .whitespacesAndNewlines)
        // Запрос в «Инструменты» это строка, а не страница: очень длинный текст не разбирается.
        guard !input.isEmpty, input.count <= 300 else { return nil }
        // Единицы идут первыми: «фунты в кг» это вес, а «100 фунтов в рубли» уже валюта.
        if let units = units(input) { return units }
        // «1 час в рублях», «100 кал в тг»: после числа стоит единица, а не деньги. Валютой это считать нельзя.
        if UnitsEngine.startsWithUnit(input) { return nil }
        if let money = currency(input, rates: rates, defaultCurrency: defaultCurrency) { return money }
        return math(input)
    }

    // MARK: Форматирование

    private static var formatters: [Int: NumberFormatter] = [:]

    /// Число по-русски с пробелом между тысячами и запятой в дробной части.
    static func number(_ value: Double, maxFraction: Int) -> String {
        // Числа по-английски (1,234.5), когда ответы английские; ключ кеша различает оба языка.
        let english = UnitsEngine.english
        let key = english ? maxFraction + 1000 : maxFraction
        let formatter = formatters[key] ?? {
            let f = NumberFormatter()
            f.locale = Locale(identifier: english ? "en_US" : "ru_RU")
            f.numberStyle = .decimal
            f.usesGroupingSeparator = true
            f.maximumFractionDigits = maxFraction
            formatters[key] = f
            return f
        }()
        return formatter.string(from: NSNumber(value: value)) ?? String(value)
    }

    private static func moneyDigits(_ value: Double) -> Int {
        abs(value) >= 1000 ? 0 : abs(value) >= 1 ? 2 : 4
    }

    // MARK: Калькулятор

    static func math(_ input: String) -> ToolResult? {
        guard let answer = MathEngine.evaluate(input) else { return nil }
        if answer.isPercent {
            let text = number(answer.value, maxFraction: 4) + " %"
            return ToolResult(kind: .percent, headline: "= \(text)", value: text)
        }
        let text = MathEngine.format(answer.value)
        let percent = input.contains("%") || input.lowercased().contains("процент")
        return ToolResult(kind: percent ? .percent : .math, headline: "= \(text)", value: text)
    }

    static func units(_ input: String) -> ToolResult? {
        guard let found = UnitsEngine.convert(input) else { return nil }
        let text = UnitsEngine.text(found.result, found.to)
        var detail: String?
        if let ratio = found.from.ratio(to: found.to) {
            detail = "1 \(found.from.shown) = \(UnitsEngine.format(ratio)) \(found.to.shown)"
        }
        return ToolResult(kind: .units, headline: "\(UnitsEngine.text(found.amount, found.from)) = \(text)", value: text, detail: detail)
    }

    // MARK: Валюты

    private static let symbols: [String: String] = ["USD": "$", "EUR": "€", "KZT": "₸", "RUB": "₽", "GBP": "£", "TRY": "₺", "UAH": "₴", "INR": "₹", "KRW": "₩"]
    private static let symbolCodes: [String: String] = ["$": "USD", "€": "EUR", "₸": "KZT", "₽": "RUB", "£": "GBP", "¥": "JPY", "₺": "TRY",
                                                         "₩": "KRW", "₴": "UAH", "₹": "INR"]

    /// `exact`: слово целиком. `stems`: основа, к которой добавляется падежное окончание («доллар» → долларов, долларах).
    /// По одной основе без окончания слова не ищутся: иначе «рубашка» становилась рублём, а «европа» евро.
    private static let currencyWords: [(code: String, exact: Set<String>, stems: [String])] = [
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
    ]

    private static let moneyEndings: Set<String> = [
        "", "а", "у", "е", "ы", "и", "ь", "я", "ю", "й", "ов", "ев", "ей", "ам", "ям", "ах", "ях", "ом", "ем", "ой", "ами", "ями",
        "ый", "ых", "ого", "ым", "ые", "ию", "ия", "ий", "ии",
    ]

    /// Форма слова валюты: по ней видно, о чём спрашивают в «сколько … в …».
    private enum MoneyForm { case unknown, subject, single, counted }

    private static func currencyCode(_ word: String) -> (code: String, form: MoneyForm)? {
        for entry in currencyWords {
            if entry.exact.contains(word) {
                // «dollars» это счёт, «dollar» предмет вопроса; несклоняемые («тенге», «евро») и коды формы не показывают.
                let english = word.allSatisfy(\.isASCII) && word.count > 3 && !["tenge", "yuan", "zloty", "lari", "hryvnia", "euro"].contains(word)
                return (entry.code, english ? (word.hasSuffix("s") ? .counted : .subject) : .unknown)
            }
            for stem in entry.stems where word.hasPrefix(stem) {
                let ending = String(word.dropFirst(stem.count))
                guard moneyEndings.contains(ending) else { continue }
                return (entry.code, ending.isEmpty || ending == "ь" ? .subject : ending == "е" ? .single : .counted)
            }
        }
        return nil
    }

    private enum MoneyToken: Equatable {
        case number(Double)
        case currency(String, symbol: Bool, form: MoneyForm)
        /// «в», «to», «на», «к», «=», «/»: за ним идёт валюта назначения.
        case separator
        case noise
        /// «канадских», «australian»: уточняет следующий доллар.
        case adjective(String)
        /// Знак действия или слово, которое его заменяет.
        case math(String)
        case unknown
    }

    private static let moneySeparators: Set<String> = ["в", "во", "на", "to", "in", "into", "к"]
    private static let moneyNoise: Set<String> = [
        "сколько", "будет", "это", "стоит", "стоят", "курс", "курса", "курсу", "по", "перевести", "переведи", "конвертировать", "convert", "rate",
        "price", "цена", "сегодня", "сейчас", "примерно", "равно", "what", "is", "how", "much", "many", "are", "the", "a", "of", "for", "за", "а", "и",
        "сша", "us", "американских", "американский", "российских", "российский", "казахстанских", "узбекских", "узбекский", "киргизских",
        "кыргызских", "турецких", "китайских", "японских", "швейцарских", "индийских", "польских", "грузинских", "украинских",
        "какой", "какая", "у", "почем", "чему", "равен", "из", "ну", "подскажи", "скажи", "пожалуйста", "пж",
    ]
    private static let moneyMath: Set<String> = ["от", "плюс", "минус", "plus", "minus", "times", "x", "х", "умножить", "разделить", "делить", "поделить",
                                                 "процентов", "процента", "процент"]
    /// Трёхбуквенные коды валют, которые совпадают с обычными словами: строчными их за валюту не считаем.
    private static let codeLookalikes: Set<String> = ["all", "top", "cup", "mad", "pen", "bob", "cop", "sos", "mop", "lak", "try", "ron", "bam", "dop", "the", "for"]

    /// Число: «1 500 000», «1,5», «1,234.56», «1e6».
    private static let moneyNumber = #"(?:\d{1,3}(?:[  ]\d{3})+(?!\d)|\d+)(?:[.,]\d{3})*(?:[.,]\d+)?(?:e[-+]?\d+(?![a-zа-яё\d]))?|[.,]\d+"#
    /// Множитель после числа: «2.5к» только слитно, «1,5 млн», «10 тысяч», «2 ляма».
    private static let moneyMultiplier = #"млрд\.?|миллиард[а-я]*|billion|bn|млн\.?|mln|миллион[а-я]*|million|лям[а-я]*|кк|тыс\.?|тысяч[а-я]*|thousand|м|m"#

    private static func moneyFactor(_ multiplier: String) -> Double {
        let word = multiplier.lowercased()
        if word.isEmpty { return 1 }
        if word.hasPrefix("млрд") || word.hasPrefix("миллиард") || word == "billion" || word == "bn" { return 1e9 }
        if word.hasPrefix("тыс") || word == "thousand" || word == "k" || word == "к" { return 1e3 }
        return 1e6
    }

    private static func moneyValue(_ raw: String) -> Double? {
        var text = raw.replacingOccurrences(of: " ", with: "").replacingOccurrences(of: "\u{00A0}", with: "")
        // «0,125» это дробь, а не 125.
        if text.range(of: #"^[1-9]\d{0,2}(,\d{3})+(\.\d+)?$"#, options: .regularExpression) != nil {
            text = text.replacingOccurrences(of: ",", with: "")
        } else if text.range(of: #"^[1-9]\d{0,2}(\.\d{3})+,\d+$"#, options: .regularExpression) != nil
                    || text.range(of: #"^[1-9]\d{0,2}(\.\d{3}){2,}$"#, options: .regularExpression) != nil {
            text = text.replacingOccurrences(of: ".", with: "").replacingOccurrences(of: ",", with: ".")
        } else {
            text = text.replacingOccurrences(of: ",", with: ".")
        }
        if text.hasPrefix(".") { text = "0" + text }
        return Double(text)
    }

    private struct MoneyParts {
        var tokens: [MoneyToken] = []
        /// То же по порядку, но текстом: из него собирается выражение для калькулятора.
        var pieces: [String] = []
    }

    /// Строка по частям: числа, валюты, связки, знаки действий. nil, если упомянута валюта, которой нет в таблице.
    private static func moneyParts(_ input: String, known: Set<String>) -> MoneyParts? {
        var text = input.replacingOccurrences(of: "ё", with: "е").replacingOccurrences(of: "Ё", with: "Е")
        // Числа словами.
        let wordNumbers: [(String, String)] = [
            (#"(?<![а-я])пол\s?миллиона"#, "500000"), (#"(?<![а-я])полтора\s+миллиона"#, "1500000"), (#"(?<![а-я])полторы\s+тысячи"#, "1500"),
            (#"(?<![а-я])полтор[аы](?![а-я])"#, "1,5"), (#"(?<![\dа-я.,]\s)(?<![а-я])тысяча(?![а-я])"#, "1000"),
            (#"(?<![\dа-я.,]\s)(?<![а-я])миллион(?![а-я])"#, "1000000"), (#"(?<![\dа-я.,]\s)(?<![а-я])миллиард(?![а-я])"#, "1000000000"),
            (#"(?<![а-я])сто(?![а-я])"#, "100"),
        ]
        for (pattern, value) in wordNumbers {
            text = text.replacingOccurrences(of: pattern, with: value, options: [.regularExpression, .caseInsensitive])
        }
        let pattern = "(\(moneyNumber))(?:(к|k)(?![a-zа-яё])|\\s*(\(moneyMultiplier))(?![a-zа-яё]))?|([$€₸₽£¥₺₩₴₹])|([\\p{L}]+)|(->|→|=>|[-+*/()%^=×÷−–:,])"
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return nil }
        let ns = text as NSString
        var parts = MoneyParts()
        let matches = regex.matches(in: text, range: NSRange(location: 0, length: ns.length))
        let wordCount = matches.filter { $0.range(at: 5).location != NSNotFound }.count
        /// Множитель предыдущего числа: «2 млн 300 тыс» складывается в одно число.
        var lastFactor = 1.0
        for match in matches {
            func group(_ index: Int) -> String? {
                let range = match.range(at: index)
                return range.location == NSNotFound ? nil : ns.substring(with: range)
            }
            func add(_ token: MoneyToken, _ piece: String) {
                parts.tokens.append(token)
                parts.pieces.append(piece)
            }
            if let raw = group(1) {
                guard let plain = moneyValue(raw) else { return nil }
                let factor = moneyFactor(group(2) ?? group(3) ?? "")
                let value = plain * factor
                if case .number(let previous) = parts.tokens.last, lastFactor > 1, value < lastFactor, factor < lastFactor {
                    parts.tokens[parts.tokens.count - 1] = .number(previous + value)
                    parts.pieces[parts.pieces.count - 1] = String(format: "%.12g", previous + value)
                } else {
                    add(.number(value), String(format: "%.12g", value))
                }
                lastFactor = factor
                continue
            }
            lastFactor = 1
            if let symbol = group(4) {
                guard let code = symbolCodes[symbol] else { continue }
                add(.currency(code, symbol: true, form: .unknown), "")
            } else if let original = group(5) {
                let word = original.lowercased()
                let afterNumber: Bool = { if case .number = parts.tokens.last { return true } else { return false } }()
                let afterLink = parts.tokens.last == .separator || afterNumber
                var found: (code: String, form: MoneyForm)?
                if original.count == 3, original == original.uppercased(), known.contains(original) {
                    found = (original, .unknown)
                } else if word == "try" {
                    // “try 100 usd” начинается со слова, а не с лиры.
                    found = parts.tokens.isEmpty && wordCount > 2 ? nil : ("TRY", .unknown)
                } else if word == "р" {
                    found = afterLink ? ("RUB", .unknown) : nil
                } else if ["won", "som", "вон"].contains(word), !afterLink {
                    // “i won 100 usd”, «вон там 100»: это слова, а не деньги.
                    found = nil
                } else if let code = currencyCode(word) {
                    found = code
                } else if word.count == 3, afterLink, !codeLookalikes.contains(word), known.contains(word.uppercased()), word.allSatisfy(\.isASCII) {
                    found = (word.uppercased(), .unknown)
                }
                if let found {
                    // «канадских долларов», «фунтов стерлингов».
                    if case .adjective(let special) = parts.tokens.last {
                        parts.tokens.removeLast()
                        parts.pieces.removeLast()
                        add(.currency(found.code == "USD" ? special : found.code, symbol: false, form: found.form), "")
                    } else if case .currency(let previous, _, _) = parts.tokens.last, previous == found.code {
                        continue
                    } else {
                        add(.currency(found.code, symbol: false, form: found.form), "")
                    }
                } else if word.hasPrefix("канадск") || word == "canadian" {
                    add(.adjective("CAD"), "")
                } else if word.hasPrefix("австралийск") || word == "australian" {
                    add(.adjective("AUD"), "")
                } else if ["гонконгск", "белорусск", "сингапурск", "новозеландск", "тайваньск"].contains(where: word.hasPrefix)
                            || ["hong", "singapore", "belarusian", "zealand", "taiwan"].contains(word) {
                    // Такой валюты в таблице нет.
                    return nil
                } else if moneySeparators.contains(word) {
                    add(.separator, word)
                } else if moneyMath.contains(word) {
                    add(.math(word), word)
                } else if moneyNoise.contains(word) {
                    add(.noise, word)
                } else {
                    add(.unknown, word)
                }
            } else if let sign = group(6) {
                if ["->", "→", "=>", "="].contains(sign) { add(.separator, "") } else if sign == "," { add(.unknown, ",") } else { add(.math(sign), sign) }
            }
        }
        return parts
    }

    static func currency(_ input: String, rates: RateTable, defaultCurrency: String) -> ToolResult? {
        let known = Set(rates.perUSD.keys)
        guard var parts = moneyParts(input, known: known) else { return nil }
        // Валюты без курса в таблице не считаются.
        parts.tokens = parts.tokens.map { token in
            if case .currency(let code, _, _) = token, !known.contains(code) { return .unknown }
            return token
        }
        // «в долларах и рублях»: считается первая из названных.
        if let last = parts.tokens.indices.last, last >= 3, case .currency = parts.tokens[last], parts.pieces[last - 1] == "и",
           case .currency = parts.tokens[last - 2], parts.tokens[last - 3] == .separator {
            parts.tokens.removeLast(2)
            parts.pieces.removeLast(2)
        }
        var tokens = parts.tokens
        // «usd/kzt»: косая черта между валютами это связка, а не деление.
        for index in tokens.indices.dropFirst().dropLast() where tokens[index] == .math("/") {
            if case .currency = tokens[index - 1], case .currency = tokens[index + 1] { tokens[index] = .separator }
        }
        typealias Hit = (index: Int, code: String, symbol: Bool, form: MoneyForm)
        let hits: [Hit] = tokens.enumerated().compactMap { index, token in
            if case .currency(let code, let symbol, let form) = token { return (index, code, symbol, form) }
            return nil
        }
        var codes: [String] = []
        for hit in hits where !codes.contains(hit.code) { codes.append(hit.code) }
        guard !codes.isEmpty, codes.count <= 2 else { return nil }

        func isNumber(_ index: Int) -> Bool {
            guard tokens.indices.contains(index), case .number = tokens[index] else { return false }
            return true
        }
        func isCurrency(_ index: Int) -> Bool {
            guard tokens.indices.contains(index), case .currency = tokens[index] else { return false }
            return true
        }
        func token(_ index: Int) -> MoneyToken? { tokens.indices.contains(index) ? tokens[index] : nil }
        /// Число стоит вплотную к валюте: «100 долларов», «$100».
        func hasAmount(_ hit: Hit) -> Bool {
            isNumber(hit.index - 1) || (hit.symbol && isNumber(hit.index + 1) && !isCurrency(hit.index + 2))
        }
        func isTarget(_ hit: Hit) -> Bool { token(hit.index - 1) == .separator }
        let numbers: [(index: Int, value: Double)] = tokens.enumerated().compactMap { index, token in
            if case .number(let value) = token { return (index, value) }
            return nil
        }
        let operators: Set<String> = ["+", "-", "*", "/", "%", "^", "(", ")", "×", "÷", "−", "–", ":"]
        let hasMath = tokens.contains { if case .math = $0 { return true } else { return false } }

        // Запросы, на которые честного ответа нет.
        for index in tokens.indices {
            // «100 usd to btc», «100$ в кг»: после связки стоит не валюта.
            if tokens[index] == .separator, token(index + 1) == .unknown { return nil }
            // «5 к 1 доллару», «100$ в 3 раза»: число после связки.
            // «умножить на 3», «поделить на 3» сюда не относятся: там «на» часть действия.
            let afterMathWord: Bool = { if case .math(let word) = token(index - 1) { return word.count > 1 } else { return false } }()
            if tokens[index] == .separator, !afterMathWord, isNumber(index + 1), isNumber(index - 1) || !isCurrency(index + 2) { return nil }
            // «100$ в тенге + 5000»: действие после валюты назначения.
            if tokens[index] == .separator, isCurrency(index + 1), case .math(let sign) = token(index + 2), sign.count == 1 { return nil }
            // «от 100 до 200 долларов».
            if parts.pieces[safe: index] == "до", numbers.count >= 2 { return nil }
        }
        let amounts = hits.filter(hasAmount)
        // У каждой из двух валют своя сумма («100$ + 5000 тенге», «1 usd = 500 kzt») или две суммы без действия.
        if codes.count == 2, codes.allSatisfy({ code in amounts.contains { $0.code == code } }) { return nil }
        if amounts.count >= 2, !hasMath { return nil }
        // «100 тенге в тенге», «доллар в долларах».
        if codes.count == 1, hits.count >= 2, hits.dropFirst().contains(where: isTarget) { return nil }

        // Сумма.
        var value: Double
        if numbers.isEmpty {
            // Курс: «курс доллара», «usd/kzt», «сколько тенге в долларе». Посторонних слов и действий быть не должно.
            guard !tokens.contains(.unknown), !hasMath else { return nil }
            value = 1
        } else {
            // Выражение без названий валют и без «в тенге» в конце: «100 + 15 %», «60000 со скидкой 15 %», «2 сайта по 60000».
            var expression: [String] = []
            for index in tokens.indices {
                if isCurrency(index) { continue }
                if tokens[index] == .separator, isCurrency(index + 1) { continue }
                if case .adjective = tokens[index] { continue }
                expression.append(parts.pieces[index])
            }
            let text = expression.joined(separator: " ").trimmingCharacters(in: .whitespaces)
            let single = numbers.count == 1 && !hasMath && !tokens.contains(.unknown)
            if single || (numbers.count == 1 && Double(text) != nil) {
                value = numbers[0].value
            } else if let answer = MathEngine.evaluate(text) {
                // Процент от суммы это не сумма; диапазон «100-200$» тоже.
                guard !answer.isPercent, answer.value >= 0 || numbers.count == 1 else { return nil }
                value = answer.value
            } else if numbers.count == 1, expression.first == "-" || expression.first == "−" || expression.first == "минус", expression.count == 2 {
                value = -numbers[0].value
            } else if tokens.contains(where: { if case .math(let sign) = $0 { return operators.contains(sign) } else { return false } }) {
                // Действие есть, а посчитать его не вышло: лучше промолчать, чем взять одно из чисел.
                return nil
            } else if let near = amounts.first {
                // «айфон 16 за 999$»: берётся число у валюты. Если после него идёт ещё число («1000 тенге на 3»), ответа нет.
                let chosen = isNumber(near.index - 1) ? near.index - 1 : near.index + 1
                guard !numbers.contains(where: { $0.index > chosen || abs($0.index - chosen) == 1 && $0.index != chosen }) else { return nil }
                value = numbers.first { $0.index == chosen }!.value
            } else if numbers.count == 1 {
                value = numbers[0].value
            } else {
                return nil
            }
            // Одно число должно относиться к валюте: «курс доллара 2020», «вон там 100» это не суммы.
            if numbers.count == 1 {
                let index = numbers[0].index
                let attached: Bool = {
                    switch token(index + 1) {
                    case .currency, .separator, .adjective, .noise, .math: return true
                    case .unknown: return expression.count > 1
                    default: break
                    }
                    if case .currency(_, let symbol, _) = token(index - 1), symbol { return true }
                    return false
                }()
                guard attached else { return nil }
                // «100 бат в тенге», «5 кг в рублях»: между числом и валютой незнакомое слово, а действия нет.
                if token(index + 1) == .unknown, MathEngine.evaluate(text) == nil { return nil }
            }
        }

        func other(_ code: String) -> String { code == defaultCurrency ? (code == "USD" ? "KZT" : "USD") : defaultCurrency }
        var source: String, target: String
        if codes.count == 2 {
            let first = hits.first { $0.code == codes[0] }!, second = hits.first { $0.code == codes[1] }!
            let firstHasAmount = amounts.contains { $0.code == codes[0] }, secondHasAmount = amounts.contains { $0.code == codes[1] }
            var reversed = (secondHasAmount && !firstHasAmount)
                || (!firstHasAmount && !secondHasAmount && isTarget(first) && !isTarget(second))
            // Без числа: «сколько тенге в долларе» и «сколько рублей стоит доллар» спрашивают про доллар,
            // а «сколько стоит доллар в тенге» и «сколько доллар в рублях» про него же, хотя он назван первым.
            let askWords: Set<String> = ["сколько", "how", "many", "much"]
            let asked = first.index > 0 && parts.pieces[..<first.index].allSatisfy { askWords.contains($0) }
            if numbers.isEmpty, asked, !firstHasAmount, !secondHasAmount {
                switch first.form {
                case .subject: reversed = false
                case .counted, .single: reversed = true
                case .unknown: reversed = second.form == .subject || second.form == .single || (second.form == .unknown && isTarget(second))
                }
            }
            (source, target) = reversed ? (codes[1], codes[0]) : (codes[0], codes[1])
        } else if let hit = hits.first, isTarget(hit), amounts.isEmpty {
            target = hit.code
            source = defaultCurrency
            // «5 млн в тенге» при тенге по умолчанию: сумма уже в тенге, показываем её в другой валюте.
            if source == target { target = other(source) }
        } else {
            source = codes[0]
            target = other(source)
        }
        guard source != target, let sourceRate = rates.perUSD[source], let targetRate = rates.perUSD[target], sourceRate > 0 else { return nil }

        let rate = targetRate / sourceRate
        func shown(_ code: String) -> String { symbols[code] ?? code }
        func money(_ v: Double, _ code: String) -> String { "\(number(v, maxFraction: moneyDigits(v))) \(shown(code))" }
        let result = value * rate
        let rateText = rate < 1 ? number(rate, maxFraction: 6) : number(rate, maxFraction: moneyDigits(rate))
        let extras = ["USD", "EUR", "KZT", "RUB"].filter { $0 != source && $0 != target }.prefix(3).compactMap { code -> String? in
            rates.perUSD[code].map { money(value * $0 / sourceRate, code) }
        }
        return ToolResult(kind: .currency, headline: "\(money(value, source)) = \(money(result, target))", value: money(result, target),
                          detail: (UnitsEngine.english ? "Rate" : "Курс") + ": 1 \(source) = \(rateText) \(target)", extras: Array(extras),
                          pair: CurrencyPair(from: source, to: target, amount: value))
    }

    // MARK: Общее

    private static func firstMatch(_ pattern: String, in text: String) -> [String]? {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]),
              let match = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) else { return nil }
        let ns = text as NSString
        return (0..<match.numberOfRanges).map { index in
            let range = match.range(at: index)
            return range.location == NSNotFound ? "" : ns.substring(with: range)
        }
    }
}

private extension Array {
    subscript(safe index: Int) -> Element? { indices.contains(index) ? self[index] : nil }
}
