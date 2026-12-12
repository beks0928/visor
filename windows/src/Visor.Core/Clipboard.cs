using System.Globalization;

namespace Visor.Core;

public enum ClipKind { Text, Link, Color }

public sealed class ClipItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = "";
    public ClipKind Kind { get; set; }
    public bool Pinned { get; set; }
    public DateTimeOffset Date { get; set; }
}

public sealed class Snippet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>Закреплённые сниппеты стоят в списке первыми.</summary>
    public bool Pinned { get; set; }
}

public enum ColorFormat { Hex, Rgb, Wpf }

/// <summary>Цвет в виде, в котором его копируют: #5B8CFF, rgb(91, 140, 255) или Color.FromRgb(…).</summary>
public static class ClipColor
{
    public static string Title(this ColorFormat f) => f switch { ColorFormat.Hex => "HEX", ColorFormat.Rgb => "RGB", _ => "WPF" };

    public static (int R, int G, int B)? Parse(string text)
    {
        var value = text.Trim();
        if (value.StartsWith('#') && value.Length == 7 && int.TryParse(value[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n))
            return (n >> 16 & 255, n >> 8 & 255, n & 255);
        if (value.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && value.EndsWith(')'))
        {
            var parts = value[4..^1].Split(',').Select(p => int.TryParse(p.Trim(), out var v) ? v : -1).ToList();
            if (parts.Count == 3 && parts.All(p => p is >= 0 and <= 255)) return (parts[0], parts[1], parts[2]);
        }
        return null;
    }

    public static string Format((int R, int G, int B) c, ColorFormat format) => format switch
    {
        ColorFormat.Hex => $"#{c.R:X2}{c.G:X2}{c.B:X2}",
        ColorFormat.Rgb => $"rgb({c.R}, {c.G}, {c.B})",
        _ => $"Color.FromRgb({c.R}, {c.G}, {c.B})",
    };
}

/// <summary>Системный буфер обмена. На Windows это Clipboard WPF, в тестах — строка в памяти.</summary>
public interface IClipboard
{
    /// <summary>Номер изменения буфера: растёт при каждом копировании.</summary>
    uint ChangeCount { get; }
    string? ReadText();
    /// <summary>Менеджер паролей пометил содержимое как секрет.</summary>
    bool IsSecret { get; }
    void WriteText(string text);
}

/// <summary>Буфер обмена: последние 40 копирований, закрепы, сниппеты. История держится только в памяти:
/// в буфере бывают пароли. На диск идут закреплённое и сниппеты.</summary>
public sealed class ClipboardStore
{
    public const int Limit = 40;
    private const int MaxLength = 20000;

    private readonly IClipboard _board;
    private readonly string? _dir;
    private readonly Defaults _d;
    private uint _lastChange;

    public ClipboardStore(IClipboard board, string? directory, Defaults defaults)
    {
        _board = board;
        _dir = directory;
        _d = defaults;
        _lastChange = board.ChangeCount;
        ColorFormat = Enum.TryParse<ColorFormat>(_d.String("clipboard.colorFormat"), true, out var f) ? f : ColorFormat.Hex;
        if (_dir != null)
        {
            Items = (Files.ReadJson<List<ClipItem>>(Path.Combine(_dir, "clipboard.json")) ?? []).Where(i => i.Pinned).ToList();
            ReloadSnippets();
        }
    }

    public List<ClipItem> Items { get; private set; } = [];
    public List<Snippet> Snippets { get; private set; } = [];
    public ColorFormat ColorFormat { get; private set; }
    public string? Flash { get; private set; }
    public event Action? Changed;

    /// <summary>Раз в 0,7 секунды сравнивается номер изменения буфера.</summary>
    public void Poll()
    {
        var change = _board.ChangeCount;
        if (change == _lastChange) return;
        _lastChange = change;
        if (_board.IsSecret) return;
        var text = _board.ReadText()?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength) return;
        Record(text);
    }

    public void Record(string text)
    {
        var kind = KindOf(text);
        var index = Items.FindIndex(i => i.Text == text);
        if (index >= 0)
        {
            var item = Items[index];
            Items.RemoveAt(index);
            item.Date = DateTimeOffset.UtcNow;
            Items.Insert(0, item);
        }
        else Items.Insert(0, new ClipItem { Text = text, Kind = kind, Date = DateTimeOffset.UtcNow });
        // Закреплённые не вытесняются: лимит считается только по остальным.
        var unpinned = 0;
        Items.RemoveAll(i => !i.Pinned && ++unpinned > Limit);
        SavePinned();
    }

    public static ClipKind KindOf(string text)
    {
        if (ClipColor.Parse(text) != null) return ClipKind.Color;
        if (!text.Contains(' ') && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0)
            return ClipKind.Link;
        return ClipKind.Text;
    }

    /// <summary>Кладёт запись обратно в буфер. Цвет копируется в выбранном формате.</summary>
    public void Copy(ClipItem item)
    {
        var text = item.Kind == ClipKind.Color && ClipColor.Parse(item.Text) is { } c ? ClipColor.Format(c, ColorFormat) : item.Text;
        Write(text);
        ShowFlash("Скопировано");
    }

    /// <summary>Кладёт обычный текст в буфер и в историю: так копируются результаты инструментов.</summary>
    public void CopyPlain(string text)
    {
        Write(text);
        Record(text);
    }

    private void Write(string text)
    {
        _board.WriteText(text);
        _lastChange = _board.ChangeCount; // свою запись заново не запоминаем
    }

    public void TogglePin(Guid id)
    {
        var item = Items.FirstOrDefault(i => i.Id == id);
        if (item == null) return;
        item.Pinned = !item.Pinned;
        SavePinned();
    }

    public void Remove(Guid id)
    {
        Items.RemoveAll(i => i.Id == id);
        SavePinned();
    }

    public void ClearUnpinned()
    {
        Items.RemoveAll(i => !i.Pinned);
        Changed?.Invoke();
    }

    public void SetColorFormat(ColorFormat format)
    {
        ColorFormat = format;
        _d.Set("clipboard.colorFormat", format.ToString());
        Changed?.Invoke();
    }

    public void AddPicked((int R, int G, int B) rgb)
    {
        var hex = ClipColor.Format(rgb, ColorFormat.Hex);
        Record(hex);
        if (Items.FirstOrDefault(i => i.Text == hex) is { } item) Copy(item);
    }

    private void ShowFlash(string text)
    {
        Flash = text;
        Changed?.Invoke();
        var shown = text;
        _ = Task.Delay(1400).ContinueWith(_ =>
        {
            if (Flash != shown) return;
            Flash = null;
            Changed?.Invoke();
        }, Ui.Scheduler());
    }

    // Сниппеты

    public bool AddSnippet(string title, string text)
    {
        var cleanTitle = title.Trim();
        var cleanText = text.Trim();
        if (cleanText.Length == 0 || Snippets.Any(s => s.Text == cleanText)) return false;
        Snippets.Add(new Snippet { Title = cleanTitle.Length == 0 ? cleanText[..Math.Min(20, cleanText.Length)] : cleanTitle, Text = cleanText });
        SaveSnippets();
        return true;
    }

    public void SaveAsSnippet(ClipItem item) => ShowFlash(AddSnippet("", item.Text) ? "Добавлено в сниппеты" : "Уже в сниппетах");

    public List<Snippet> OrderedSnippets => Snippets.Where(s => s.Pinned).Concat(Snippets.Where(s => !s.Pinned)).ToList();

    public void ToggleSnippetPin(Guid id)
    {
        if (Snippets.FirstOrDefault(s => s.Id == id) is not { } s) return;
        s.Pinned = !s.Pinned;
        SaveSnippets();
    }

    public void RemoveSnippet(Guid id)
    {
        Snippets.RemoveAll(s => s.Id == id);
        SaveSnippets();
    }

    public void Copy(Snippet snippet)
    {
        Write(snippet.Text);
        ShowFlash(L.T("Скопировано: ") + snippet.Title);
    }

    /// <summary>Сниппеты можно править руками в snippets.json: файл перечитывается при открытии вкладки.</summary>
    public void ReloadSnippets()
    {
        if (_dir != null) Snippets = Files.ReadJson<List<Snippet>>(Path.Combine(_dir, "snippets.json")) ?? Snippets;
    }

    private void SavePinned()
    {
        if (_dir != null) Files.WriteJson(Path.Combine(_dir, "clipboard.json"), Items.Where(i => i.Pinned).ToList());
        Changed?.Invoke();
    }

    private void SaveSnippets()
    {
        if (_dir != null) Files.WriteJson(Path.Combine(_dir, "snippets.json"), Snippets);
        Changed?.Invoke();
    }
}

/// <summary>Продолжения задач в потоке интерфейса, если он есть.</summary>
public static class Ui
{
    public static TaskScheduler Scheduler() =>
        SynchronizationContext.Current != null ? TaskScheduler.FromCurrentSynchronizationContext() : TaskScheduler.Default;
}
