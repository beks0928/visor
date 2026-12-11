using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Инструменты»: одна строка для счёта, процентов, единиц и валют, и перевод.</summary>
internal sealed class ToolsPage : Page
{
    private static readonly string[] Popular = ["KZT", "USD", "RUB", "EUR"];
    private static readonly string[] More = ["GBP", "CNY", "TRY", "UAH", "JPY", "KRW", "AED", "PLN", "CHF", "GEL", "UZS", "KGS", "CAD", "AUD", "INR"];

    private readonly TextBox _input = U.Field("310$ в тенге · 15% от 84 000 · 5 миль в км · корень из 16");
    private readonly TextBox _source = U.Field("Текст для перевода (Ctrl+Enter)", multiline: true);
    private readonly Border _result = new();
    private ToolsSub _sub = ToolsSub.Line;
    private string _target = S.Defaults.String("translate.target") ?? "en";
    private GoogleTranslate.Result? _translated;
    private string? _translateError;
    private bool _translating;
    private List<RateHistory.Point> _history = [];
    private string _historyKey = "";
    private bool _wired;

    public override void Shown()
    {
        if (!_wired)
        {
            _wired = true;
            _input.TextChanged += (_, _) => DrawResult();
            _input.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                e.Handled = true;
                CopyResult();
            };
            _source.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
                e.Handled = true;
                _ = Translate();
            };
        }
        _ = S.Rates.RefreshIfNeeded();
        Refresh();
        (_sub == ToolsSub.Line ? _input : _source).Focus();
    }

    public override void Refresh()
    {
        var subs = U.Segments(Enum.GetValues<ToolsSub>(), _sub, s => s == ToolsSub.Line ? "Строка" : "Перевод", s =>
        {
            _sub = s;
            Refresh();
        });
        Host.Content = U.TopFill(subs, _sub == ToolsSub.Line ? Line() : TranslateView(), 12);
    }

    // Строка

    private UIElement Line()
    {
        _input.FontSize = 15;
        _input.MinHeight = 40;
        DrawResult();
        var currency = new StackPanel { Orientation = Orientation.Horizontal };
        currency.Children.Add(U.Muted("Валюта по умолчанию").Margin(0, 0, 8, 0));
        foreach (var code in Popular)
            currency.Children.Add(U.Btn(code, () => S.SetDefaultCurrency(code), S.DefaultCurrency == code ? "Selected" : "Flat").Margin(0, 0, 2, 0));
        var more = new ComboBox { Width = 80, ToolTip = "Другая валюта" };
        foreach (var code in More) more.Items.Add(code);
        if (More.Contains(S.DefaultCurrency)) more.SelectedItem = S.DefaultCurrency;
        more.SelectionChanged += (_, _) => { if (more.SelectedItem is string c) S.SetDefaultCurrency(c); };
        currency.Children.Add(more);
        var rates = S.Rates;
        var stamp = U.Muted(rates.LastError ?? $"Курс от {rates.Table.Updated.ToLocalTime():d MMMM, HH:mm}", 11);
        return U.V(10, U.Reuse(_input), U.Reuse(_result), U.Row(currency, stamp));
    }

    private ToolResult? Current() => ToolsEngine.Evaluate(_input.Text, S.Rates.Table, S.DefaultCurrency);

    private void CopyResult()
    {
        if (Current() is { } r) S.Clipboard.CopyPlain(r.Value);
    }

    private void DrawResult()
    {
        var result = Current();
        if (result == null)
        {
            _result.Child = string.IsNullOrWhiteSpace(_input.Text) ? U.Muted("Считает примеры, проценты, единицы и валюты. Enter копирует ответ.", 12, wrap: true)
                : U.Muted("Не понял запрос. Примеры: «2,5к$ в рублях», «НДС 12% от 150 000», «72 f в c», «10 метров в секунду в км/ч».", 12, wrap: true);
            _result.Padding = new Thickness(4, 6, 4, 6);
            _result.Background = null;
            return;
        }
        var head = U.T(result.Headline, 22, weight: FontWeights.SemiBold, wrap: true);
        var lines = new List<UIElement?> { head };
        if (result.Detail != null) lines.Add(U.Muted(result.Detail, 12));
        if (result.Extras is { Count: > 0 } extras) lines.Add(U.Muted(string.Join("  ·  ", extras), 12));
        lines.Add(U.H(8, U.Btn("Скопировать " + result.Value, () => S.Clipboard.CopyPlain(result.Value), "Primary", "Enter"),
            U.Muted(KindTitle(result.Kind), 11)));
        UIElement content = U.V(6, lines.ToArray());
        if (result.Pair is { } pair)
        {
            LoadHistory(pair);
            content = U.Columns(content, Chart(pair), 230, 14);
        }
        _result.Child = content;
        _result.Padding = new Thickness(14);
        _result.Background = U.Res("Card");
        _result.CornerRadius = new CornerRadius(14);
    }

    private static string KindTitle(ToolKind kind) => kind switch
    {
        ToolKind.Math => "калькулятор",
        ToolKind.Percent => "проценты",
        ToolKind.Units => "единицы",
        _ => "валюта",
    };

    private void LoadHistory(CurrencyPair pair)
    {
        if (pair.Key == _historyKey) return;
        _historyKey = pair.Key;
        _history = [];
        var live = S.Rates.Table.PerUSD.TryGetValue(pair.To, out var to) && S.Rates.Table.PerUSD.TryGetValue(pair.From, out var from) && from > 0 ? to / from : (double?)null;
        _ = S.RateHistory.Load(pair, live, DateTimeOffset.UtcNow).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && _historyKey == pair.Key) _history = t.Result;
            DrawResult();
        }, Visor.Core.Ui.Scheduler());
    }

    /// <summary>График курса за 30 дней. Сумма из строки умножает курс.</summary>
    private UIElement Chart(CurrencyPair pair)
    {
        if (_history.Count < 2) return U.Muted("История курса загружается…", 11).Also(t => t.VerticalAlignment = VerticalAlignment.Center);
        const double width = 230, height = 90;
        var values = _history.Select(p => p.Rate * pair.Amount).ToList();
        double min = values.Min(), max = values.Max();
        var span = Math.Max(max - min, max * 0.0001);
        var line = new Polyline { Stroke = Brushes.White, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        for (var i = 0; i < values.Count; i++)
            line.Points.Add(new Point(i * width / (values.Count - 1), height - (values[i] - min) / span * (height - 8) - 4));
        var canvas = new Canvas { Width = width, Height = height };
        canvas.Children.Add(line);
        var change = (values[^1] - values[0]) / values[0] * 100;
        return U.V(4, U.Row(U.Muted("30 дней", 11), U.T($"{(change >= 0 ? "+" : "")}{Num.Ru(change, 2)} %", 11, change >= 0 ? U.Res("Done") : U.Res("Error"))), canvas,
            U.Row(U.Muted(Num.Ru(min, min < 10 ? 4 : 2), 10), U.Muted(Num.Ru(max, max < 10 ? 4 : 2), 10)));
    }

    // Перевод

    private UIElement TranslateView()
    {
        _source.Height = 150;
        var langs = new ComboBox { Width = 150 };
        foreach (var (code, title) in GoogleTranslate.Languages) langs.Items.Add(new ComboBoxItem { Content = title, Tag = code, IsSelected = code == _target });
        langs.SelectionChanged += (_, _) =>
        {
            if (langs.SelectedItem is not ComboBoxItem { Tag: string code }) return;
            _target = code;
            S.Defaults.Set("translate.target", code);
            _ = Translate();
        };
        U.AutomationName(langs, "Язык перевода");
        var left = U.V(8, U.Reuse(_source), U.H(8, U.Muted("на"), langs, U.Btn(_translating ? "Перевожу…" : "Перевести", () => _ = Translate(), "Primary")));
        UIElement right;
        if (_translateError != null) right = U.Muted(_translateError, 12, wrap: true);
        else if (_translated is { } r)
        {
            var text = new TextBox
            {
                Text = r.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = U.Res("Text"), FontSize = 14, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 150,
            };
            right = U.V(8, text, U.H(8, U.Btn("Скопировать", () => S.Clipboard.CopyPlain(r.Text)), U.Muted(r.Detected.Length > 0 ? "с языка: " + r.Detected : "", 11)));
        }
        else right = U.Muted("Перевод через Google Переводчик, без ключа. Нужна сеть.", 12, wrap: true);
        var card = U.Card(right, 14);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(card, 2);
        grid.Children.Add(left);
        grid.Children.Add(card);
        return grid;
    }

    private async Task Translate()
    {
        var text = _source.Text.Trim();
        if (text.Length == 0 || _translating) return;
        _translating = true;
        _translateError = null;
        Refresh();
        try { _translated = await GoogleTranslate.Translate(S.Http, text, _target); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { _translateError = "Нет связи с Google Переводчиком."; }
        catch (FormatException) { _translateError = "Google ответил непонятно: адрес переводчика мог измениться."; }
        finally
        {
            _translating = false;
            Refresh();
        }
    }
}
