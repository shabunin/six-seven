using System.Drawing;
using System.Windows.Data;
using System.Windows.Media;

namespace System.Windows.Forms
{
    using Color = System.Drawing.Color;
    using DashStyle = System.Drawing.Drawing2D.DashStyle;
    using Pen = System.Drawing.Pen;
    using Point = System.Drawing.Point;
    using Size = System.Drawing.Size;
    using SolidBrush = System.Drawing.SolidBrush;
    using SystemColors = System.Drawing.SystemColors;
    using W = System.Windows.Controls;

    // What an app draws itself in a list, and what helps it.

    public class DrawItemEventArgs(Graphics graphics, Font? font, Rectangle rect, int index, DrawItemState state, Color foreColor, Color backColor) : EventArgs, IDisposable
    {
        public DrawItemEventArgs(Graphics graphics, Font? font, Rectangle rect, int index, DrawItemState state) : this(graphics, font, rect, index, state, SystemColors.WindowText, SystemColors.Window) { }
        private bool IsSelected => (state & DrawItemState.Selected) != 0;
        public Graphics Graphics => graphics;
        public Font? Font => font;
        public Rectangle Bounds => rect;
        public int Index => index;
        public DrawItemState State => state;
        public Color ForeColor => IsSelected ? SystemColors.HighlightText : foreColor;
        public Color BackColor => IsSelected ? SystemColors.Highlight : backColor;
        public virtual void DrawBackground() { using var b = new SolidBrush(BackColor); graphics.FillRectangle(b, rect); }
        public virtual void DrawFocusRectangle() { if ((state & (DrawItemState.Focus | DrawItemState.NoFocusRect)) == DrawItemState.Focus) ControlPaint.DrawFocusRectangle(graphics, rect, ForeColor, BackColor); }
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }
    public class MeasureItemEventArgs(Graphics graphics, int index, int itemHeight) : EventArgs
    {
        public MeasureItemEventArgs(Graphics graphics, int index) : this(graphics, index, 0) { }
        public Graphics Graphics => graphics;
        public int Index => index;
        public int ItemHeight { get; set; } = itemHeight;
        public int ItemWidth { get; set; }
    }
    public delegate void DrawItemEventHandler(object? sender, DrawItemEventArgs e);
    public delegate void MeasureItemEventHandler(object? sender, MeasureItemEventArgs e);

    /// <summary>A list whose app draws the things in it.</summary>
    internal interface IDrawsItems
    {
        int HeightOf(int index);
        void Draw(Graphics g, Rectangle bounds, int index, DrawItemState state);
    }

    /// <summary>A place in such a list. It still says its text, for those who look for one.</summary>
    internal sealed record ItemToDraw(IDrawsItems Of, int Index, string Text) { public override string ToString() => Text; }

    /// <summary>Shows what the app has drawn for a place in a list.</summary>
    internal sealed class DrawnItem : FrameworkElement
    {
        public static readonly DependencyProperty IsLitProperty = DependencyProperty.Register(nameof(IsLit), typeof(bool), typeof(DrawnItem), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public static DataTemplate Template => field ??= new() { VisualTree = new(typeof(DrawnItem)) };
        public bool IsLit => (bool)GetValue(IsLitProperty)!;
        /// <summary>It stands in the closed box, not in the list.</summary>
        private bool _isInBox = true;

        public DrawnItem()
        {
            DataContextChanged += (_, _) => { InvalidateMeasure(); InvalidateVisual(); };
            Loaded += (_, _) =>
            {
                for (DependencyObject? o = this; o != null; o = VisualTreeHelper.GetParent(o))
                {
                    if (o is not W.ListBoxItem i) continue;
                    // The app draws the whole row, up to its edges.
                    (_isInBox, i.Padding, i.HorizontalContentAlignment) = (false, default, System.Windows.HorizontalAlignment.Stretch);
                    SetBinding(IsLitProperty, new Binding(i is W.ComboBoxItem ? nameof(W.ComboBoxItem.IsHighlighted) : nameof(i.IsSelected)) { Source = i });
                    InvalidateVisual();
                    break;
                }
            };
        }
        protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize) =>
            new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, DataContext is ItemToDraw i ? Math.Min(i.Of.HeightOf(i.Index), availableSize.Height) : 0);
        protected override void OnRender(DrawingContext drawingContext)
        {
            if (DataContext is not ItemToDraw i || ActualWidth < 1 || ActualHeight < 1) return;
            using var image = new Bitmap((int)Math.Ceiling(ActualWidth), (int)Math.Ceiling(ActualHeight));
            using (var g = Graphics.FromImage(image)) i.Of.Draw(g, new(default, image.Size), i.Index, (_isInBox ? DrawItemState.ComboBoxEdit : 0) | (IsLit ? DrawItemState.Selected | DrawItemState.Focus : 0) | (IsEnabled ? 0 : DrawItemState.Disabled));
            drawingContext.DrawImage(Looks.Of(image), new(0, 0, image.Width, image.Height));
        }
        /// <summary>The app wants to draw all of them again.</summary>
        public static void Again(DependencyObject below)
        {
            if (below is DrawnItem d) d.InvalidateVisual();
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(below); i++) Again(VisualTreeHelper.GetChild(below, i)!);
        }
    }

    public sealed class ControlPaint
    {
        private ControlPaint() { }
        public static void DrawFocusRectangle(Graphics graphics, Rectangle rectangle) => DrawFocusRectangle(graphics, rectangle, SystemColors.ControlText, SystemColors.Control);
        public static void DrawFocusRectangle(Graphics graphics, Rectangle rectangle, Color foreColor, Color backColor) => DrawBorder(graphics, rectangle, foreColor, ButtonBorderStyle.Dotted);
        public static void DrawBorder(Graphics graphics, Rectangle bounds, Color color, ButtonBorderStyle style)
        {
            if (style == ButtonBorderStyle.None || bounds.Width < 1 || bounds.Height < 1) return;
            using var pen = new Pen(color) { DashStyle = style switch { ButtonBorderStyle.Dotted => DashStyle.Dot, ButtonBorderStyle.Dashed => DashStyle.Dash, _ => DashStyle.Solid } };
            graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        }
    }

    /// <summary>Draws and measures a text in a given place.</summary>
    public sealed class TextRenderer
    {
        private TextRenderer() { }
        public static void DrawText(IDeviceContext dc, string? text, Font? font, Point pt, Color foreColor) => DrawText(dc, text, font, pt, foreColor, Color.Empty, TextFormatFlags.Default);
        public static void DrawText(IDeviceContext dc, string? text, Font? font, Point pt, Color foreColor, TextFormatFlags flags) => DrawText(dc, text, font, pt, foreColor, Color.Empty, flags);
        public static void DrawText(IDeviceContext dc, string? text, Font? font, Point pt, Color foreColor, Color backColor, TextFormatFlags flags) => DrawText(dc, text, font, new Rectangle(pt, MeasureText(text, font)), foreColor, backColor, flags | TextFormatFlags.NoClipping);
        public static void DrawText(IDeviceContext dc, string? text, Font? font, Rectangle bounds, Color foreColor) => DrawText(dc, text, font, bounds, foreColor, Color.Empty, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        public static void DrawText(IDeviceContext dc, string? text, Font? font, Rectangle bounds, Color foreColor, TextFormatFlags flags) => DrawText(dc, text, font, bounds, foreColor, Color.Empty, flags);
        public static void DrawText(IDeviceContext dc, string? text, Font? font, Rectangle bounds, Color foreColor, Color backColor, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text)) return;
            var g = dc as Graphics ?? throw new ArgumentException("A text is drawn on Graphics only.", nameof(dc));
            using var how = How(flags);
            if (backColor is { IsEmpty: false, A: > 0 }) { using var behind = new SolidBrush(backColor); g.FillRectangle(behind, bounds); }
            using var brush = new SolidBrush(foreColor);
            g.DrawString(text, font ?? Control.DefaultFont, brush, bounds, how);
        }
        public static Size MeasureText(string? text, Font? font) => MeasureText(text, font, new(int.MaxValue, int.MaxValue), TextFormatFlags.Default);
        public static Size MeasureText(string? text, Font? font, Size proposedSize) => MeasureText(text, font, proposedSize, TextFormatFlags.Default);
        public static Size MeasureText(string? text, Font? font, Size proposedSize, TextFormatFlags flags)
        {
            using var on = new Bitmap(1, 1);
            using var g = Graphics.FromImage(on);
            return MeasureText(g, text, font, proposedSize, flags);
        }
        public static Size MeasureText(IDeviceContext dc, string? text, Font? font) => MeasureText(dc, text, font, new(int.MaxValue, int.MaxValue), TextFormatFlags.Default);
        public static Size MeasureText(IDeviceContext dc, string? text, Font? font, Size proposedSize) => MeasureText(dc, text, font, proposedSize, TextFormatFlags.Default);
        public static Size MeasureText(IDeviceContext dc, string? text, Font? font, Size proposedSize, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text)) return default;
            using var how = How(flags);
            static float Most(int length) => length is <= 0 or > 100_000 ? 100_000 : length;
            return Size.Ceiling((dc as Graphics ?? throw new ArgumentException("A text is measured on Graphics only.", nameof(dc))).MeasureString(text, font ?? Control.DefaultFont, new SizeF(Most(proposedSize.Width), Most(proposedSize.Height)), how));
        }

        private static StringFormat How(TextFormatFlags f)
        {
            static StringAlignment Of(bool center, bool far) => center ? StringAlignment.Center : far ? StringAlignment.Far : StringAlignment.Near;
            bool Has(TextFormatFlags flag) => (f & flag) != 0;
            var how = new StringFormat
            {
                Alignment = Of(Has(TextFormatFlags.HorizontalCenter), Has(TextFormatFlags.Right)),
                LineAlignment = Of(Has(TextFormatFlags.VerticalCenter), Has(TextFormatFlags.Bottom)),
                HotkeyPrefix = Has(TextFormatFlags.NoPrefix) ? System.Drawing.Text.HotkeyPrefix.None : Has(TextFormatFlags.HidePrefix) ? System.Drawing.Text.HotkeyPrefix.Hide : System.Drawing.Text.HotkeyPrefix.Show,
                Trimming = Has(TextFormatFlags.EndEllipsis) ? StringTrimming.EllipsisCharacter : Has(TextFormatFlags.WordEllipsis) ? StringTrimming.EllipsisWord : Has(TextFormatFlags.PathEllipsis) ? StringTrimming.EllipsisPath : StringTrimming.None,
            };
            if (!Has(TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl)) how.FormatFlags |= StringFormatFlags.NoWrap;
            if (Has(TextFormatFlags.NoClipping)) how.FormatFlags |= StringFormatFlags.NoClip;
            if (Has(TextFormatFlags.RightToLeft)) how.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
            return how;
        }
    }
}

namespace System.Windows.Forms.VisualStyles
{
    /// <summary>A part of a control in the look of Windows. Here the look is that of the program, so these are names only.</summary>
    public class VisualStyleElement
    {
        private VisualStyleElement(string className, int part, int state) => (ClassName, Part, State) = (className, part, state);
        public string ClassName { get; }
        public int Part { get; }
        public int State { get; }
        public static VisualStyleElement CreateElement(string className, int part, int state) => new(className, part, state);
        public static class Window { }
        public static class TextBox { }
        public static class ProgressBar { }
        public static class StartPanel { }
        public static class TaskbarClock { }
    }
}
