namespace Visor.Core;

public sealed class ShelfItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>Путь внутри хранилища: «&lt;id&gt;/&lt;имя файла&gt;».</summary>
    public string RelativePath { get; set; } = "";
    public DateTimeOffset Added { get; set; }
    public bool IsScreenshot { get; set; }
}

/// <summary>Полка: файлы, которые лежат на острове, пока они не понадобятся. Хранятся копиями в %APPDATA%\Visor\Shelf,
/// оригиналы не трогаются. Сами не удаляются никогда: только по крестику.</summary>
public sealed class ShelfStore
{
    private readonly string _root;

    public ShelfStore(string root)
    {
        _root = root;
        var saved = Files.ReadJson<List<ShelfItem>>(IndexPath) ?? [];
        // Записи без файла (его могли удалить руками) пропускаются.
        Items = saved.Where(i => File.Exists(PathOf(i))).ToList();
    }

    private string IndexPath => Path.Combine(_root, "index.json");

    /// <summary>Новые сверху.</summary>
    public List<ShelfItem> Items { get; private set; }
    public HashSet<Guid> Selection { get; } = [];
    public event Action? Changed;

    public string PathOf(ShelfItem item) => Path.Combine(_root, item.RelativePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Копирует файлы на полку. Снимок экрана переезжает (move). Возвращает, сколько добавилось.</summary>
    public int Add(IEnumerable<string> paths, bool screenshot = false)
    {
        var added = 0;
        foreach (var source in paths)
        {
            if (!File.Exists(source)) continue;
            var id = Guid.NewGuid();
            var folder = Path.Combine(_root, id.ToString());
            var name = Path.GetFileName(source);
            try
            {
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, name);
                if (screenshot)
                {
                    try { File.Move(source, target); } catch (IOException) { File.Copy(source, target); }
                }
                else File.Copy(source, target);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { Directory.Delete(folder, true); } catch (IOException) { }
                continue;
            }
            Items.Insert(0, new ShelfItem { Id = id, Name = name, RelativePath = id + "/" + name, Added = DateTimeOffset.UtcNow, IsScreenshot = screenshot });
            added++;
        }
        if (added > 0) Save();
        return added;
    }

    public void SelectAll()
    {
        Selection.Clear();
        foreach (var i in Items) Selection.Add(i.Id);
        Changed?.Invoke();
    }

    /// <summary>Клик выбирает одну карточку, Shift+клик добавляет к выбору или убирает из него.</summary>
    public void Select(Guid id, bool extend)
    {
        if (extend)
        {
            if (!Selection.Remove(id)) Selection.Add(id);
        }
        else if (Selection.Count == 1 && Selection.Contains(id)) Selection.Clear();
        else
        {
            Selection.Clear();
            Selection.Add(id);
        }
        Changed?.Invoke();
    }

    /// <summary>Файлы для перетаскивания. Если тащат невыбранную карточку, она становится единственным выбором.</summary>
    public List<string> DragPaths(Guid id)
    {
        if (!Selection.Contains(id))
        {
            Selection.Clear();
            Selection.Add(id);
        }
        return Items.Where(i => Selection.Contains(i.Id)).Select(PathOf).ToList();
    }

    public void Remove(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        if (set.Count == 0) return;
        foreach (var item in Items.Where(i => set.Contains(i.Id)))
        {
            try { Directory.Delete(Path.GetDirectoryName(PathOf(item))!, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Items.RemoveAll(i => set.Contains(i.Id));
        Selection.ExceptWith(set);
        Save();
    }

    public void RemoveSelected() => Remove(Selection.ToList());

    private void Save()
    {
        Files.WriteJson(IndexPath, Items);
        Changed?.Invoke();
    }

    /// <summary>Имя, как у снимка Windows («Снимок экрана 2026-12-11 …», «Screenshot …»).</summary>
    public static bool IsScreenshotName(string fileName) =>
        new[] { "Screenshot", "Screen Shot", "Снимок экрана", "Запись экрана", "Screen Recording" }.Any(p => fileName.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    public static readonly HashSet<string> ScreenshotExtensions = [".png", ".jpg", ".jpeg", ".gif", ".mp4", ".heic"];
}
