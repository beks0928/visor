using System.IO;
using System.Windows;
using System.Windows.Controls;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Агенты»: запросы прав, вопросы и план агента, сессии с отчётом и следующим заданием, подключение,
/// лимиты плана и расход. Раз в секунду меняются только время работы и подписи лимитов: страница не перестраивается.</summary>
internal sealed class AgentsPage(IslandWindow window) : Page
{
    // Ответы на вопросы агента копятся, пока вопросов несколько: они идут по одному.
    private Guid _questionFor;
    private int _questionIndex;
    private readonly Dictionary<string, string> _answers = new();
    private readonly HashSet<string> _picked = [];
    /// <summary>Сессия, у которой открыто поле «следующее задание».</summary>
    private string? _editingNext;
    private readonly TextBox _next = U.Field("Следующее задание: уйдёт агенту, когда он закончит");
    /// <summary>Окно агента не нашлось: подпись на пару секунд вместо молчания.</summary>
    private string? _missing;
    private Action? _saveNext;
    private bool _wired;

    public override void Shown()
    {
        if (!_wired)
        {
            _wired = true;
            _next.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                e.Handled = true;
                _saveNext?.Invoke();
            };
        }
        // После входа в терминале не ждать 5 минут: проверка при каждом открытии вкладки.
        if (S.ClaudeUsageError != null) _ = S.RefreshClaudeUsage();
        if (S.Codex is not (CodexState.Ok or CodexState.NotFound)) _ = S.RefreshCodex();
        _ = S.RefreshFound();
        if (S.Usage == null) _ = S.RefreshUsage();
        Invalidate();
        Refresh();
    }

    public override void Tick() => Refresh();

    public override bool Run(IslandCommand command)
    {
        if (command == IslandCommand.OpenOffer)
        {
            if (S.Agents.OfferSession is not { } offered) return false;
            TerminalJump.OpenClaude(offered);
            return true;
        }
        if (S.Agents.Permissions.FirstOrDefault() is not { } p) return false;
        if (p.Plan != null)
        {
            if (command != IslandCommand.Allow) return false;
            S.Agents.AcceptPlan(p.Id);
            return true;
        }
        if (p.Questions.Count > 0) return false;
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
    private string Shape()
    {
        var permissions = string.Join(',', S.Agents.Permissions.Select(p => p.Id));
        var sessions = string.Join(';', S.Agents.OrderedSessions.Select(s =>
            $"{s.Agent}/{s.Project}/{s.State}/{s.Tool}/{s.Offer}/{s.WorkingSince?.ToUnixTimeSeconds()}/{s.Report?.Text()}/{S.Agents.QueuedTasks.GetValueOrDefault(s.Id)}"));
        var pinned = string.Join(',', S.PinnedAgents.Select(t => $"{t}:{S.Installed.GetValueOrDefault(t)}"));
        var limits = string.Join(';', S.LimitRows().Select(r =>
            $"{r.Agent}|{r.Note}|{r.Action}|{r.Busy}|{r.Usage?.FiveHour != null}|{r.Usage?.SevenDay != null}|{string.Join(',', (r.Usage?.Models ?? []).Select(m => m.Name))}"));
        var usage = S.Usage is { } u ? $"{u.Today.Tokens}/{u.Week.Tokens}/{u.Agents.Count}/{u.Sessions.Count}" : "-";
        return $"{permissions}#{sessions}#{pinned}#{limits}#{usage}/{S.UsageLoading}#{_questionIndex}/{string.Join(',', _picked)}#{_editingNext}#{_missing}";
    }

    public override void Refresh()
    {
        if (Typing) return;
        Sync(Shape(), Build);
    }

    private void Build()
    {
        var left = new StackPanel();
        if (S.Agents.Permissions.FirstOrDefault() is { } permission)
        {
            var more = S.Agents.Permissions.Count - 1;
            left.Children.Add(permission.Plan is { } plan ? PlanCard(permission, plan, more)
                : permission.Questions.Count > 0 ? QuestionCard(permission, more) : PermissionCard(permission, more));
        }
        if (S.Agents.OfferSession is { } offered) left.Children.Add(OfferCard(offered));
        var sessions = S.Agents.OrderedSessions;
        if (sessions.Count == 0) left.Children.Add(EmptyAgents());
        foreach (var s in sessions) left.Children.Add(SessionRow(s));
        for (var i = 1; i < left.Children.Count; i++) ((FrameworkElement)left.Children[i]).Margin = new Thickness(0, 8, 0, 0);
        var right = U.V(10, ConnectionCard(), LimitsCard(), UsageCard());
        Host.Content = U.Columns(U.Scroll(left), U.Scroll(right), 250);
    }

    private static Border WaitingCard(UIElement content) => U.Card(content, 12, U.Hex("#17FFB554"), U.Hex("#73FFB554"), 16);

    private static Border PermissionCard(AgentPermission p, int more)
    {
        var buttons = U.H(8,
            U.Btn("Запретить", () => S.Agents.Decide(p.Id, PermissionDecision.Deny), "Danger", "Агент не выполнит это действие.", "N", "Backspace"),
            U.Btn("Разрешить", () => S.Agents.Decide(p.Id, PermissionDecision.Allow), "Primary", "Один раз: в следующий раз агент спросит снова.", "Y", "Enter"),
            p.Agent == AgentKind.Claude
                ? U.Btn("Всегда", () => S.Agents.Decide(p.Id, PermissionDecision.Always), null, "Claude Code запомнит правило и больше не спросит про такое действие.", "A")
                : null);
        var head = U.Row(U.H(8, U.Dot(AgentState.Waiting.Color()), U.T(L.F("{0} просит разрешение", p.Agent.Name()), 13, weight: FontWeights.SemiBold)),
            more > 0 ? U.Muted(L.F("ещё {0}", more), 11) : null);
        var summary = U.T(p.Summary, 12, U.Hex("#FFD9D9D9"), wrap: true, mono: true);
        summary.MaxHeight = 54;
        return WaitingCard(U.V(8, head, summary, buttons));
    }

    /// <summary>Карточка приложения Claude «Начать в отдельной сессии?». Хук не умеет нажать в ней «New session»
    /// или «Do it here», поэтому остров показывает, что Claude ждёт, и выводит приложение вперёд.</summary>
    private static Border OfferCard(AgentSession s)
    {
        var access = s.OfferKind == OfferKind.Access;
        var heading = access ? L.F("{0} просит доступ к компьютеру", s.Agent.Name()) : L.F("{0} предлагает отдельную сессию", s.Agent.Name());
        var head = U.Row(U.H(8, U.Dot(AgentState.Waiting.Color()), U.T(heading, 13, weight: FontWeights.SemiBold)),
            U.Muted(s.Project, 11));
        var title = U.T(s.Offer ?? "", 13, U.Hex("#FFD9D9D9"), wrap: true);
        title.MaxHeight = 54;
        var note = U.Muted(access ? "Ответ — только в приложении Claude: доступ к компьютеру Claude Code разрешает лишь по клику там, ответ из острова он не примет."
                                  : "Ответ — в приложении Claude: «New session» или «Do it here».", 11.5, wrap: true);
        var open = U.Btn("Открыть Claude", () => TerminalJump.OpenClaude(s), "Primary", "Выведет вперёд приложение Claude, где ждёт карточка.", "Enter");
        return WaitingCard(U.V(8, head, title, note, U.H(8, open)));
    }

    /// <summary>«В терминале»: хук отвечает пусто, вопрос появляется в окне агента, и это окно выходит вперёд.</summary>
    private static Button TerminalButton(AgentPermission p, string detail) => U.Btn("В терминале", () =>
    {
        if (S.Agents.AnswerInTerminal(p.Id) is { } session) TerminalJump.Focus(session);
    }, tip: detail);

    /// <summary>Вопрос агента с вариантами: ответ уходит агенту прямо из острова. Вопросов до четырёх, они идут по одному.</summary>
    private Border QuestionCard(AgentPermission p, int more)
    {
        if (_questionFor != p.Id)
        {
            _questionFor = p.Id;
            _questionIndex = 0;
            _answers.Clear();
            _picked.Clear();
        }
        var question = p.Questions[Math.Min(_questionIndex, p.Questions.Count - 1)];
        var head = U.Row(U.H(6, U.Dot(AgentState.Waiting.Color()), U.T(L.F("{0} спрашивает", p.Agent.Name()), 13, weight: FontWeights.SemiBold),
                question.Header.Length > 0 ? U.Muted(question.Header, 11) : null),
            p.Questions.Count > 1 ? U.Muted(L.F("вопрос {0} из {1}", _questionIndex + 1, p.Questions.Count), 11) : null,
            more > 0 ? U.Muted(L.F("ещё {0}", more), 11) : null);
        var text = U.T(question.Question, 12.5, wrap: true);
        text.MaxHeight = 54;
        var options = new StackPanel();
        foreach (var option in question.Options) options.Children.Add(OptionRow(p, question, option));
        var buttons = U.H(8, TerminalButton(p, "Вопрос появится в окне агента: там можно написать свой вариант."),
            question.MultiSelect
                ? U.Btn("Ответить", () => Submit(p, AgentCenter.Joined(question.Options.Select(o => o.Label).Where(_picked.Contains))), "Primary",
                    "Отправить агенту выбранные варианты.").Also(b => b.IsEnabled = _picked.Count > 0)
                : null);
        return WaitingCard(U.V(8, head, text, options, buttons));
    }

    private Border OptionRow(AgentPermission p, AgentQuestion question, AgentQuestion.Option option)
    {
        var on = _picked.Contains(option.Label);
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (question.MultiSelect) left.Children.Add(U.Icon(on ? "" : "", 13, on ? U.Res("Accent") : U.Res("Muted")).Margin(0, 0, 8, 0));
        // Варианты ответа пишет агент: они не переводятся.
        left.Children.Add(new TextBlock { Text = option.Label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = U.Res("Text"), VerticalAlignment = VerticalAlignment.Center });
        if (option.Detail.Length > 0)
            left.Children.Add(new TextBlock { Text = option.Detail, FontSize = 11.5, Foreground = U.Res("Muted"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var row = new Border
        {
            Child = left, Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 0, 4),
            CornerRadius = new CornerRadius(9), Background = on ? U.Res("Selected") : U.Res("Card"),
        };
        if (!on)
        {
            row.MouseEnter += (_, _) => row.Background = U.Res("Hover");
            row.MouseLeave += (_, _) => row.Background = U.Res("Card");
        }
        row.OnClick(() =>
        {
            if (!question.MultiSelect)
            {
                Submit(p, option.Label);
                return;
            }
            if (!_picked.Remove(option.Label)) _picked.Add(option.Label);
            Refresh();
        });
        return row;
    }

    /// <summary>Ответ на текущий вопрос: следующий вопрос или отправка всех ответов агенту.</summary>
    private void Submit(AgentPermission p, string value)
    {
        var question = p.Questions[Math.Min(_questionIndex, p.Questions.Count - 1)];
        _answers[question.Question] = value;
        _picked.Clear();
        if (_questionIndex + 1 < p.Questions.Count)
        {
            _questionIndex++;
            Refresh();
            return;
        }
        S.Agents.Answer(p.Id, new Dictionary<string, string>(_answers));
    }

    /// <summary>План агента (ExitPlanMode): принять из острова или уйти отвечать в терминал.</summary>
    private static Border PlanCard(AgentPermission p, string plan, int more)
    {
        var head = U.Row(U.H(8, U.Dot(AgentState.Waiting.Color()), U.T(L.F("{0} предлагает план", p.Agent.Name()), 13, weight: FontWeights.SemiBold)),
            more > 0 ? U.Muted(L.F("ещё {0}", more), 11) : null);
        var text = new TextBox
        {
            Text = plan, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0), Foreground = U.Hex("#FFD9D9D9"), FontFamily = U.Font("MonoFont"), FontSize = 11.5,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 130, Padding = new Thickness(0),
        };
        var buttons = U.H(8, TerminalButton(p, "Там можно отклонить план или попросить его доработать."),
            U.Btn("Принять план", () => S.Agents.AcceptPlan(p.Id), "Primary", "Агент выйдет из режима планирования и начнёт работу.", "Y", "Enter"));
        return WaitingCard(U.V(8, head, text, buttons));
    }

    private Border SessionRow(AgentSession s)
    {
        var queued = S.Agents.QueuedTasks.GetValueOrDefault(s.Id);
        var detail = queued != null ? L.T("Дальше: ") + queued
            : s.State == SessionState.Working && s.Tool != null ? s.Tool
            : s.State == SessionState.Done && s.Report is { } report ? report.Text()
            : L.T(s.State.Title());
        var detailText = new TextBlock
        {
            Text = detail, FontSize = 11, Foreground = U.Res("Muted"), FontFamily = U.Font("MonoFont"), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var text = U.V(1, U.T(s.Project, 13, weight: FontWeights.SemiBold), detailText);
        // Справа: сколько агент работает над текущим заданием, секунды идут сами.
        var time = s.State == SessionState.Working && s.WorkingSince is { } since
            ? Live(U.T("", 12, weight: FontWeights.SemiBold), t => t.Text = AgentInfo.RunTime(since, DateTimeOffset.UtcNow)) : null;
        var changes = s.State == SessionState.Done && s.Report != null
            ? U.IconBtn("", () => _ = OpenChanges(s.Cwd), "Открыть изменения", size: 26,
                detail: "Все изменения в папке сессии одним файлом: что агент добавил и убрал.")
            : null;
        Button? next = null;
        if (NextTask.Supported(s.Agent) && (s.State == SessionState.Working || queued != null))
        {
            next = U.IconBtn(queued != null ? "" : "", () =>
            {
                if (queued != null && _editingNext != s.Id) S.Agents.CancelTask(s.Id);
                else
                {
                    _editingNext = _editingNext == s.Id ? null : s.Id;
                    _next.Text = queued ?? "";
                }
                Invalidate();
                Refresh();
                if (_editingNext == s.Id) _next.Dispatcher.BeginInvoke(() => _next.Focus());
            }, queued != null ? "Убрать задание из очереди" : "Следующее задание", size: 26,
                detail: "Задание уйдёт агенту, когда он закончит: Visor передаст его в ответе хука, и Claude Code продолжит работу.");
        }
        var jump = U.IconBtn("", () =>
        {
            if (TerminalJump.Focus(s)) return;
            _missing = s.Id;
            Refresh();
            var reset = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            reset.Tick += (_, _) =>
            {
                reset.Stop();
                _missing = null;
                Refresh();
            };
            reset.Start();
        }, "Перейти к агенту", size: 26, detail: "Вывести вперёд окно терминала или редактора с этой сессией.");
        var name = U.Muted(_missing == s.Id ? L.T("окно не найдено") : s.Agent.Name(), 11);
        var row = U.Row(U.H(10, U.Dot(s.State.ToAgentState().Color()), text), time, changes, next, name, jump);
        if (_editingNext != s.Id) return U.ListRow(row);
        var field = U.Reuse(_next);
        field.Height = 28;
        _saveNext = () =>
        {
            S.Agents.QueueTask(_next.Text, s.Id);
            _editingNext = null;
            // Фокус уходит из поля, иначе страница не перестроится (пока в поле пишут, она не трогается).
            System.Windows.Input.Keyboard.ClearFocus();
            Invalidate();
            Refresh();
        };
        var editor = U.Row(field, U.Btn("В очередь", () => _saveNext(), "Primary", "Задание уйдёт агенту, когда он закончит.").Also(b => b.Height = 28));
        return U.ListRow(U.V(6, row, editor.Margin(0, 0, 4, 6)));
    }

    /// <summary>«Открыть изменения»: полный diff папки (вместе с новыми файлами) открывается программой для .diff.</summary>
    private static async Task OpenChanges(string cwd)
    {
        var diff = await AgentReports.Changes(cwd);
        if (diff == null)
        {
            S.Say(L.T("Изменений в папке сессии нет."));
            return;
        }
        var name = Path.GetFileName(cwd.TrimEnd('\\', '/'));
        var path = Path.Combine(Path.GetTempPath(), $"Visor {(name.Length == 0 ? "changes" : name)}.diff");
        try { await File.WriteAllTextAsync(path, diff); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        U.Open(path);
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

    /// <summary>Карточка «Расход» (UsageCard на Mac): токены и примерная цена за сегодня и 7 дней, по агентам и сессиям.</summary>
    private static Border UsageCard()
    {
        var reload = U.IconBtn("", () => _ = S.RefreshUsage(), "Обновить расход", size: 22,
            detail: "Перечитать журналы Claude Code и Codex на этом компьютере.").Also(b => b.IsEnabled = !S.UsageLoading);
        var rows = new List<UIElement?> { U.Row(U.Title("Расход"), reload) };
        if (S.Usage is { } usage)
        {
            rows.Add(UsageRow(usage.Today, true));
            rows.Add(UsageRow(usage.Week, true));
            if (usage.Agents.Count > 0)
            {
                rows.Add(new Border { Height = 1, Background = U.Res("Hairline") });
                rows.AddRange(usage.Agents.Select(l => UsageRow(l, false)));
            }
            if (usage.Sessions.Count > 0)
            {
                rows.Add(new Border { Height = 1, Background = U.Res("Hairline") });
                rows.AddRange(usage.Sessions.Select(l => UsageRow(l, false)));
            }
            rows.Add(U.Muted("Цена примерная, по тарифам API Anthropic. Для Codex только токены.", 10, wrap: true));
        }
        else rows.Add(U.Muted(S.UsageLoading ? "Читаю журналы…" : "Нет данных", 11));
        return U.Flat(U.V(6, rows.ToArray()));
    }

    private static DockPanel UsageRow(UsageLine line, bool bold) => U.Row(
        U.T(line.Title, 11, weight: bold ? FontWeights.SemiBold : FontWeights.Normal),
        U.Muted(UsageStats.TokensText(line.Tokens), 10.5),
        U.T(UsageStats.CostText(line.Cost), 11, weight: bold ? FontWeights.SemiBold : FontWeights.Normal));

    private StackPanel LimitBlock(LimitRow row)
    {
        var agent = row.Agent;
        var block = new List<UIElement?>
        {
            U.Row(U.H(6, U.Dot(agent.Color(), 7), U.T(agent.Name(), 12, weight: FontWeights.SemiBold)),
                row.Usage is { } dated ? Live(U.Muted("", 10), t => t.Text = L.T(PlanStyle.Age(Current(agent, dated).Updated, DateTimeOffset.UtcNow) ?? "")) : null),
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
        if (row.Note != null) block.Add(U.Muted(L.T(row.Note), 11.5, wrap: true));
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
            reset.Text = L.T(PlanStyle.Reset(w.ResetsAt, now));
        });
        return U.V(3, U.Row(U.T(title, 11.5), percent), bar, reset);
    }
}
