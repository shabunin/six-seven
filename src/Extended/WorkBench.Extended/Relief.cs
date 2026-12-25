using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>The outline of a <see cref="Relief"/>.</summary>
public enum ReliefForm { Box, Round, Diamond }

/// <summary>
/// A frame around one element that is flat, rounded, bevelled or shiny, as the theme has it. The theme gives the bevel, the light
/// and the shadow; who uses the frame only says what is raised, what is sunken and what is neither now.
/// </summary>
public class Relief : Decorator
{
    static Relief() => SnapsToDevicePixelsProperty.OverrideMetadata(typeof(Relief), new FrameworkPropertyMetadata(true));

    public Relief() => SetResourceReference(EdgesProperty, Looks.Key("Edges"));

    private static DependencyProperty Add<T>(string name, T usual, FrameworkPropertyMetadataOptions what) => DependencyProperty.Register(name, typeof(T), typeof(Relief), new FrameworkPropertyMetadata(usual, what));
    private const FrameworkPropertyMetadataOptions Draws = FrameworkPropertyMetadataOptions.AffectsRender, Measures = FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty BackgroundProperty = Panel.BackgroundProperty.AddOwner(typeof(Relief), new FrameworkPropertyMetadata(null, Draws));
    public static readonly DependencyProperty BorderBrushProperty = Border.BorderBrushProperty.AddOwner(typeof(Relief), new FrameworkPropertyMetadata(null, Draws));
    public static readonly DependencyProperty BorderThicknessProperty = Border.BorderThicknessProperty.AddOwner(typeof(Relief), new FrameworkPropertyMetadata(new Thickness(1), Measures));
    public static readonly DependencyProperty CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner(typeof(Relief), new FrameworkPropertyMetadata(new CornerRadius(0), Draws));
    public static readonly DependencyProperty PaddingProperty = Border.PaddingProperty.AddOwner(typeof(Relief), new FrameworkPropertyMetadata(new Thickness(0), Measures));
    public static readonly DependencyProperty EdgesProperty = Add<Edges?>("Edges", null, Measures);
    public static readonly DependencyProperty BevelProperty = Add("Bevel", double.NaN, Measures);
    public static readonly DependencyProperty CastProperty = Add<Brush?>("Cast", null, Draws);
    public static readonly DependencyProperty CastSizeProperty = Add("CastSize", double.NaN, Draws);
    public static readonly DependencyProperty InnerProperty = Add<Brush?>("Inner", null, Draws);
    public static readonly DependencyProperty IsSunkenProperty = Add("IsSunken", false, Draws);
    public static readonly DependencyProperty IsPlainProperty = Add("IsPlain", false, Draws);
    public static readonly DependencyProperty IsLitProperty = Add("IsLit", false, Draws);
    public static readonly DependencyProperty IsMainProperty = Add("IsMain", false, Draws);
    public static readonly DependencyProperty IsOpenBelowProperty = Add("IsOpenBelow", false, Draws);
    public static readonly DependencyProperty IsFloatingProperty = Add("IsFloating", false, Draws);
    public static readonly DependencyProperty CutsCornersProperty = Add("CutsCorners", false, FrameworkPropertyMetadataOptions.AffectsArrange);
    public static readonly DependencyProperty FormProperty = Add("Form", ReliefForm.Box, Draws);

    /// <summary>What it is filled with.</summary>
    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    /// <summary>The line around it where the theme has no bevel.</summary>
    public Brush? BorderBrush { get => (Brush?)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public Thickness BorderThickness { get => (Thickness)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }
    /// <summary>How deep, bright and shaded it is. It comes from the theme.</summary>
    public Edges? Edges { get => (Edges?)GetValue(EdgesProperty); set => SetValue(EdgesProperty, value); }
    /// <summary>Another bevel than the theme has for all, or not a number for the same.</summary>
    public double Bevel { get => (double)GetValue(BevelProperty); set => SetValue(BevelProperty, value); }
    /// <summary>What its shadow is made of, or null for the same as everywhere.</summary>
    public Brush? Cast { get => (Brush?)GetValue(CastProperty); set => SetValue(CastProperty, value); }
    /// <summary>A shadow of another size than the theme has for all, or not a number for the same.</summary>
    public double CastSize { get => (double)GetValue(CastSizeProperty); set => SetValue(CastSizeProperty, value); }
    /// <summary>A ring of two pixels inside of its line. Some themes show with it what the mouse points at, and what Enter presses.</summary>
    public Brush? Inner { get => (Brush?)GetValue(InnerProperty); set => SetValue(InnerProperty, value); }
    /// <summary>It lies deeper than what is around it: a field, or a button that is pressed.</summary>
    public bool IsSunken { get => (bool)GetValue(IsSunkenProperty); set => SetValue(IsSunkenProperty, value); }
    /// <summary>It is neither raised nor sunken now, and only keeps the room for it: a button of a toolbar that nobody points at.</summary>
    public bool IsPlain { get => (bool)GetValue(IsPlainProperty); set => SetValue(IsPlainProperty, value); }
    /// <summary>It has the keyboard.</summary>
    public bool IsLit { get => (bool)GetValue(IsLitProperty); set => SetValue(IsLitProperty, value); }
    /// <summary>Enter presses it now.</summary>
    public bool IsMain { get => (bool)GetValue(IsMainProperty); set => SetValue(IsMainProperty, value); }
    /// <summary>It has no lower edge, for it stands on something: the tab of the page that is seen.</summary>
    public bool IsOpenBelow { get => (bool)GetValue(IsOpenBelowProperty); set => SetValue(IsOpenBelowProperty, value); }
    /// <summary>It lies over the window: a menu, or a list that opens. Its shadow goes further than that of a button.</summary>
    public bool IsFloating { get => (bool)GetValue(IsFloatingProperty); set => SetValue(IsFloatingProperty, value); }
    /// <summary>What is inside of it ends at its round corners too: the parts of one long button.</summary>
    public bool CutsCorners { get => (bool)GetValue(CutsCornersProperty); set => SetValue(CutsCornersProperty, value); }
    public ReliefForm Form { get => (ReliefForm)GetValue(FormProperty); set => SetValue(FormProperty, value); }

    private static readonly Edges Flat = new();
    private Edges Now => Edges ?? Flat;
    private double Depth => double.IsNaN(Bevel) ? Now.Bevel : Bevel;

    private Thickness Around
    {
        get
        {
            var (depth, line, room) = (Depth, BorderThickness, Padding);
            // A bevel goes around on all sides. Of a bar with one line it takes the room above and below alone.
            if (depth > 0 && line != default) line = IsBar(line) ? new Thickness(0, depth, 0, depth) : new Thickness(depth);
            return new(line.Left + room.Left, line.Top + room.Top, line.Right + room.Right, line.Bottom + room.Bottom);
        }
    }

    /// <summary>It goes from one side to the other, with a line above or below.</summary>
    private static bool IsBar(Thickness line) => line.Left == 0 && line.Right == 0;

    protected override Size MeasureOverride(Size constraint)
    {
        var a = Around;
        var (x, y) = (a.Left + a.Right, a.Top + a.Bottom);
        if (Child == null) return new(x, y);
        Child.Measure(new(Math.Max(0, constraint.Width - x), Math.Max(0, constraint.Height - y)));
        return new(Child.DesiredSize.Width + x, Child.DesiredSize.Height + y);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var a = Around;
        Cut(new(-a.Left, -a.Top, size.Width, size.Height));
        Child?.Arrange(new(a.Left, a.Top, Math.Max(0, size.Width - a.Left - a.Right), Math.Max(0, size.Height - a.Top - a.Bottom)));
        return size;
    }

    private (UIElement Of, Rect At, CornerRadius By)? _cut;

    /// <summary>Gives the element inside the corners of the frame. A new cut makes it arrange itself again, so it gets one only when there is something to change.</summary>
    private void Cut(Rect at)
    {
        (UIElement, Rect, CornerRadius)? cut = CutsCorners && Child is { } child ? (child, at, CornerRadius) : null;
        if (cut == _cut) return;
        _cut?.Of.ClearValue(ClipProperty);
        _cut = cut;
        if (cut != null) Child!.Clip = Rounded(at, CornerRadius, 0, null);
    }

    protected override void OnRender(DrawingContext d)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        if (w <= 0 || h <= 0) return;
        var now = Now;
        if (Looks.InCells) { DrawInCells(d, w, h); return; }
        if (Form != ReliefForm.Box) { DrawForm(d, w, h); return; }
        var line = BorderThickness;
        if (Depth > 0 && line != default) { DrawBevel(d, w, h, IsBar(line)); return; }
        var r = CornerRadius;
        var all = new Rect(0, 0, w, h);
        // Only what has an edge gets light and shadow.
        var hasEdge = line != default && IsSeen(BorderBrush);
        var isAround = line.Left > 0 && line.Top > 0 && line.Right > 0 && (line.Bottom > 0 || IsOpenBelow);
        var isRaised = hasEdge && !IsPlain && !IsSunken;
        var cast = !double.IsNaN(CastSize) ? CastSize : IsFloating ? now.FloatCastSize : now.CastSize;
        var shade = Cast ?? (IsFloating ? now.FloatCast : now.Cast);
        if (isRaised && isAround && cast > 0 && IsSeen(shade)) DrawCast(d, all, r, cast, shade!);
        if (IsOpenBelow) line.Bottom = 0;
        var inside = new Rect(line.Left, line.Top, Math.Max(0, w - line.Left - line.Right), Math.Max(0, h - line.Top - line.Bottom));
        var less = Math.Max(line.Left, line.Top);
        if (r == default)
        {
            if (Background != null) d.DrawRectangle(Background, null, all);
            DrawLight(d, inside, r, less, hasEdge, isRaised, isAround);
            DrawInner(d, inside, r, less);
            // A way of colours goes down the whole edge, and not down each of its four lines.
            if (hasEdge && isAround && BorderBrush is GradientBrush) d.DrawGeometry(BorderBrush, null, Rounded(all, r, 0, inside));
            else if (hasEdge)
            {
                var tall = Math.Max(0, h - line.Top - line.Bottom);
                if (line.Top > 0) d.DrawRectangle(BorderBrush, null, new(0, 0, w, Math.Min(h, line.Top)));
                if (line.Bottom > 0) d.DrawRectangle(BorderBrush, null, new(0, Math.Max(0, h - line.Bottom), w, Math.Min(h, line.Bottom)));
                if (line.Left > 0 && tall > 0) d.DrawRectangle(BorderBrush, null, new(0, line.Top, Math.Min(w, line.Left), tall));
                if (line.Right > 0 && tall > 0) d.DrawRectangle(BorderBrush, null, new(Math.Max(0, w - line.Right), line.Top, Math.Min(w, line.Right), tall));
            }
        }
        else if (!hasEdge)
        {
            var (place, by) = BorderBrush == null ? (all, 0) : (inside, less);
            if (Background != null) d.DrawGeometry(Background, null, Rounded(place, r, by, null));
            DrawInner(d, place, r, by);
        }
        else
        {
            if (Background != null) d.DrawGeometry(Background, null, Rounded(inside, r, less, null));
            DrawLight(d, inside, r, less, hasEdge, isRaised, isAround);
            DrawInner(d, inside, r, less);
            d.DrawGeometry(BorderBrush, null, Rounded(all, r, 0, inside, less));
        }
        // The shine is seen outside of the frame, as far as nothing cuts it off.
        if (IsLit && IsSeen(now.Ring)) d.DrawGeometry(now.Ring, null, Rounded(Rect.Inflate(all, 2.5, 2.5), More(r, 2.5), 0, all));
    }

    /// <summary>
    /// A point of the screen is a letter here. So the frame is a line, which has no room around one row, and only what is inside of
    /// it gets the ground.
    /// </summary>
    private void DrawInCells(DrawingContext d, double w, double h)
    {
        var line = BorderThickness;
        if (IsOpenBelow) line.Bottom = 0;
        if (Form != ReliefForm.Box) { d.DrawEllipse(Background, BorderBrush == null || line.Left <= 0 ? null : new Pen(BorderBrush, line.Left), new(w / 2, h / 2), Math.Max(0, (w - line.Left) / 2), Math.Max(0, (h - line.Left) / 2)); return; }
        if (IsSeen(BorderBrush) && line != default)
        {
            if (line.Left > 0 && line.Left == line.Top && line.Top == line.Right && line.Right == line.Bottom) d.DrawRectangle(null, new Pen(BorderBrush, line.Left), new(line.Left / 2, line.Left / 2, Math.Max(0, w - line.Left), Math.Max(0, h - line.Left)));
            else
            {
                if (line.Left > 0) d.DrawLine(new Pen(BorderBrush, line.Left), new(line.Left / 2, 0), new(line.Left / 2, h));
                if (line.Right > 0) d.DrawLine(new Pen(BorderBrush, line.Right), new(w - line.Right / 2, 0), new(w - line.Right / 2, h));
                if (line.Top > 0) d.DrawLine(new Pen(BorderBrush, line.Top), new(0, line.Top / 2), new(w, line.Top / 2));
                if (line.Bottom > 0) d.DrawLine(new Pen(BorderBrush, line.Bottom), new(0, h - line.Bottom / 2), new(w, h - line.Bottom / 2));
            }
        }
        if (Background != null && w > line.Left + line.Right && h > line.Top + line.Bottom) d.DrawRectangle(Background, null, new(line.Left, line.Top, w - line.Left - line.Right, h - line.Top - line.Bottom));
    }

    private static bool IsSeen(Brush? b) => b is not (null or SolidColorBrush { Color.A: 0 });
    private static CornerRadius More(CornerRadius r, double by) => new(r.TopLeft + by, r.TopRight + by, r.BottomRight + by, r.BottomLeft + by);

    /// <summary>What the light does inside of the edges.</summary>
    private void DrawLight(DrawingContext d, Rect inside, CornerRadius r, double less, bool hasEdge, bool isRaised, bool isAround)
    {
        if (IsPlain || inside.Width <= 2 || inside.Height <= 2) return;
        var (glow, dip) = (Now.Glow, Now.Dip);
        if (IsSunken)
        {
            if (hasEdge && isAround && IsSeen(dip)) d.DrawGeometry(dip, null, Rounded(inside, r, less, null));
        }
        else if (isRaised && IsSeen(glow))
        {
            if (isAround) d.DrawGeometry(glow, null, Rounded(inside, r, less, Rect.Inflate(inside, -1, -1), less + 1));
            else d.DrawRectangle(glow, null, new(inside.Left, inside.Top, inside.Width, 1));
        }
    }

    private void DrawInner(DrawingContext d, Rect inside, CornerRadius r, double less)
    {
        if (IsPlain || !IsSeen(Inner) || inside.Width <= 6 || inside.Height <= 6) return;
        d.DrawGeometry(Inner, null, Rounded(inside, r, less, Rect.Inflate(inside, -2, -2), less + 2));
    }

    /// <summary>A soft shadow out of a few rings, darkest at the frame. It lies outside only, for the frame may let light through.</summary>
    private void DrawCast(DrawingContext d, Rect all, CornerRadius r, double size, Brush cast)
    {
        var rings = (int)Math.Min(8, Math.Max(1, Math.Ceiling(size)));
        for (var i = rings; i > 0; i--)
        {
            var far = size * i / rings;
            // The light comes from above: the shadow is longest below, and there is little of it above. Nothing of the ring may lie inside of the frame.
            var (side, top) = (far * 0.7, all.Top - Math.Max(0, far * 0.7 - size * 0.4));
            var ring = new Rect(all.Left - side, top, all.Width + 2 * side, (IsOpenBelow ? all.Bottom : all.Bottom + far + size * 0.4) - top);
            d.DrawGeometry(cast, null, Rounded(ring, More(r, far), 0, all, 0, r));
        }
    }

    private void DrawBevel(DrawingContext d, double w, double h, bool isBar)
    {
        d.DrawRectangle(Background, null, new(0, 0, w, h));
        // With no brush for its edge it has none: a field that can only be read.
        if (IsPlain || BorderBrush == null) return;
        var now = Now;
        var b = Math.Min(Depth, Math.Min(w, h) / 2);
        DrawInner(d, new(b, b, w - 2 * b, IsOpenBelow ? h - b : h - 2 * b), default, 0);
        if (isBar)
        {
            // A bar is as wide as its place, so nobody sees its ends.
            d.DrawRectangle(IsSunken ? now.Shade : now.Light, null, new(0, 0, w, b));
            d.DrawRectangle(IsSunken ? now.Floor ?? now.Light : now.Shade, null, new(0, h - b, w, b));
            return;
        }
        var o = 0.0;
        if (IsMain && IsSeen(now.Rim) && w > 4 && h > 4)
        {
            d.DrawGeometry(now.Rim, null, Rounded(new(0, 0, w, h), default, 0, new Rect(1, 1, w - 2, h - 2)));
            o = 1;
        }
        // The two sides that are in the light, and the two in the shade, from one depth to another.
        void Upper(Brush? with, double from, double to)
        {
            (from, to) = (from + o, to + o);
            var end = IsOpenBelow ? h : h - to;
            d.DrawGeometry(with, null, Shape((from, from), (w - from, from), (w - to, to), (to, to), (to, end), (from, IsOpenBelow ? h : h - from)));
        }
        void Lower(Brush? with, double from, double to)
        {
            (from, to) = (from + o, to + o);
            if (IsOpenBelow) d.DrawGeometry(with, null, Shape((w - from, from), (w - from, h), (w - to, h), (w - to, to)));
            else d.DrawGeometry(with, null, Shape((w - from, h - from), (from, h - from), (to, h - to), (w - to, h - to), (w - to, to), (w - from, from)));
        }
        if (!IsSeen(now.Dark) || b < 2)
        {
            Upper(IsSunken ? now.Shade : now.Light, 0, b);
            Lower(IsSunken ? now.Floor ?? now.Light : now.Shade, 0, b);
            return;
        }
        if (IsSunken)
        {
            Upper(now.Shade, 0, 1);
            Upper(now.Dark, 1, b);
            Lower(now.Floor ?? now.Light, 0, 1);
            return;
        }
        Upper(now.Light, 0, 1);
        Lower(now.Dark, 0, 1);
        Lower(now.Shade, 1, b);
    }

    private void DrawForm(DrawingContext d, double w, double h)
    {
        var (now, depth) = (Now, Depth);
        var (x, y) = (w / 2, h / 2);
        if (Form == ReliefForm.Round)
        {
            if (depth > 0)
            {
                // Half of the ring is in the shade and half in the light, parted from one corner to the other.
                var across = new Point(x + x * 0.7071, y - y * 0.7071);
                var under = new Point(x - x * 0.7071, y + y * 0.7071);
                var isTwice = IsSeen(now.Dark) && depth >= 2;
                d.DrawEllipse(Background, null, new(x, y), x, y);
                Arc(d, IsSunken ? now.Shade : now.Light, across, under, x, y, false, 0.5);
                Arc(d, IsSunken ? now.Floor ?? now.Light : isTwice ? now.Dark : now.Shade, across, under, x, y, true, 0.5);
                if (isTwice) Arc(d, IsSunken ? now.Dark : now.Shade, across, under, x, y, !IsSunken, 1.5);
                return;
            }
            var t = BorderThickness.Left;
            d.DrawEllipse(Background, BorderBrush == null || t <= 0 ? null : new Pen(BorderBrush, t), new(x, y), x - t / 2, y - t / 2);
            if (IsSeen(Inner) && Math.Min(x, y) > t + 2) d.DrawEllipse(null, new Pen(Inner, 2), new(x, y), x - t - 1, y - t - 1);
            return;
        }
        var b = Math.Max(1, depth) * 1.2;
        d.DrawGeometry(Background, null, Shape((x, 0), (w, y), (x, h), (0, y)));
        d.DrawGeometry(IsSunken ? now.Shade : now.Light, null, Shape((0, y), (x, 0), (w, y), (w - b, y), (x, b), (b, y)));
        d.DrawGeometry(IsSunken ? now.Light : now.Shade, null, Shape((w, y), (x, h), (0, y), (b, y), (x, h - b), (w - b, y)));
    }

    /// <summary>Half of a circle as a thin line, so far inside of it.</summary>
    private static void Arc(DrawingContext d, Brush? with, Point from, Point to, double x, double y, bool isLower, double inside)
    {
        if (with == null || x <= inside || y <= inside) return;
        var (a, b) = (1 - inside / x, 1 - inside / y);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new(x + (from.X - x) * a, y + (from.Y - y) * b), false, false);
            c.ArcTo(new(x + (to.X - x) * a, y + (to.Y - y) * b), new(x - inside, y - inside), 0, false, isLower ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
        }
        g.Freeze();
        d.DrawGeometry(null, new Pen(with, 1), g);
    }

    private static StreamGeometry Shape((double X, double Y) from, params (double X, double Y)[] to)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new(from.X, from.Y), true, true);
            foreach (var (x, y) in to) c.LineTo(new(x, y), false, false);
        }
        g.Freeze();
        return g;
    }

    /// <summary>A box with round corners, and with a hole in it for the line around something.</summary>
    private static StreamGeometry Rounded(Rect at, CornerRadius r, double less, Rect? hole, double lessInside = 0, CornerRadius? ofHole = null)
    {
        var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var to = g.Open())
        {
            Figure(to, at, r, less);
            if (hole is { } h) Figure(to, h, ofHole ?? r, lessInside);
        }
        g.Freeze();
        return g;
    }

    private static void Figure(StreamGeometryContext to, Rect at, CornerRadius r, double less)
    {
        double Of(double radius) => Math.Max(0, Math.Min(radius - less, Math.Min(at.Width, at.Height) / 2));
        var (a, b, c, d) = (Of(r.TopLeft), Of(r.TopRight), Of(r.BottomRight), Of(r.BottomLeft));
        void Corner(double x, double y, double radius) { if (radius > 0) to.ArcTo(new(x, y), new(radius, radius), 0, false, SweepDirection.Clockwise, false, false); }
        to.BeginFigure(new(at.Left + a, at.Top), true, true);
        to.LineTo(new(at.Right - b, at.Top), false, false);
        Corner(at.Right, at.Top + b, b);
        to.LineTo(new(at.Right, at.Bottom - c), false, false);
        Corner(at.Right - c, at.Bottom, c);
        to.LineTo(new(at.Left + d, at.Bottom), false, false);
        Corner(at.Left, at.Bottom - d, d);
        to.LineTo(new(at.Left, at.Top + a), false, false);
        Corner(at.Left + a, at.Top, a);
    }
}
