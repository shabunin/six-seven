using System.Windows;
using System.Windows.Media;

namespace GatewayApp;

/// <summary>A picture of the line that the app draws itself: a mark for each lamp, as high as its number. Nobody can read it but with their eyes.</summary>
public sealed class LineChart : FrameworkElement
{
    private Line? _line;

    internal void Of(Line line)
    {
        _line = line;
        line.Changed += InvalidateVisual;
    }

    protected override void OnRender(DrawingContext d)
    {
        d.DrawRectangle(Brushes.WhiteSmoke, new(Brushes.Gray, 1), new(RenderSize));
        var x = 4d;
        foreach (var lamp in _line?.Lamps.OrderBy(l => l.Number) ?? Enumerable.Empty<Lamp>())
        {
            var height = Math.Max(3, lamp.Number / 64d * (ActualHeight - 6));
            d.DrawRectangle(Brushes.SteelBlue, null, new(x, ActualHeight - 3 - height, 6, height));
            x += 9;
        }
    }
}
