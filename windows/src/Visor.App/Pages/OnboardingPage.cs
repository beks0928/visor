using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Visor.Core;

namespace Visor.App;

/// <summary>Экран первого запуска в раскрытом острове (OnboardingPage на Mac): «Что тебе нужно?», восемь карточек,
/// включаются только выбранные вкладки.</summary>
internal sealed class OnboardingPage(IslandWindow window) : Page
{
    public override void Refresh()
    {
        var head = U.V(4, U.T("Что тебе нужно?", 20, weight: FontWeights.SemiBold),
            U.Muted("Выбранное появится вкладками в острове. Остальное включается позже кнопкой «+».", 12, wrap: true));
        var grid = new UniformGrid { Columns = 4 };
        foreach (var card in Onboarding.Cards) grid.Children.Add(Card(card, S.Onboarding.Chosen.Contains(card.Id)));
        var all = U.Btn("Выбрать всё", () =>
        {
            S.Onboarding.ChooseAll();
            Refresh();
        }, tip: "Включить все вкладки сразу.");
        var done = U.Btn("Готово", window.FinishOnboarding, "Primary", "Включить выбранные вкладки.");
        Host.Content = U.ScrollFit(U.V(12, head, grid, U.Row(new Border(), all, done)));
    }

    private Border Card(Onboarding.Card card, bool selected)
    {
        var tab = card.Tabs[0];
        var check = U.Icon(selected ? "" : "", 11, selected ? U.Res("AccentText") : U.Res("Muted"));
        check.HorizontalAlignment = HorizontalAlignment.Center;
        var ring = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Child = check,
            BorderThickness = new Thickness(selected ? 0 : 1.2), BorderBrush = U.Res("Muted"),
            Background = selected ? U.Res("Accent") : Brushes.Transparent,
        };
        var title = U.Row(U.H(8, Vec.Icon(tab.Icon(), 16, U.Res("Text"), tab.Glyph()), U.T(card.Title, 13, weight: FontWeights.SemiBold)), ring);
        var detail = U.Muted(card.Locked ? L.F("{0}. Есть всегда.", L.T(card.Detail)) : card.Detail, 11, wrap: true);
        detail.MaxHeight = 32;
        var body = new Border
        {
            Child = U.V(6, title, detail), Padding = new Thickness(12), Height = 88, Margin = new Thickness(0, 0, 10, 10),
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), BorderBrush = U.Res("CardBorder"),
            Background = selected ? U.Hex("#2EFFFFFF") : U.Res("Card"),
        };
        U.AutomationName(body, card.Title);
        if (!selected)
        {
            body.MouseEnter += (_, _) => body.Background = U.Res("Hover");
            body.MouseLeave += (_, _) => body.Background = U.Res("Card");
        }
        if (!card.Locked)
            body.OnClick(() =>
            {
                S.Onboarding.Toggle(card);
                Refresh();
            });
        return body;
    }
}
