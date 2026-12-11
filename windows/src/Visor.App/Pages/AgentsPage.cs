using System.Windows;
using System.Windows.Controls;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Агенты»: запросы прав, сессии и подключение, лимиты плана по каждому агенту.
/// Раз в секунду меняются только время работы и подписи лимитов: страница не перестраивается.</summary>
internal sealed class AgentsPage(IslandWindow window) : Page
{
    public override void Shown()
    {
        // После входа в терминале не ждать 5 минут: проверка при каждом открытии вкладки.
        if (S.ClaudeUsageError != null) _ = S.RefreshClaudeUsage();
        if (S.Codex is not (CodexState.Ok or CodexState.NotFound)) _ = S.RefreshCodex();
        _ = S.RefreshFound();
        Invalidate();
        Refresh();
    }

    public override void Tick() => Refresh();

    public override bool Run(IslandCommand command)
    {
        if (S.Agents.Permissions.FirstOrDefault() is not { } p) return false;
        switch (command)
        {
            case IslandCommand.Allow:
                S.Agents.Decide(p.Id, PermissionDecision.Allow);
                return true;
            case IslandCommand.Deny:
                S.Agents.Decide(p.Id, PermissionDecision.Deny);
                return true;
            case IslandCommand.Always when p.Agent == AgentKind.Claude:
                S.Agents.Decide(p.Id, PermissionDecision.Always);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Всё, от чего зависит состав страницы. Время работы и проценты сюда не входят: они обновляются на месте.</summary>
    private static string Shape()
    {
        var permissions = string.Join(',', S.Agents.Permissions.Select(p => p.Id));
        var sessions = string.Join(';', S.Agents.OrderedSessions.Select(s => $"{s.Agent}/{s.Project}/{s.State}/{s.Tool}/{s.WorkingSince?.ToUnixTimeSeconds()}"));
        var pinned = string.Join(',', S.PinnedAgents.Select(t => $"{t}:{S.Installed.GetValueOrDefault(t)}"));
        var limits = string.Join(';', S.LimitRows().Select(r =>
            $"{r.Agent}|{r.Note}|{r.Action}|{r.Busy}|{r.Usage?.FiveHour != null}|{r.Usage?.SevenDay != null}|{string.Join(',', (r.Usage?.Models ?? []).Select(m => m.Name))}"));
        return $"{permissions}#{sessions}#{pinned}#{limits}";
    }

    public override void Refresh() => Sync(Shape(), Build);

    private void Build()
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
            U.Btn("Запретить", () => S.Agents.Decide(p.Id, PermissionDecision.Deny), "Danger", "Агент не выполнит это действие.", "N", "Backspace"),
            U.Btn("Разрешить", () => S.Agents.Decide(p.Id, PermissionDecision.Allow), "Primary", "Один раз: в следующий раз агент спросит снова.", "Y", "Enter"),
            p.Agent == AgentKind.Claude
                ? U.Btn("Всегда", () => S.Agents.Decide(p.Id, PermissionDecision.Always), null, "Claude Code запомнит правило и больше не спросит про такое действие.", "A")
                : null);
        var head = U.Row(U.H(8, U.Dot(AgentState.Waiting.Color()), U.T($"{p.Agent.Name()} просит разрешение", 13, weight: FontWeights.SemiBold)),
            more > 0 ? U.Muted($"ещё {more}", 11) : null);
        var summary = U.T(p.Summary, 12, U.Hex("#FFD9D9D9"), wrap: true, mono: true);
        summary.MaxHeight = 54;
        return U.Card(U.V(8, head, summary, buttons), 12, U.Hex("#17FFB554"), U.Hex("#73FFB554"), 16);
    }

    private Border SessionRow(AgentSession s)
    {
        var detail = s.State == SessionState.Working && s.Tool != null ? s.Tool : s.State.Title();
        var text = U.V(1, U.T(s.Project, 13, weight: FontWeights.Medium), U.T(detail, 11, U.Res("Muted"), mono: true));
        var time = s.State == SessionState.Working && s.WorkingSince is { } since
            ? Live(U.T("", 12, weight: FontWeights.Medium), t => t.Text = AgentInfo.RunTime(since, DateTimeOffset.UtcNow)) : null;
        return U.ListRow(U.Row(U.H(10, U.Dot(s.State.ToAgentState().Color()), text), time, U.Muted(s.Agent.Name(), 11)));
    }

    private UIElement EmptyAgents()
    {
        var connected = AgentTargets.All.Any(t => S.Installed.GetValueOrDefault(t));
        return U.Empty("Нет активных сессий",
            connected ? "Запустите агента в терминале: он появится здесь."
                : "Подключите агента (Claude Code, Codex, Gemini CLI и другие), и его сессии появятся здесь.",
            connected ? null : U.Btn("Подключить агентов", () => window.OpenSettings(SettingsTab.Agents), "Primary", "Откроются «Настройки → Агенты»: там видно, что Visor запишет в настройки агента."));
    }

    private Border ConnectionCard()
    {
        var rows = new List<UIElement?> { U.Title("Подключение") };
        foreach (var t in S.PinnedAgents)
        {
            var on = S.Installed.GetValueOrDefault(t);
            rows.Add(U.Row(U.H(8, U.Dot(on ? AgentState.Done.Color() : "#FF4D4D4D", 8), U.T(t.Title(), 13)), U.Muted(on ? "хуки установлены" : "не подключён", 11)));
        }
        var all = U.Btn("Все агенты", () => window.OpenSettings(SettingsTab.Agents), tip: "Подключение хуков, закреплённые агенты и источники лимитов.");
        all.HorizontalAlignment = HorizontalAlignment.Left;
        rows.Add(all);
        return U.Flat(U.V(10, rows.ToArray()));
    }

    /// <summary>По строке на каждого агента: цифры или причина, почему их нет, и рабочая кнопка, если что-то можно сделать.</summary>
    private Border LimitsCard()
    {
        var rows = new List<UIElement?> { U.Title("Лимиты плана") };
        foreach (var row in S.LimitRows()) rows.Add(LimitBlock(row));
        return U.Flat(U.V(12, rows.ToArray()));
    }

    private StackPanel LimitBlock(LimitRow row)
    {
        var agent = row.Agent;
        var block = new List<UIElement?>
        {
            U.Row(U.H(6, U.Dot(agent.Color(), 7), U.T(agent.Name(), 12, weight: FontWeights.Medium)),
                row.Usage is { } dated ? Live(U.Muted("", 10), t => t.Text = PlanStyle.Age(Current(agent, dated).Updated, DateTimeOffset.UtcNow) ?? "") : null),
        };
        if (row.Usage is { } usage)
        {
            if (usage.FiveHour != null) block.Add(LimitLine("5 часов", () => Current(agent, usage).FiveHour));
            if (usage.SevenDay != null) block.Add(LimitLine("Неделя", () => Current(agent, usage).SevenDay));
            foreach (var m in usage.Models ?? [])
            {
                var name = m.Name;
                block.Add(LimitLine(name, () => Current(agent, usage).Models?.FirstOrDefault(x => x.Name == name)?.Window));
            }
        }
        if (row.Note != null) block.Add(U.Muted(row.Note, 11.5, wrap: true));
        if (Action(row.Action) is { } button)
        {
            button.HorizontalAlignment = HorizontalAlignment.Left;
            block.Add(button);
        }
        return U.V(6, block.ToArray());
    }

    /// <summary>Свежие цифры агента: они приходят, пока страница открыта, а состав строк при этом не меняется.</summary>
    private static PlanUsage Current(AgentKind agent, PlanUsage fallback) => S.Agents.Usage.TryGetValue(agent, out var now) ? now : fallback;

    private FrameworkElement? Action(LimitAction action) => action switch
    {
        LimitAction.InstallClaude => U.Btn("Скачать Claude Code", () => U.Open(AgentTarget.Claude.InstallPage()), "Primary",
            "Откроется страница claude.com/claude-code. После установки нажмите «Войти»."),
        LimitAction.InstallCodex => U.Btn("Скачать Codex", () => U.Open(AgentTarget.Codex.InstallPage()),
            tip: "Откроется страница установки Codex CLI."),
        LimitAction.EnableClaude => U.H(6,
            U.Btn("Брать у Anthropic", () => S.SetClaudeUsage(true), "Primary", "Visor раз в 5 минут спрашивает лимиты по вашему входу в claude, как команда /usage."),
            U.Btn("Настроить", () => window.OpenSettings(SettingsTab.Agents), tip: "Откуда брать лимиты: строка состояния Claude Code или запрос к Anthropic.")),
        LimitAction.LoginClaude => U.H(6,
            U.Btn(S.Agents.Usage.ContainsKey(AgentKind.Claude) ? "Войти заново" : "Войти", () => _ = S.LoginClaude(), "Primary",
                "Откроется окно консоли с claude auth login и браузер. Лимиты появятся сами, как только вход пройдёт."),
            U.Btn("Проверить", () => _ = S.RefreshClaudeUsage(), tip: "Запросить лимиты у Anthropic сейчас.")),
        LimitAction.LoginCodex => U.Btn("Войти в Codex", () => _ = S.LoginCodex(), "Primary",
            "Откроется окно консоли с codex login и браузер. После входа лимиты запросятся сами."),
        _ => null,
    };

    private StackPanel LimitLine(string title, Func<PlanWindow?> window)
    {
        var percent = U.T("", 11.5);
        var bar = U.Bar(0, U.Res("Text"));
        var reset = U.Muted("", 10);
        Live(bar, _ =>
        {
            if (window() is not { } w) return;
            var now = DateTimeOffset.UtcNow;
            var pct = w.EffectivePct(now);
            percent.Text = $"{Math.Round(pct)} %";
            U.SetBar(bar, pct, U.Hex(PlanStyle.Color(pct)));
            reset.Text = PlanStyle.Reset(w.ResetsAt, now);
        });
        return U.V(3, U.Row(U.T(title, 11.5), percent), bar, reset);
    }
}
