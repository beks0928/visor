using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Буфер», как ClipboardView.swift: закреплённое, недавние 40 копирований, сниппеты-капсулы и пипетка.</summary>
internal sealed class ClipboardPage : Page
{
    private readonly TextBox _snippetTitle = U.Field("Название, например «Адрес»");
    private readonly TextBox _snippetText = U.Field("Текст, который вставляется");
    private bool _adding;

    public override void Shown()
    {
        S.Clipboard.ReloadSnippets();
        Refresh();
    }

    public override void Refresh()
    {
        var store = S.Clipboard;
        var formats = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var f in Enum.GetValues<ColorFormat>())
        {
            var on = store.ColorFormat == f;
            var b = U.Btn(f.Title(), () => store.SetColorFormat(f), on ? "Selected" : "Flat");
            b.Height = 24;
            b.Padding = new Thickness(8, 0, 8, 0);
            b.FontSize = 11.5;
            b.FontWeight = FontWeights.Normal;
            b.Margin = new Thickness(0, 0, 2, 0);
            formats.Children.Add(b);
        }
        var picker = U.Btn("", () => ColorPicker.Pick(store.AddPicked)).Hint("Пипетка", "Щёлкните по любому месту экрана: цвет попадёт в историю и в буфер. Esc отменяет.");
        picker.Content = U.H(5, U.Icon("", 11), U.T("Пипетка", 12.5, weight: FontWeights.SemiBold));
        var head = U.Row(U.H(8, U.T("Буфер", 15, weight: FontWeights.SemiBold), store.Flash != null ? U.T(store.Flash, 12, U.Res("Done")) : null),
            U.Muted("Цвет копируется как", 11), formats, picker);

        var list = new StackPanel();
        var pinned = store.Items.Where(i => i.Pinned).ToList();
        var recent = store.Items.Where(i => !i.Pinned).ToList();
        if (pinned.Count > 0)
        {
            list.Children.Add(Label("Закреплено"));
            foreach (var item in pinned) list.Children.Add(ClipRow(item));
        }
        list.Children.Add(Label(L.T($"Недавние · последние {ClipboardStore.Limit}, закреплённые не вытесняются")));
        if (recent.Count == 0) list.Children.Add(U.Muted("Пока пусто: скопируйте что-нибудь, и оно появится здесь.", 12).Margin(0, 6, 0, 0));
        foreach (var item in recent) list.Children.Add(ClipRow(item));
        list.Children.Add(Label("Сниппеты"));
        list.Children.Add(Snippets());
        Host.Content = U.TopFill(head, U.Scroll(list), 8);
    }

    private static TextBlock Label(string text) => U.Title(text, 12).Margin(0, 12, 0, 0);

    private static UIElement ClipRow(ClipItem item)
    {
        var store = S.Clipboard;
        UIElement? lead = null;
        if (item.Kind == ClipKind.Color && ClipColor.Parse(item.Text) is { } c)
            lead = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Background = U.Hex($"#{c.R:X2}{c.G:X2}{c.B:X2}"), BorderBrush = U.Res("CardBorder"), BorderThickness = new Thickness(1) };
        else if (item.Kind == ClipKind.Link) lead = U.Icon("", 12, U.Res("Muted")).Width(24);
        var text = U.T(Text.OneLine(item.Text, 300), item.Kind == ClipKind.Text ? 12.5 : 12, mono: item.Kind != ClipKind.Text);
        var rgb = item.Kind == ClipKind.Color && ClipColor.Parse(item.Text) is { } color ? U.T(ClipColor.Format(color, ColorFormat.Rgb), 11, U.Res("Muted"), mono: true) : null;
        var row = U.ListRow(U.Row(U.H(10, lead, text, rgb),
            Small("", () => store.SaveAsSnippet(item), "В сниппеты"),
            Small(item.Pinned ? "" : "", () => store.TogglePin(item.Id), item.Pinned ? "Открепить" : "Закрепить: останется после перезапуска", item.Pinned),
            Small("", () => store.Remove(item.Id), "Убрать", size: 10)), 38);
        if (item.Pinned) row.Background = U.Res("Selected");
        row.Margin = new Thickness(0, 6, 0, 0);
        row.Padding = new Thickness(12, 0, 8, 0);
        row.Hint("Скопировать", Text.OneLine(item.Text, 160));
        return row.OnClick(() => store.Copy(item));
    }

    /// <summary>Маленькая кнопка-значок 24×24 без фона, как в строках Mac.</summary>
    private static Button Small(string glyph, Action click, string tip, bool on = false, double size = 12)
    {
        var b = U.IconBtn(glyph, click, tip, "Flat", 24);
        b.FontSize = size;
        if (on) b.Foreground = Brushes.White;
        return b;
    }

    private UIElement Snippets()
    {
        var store = S.Clipboard;
        var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var s in store.OrderedSnippets)
        {
            var chip = new Border
            {
                Height = 28, MinWidth = 110, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(14),
                Background = U.Res("Card"), BorderBrush = s.Pinned ? U.Hex("#73FFFFFF") : U.Res("CardBorder"), BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = U.Row(U.H(4, Small(s.Pinned ? "" : "", () => store.ToggleSnippetPin(s.Id), s.Pinned ? "Открепить" : "Закрепить", s.Pinned, 10).Also(b => b.Width = 20),
                    U.T(s.Title, 12)), Small("", () => store.RemoveSnippet(s.Id), "Удалить", size: 8).Also(b => b.Width = 20)),
            };
            var snippet = s;
            chip.Hint(s.Title, Text.OneLine(s.Text, 160));
            wrap.Children.Add(chip.OnClick(() => store.Copy(snippet)));
        }
        var add = new Border
        {
            Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6), Cursor = System.Windows.Input.Cursors.Hand,
            Child = new Grid
            {
                Children =
                {
                    new Rectangle { RadiusX = 14, RadiusY = 14, Stroke = U.Res("CardBorder"), StrokeDashArray = [3, 3], Margin = new Thickness(-10, 0, -10, 0) },
                    U.Muted(_adding ? "Отмена" : "+ Добавить", 12),
                },
            },
        };
        wrap.Children.Add(add.OnClick(() =>
        {
            _adding = !_adding;
            Refresh();
            if (_adding) _snippetTitle.Focus();
        }));
        var panel = new StackPanel();
        panel.Children.Add(wrap);
        if (_adding)
        {
            _snippetTitle.Height = 32;
            _snippetText.Height = 32;
            var save = U.Btn("Сохранить", () =>
            {
                if (!store.AddSnippet(_snippetTitle.Text, _snippetText.Text)) return;
                _snippetTitle.Text = "";
                _snippetText.Text = "";
                _adding = false;
                Refresh();
            }, "Primary");
            panel.Children.Add(U.V(6, U.Reuse(_snippetTitle), U.Reuse(_snippetText),
                U.H(8, save, U.Muted("Сниппеты лежат в snippets.json: их можно править и руками.", 11))));
        }
        else if (store.Snippets.Count == 0)
            panel.Children.Add(U.Muted("Сниппет это то, что надоело вводить: адрес, телефон, почта.", 11.5));
        return panel;
    }
}
