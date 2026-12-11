namespace Visor.Core;

/// <summary>Подсказка при наведении: название, что делает и какой клавишей (как Hint в Mac-версии).</summary>
public sealed record Hint(string Title, string? Detail = null, IReadOnlyList<string>? Keys = null)
{
    public IReadOnlyList<string> KeyList => Keys ?? [];
}

/// <summary>Правила показа: первая подсказка после короткой паузы, следующие, пока курсор идёт по соседним кнопкам, сразу.</summary>
public static class HintRules
{
    public const int FirstDelayMs = 450;
    public const double WarmSeconds = 0.8;
    public const double Margin = 8;
    public const double Gap = 6;
    public const double DetailWidth = 240;

    public static bool ShowsAtOnce(bool visible, DateTimeOffset lastHidden, DateTimeOffset now) =>
        visible || (now - lastHidden).TotalSeconds < WarmSeconds;

    /// <summary>Пузырёк под кнопкой, по центру; у края острова прижимается внутрь, внизу уходит над кнопку.</summary>
    public static (double X, double Y) Position(double rectX, double rectY, double rectWidth, double rectHeight,
        double bubbleWidth, double bubbleHeight, double boxWidth, double boxHeight)
    {
        var x = Math.Min(Math.Max(Margin, rectX + rectWidth / 2 - bubbleWidth / 2), Math.Max(Margin, boxWidth - bubbleWidth - Margin));
        var y = rectY + rectHeight + Gap;
        if (y + bubbleHeight > boxHeight - Margin) y = rectY - Gap - bubbleHeight;
        return (x, Math.Max(Margin, y));
    }
}

/// <summary>Одно перетаскивание в строке вкладок или в списке (ReorderDrag на Mac). Пока вкладку тянут, порядок не меняется:
/// взятая едет за курсором, соседи сдвигаются на её длину, а порядок записывается один раз при отпускании.</summary>
public sealed class ReorderDrag<T> where T : notnull
{
    private IReadOnlyList<T> _order = [];
    private Dictionary<T, double> _starts = new();
    private int _origin;
    private double _length;
    private bool _active;
    private T? _dragging;

    public bool Active => _active;
    public T? Dragging => _active ? _dragging : default;
    public double Translation { get; private set; }
    public int Target { get; private set; }

    /// <summary>frames: середина и длина каждого элемента вдоль оси.</summary>
    public bool Begin(T item, IReadOnlyList<T> order, IReadOnlyDictionary<T, (double Mid, double Length)> frames, double spacing)
    {
        if (_active || !frames.TryGetValue(item, out var frame)) return false;
        _order = order;
        _starts = frames.ToDictionary(p => p.Key, p => p.Value.Mid);
        _origin = Math.Max(0, IndexOf(item));
        Target = _origin;
        _length = frame.Length + spacing;
        Translation = 0;
        _dragging = item;
        _active = true;
        return true;
    }

    private int IndexOf(T item)
    {
        for (var i = 0; i < _order.Count; i++)
            if (EqualityComparer<T>.Default.Equals(_order[i], item)) return i;
        return -1;
    }

    public void Move(double translation)
    {
        if (!_active || !_starts.TryGetValue(_dragging!, out var start)) return;
        Translation = translation;
        var pointer = start + translation;
        var best = _origin;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < _order.Count; i++)
        {
            var distance = Math.Abs(_starts.GetValueOrDefault(_order[i]) - pointer);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        Target = best;
    }

    /// <summary>На сколько элемент сейчас смещён: взятый едет за курсором, соседи расступаются.</summary>
    public double Shift(T item)
    {
        if (!_active) return 0;
        var index = IndexOf(item);
        if (index < 0) return 0;
        if (EqualityComparer<T>.Default.Equals(item, _dragging!)) return Translation;
        if (_origin < Target && index > _origin && index <= Target) return -_length;
        if (_origin > Target && index >= Target && index < _origin) return _length;
        return 0;
    }

    /// <summary>Что и на чьё место переставить; null, если элемент остался на месте.</summary>
    public (T Item, T Onto)? Finish()
    {
        if (!_active) return null;
        _active = false;
        Translation = 0;
        if (Target < 0 || Target >= _order.Count || Target == _origin) return null;
        return (_dragging!, _order[Target]);
    }

    public void Cancel()
    {
        _active = false;
        Translation = 0;
    }
}
