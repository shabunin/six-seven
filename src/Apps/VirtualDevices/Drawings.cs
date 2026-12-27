using System.Windows;
using System.Windows.Media;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>Small pictures for values of sensors.</summary>
internal static class Signs
{
    private static readonly ImageSource
        Temperature = Icons.Draw("M6.3,9.3 V3.7 A1.7,1.7 0 0 1 9.7,3.7 V9.3 A3.2,3.2 0 1 1 6.3,9.3 Z", "M8,6 V12", "°"),
        Drop = Icons.Draw("M8,1.8 C10.5,5.3 12.6,7.9 12.6,10.2 A4.6,4.4 0 1 1 3.4,10.2 C3.4,7.9 5.5,5.3 8,1.8 Z", "M8,12.4 A2.2,2.2 0 0 0 10.4,10.2", "◊"),
        Sun = Icons.Draw("M8,5 A3,3 0 1 1 7.99,5 Z", "M8,1 V2.8 M8,13.2 V15 M1,8 H2.8 M13.2,8 H15 M3,3 L4.3,4.3 M11.7,11.7 L13,13 M3,13 L4.3,11.7 M11.7,4.3 L13,3", "☼"),
        Wind = Icons.Draw("M1.5,6.2 H9.3 A2,2 0 1 0 7.5,3.3 M1.5,9 H12.3 A2,2 0 1 1 10.5,12", "M3,11.8 H7.5", "≈"),
        Contact = Icons.Draw("M4.6,4.5 H11.4 A3.5,3.5 0 0 1 11.4,11.5 H4.6 A3.5,3.5 0 0 1 4.6,4.5 Z", "M4.6,6.4 A1.6,1.6 0 1 1 4.59,6.4 Z", "◐"),
        Gauge = Icons.Draw("M2.6,12 A6.2,6.2 0 1 1 13.4,12", "M8,9.3 L11,5.6", "◔");

    public static ImageSource Of(DataType t) => (t.Main, t.Sub) switch
    {
        (9, 1 or 2 or 27) or (14, 68) or (1, 100) => Temperature,
        (9, 7 or 26 or 25) => Drop,
        (9, 4 or 22) or (7, 13) => Sun,
        (9, 5 or 28) => Wind,
        (1, _) => Contact,
        _ => Gauge,
    };
}

/// <summary>A small picture of something that is on or down to a certain part, from 0 to 1.</summary>
internal abstract class Sketch : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = Add(nameof(Level), typeof(Sketch), 0);
    private protected static DependencyProperty Add(string name, Type owner, double usual) => DependencyProperty.Register(name, typeof(double), owner, new FrameworkPropertyMetadata(usual, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    private protected Sketch()
    {
        SnapsToDevicePixels = true;
        Looks.Follow(this, _ => InvalidateVisual());
    }

    private protected Brush Ink(string name) => Looks.Of(this, name) as Brush ?? Brushes.Gray;
    // The app can be light in a dark program.
    private protected bool IsDark => Ink("Page") is SolidColorBrush { Color: var c } && c.R + c.G + c.B < 384;
    private protected static readonly Color Light = Color.FromRgb(0xFF, 0xB8, 0x00);
    private protected static Brush Fill(Color c, double strength = 1)
    {
        c.A = (byte)Math.Round(255 * strength);
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

/// <summary>A lamp that shines as brightly as it is dimmed.</summary>
internal sealed class Bulb : Sketch
{
    private static readonly Geometry Glass = Fixed("M5.5,11.5 C5.5,9.5 3.5,8.5 3.5,6 A4.5,4.5 0 1 1 12.5,6 C12.5,8.5 10.5,9.5 10.5,11.5 Z"), Socket = Fixed("M5.8,13 H10.2 M6.6,14.6 H9.4");
    private static Geometry Fixed(string lines) { var g = Geometry.Parse(lines); g.Freeze(); return g; }

    protected override void OnRender(DrawingContext to)
    {
        // Drawn on 16 × 16.
        to.PushTransform(new ScaleTransform(ActualWidth / 16, ActualHeight / 16));
        if (Level > 0) to.DrawEllipse(Fill(Light, 0.12 + 0.18 * Level), null, new(8, 6), 7.4, 7.4);
        var pen = new Pen(Level > 0 && !IsDark ? Fill(Color.FromRgb(0xA8, 0x72, 0x00)) : Level > 0 ? Fill(Light) : Ink("Dim"), 0.9);
        to.DrawGeometry(Level > 0 ? Fill(Light, 0.3 + 0.7 * Level) : null, pen, Glass);
        to.DrawGeometry(null, pen, Socket);
        to.Pop();
    }
}

/// <summary>A window with a blind before it.</summary>
internal sealed class Pane : Sketch
{
    public static readonly DependencyProperty SlatsProperty = Add(nameof(Slats), typeof(Pane), 1);
    /// <summary>How the slats are turned: 0 lets the light through, and 1 is shut.</summary>
    public double Slats { get => (double)GetValue(SlatsProperty); set => SetValue(SlatsProperty, value); }

    protected override void OnRender(DrawingContext to)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        if (w < 4 || h < 4) return;
        to.DrawRectangle(Fill(IsDark ? Color.FromRgb(0x2B, 0x47, 0x5C) : Color.FromRgb(0xCF, 0xE5, 0xF6)), null, new(0, 0, w, h));
        const double Slat = 4;
        var (end, ink) = ((h - 2) * Level, Fill(IsDark ? Color.FromRgb(0x8A, 0x93, 0x9B) : Color.FromRgb(0x7C, 0x86, 0x8F)));
        for (var y = 0.0; y < end; y += Slat) to.DrawRectangle(ink, null, new(1, 1 + y, w - 2, Math.Min(end - y, 1 + (Slat - 1.6) * Slats)));
        // The bar at its lower end.
        if (Level > 0) to.DrawRectangle(ink, null, new(1, Math.Max(1, end - 1), w - 2, 2));
        to.DrawRectangle(null, new(Ink("EdgeStrong"), 1), new(0.5, 0.5, w - 1, h - 1));
    }
}

/// <summary>A thin bar for the brightness of a lamp.</summary>
internal sealed class LevelBar : Sketch
{
    protected override void OnRender(DrawingContext to)
    {
        to.DrawRectangle(Ink("Line"), null, new(0, 0, ActualWidth, ActualHeight));
        if (Level > 0) to.DrawRectangle(Fill(Light), null, new(0, 0, ActualWidth * Level, ActualHeight));
    }
}
