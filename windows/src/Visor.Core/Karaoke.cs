using System.Text;
using System.Text.Json;

namespace Visor.Core;

/// <summary>Караоке по словам: когда звучит каждое слово строки и где оно стоит на экране. Как Sources/Karaoke.swift.</summary>
public static class Karaoke
{
    /// <summary>Слово строки, номер его первого знака и стоит ли оно вплотную к предыдущему, без пробела.
    /// Китайский и японский пишутся без пробелов, поэтому там каждый знак считается словом.</summary>
    public sealed record Piece(string Text, int Start, bool Glued);

    public static List<Piece> Pieces(string text)
    {
        var pieces = new List<Piece>();
        var afterSpace = true;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                afterSpace = true;
                continue;
            }
            var split = IsIdeograph(c) || (pieces.Count > 0 && IsIdeograph(pieces[^1].Text[0]) && char.IsLetterOrDigit(c));
            if (afterSpace || split) pieces.Add(new Piece(c.ToString(), i, !afterSpace));
            else pieces[^1] = pieces[^1] with { Text = pieces[^1].Text + c };
            afterSpace = false;
        }
        return pieces;
    }

    private static bool IsIdeograph(char c) => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF';

    // Время слов

    /// <summary>Сколько секунд на букву и какую часть строки занимает пение, если времени слов в каталоге нет.
    /// Подобрано по 1680 строкам LRCLIB с настоящим временем слов: средняя ошибка 0,4 с, обычная 0,26 с.</summary>
    public const double PerLetter = 0.12;
    public const double SungShare = 0.75;

    private static double Weight(Piece piece) => piece.Text.Length + 1;

    public static double[] Estimate(IReadOnlyList<Piece> pieces, double start, double? end)
    {
        var total = pieces.Sum(Weight);
        if (total <= 0) return [];
        var span = Math.Min(total * PerLetter, end is { } e ? Math.Max(0, e - start) * SungShare : double.PositiveInfinity);
        var passed = 0.0;
        var times = new double[pieces.Count];
        for (var i = 0; i < pieces.Count; i++)
        {
            times[i] = start + passed / total * span;
            passed += Weight(pieces[i]);
        }
        return times;
    }

    /// <summary>Когда звучит каждое слово строки: из каталога, а если его там нет, примерно по длине слов.</summary>
    public static double[] Times(IReadOnlyList<LyricLine> lines, int index)
    {
        if (index < 0 || index >= lines.Count || lines[index].Time < 0) return [];
        var pieces = Pieces(lines[index].Text);
        if (pieces.Count > 0 && lines[index].Words is { } words && words.Length == pieces.Count) return words;
        return Estimate(pieces, lines[index].Time, index + 1 < lines.Count ? lines[index + 1].Time : null);
    }

    /// <summary>Сколько слов уже спето.</summary>
    public static int Sung(IReadOnlyList<double> times, double position) => times.TakeWhile(t => t <= position + Lyrics.Lead).Count();

    // Время слов из каталога

    public sealed record Timed(double Time, string Key);

    private static string Fold(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD)) if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>Поле lyricsfile из LRCLIB: YAML, где у строки есть список words из text и start_ms.
    /// Нужны только слова раздела lines; незнакомые строки пропускаются.</summary>
    public static List<Timed> Parse(string file)
    {
        var lines = new List<List<(string Text, double? Ms)>>();
        var inside = false;
        int? dash = null;
        foreach (var raw in file.Split('\n'))
        {
            var row = raw.TrimEnd('\r');
            var body = row.TrimStart(' ');
            var indent = row.Length - body.Length;
            if (body.Length == 0) continue;
            if (indent == 0 && body[0] != '-')
            {
                inside = body.StartsWith("lines:", StringComparison.Ordinal);
                continue;
            }
            if (!inside) continue;
            if (body.StartsWith("- ", StringComparison.Ordinal))
            {
                dash ??= indent;
                if (indent == dash) lines.Add([]);
                else if (lines.Count > 0) lines[^1].Add(("", null));
                body = body[2..];
                indent += 2;
            }
            // Поля самой строки (её текст и начало) не нужны: только то, что глубже, в словах.
            if (dash is not { } d || indent <= d + 2 || lines.Count == 0 || lines[^1].Count == 0) continue;
            var word = lines[^1][^1];
            if (body.StartsWith("text: ", StringComparison.Ordinal)) lines[^1][^1] = (Scalar(body[6..]), word.Ms);
            else if (body.StartsWith("start_ms: ", StringComparison.Ordinal)) lines[^1][^1] = (word.Text, Num.Parse(body[10..]));
        }
        return lines.SelectMany(InWords).ToList();
    }

    /// <summary>Куски строки каталога в слова: кусок бывает слогом или несколькими иероглифами.</summary>
    private static IEnumerable<Timed> InWords(List<(string Text, double? Ms)> line)
    {
        var text = new StringBuilder();
        var at = new List<double>();
        for (var i = 0; i < line.Count; i++)
        {
            if (line[i].Ms is not { } ms) continue;
            var next = i + 1 < line.Count ? line[i + 1].Ms ?? ms : ms + 300;
            var part = line[i].Text;
            for (var c = 0; c < part.Length; c++) at.Add((ms + (next - ms) * c / part.Length) / 1000);
            text.Append(part);
        }
        foreach (var piece in Pieces(text.ToString()))
            if (Fold(piece.Text) is { Length: > 0 } key) yield return new Timed(at[piece.Start], key);
    }

    private static string Scalar(string value)
    {
        if (value.Length > 1 && value[0] == '\'' && value[^1] == '\'') return value[1..^1].Replace("''", "'");
        if (value.Length > 0 && value[0] == '"')
        {
            try { return JsonSerializer.Deserialize<string>(value) ?? ""; }
            catch (JsonException) { return ""; }
        }
        return value;
    }

    /// <summary>Насколько слово каталога может отстоять от своей строки, секунды.</summary>
    private const double Reach = 1.5;

    private sealed record Slot(int Line, int Piece, string Key, double From, double To);

    /// <summary>Строки со временем слов и доля слов, которые нашлись в записи каталога.</summary>
    public sealed record Attached(List<LyricLine> Lines, double Matched);

    /// <summary>Время слов из записи каталога для уже выбранных строк. Запись бывает другой версией песни, с другой
    /// разбивкой на строки и со сдвигом: слова сопоставляются по порядку, общий сдвиг вычитается.
    /// null — запись не подходит.</summary>
    public static Attached? Attach(string file, IReadOnlyList<LyricLine> lines)
    {
        var split = lines.Select(l => Pieces(l.Text)).ToList();
        var slots = new List<Slot>();
        for (var i = 0; i < lines.Count; i++)
        {
            var start = lines[i].Time;
            if (start < 0) return null;
            var end = i + 1 < lines.Count ? lines[i + 1].Time : start + 10;
            for (var p = 0; p < split[i].Count; p++)
                if (Fold(split[i][p].Text) is { Length: > 0 } key) slots.Add(new Slot(i, p, key, start - Reach, end + Reach));
        }
        var words = Parse(file);
        int rows = slots.Count, columns = words.Count;
        if (rows == 0 || columns == 0 || rows >= 4000 || columns >= 4000) return null;
        bool Fits(int r, int c) => words[c].Time >= slots[r].From && words[c].Time <= slots[r].To && words[c].Key == slots[r].Key;
        // Наибольшая общая последовательность слов.
        var best = new ushort[rows + 1, columns + 1];
        for (var r = rows - 1; r >= 0; r--)
            for (var c = columns - 1; c >= 0; c--)
                best[r, c] = Fits(r, c) ? (ushort)(best[r + 1, c + 1] + 1) : Math.Max(best[r + 1, c], best[r, c + 1]);
        var found = split.Select(p => new double?[p.Count]).ToList();
        var shifts = new List<double>();
        var matches = 0;
        for (int r = 0, c = 0; r < rows && c < columns;)
        {
            if (Fits(r, c))
            {
                var slot = slots[r];
                found[slot.Line][slot.Piece] = words[c].Time;
                if (slot.Piece == 0) shifts.Add(words[c].Time - lines[slot.Line].Time);
                matches++;
                r++;
                c++;
            }
            else if (best[r + 1, c] >= best[r, c + 1]) r++;
            else c++;
        }
        var matched = (double)matches / rows;
        if (matched < 0.6 || shifts.Count == 0) return null;
        var shift = Median(shifts);
        // Начала строк расходятся по-разному: разметка сделана для другой записи.
        if (Median(shifts.Select(s => Math.Abs(s - shift))) > 0.35) return null;
        var result = lines.ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            if (split[i].Count == 0 || found[i].Count(t => t != null) * 2 < split[i].Count) continue;
            var known = found[i].Select(t => t - shift).ToList();
            result[i] = lines[i] with { Words = Fill(known, split[i], lines[i].Time, i + 1 < lines.Count ? lines[i + 1].Time : null) };
        }
        return new Attached(result, matched);
    }

    /// <summary>Лучшая из записей каталога: где совпало больше слов. Одну и ту же разметку туда добавляют по нескольку раз.</summary>
    public static List<LyricLine>? AttachBest(IEnumerable<string> files, IReadOnlyList<LyricLine> lines) =>
        files.Distinct().Select(f => Attach(f, lines)).OfType<Attached>().MaxBy(r => r.Matched)?.Lines;

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    /// <summary>Слова, которых в записи не нашлось, встают между найденными соседями. Последнее успевает загореться до
    /// смены строки.</summary>
    private static double[] Fill(List<double?> known, List<Piece> pieces, double start, double? end)
    {
        var times = new double[known.Count];
        for (var i = 0; i < known.Count; i++)
        {
            if (known[i] is { } time)
            {
                times[i] = time;
                continue;
            }
            var before = i == 0 ? start : times[i - 1];
            var passed = i == 0 ? 0 : Weight(pieces[i - 1]);
            var next = known.FindIndex(i, t => t != null);
            if (next < 0)
            {
                times[i] = before + passed * PerLetter;
                continue;
            }
            var left = passed + pieces.Skip(i).Take(next - i).Sum(Weight);
            times[i] = before + Math.Max(0, known[next]!.Value - before) * passed / left;
        }
        var latest = end is { } e ? Math.Max(start, e - 0.15) : double.PositiveInfinity;
        var floor = double.NegativeInfinity;
        for (var i = 0; i < times.Length; i++) times[i] = floor = Math.Max(floor, Math.Min(latest, times[i]));
        return times;
    }

    // Место на экране

    public sealed record Place(string Text, double X, int Row, double Width);

    public sealed record Placed(List<Place> Places, int Rows, double Size);

    /// <summary>Раскладка строки по ширине жирных слов: слово становится жирным на своём месте, и строка не прыгает.
    /// Берётся самый крупный размер, при котором строка занимает не больше двух рядов (не мельче 0,6 от обычного).</summary>
    public static Placed Layout(string text, double width, Func<string, double, double> measure, double size = 46)
    {
        var pieces = Pieces(text);
        var rightToLeft = IsRightToLeft(text);
        var least = size * 0.6;
        for (var current = size; ; current = Math.Max(least, current - 2))
        {
            var result = Wrap(pieces, width, current, rightToLeft, measure);
            if (current <= least || (result.Rows <= 2 && result.Places.All(p => p.Width <= width))) return result;
        }
    }

    private static Placed Wrap(List<Piece> pieces, double width, double size, bool rightToLeft, Func<string, double, double> measure)
    {
        var space = measure(" ", size);
        var places = new List<Place>();
        var row = 0;
        var x = 0.0;
        foreach (var piece in pieces)
        {
            var wide = measure(piece.Text, size);
            var left = x == 0 ? 0 : x + (piece.Glued ? 0 : space);
            if (x > 0 && left + wide > width)
            {
                row++;
                left = 0;
            }
            places.Add(new Place(piece.Text, left, row, wide));
            x = left + wide;
        }
        // Арабский и иврит читаются справа налево: порядок слов в ряду зеркальный.
        if (rightToLeft)
        {
            var totals = places.GroupBy(p => p.Row).ToDictionary(g => g.Key, g => g.Max(p => p.X + p.Width));
            places = places.Select(p => p with { X = totals[p.Row] - p.X - p.Width }).ToList();
        }
        return new Placed(places, row + 1, size);
    }

    public static bool IsRightToLeft(string text) => text.Any(c => c is >= '\u0590' and <= '\u08FF');

    /// <summary>Плеер уточняет позицию раз в секунду и иногда возвращает её на долю секунды: без этого слово успевало бы
    /// погаснуть и загореться снова. Возврат на 0,2 с и больше — это перемотка или сдвиг текста, он виден сразу.</summary>
    public sealed class Clock
    {
        private string _key = "";
        private double _last;

        public double Steady(double position, string key)
        {
            if (key == _key && position < _last && _last - position < 0.2) return _last;
            _key = key;
            _last = position;
            return position;
        }
    }
}
