using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Visor.Core;

namespace Visor.App;

/// <summary>Вкладка «Dev»: нагрузка компьютера и что греет, локальные серверы на портах, PR с проверками CI на GitHub, деплои Vercel.</summary>
internal sealed class DevPage : Page
{
    private DevSub _sub = Enum.TryParse<DevSub>(S.Defaults.String("dev.sub"), out var s) ? s : DevSub.System;
    private List<ListeningPort> _ports = [];
    private List<PullRequest>? _pulls;
    private List<Deployment>? _deployments;
    private string? _error;
    private bool _loading;
    private int _ticks;
    private readonly PasswordBox _token = U.Secret("Токен");

    public override void Shown()
    {
        Load();
        Refresh();
    }

    public override void Tick()
    {
        if (_sub != DevSub.System) return;
        if (_ticks++ % 3 == 0) S.Machine.SampleProcesses();
        S.Machine.Sample();
        Refresh();
    }

    public override bool Key(Key key)
    {
        if (key is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down)) return false;
        var all = Enum.GetValues<DevSub>();
        Switch(all[(Array.IndexOf(all, _sub) + (key == System.Windows.Input.Key.Down ? 1 : all.Length - 1)) % all.Length]);
        return true;
    }

    private void Switch(DevSub sub)
    {
        _sub = sub;
        _error = null;
        S.Defaults.Set("dev.sub", sub.ToString());
        Load();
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
        Refresh();
    }

    private async Task LoadPulls()
    {
        if (S.Secrets.Get("dev-github") is not { } token) return;
        _loading = true;
        Refresh();
        try { _pulls = await DevApi.FetchPulls(S.Http, token); _error = null; }
        catch (DevApi.TokenFailure) { _error = "GitHub не принял токен. Вставьте новый."; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { _error = "Нет связи с GitHub."; }
        _loading = false;
        Refresh();
    }

    private async Task LoadDeployments()
    {
        if (S.Secrets.Get("dev-vercel") is not { } token) return;
        _loading = true;
        Refresh();
        try { _deployments = await DevApi.FetchDeployments(S.Http, token); _error = null; }
        catch (DevApi.TokenFailure) { _error = "Vercel не принял токен. Вставьте новый."; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { _error = "Нет связи с Vercel."; }
        _loading = false;
        Refresh();
    }

    public override void Refresh()
    {
        var subs = U.Segments(Enum.GetValues<DevSub>(), _sub, d => d.Title(), Switch);
        UIElement body = _sub switch
        {
            DevSub.System => SystemView(),
            DevSub.Ports => PortsView(),
            DevSub.GitHub => ServiceView("dev-github", "GitHub", "Токен с правом чтения репозиториев: github.com → Settings → Developer settings → Personal access tokens.",
                "https://github.com/settings/tokens", _pulls, () => { _pulls = null; _ = LoadPulls(); }, PullRows),
            _ => ServiceView("dev-vercel", "Vercel", "Токен: vercel.com → Account Settings → Tokens.",
                "https://vercel.com/account/tokens", _deployments, () => { _deployments = null; _ = LoadDeployments(); }, DeployRows),
        };
        Host.Content = U.TopFill(subs, body, 12);
    }

    private static UIElement SystemView()
    {
        var m = S.Machine.Last;
        if (m == null) return U.Muted("Замеряю…");
        double gb(ulong bytes) => bytes / 1024.0 / 1024 / 1024;
        var memPct = m.MemoryTotal > 0 ? 100.0 * m.MemoryUsed / m.MemoryTotal : 0;
        var cards = U.V(10,
            Meter("Процессор", m.Cpu, $"{Math.Round(m.Cpu)} %"),
            Meter("Память", memPct, $"{Num.Ru(gb(m.MemoryUsed), 1)} из {Num.Ru(gb(m.MemoryTotal), 1)} ГБ"),
            m.Battery is { } b
                ? Meter("Заряд", b, $"{b} %" + (m.Charging ? " · заряжается" : m.OnPower ? " · от сети" : m.MinutesLeft is { } left ? $" · ещё {left / 60} ч {left % 60} мин" : ""), b < 20 && !m.OnPower)
                : null,
            S.Awake.Active ? U.Card(U.Row(U.T("Не засыпает" + (S.Awake.Until is { } u ? $" до {u.ToLocalTime():HH:mm}" : ""), 12.5), U.Btn("Выключить", S.Awake.Disable)), 10) : null);
        var list = new StackPanel();
        list.Children.Add(U.Title("Что греет").Margin(0, 0, 0, 6));
        foreach (var p in S.Machine.Hot)
        {
            var row = U.ListRow(U.Row(U.T(p.Name, 12.5), U.Muted($"{Num.Ru(p.Cpu, 1)} %", 11.5), U.Muted($"{p.Memory / 1024 / 1024} МБ", 11.5)), 34);
            row.Margin = new Thickness(0, 0, 0, 5);
            list.Children.Add(row);
        }
        return U.Columns(cards, U.Scroll(list), 330, 14);
    }

    private static Border Meter(string title, double pct, string text, bool alarm = false) => U.Card(U.V(6,
        U.Row(U.T(title, 12.5, weight: FontWeights.Medium), U.T(text, 12)),
        U.Bar(pct, alarm || pct >= 90 ? U.Res("Error") : pct >= 70 ? U.Res("Waiting") : U.Hex("#FFFFFFFF"))), 12);

    private UIElement PortsView()
    {
        var head = U.Row(U.Muted(_loading ? "Ищу серверы…" : "Программы, которые слушают порты (кроме системных)", 12), U.IconBtn("", () => _ = LoadPorts(), "Обновить"));
        var list = new StackPanel();
        if (_ports.Count == 0 && !_loading) list.Children.Add(U.Muted("Локальных серверов нет.", 12).Margin(4, 6, 0, 0));
        foreach (var p in _ports)
        {
            var row = U.ListRow(U.Row(U.H(10, U.T(p.Port.ToString(), 14, weight: FontWeights.SemiBold), U.V(0, U.T(p.Process, 12.5), U.Muted($"PID {p.Pid} · {p.Address}", 10.5))),
                U.Btn("Открыть", () => U.Open($"http://localhost:{p.Port}")),
                U.Btn("Остановить", () =>
                {
                    SystemInfo.Kill(p.Pid);
                    _ = LoadPorts();
                }, "Danger", "Завершить процесс и его дочерние процессы")), 46);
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
            return U.Card(U.V(10, U.T($"Токен {title}", 14, weight: FontWeights.SemiBold), U.Muted(hint + " Токен хранится зашифрованным в вашей учётной записи Windows.", 12, wrap: true),
                U.H(8, U.Reuse(_token).Width(320), U.Btn("Сохранить", () =>
                {
                    if (_token.Password.Trim().Length == 0) return;
                    S.Secrets.Set(account, _token.Password.Trim());
                    reload();
                }, "Primary"), U.Btn("Создать токен", () => U.Open(page)))), 16);
        }
        var head = U.Row(U.Muted(_loading ? "Загружаю…" : _error ?? "", 12),
            U.IconBtn("", reload, "Обновить"),
            U.Btn("Убрать токен", () =>
            {
                S.Secrets.Delete(account);
                Refresh();
            }, "Flat"));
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
            list.Children.Add(row.OnClick(() => U.Open(pr.Url)));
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
            var row = U.ListRow(U.Row(U.H(10, U.Dot(color), U.V(0, U.T(d.Name, 12.5), U.Muted($"{text} · {d.Created.ToLocalTime():d MMM, HH:mm}", 10.5)))), 42);
            row.Margin = new Thickness(0, 0, 0, 6);
            list.Children.Add(row.OnClick(() => U.Open(d.Url)));
        }
        return U.Scroll(list);
    }
}
