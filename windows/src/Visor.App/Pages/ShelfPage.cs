using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Полка»: файлы и снимки экрана лежат здесь копиями, пока не понадобятся. Перетащите сюда, заберите перетаскиванием.</summary>
internal sealed class ShelfPage : Page
{
    private static readonly HashSet<string> Images = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"];
    private readonly Dictionary<Guid, ImageSource?> _thumbs = new();
    private Point _dragStart;

    public override bool Run(IslandCommand command)
    {
        switch (command)
        {
            case IslandCommand.ShelfRemove:
                S.Shelf.RemoveSelected();
                return true;
            case IslandCommand.ShelfSelectAll:
                S.Shelf.SelectAll();
                return true;
            case IslandCommand.ShelfOpen:
                if (S.Shelf.Items.FirstOrDefault(i => S.Shelf.Selection.Contains(i.Id)) is { } item) U.Open(S.Shelf.PathOf(item));
                return true;
            default:
                return false;
        }
    }

    public override void Refresh()
    {
        var shelf = S.Shelf;
        var n = shelf.Items.Count;
        var head = U.Row(U.T("Полка", 15, weight: FontWeights.SemiBold),
            U.Muted($"{n} {Text.Plural(n, "файл", "файла", "файлов")} · {L.T(S.Prefs.WatchScreenshots ? "снимки экрана попадают сюда сами и не удаляются" : "файлы не удаляются сами")}", 11),
            U.Btn("Добавить файлы", AddFiles, tip: "Выбрать файлы в окне Windows. Их можно и просто перетащить на остров."));
        UIElement? bar = null;
        if (shelf.Selection.Count > 0)
            bar = new Border
            {
                Height = 38, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(12), Background = U.Res("Selected"),
                BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
                Child = U.Row(U.T(L.T($"Выбрано {shelf.Selection.Count}. Перетащите любую выбранную карточку"), 12),
                    U.Btn("Удалить выбранные", shelf.RemoveSelected, "Danger", "Убрать выбранные файлы с полки. Оригиналы остаются на месте.", "Delete"),
                    U.Btn("Снять", () => { shelf.Selection.Clear(); Refresh(); }, tip: "Снять выделение.")),
            };
        else if (n > 0)
            bar = U.Muted("Клик выбирает карточку, двойной клик открывает, Shift+клик добавляет к выбору. Крестик на карточке удаляет её.", 11.5, wrap: true);
        UIElement body;
        if (n == 0)
        {
            var empty = U.V(6, U.T("Полка пуста", 13, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                U.Muted(S.Prefs.WatchScreenshots ? "Перетащите файл на остров или сделайте снимок экрана: он появится здесь." : "Перетащите файл на остров: он появится здесь.", 12).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            empty.VerticalAlignment = VerticalAlignment.Center;
            body = new Border { CornerRadius = new CornerRadius(16), Background = U.Res("Card"), Child = empty };
        }
        else
        {
            var wrap = new WrapPanel();
            foreach (var item in shelf.Items) wrap.Children.Add(Tile(item));
            body = U.Scroll(wrap);
        }
        Host.Content = U.TopFill(U.V(8, head, bar), body, 8);
    }

    private static void AddFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Положить на полку" };
        if (dialog.ShowDialog() == true) S.Shelf.Add(dialog.FileNames);
    }

    private UIElement Tile(ShelfItem item)
    {
        var shelf = S.Shelf;
        var path = shelf.PathOf(item);
        var selected = shelf.Selection.Contains(item.Id);
        UIElement preview;
        if (Thumb(item, path) is { } image)
            preview = new Image { Source = image, Stretch = Stretch.UniformToFill };
        else
        {
            var ext = Path.GetExtension(item.Name).TrimStart('.').ToUpperInvariant();
            preview = U.V(2, U.Icon("", 26, U.Res("Muted")).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                U.Muted(ext.Length > 0 ? ext : "ФАЙЛ", 10).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            ((FrameworkElement)preview).VerticalAlignment = VerticalAlignment.Center;
        }
        var frame = new Border
        {
            Child = preview, Height = 64, CornerRadius = new CornerRadius(9), ClipToBounds = true, Background = U.Hex("#29FFFFFF"),
        };
        var name = U.T(item.Name, 11, U.Res("Muted"));
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(0, 5, 0, 0);
        var remove = new Button
        {
            Width = 20, Height = 20, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 4, 0), Background = U.Hex("#BF000000"), Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"Button\"><Grid><Ellipse Fill=\"{TemplateBinding Background}\"/><ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/></Grid></ControlTemplate>"),
            Content = U.Icon("\uE711", 8, Brushes.White),
        };
        remove.Hint("Убрать с полки", "Файл удаляется с полки, оригинал остаётся на месте.");
        remove.Click += (_, e) =>
        {
            e.Handled = true;
            shelf.Remove([item.Id]);
        };
        var grid = new Grid();
        grid.Children.Add(U.V(0, frame, name));
        grid.Children.Add(remove);
        var tile = new Border
        {
            Child = grid, Width = 120, Height = 100, Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(12),
            Background = U.Res("Card"), BorderBrush = selected ? Brushes.White : U.Res("CardBorder"), BorderThickness = new Thickness(selected ? 2 : 1),
            Cursor = Cursors.Hand,
        };
        tile.Hint(item.Name, "Щелчок выбирает, двойной открывает, перетаскивание отдаёт файл другой программе.", "Enter", "Delete");
        tile.MouseLeftButtonDown += (_, e) =>
        {
            _dragStart = e.GetPosition(null);
            if (e.ClickCount == 2) U.Open(path);
        };
        tile.MouseLeftButtonUp += (_, _) => shelf.Select(item.Id, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        tile.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var delta = e.GetPosition(null) - _dragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            // Файлы уходят перетаскиванием в любую программу: в проводник, письмо, мессенджер.
            var files = shelf.DragPaths(item.Id).ToArray();
            DragDrop.DoDragDrop(tile, new DataObject(DataFormats.FileDrop, files), DragDropEffects.Copy);
        };
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Открыть" }.Also(m => m.Click += (_, _) => U.Open(path)));
        menu.Items.Add(new MenuItem { Header = "Показать в проводнике" }.Also(m => m.Click += (_, _) =>
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"")));
        menu.Items.Add(new MenuItem { Header = "Убрать с полки" }.Also(m => m.Click += (_, _) => shelf.Remove([item.Id])));
        tile.ContextMenu = menu;
        return tile;
    }

    private ImageSource? Thumb(ShelfItem item, string path)
    {
        if (_thumbs.TryGetValue(item.Id, out var cached)) return cached;
        ImageSource? image = null;
        if (Images.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 240;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
            catch (Exception) { }
        }
        return _thumbs[item.Id] = image;
    }
}
