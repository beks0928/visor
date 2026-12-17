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

    private readonly TextBox _input = U.Field("Сумма и валюта, единицы, проценты, выражение");
    private readonly TextBox _source = U.Field("Текст для перевода (Ctrl+Enter)", multiline: true);
    private readonly Border _result = new();
    private ToolsSub _sub = ToolsSub.Line;
    private string _target = S.Defaults.String("translate.target") ?? "en";
    private GoogleTranslate.Result? _translated;
    private string? _translateError;
    private bool _translating;
    private List<RateHistory.Point> _history = [];
    private string _historyKey = "";
    private string _resultKey = "";
    private bool _wired;

    public override bool Run(IslandCommand command)
    {
        if (command is not (IslandCommand.SubPrev or IslandCommand.SubNext)) return false;
        _sub = _sub == ToolsSub.Line ? ToolsSub.Translate : ToolsSub.Line;
        Refresh();
        return true;
    }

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
        }, center: false);
        Host.Content = U.TopFill(subs, U.ScrollFit(_sub == ToolsSub.Line ? Line() : TranslateView()), 12);
    }

    // Строка

    private UIElement Line()
    {
        _input.FontSize = 13;
        _input.MinHeight = 36;
        DrawResult();
        var currency = new StackPanel { Orientation = Orientation.Horizontal };
        currency.Children.Add(U.Muted("Валюта по умолчанию").Margin(0, 0, 8, 0));
        foreach (var code in Popular)
            currency.Children.Add(Chip(code, () => S.SetDefaultCurrency(code), S.DefaultCurrency == code).Margin(0, 0, 6, 0));
        var more = new ComboBox { Width = 86 }.Hint("Другая валюта", "Валюта, в которую строка переводит по умолчанию.");
        U.AutomationName(more, "Другая валюта");
        // Пока выбрана одна из четырёх основных валют, список подписан «Ещё», как на Mac, а не стоит пустым.
        var rest = L.T("Ещё");
        more.Items.Add(rest);
        foreach (var code in More) more.Items.Add(code);
        more.SelectedItem = More.Contains(S.DefaultCurrency) ? S.DefaultCurrency : rest;
        more.SelectionChanged += (_, _) => { if (more.SelectedItem is string c && c != rest) S.SetDefaultCurrency(c); };
        currency.Children.Add(more);
        var rates = S.Rates;
        var stamp = U.Muted(rates.LastError ?? (rates.IsRefreshing ? "Обновляю курсы…" : L.F("Курс от {0}", rates.Table.Updated.ToLocalTime().ToString("d MMMM, HH:mm", L.Culture))), 11);
        var reload = U.IconBtn("", () => _ = rates.Refresh(), "Обновить курсы", size: 26, detail: "Курсы валют обновляются сами раз в час.");
        reload.IsEnabled = !rates.IsRefreshing;
        var info = U.H(8, stamp, reload);
        info.HorizontalAlignment = HorizontalAlignment.Left;
        return U.V(8, U.Reuse(_input), U.Reuse(_result), currency, info, U.Title("Попробуйте"), Examples());
    }

    /// <summary>Капсула с тонкой рамкой, как валюты и примеры на Mac. Выбранная: светлее и с белой рамкой.</summary>
    private static Button Chip(string text, Action click, bool on = false, double size = 12, string? tip = null)
    {
        var b = U.Btn(text, click, null, tip);
        b.Height = 26;
        b.FontSize = size;
        b.FontWeight = FontWeights.Normal;
        b.Padding = new Thickness(11, 0, 11, 0);
        b.Foreground = U.Res(on ? "Text" : "Muted");
        b.Background = on ? U.Hex("#29FFFFFF") : U.Res("Card");
        b.BorderBrush = U.Res(on ? "Accent" : "CardBorder");
        return b;
    }

    private ToolResult? Current() => ToolsEngine.Evaluate(_input.Text, S.Rates.Table, S.DefaultCurrency);

    private void CopyResult()
    {
        if (Current() is { } r) S.Clipboard.CopyPlain(r.Value);
    }

    private void DrawResult()
    {
        var result = Current();
        if (result?.Pair is { } shown) LoadHistory(shown);
        // Ответ не изменился: карточку и график не трогаем, иначе наведение на график сбрасывалось бы при каждом обновлении острова.
        var key = $"{_input.Text}|{S.DefaultCurrency}|{S.Rates.Table.Updated.Ticks}|{_history.Count}|{_historyKey}";
        if (key == _resultKey && _result.Child != null) return;
        _resultKey = key;
        // «перевод hello», «translate привет»: перевод прямо из основной строки. Расчёт и конвертация важнее:
        // если строка уже посчиталась, перевод не запускается.
        var translation = result == null ? LineTranslation.Request(_input.Text) : null;
        if (translation != _lineAsked) StartLineTranslation(translation);
        if (translation != null)
        {
            _result.Child = LineTranslationCard();
            _result.Padding = new Thickness(14);
            _result.Background = U.Res("Card");
            _result.CornerRadius = new CornerRadius(14);
            return;
        }
        if (result == null)
        {
            _result.Child = string.IsNullOrWhiteSpace(_input.Text)
                ? U.Muted("Напишите, например: 310$ в тенге, 15% от 84 000, 5 миль в км или 12*(3+4).", 12, wrap: true)
                : U.Muted("Не понял запрос. Примеры: «2,5к$ в рублях», «НДС 12% от 150 000», «72 f в c», «10 метров в секунду в км/ч».", 12, wrap: true);
            _result.Padding = new Thickness(0, 6, 0, 6);
            _result.Background = null;
            return;
        }
        var head = U.T(result.Headline, 22, weight: FontWeights.SemiBold, wrap: true);
        var lines = new List<UIElement?> { head };
        if (result.Detail != null) lines.Add(U.Muted(result.Detail, 12));
        if (result.Extras is { Count: > 0 } extras) lines.Add(U.Muted(string.Join("  ·  ", extras), 12));
        lines.Add(U.H(8, U.Btn(L.F("Скопировать {0}", result.Value), () => S.Clipboard.CopyPlain(result.Value), "Primary", "Ответ уходит в буфер обмена.", "Enter"),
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

    private string? _lineAsked;
    private string _lineOutput = "";
    private string? _lineError;
    private string _lineTarget = "ru";
    private bool _lineCopied;
    private CancellationTokenSource? _lineCancel;

    /// <summary>Перевод запускается через 0,6 секунды после последней буквы. Устаревший ответ отбрасывается.</summary>
    private void StartLineTranslation(string? text)
    {
        _lineCancel?.Cancel();
        _lineAsked = text;
        _lineOutput = "";
        _lineError = null;
        _lineCopied = false;
        if (text == null) return;
        _lineTarget = LineTranslation.AutoTarget(text);
        var cancel = new CancellationTokenSource();
        _lineCancel = cancel;
        var target = _lineTarget;
        _ = Task.Run(async () =>
        {
            await Task.Delay(600, cancel.Token);
            return await GoogleTranslate.Translate(S.Http, text, target);
        }, cancel.Token).ContinueWith(t =>
        {
            if (cancel.IsCancellationRequested) return;
            if (t.IsCompletedSuccessfully) _lineOutput = t.Result.Text;
            else _lineError = t.Exception?.InnerException is FormatException
                ? L.T("Google ответил не так, как ожидалось. Возможно, он изменил адрес перевода.")
                : L.T("Нет связи с Google. Проверьте интернет.");
            _resultKey = "";
            DrawResult();
        }, Visor.Core.Ui.Scheduler());
    }

    private UIElement LineTranslationCard()
    {
        var language = GoogleTranslate.Languages.FirstOrDefault(l => l.Code == _lineTarget).Title ?? _lineTarget;
        var lines = new List<UIElement?>();
        if (_lineError != null) lines.Add(U.T(_lineError, 12, U.Res("Waiting"), wrap: true));
        else
        {
            var output = new TextBlock
            {
                Text = _lineOutput.Length == 0 ? L.T("Перевожу…") : _lineOutput, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                Foreground = _lineOutput.Length == 0 ? U.Res("Muted") : U.Res("Text"), MaxHeight = 100,
            };
            lines.Add(output);
        }
        lines.Add(U.Muted(L.F("Перевод на {0} · Google Переводчик", L.T(language).ToLower(L.Culture)), 12));
        if (_lineOutput.Length > 0)
            lines.Add(U.T(_lineCopied ? L.T("Скопировано") : L.T("Нажмите на перевод, чтобы скопировать"), 11, _lineCopied ? U.Res("Done") : U.Res("Muted")));
        var card = U.V(6, lines.ToArray());
        card.Background = Brushes.Transparent;
        return card.OnClick(() =>
        {
            if (_lineOutput.Length == 0) return;
            S.Clipboard.CopyPlain(_lineOutput);
            _lineCopied = true;
            _resultKey = "";
            DrawResult();
        });
    }

    /// <summary>Примеры — настоящие запросы для разбора, поэтому не переводятся строкой: для английского интерфейса свой список (как на Mac).</summary>
    private static string[] Samples => L.Russian ? RussianSamples : EnglishSamples;
    private static readonly string[] EnglishSamples = ["310$ to tenge", "€50 to usd", "100 usd in eur", "84000 + 15%", "12*(3+4)", "72 f to c"];
    private static readonly string[] RussianSamples =
        ["310$ в тенге", "100 долларов", "5000 тг в евро", "€50 to usd", "2.5к фунтов в рубли", "15% от 84 000", "84000 + 15%", "12*(3+4)", "5 миль в км", "72 f в c", "180 см в футы", "перевод hello"];

    /// <summary>Примеры, которые подставляются в строку по нажатию: сетка в четыре столбца, как на Mac.</summary>
    private UIElement Examples()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
        foreach (var sample in Samples)
        {
            var b = Chip(sample, () =>
            {
                _input.Text = sample;
                _input.CaretIndex = sample.Length;
                _input.Focus();
            }, size: 11.5, tip: "Подставить этот пример в строку.");
            b.Padding = new Thickness(10, 0, 10, 0);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(0, 0, 6, 6);
            grid.Children.Add(b);
        }
        return grid;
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

    /// <summary>График курса за 30 дней, как RateChart на Mac: линия цвета тренда с заливкой, сетка и подписи значений справа, даты снизу.
    /// Сумма из строки умножает курс. При наведении — вертикальная линия, точка и подпись «дата: значение».</summary>
    private UIElement Chart(CurrencyPair pair)
    {
        if (_history.Count < 2) return U.Muted("История курса загружается…", 11).Also(t => t.VerticalAlignment = VerticalAlignment.Center);
        const double width = 192, height = 84, axis = 38;
        var ru = L.Culture;
        var values = _history.Select(p => p.Rate * pair.Amount).ToList();
        var layout = RateChartMath.Build(values, width, height);
        var trend = values[^1] >= values[0] ? U.Res("Done") : U.Res("Error");
        var color = ((SolidColorBrush)trend).Color;
        double Y(double value) => height - (value - layout.Low) / (layout.High - layout.Low) * height;

        var canvas = new Canvas { Width = width, Height = height, Background = Brushes.Transparent, ClipToBounds = true, Cursor = System.Windows.Input.Cursors.Cross };
        var labels = new Canvas { Width = axis, Height = height };
        double min = values.Min(), max = values.Max();
        foreach (var mark in max > min ? new[] { min, (min + max) / 2, max } : [min])
        {
            canvas.Children.Add(new Line { X1 = 0, X2 = width, Y1 = Y(mark), Y2 = Y(mark), Stroke = U.Hex("#14FFFFFF"), StrokeThickness = 1 });
            var text = U.Muted(RateChartMath.Value(mark), 9);
            Canvas.SetLeft(text, 5);
            Canvas.SetTop(text, Math.Clamp(Y(mark) - 6, 0, height - 12));
            labels.Children.Add(text);
        }
        var area = new Polygon
        {
            Fill = new LinearGradientBrush(Color.FromArgb(0x59, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90),
        };
        var line = new Polyline { Stroke = trend, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        foreach (var (x, y) in layout.Points)
        {
            line.Points.Add(new Point(x, y));
            area.Points.Add(new Point(x, y));
        }
        area.Points.Add(new Point(width, height));
        area.Points.Add(new Point(0, height));
        canvas.Children.Add(area);
        canvas.Children.Add(line);

        // Наведение: линия и точка на ближайшем дне, рядом дата и значение.
        var guide = new Line { Y1 = 0, Y2 = height, Stroke = U.Hex("#40FFFFFF"), StrokeThickness = 1, Visibility = Visibility.Collapsed };
        var dot = new Ellipse { Width = 8, Height = 8, Fill = trend, Stroke = U.Hex("#FF16181D"), StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
        var tipText = U.T("", 10.5, weight: FontWeights.SemiBold);
        var tip = new Border
        {
            Child = tipText, Padding = new Thickness(6, 2, 6, 3), CornerRadius = new CornerRadius(6), Background = U.Hex("#F0242424"),
            BorderBrush = U.Res("CardBorder"), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        canvas.Children.Add(guide);
        canvas.Children.Add(dot);
        canvas.Children.Add(tip);
        canvas.MouseMove += (_, e) =>
        {
            var index = RateChartMath.Nearest(values.Count, width, e.GetPosition(canvas).X);
            var (x, y) = layout.Points[index];
            guide.X1 = guide.X2 = x;
            Canvas.SetLeft(dot, x - 4);
            Canvas.SetTop(dot, y - 4);
            tipText.Text = $"{_history[index].Date.ToLocalTime().ToString("d MMM", ru)}: {RateChartMath.Value(values[index])}";
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tip, Math.Clamp(x - tip.DesiredSize.Width / 2, 0, Math.Max(0, width - tip.DesiredSize.Width)));
            // Подпись сверху; если точка сама у верхнего края, то снизу, чтобы не закрывать её.
            Canvas.SetTop(tip, y < tip.DesiredSize.Height + 8 ? height - tip.DesiredSize.Height : 0);
            guide.Visibility = dot.Visibility = tip.Visibility = Visibility.Visible;
        };
        canvas.MouseLeave += (_, _) => guide.Visibility = dot.Visibility = tip.Visibility = Visibility.Collapsed;
        U.AutomationName(canvas, L.T($"График курса {pair.From} к {pair.To} за 30 дней"));

        string Day(int index) => _history[index].Date.ToLocalTime().ToString("d MMM", ru);
        var dates = new Grid { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        dates.Children.Add(U.Muted(Day(0), 9).Also(t => t.HorizontalAlignment = HorizontalAlignment.Left));
        dates.Children.Add(U.Muted(Day(_history.Count / 2), 9).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        dates.Children.Add(U.Muted(Day(_history.Count - 1), 9).Also(t => t.HorizontalAlignment = HorizontalAlignment.Right));
        return U.V(4,
            U.Row(U.Muted(L.T($"{pair.From} → {pair.To}, 30 дней"), 11), U.T(RateChartMath.Change(values[0], values[^1]), 11, trend, FontWeights.SemiBold)),
            U.H(0, canvas, labels), dates);
    }

    // Перевод

    private UIElement TranslateView()
    {
        _source.Height = 150;
        var langs = new ComboBox { Width = 150 };
        foreach (var (code, title) in GoogleTranslate.Languages) langs.Items.Add(new ComboBoxItem { Content = L.Exact(title), Tag = code, IsSelected = code == _target });
        langs.SelectionChanged += (_, _) =>
        {
            if (langs.SelectedItem is not ComboBoxItem { Tag: string code }) return;
            _target = code;
            S.Defaults.Set("translate.target", code);
            _ = Translate();
        };
        U.AutomationName(langs, "Язык перевода");
        var left = U.V(8, U.Reuse(_source), U.H(8, U.Muted("на"), langs,
            U.Btn(_translating ? "Перевожу…" : "Перевести", () => _ = Translate(), "Primary", "Перевод через Google Переводчик, язык исходного текста определяется сам.", "Ctrl+Enter")));
        UIElement right;
        if (_translateError != null) right = U.Muted(_translateError, 12, wrap: true);
        else if (_translated is { } r)
        {
            var text = new TextBox
            {
                Text = r.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = U.Res("Text"), FontSize = 14, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 150,
            };
            right = U.V(8, text, U.H(8, U.Btn("Скопировать", () => S.Clipboard.CopyPlain(r.Text)), U.Muted(r.Detected.Length > 0 ? L.F("с языка: {0}", r.Detected) : "", 11)));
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
