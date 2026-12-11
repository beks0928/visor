using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Агенты»: запросы прав, сессии и подключение, лимиты плана.</summary>
internal sealed class AgentsPage(IslandWindow window) : Page
{
    public override void Shown()
    {
        // После входа в терминале не ждать 5 минут: проверка при каждом открытии вкладки.
        if (S.ClaudeUsageError != null) _ = S.RefreshClaudeUsage();
        Refresh();
    }

    public override void Tick() => Refresh();

    public override bool Key(Key key)
    {
        if (S.Agents.Permissions.FirstOrDefault() is not { } p) return false;
        switch (key)
        {
            case System.Windows.Input.Key.Y or System.Windows.Input.Key.Enter:
                S.Agents.Decide(p.Id, PermissionDecision.Allow);
                return true;
            case System.Windows.Input.Key.N or System.Windows.Input.Key.Back:
                S.Agents.Decide(p.Id, PermissionDecision.Deny);
                return true;
            case System.Windows.Input.Key.A when p.Agent == AgentKind.Claude:
                S.Agents.Decide(p.Id, PermissionDecision.Always);
                return true;
            default:
                return false;
        }
    }

    public override void Refresh()
    {
        var left = new StackPanel();
        if (S.Agents.Permissions.FirstOrDefault() is { } permission) left.Children.Add(PermissionCard(permission, S.Agents.Permissions.Count - 1));
        var sessions = S.Agents.OrderedSessions;
        if (sessions.Count == 0) left.Children.Add(EmptyAgents());
        foreach (var s in sessions) left.Children.Add(SessionRow(s));
        for (var i = 1; i < left.Children.Count; i++) ((FrameworkElement)left.Children[i]).Margin = new Thickness(0, 8, 0, 0);
        var right = U.V(10, ConnectionCard(), LimitsCard());
        Host.Content = U.Columns(U.Scroll(left), U.Scroll(right), 250);
    }

    private static Border PermissionCard(AgentPermission p, int more)
    {
        var buttons = U.H(8,
            U.Btn("Запретить", () => S.Agents.Decide(p.Id, PermissionDecision.Deny), "Danger", "Агент не выполнит это действие. Клавиши N, Backspace."),
            U.Btn("Разрешить", () => S.Agents.Decide(p.Id, PermissionDecision.Allow), "Primary", "Один раз: в следующий раз агент спросит снова. Клавиши Y, Enter."),
            p.Agent == AgentKind.Claude
                ? U.Btn("Всегда", () => S.Agents.Decide(p.Id, PermissionDecision.Always), tip: "Claude Code запомнит правило и больше не спросит про такое действие. Клавиша A.")
                : null);
        var head = U.Row(U.H(8, U.Dot(AgentState.Waiting.Color()), U.T($"{p.Agent.Name()} просит разрешение", 13, weight: FontWeights.SemiBold)),
            more > 0 ? U.Muted($"ещё {more}", 11) : null);
        var summary = U.T(p.Summary, 12, U.Hex("#FFD9D9D9"), wrap: true, mono: true);
        summary.MaxHeight = 54;
        return U.Card(U.V(8, head, summary, buttons), 12, U.Hex("#17FFB554"), U.Hex("#73FFB554"), 16);
    }

    private static Border SessionRow(AgentSession s)
    {
        var detail = s.State == SessionState.Working && s.Tool != null ? s.Tool : s.State.Title();
        var text = U.V(1, U.T(s.Project, 13, weight: FontWeights.Medium), U.T(detail, 11, U.Res("Muted"), mono: true));
        var time = s.State == SessionState.Working && s.WorkingSince is { } since
            ? U.T(AgentInfo.RunTime(since, DateTimeOffset.UtcNow), 12, weight: FontWeights.Medium) : null;
        return U.ListRow(U.Row(U.H(10, U.Dot(s.State.ToAgentState().Color()), text), time, U.Muted(s.Agent.Name(), 11)));
    }

    private UIElement EmptyAgents()
    {
        var connected = AgentTargets.All.Any(t => S.Installed.GetValueOrDefault(t));
        return U.Empty("Нет активных сессий",
            connected ? "Запустите агента в терминале: он появится здесь."
                : "Подключите агента (Claude Code, Codex, Gemini CLI и другие), и его сессии появятся здесь.",
            connected ? null : U.Btn("Подключить агентов", () => window.OpenSettings(SettingsTab.Agents), "Primary"));
    }

    private Border ConnectionCard()
    {
        var rows = new List<UIElement?> { U.Title("Подключение") };
        foreach (var t in S.PinnedAgents)
        {
            var on = S.Installed.GetValueOrDefault(t);
            rows.Add(U.Row(U.H(8, U.Dot(on ? AgentState.Done.Color() : "#FF4D4D4D", 8), U.T(t.Title(), 13)), U.Muted(on ? "хуки установлены" : "не подключён", 11)));
        }
        var all = U.Btn("Все агенты", () => window.OpenSettings(SettingsTab.Agents));
        all.HorizontalAlignment = HorizontalAlignment.Left;
        rows.Add(all);
        return U.Flat(U.V(10, rows.ToArray()));
    }

    private Border LimitsCard()
    {
        var rows = new List<UIElement?> { U.Title("Лимиты плана") };
        var now = DateTimeOffset.UtcNow;
        var agents = S.Agents.UsageAgents;
        if (agents.Count == 0)
        {
            rows.Add(U.Muted(S.ClaudeUsageOn ? S.ClaudeUsageError ?? "Спрашиваю у Anthropic…"
                : "Лимиты приходят из claude в терминале. Visor может спрашивать их у Anthropic по вашему входу в claude.", 12, wrap: true));
            rows.Add(S.ClaudeUsageOn
                ? U.H(6, U.Btn("Войти", () => _ = S.LoginForClaudeUsage(), "Primary", "Откроется терминал и браузер. Лимиты появятся сами, как только вход пройдёт."),
                    U.Btn("Проверить", () => _ = S.RefreshClaudeUsage()))
                : U.H(6, U.Btn("Брать у Anthropic", () => S.SetClaudeUsage(true), "Primary"), U.Btn("Настроить", () => window.OpenSettings(SettingsTab.Agents))));
        }
        foreach (var agent in agents)
        {
            var usage = S.Agents.Usage[agent];
            var block = new List<UIElement?>
            {
                U.Row(U.H(6, U.Dot(agent.Color(), 7), U.T(agent.Name(), 12, weight: FontWeights.Medium)),
                    PlanStyle.Age(usage.Updated, now) is { } age ? U.Muted(age, 10) : null),
            };
            if (usage.FiveHour != null) block.Add(LimitRow("5 часов", usage.FiveHour, now));
            if (usage.SevenDay != null) block.Add(LimitRow("Неделя", usage.SevenDay, now));
            foreach (var m in usage.Models ?? []) block.Add(LimitRow(m.Name, m.Window, now));
            rows.Add(U.V(6, block.ToArray()));
        }
        if (agents.Count > 0 && S.ClaudeUsageError != null)
        {
            rows.Add(U.Muted(S.ClaudeUsageError, 10.5, wrap: true));
            var again = U.Btn("Войти заново", () => _ = S.LoginForClaudeUsage());
            again.HorizontalAlignment = HorizontalAlignment.Left;
            rows.Add(again);
        }
        return U.Flat(U.V(10, rows.ToArray()));
    }

    private static StackPanel LimitRow(string title, PlanWindow window, DateTimeOffset now)
    {
        var pct = window.EffectivePct(now);
        return U.V(3,
            U.Row(U.T(title, 11.5), U.T($"{Math.Round(pct)} %", 11.5)),
            U.Bar(pct, U.Hex(PlanStyle.Color(pct))),
            U.Muted(PlanStyle.Reset(window.ResetsAt, now), 10));
    }
}
