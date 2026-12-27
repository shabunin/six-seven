using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>
/// Icons in thin lines, drawn for this program in a square of 16 units. A <see cref="Glyph"/> shows them in the colours of the theme.
/// The names say what they stand for here. Those that end with Light are for the bar at the top of a window.
/// </summary>
public static class Icons
{
    private static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromRgb(57, 70, 84)));
    private static readonly Brush Orange = Frozen(new SolidColorBrush(Color.FromRgb(203, 78, 4)));
    private static readonly Brush Blue = Frozen(new SolidColorBrush(Color.FromRgb(36, 102, 171)));
    private static readonly Brush Soft = Frozen(new SolidColorBrush(Color.FromRgb(112, 112, 112)));

    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    // What was drawn. The picture itself is the key of the one that is seen now, in the colours of the theme.
    private static readonly HashSet<DrawingImage> All = new();

    // For each look the pictures in its colours. They are drawn when the first of them is wanted.
    private static Dictionary<GlyphLook, Func<string, Color>> _colours = new();
    private static readonly Dictionary<GlyphLook, Dictionary<ImageSource, ImageSource>> Drawn = new();

    /// <summary>The colours for the whole program: those of now, the light ones of the same theme, and the ones of a row that is marked strongly, of a dark tab and of the lens in a box for a search.</summary>
    internal static void Use(Func<string, Color> now, Func<string, Color> light, Color onMark, Color onTab, Color lens)
    {
        lock (Drawn)
        {
            _colours = new() { [GlyphLook.Usual] = now, [GlyphLook.Light] = light, [GlyphLook.OnMark] = _ => onMark, [GlyphLook.OnTab] = _ => onTab, [GlyphLook.Lens] = _ => lens, [GlyphLook.OnTop] = _ => now("OnTop") };
            Drawn.Clear();
        }
    }

    /// <summary>One of ours as it is seen now. What apps and products bring stays as it is.</summary>
    internal static ImageSource Seen(ImageSource image, GlyphLook look = GlyphLook.Usual)
    {
        lock (Drawn)
        {
            if (image is not DrawingImage ours || !All.Contains(ours) || !_colours.TryGetValue(look, out var colours)) return image;
            if (!Drawn.TryGetValue(look, out var all)) Drawn[look] = all = new();
            if (!all.TryGetValue(ours, out var drawn)) all[ours] = drawn = Paint(ours, colours, look == GlyphLook.Lens ? 1.4 : 1);
            return drawn;
        }
    }

    /// <param name="thick">How much thicker its lines are. A pale lens is drawn with a heavier hand.</param>
    private static ImageSource Paint(DrawingImage image, Func<string, Color> colours, double thick)
    {
        var group = new DrawingGroup();
        foreach (var part in ((DrawingGroup)image.Drawing).Children.Cast<GeometryDrawing>())
        {
            var pen = part.Pen?.Clone();
            if (pen != null)
            {
                pen.Brush = Frozen(new SolidColorBrush(colours(NameOf(part.Pen!.Brush))));
                pen.Thickness *= thick;
            }
            group.Children.Add(new GeometryDrawing(part.Brush, pen, part.Geometry));
        }
        var drawn = new DrawingImage(group);
        drawn.Freeze();
        return drawn;
    }

    private static string NameOf(Brush brush) => brush == Ink ? "IconInk" : brush == Orange ? "IconAccent" : brush == Blue ? "IconBlue" : brush == Soft ? "IconSoft" : "OnTop";

    /// <summary>
    /// An icon of an app's own, in the same thin lines and in the colours of the theme. Keep it: each call makes another one.
    /// </summary>
    /// <param name="lines">What is drawn, as in the Data of a Path, in a square of 16 units.</param>
    /// <param name="accent">What is drawn in the colour of the theme on top of it, if anything.</param>
    public static ImageSource Draw(string lines, string? accent = null) => Icon(lines, accent);

    /// <summary>The same, with the letter that a terminal shows for it. Without one it is a dot there.</summary>
    public static ImageSource Draw(string lines, string? accent, string letter)
    {
        var icon = Icon(lines, accent);
        lock (Drawn) Cells[icon] = letter;
        return icon;
    }

    private static DrawingImage Icon(string lines, string? accent = null, Brush? ink = null, Brush? color = null)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 16, 16));
            void Draw(string path, Brush brush) => dc.DrawGeometry(null, new Pen(brush, 1.4)
            {
                LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
            }, Geometry.Parse(path));
            Draw(lines, ink ?? Ink);
            if (accent != null) Draw(accent, color ?? Orange);
        }
        var image = new DrawingImage(group);
        image.Freeze();
        lock (Drawn) All.Add(image);
        return image;
    }

    public static ImageSource Brand { get; } = Icon("M2,2 H6 V6 H2 Z M10,2 H14 V6 H10 Z M6,10 H10 V14 H6 Z M4,6 V8 H12 V6 M8,8 V10", ink: Brushes.White);
    public static ImageSource Overview { get; } = Icon("M1.5,7.5 L8,2 L14.5,7.5 M3.5,6.5 V14 H12.5 V6.5 M6.5,14 V9.5 H9.5 V14", ink: Brushes.White);
    public static ImageSource MenuLight { get; } = Icon("M2,4 H14 M2,8 H14 M2,12 H14", ink: Brushes.White);
    public static ImageSource AddLight { get; } = Icon("M8,2.5 V13.5 M2.5,8 H13.5", ink: Brushes.White);
    public static ImageSource BusLight { get; } = Icon("M5,2 V5 M11,2 V5 M3,5 H13 V7 Q13,11 8,11 Q3,11 3,7 Z M8,11 V15", ink: Brushes.White);
    public static ImageSource CommandLight { get; } = Icon("M1.5,2 H14.5 V14 H1.5 Z M8,11 H12 M4,5 L7,8 L4,11", ink: Brushes.White);
    public static ImageSource Back { get; } = Icon("M13,8 H3 M7,4 L3,8 L7,12");
    public static ImageSource Forward { get; } = Icon("M3,8 H13 M9,4 L13,8 L9,12");
    public static ImageSource Add { get; } = Icon("M8,2.5 V13.5 M2.5,8 H13.5", ink: Orange);
    public static ImageSource Delete { get; } = Icon("M3,4.5 H13 M6,4.5 V2.5 H10 V4.5 M4.5,4.5 V13.5 H11.5 V4.5 M7,7 V11 M9,7 V11");
    public static ImageSource Download { get; } = Icon("M8,2 V10 M5,7.5 L8,10.5 L11,7.5 M2.5,11.5 V13.5 H13.5 V11.5", "M8,2 V10 M5,7.5 L8,10.5 L11,7.5");
    public static ImageSource Undo { get; } = Icon("M4,6 H10 A3.5,3.5 0 1 1 10,13 H6 M6.5,3.5 L3.5,6 L6.5,8.5");
    public static ImageSource Redo { get; } = Icon("M12,6 H6 A3.5,3.5 0 1 0 6,13 H10 M9.5,3.5 L12.5,6 L9.5,8.5");
    public static ImageSource Settings { get; } = Icon("M2,4 H5 M9,4 H14 M2,12 H8 M12,12 H14", "M5.5,2.5 H8.5 V5.5 H5.5 Z M8.5,10.5 H11.5 V13.5 H8.5 Z");
    public static ImageSource SettingsLight { get; } = Icon("M2,4 H5 M9,4 H14 M2,12 H8 M12,12 H14 M5.5,2.5 H8.5 V5.5 H5.5 Z M8.5,10.5 H11.5 V13.5 H8.5 Z", ink: Brushes.White);
    public static ImageSource Comments { get; } = Icon("M2,2.5 H14 V10.5 H7.5 L4,13.5 V10.5 H2 Z", "M4.5,5.5 H11.5 M4.5,8 H9");
    public static ImageSource Info { get; } = Icon("M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 Z", "M8,7 V11.5 M8,4.5 V5");
    public static ImageSource Warning { get; } = Icon("M8,2 L14.5,13.5 H1.5 Z", "M8,6.2 V9.8 M8,11.6 V11.8");
    /// <summary>Those who work on the same.</summary>
    public static ImageSource People { get; } = Icon("M6,2.5 A2.5,2.5 0 1 1 5.99,2.5 Z M1.5,13.5 C1.5,10.5 3.5,9.5 6,9.5 C8.5,9.5 10.5,10.5 10.5,13.5 Z", "M10.7,2.7 A2.3,2.3 0 0 1 10.7,7.2 M12,9.8 C13.7,10.3 14.5,11.5 14.5,13.5");
    public static ImageSource Person { get; } = Icon("M8,2 A2.8,2.8 0 1 1 7.99,2 Z M2.5,14 C2.5,10.8 5,9.8 8,9.8 C11,9.8 13.5,10.8 13.5,14 Z");
    public static ImageSource History { get; } = Icon("M3,8 A5.5,5.5 0 1 0 4.5,4.2 M2.5,2.5 V5.5 H5.5", "M8,5 V8.5 L10.5,10");
    public static ImageSource Help { get; } = Icon("M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 Z", "M6.3,5.8 A1.8,1.8 0 1 1 9.5,7 C9.5,8 8,8.3 8,9.5 M8,11.5 V12");
    public static ImageSource Highlight { get; } = Icon("M3,13 L6,10 L11.5,4.5 L9.5,2.5 L4,8 Z", "M2,14 H14");
    public static ImageSource Filter { get; } = Icon("M2,3 H14 L9.5,8.2 V13 L6.5,11.5 V8.2 Z", "M5,5 H11");
    public static ImageSource Collapse { get; } = Icon("M6,3.5 L10.5,8 L6,12.5");
    public static ImageSource Expand { get; } = Icon("M10,3.5 L5.5,8 L10,12.5");
    public static ImageSource Close { get; } = Icon("M4,4 L12,12 M12,4 L4,12", ink: Soft);
    public static ImageSource ChevronRight { get; } = Icon("M5.5,2.5 L11,8 L5.5,13.5", ink: Soft);
    public static ImageSource ChevronDown { get; } = Icon("M2.5,5.5 L8,11 L13.5,5.5", ink: Soft);
    public static ImageSource ChevronDownLight { get; } = Icon("M2.5,5.5 L8,11 L13.5,5.5", ink: Brushes.White);
    public static ImageSource More { get; } = Icon("M2,8 A1,1 0 1 1 4,8 A1,1 0 1 1 2,8 Z M7,8 A1,1 0 1 1 9,8 A1,1 0 1 1 7,8 Z M12,8 A1,1 0 1 1 14,8 A1,1 0 1 1 12,8 Z", ink: Soft);
    /// <summary>What it stands on can be dragged to another place.</summary>
    public static ImageSource Grip { get; } = Icon("M5,3.5 A1,1 0 1 1 7,3.5 A1,1 0 1 1 5,3.5 Z M9,3.5 A1,1 0 1 1 11,3.5 A1,1 0 1 1 9,3.5 Z M5,8 A1,1 0 1 1 7,8 A1,1 0 1 1 5,8 Z M9,8 A1,1 0 1 1 11,8 A1,1 0 1 1 9,8 Z M5,12.5 A1,1 0 1 1 7,12.5 A1,1 0 1 1 5,12.5 Z M9,12.5 A1,1 0 1 1 11,12.5 A1,1 0 1 1 9,12.5 Z", ink: Soft);
    public static ImageSource Project { get; } = Icon("M2,14 V3 H10 V14 M10,7 H14 V14 M1,14 H15", "M5,6 H7 M5,9 H7 M5,12 H7");
    public static ImageSource Save { get; } = Icon("M2,2 H11 L14,5 V14 H2 Z M5,14 V9 H11 V14", "M5,2 V6 H10 V2");
    public static ImageSource Search { get; } = Icon("M11,11 L14.5,14.5", "M12,7 A5,5 0 1 1 2,7 A5,5 0 1 1 12,7", color: Blue);
    public static ImageSource ZoomIn { get; } = Icon("M11,11 L14.5,14.5 M12,7 A5,5 0 1 1 2,7 A5,5 0 1 1 12,7", "M7,4.5 V9.5 M4.5,7 H9.5");
    public static ImageSource ZoomOut { get; } = Icon("M11,11 L14.5,14.5 M12,7 A5,5 0 1 1 2,7 A5,5 0 1 1 12,7", "M4.5,7 H9.5");
    public static ImageSource Check { get; } = Icon("M8,14 H2 V2 H12 V6 M5,5 H9 M5,8 H7", "M8,11 L10.5,13.5 L15,8.5");
    public static ImageSource Bus { get; } = Icon("M5,2 V5 M11,2 V5 M3,5 H13 V7 Q13,11 8,11 Q3,11 3,7 Z M8,11 V15", "M6,8 H10");
    public static ImageSource Panels { get; } = Icon("M1.5,2 H14.5 V14 H1.5 Z M6,2 V14", "M6,8 H14");
    public static ImageSource Command { get; } = Icon("M1.5,2 H14.5 V14 H1.5 Z M8,11 H12", "M4,5 L7,8 L4,11");
    public static ImageSource Parameters { get; } = Icon("M2,3 H4 M8,3 H14 M2,8 H9 M13,8 H14 M2,13 H4 M8,13 H14",
        "M4.5,1.5 H7.5 V4.5 H4.5 Z M9.5,6.5 H12.5 V9.5 H9.5 Z M4.5,11.5 H7.5 V14.5 H4.5 Z");
    public static ImageSource Objects { get; } = Icon("M2,2 H6 V6 H2 Z M10,10 H14 V14 H10 Z M6,4 H12 V7 M4,9 V12 H10", "M2,9 L4,7 L6,9 M10,7 L12,9 L14,7");
    public static ImageSource Properties { get; } = Icon("M3,2 H10 L13,5 V14 H3 Z M10,2 V5 H13", "M6,8 H10 M6,11 H9");
    public static ImageSource Groups { get; } = Icon("M2,2 H6 V6 H2 Z M10,2 H14 V6 H10 Z M2,10 H6 V14 H2 Z M6,4 H10 M4,6 V10",
        "M10,10 H14 V14 H10 Z M12,6 V10 M6,12 H10", ink: Blue, color: Blue);
    public static ImageSource Jobs { get; } = Icon("M8,2 A6,6 0 1 0 14,8", "M8,5 V8 L11,10 M11,2 L14,5 M14,2 V5 H11");
    public static ImageSource Catalog { get; } = Icon("M2,5 L8,2 L14,5 V12 L8,15 L2,12 Z M2,5 L8,8 L14,5 M8,8 V15", "M5,3.5 L11,6.5 V9");
    public static ImageSource Monitor { get; } = Icon("M1,8 H4 L6,3 L9,13 L11,8 H15", ink: Blue);
    public static ImageSource Messages { get; } = Icon("M2,2 H14 V11 H8 L4,14 V11 H2 Z", "M5,5 H11 M5,8 H9");
    public static ImageSource Topology { get; } = Icon("M8,6 V8 M3,10 V8 H13 V10 M1,10 H5 V14 H1 Z M11,10 H15 V14 H11 Z", "M6,2 H10 V6 H6 Z");
    public static ImageSource Device { get; } = Icon("M2,3 H14 V13 H2 Z M5,1.5 V3 M8,1.5 V3 M11,1.5 V3 M5,13 V14.5 M8,13 V14.5 M11,13 V14.5", "M5,6 H8 M5,9 H11");
    public static ImageSource Area { get; } = Icon("M2,5 L8,2 L14,5 L8,8 Z M2,11 L8,14 L14,11", "M2,8 L8,11 L14,8");
    public static ImageSource Line { get; } = Icon("M2,5 V11 M2,8 H14 M14,5 V11", "M6,5 V11 M10,5 V11");
    public static ImageSource Folder { get; } = Icon("M1.5,3 H6 L8,5 H14.5 V13 H1.5 Z M2,7 H14", ink: Blue);
    public static ImageSource Home { get; } = Icon("M1,7.5 L8,2 L15,7.5 M3,6 V14 H13 V6", "M6.5,14 V9 H9.5 V14");
    public static ImageSource Room { get; } = Icon("M3,14 V2 H13 V14 M1,14 H15", "M9,8 H10.5");
    public static ImageSource Address { get; } = Icon("M2,5 H14 L11,2 M14,11 H2 L5,14", ink: Blue);
    public static ImageSource Function { get; } = Icon("M5.5,11.5 H10.5 M6.5,14 H9.5 M5.5,11.5 C5.5,9.5 3.5,8.5 3.5,6 A4.5,4.5 0 1 1 12.5,6 C12.5,8.5 10.5,9.5 10.5,11.5", "M8,11.5 V7.5 L6.5,6 M8,7.5 L9.5,6");
    public static ImageSource Shield { get; } = Icon("M8,1.5 L13.5,3.5 V8 C13.5,11.5 11,13.5 8,14.5 C5,13.5 2.5,11.5 2.5,8 V3.5 Z", "M5.5,8 L7.5,10 L10.5,6", ink: Blue);
    public static ImageSource Floor { get; } = Icon("M2,13.5 H14 M2,9.5 H14 M2,5.5 H14 M4,13.5 V5.5 M12,13.5 V5.5", "M2,9.5 H14");
    public static ImageSource Apartment { get; } = Icon("M3,14 V2 H13 V14 M1,14 H15 M6,5 H6.5 M9.5,5 H10 M6,8 H6.5 M9.5,8 H10", "M6.5,14 V11 H9.5 V14");
    public static ImageSource Corridor { get; } = Icon("M2,2 V14 M14,2 V14", "M8,2 V5 M8,7 V9 M8,11 V14");
    public static ImageSource Stairs { get; } = Icon("M2,14 V11 H5 V8 H8 V5 H11 V2 H14", "M2,14 H14 V2");
    public static ImageSource Cabinet { get; } = Icon("M3,1.5 H13 V14.5 H3 Z M3,8 H13", "M6,5 H10 M6,11.5 H10");
    public static ImageSource Play { get; } = Icon("M4,2.5 L13,8 L4,13.5 Z", ink: Orange);
    public static ImageSource Stop { get; } = Icon("M3.5,3.5 H12.5 V12.5 H3.5 Z");
    public static ImageSource Open { get; } = Icon("M1.5,3 H6 L7.5,5 H13 V7 M1.5,3 V13 H12.5 L15,7 H4 L1.5,13");
    public static ImageSource Print { get; } = Icon("M4,6 V2 H12 V6 M4,11.5 H1.5 V6 H14.5 V11.5 H12 M4,9.5 H12 V14 H4 Z", "M6,11.8 H10");
    public static ImageSource Replay { get; } = Icon("M2,8 A6,6 0 1 1 5,13.2 M2,4 V8 H6", "M7,5.5 L11,8 L7,10.5 Z");
    public static ImageSource Chart { get; } = Icon("M2,2 V14 H14", "M5,11 V8 M8,11 V4 M11,11 V6");
    public static ImageSource Archive { get; } = Icon("M1.5,3 H14.5 V6 H1.5 Z M2.5,6 V13.5 H13.5 V6", "M6,9 H10");
    public static ImageSource Refresh { get; } = Icon("M13.5,8 A5.5,5.5 0 1 1 11.5,3.8 M13.5,1.5 V4.5 H10.5");
    public static ImageSource Cards { get; } = Icon("M2,2 H6.5 V6.5 H2 Z M9.5,2 H14 V6.5 H9.5 Z M2,9.5 H6.5 V14 H2 Z M9.5,9.5 H14 V14 H9.5 Z");
    public static ImageSource Rows { get; } = Icon("M2,3 H14 M2,8 H14 M2,13 H14");
    public static ImageSource Todo { get; } = Icon("M2,2 H14 V14 H2 Z", "M4.5,8 L7,10.5 L11.5,5.5");
    /// <summary>Something goes into a window of its own, or comes back.</summary>
    public static ImageSource Detach { get; } = Icon("M7,4 H3 V13 H12 V9 M9.5,2.5 H13.5 V6.5 M13.5,2.5 L7.5,8.5");
    public static ImageSource Copy { get; } = Icon("M5,5 H14 V14 H5 Z", "M3,11 H2 V2 H11 V3");
    public static ImageSource Link { get; } = Icon("M6,10 L10,6 M7,4.5 L8.5,3 A3,3 0 0 1 13,7.5 L11.5,9 M9,11.5 L7.5,13 A3,3 0 0 1 3,8.5 L4.5,7", ink: Blue);

    /// <summary>For all projects, and not only for this one.</summary>
    public static ImageSource Globe { get; } = Icon("M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 Z", "M1.5,8 H14.5 M8,1.5 C4.5,5 4.5,11 8,14.5 C11.5,11 11.5,5 8,1.5", ink: Blue);
    public static ImageSource Script { get; } = Icon("M5,4.5 L1.5,8 L5,11.5 M11,4.5 L14.5,8 L11,11.5", "M9,3.5 L7,12.5");
    /// <summary>An AI agent.</summary>
    public static ImageSource Agent { get; } = Icon("M7,2.5 L8.5,7 L13,8.5 L8.5,10 L7,14.5 L5.5,10 L1,8.5 L5.5,7 Z", "M13,1.5 V5.5 M11,3.5 H15");
    /// <summary>What stands at a side of a page is shown or hidden.</summary>
    public static ImageSource SideLeft { get; } = Icon("M1.5,2.5 H14.5 V13.5 H1.5 Z", "M6,2.5 V13.5");
    public static ImageSource SideRight { get; } = Icon("M1.5,2.5 H14.5 V13.5 H1.5 Z", "M10,2.5 V13.5");
    public static ImageSource SideBelow { get; } = Icon("M1.5,2.5 H14.5 V13.5 H1.5 Z", "M1.5,9 H14.5");
    /// <summary>Goes through a script: over a line, into what it calls, and out of it.</summary>
    public static ImageSource StepOver { get; } = Icon("M7,12.5 H9", "M2,9 A6,5.5 0 0 1 13,7 M13.5,3 V7.5 H9");
    public static ImageSource StepInto { get; } = Icon("M5,13.5 H11", "M8,2 V10 M4.8,7 L8,10.2 L11.2,7");
    public static ImageSource StepOut { get; } = Icon("M5,13.5 H11", "M8,10.5 V2.5 M4.8,5.5 L8,2.3 L11.2,5.5");

    private static readonly Dictionary<ImageSource, string> Cells = new()
    {
        [Brand] = "◇", [Overview] = "⌂", [MenuLight] = "≡", [BusLight] = "↔", [CommandLight] = ">_",
        [Back] = "←", [Forward] = "→", [Add] = "+", [AddLight] = "+", [Delete] = "×", [Download] = "↓",
        [Undo] = "↶", [Redo] = "↷", [Settings] = "⚙", [SettingsLight] = "⚙", [Comments] = "✉", [Info] = "i",
        [Warning] = "!", [People] = "☺", [Person] = "☺", [History] = "↺", [Help] = "?", [Highlight] = "★", [Filter] = "⧩", [Collapse] = "›", [Expand] = "‹", [ChevronRight] = "›", [ChevronDown] = "⌄", [ChevronDownLight] = "⌄", [More] = "…", [Grip] = "⋮", [Close] = "×",
        [Project] = "▤", [Save] = "↓", [Search] = "⌕", [ZoomIn] = "+", [ZoomOut] = "−", [Check] = "✓",
        [Bus] = "↔", [Panels] = "▦", [Command] = ">_", [Parameters] = "≡", [Objects] = "⇄",
        [Properties] = "▤", [Groups] = "⊞", [Jobs] = "▷", [Catalog] = "▥", [Monitor] = "∿",
        [Messages] = "✉", [Topology] = "╦", [Device] = "▣", [Area] = "╠", [Line] = "─",
        [Folder] = "□", [Home] = "⌂", [Room] = "▯", [Address] = "→", [Function] = "ƒ", [Shield] = "▼", [Floor] = "≡", [Apartment] = "▥",
        [Corridor] = "║", [Stairs] = "◢", [Cabinet] = "▤", [Archive] = "▣", [Play] = "▷", [Stop] = "■", [Open] = "□", [Print] = "▤", [Replay] = "↻", [Chart] = "▥", [Refresh] = "↻", [Cards] = "▦", [Rows] = "≡", [Copy] = "▣", [Detach] = "↗", [Script] = "<>", [Globe] = "○", [Agent] = "✦", [SideLeft] = "◧", [SideRight] = "◨", [SideBelow] = "▄", [StepOver] = "↷", [StepInto] = "↓", [StepOut] = "↑", [Todo] = "✓", [Link] = "∞"
    };

    /// <summary>The same as a letter, for a terminal.</summary>
    internal static string Cell(ImageSource image) { lock (Drawn) return Cells.TryGetValue(image, out var letter) ? letter : "•"; }
}
