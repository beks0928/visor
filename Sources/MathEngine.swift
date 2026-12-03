import Foundation

/// Калькулятор «Инструментов»: «12*(3+4)», «15% от 84 000», «корень из 16», «2 в степени 10», «5 умножить на 6»,
/// «5000 со скидкой 20%», «сколько процентов 30 от 200», «sin 30», «2pi», «5!», «1 млн / 8».
///
/// Ответ даётся только на выражение: одно число («310», «-5», «15%»), дата («2024-12-03») или телефон ответа не получают.
enum MathEngine {
    struct Answer: Equatable, Sendable {
        let value: Double
        /// Ответ в процентах: «30 из 200 в процентах» это 15 %.
        var isPercent = false
    }

    static func evaluate(_ input: String) -> Answer? {
        var text = input.lowercased().replacingOccurrences(of: "ё", with: "е")
        for space in ["\u{00A0}", "\u{202F}", "\t"] { text = text.replacingOccurrences(of: space, with: " ") }
        text = text.trimmingCharacters(in: .whitespacesAndNewlines)
        func replace(_ pattern: String, _ with: String) { text = text.replacingOccurrences(of: pattern, with: with, options: .regularExpression) }
        // Хвост: «2+2=», «2+2 = ?», «15% от 200?», «15% от 200 сколько».
        guard text.count <= 300 else { return nil }
        replace(#"^(?:(?:а|ну|подскажи|скажи|пожалуйста)\s+)+"#, "")
        replace(#"(?:\s*(?:=\s*\??|\?+|равно|сколько\s+будет|это\s+сколько|сколько\s+это|сколько|будет|пж|плиз|плз|пожалуйста))+$"#, "")
        guard !text.isEmpty, !looksLikeNotMath(text) else { return nil }
        // «84,000» это 84 тысячи только в английском запросе: в нём есть латинские буквы и нет русских.
        let english = text.contains { $0.isASCII && $0.isLetter } && !text.contains { ("а"..."я").contains($0) }
        func number(_ source: String) -> Double? { compute(source, english: english)?.value }

        // Вопросы про проценты, где ответ сам в процентах.
        let percentWord = #"(?:процентов|процента|процентах|проценты|процент|%)"#
        if let m = match(#"^(?:сколько\s+\#(percentWord)|какой\s+процент)\s+(?:составляет\s+)?(.+?)\s+(?:от|из)\s+(.+)$"#, text)
            ?? match(#"^(.+?)\s+(?:это\s+)?сколько\s+\#(percentWord)\s+(?:от|из)\s+(.+)$"#, text)
            ?? match(#"^(.+?)\s+(?:из|от)\s+(.+?)\s+в\s+\#(percentWord)$"#, text),
           let part = number(m[1]), let whole = number(m[2]), whole != 0 {
            return Answer(value: part / whole * 100, isPercent: true)
        }
        if let m = match(#"^(.+?)\s+(?:[а-я]+\s+)?(?:от|из)\s+(.+?)\s+(?:это\s+)?сколько\s+\#(percentWord)$"#, text)
            ?? match(#"^(.+?)\s+[а-я]+\s+(?:из|от)\s+(.+?)\s+в\s+\#(percentWord)$"#, text)
            ?? match(#"^процент\s+(.+?)\s+от\s+(.+)$"#, text),
           let part = number(m[1]), let whole = number(m[2]), whole != 0 {
            return Answer(value: part / whole * 100, isPercent: true)
        }
        if let m = match(#"^(?:[а-я]+\s+)?с\s+(.+?)\s+до\s+(.+?)\s+(?:(?:на\s+)?сколько\s+\#(percentWord)|в\s+\#(percentWord))$"#, text)
            ?? match(#"^(.+?)\s+до\s+(.+?)\s+в\s+\#(percentWord)$"#, text)
            ?? match(#"^разница\s+между\s+(.+?)\s+и\s+(.+?)\s+в\s+\#(percentWord)$"#, text),
           let a = number(m[1]), let b = number(m[2]), a != 0 {
            return Answer(value: (b - a) / a * 100, isPercent: true)
        }
        if let m = match(#"^(.+?)\s+(больше|меньше)\s+(.+?)\s+на\s+сколько\s+\#(percentWord)$"#, text),
           let a = number(m[1]), let b = number(m[3]), b != 0 {
            return Answer(value: abs(a - b) / b * 100, isPercent: true)
        }
        if let m = match(#"^во\s+сколько\s+раз\s+(.+?)\s+(больше|меньше)(?:\s+чем)?\s+(.+)$"#, text), let a = number(m[1]), let b = number(m[3]), a != 0, b != 0 {
            return Answer(value: m[2] == "больше" ? a / b : b / a)
        }
        if let m = match(#"^на\s+сколько\s+(.+?)\s+(?:больше|меньше)(?:\s+чем)?\s+(.+)$"#, text), let a = number(m[1]), let b = number(m[2]) {
            return Answer(value: abs(a - b))
        }
        if let m = match(#"^(.+?)\s+в\s+\#(percentWord)$"#, text), let value = number(m[1]) {
            return Answer(value: value * 100, isPercent: true)
        }
        if let m = match(#"^на\s+сколько\s+\#(percentWord)\s+(.+?)\s+(больше|меньше)(?:\s+чем)?\s+(.+)$"#, text),
           let a = number(m[1]), let b = number(m[3]), a != 0, b != 0 {
            return Answer(value: m[2] == "больше" ? (a - b) / b * 100 : (b - a) / b * 100, isPercent: true)
        }
        if let m = match(#"^было\s+(.+?)\s+стало\s+(.+?)(?:\s+сколько\s+\#(percentWord))?$"#, text), let a = number(m[1]), let b = number(m[2]), a != 0 {
            return Answer(value: (b - a) / a * 100, isPercent: true)
        }
        if let m = match(#"^(.+?)\s+это\s+(.+?)\s*(?:%|процент\w*)\s+от\s+(?:чего|какого\s+числа|скольки)$"#, text),
           let a = number(m[1]), let p = number(m[2]), p != 0 {
            return Answer(value: a / p * 100)
        }

        // Вводные слова: «сколько будет 2+2», «посчитай 15*4», “what is 2+2”.
        replace(#"^(?:(?:сколько\s+будет|сколько\s+это|сколько\s+составляет|сколько|посчитай|посчитать|вычисли|вычислить|чему\s+равно|чему\s+равен|найти|найди|реши|пожалуйста|число|what\s+is|what's|calculate|calc|compute|=)\s*)+"#, "")
        guard !text.isEmpty else { return nil }

        // Скидки, наценки, НДС, чаевые. P это число процентов.
        let p = #"(\d[\d\s.,]*?)\s*(?:%|процент\w*)"#
        let rules: [(String, (Double, Double) -> Double, Bool)] = [
            // (шаблон, формула от (X, P), порядок групп: true значит сначала X потом P)
            (#"^(.+?)\s+со\s+скидкой\s+(?:в\s+)?\#(p)$"#, { x, p in x * (1 - p / 100) }, true),
            (#"^(?:цена\s+)?(.+?)\s+скидк\w*\s+\#(p)$"#, { x, p in x * (1 - p / 100) }, true),
            (#"^(.+?)\s*-\s*\#(p)\s+скидк\w*$"#, { x, p in x * (1 - p / 100) }, true),
            (#"^скидк\w*\s+\#(p)\s+(?:на|от|с)\s+(.+)$"#, { x, p in x * (1 - p / 100) }, false),
            (#"^\#(p)\s+скидк\w*\s+(?:на|от|с)\s+(.+)$"#, { x, p in x * (1 - p / 100) }, false),
            (#"^наценк\w*\s+\#(p)\s+(?:на|к|от)\s+(.+)$"#, { x, p in x * (1 + p / 100) }, false),
            (#"^(.+?)\s+с\s+наценкой\s+(?:в\s+)?\#(p)$"#, { x, p in x * (1 + p / 100) }, true),
            (#"^чаевые\s+\#(p)\s+(?:от|с|на)\s+(.+)$"#, { x, p in x * p / 100 }, false),
            (#"^(.+?)\s*\+\s*чаевые\s+\#(p)$"#, { x, p in x * (1 + p / 100) }, true),
            (#"^выделить\s+ндс\s+\#(p)\s+из\s+(.+)$"#, { x, p in x - x / (1 + p / 100) }, false),
            (#"^ндс\s+\#(p)\s+(?:от|с|на)\s+(.+)$"#, { x, p in x * p / 100 }, false),
            (#"^(.+?)\s*\+\s*ндс\s+\#(p)$"#, { x, p in x * (1 + p / 100) }, true),
            (#"^(.+?)\s*\+\s*\#(p)\s+ндс$"#, { x, p in x * (1 + p / 100) }, true),
            (#"^(.+?)\s+без\s+ндс\s+\#(p)$"#, { x, p in x / (1 + p / 100) }, true),
            (#"^увеличить\s+(.+?)\s+на\s+\#(p)$"#, { x, p in x * (1 + p / 100) }, true),
            (#"^уменьшить\s+(.+?)\s+на\s+\#(p)$"#, { x, p in x * (1 - p / 100) }, true),
            (#"^прибавить\s+\#(p)\s+к\s+(.+)$"#, { x, p in x * (1 + p / 100) }, false),
            (#"^вычесть\s+\#(p)\s+из\s+(.+)$"#, { x, p in x * (1 - p / 100) }, false),
            (#"^(?:число\s+)?(.+?)\s+увелич\w+\s+на\s+\#(p)$"#, { x, p in x * (1 + p / 100) }, true),
            (#"^(?:число\s+)?(.+?)\s+уменьш\w+\s+на\s+\#(p)$"#, { x, p in x * (1 - p / 100) }, true),
            (#"^цена\s+(.+?)\s+минус\s+\#(p)$"#, { x, p in x * (1 - p / 100) }, true),
            (#"^(.+?)\s+с\s+(?:учетом\s+)?ндс\s+\#(p)$"#, { x, p in x * (1 + p / 100) }, true),
            (#"^\#(p)\s+ндс\s+(?:от|с)\s+(.+)$"#, { x, p in x * p / 100 }, false),
            (#"^(.+?)\s*\+?\s*наценк\w*\s+\#(p)$"#, { x, p in x * (1 + p / 100) }, true),
            // Без предлога: «скидка 10% 1500», «10% скидка 1500», «ндс 12% 1500», «наценка 20% 1500».
            (#"^скидк\w*\s+\#(p)\s+(\d.*)$"#, { x, p in x * (1 - p / 100) }, false),
            (#"^\#(p)\s+скидк\w*\s+(\d.*)$"#, { x, p in x * (1 - p / 100) }, false),
            (#"^ндс\s+\#(p)\s+(\d.*)$"#, { x, p in x * p / 100 }, false),
            (#"^наценк\w*\s+\#(p)\s+(\d.*)$"#, { x, p in x * (1 + p / 100) }, false),
        ]
        if let m = match(#"^(.+?)\s+со\s+скидкой\s+(\d+(?:[.,]\d+)?)$"#, text), let x = number(m[1]), let percent = number(m[2]) {
            return Answer(value: x * (1 - percent / 100))
        }
        for (pattern, formula, baseFirst) in rules {
            guard let m = match(pattern, text), let x = number(baseFirst ? m[1] : m[2]), let percent = number(baseFirst ? m[2] : m[1]) else { continue }
            return Answer(value: formula(x, percent))
        }

        // Доли, среднее, сумма, «умножь 5 на 6».
        let shares: [(String, Double)] = [("половина", 0.5), ("треть", 1.0 / 3), ("четверть", 0.25), ("две трети", 2.0 / 3), ("три четверти", 0.75)]
        for (word, share) in shares {
            if let m = match("^\(word)\\s+(?:от\\s+)?(.+)$", text), let x = number(m[1]) { return Answer(value: x * share) }
        }
        // Списки чисел: среднее, сумма, произведение, НОД, НОК.
        let listHead = #"среднее\s+арифметическое|среднее\s+значение|средний\s+балл|среднее|average|avg|mean|сумма|sum|произведение|разность|частное|наибольший\s+общий\s+делитель|наименьшее\s+общее\s+кратное|нод|нок|gcd|lcm"#
        if let m = match(#"^(\#(listHead))\s*\(?\s*(?:чисел\s+)?(.+?)\)?$"#, text) {
            let numeric = ["нод", "нок", "gcd", "lcm"].contains(m[1]) || m[1].hasPrefix("наи")
            let parts = (numeric ? m[2].replacingOccurrences(of: ",", with: " ") : m[2]).replacingOccurrences(of: " и ", with: " ").split(whereSeparator: { $0 == " " || $0 == ";" })
                .map { $0.trimmingCharacters(in: CharacterSet(charactersIn: ",")) }.filter { !$0.isEmpty }
            let values = parts.compactMap { Double($0.replacingOccurrences(of: ",", with: ".")) }
            let head = m[1]
            if values.count >= 2, values.count == parts.count {
                let total = values.reduce(0, +)
                if head.hasPrefix("сред") || ["average", "avg", "mean"].contains(head) { return Answer(value: total / Double(values.count)) }
                if head == "сумма" || head == "sum" { return Answer(value: total) }
                if head == "произведение" { return Answer(value: values.reduce(1, *)) }
                if head == "разность", values.count == 2 { return Answer(value: values[0] - values[1]) }
                if head == "частное", values.count == 2, values[1] != 0 { return Answer(value: values[0] / values[1]) }
                if let common = Parser.common(head.hasPrefix("наиб") || head == "нод" || head == "gcd" ? "gcd" : "lcm", values) { return Answer(value: common) }
            } else if head == "сумма" || head == "sum", let value = number(m[2]) {
                return Answer(value: value)
            }
        }
        // «5 штук по 2000», «3 раза по 4», «по 2000 5 штук».
        if let m = match(#"^(\d+)\s+(?:[а-яa-z]+\s+)?по\s+(\d.*)$"#, text), let count = number(m[1]), let each = number(m[2]) { return Answer(value: count * each) }
        if let m = match(#"^по\s+(\d.*?)\s+(\d+)\s*(?:штук\w*|шт\.?|раз\w*)?$"#, text), let each = number(m[1]), let count = number(m[2]) { return Answer(value: count * each) }
        // «остаток от деления 17 на 5», «17 по модулю 5», «целая часть от 17/5».
        if let m = match(#"^остаток\s+(?:от\s+)?(?:деления\s+)?(.+?)\s+на\s+(.+)$"#, text) ?? match(#"^(.+?)\s+по\s+модулю\s+(.+)$"#, text),
           let a = number(m[1]), let b = number(m[2]), b != 0 {
            return Answer(value: a.truncatingRemainder(dividingBy: b))
        }
        if let m = match(#"^целая\s+часть\s+(?:от\s+)?(.+)$"#, text), let x = number(m[1]) { return Answer(value: x.rounded(.towardZero)) }
        // «округлить 3.14159 до 2 знаков», «до сотых», «до сотен».
        if let m = match(#"^округли(?:ть)?\s+(.+?)(?:\s+до\s+(?:(\d+)\s+знак\w*|(десятых|сотых|тысячных|целых|десятков|сотен|тысяч)))?$"#, text), let x = number(m[1]) {
            let places: Double = !m[2].isEmpty ? (Double(m[2]) ?? 0)
                : ["десятых": 1, "сотых": 2, "тысячных": 3, "целых": 0, "десятков": -1, "сотен": -2, "тысяч": -3][m[3]] ?? 0
            let scale = pow(10, places)
            return Answer(value: (x * scale).rounded() / scale)
        }
        if let m = match(#"^(\d+\s*/\s*\d+)\s+от\s+(.+)$"#, text), let share = number(m[1]), let x = number(m[2]) { return Answer(value: share * x) }
        if let m = match(#"^умножь\s+(.+?)\s+на\s+(.+)$"#, text), let a = number(m[1]), let b = number(m[2]) { return Answer(value: a * b) }
        if let m = match(#"^раздели\s+(.+?)\s+на\s+(.+)$"#, text), let a = number(m[1]), let b = number(m[2]), b != 0 { return Answer(value: a / b) }
        if let m = match(#"^корень\s+(\d+|[а-я]+)(?:-?[а-я]{1,2})?\s+степени\s+из\s+(.+)$"#, text),
           let n = Double(m[1]) ?? ordinals[m[1]].map(Double.init), n != 0, let x = number(m[2]) {
            return Answer(value: pow(x, 1 / n))
        }
        if let m = match(#"^квадрат\s+(?:числа\s+)?(.+)$"#, text), let x = number(m[1]) { return Answer(value: x * x) }
        if let m = match(#"^куб\s+(?:числа\s+)?(.+)$"#, text), let x = number(m[1]) { return Answer(value: x * x * x) }

        guard let result = compute(text, english: english), result.used else { return nil }
        return Answer(value: result.value)
    }

    private static let ordinals: [String: Int] = ["первой": 1, "второй": 2, "третьей": 3, "четвертой": 4, "пятой": 5, "шестой": 6, "седьмой": 7,
                                                   "восьмой": 8, "девятой": 9, "десятой": 10]

    /// Выражение со словами: «5 умножить на 6», «2 в степени 10», «корень из 16».
    private static func compute(_ source: String, english: Bool) -> (value: Double, used: Bool)? {
        var text = source
        func replace(_ pattern: String, _ with: String) { text = text.replacingOccurrences(of: pattern, with: with, options: .regularExpression) }
        // Градусы у аргумента подразумеваются: «синус 30 градусов».
        replace(#"\s*градус[а-я]*"#, "")
        // Функции словами.
        for (pattern, name) in [("арксинус", "asin "), ("арккосинус", "acos "), ("арктангенс", "atan "), ("arcsin", "asin"), ("arccos", "acos"),
                                ("arctg", "atan"), ("arctan", "atan"), ("косинус", "cos "), ("синус", "sin "), ("котангенс", "ctg "),
                                ("тангенс", "tg "), (#"натуральный\s+логарифм"#, "ln "), (#"десятичный\s+логарифм"#, "lg "),
                                (#"двоичный\s+логарифм"#, "log2 ")] {
            replace(pattern, name)
        }
        replace(#"(?:логарифм|лог|log)\s+по\s+основанию\s+(\S+)\s+(?:от\s+)?(\S+)"#, "log($2; $1)")
        replace(#"(?:логарифм|лог|log)\s+(\S+)\s+по\s+основанию\s+(\S+)"#, "log($1; $2)")
        replace(#"log_(\d+)\s*\(?([\d.,]+)\)?"#, "log($2; $1)")
        replace(#"логарифм"#, "lg ")
        replace(#"модуль\s+(?:числа\s+|от\s+)?"#, "abs ")
        replace(#"факториал\s+(?:числа\s+)?(\d+)"#, "$1!")
        replace(#"(\d+)\s+факториал"#, "$1!")
        replace(#"\s+пополам"#, "/2")
        // Таблица умножения и числа словами: «дважды два», «пятью пять», «3 раза по 4».
        for (word, digit) in [("дважды", "2*"), ("трижды", "3*"), ("четырежды", "4*"), ("пятью", "5*"), ("шестью", "6*"), ("семью", "7*"),
                              ("восемью", "8*"), ("девятью", "9*")] {
            replace("(?<![а-я])\(word)\\s+", digit)
        }
        for (word, digit) in [("один", "1"), ("два", "2"), ("три", "3"), ("четыре", "4"), ("пять", "5"), ("шесть", "6"), ("семь", "7"),
                              ("восемь", "8"), ("девять", "9"), ("десять", "10")] {
            replace("(?<![а-я])\(word)(?![а-я])", digit)
        }
        replace(#"(\d+)\s+раза?\s+по\s+"#, "$1*")
        replace(#"\s*(?:умножить|умноженное|помножить|умножаем)\s+на\s*"#, "*")
        replace(#"\s*умножить\s+(?=\d)"#, "*")
        replace(#"\s*(?:разделить|делить|поделить|деленное|разделенное|делим|поделим)\s+на\s*"#, "/")
        // Школьное деление двоеточием: «144:12», «10 : 2». «10:30» остаётся временем.
        replace(#"(\d)\s+:\s+(?=\d)"#, "$1/")
        replace(#"(?<![\d:])(\d{3,}|2[4-9]|[3-9]\d):(?=\d+(?![\d:]))"#, "$1/")
        replace(#"\s*//\s*"#, " div ")
        // Степени словами: «во второй степени», «в минус 3 степени», «в степени 1/2».
        for (word, value) in ordinals { replace("\\s*во?\\s+минус\\s+\(word)\\s+степени", "^(-\(value))"); replace("\\s*во?\\s+\(word)\\s+степени", "^\(value)") }
        replace(#"\s*во?\s+минус\s+(\d+)(?:-?[а-я]{1,2})?\s+степени"#, "^(-$1)")
        replace(#"\s*в\s+степени\s+(\d+\s*/\s*\d+)"#, "^($1)")
        replace(#"корень\s+квадратный(?:\s+из)?\s*"#, "sqrt ")
        replace(#"корень\s+кубический(?:\s+из)?\s*"#, "cbrt ")
        replace(#"(\d)\s+корн(?:я|ей)\s+из\s*"#, "$1*sqrt ")
        replace(#"\s+(?:плюс|plus|прибавить)\s+"#, "+")
        replace(#"\s+(?:минус|minus|отнять|вычесть)\s+"#, "-")
        replace(#"\s+(?:times|multiplied\s+by)\s+"#, "*")
        replace(#"\s+divided\s+by\s+"#, "/")
        replace(#"\s*в\s+квадрате"#, "^2")
        replace(#"\s*в\s+кубе"#, "^3")
        replace(#"\s*во?\s+(-?\d+)(?:-?[а-я]{1,2})?\s+степени"#, "^$1")
        replace(#"\s*в\s+степени\s*"#, "^")
        replace(#"кубический\s+корень(?:\s+из)?\s*"#, "cbrt ")
        replace(#"(?:квадратный\s+)?корень(?:\s+из)?\s*"#, "sqrt ")
        replace(#"(\d)\s*(?:процентов|процента|процент|проц\.?|percent)(?![a-zа-я])"#, "$1%")
        replace(#"(?<![a-zа-я])пи(?![a-zа-я])"#, "pi")
        // «5 x 6», «2х2» (и латинская, и русская буква), но не шестнадцатеричное 0xFF.
        replace(#"(?<=[\d)])(?<!(?<![\d.,])0)\s*[xх]\s*(?=[\d(])"#, "*")
        for (from, to) in [("²", "^2"), ("³", "^3"), ("√", "sqrt "), ("∛", "cbrt "), ("π", "pi"), ("×", "*"), ("·", "*"), ("⋅", "*"), ("•", "*"),
                           ("÷", "/"), ("**", "^"), ("−", "-"), ("–", "-"), ("—", "-"), ("[", "("), ("]", ")"), ("{", "("), ("}", ")")] {
            text = text.replacingOccurrences(of: from, with: to)
        }
        var parser = Parser(text: text, english: english)
        guard let value = parser.parse(), value.isFinite else { return nil }
        // Шум двоичной арифметики: 0.1 + 0.2 - 0.3 это ноль, а не 5,55·10⁻¹⁷.
        let tidy = abs(value) < 1e9 ? (Double(String(format: "%.12g", value)) ?? value) : value
        return (abs(tidy) < 1e-13 && abs(value) < 1e-13 ? 0 : tidy, parser.used)
    }

    /// Даты, телефоны и диапазоны выглядят как примеры, но ими не являются.
    private static func looksLikeNotMath(_ text: String) -> Bool {
        func has(_ pattern: String) -> Bool { text.range(of: pattern, options: .regularExpression) != nil }
        if has(#"^\d{1,4}([-/.])\d{1,2}\1\d{1,4}$"#) { return true }                      // 2024-12-03, 12/03/2026
        if has(#"^\d{1,2}\.\d{1,2}\s*-\s*\d{1,2}\.\d{1,2}$"#) { return true }             // 3.12-10.12
        if has(#"^(1[89]|20)\d\d\s*[-/]\s*(1[89]|20)\d\d$"#) { return true }               // 2025-2026
        let digits = text.filter(\.isNumber).count
        if digits >= 10, has(#"^\+?[\d\s()-]+$"#), text.hasPrefix("+") || text.filter({ $0 == "-" }).count >= 2 { return true }   // телефон
        if let m = match(#"^(\d+)-(\d+)%?$"#, text), let a = Double(m[1]), let b = Double(m[2]), a < b { return true }             // 10-15%, 5-7, 555-1234
        if has(#"^(1[89]|20)\d\d\s*-\s*\d{1,2}$"#) || has(#"^\d{1,2}/(1[89]|20)\d\d$"#) { return true }                              // 2026-12, 12/2026
        if text == "24/7" { return true }
        if let m = match(#"^(\d+)/(\d+)$"#, text), m[1] == m[2] { return true }                                                       // 50/50
        return false
    }

    private static func match(_ pattern: String, _ text: String) -> [String]? {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]),
              let found = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) else { return nil }
        let ns = text as NSString
        return (0..<found.numberOfRanges).map { index in
            let range = found.range(at: index)
            return range.location == NSNotFound ? "" : ns.substring(with: range)
        }
    }

    // MARK: Разбор выражения

    private struct Parser {
        struct Val { var value: Double; var percent = false }

        private let chars: [Character]
        private var pos = 0
        private let english: Bool
        /// Было действие, функция, константа или запись в другой системе счисления: иначе это просто число.
        private(set) var used = false
        /// Сколько раз встретилось число пи: с ним угол считается в радианах.
        private var piCount = 0
        /// Глубина вложенности: сотни скобок подряд обрывают разбор, а не программу.
        private var depth = 0

        init(text: String, english: Bool) {
            chars = Array(text)
            self.english = english
        }

        mutating func parse() -> Double? {
            guard let value = expr() else { return nil }
            skip()
            return pos == chars.count ? value.value : nil
        }

        private mutating func skip() { while pos < chars.count, chars[pos] == " " { pos += 1 } }
        private func peek(_ offset: Int = 0) -> Character? { pos + offset < chars.count ? chars[pos + offset] : nil }

        private mutating func accept(_ char: Character) -> Bool {
            skip()
            guard peek() == char else { return false }
            pos += 1
            return true
        }

        /// Слово целиком («от», «mod»), после которого не идёт буква.
        private mutating func acceptWord(_ words: [String]) -> String? {
            skip()
            for word in words {
                let letters = Array(word)
                guard pos + letters.count <= chars.count, Array(chars[pos..<(pos + letters.count)]) == letters else { continue }
                if let next = peek(letters.count), next.isLetter { continue }
                pos += letters.count
                return word
            }
            return nil
        }

        private mutating func expr() -> Val? {
            guard var left = term() else { return nil }
            while true {
                let plus: Bool
                if accept("+") { plus = true } else if accept("-") { plus = false } else { break }
                guard let right = term() else { return nil }
                used = true
                if left.percent, right.percent {
                    // «50% + 50%» это 100 %.
                    left = Val(value: plus ? left.value + right.value : left.value - right.value, percent: true)
                } else {
                    // «84000 + 15%» это прибавить 15% от 84000.
                    let amount = right.percent ? left.value * right.value : right.value
                    left = Val(value: plus ? left.value + amount : left.value - amount)
                }
            }
            return left
        }

        private mutating func term() -> Val? {
            guard var left = unary() else { return nil }
            while true {
                skip()
                if left.percent, acceptWord(["от", "of", "из"]) != nil {
                    // «15% от 84 000», «15% от суммы 84000».
                    _ = acceptWord(["суммы", "числа", "стоимости", "цены"])
                    guard let right = unary() else { return nil }
                    left = Val(value: left.value * right.value)
                } else if accept("*") {
                    guard let right = unary() else { return nil }
                    left = Val(value: left.value * right.value)
                } else if accept("/") {
                    guard let right = unary(), right.value != 0 else { return nil }
                    left = Val(value: left.value / right.value)
                } else if acceptWord(["mod"]) != nil || acceptModulo() {
                    guard let right = unary(), right.value != 0 else { return nil }
                    left = Val(value: left.value.truncatingRemainder(dividingBy: right.value))
                } else if acceptWord(["div"]) != nil {
                    guard let right = unary(), right.value != 0 else { return nil }
                    left = Val(value: (left.value / right.value).rounded(.towardZero))
                } else if let next = peek(), next == "(" || startsKnownName() {
                    // «2(3+4)», «2pi», «(2+3)(4+5)».
                    guard let right = unary() else { return nil }
                    left = Val(value: left.value * right.value)
                } else {
                    break
                }
                used = true
            }
            return left
        }

        /// «10 % 3» это остаток от деления: знак процента, после которого сразу идёт число.
        private mutating func acceptModulo() -> Bool {
            skip()
            guard peek() == "%" else { return false }
            var ahead = pos + 1
            while ahead < chars.count, chars[ahead] == " " { ahead += 1 }
            guard ahead < chars.count, chars[ahead].isNumber || chars[ahead] == "(" else { return false }
            pos += 1
            return true
        }

        private mutating func unary() -> Val? {
            depth += 1
            defer { depth -= 1 }
            guard depth < 200 else { return nil }
            if accept("-") {
                guard let value = unary() else { return nil }
                return Val(value: -value.value, percent: value.percent)
            }
            return power()
        }

        private mutating func power() -> Val? {
            guard let base = postfix() else { return nil }
            if accept("^") {
                // Показатель может быть отрицательным; степень старше унарного минуса слева: -2^2 = -4.
                guard let exponent = unary() else { return nil }
                used = true
                return Val(value: pow(base.value, exponent.value))
            }
            return base
        }

        private mutating func postfix() -> Val? {
            guard var value = primary() else { return nil }
            while true {
                skip()
                if peek() == "°" { pos += 1; continue }
                if peek() == "!" {
                    guard value.value >= 0, value.value <= 170, value.value == value.value.rounded() else { return nil }
                    pos += 1
                    value = Val(value: (1...max(1, Int(value.value))).reduce(1.0) { $0 * Double($1) })
                    used = true
                } else if peek() == "%" {
                    // Перед числом это остаток от деления, его разбирает term.
                    var ahead = pos + 1
                    while ahead < chars.count, chars[ahead] == " " { ahead += 1 }
                    if ahead < chars.count, chars[ahead].isNumber || chars[ahead] == "(" { break }
                    pos += 1
                    value = Val(value: value.value / 100, percent: true)
                } else {
                    break
                }
            }
            return value
        }

        private static let functions: Set<String> = ["sqrt", "cbrt", "sin", "cos", "tg", "tan", "ctg", "cot", "ln", "log", "lg", "log10", "log2",
                                                     "abs", "exp", "round", "floor", "ceil", "min", "max", "asin", "acos", "atan", "gcd", "lcm"]
        /// Функции от списка: у них запятая без пробела тоже разделяет числа, «max(3,5)» это 5.
        private static let listFunctions: Set<String> = ["min", "max", "gcd", "lcm"]

        /// НОД и НОК целых чисел.
        static func common(_ name: String, _ values: [Double]) -> Double? {
            guard values.count >= 2, values.allSatisfy({ $0 == $0.rounded() && abs($0) < 1e15 && $0 != 0 }) else { return nil }
            func gcd(_ a: Int, _ b: Int) -> Int { b == 0 ? abs(a) : gcd(b, a % b) }
            let numbers = values.map { Int($0) }
            if name == "gcd" { return Double(numbers.dropFirst().reduce(numbers[0], gcd)) }
            var result = abs(numbers[0])
            for value in numbers.dropFirst() {
                let (product, overflow) = result.multipliedReportingOverflow(by: abs(value))
                if overflow { return nil }
                result = product / gcd(result, value)
            }
            return Double(result)
        }

        private func name(at start: Int) -> String {
            var end = start
            while end < chars.count, chars[end].isLetter && chars[end].isASCII { end += 1 }
            // log2, log10.
            if end > start, String(chars[start..<end]) == "log" { while end < chars.count, chars[end].isNumber { end += 1 } }
            return String(chars[start..<end])
        }

        private func startsKnownName() -> Bool {
            let word = name(at: pos)
            return Self.functions.contains(word) || word == "pi" || word == "e"
        }

        private mutating func primary() -> Val? {
            skip()
            guard let first = peek() else { return nil }
            if first == "(" {
                pos += 1
                guard let inner = expr() else { return nil }
                skip()
                // Незакрытая скобка в конце строки считается закрытой.
                if peek() == ")" { pos += 1 } else if pos < chars.count { return nil }
                return Val(value: inner.value)
            }
            if first == "|" {
                pos += 1
                guard let inner = expr(), accept("|") else { return nil }
                used = true
                return Val(value: abs(inner.value))
            }
            if first.isLetter {
                let word = name(at: pos)
                if word == "pi" || word == "e" {
                    pos += word.count
                    used = true
                    if word == "pi" { piCount += 1 }
                    return Val(value: word == "pi" ? .pi : M_E)
                }
                guard Self.functions.contains(word) else { return nil }
                pos += word.count
                used = true
                var arguments: [Double] = []
                let piBefore = piCount
                skip()
                if peek() == "(" {
                    pos += 1
                    let wasList = listArguments, wasInside = insideFunction
                    listArguments = Self.listFunctions.contains(word)
                    insideFunction = true
                    defer { listArguments = wasList; insideFunction = wasInside }
                    repeat {
                        guard let argument = expr() else { return nil }
                        arguments.append(argument.value)
                        skip()
                    } while accept(";") || acceptArgumentComma()
                    skip()
                    if peek() == ")" { pos += 1 } else if pos < chars.count { return nil }
                } else {
                    // «sin 30», «sqrt 16 + 1»: аргумент без скобок это ближайшее число. Дробь входит целиком: «корень из 1/4», «sin pi/6».
                    guard var argument = unary() else { return nil }
                    while true {
                        skip()
                        guard peek() == "/", let next = peek(1), next.isNumber else { break }
                        pos += 1
                        guard let divisor = number(), divisor != 0 else { return nil }
                        argument = Val(value: argument.value / divisor)
                    }
                    arguments.append(argument.value)
                }
                guard let result = Self.apply(word, arguments, radians: piCount > piBefore), result.isFinite else { return nil }
                return Val(value: result)
            }
            return number().map { Val(value: $0) }
        }

        /// Запятая с пробелом после неё разделяет аргументы: «round(2.567, 2)». Без пробела это дробная часть.
        private mutating func acceptArgumentComma() -> Bool {
            guard peek() == ",", peek(1) == " " || listArguments else { return false }
            pos += 1
            return true
        }

        private var listArguments = false
        /// Внутри скобок функции запятая не бывает разделителем тысяч: «round(2,567, 2)».
        private var insideFunction = false

        /// Школьная тригонометрия: углы в градусах. Если в аргументе есть пи, то в радианах: sin(pi/2) = 1.
        private static func apply(_ name: String, _ a: [Double], radians: Bool) -> Double? {
            guard let x = a.first else { return nil }
            // Лишние аргументы это ошибка записи, а не повод их молча отбросить.
            let limit = ["round", "log"].contains(name) ? 2 : listFunctions.contains(name) ? Int.max : 1
            guard a.count <= limit else { return nil }
            func rounded(_ value: Double) -> Double { (value * 1e12).rounded() / 1e12 }
            let angle = radians ? x : x * .pi / 180
            switch name {
            case "sqrt": return x < 0 ? nil : sqrt(x)
            case "cbrt": return cbrt(x)
            case "sin": return rounded(sin(angle))
            case "cos": return rounded(cos(angle))
            case "tg", "tan": return abs(cos(angle)) < 1e-12 ? nil : rounded(tan(angle))
            case "ctg", "cot": return abs(sin(angle)) < 1e-12 ? nil : rounded(1 / tan(angle))
            case "asin": return abs(x) > 1 ? nil : rounded(asin(x) * 180 / .pi)
            case "acos": return abs(x) > 1 ? nil : rounded(acos(x) * 180 / .pi)
            case "atan": return rounded(atan(x) * 180 / .pi)
            case "gcd", "lcm": return common(name, a)
            case "ln": return x <= 0 ? nil : log(x)
            case "log" where a.count == 2: return x <= 0 || a[1] <= 0 || a[1] == 1 ? nil : rounded(log(x) / log(a[1]))
            case "log", "lg", "log10": return x <= 0 ? nil : rounded(log10(x))
            case "log2": return x <= 0 ? nil : rounded(log2(x))
            case "abs": return abs(x)
            case "exp": return exp(x)
            case "round":
                let scale = pow(10, a.count > 1 ? a[1] : 0)
                return (x * scale).rounded() / scale
            case "floor": return floor(x)
            case "ceil": return ceil(x)
            case "min": return a.min()
            case "max": return a.max()
            default: return nil
            }
        }

        /// Число: «84 000», «1,5», «.5», «1,000,000», «1e6», «0xFF», «0b1010», «2к», «5 тыс», «1,5 млн».
        private mutating func number() -> Double? {
            guard let first = peek() else { return nil }
            if first == "0", let kind = peek(1), "xbo".contains(kind) {
                let radix = kind == "x" ? 16 : kind == "b" ? 2 : 8
                var end = pos + 2
                while end < chars.count, chars[end].isHexDigit || chars[end].isNumber { end += 1 }
                guard end > pos + 2, let value = Int(String(chars[(pos + 2)..<end]), radix: radix) else { return nil }
                pos = end
                used = true
                return Double(value)
            }
            var digits = ""
            var end = pos
            while end < chars.count, chars[end].isNumber, chars[end].isASCII { digits.append(chars[end]); end += 1 }
            func isDigit(_ index: Int) -> Bool { index < chars.count && chars[index].isNumber && chars[index].isASCII }
            // «84 000», «1 000 000»: группы ровно по три цифры. «1 2 + 3» числом не считается.
            if !digits.isEmpty, digits.count <= 3 {
                while end < chars.count, chars[end] == " ", isDigit(end + 1), isDigit(end + 2), isDigit(end + 3), !isDigit(end + 4) {
                    digits += String(chars[(end + 1)...(end + 3)])
                    end += 4
                }
            }
            // «1,000,000» всегда тысячи; «84,000» тысячи только в английском запросе, по-русски это 84.
            if !digits.isEmpty, digits.count <= 3, end < chars.count, chars[end] == "," {
                var groups = 0
                var scan = end
                var grouped = digits
                while scan < chars.count, chars[scan] == ",", isDigit(scan + 1), isDigit(scan + 2), isDigit(scan + 3), !isDigit(scan + 4) {
                    grouped += String(chars[(scan + 1)...(scan + 3)])
                    scan += 4
                    groups += 1
                }
                // «0,125» всегда дробь. В списке аргументов запятая разделяет числа.
                if digits != "0", !listArguments, !insideFunction, groups >= 2 || (groups == 1 && english) {
                    digits = grouped
                    end = scan
                }
            }
            if end < chars.count, chars[end] == "." || (chars[end] == "," && !listArguments), isDigit(end + 1) {
                digits += "."
                end += 1
                while isDigit(end) { digits.append(chars[end]); end += 1 }
            }
            guard !digits.isEmpty, digits != "." else { return nil }
            // 1e6, 2.5e-3.
            if end < chars.count, chars[end] == "e" {
                var scan = end + 1
                if scan < chars.count, chars[scan] == "-" || chars[scan] == "+" { scan += 1 }
                if isDigit(scan) {
                    while isDigit(scan) { scan += 1 }
                    if !(scan < chars.count && chars[scan].isLetter) {
                        digits += String(chars[end..<scan])
                        end = scan
                        used = true
                    }
                }
            }
            guard var value = Double(digits) else { return nil }
            pos = end
            // «2к», «5 тыс», «1,5 млн», «2 млрд».
            let suffixes: [(String, Double)] = [("миллиард", 1e9), ("млрд", 1e9), ("миллион", 1e6), ("млн", 1e6), ("тысяч", 1e3), ("тыс", 1e3), ("к", 1e3), ("k", 1e3)]
            var scan = pos
            while scan < chars.count, chars[scan] == " " { scan += 1 }
            for (suffix, factor) in suffixes {
                let letters = Array(suffix)
                guard scan + letters.count <= chars.count, Array(chars[scan..<(scan + letters.count)]) == letters else { continue }
                // Однобуквенное «к» пишут слитно с числом.
                if letters.count == 1, scan != pos { continue }
                var after = scan + letters.count
                // «тысяч», «миллиона», «миллиардов», «тыс.».
                if letters.count > 3 { while after < chars.count, chars[after].isLetter { after += 1 } }
                if after < chars.count, chars[after] == "." { after += 1 }
                if after < chars.count, chars[after].isLetter { continue }
                value *= factor
                pos = after
                break
            }
            return value
        }
    }

    // MARK: Показ

    /// Ответ калькулятора: до 8 знаков после запятой, степень десяти у очень больших и очень малых.
    @MainActor
    static func format(_ value: Double) -> String {
        let size = abs(value)
        if size == 0 { return "0" }
        if size >= 1e16 || size < 1e-8 { return UnitsEngine.scientific(value, digits: 6) }
        return ToolsEngine.number(value, maxFraction: 8)
    }
}
