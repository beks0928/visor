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

    public override bool Key(Key key)
    {
        if (key == System.Windows.Input.Key.Delete)
        {
            S.Shelf.RemoveSelected();
            return true;
        }
        if (key == System.Windows.Input.Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            S.Shelf.SelectAll();
            return true;
        }
        return false;
    }

    public override void Refresh()
    {
        var shelf = S.Shelf;
        var head = U.Row(U.H(8, U.Title("Полка"), U.Muted(shelf.Items.Count == 0 ? "" : $"{shelf.Items.Count} · выбрано {shelf.Selection.Count}", 11)),
            U.Btn("Добавить файлы", AddFiles),
            shelf.Items.Count > 0 ? U.Btn("Выбрать все", shelf.SelectAll, "Flat", "Ctrl+A") : null,
            shelf.Selection.Count > 0 ? U.Btn("Убрать", shelf.RemoveSelected, "Danger", "Delete. Файлы удаляются с полки, оригиналы не трогаются.") : null);
        UIElement body;
        if (shelf.Items.Count == 0)
            body = U.Empty("Полка пуста", "Перетащите файлы на остров: они лягут сюда копиями, оригиналы не тронутся. Забрать — перетащить карточку куда нужно, двойной клик открывает."
                + (S.Prefs.WatchScreenshots ? " Новые снимки экрана из «Изображения\\Screenshots» тоже попадают сюда." : ""));
        else
        {
            var wrap = new WrapPanel();
            foreach (var item in shelf.Items) wrap.Children.Add(Tile(item));
            body = U.Scroll(wrap);
        }
        Host.Content = U.TopFill(head, body, 10);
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
            preview = new Image { Source = image, Stretch = Stretch.UniformToFill, Width = 120, Height = 76 };
        else
        {
            var ext = Path.GetExtension(item.Name).TrimStart('.').ToUpperInvariant();
            preview = U.V(2, U.Icon("", 26, U.Res("Muted")).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                U.Muted(ext.Length > 0 ? ext : "ФАЙЛ", 10).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            ((FrameworkElement)preview).VerticalAlignment = VerticalAlignment.Center;
        }
        var frame = new Border
        {
            Child = preview, Width = 120, Height = 76, CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = U.Hex("#14FFFFFF"),
        };
        var name = U.T(item.Name, 11.5);
        name.Width = 120;
        name.Margin = new Thickness(0, 5, 0, 0);
        var tile = new Border
        {
            Child = U.V(0, frame, name, U.Muted(item.IsScreenshot ? "снимок экрана" : item.Added.ToLocalTime().ToString("d MMM, HH:mm"), 10)),
            Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(12),
            Background = selected ? U.Res("Selected") : U.Res("Card"),
            BorderBrush = selected ? Brushes.White : Brushes.Transparent, BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand, ToolTip = item.Name,
        };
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
