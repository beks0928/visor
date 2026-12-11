using System.Windows;
using System.Windows.Controls;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Буфер»: последние 40 копирований (в памяти), закрепы, сниппеты и пипетка цвета.</summary>
internal sealed class ClipboardPage : Page
{
    private readonly TextBox _snippetTitle = U.Field("Название");
    private readonly TextBox _snippetText = U.Field("Текст сниппета (Ctrl+Enter — сохранить)", multiline: true);
    private bool _adding;

    public override void Shown()
    {
        S.Clipboard.ReloadSnippets();
        Refresh();
    }

    public override void Refresh()
    {
        var store = S.Clipboard;
        var head = U.Row(U.H(8, U.Title("История"), store.Flash != null ? U.T(store.Flash, 11.5, U.Res("Done")) : null),
            U.Segments(Enum.GetValues<ColorFormat>(), store.ColorFormat, f => f.Title(), store.SetColorFormat),
            U.IconBtn("\uE790", () => ColorPicker.Pick(store.AddPicked), "Пипетка: цвет с любого места экрана"),
            U.IconBtn("", store.ClearUnpinned, "Очистить незакреплённое"));
        var list = new StackPanel();
        if (store.Items.Count == 0)
            list.Children.Add(U.Muted("Скопируйте что-нибудь: последние 40 копирований появятся здесь. На диск попадают только закреплённые.", 12, wrap: true).Margin(4, 6, 0, 0));
        foreach (var item in store.Items) list.Children.Add(ClipRow(item));
        var left = U.TopFill(head, U.Scroll(list), 8);
        Host.Content = U.Columns(left, Snippets(), 260, 14);
    }

    private static UIElement ClipRow(ClipItem item)
    {
        var store = S.Clipboard;
        UIElement lead = item.Kind switch
        {
            ClipKind.Color when ClipColor.Parse(item.Text) is { } c => new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Background = U.Hex($"#{c.R:X2}{c.G:X2}{c.B:X2}"),
                BorderBrush = U.Res("CardBorder"), BorderThickness = new Thickness(1),
            },
            ClipKind.Link => U.Icon("", 12, U.Res("Muted")),
            _ => U.Icon("", 12, U.Res("Muted")),
        };
        var text = U.T(Text.OneLine(item.Text, 200), 12.5);
        var row = U.ListRow(U.Row(U.H(10, lead, text),
            item.Kind == ClipKind.Link ? U.IconBtn("", () => U.Open(item.Text), "Открыть ссылку", size: 26) : null,
            U.IconBtn("", () => store.SaveAsSnippet(item), "В сниппеты", size: 26),
            U.IconBtn(item.Pinned ? "" : "", () => store.TogglePin(item.Id), item.Pinned ? "Открепить" : "Закрепить: останется после перезапуска", item.Pinned ? "Selected" : "Flat", 26),
            U.IconBtn("", () => store.Remove(item.Id), "Убрать", size: 26)), 36);
        row.Margin = new Thickness(0, 0, 0, 5);
        row.ToolTip = item.Text.Length > 300 ? item.Text[..300] + "…" : item.Text;
        return row.OnClick(() => store.Copy(item));
    }

    private UIElement Snippets()
    {
        var store = S.Clipboard;
        var head = U.Row(U.Title("Сниппеты"), U.IconBtn(_adding ? "" : "", () =>
        {
            _adding = !_adding;
            Refresh();
        }, _adding ? "Отмена" : "Новый сниппет", size: 26));
        var list = new StackPanel();
        if (_adding)
        {
            _snippetText.Height = 80;
            list.Children.Add(U.Card(U.V(6, U.Reuse(_snippetTitle), U.Reuse(_snippetText), U.Btn("Сохранить", SaveSnippet, "Primary")), 8));
            _snippetText.KeyDown -= OnSnippetKey;
            _snippetText.KeyDown += OnSnippetKey;
        }
        if (store.Snippets.Count == 0 && !_adding)
            list.Children.Add(U.Muted("Частые тексты: адрес, реквизиты, шаблоны ответов. Клик копирует. Файл snippets.json можно править руками.", 12, wrap: true).Margin(4, 4, 0, 0));
        foreach (var s in store.OrderedSnippets)
        {
            var row = U.ListRow(U.Row(U.V(1, U.T(s.Title, 12.5, weight: FontWeights.Medium), U.Muted(Text.OneLine(s.Text, 60), 11)),
                U.IconBtn(s.Pinned ? "" : "", () => store.ToggleSnippetPin(s.Id), s.Pinned ? "Открепить" : "Закрепить сверху", s.Pinned ? "Selected" : "Flat", 24),
                U.IconBtn("", () => store.RemoveSnippet(s.Id), "Удалить", size: 24)), 40);
            row.Margin = new Thickness(0, 6, 0, 0);
            list.Children.Add(row.OnClick(() => store.Copy(s)));
        }
        return U.TopFill(head, U.Scroll(list), 8);
    }

    private void OnSnippetKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            e.Handled = true;
            SaveSnippet();
        }
    }

    private void SaveSnippet()
    {
        if (!S.Clipboard.AddSnippet(_snippetTitle.Text, _snippetText.Text)) return;
        _snippetTitle.Text = "";
        _snippetText.Text = "";
        _adding = false;
        Refresh();
    }
}
