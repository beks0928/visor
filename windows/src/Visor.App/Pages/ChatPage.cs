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
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var p in chat.Pinned)
        {
            var on = p == chat.Provider;
            var content = U.H(6, U.T(p.Title(), 12.5, on ? U.Res("Text") : U.Res("Muted")), chat.Keys.Contains(p) ? null : U.Dot(U.Res("Muted"), 5));
            var b = new Button { Content = content, Style = U.Style("PillButton"), Tag = on ? "Selected" : "Flat", Height = 26, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 2, 0) };
            var provider = p;
            b.Click += (_, _) => chat.Select(provider);
            tabs.Children.Add(b);
        }
        var top = U.Row(tabs,
            chat.HasKey ? U.Muted(chat.Model(chat.Provider), 11) : null,
            chat.HasKey && chat.Messages.Count > 0 ? U.Btn("Очистить", chat.Clear, tip: "Стереть переписку с этой моделью.") : null,
            chat.HasKey ? U.Btn("Убрать ключ", () => chat.RemoveKey(chat.Provider), tip: "Удалить сохранённый ключ этой модели с компьютера.") : null,
            U.IconBtn("\uE713", () => window.OpenSettings(SettingsTab.Chat), "Все модели и ключи"));

        UIElement body;
        if (!chat.HasKey)
        {
            _key.Password = "";
            body = U.DevCard(L.T($"{chat.Provider.Title()}: подключение"),
                U.Muted(L.T($"Нужен ваш ключ {chat.Provider.Title()}. Нажмите «Создать ключ», скопируйте его и вставьте сюда. Ключ хранится зашифрованным в вашей учётной записи Windows и уходит только на сервер {chat.Provider.Title()}. Запросы оплачиваете вы по своему тарифу."), 12.5, wrap: true),
                U.Row(U.Reuse(_key), U.Btn("Сохранить", () => chat.SaveKey(_key.Password, chat.Provider), "Primary", "Ключ шифруется под вашей учётной записью Windows и уходит только на сервер этой модели."),
                    U.Btn("Создать ключ", () => U.Open(chat.Provider.KeyPage()), tip: "Откроется страница ключей этой модели в браузере.")));
            ((FrameworkElement)body).VerticalAlignment = VerticalAlignment.Top;
        }
        else
        {
            var list = new StackPanel();
            if (chat.Messages.Count == 0)
                list.Children.Add(U.Muted("Напишите вопрос. Переписка с каждой моделью хранится отдельно. Диктовка: Win+H.", 12.5, wrap: true));
            foreach (var m in chat.Messages) list.Children.Add(Bubble(m));
            if (chat.IsSending) list.Children.Add(U.Muted(L.T($"{chat.Provider.Title()} думает…"), 12).Margin(0, 8, 0, 0));
            _scroll = U.Scroll(list);
            _input.Tag = "Сообщение";
            var bottom = U.V(6, chat.Error != null ? U.T(chat.Error, 11.5, U.Res("Error"), wrap: true) : null,
                U.Row(U.Reuse(_input), U.Btn("Отправить", Send, "Primary", "Отправить вопрос модели.", "Enter")));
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
            BorderThickness = new Thickness(0), Foreground = U.Res("Text"), FontSize = 13,
            Padding = new Thickness(0),
        };
        return new Border
        {
            Child = text,
            // Свои сообщения на белом 22 %, ответы на карточке с рамкой, как на Mac.
            Background = mine ? U.Hex("#38FFFFFF") : U.Res("Card"),
            BorderBrush = mine ? null : U.Res("CardBorder"),
            BorderThickness = new Thickness(mine ? 0 : 1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(mine ? 80 : 0, 0, mine ? 0 : 80, 8),
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
    }
}
