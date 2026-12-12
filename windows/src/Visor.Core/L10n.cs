using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Visor.Core;

/// <summary>Язык интерфейса, выбранный в настройках. «Как в системе» берёт язык Windows.</summary>
public enum AppLanguage { System, English, Russian }

/// <summary>Перевод интерфейса, как Localizable.xcstrings на Mac. Исходные строки в коде русские; английские берутся
/// из словаря Strings.en.json (он собирается скриптом windows/scripts/l10n.py из каталога Mac-версии и своих строк Windows).
/// Язык выбирается один раз при запуске: смена в настройках действует после перезапуска, как на Mac.</summary>
public static class L
{
    private static readonly CultureInfo RuCulture = new("ru-RU");
    private static readonly CultureInfo EnCulture = new("en-US");

    /// <summary>Язык этого запуска. По умолчанию русский: так работают тесты с русскими ожиданиями.</summary>
    public static bool Russian { get; private set; } = true;

    /// <summary>Даты, дни недели и месяцы на языке интерфейса.</summary>
    public static CultureInfo Culture => Russian ? RuCulture : EnCulture;

    public const string Key = "language";
    public const string MigratedKey = "language.migrated";

    /// <summary>Ключи самого переноса: по ним не судят, пользовались ли Visor раньше.</summary>
    public static readonly HashSet<string> OwnKeys = [Key, MigratedKey];

    /// <summary>Языки Windows, при которых «как в системе» значит русский.</summary>
    private static readonly HashSet<string> RussianSystem = ["ru", "be", "kk", "ky"];

    public static void Use(bool russian)
    {
        Russian = russian;
        lock (Cache) Cache.Clear();
    }

    /// <summary>Какой язык записать при первом запуске версии с английским интерфейсом. Кто уже пользовался Visor, остаётся
    /// на русском (раньше другого не было). Новая установка следует языку Windows. null: ничего не записывать.</summary>
    public static AppLanguage? MigrationChoice(IEnumerable<string> savedKeys, bool migrated)
    {
        if (migrated) return null;
        var keys = savedKeys.ToList();
        if (keys.Contains(Key)) return null;
        return keys.Any(k => !OwnKeys.Contains(k)) ? AppLanguage.Russian : null;
    }

    /// <summary>Вызывается в самом начале запуска, до первой переведённой строки.</summary>
    public static void Configure(Defaults defaults, string systemLanguage)
    {
        var migrated = defaults.Bool(MigratedKey) ?? false;
        if (MigrationChoice(defaults.Keys, migrated) is { } choice) Save(defaults, choice);
        if (!migrated) defaults.Set(MigratedKey, true);
        AtLaunch = Saved(defaults);
        Use(Resolve(AtLaunch, systemLanguage));
    }

    public static bool Resolve(AppLanguage language, string systemLanguage) => language switch
    {
        AppLanguage.Russian => true,
        AppLanguage.English => false,
        _ => RussianSystem.Contains(systemLanguage.ToLowerInvariant()),
    };

    /// <summary>Язык, с которым Visor запущен: с ним сравниваем выбор, чтобы предложить перезапуск.</summary>
    public static AppLanguage AtLaunch { get; private set; } = AppLanguage.System;

    public static AppLanguage Saved(Defaults defaults) => defaults.String(Key) switch
    {
        "ru" => AppLanguage.Russian,
        "en" => AppLanguage.English,
        _ => AppLanguage.System,
    };

    public static void Save(Defaults defaults, AppLanguage language)
    {
        switch (language)
        {
            case AppLanguage.Russian: defaults.Set(Key, "ru"); break;
            case AppLanguage.English: defaults.Set(Key, "en"); break;
            default: defaults.Remove(Key); break;
        }
    }

    public static readonly AppLanguage[] Languages = [AppLanguage.System, AppLanguage.English, AppLanguage.Russian];

    public static string Title(this AppLanguage language) => language switch
    {
        AppLanguage.English => "English",
        AppLanguage.Russian => "Русский",
        _ => T("Как в системе"),
    };

    // Словарь

    private static Dictionary<string, string>? _exact;
    private static List<(Regex Pattern, string English, int Count)>? _patterns;
    private static readonly Dictionary<string, string> Cache = new();

    /// <summary>Тесты подставляют свой словарь; null возвращает встроенный.</summary>
    public static void UseDictionary(Dictionary<string, string>? entries)
    {
        lock (Cache)
        {
            Cache.Clear();
            if (entries == null)
            {
                _exact = null;
                _patterns = null;
                return;
            }
            Build(entries);
        }
    }

    private static void EnsureLoaded()
    {
        if (_exact != null) return;
        var entries = new Dictionary<string, string>();
        try
        {
            using var stream = typeof(L).Assembly.GetManifestResourceStream("Visor.Core.Strings.en.json");
            if (stream != null) entries = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? entries;
        }
        catch (JsonException) { }
        Build(entries);
    }

    private static void Build(Dictionary<string, string> entries)
    {
        var exact = new Dictionary<string, string>(entries.Count);
        var patterns = new List<(Regex, string, int)>();
        foreach (var (ru, en) in entries)
        {
            exact[ru] = en;
            var count = Placeholders(ru);
            if (count == 0 || ru.StartsWith("plural:", StringComparison.Ordinal)) continue;
            // Шаблон из одних вставок и знаков ничего не говорит: такие не сопоставляются.
            if (!Regex.IsMatch(Regex.Replace(ru, @"\{\d+\}", ""), @"\p{L}")) continue;
            patterns.Add((new Regex("^" + PatternBody(ru) + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), en, count));
        }
        // Длинные шаблоны первыми: в них больше постоянного текста, они точнее.
        patterns.Sort((a, b) => b.Item1.ToString().Length.CompareTo(a.Item1.ToString().Length));
        _exact = exact;
        _patterns = patterns;
    }

    private static int Placeholders(string text) =>
        Regex.Matches(text, @"\{(\d+)\}").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();

    private static string PatternBody(string template)
    {
        var body = new StringBuilder();
        var last = 0;
        var holes = Regex.Matches(template, @"\{(\d+)\}");
        var used = new HashSet<string>();
        for (var i = 0; i < holes.Count; i++)
        {
            var m = holes[i];
            body.Append(Regex.Escape(template[last..m.Index]));
            var lastHole = i == holes.Count - 1 && m.Index + m.Length == template.Length;
            var name = "p" + m.Groups[1].Value;
            // Одна и та же вставка дважды: второй раз — ссылка на первую.
            body.Append(used.Add(name) ? $"(?<{name}>{(lastHole ? ".+" : ".+?")})" : $"\\k<{name}>");
            last = m.Index + m.Length;
        }
        body.Append(Regex.Escape(template[last..]));
        return body.ToString();
    }

    public static bool HasCyrillic(string text)
    {
        foreach (var c in text)
            if (c is >= 'А' and <= 'я' or 'Ё' or 'ё') return true;
        return false;
    }

    /// <summary>Перевод строки целиком: точное совпадение, а если его нет — шаблон со вставками («Вышла версия {0}. Обновить?»).
    /// Вставки переводятся тоже. Для строк интерфейса, собранных в коде; чужой текст (песни, заметки) сюда не передают.</summary>
    public static string T(string text)
    {
        if (Russian || string.IsNullOrEmpty(text) || !HasCyrillic(text)) return text;
        lock (Cache)
        {
            if (Cache.TryGetValue(text, out var hit)) return hit;
            EnsureLoaded();
            var result = Translate(text);
            if (Cache.Count > 4000) Cache.Clear();
            return Cache[text] = result;
        }
    }

    /// <summary>Только точное совпадение. Этим пользуются общие элементы (подпись, кнопка): через них идёт и чужой текст,
    /// и шаблоны к нему не применяются.</summary>
    public static string Exact(string text)
    {
        if (Russian || string.IsNullOrEmpty(text) || !HasCyrillic(text)) return text;
        lock (Cache)
        {
            EnsureLoaded();
            return _exact!.TryGetValue(text, out var en) ? en : text;
        }
    }

    private static string Translate(string text)
    {
        if (_exact!.TryGetValue(text, out var en)) return en;
        foreach (var (pattern, english, count) in _patterns!)
        {
            var m = pattern.Match(text);
            if (!m.Success) continue;
            var values = new string[count];
            var raw = new string[count];
            for (var i = 0; i < count; i++)
            {
                var g = m.Groups["p" + i];
                raw[i] = g.Success ? g.Value : "";
                values[i] = g.Success ? Translate(g.Value) : "";
            }
            // Две вставки подряд («{0}{1}»): граница между ними неоднозначна. Подбираем место, где обе части переводятся.
            foreach (Match pair in Regex.Matches(pattern.ToString(), @"\(\?<p(\d+)>[^)]*\)\(\?<p(\d+)>"))
            {
                int a = int.Parse(pair.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(pair.Groups[2].Value, CultureInfo.InvariantCulture);
                if (!HasCyrillic(values[a]) && !HasCyrillic(values[b])) continue;
                var whole = raw[a] + raw[b];
                for (var k = 1; k < whole.Length; k++)
                {
                    var left = Translate(whole[..k]);
                    if (HasCyrillic(left)) continue;
                    var right = Translate(whole[k..]);
                    if (HasCyrillic(right)) continue;
                    values[a] = left;
                    values[b] = right;
                    break;
                }
            }
            return Fill(english, values);
        }
        // Несколько предложений или частей, собранных из готовых строк: переводится каждая.
        foreach (var separator in new[] { "\n", " · ", ". ", ": ", ", " })
        {
            if (!text.Contains(separator)) continue;
            var parts = text.Split(separator);
            var translated = parts.Select(p => p.Length == 0 ? p : TranslatePart(p, separator)).ToArray();
            if (!translated.SequenceEqual(parts)) return string.Join(separator, translated);
        }
        return text;
    }

    private static string TranslatePart(string part, string separator)
    {
        if (_exact!.TryGetValue(part, out var en)) return en;
        if (separator == ". " && _exact.TryGetValue(part + ".", out var dotted)) return dotted.TrimEnd('.');
        return HasCyrillic(part) ? Translate(part) : part;
    }

    /// <summary>Подставляет {0}, {1}… без string.Format: фигурные скобки в тексте не ломают перевод.</summary>
    public static string Fill(string template, params string[] values) =>
        Regex.Replace(template, @"\{(\d+)\}", m =>
        {
            var i = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            return i < values.Length ? values[i] : m.Value;
        });

    /// <summary>Перевод шаблона и подстановка значений: L.F("Вышла версия {0}", v).</summary>
    public static string F(string template, params object?[] values) =>
        Fill(T(template), values.Select(v => Convert.ToString(v, Culture) ?? "").ToArray());

    /// <summary>Английская форма к русским трём («дело», «дела», «дел» → «task», «tasks»). null — в словаре нет.</summary>
    public static (string One, string Other)? EnglishPlural(string one, string few, string many)
    {
        lock (Cache)
        {
            EnsureLoaded();
            return _exact!.TryGetValue($"plural:{one}|{few}|{many}", out var en) && en.Split('|') is [var o, var other] ? (o, other) : null;
        }
    }

    /// <summary>Сколько строк в словаре (для самопроверки).</summary>
    public static int Count
    {
        get
        {
            lock (Cache)
            {
                EnsureLoaded();
                return _exact!.Count;
            }
        }
    }
}
