using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;

namespace SixSeven.Host;

/// <summary>How the three buttons of a window look: thin signs on the bar, raised boxes, small shiny squares, glass that hangs from the upper edge, or three lights.</summary>
internal enum WindowForm { Plain, Boxes, Gel, Joined, Lights }

internal enum WindowDeed { Minimize, Maximize, Restore, Close }

/// <summary>A button of the window, drawn as the theme has it. All of its place can be pressed, for the drawn part is small in some themes.</summary>
internal sealed class WindowButton : ButtonBase
{
    public static readonly DependencyProperty DeedProperty = DependencyProperty.Register(nameof(Deed), typeof(WindowDeed), typeof(WindowButton), new FrameworkPropertyMetadata(WindowDeed.Minimize, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public WindowDeed Deed { get => (WindowDeed)GetValue(DeedProperty); set => SetValue(DeedProperty, value); }

    /// <summary>The colours of the three lights.</summary>
    internal static readonly Color Red = Grounds.Rgb(0xF4584D), Yellow = Grounds.Rgb(0xF6BB3C), Green = Grounds.Rgb(0x3BC24C);

    public WindowButton()
    {
        (Focusable, OverridesDefaultStyle) = (false, true);
        WindowChrome.SetIsHitTestVisibleInChrome(this, true);
        Looks.Follow(this, _ => { InvalidateMeasure(); InvalidateVisual(); });
        // While it was not seen another window may have come to the front.
        IsVisibleChanged += (_, _) => InvalidateVisual();
    }

    internal static WindowForm Form => Looks.Named("WinForm") is WindowForm form ? form : WindowForm.Plain;

    private static double Grow(double size) => Math.Round(size * Looks.Scale);

    /// <summary>How wide the button is, and how much room it leaves before it.</summary>
    private (double Width, double Before) Room => Form switch
    {
        WindowForm.Boxes => Looks.Size("Bevel") > 1 && Looks.Size("BevelThin") > 1 ? (Grow(22), 1) : (Grow(18), Deed == WindowDeed.Close ? 2 : 0),
        WindowForm.Gel => (Grow(21), 2),
        WindowForm.Joined => (Grow(Deed == WindowDeed.Close ? 44 : 28), 0),
        WindowForm.Lights => (Grow(20), 0),
        _ => (Grow(45), 0)
    };

    protected override Size MeasureOverride(Size constraint) => new(Room.Width + Room.Before, Grow(21));
    protected override void OnMouseEnter(System.Windows.Input.MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }
    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }
    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) { base.OnIsPressedChanged(e); InvalidateVisual(); }

    protected override void OnRender(DrawingContext d)
    {
        d.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        var (width, before) = Room;
        var high = ActualHeight;
        var (isClose, isOver, isDown) = (Deed == WindowDeed.Close, IsMouseOver, IsMouseOver && IsPressed);
        var part = isClose ? "WinClose" : "WinButton";
        Brush Of(string name) => Looks.Of(this, name) as Brush ?? Brushes.Transparent;
        var ground = Of(part + (isDown ? "Down" : isOver ? "Over" : ""));
        var ink = Of("On" + part + (isClose && isOver ? "Over" : ""));
        switch (Form)
        {
            case WindowForm.Boxes:
            {
                var tall = Math.Min(Math.Round(width * 0.89), high - 4);
                var at = new Rect(before, Math.Floor((high - tall) / 2), width, tall);
                Box(d, at, ground, isDown);
                Sign(d, at with { X = at.X + (isDown ? 1 : 0), Y = at.Y + (isDown ? 1 : 0) }, ink, Math.Round(width * 0.5), 2);
                break;
            }
            case WindowForm.Gel:
            {
                var side = Math.Min(width, high - 4);
                var at = new Rect(before, Math.Floor((high - side) / 2), side, side);
                d.DrawRoundedRectangle(ground, null, at, 3, 3);
                var light = new Pen(Of(part + "Edge"), 1);
                d.DrawRoundedRectangle(null, light, Rect.Inflate(at, -0.5, -0.5), 3, 3);
                // The light falls on it from above on the left.
                d.DrawRoundedRectangle(new LinearGradientBrush(Grounds.Light(isDown ? 0 : 0.45), Grounds.Light(0), 90), null, new(at.X + 2, at.Y + 2, side - 4, Math.Round(side * 0.4)), 2, 2);
                Sign(d, at, ink, Math.Round(side * 0.5), 2);
                break;
            }
            case WindowForm.Joined:
            {
                var at = new Rect(0, 0, width, Math.Min(Grow(20), high - 2));
                var (left, right) = (Deed == WindowDeed.Minimize ? 4.0 : 0, isClose ? 4.0 : 0);
                d.DrawGeometry(ground, null, Hanging(at, left, right));
                d.DrawGeometry(null, new Pen(Of(part + "Edge"), 1), Hanging(new(at.X + (left > 0 ? 0.5 : -0.5), -1, at.Width - (left > 0 ? 1 : 0), at.Height + 0.5), left, right));
                d.DrawGeometry(null, new Pen(Of("Glow"), 1), Hanging(new(at.X + (left > 0 ? 1.5 : 0.5), -1, at.Width - (left > 0 ? 3 : 2), at.Height - 0.5), Math.Max(0, left - 1), Math.Max(0, right - 1)));
                Sign(d, at, ink, Grow(10), 2);
                break;
            }
            case WindowForm.Lights:
                Light(d, new(before + width / 2, Math.Round(high / 2)), isDown);
                break;
            default:
                d.DrawRectangle(ground, null, new(RenderSize));
                Sign(d, new(RenderSize), ink, Grow(10), 1);
                break;
        }
    }

    /// <summary>A box with the bevel of the theme.</summary>
    private void Box(DrawingContext d, Rect at, Brush ground, bool isDown)
    {
        d.DrawRectangle(ground, null, at);
        var edges = Looks.Of(this, "Edges") as Edges;
        if (edges == null) return;
        void Frame(Brush? upper, Brush? lower, double inside)
        {
            var r = Rect.Inflate(at, -inside, -inside);
            d.DrawRectangle(upper, null, new(r.X, r.Y, r.Width, 1));
            d.DrawRectangle(upper, null, new(r.X, r.Y, 1, r.Height));
            d.DrawRectangle(lower, null, new(r.X, r.Bottom - 1, r.Width, 1));
            d.DrawRectangle(lower, null, new(r.Right - 1, r.Y, 1, r.Height));
        }
        var hasDark = edges.Dark is SolidColorBrush { Color.A: > 0 };
        if (isDown)
        {
            Frame(hasDark ? edges.Dark : edges.Shade, edges.Light, 0);
            Frame(edges.Shade, null, 1);
        }
        else
        {
            Frame(edges.Light, hasDark ? edges.Dark : edges.Shade, 0);
            Frame(hasDark ? null : edges.Light, edges.Shade, 1);
        }
    }

    /// <summary>One of the three lights. They show their signs while the mouse is near them, and have no colour while another window is used.</summary>
    private void Light(DrawingContext d, Point at, bool isDown)
    {
        var isNear = VisualParent is UIElement { IsMouseOver: true };
        var isActive = isNear || Window.GetWindow(this) is not { IsActive: false };
        var isDark = Looks.IsDark;
        var color = !isActive ? isDark ? Grounds.Rgb(0x55555C) : Grounds.Rgb(0xCDCDD2) : Deed switch { WindowDeed.Close => Red, WindowDeed.Minimize => Yellow, _ => Green };
        if (isDown) color = Grounds.Lit(color, -0.22);
        var r = Math.Round(12 * Looks.Scale) / 2;
        if (Looks.Named("HasGel") is true)
        {
            // A ball of glass that is set into the bar, with a thin light below it. It is dark at its rim, a window is seen in it right below that, and the light that went through it gathers at the bottom.
            var (glass, glow) = !isActive ? (Grounds.Rgb(0xDADADA), Grounds.Rgb(0xF8F8F8)) : Deed switch
            {
                WindowDeed.Close => (Grounds.Rgb(0xFE5145), Grounds.Rgb(0xFFC8C2)),
                WindowDeed.Minimize => (Grounds.Rgb(0xF7BA47), Grounds.Rgb(0xFFF8BC)),
                _ => (Grounds.Rgb(0x8DD25F), Grounds.Rgb(0xEAFACA))
            };
            if (isDown) (glass, glow) = (Grounds.Lit(glass, -0.2), Grounds.Lit(glow, -0.2));
            LinearGradientBrush Down(params (double At, Color Color)[] way) => new(new([.. way.Select(w => new GradientStop(w.Color, w.At))]), 90);
            RadialGradientBrush Round(params (double At, Color Color)[] way) => new(new([.. way.Select(w => new GradientStop(w.Color, w.At))]));
            var (dark, less) = (Grounds.Lit(glass, -0.5), isActive ? 0 : 0.2);
            d.DrawEllipse(null, new Pen(new SolidColorBrush(Grounds.Light(0.42)), 1), new(at.X, at.Y + 0.9), r - 0.4, r - 0.4);
            d.DrawEllipse(Down((0, Grounds.Lit(glass, -0.12)), (0.4, glass), (0.6, glass), (1, Skin.Mix(glass, glow, 0.55))), null, at, r - 0.5, r - 0.5);
            d.DrawEllipse(Round((0.5, Grounds.Thin(dark, 0)), (0.75, Grounds.Thin(dark, 0.16 - less / 2)), (1, Grounds.Thin(dark, 0.7 - 2 * less))), null, at, r - 0.5, r - 0.5);
            d.DrawEllipse(Round((0, glow), (0.4, Grounds.Thin(glow, 0.75)), (1, Grounds.Thin(glow, 0))), null, new(at.X, at.Y + r * 0.52), r * 0.68, r * 0.5);
            d.DrawEllipse(Down((0, Grounds.Light(0.95)), (1, Grounds.Light(0.3))), null, new(at.X, at.Y - r * 0.58), r * 0.44, r * 0.2);
            d.DrawEllipse(null, new Pen(Down((0, Grounds.Lit(glass, -0.6 + less)), (0.5, Grounds.Lit(glass, -0.42 + less)), (1, Skin.Mix(Grounds.Lit(glass, -0.34 + less), glow, 0.25))), 1), at, r - 0.5, r - 0.5);
        }
        else d.DrawEllipse(new SolidColorBrush(color), new Pen(new SolidColorBrush(Color.FromArgb(isDark ? (byte)0x30 : (byte)0x22, 0, 0, 0)), 0.5), at, r, r);
        if (!isNear) return;
        var pen = new Pen(new SolidColorBrush(Grounds.Shade(0.55)), 1.3 * Looks.Scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var s = r * 0.42;
        if (Deed == WindowDeed.Close)
        {
            d.DrawLine(pen, new(at.X - s, at.Y - s), new(at.X + s, at.Y + s));
            d.DrawLine(pen, new(at.X + s, at.Y - s), new(at.X - s, at.Y + s));
            return;
        }
        s *= 1.25;
        d.DrawLine(pen, new(at.X - s, at.Y), new(at.X + s, at.Y));
        if (Deed == WindowDeed.Maximize) d.DrawLine(pen, new(at.X, at.Y - s), new(at.X, at.Y + s));
    }

    /// <summary>A line, a box, two boxes or a cross, in the middle of a place.</summary>
    private void Sign(DrawingContext d, Rect at, Brush ink, double size, double thick)
    {
        var (x, y) = (Math.Round(at.X + (at.Width - size) / 2), Math.Round(at.Y + (at.Height - size) / 2));
        void Frame(double left, double top, double wide, double high)
        {
            d.DrawRectangle(ink, null, new(left, top, wide, thick));
            d.DrawRectangle(ink, null, new(left, top + thick, 1, high - thick));
            d.DrawRectangle(ink, null, new(left + wide - 1, top + thick, 1, high - thick));
            d.DrawRectangle(ink, null, new(left + 1, top + high - 1, wide - 2, 1));
        }
        switch (Deed)
        {
            case WindowDeed.Minimize:
                if (thick > 1) d.DrawRectangle(ink, null, new(x, y + size - thick, Math.Round(size * 0.7), thick));
                else d.DrawRectangle(ink, null, new(x, Math.Round(at.Y + at.Height / 2), size, 1));
                break;
            case WindowDeed.Maximize: Frame(x, y, size, size); break;
            case WindowDeed.Restore:
                var small = Math.Round(size * 0.7);
                var off = size - small;
                // Of the one behind only the part is seen that the other leaves.
                d.DrawRectangle(ink, null, new(x + off, y, small, thick));
                d.DrawRectangle(ink, null, new(x + size - 1, y + thick, 1, small - thick));
                d.DrawRectangle(ink, null, new(x + small, y + small - 1, off - 1, 1));
                d.DrawRectangle(ink, null, new(x + off, y + thick, 1, Math.Max(0, off - thick)));
                Frame(x, y + off, small, small);
                break;
            default:
                var pen = new Pen(ink, thick > 1 ? 1.9 : 1.15);
                var half = thick > 1 ? 0.8 : 0.4;
                d.DrawLine(pen, new(x + half, y + half), new(x + size - half, y + size - half));
                d.DrawLine(pen, new(x + size - half, y + half), new(x + half, y + size - half));
                break;
        }
    }

    /// <summary>A box that hangs down from the edge of the window, with round corners below.</summary>
    private static StreamGeometry Hanging(Rect at, double left, double right)
    {
        var g = new StreamGeometry();
        using (var to = g.Open())
        {
            to.BeginFigure(at.TopLeft, true, true);
            to.LineTo(at.TopRight, true, false);
            to.LineTo(new(at.Right, at.Bottom - right), true, false);
            if (right > 0) to.ArcTo(new(at.Right - right, at.Bottom), new(right, right), 0, false, SweepDirection.Clockwise, true, false);
            to.LineTo(new(at.Left + left, at.Bottom), true, false);
            if (left > 0) to.ArcTo(new(at.Left, at.Bottom - left), new(left, left), 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
