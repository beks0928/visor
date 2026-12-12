// l10n: язык выбирается в коде (L.Russian), английские строки рядом с русскими.
namespace Visor.Core;

/// <summary>Следующее задание агенту, как NextTask на Mac: пока агент занят, задание пишется в острове, а когда он закончит,
/// уходит ему. На Mac Visor впечатывает его во вкладку Terminal или iTerm2; у терминалов Windows такого входа нет,
/// поэтому задание уходит в ответе хука Stop: Claude Code не останавливается и получает текст как указание.</summary>
public static class NextTask
{
    /// <summary>Одна строка, не длиннее 2000 знаков.</summary>
    public static string Clean(string text)
    {
        var flat = string.Join(' ', text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return flat.Length > 2000 ? flat[..2000] : flat;
    }

    /// <summary>Текст для Claude Code: из него видно, что это новое задание от человека, а не жалоба хука.</summary>
    public static string Reason(string task) => (L.Russian ? "Следующее задание от пользователя (из очереди Visor): " : "Next task from the user (queued in Visor): ") + task;

    /// <summary>Очередь есть только у Claude Code: его хук Stop умеет продолжить работу.</summary>
    public static bool Supported(AgentKind agent) => agent == AgentKind.Claude;

    public static string SentText(string project) => L.Russian ? $"Следующее задание отправлено · {project}" : $"Next task sent · {project}";
}
