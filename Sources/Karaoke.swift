import AppKit
import SwiftUI

/// Караоке по словам: когда звучит каждое слово строки и где оно стоит на экране.
/// Чистые функции, проверяются в самопроверке; то же самое в Visor.Core/Karaoke.cs.
enum Karaoke {
    /// Слово строки. Китайский и японский пишутся без пробелов, поэтому там каждый знак считается словом.
    struct Piece: Equatable {
        var text: String
        /// Номер первого знака в строке.
        let start: Int
        /// Стоит вплотную к предыдущему, без пробела.
        let glued: Bool
    }

    static func pieces<S: Sequence>(_ text: S) -> [Piece] where S.Element == Character {
        var out: [Piece] = []
        var previous: Character?
        for (index, char) in text.enumerated() {
            defer { previous = char }
            if char.isWhitespace { continue }
            let afterSpace = previous?.isWhitespace ?? true
            let split = isIdeograph(char) || (out.last?.text.first.map(isIdeograph) == true && (char.isLetter || char.isNumber))
            if afterSpace || split {
                out.append(Piece(text: String(char), start: index, glued: !afterSpace))
            } else {
                out[out.count - 1].text.append(char)
            }
        }
        return out
    }

    private static func isIdeograph(_ char: Character) -> Bool {
        guard let code = char.unicodeScalars.first?.value else { return false }
        return (0x3040...0x30FF).contains(code) || (0x3400...0x9FFF).contains(code)
    }

    // MARK: Время слов

    /// Сколько секунд на букву и какую часть строки занимает пение, если времени слов в каталоге нет.
    /// Подобрано по 1680 строкам LRCLIB с настоящим временем слов: средняя ошибка 0,4 с, обычная 0,26 с.
    static let perLetter: Double = 0.12
    static let sungShare: Double = 0.75

    private static func weight(_ piece: Piece) -> Double { Double(piece.text.count + 1) }

    static func estimate(_ pieces: [Piece], from start: Double, to end: Double?) -> [Double] {
        let total = pieces.reduce(0) { $0 + weight($1) }
        guard total > 0 else { return [] }
        let span = min(total * perLetter, end.map { max(0, $0 - start) * sungShare } ?? .infinity)
        var passed = 0.0
        return pieces.map { piece in
            defer { passed += weight(piece) }
            return start + passed / total * span
        }
    }

    /// Когда звучит каждое слово строки: из каталога, а если его там нет, примерно по длине слов.
    static func times(_ lines: [LyricLine], _ index: Int) -> [Double] {
        guard lines.indices.contains(index), let start = lines[index].time else { return [] }
        let pieces = pieces(lines[index].text)
        if !pieces.isEmpty, lines[index].words.count == pieces.count { return lines[index].words }
        return estimate(pieces, from: start, to: index + 1 < lines.count ? lines[index + 1].time : nil)
    }

    /// Сколько слов уже спето.
    static func sung(_ times: [Double], at position: Double) -> Int {
        times.prefix { $0 <= position + LRC.lead }.count
    }

    // MARK: Время слов из каталога

    struct Timed: Equatable {
        let time: Double
        let key: String
    }

    private static func fold(_ text: String) -> String {
        text.lowercased().folding(options: .diacriticInsensitive, locale: nil).filter { $0.isLetter || $0.isNumber }
    }

    /// Поле `lyricsfile` из LRCLIB: YAML, где у строки есть список words из text и start_ms.
    /// Нужны только слова раздела lines; незнакомые строки пропускаются.
    static func parse(_ file: String) -> [Timed] {
        var lines: [[(text: String, ms: Double?)]] = []
        var inside = false
        var dash: Int?
        // Строка из JSON хранится по-старому (NSString), и чтение по знаку шло десятые секунды: сначала своя копия.
        var file = file
        file.makeContiguousUTF8()
        for raw in file.utf8.split(whereSeparator: { $0 == 10 || $0 == 13 }) {
            var body = raw.drop { $0 == 32 }
            var indent = raw.count - body.count
            guard let head = body.first else { continue }
            if indent == 0, head != 45 { inside = body.starts(with: "lines:".utf8); continue }
            guard inside else { continue }
            if body.starts(with: "- ".utf8) {
                if dash == nil { dash = indent }
                if indent == dash { lines.append([]) } else if !lines.isEmpty { lines[lines.count - 1].append(("", nil)) }
                body = body.dropFirst(2)
                indent += 2
            }
            // Поля самой строки (её текст и начало) не нужны: только то, что глубже, в словах.
            guard let dash, indent > dash + 2, let word = lines.last?.indices.last else { continue }
            if body.starts(with: "text: ".utf8) {
                lines[lines.count - 1][word].text = scalar(Substring(body.dropFirst(6)))
            } else if body.starts(with: "start_ms: ".utf8) {
                lines[lines.count - 1][word].ms = Double(Substring(body.dropFirst(10)))
            }
        }
        return lines.flatMap(timed)
    }

    /// Куски строки каталога в слова: кусок бывает слогом или несколькими иероглифами.
    private static func timed(_ line: [(text: String, ms: Double?)]) -> [Timed] {
        var chars: [Character] = []
        var at: [Double] = []
        for (index, part) in line.enumerated() {
            guard let ms = part.ms else { continue }
            let next = index + 1 < line.count ? line[index + 1].ms ?? ms : ms + 300
            let count = part.text.count
            for (offset, char) in part.text.enumerated() {
                chars.append(char)
                at.append((ms + (next - ms) * Double(offset) / Double(count)) / 1000)
            }
        }
        return pieces(chars).compactMap { piece in
            let key = fold(piece.text)
            return key.isEmpty ? nil : Timed(time: at[piece.start], key: key)
        }
    }

    private static func scalar(_ value: Substring) -> String {
        if value.count > 1, value.hasPrefix("'"), value.hasSuffix("'") {
            return value.dropFirst().dropLast().replacingOccurrences(of: "''", with: "'")
        }
        if value.hasPrefix("\"") {
            return (try? JSONSerialization.jsonObject(with: Data(value.utf8), options: .fragmentsAllowed) as? String) ?? ""
        }
        return String(value)
    }

    /// Насколько слово каталога может отстоять от своей строки, секунды.
    private static let reach: Double = 1.5

    /// Время слов из записи каталога для уже выбранных строк. Запись бывает другой версией песни, с другой разбивкой
    /// на строки и со сдвигом: слова сопоставляются по порядку, общий сдвиг вычитается. nil — запись не подходит.
    static func attach(_ file: String, to lines: [LyricLine]) -> (lines: [LyricLine], matched: Double)? {
        struct Slot { let line: Int, piece: Int, key: String, from: Double, to: Double }
        let split = lines.map { pieces($0.text) }
        var slots: [Slot] = []
        for (index, line) in lines.enumerated() {
            guard let start = line.time else { return nil }
            let end = (index + 1 < lines.count ? lines[index + 1].time : nil) ?? start + 10
            for (number, piece) in split[index].enumerated() {
                let key = fold(piece.text)
                if !key.isEmpty { slots.append(Slot(line: index, piece: number, key: key, from: start - reach, to: end + reach)) }
            }
        }
        let words = parse(file)
        let rows = slots.count, columns = words.count
        guard rows > 0, columns > 0, rows < 4000, columns < 4000 else { return nil }
        // Слова сравниваются по номерам: сравнение строк в такой таблице занимало бы десятую секунды.
        var numbers: [String: Int] = [:]
        for slot in slots where numbers[slot.key] == nil { numbers[slot.key] = numbers.count }
        let wanted = slots.map { numbers[$0.key] ?? -1 }, given = words.map { numbers[$0.key] ?? -2 }
        func fits(_ row: Int, _ column: Int) -> Bool {
            wanted[row] == given[column] && words[column].time >= slots[row].from && words[column].time <= slots[row].to
        }
        // Наибольшая общая последовательность слов.
        var best = [UInt16](repeating: 0, count: (rows + 1) * (columns + 1))
        let wide = columns + 1
        for row in stride(from: rows - 1, through: 0, by: -1) {
            for column in stride(from: columns - 1, through: 0, by: -1) {
                best[row * wide + column] = fits(row, column) ? best[(row + 1) * wide + column + 1] + 1
                    : max(best[(row + 1) * wide + column], best[row * wide + column + 1])
            }
        }
        var found = lines.indices.map { [Double?](repeating: nil, count: split[$0].count) }
        var shifts: [Double] = []
        var row = 0, column = 0, matches = 0
        while row < rows, column < columns {
            if fits(row, column) {
                let slot = slots[row]
                found[slot.line][slot.piece] = words[column].time
                if slot.piece == 0, let start = lines[slot.line].time { shifts.append(words[column].time - start) }
                matches += 1
                row += 1
                column += 1
            } else if best[(row + 1) * wide + column] >= best[row * wide + column + 1] {
                row += 1
            } else {
                column += 1
            }
        }
        let matched = Double(matches) / Double(rows)
        guard matched >= 0.6, !shifts.isEmpty else { return nil }
        let shift = median(shifts)
        // Начала строк расходятся по-разному: разметка сделана для другой записи.
        guard median(shifts.map { abs($0 - shift) }) <= 0.35 else { return nil }
        var out = lines
        for index in lines.indices {
            guard let start = lines[index].time, found[index].compactMap({ $0 }).count * 2 >= split[index].count, !split[index].isEmpty else { continue }
            out[index].words = fill(found[index].map { $0.map { $0 - shift } }, split[index], from: start,
                                    to: index + 1 < lines.count ? lines[index + 1].time : nil)
        }
        return (out, matched)
    }

    /// Лучшая из записей каталога: где совпало больше слов.
    static func attach(best files: [String], to lines: [LyricLine]) -> [LyricLine]? {
        // Одну и ту же разметку в каталог добавляют по нескольку раз.
        var seen: Set<String> = []
        return files.filter { seen.insert($0).inserted }.compactMap { attach($0, to: lines) }.max { $0.matched < $1.matched }?.lines
    }

    private static func median(_ values: [Double]) -> Double { values.sorted()[values.count / 2] }

    /// Слова, которых в записи не нашлось, встают между найденными соседями. Последнее успевает загореться до смены строки.
    private static func fill(_ known: [Double?], _ pieces: [Piece], from start: Double, to end: Double?) -> [Double] {
        var out: [Double] = []
        for index in known.indices {
            if let time = known[index] { out.append(time); continue }
            let before = out.last ?? start
            let passed = index == 0 ? 0 : weight(pieces[index - 1])
            guard let next = known.indices.first(where: { $0 > index && known[$0] != nil }), let time = known[next] else {
                out.append(before + passed * perLetter)
                continue
            }
            let left = pieces[index..<next].reduce(passed) { $0 + weight($1) }
            out.append(before + max(0, time - before) * passed / left)
        }
        let latest = end.map { max(start, $0 - 0.15) } ?? .infinity
        var floor = -Double.infinity
        return out.map { time in
            floor = max(floor, min(latest, time))
            return floor
        }
    }

    // MARK: Место на экране

    struct Place: Equatable {
        let text: String
        let x: CGFloat
        let row: Int
        let width: CGFloat
    }

    struct Layout: Equatable {
        let places: [Place]
        let rows: Int
        let size: CGFloat
    }

    /// Раскладка строки по ширине жирных слов: слово становится жирным на своём месте, и строка не прыгает.
    /// Берётся самый крупный размер, при котором строка занимает не больше двух рядов (не мельче 0,6 от обычного).
    static func layout(_ text: String, width: CGFloat, size: CGFloat = 46, measure: (String, CGFloat) -> CGFloat) -> Layout {
        let pieces = pieces(text)
        let rightToLeft = isRightToLeft(text)
        let least = size * 0.6
        var current = size
        while true {
            let result = wrap(pieces, width: width, size: current, rightToLeft: rightToLeft, measure: measure)
            if current <= least || (result.rows <= 2 && result.places.allSatisfy { $0.width <= width }) { return result }
            current = max(least, current - 2)
        }
    }

    private static func wrap(_ pieces: [Piece], width: CGFloat, size: CGFloat, rightToLeft: Bool, measure: (String, CGFloat) -> CGFloat) -> Layout {
        let space = measure(" ", size)
        var rows: [[Place]] = [[]]
        var x: CGFloat = 0
        for piece in pieces {
            let wide = measure(piece.text, size)
            var left = x == 0 ? 0 : x + (piece.glued ? 0 : space)
            if x > 0, left + wide > width {
                rows.append([])
                left = 0
            }
            rows[rows.count - 1].append(Place(text: piece.text, x: left, row: rows.count - 1, width: wide))
            x = left + wide
        }
        // Арабский и иврит читаются справа налево: порядок слов в ряду зеркальный.
        let places = rows.flatMap { row in
            let total = row.last.map { $0.x + $0.width } ?? 0
            return rightToLeft ? row.map { Place(text: $0.text, x: total - $0.x - $0.width, row: $0.row, width: $0.width) } : row
        }
        return Layout(places: places, rows: rows.count, size: size)
    }

    static func isRightToLeft(_ text: String) -> Bool {
        text.unicodeScalars.contains { (0x0590...0x08FF).contains($0.value) }
    }

    /// Плеер уточняет позицию раз в секунду и иногда возвращает её на долю секунды: без этого слово успевало бы
    /// погаснуть и загореться снова. Возврат на 0,2 с и больше — это перемотка или сдвиг текста, он виден сразу.
    struct Clock {
        private var key = ""
        private var last = 0.0

        mutating func steady(_ position: Double, key: String) -> Double {
            if key == self.key, position < last, last - position < 0.2 { return last }
            self.key = key
            last = position
            return position
        }
    }
}

/// Строка песни из отдельных слов. Спетые жирные и белые, остальные обычные и бледнее.
struct KaraokeRow: View {
    let text: String
    let width: CGFloat
    /// Звучит эта строка: только в ней слова загораются.
    let current: Bool
    let sung: Int

    private static func font(_ size: CGFloat, _ weight: NSFont.Weight) -> NSFont { .systemFont(ofSize: size, weight: weight) }

    private static func measure(_ text: String, _ size: CGFloat, _ weight: NSFont.Weight) -> CGFloat {
        (text as NSString).size(withAttributes: [.font: font(size, weight)]).width
    }

    var body: some View {
        let layout = Karaoke.layout(text, width: width) { Self.measure($0, $1, .bold) }
        let font = Self.font(layout.size, .bold)
        let line = (font.ascender - font.descender + font.leading).rounded(.up)
        ZStack(alignment: .topLeading) {
            ForEach(Array(layout.places.enumerated()), id: \.offset) { index, place in
                let lit = current && index < sung
                ZStack(alignment: .leading) {
                    Text(place.text).fontWeight(.bold).opacity(lit ? 1 : 0)
                    // Обычное слово разрежено до ширины жирного: пробелы между словами остаются ровными.
                    Text(place.text).tracking(tracking(place, size: layout.size)).opacity(lit ? 0 : (current ? 0.5 : 1))
                }
                .font(.system(size: layout.size))
                .foregroundStyle(.white)
                .fixedSize()
                .offset(x: place.x, y: CGFloat(place.row) * line)
                .animation(.easeOut(duration: 0.16), value: lit)
            }
        }
        .frame(width: width, height: CGFloat(layout.rows) * line, alignment: .topLeading)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(text)
    }

    /// Арабские буквы соединяются, их не разрежают.
    private func tracking(_ place: Karaoke.Place, size: CGFloat) -> CGFloat {
        guard !Karaoke.isRightToLeft(place.text) else { return 0 }
        return (place.width - Self.measure(place.text, size, .regular)) / CGFloat(max(1, place.text.count))
    }
}
