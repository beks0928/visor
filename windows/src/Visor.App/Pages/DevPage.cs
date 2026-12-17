using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Dev»: нагрузка компьютера и что греет; модули со страницы «+»: локальные серверы на портах,
/// PR с проверками CI на GitHub, деплои Vercel. Цифры нагрузки обновляются на месте, страница не перестраивается.</summary>
internal sealed class DevPage : Page
{
    private DevSub _sub = Enum.TryParse<DevSub>(S.Defaults.String("dev.sub"), out var s) ? s : DevSub.System;
    private List<ListeningPort> _ports = [];
    private List<PullRequest>? _pulls;
    private List<Deployment>? _deployments;
    private string? _error;
    private bool _loading;
    private int _ticks;
    private int _revision;
    private int? _confirmStop;
    private readonly PasswordBox _token = U.Secret("Токен");

    /// <summary>«Система» всегда, остальные разделы — включённые модули.</summary>
    private static List<DevSub> Subs => IslandModules.DevSubs(S.Prefs.EnabledModules);

    public override void Shown()
    {
        if (!Subs.Contains(_sub)) _sub = DevSub.System;
        Load();
        Changed();
    }

    public override void Tick()
    {
        if (_sub != DevSub.System) return;
        if (_ticks++ % 3 == 0) S.Machine.SampleProcesses();
        S.Machine.Sample();
        Refresh();
    }

    public override bool Run(IslandCommand command)
    {
        if (command is not (IslandCommand.SubPrev or IslandCommand.SubNext)) return false;
        Switch(KeyRouter.Cycle(Subs, _sub, command == IslandCommand.SubNext ? 1 : -1));
        return true;
    }

    private void Switch(DevSub sub)
    {
        _sub = sub;
        _error = null;
        S.Defaults.Set("dev.sub", sub.ToString());
        Load();
        Changed();
    }

    /// <summary>Данные или раздел изменились: страницу нужно собрать заново.</summary>
    private void Changed()
    {
        _revision++;
        Refresh();
    }

    private void Load()
    {
        switch (_sub)
        {
            case DevSub.System:
                S.Machine.Sample();
                S.Machine.SampleProcesses();
                break;
            case DevSub.Ports:
                _ = LoadPorts();
                break;
            case DevSub.GitHub when _pulls == null:
                _ = LoadPulls();
                break;
            case DevSub.Vercel when _deployments == null:
                _ = LoadDeployments();
                break;
        }
    }

    private async Task LoadPorts()
    {
        _loading = true;
        var text = await SystemInfo.Netstat();
        _ports = DevApi.ParsePorts(text, SystemInfo.ProcessName);
        _loading = false;
        Changed();
    }

    private async Task LoadPulls()
    {
        if (S.Secrets.Get("dev-github") is not { } token) return;
        _loading = true;
        Changed();
        try { _pulls = await DevApi.FetchPulls(S.Http, token); _error = null; }
        catch (DevApi.TokenFailure) { _error = "GitHub не принял токен. Вставьте новый."; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { _error = "Нет связи с GitHub."; }
        _loading = false;
        Changed();
    }

    private async Task LoadDeployments()
    {
        if (S.Secrets.Get("dev-vercel") is not { } token) return;
        _loading = true;
        Changed();
        try { _deployments = await DevApi.FetchDeployments(S.Http, token); _error = null; }
        catch (DevApi.TokenFailure) { _error = "Vercel не принял токен. Вставьте новый."; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { _error = "Нет связи с Vercel."; }
        _loading = false;
        Changed();
    }

    private string Shape()
    {
        var m = S.Machine.Last;
        return $"{_sub}|{_revision}|{string.Join(',', Subs)}|{m == null}|{m?.Battery != null}|{S.Awake.Active}|{S.Awake.Until}|{S.Machine.Hot.Count}";
    }

    public override void Refresh()
    {
        if (!Subs.Contains(_sub)) _sub = DevSub.System;
        Sync(Shape(), Build);
    }

    private void Build()
    {
        var subs = Subs;
        UIElement body = _sub switch
        {
            DevSub.System => SystemView(),
            DevSub.Ports => PortsView(),
            DevSub.GitHub => ServiceView("dev-github", "GitHub", "Токен с правом чтения репозиториев: github.com → Settings → Developer settings → Personal access tokens.",
                "https://github.com/settings/tokens", _pulls, () => { _pulls = null; _ = LoadPulls(); Changed(); }, PullRows),
            _ => ServiceView("dev-vercel", "Vercel", "Токен: vercel.com → Account Settings → Tokens.",
                "https://vercel.com/account/tokens", _deployments, () => { _deployments = null; _ = LoadDeployments(); Changed(); }, DeployRows),
        };
        // Без модулей раздел один: переключатель не нужен, вместо него строка о том, где включить остальные.
        UIElement head = subs.Count > 1
            ? U.Segments(subs, _sub, d => d.Title(), Switch)
            : U.Muted("Порты, GitHub и Vercel включаются на странице «+» (клавиша =).", 11.5).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center);
        Host.Content = U.TopFill(head, body, 12);
    }

    private UIElement SystemView()
    {
        if (S.Machine.Last == null) return U.Muted("Замеряю…");
        static double Gb(ulong bytes) => bytes / 1024.0 / 1024 / 1024;
        var cards = U.V(10,
            Meter("Процессор", m => (m.Cpu, $"{Math.Round(m.Cpu)} %", false)),
            Meter("Память", m => (m.MemoryTotal > 0 ? 100.0 * m.MemoryUsed / m.MemoryTotal : 0, L.T($"{Num.Ru(Gb(m.MemoryUsed), 1)} из {Num.Ru(Gb(m.MemoryTotal), 1)} ГБ"), false)),
            S.Machine.Last.Battery != null
                ? Meter("Заряд", m => m.Battery is { } b
                    ? (b, $"{b} %" + (m.Charging ? " · заряжается" : m.OnPower ? " · от сети" : m.MinutesLeft is { } left ? L.T($" · ещё {left / 60} ч {left % 60} мин") : ""), b < 20 && !m.OnPower)
                    : (0, "—", false))
                : null,
            S.Awake.Active ? U.Card(U.Row(U.T(S.Awake.Until is { } u ? L.F("Не засыпает до {0}", u.ToLocalTime().ToString("HH:mm")) : L.T("Не засыпает"), 12.5),
                U.Btn("Выключить", S.Awake.Disable, tip: "Компьютер снова будет засыпать как обычно.")), 10) : null);
        var list = new StackPanel();
        list.Children.Add(U.Title("Что греет").Margin(0, 0, 0, 6));
        for (var i = 0; i < S.Machine.Hot.Count; i++)
        {
            var index = i;
            var name = U.T("", 12.5);
            var cpu = U.Muted("", 11.5);
            var memory = U.Muted("", 11.5);
            Live(name, _ =>
            {
                if (index >= S.Machine.Hot.Count) return;
                var p = S.Machine.Hot[index];
                name.Text = p.Name;
                cpu.Text = $"{Num.Ru(p.Cpu, 1)} %";
                memory.Text = L.T($"{p.Memory / 1024 / 1024} МБ");
            });
            var row = U.ListRow(U.Row(name, cpu, memory), 34);
            row.Margin = new Thickness(0, 0, 0, 5);
            list.Children.Add(row);
        }
        return U.Columns(cards, U.Scroll(list), 330, 14);
    }

    /// <summary>Карточка с полосой. Значение читается заново при каждом обновлении, сама карточка остаётся.</summary>
    private Border Meter(string title, Func<SystemSnapshot, (double Pct, string Text, bool Alarm)> read)
    {
        var text = U.T("", 12);
        var bar = U.Bar(0, U.Res("Text"));
        Live(bar, _ =>
        {
            if (S.Machine.Last is not { } m) return;
            var (pct, label, alarm) = read(m);
            text.Text = label;
            U.SetBar(bar, pct, alarm || pct >= 90 ? U.Res("Error") : pct >= 70 ? U.Res("Waiting") : U.Hex("#FFFFFFFF"));
        });
        return U.Card(U.V(6, U.Row(U.T(title, 12.5, weight: FontWeights.SemiBold), text), bar), 12);
    }

    private UIElement PortsView()
    {
        var head = U.Row(U.Muted(_loading ? "Ищу серверы…" : "Программы, которые слушают порты (кроме системных)", 12),
            U.IconBtn("", () => _ = LoadPorts(), "Обновить", detail: "Заново спросить у Windows, кто слушает порты."));
        var list = new StackPanel();
        if (_ports.Count == 0 && !_loading) list.Children.Add(U.Muted("Локальных серверов нет.", 12).Margin(4, 6, 0, 0));
        foreach (var p in _ports)
        {
            // Сервер слушает не только этот компьютер: его видно из сети.
            var exposed = p.Address is not ("127.0.0.1" or "[::1]" or "::1" or "localhost");
            var confirming = _confirmStop == p.Pid;
            var row = U.ListRow(U.Row(U.H(10, U.T(p.Port.ToString(), 14, weight: FontWeights.SemiBold), U.V(0, U.T(p.Process, 12.5), U.Muted($"PID {p.Pid} · {p.Address}", 10.5)),
                    exposed ? U.T("виден в сети", 11, U.Res("Waiting")) : null),
                U.Btn("Открыть", () => U.Open($"http://localhost:{p.Port}"), tip: L.T($"Открыть http://localhost:{p.Port} в браузере.")),
                U.Btn(confirming ? "Точно остановить?" : "Остановить", () =>
                {
                    // Первое нажатие спрашивает, второе завершает процесс.
                    if (!confirming)
                    {
                        _confirmStop = p.Pid;
                        Changed();
                        return;
                    }
                    _confirmStop = null;
                    SystemInfo.Kill(p.Pid);
                    _ = LoadPorts();
                }, "Danger", "Завершить процесс и его дочерние процессы. Нужно нажать дважды.")), 46);
            row.Margin = new Thickness(0, 0, 0, 6);
            list.Children.Add(row);
        }
        return U.TopFill(head, U.Scroll(list), 8);
    }

    private UIElement ServiceView<T>(string account, string title, string hint, string page, List<T>? items, Action reload, Func<List<T>, UIElement> rows)
    {
        if (S.Secrets.Get(account) == null)
        {
            _token.Password = "";
            return U.Card(U.V(10, U.T(L.T($"Токен {title}"), 14, weight: FontWeights.SemiBold), U.Muted(L.T(hint) + " " + L.T("Токен хранится зашифрованным в вашей учётной записи Windows."), 12, wrap: true),
                U.H(8, U.Reuse(_token).Width(320), U.Btn("Сохранить", () =>
                {
                    if (_token.Password.Trim().Length == 0) return;
                    S.Secrets.Set(account, _token.Password.Trim());
                    reload();
                }, "Primary", "Токен шифруется и остаётся на этом компьютере."),
                U.Btn("Создать токен", () => U.Open(page), tip: L.T($"Откроется страница токенов {title} в браузере.")))), 16);
        }
        var head = U.Row(U.Muted(_loading ? "Загружаю…" : _error ?? "", 12),
            U.IconBtn("", reload, "Обновить", detail: L.T($"Загрузить данные {title} заново.")),
            U.Btn("Убрать токен", () =>
            {
                S.Secrets.Delete(account);
                Changed();
            }, "Flat", L.T($"Удалить сохранённый токен {title} с этого компьютера.")));
        return U.TopFill(head, items == null ? U.Muted("") : rows(items), 8);
    }

    private static UIElement PullRows(List<PullRequest> pulls)
    {
        var list = new StackPanel();
        if (pulls.Count == 0) list.Children.Add(U.Muted("Открытых PR нет.", 12));
        foreach (var pr in pulls)
        {
            var (color, text) = pr.CI switch
            {
                CIState.Success => (AgentState.Done.Color(), "проверки прошли"),
                CIState.Failure => (AgentState.Error.Color(), "проверки упали"),
                CIState.Pending => (AgentState.Waiting.Color(), "проверки идут"),
                _ => ("#FF737373", "без проверок"),
            };
            var row = U.ListRow(U.Row(U.H(10, U.Dot(color), U.V(0, U.T($"#{pr.Number} {pr.Title}", 12.5), U.Muted($"{pr.Repo} · {text}", 10.5)))), 42);
            row.Margin = new Thickness(0, 0, 0, 6);
            list.Children.Add(row.OnClick(() => U.Open(pr.Url)).Hint("Открыть PR", "Страница запроса на GitHub."));
        }
        return U.Scroll(list);
    }

    private static UIElement DeployRows(List<Deployment> deployments)
    {
        var list = new StackPanel();
        if (deployments.Count == 0) list.Children.Add(U.Muted("Деплоев нет.", 12));
        foreach (var d in deployments)
        {
            var (color, text) = d.State switch
            {
                DeployState.Ready => (AgentState.Done.Color(), "готов"),
                DeployState.Error => (AgentState.Error.Color(), "ошибка"),
                DeployState.Building or DeployState.Queued => (AgentState.Working.Color(), "собирается"),
                DeployState.Canceled => ("#FF737373", "отменён"),
                _ => ("#FF737373", "—"),
            };
            var row = U.ListRow(U.Row(U.H(10, U.Dot(color), U.V(0, U.T(d.Name, 12.5), U.Muted($"{text} · {d.Created.ToLocalTime().ToString("d MMM, HH:mm", L.Culture)}", 10.5)))), 42);
            row.Margin = new Thickness(0, 0, 0, 6);
            list.Children.Add(row.OnClick(() => U.Open(d.Url)).Hint("Открыть деплой", "Страница деплоя на Vercel."));
        }
        return U.Scroll(list);
    }
}
