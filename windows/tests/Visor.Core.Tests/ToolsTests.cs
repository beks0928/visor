using Visor.Core;
using Xunit.Abstractions;

namespace Visor.Core.Tests;

/// <summary>Те же запросы, что в ToolsRegression.swift Mac-версии: «запрос => ответ», «—» — ответа быть не должно.</summary>
public sealed class ToolsTests(ITestOutputHelper output)
{
    private static string Clean(string text) => text.Replace(' ', ' ').Replace(' ', ' ').Replace('−', '-');

    public static IEnumerable<(string Section, string Query, string Expected)> Cases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ToolsRegression.txt");
        var section = "";
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith("# ")) { section = line[2..]; continue; }
            var arrow = line.LastIndexOf(" => ", StringComparison.Ordinal);
            if (arrow < 0) continue;
            yield return (section, line[..arrow].Trim(), Clean(line[(arrow + 4)..]));
        }
    }

    [Theory]
    [InlineData("units")]
    [InlineData("math")]
    [InlineData("money")]
    public void MatchesMacVersion(string section)
    {
        var failed = new List<string>();
        var total = 0;
        foreach (var (s, query, expected) in Cases())
        {
            if (s != section) continue;
            total++;
            var got = ToolsEngine.Evaluate(query, RateTable.BuiltIn, "KZT") is { } r ? Clean(r.Headline) : "—";
            var ok = got == expected || expected != "—" && (got.EndsWith("= " + expected, StringComparison.Ordinal) || got == "= " + expected);
            if (!ok) failed.Add($"«{query}»: ждали {expected}, получили {got}");
        }
        foreach (var f in failed) output.WriteLine(f);
        Assert.True(total > 100, "мало примеров: " + total);
        Assert.True(failed.Count == 0, $"{failed.Count} из {total} не совпали:\n" + string.Join("\n", failed.Take(40)));
    }

    [Fact]
    public void RussianNumberFormat()
    {
        Assert.Equal("1 234 567,89", Num.Ru(1234567.891, 2));
        Assert.Equal("0,5", Num.Ru(0.5, 4));
        Assert.Equal("-12", Num.Ru(-12, 2));
        Assert.Equal("0", Num.Ru(-0.0001, 2));
    }

    [Fact]
    public void RatesParse()
    {
        var json = "{\"result\":\"success\",\"time_last_update_unix\":1793404951,\"rates\":{" +
                   string.Join(",", Enumerable.Range(0, 25).Select(i => $"\"C{i:00}\":{i + 1}")) + ",\"USD\":1,\"KZT\":500}}";
        var table = RatesStore.Parse(json)!;
        Assert.Equal(500, table.PerUSD["KZT"]);
        Assert.Null(RatesStore.Parse("{\"result\":\"error\"}"));
    }

    [Fact]
    public void HistoryGridIsStable()
    {
        var now = new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);
        var days = RateHistory.GridDays(now);
        Assert.Equal(10, days.Count);
        Assert.All(days, d => Assert.True(d.Date < now && d.Date > now.AddDays(-31)));
        Assert.Equal(days, RateHistory.GridDays(now.AddHours(5)));
        Assert.Equal(8.95, RateHistory.Parse("{\"date\":\"2026-11-04\",\"try\":{\"kzt\":8.95}}", "TRY")!["kzt"]);
    }

    [Fact]
    public void TranslateParse()
    {
        var r = GoogleTranslate.Parse("[[[\"Привет \",\"Hello \",null],[\"мир\",\"world\",null]],null,\"en\"]")!;
        Assert.Equal("Привет мир", r.Text);
        Assert.Equal("en", r.Detected);
        Assert.Null(GoogleTranslate.Parse("[]"));
    }
}
