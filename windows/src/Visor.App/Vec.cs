using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Visor.Core;

namespace Visor.App;

/// <summary>Рисует значки IconShapes: те же образы, что у значков Mac-версии. Если путь не разобрался, остаётся значок шрифта.</summary>
internal static class Vec
{
    private static readonly Dictionary<string, Geometry?[]> Parsed = new();

    private static Geometry?[] Layers(string name)
    {
        if (Parsed.TryGetValue(name, out var ready)) return ready;
        var layers = IconShapes.All[name].Select(layer =>
        {
            try
            {
                var geometry = Geometry.Parse(layer.Data);
                geometry.Freeze();
                return geometry;
            }
            catch (FormatException) { return null; }
        }).ToArray();
        return Parsed[name] = layers;
    }

    /// <summary>Значок name размером size. fallback — значок шрифта Windows на случай, если нарисовать не вышло.</summary>
    public static FrameworkElement Icon(string name, double size, Brush brush, string? fallback = null)
    {
        if (!IconShapes.Has(name) || Layers(name) is not { } layers || layers.Any(l => l == null))
            return U.Icon(fallback ?? "", size * 0.85, brush);
        var canvas = new Canvas { Width = IconShapes.Grid, Height = IconShapes.Grid };
        var shapes = IconShapes.All[name];
        for (var i = 0; i < layers.Length; i++)
        {
            var path = new Path { Data = layers[i] };
            if (shapes[i].Fill) path.Fill = brush;
            else
            {
                path.Stroke = brush;
                path.StrokeThickness = IconShapes.Stroke;
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
            }
            canvas.Children.Add(path);
        }
        return new Viewbox { Width = size, Height = size, Child = canvas, Stretch = Stretch.Uniform, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    }
}
