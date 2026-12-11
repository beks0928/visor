using System.Windows;
using System.Windows.Controls;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Чат»: вопрос модели по вашему ключу. Слева переписка, сверху выбор из трёх моделей.</summary>
internal sealed class ChatPage(IslandWindow window) : Page
{
    private readonly TextBox _input = U.Field("Спросите что-нибудь… (Enter — отправить)");
    private readonly PasswordBox _key = U.Secret("Ключ");
    private ScrollViewer? _scroll;
    private int _shown = -1;

    public override void Refresh()
    {
        var chat = S.Chat;
        var top = U.Row(U.Segments(chat.Pinned, chat.Provider, p => p.Title(), p => chat.Select(p), center: false),
            U.Muted(chat.Model(chat.Provider), 11),
            U.IconBtn("", chat.Clear, "Очистить переписку"),
            U.IconBtn("", () => window.OpenSettings(SettingsTab.Chat), "Модели и ключи"));

        UIElement body;
        if (!chat.HasKey)
        {
            _key.Password = "";
            body = U.Card(U.V(10,
                U.T($"Нужен ключ {chat.Provider.Title()}", 14, weight: FontWeights.SemiBold),
                U.Muted("Ключ хранится зашифрованным в вашей учётной записи Windows и уходит только на сервер этой модели. Запросы оплачиваете вы по своему тарифу.", 12, wrap: true),
                U.H(8, U.Reuse(_key).Width(300),
                    U.Btn("Сохранить", () => chat.SaveKey(_key.Password, chat.Provider), "Primary"),
                    U.Btn("Создать ключ", () => U.Open(chat.Provider.KeyPage())))), 16);
        }
        else
        {
            var list = new StackPanel();
            foreach (var m in chat.Messages) list.Children.Add(Bubble(m));
            if (chat.IsSending) list.Children.Add(U.Muted("Думает…", 12).Margin(4, 6, 0, 0));
            if (chat.Messages.Count == 0 && !chat.IsSending)
                list.Children.Add(U.Muted($"Переписка с {chat.Provider.Title()} пуста. Ответ придёт по-русски и коротко, если не попросить иначе.", 12, wrap: true));
            _scroll = U.Scroll(list);
            var bottom = U.V(6, chat.Error != null ? U.T(chat.Error, 12, U.Res("Error"), wrap: true) : null,
                U.Row(U.Reuse(_input), U.Btn("Отправить", Send, "Primary")));
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(bottom, 1);
            bottom.Margin = new Thickness(0, 8, 0, 0);
            grid.Children.Add(_scroll);
            grid.Children.Add(bottom);
            body = grid;
        }
        Host.Content = U.TopFill(top, body, 10);
        var count = chat.Messages.Count + (chat.IsSending ? 1 : 0);
        if (count != _shown)
        {
            _shown = count;
            _scroll?.Dispatcher.BeginInvoke(() => _scroll?.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    public override void Shown()
    {
        _shown = -1;
        _input.KeyDown -= OnEnter;
        _input.KeyDown += OnEnter;
        Refresh();
        _input.Focus();
    }

    private void OnEnter(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        Send();
    }

    private void Send()
    {
        var text = _input.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        _input.Text = "";
        _ = S.Chat.Send(text);
    }

    private static UIElement Bubble(ChatMessage m)
    {
        var mine = m.Role == "user";
        var text = new TextBox
        {
            Text = m.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0), Foreground = mine ? System.Windows.Media.Brushes.Black : U.Res("Text"), FontSize = 13,
            Padding = new Thickness(0),
        };
        return new Border
        {
            Child = text,
            Background = mine ? System.Windows.Media.Brushes.White : U.Res("Card"),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(mine ? 80 : 0, 4, mine ? 0 : 80, 4),
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
    }
}
