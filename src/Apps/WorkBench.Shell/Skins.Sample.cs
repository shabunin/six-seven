using System.Windows;
using System.Windows.Media;

namespace SixSeven.Host;

internal sealed partial record Skin
{
    /// <summary>A small picture of a window in this theme, with its own grounds, corners and buttons.</summary>
    internal FrameworkElement Sample(bool isDark, Color? accent) => new Picture(this, isDark, accent);

    private sealed class Picture : FrameworkElement
    {
        private readonly Skin _of;
        private readonly bool _isDark;
        private readonly Dictionary<string, Color> _plain;
        private readonly IReadOnlyDictionary<string, Brush> _painted;

        internal Picture(Skin of, bool isDark, Color? accent)
        {
            (_of, _isDark) = (of, isDark);
            _plain = of.Colours(isDark, accent);
            _painted = of.GroundsOf(_plain, isDark).All;
            (Width, Height) = (Looks.Grow(108), Looks.Grow(66));
        }

        private Brush Of(string name) => _painted.TryGetValue(name, out var brush) ? brush : new SolidColorBrush(_plain[name]);

        protected override void OnRender(DrawingContext d)
        {
            // It is drawn for one size, and grows with the text.
            const double w = 108, h = 66, top = 14, bar = 9;
            d.PushTransform(new ScaleTransform(ActualWidth / w, ActualHeight / h));
            var f = _of.Form;
            var round = Math.Min(f.Radius, 6);
            void Fill(string name, double x, double y, double wide, double high, double by = 0) => d.DrawRoundedRectangle(Of(name), null, new(x, y, wide, high), by, by);
            void Edge(string name, double x, double y, double wide, double high, double by = 0) => d.DrawRoundedRectangle(null, new Pen(Of(name), 1), new(x + 0.5, y + 0.5, wide - 1, high - 1), Math.Max(0, by - 0.5), Math.Max(0, by - 0.5));
            // Something raised: with the edges of the bevel where the theme has one, and with a line otherwise.
            void Raised(string ground, string edge, double x, double y, double wide, double high, double by)
            {
                Fill(ground, x, y, wide, high, by);
                if (f.Bevel <= 0) { Edge(edge, x, y, wide, high, by); return; }
                Fill("BevelLight", x, y, wide, 1);
                Fill("BevelLight", x, y, 1, high);
                Fill("BevelShade", x, y + high - 1, wide, 1);
                Fill("BevelShade", x + wide - 1, y, 1, high);
            }

            d.PushClip(new RectangleGeometry(new(0, 0, w, h), round, round));
            Fill("Back", 0, 0, w, h);

            // The bar with the tabs and the buttons of the window.
            Fill("Top", 0, 0, w, top);
            var left = 5.0;
            switch (f.Window)
            {
                case WindowForm.Lights:
                    foreach (var color in new[] { WindowButton.Red, WindowButton.Yellow, WindowButton.Green })
                    {
                        d.DrawEllipse(new SolidColorBrush(color), null, new(left + 2, top / 2), 2.2, 2.2);
                        left += 6.5;
                    }
                    left += 2;
                    break;
                case WindowForm.Joined:
                    Fill("WinButton", w - 25, 0, 11, 6, 1);
                    Edge("WinButtonEdge", w - 25, -1, 6, 7);
                    Edge("WinButtonEdge", w - 20, -1, 6, 7);
                    Fill("WinClose", w - 14, 0, 10, 6, 1);
                    Edge("WinCloseEdge", w - 15, -1, 11, 7);
                    break;
                case WindowForm.Plain:
                    Fill("OnWinButton", w - 25, 7, 4, 1);
                    Edge("OnWinButton", w - 17, 5, 5, 5);
                    var cross = new Pen(Of("OnWinButton"), 1);
                    d.DrawLine(cross, new(w - 8, 5), new(w - 4, 9));
                    d.DrawLine(cross, new(w - 4, 5), new(w - 8, 9));
                    break;
                default:
                    for (var i = 0; i < 3; i++)
                    {
                        var part = i == 2 ? "WinClose" : "WinButton";
                        if (f.Window == WindowForm.Boxes) Raised(part, "WinButtonEdge", w - 25 + i * 7.5, 4, 6, 6, 0);
                        else { Fill(part, w - 25 + i * 7.5, 4, 6, 6, 1); Edge("WinButtonEdge", w - 25 + i * 7.5, 4, 6, 6, 1); }
                    }
                    break;
            }
            var tab = Math.Min(f.Tab, 4);
            if (f.FreesTabs) { Fill("TabOn", left, 3, 36, 8, tab); Edge("TabOnEdge", left, 3, 36, 8, tab); }
            else
            {
                Fill("TopLine", 0, top - 1, w, 1);
                Raised("TabOn", "TabOnEdge", left, 3, 36, top, tab);
            }
            Fill("Text", left + 6, 7, 22, 1.5);

            // The toolbar below.
            Fill("Bar", 0, top, w, bar);
            Fill("BarLine", 0, top + bar - 1, w, 1);
            for (var i = 0; i < 4; i++)
            {
                var x = 5 + i * 12 + (i > 1 ? 4 : 0);
                if (f.RaisesTools) Raised("Tool", "ToolEdge", x, top + 1.5, 10, 6, Math.Min(f.Tool ?? f.Small, 3));
                Fill("IconInk", x + 3, top + 4, 4, 1.5);
            }

            // The tree and the page, as sheets where the theme has them.
            var gap = f.Gap > 0 ? 3.0 : 0;
            var (y, high, side) = (top + bar, h - top - bar - gap, 31.0);
            var page = gap + side + (gap > 0 ? gap : 1);
            void Part(double x, double wide, Action content)
            {
                if (gap <= 0) { content(); return; }
                d.PushClip(new RectangleGeometry(new(x, y, wide, high), 4, 4));
                Fill("Sheet", x, y, wide, high);
                content();
                d.Pop();
                Edge("SheetEdge", x, y, wide, high, 4);
            }
            if (gap <= 0) Fill("Line", side, y, 1, high);
            Part(gap, side, () =>
            {
                Fill("Side", gap, y, side, high);
                Fill("Dim", gap + 5, y + 6, 17, 1.5);
                Fill("Mark", gap + (f.Row > 0 ? 2 : 0), y + 11, side - (f.Row > 0 ? 4 : 0), 8, Math.Min(f.Row, 3));
                Fill("OnMark", gap + 5, y + 14, 20, 1.5);
                Fill("Dim", gap + 5, y + 23, 14, 1.5);
                Fill("Dim", gap + 5, y + 29, 19, 1.5);
            });
            var wide = w - page - gap;
            Part(page, wide, () =>
            {
                Fill("Page", page, y, wide, high);
                Raised("Head", "None", page, y, wide, 8, 0);
                Fill("HeadLine", page, y + 7, wide, 1);
                Fill("TextSoft", page + 5, y + 3, 16, 1.5);
                Fill("TextSoft", page + 32, y + 3, 11, 1.5);
                Fill("Text", page + 5, y + 12, 21, 1.5);
                Fill("RowOdd", page, y + 16, wide, 7);
                Fill("Text", page + 5, y + 19, 17, 1.5);
                Fill("AccentText", page + 32, y + 12, 13, 1.5);
                Fill("AccentText", page + 32, y + 19, 16, 1.5);
                var (x, at) = (page + wide - 29, y + high - 14);
                Raised("ButtonMain", "ButtonMainRest", x, at, 24, 10, Math.Min(f.Radius, 5));
                Fill("OnButtonMain", x + 6, at + 4.5, 12, 1.5);
            });
            d.Pop();
            Edge("EdgeStrong", 0, 0, w, h, round);
            d.Pop();
        }
    }
}
