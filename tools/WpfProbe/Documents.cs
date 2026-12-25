using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

// Documents for the layout of text: each is drawn as one endless page and as small pages, and the places of the lines
// are written down, so that two layers can be compared by numbers.
static class Documents
{
    const string Text = "The quick brown fox jumps over the lazy dog, then it rests under a tree for a while and looks at the clouds that go by. ";
    static string Words(int n) => string.Concat(Enumerable.Repeat(Text, n));
    static Paragraph P(string text, Action<Paragraph>? more = null)
    {
        var p = new Paragraph(new Run(text));
        more?.Invoke(p);
        return p;
    }
    static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument { FontFamily = new("Segoe UI"), FontSize = 13, PagePadding = new(10) };
        d.Blocks.AddRange(blocks);
        return d;
    }
    static List List(TextMarkerStyle style, params ListItem[] items)
    {
        var l = new List { MarkerStyle = style, StartIndex = 9 };
        l.ListItems.AddRange(items);
        return l;
    }
    static Border Box(Color c, double w, double h) => new() { Background = new SolidColorBrush(c), Width = w, Height = h };
    static Brush B(Color c) => new SolidColorBrush(c);

    public static readonly (string Name, Func<FlowDocument> Make)[] All =
    [
        ("plain", () => Doc(P(Words(2)), P("Short."), P(Words(1), p => { p.TextAlignment = TextAlignment.Justify; p.TextIndent = 20; }), P(Words(1), p => p.TextAlignment = TextAlignment.Right))),
        ("margins", () => Doc(P("One", p => p.Margin = new(0, 30, 0, 10)), P("Two", p => p.Margin = new(5, 20, 0, 0)), P("Three", p => { p.Margin = new(0); p.Padding = new(4); p.BorderThickness = new(2); p.BorderBrush = Brushes.Red; }),
            P("Four", p => p.Margin = new(0, 12, 0, 25)), new Section(P("Five", p => p.Margin = new(0, 18, 0, 18))) { Margin = new(10, 8, 0, 8), Background = Brushes.LightYellow },
            new Section(P("Six", p => p.Margin = new(0, 18, 0, 18))) { Margin = new(10, 8, 0, 8), Padding = new(0, 3, 0, 3), Background = Brushes.LightCyan }, P("Seven"))),
        ("lists", () =>
        {
            var inner = List(TextMarkerStyle.Circle, new ListItem(P("Inside one")), new ListItem(P(Words(1))));
            var item = new ListItem(P("Second, with more:"));
            item.Blocks.Add(inner);
            return Doc(P("Before"), List(TextMarkerStyle.Decimal, new ListItem(P("First " + Text)), item, new ListItem(P("Third"))), P("After"));
        }),
        ("heights", () => Doc(P(Words(1), p => p.LineHeight = 30), P(Words(1), p => { p.LineHeight = 14; p.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }),
            new Paragraph(new Span(new Run("small ") { FontSize = 9 }) { Inlines = { new Run("large ") { FontSize = 30 }, new Run(Words(1)), new LineBreak(), new Run("after the break"), new Bold(new Run(" bold")), new InlineUIContainer(Box(Colors.Green, 30, 40)) } }))),
        ("block", () => Doc(P("Before"), new BlockUIContainer(Box(Colors.Orange, 100, 40)) { Margin = new(0, 5, 0, 15) }, P("Between"), new BlockUIContainer(Box(Colors.Teal, 60, 20)) { Padding = new(8), BorderThickness = new(1), BorderBrush = Brushes.Black }, P("After"))),
        ("table", () => Doc(P("Before", p => p.Margin = new(0, 0, 0, 20)), Table(4, t => { }), P("After"), Table(3, t => { t.CellSpacing = 8; t.BorderThickness = new(3); t.BorderBrush = Brushes.Navy; t.Padding = new(5); t.Margin = new(10, 7, 20, 9); }), P("End"))),
        ("spans", () =>
        {
            var t = Table(4, _ => { });
            var rows = t.RowGroups[0].Rows;
            rows[0].Cells[0].RowSpan = 3;
            rows[0].Cells[0].Background = Brushes.Pink;
            rows[0].Cells[0].Blocks.Add(P(Words(2)));
            rows[1].Cells.RemoveAt(2);
            rows[2].Cells.RemoveAt(2);
            rows[3].Cells[0].ColumnSpan = 2;
            rows[3].Cells.RemoveAt(2);
            return Doc(t, P("After"));
        }),
        ("floater", () =>
        {
            var p = new Paragraph { Inlines = { new Floater(P("On the right " + Text)) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.LightGreen }, new Run(Words(3)) } };
            var q = new Paragraph { Inlines = { new Run(Words(1)), new Floater(P("Left one")) { Width = 90, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.LightBlue, Padding = new(5) }, new Run(Words(2)) } };
            return Doc(p, q, P(Words(1)), P("Clear", c => c.ClearFloaters = WrapDirection.Both));
        }),
        ("floaters", () =>
        {
            var p = new Paragraph
            {
                Inlines =
                {
                    new Floater(P("Auto")) { Background = Brushes.Gold, HorizontalAlignment = HorizontalAlignment.Left },
                    new Floater(P("In the middle")) { Width = 80, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.Plum },
                    new Run(Words(2)),
                    new Floater(P("Wide: " + Text)) { Background = Brushes.LightGray },
                    new Run(Words(1)),
                },
            };
            return Doc(p, new List(new ListItem(P(Words(1)))));
        }),
        ("figure", () => Doc(P(Words(1)), new Paragraph { Inlines = { new Run(Words(1)), new Figure(P("A figure " + Text)) { Width = new(120), HorizontalAnchor = FigureHorizontalAnchor.ColumnRight, Background = Brushes.LightGreen }, new Run(Words(2)) } },
            new Paragraph { Inlines = { new Figure(P("Top")) { Width = new(80), Height = new(50), HorizontalAnchor = FigureHorizontalAnchor.PageLeft, VerticalAnchor = FigureVerticalAnchor.PageTop, Background = Brushes.Orange }, new Run(Words(2)) } })),
        ("columns", () => { var d = Doc(P(Words(3)), P(Words(2), p => p.KeepTogether = true), P("Head", p => p.KeepWithNext = true), P(Words(4)), P("Here", p => p.BreakColumnBefore = true), P(Words(3)), P("Page", p => p.BreakPageBefore = true), P(Words(1))); d.ColumnWidth = 170; d.ColumnGap = 20; d.ColumnRuleWidth = 1; d.ColumnRuleBrush = Brushes.Red; d.IsColumnWidthFlexible = false; return d; }),
        ("wide", () => { var d = Doc(P(Words(6)), Table(8, t => { }), P(Words(5)), List(TextMarkerStyle.Disc, new ListItem(P(Words(2))), new ListItem(P(Words(2))))); d.ColumnWidth = 1000; return d; }),
        ("right", () => { var d = Doc(P("שלום עולם " + Words(1)), new List(new ListItem(P(Words(1)))), Table(2, t => { }), new Paragraph { Inlines = { new Floater(P("Left")) { Width = 70, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Gold }, new Run(Words(2)) } }); d.FlowDirection = FlowDirection.RightToLeft; return d; }),
        ("later", () => Doc(P(Words(4)), new Paragraph { Inlines = { new Run("Here "), new Floater(P("Goes on: " + Words(2))) { Width = 100, Background = Brushes.Gold }, new Run("there.") } }, P("One"), P(Words(1)), P("Two"), P(Words(3)), P(Words(3)))),
        ("later2", () => Doc(P(Words(4)), P("And " + Words(1)), new Paragraph { Inlines = { new Run("Here "), new Floater(new Section { Blocks = { P("Too high"), new BlockUIContainer(Box(Colors.Red, 50, 120)) } }) { Width = 100, Background = Brushes.Gold }, new Run("there.") } }, P("One"), P("Two"), P(Words(3)), P(Words(3)))),
        ("later3", () => Doc(P(Words(4)), P("And " + Words(1)), new Paragraph { Inlines = { new Run("Here "), new Figure(new BlockUIContainer(Box(Colors.Red, 50, 120))) { Width = new(100), Background = Brushes.Gold }, new Run("there.") } }, P("One"), P("Two"), P(Words(3)), P(Words(3)))),
        ("later4", () => Doc(P(Words(4)), P("And " + Words(1)), new Paragraph { Inlines = { new Run("Here "), new Figure(new BlockUIContainer(Box(Colors.Red, 50, 120))) { Width = new(100), CanDelayPlacement = false, Background = Brushes.Gold }, new Run("there.") } }, P("One"), P("Two"), P(Words(3)), P(Words(3)))),
        ("tall", () => Doc(P(Words(4)), Table(4, t => ((Paragraph)t.RowGroups[0].Rows[0].Cells[1].Blocks.FirstBlock).Inlines.Add(new Run(Words(8)))), P("After"))),
        ("nested", () => Doc(P(Words(4)), new List { ListItems = { new ListItem(P("Item")), new ListItem(new Paragraph { Inlines = { new Floater(P("Goes on: " + Words(2))) { Width = 100, Background = Brushes.Gold }, new Run("Two") } }), new ListItem(P("Three")) } }, P("One"), P(Words(1)), P("Two"), P(Words(3)), P(Words(3)))),
        ("fig1", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(5)))),
        ("fig2", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentTop)), P(Words(5)))),
        ("fig3", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageBottom)), P(Words(8)))),
        ("fig4", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(8)))),
        ("fig5", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter)), P(Words(8)))),
        ("fig6", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(8)))),
        ("fig7", () => Doc(Anchored(Words(1), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(8)))),
        ("fig8", () => Doc(P(Words(1)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop, f => f.CanDelayPlacement = false)), P(Words(8)))),
        ("fig9", () => { var d = Doc(P(Words(6)), Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageTop)), P(Words(4)), Anchored(Text, Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.ContentBottom)), P(Words(8)));  d.ColumnWidth = 170; d.ColumnGap = 20; return d; }),
        ("fig10", () => { var d = Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageTop)), P(Words(8)));  d.ColumnWidth = 170; d.ColumnGap = 20; return d; }),
        ("fig11", () => Doc(P(Words(1)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop)), P(Words(8)))),
        ("s1", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("s2", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("s3", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter)), P(Words(6)))),
        ("s4", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageBottom), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageBottom), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageBottom), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageBottom)), P(Words(6)))),
        ("s5", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentCenter), Fig(FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentCenter), Fig(FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentCenter), Fig(FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentCenter)), P(Words(6)))),
        ("s6", () => Doc(P(Words(1)), Anchored(Words(1), Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop), Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop), Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop), Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop)), P(Words(6)))),
        ("s7", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.ColumnLeft, FigureVerticalAnchor.ParagraphTop, f => f.Width = new(200)), Fig(FigureHorizontalAnchor.ColumnLeft, FigureVerticalAnchor.ParagraphTop, f => f.Width = new(200))), P(Words(6)))),
        ("s8", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter)), P(Words(6)))),
        ("s9", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("r2", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("r3", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentTop)), Anchored("", Fig(FigureHorizontalAnchor.ContentLeft, FigureVerticalAnchor.ContentTop)), P(Words(6)))),
        ("r4", () => Doc(new Paragraph { Inlines = { new Floater(P("Floater")) { Width = 80, Background = Brushes.Gold }, new Run(Words(1)) } }, Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("r5", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop, f => f.CanDelayPlacement = false)), P(Words(6)))),
        ("r6", () => Doc(Anchored("", Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("r7", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageBottom)), P(Words(6)))),
        ("r8", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter)), P(Words(6)))),
        ("r9", () => Doc(P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop)), Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("t1", () => Doc(Anchored("", Figs(7, FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageTop, 30, 30)), P(Words(6)))),
        ("t2", () => Doc(Anchored("", Figs(7, FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentCenter, 30, 12)), P(Words(6)))),
        ("t3", () => Doc(Anchored("", Figs(5, FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop, 110, 60, 100, 30)), P(Words(6)))),
        ("t4", () => Doc(Anchored("", Figs(5, FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.PageBottom, 110, 60, 100, 30)), P(Words(6)))),
        ("t5", () => Doc(Anchored("", Figs(12, FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter, 90, 40, 70)), P(Words(6)))),
        ("t6", () => Doc(Anchored("", Figs(6, FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop, 30, 30, 60).Concat(Figs(2, FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageTop, 100, 30)).ToArray()), P(Words(6)))),
        ("u1", () => Doc(P(Words(2)), Anchored("", Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("u2", () => Doc(P(Words(2)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("u3", () => Doc(P(Words(3)), Anchored("", Fig(FigureHorizontalAnchor.ContentLeft, FigureVerticalAnchor.ContentTop), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop), Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageCenter)), P(Words(6)))),
        ("u4", () => Doc(P(Words(9)), Anchored("", Fig(FigureHorizontalAnchor.ContentLeft, FigureVerticalAnchor.ContentTop)), P(Words(6)))),
        ("u5", () => Doc(P(Words(9)), Anchored("", Fig(FigureHorizontalAnchor.ContentLeft, FigureVerticalAnchor.ContentTop).Also(f => f.CanDelayPlacement = false)), P(Words(6)))),
        ("u6", () => Doc(P(Words(8)), P("Two"), Anchored("", Fig(FigureHorizontalAnchor.ContentLeft, FigureVerticalAnchor.ContentTop).Also(f => f.Height = new(150))), P(Words(6)))),
        ("u7", () => Doc(P(Words(2)), Anchored("", Fig(FigureHorizontalAnchor.ColumnLeft, FigureVerticalAnchor.ParagraphTop).Also(f => f.WrapDirection = WrapDirection.None)), P(Words(6)))),
        ("u8", () => Doc(P(Words(2)), Anchored("", Fig(FigureHorizontalAnchor.ColumnCenter, FigureVerticalAnchor.ParagraphTop).Also(f => f.WrapDirection = WrapDirection.Left)), P(Words(6)))),
        ("u9", () => Doc(P(Words(2)), Anchored("", Fig(FigureHorizontalAnchor.ColumnCenter, FigureVerticalAnchor.ParagraphTop).Also(f => { f.HorizontalOffset = 30; f.VerticalOffset = -40; })), P(Words(6)))),
        ("v1", () => Doc(P(Words(2)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop).Also(f => f.CanDelayPlacement = false)), P(Words(6)))),
        ("v2", () => Doc(P(Words(1)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop)), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter)), P(Words(1)), Anchored("", Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.PageTop)), P(Words(6)))),
        ("v3", () => Doc(P(Words(1)), Anchored(Words(3), Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageCenter)), P(Words(6)))),
        ("v4", () => Doc(P(Words(1)), Anchored(Words(1), Fig(FigureHorizontalAnchor.ColumnRight, FigureVerticalAnchor.ParagraphTop).Also(f => f.VerticalOffset = 20)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop).Also(f => f.Height = new(20))), P(Words(6)))),
        ("v5", () => Doc(P(Words(1)), Anchored(Words(1), Fig(FigureHorizontalAnchor.PageCenter, FigureVerticalAnchor.ParagraphTop)), Anchored(Words(1), Fig(FigureHorizontalAnchor.ContentLeft, FigureVerticalAnchor.PageTop).Also(f => f.Height = new(20))), new Paragraph { Inlines = { new Floater(P("Floater")) { Width = 80, Background = Brushes.Gold }, new Run(Words(1)) } }, P(Words(6)))),
        ("v6", () => Doc(P(Words(1), p => p.FontSize = 18), Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.ParagraphTop), Fig(FigureHorizontalAnchor.PageRight, FigureVerticalAnchor.ParagraphTop), Fig(FigureHorizontalAnchor.ContentCenter, FigureVerticalAnchor.PageBottom)), new List { ListItems = { new ListItem(P(Words(1))), new ListItem(Anchored("In a list", Fig(FigureHorizontalAnchor.ContentRight, FigureVerticalAnchor.ContentCenter))) } }, P(Words(6)))),
        ("b0", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 72)), new Paragraph { Inlines = { new Floater(P(Words(8))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("b1", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 72.875)), new Paragraph { Inlines = { new Floater(P(Words(8))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("b2", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 80)), new Paragraph { Inlines = { new Floater(P(Words(8))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("b3", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 158)), new Paragraph { Inlines = { new Floater(P(Words(8))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("b4", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 160)), new Paragraph { Inlines = { new Floater(P(Words(8))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("c1", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 200)), new Paragraph { Inlines = { new Floater(new BlockUIContainer(Box(Colors.Green, 50, 30))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("c2", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 200)), new Paragraph { Inlines = { new Floater(new BlockUIContainer(Box(Colors.Green, 50, 30))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } }, P(Words(2)))),
        ("c3", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 200)), Anchored("", Fig(FigureHorizontalAnchor.ContentLeft, FigureVerticalAnchor.ParagraphTop).Also(f => { f.Width = new(350); f.Height = new(40); })))),
        ("c4", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 200)), P("Stays", p => p.KeepWithNext = true), new Paragraph { Inlines = { new Floater(P(Words(2))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("c5", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 200)), new Paragraph { KeepTogether = true, Inlines = { new Floater(P(Words(2))) { Width = 350, Background = Brushes.Gold }, new Run(Words(1)) } })),
        ("c6", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 210)), new Paragraph { MinOrphanLines = 3, MinWidowLines = 2, Inlines = { new Run(Words(2)) } })),
        ("c7", () => Doc(new BlockUIContainer(Box(Colors.Red, 50, 195)), new Paragraph { MinOrphanLines = 2, MinWidowLines = 3, Inlines = { new Run(Words(2) + "jumps over the lazy dog, then it rests under a tree") } })),
        ("w1", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("w2", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("w3", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 300, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("w4", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => { t.Columns[2].Width = new(100); }), P(Words(1)))),
        ("w5", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => { t.Columns[1].Width = new(50); t.Columns[2].Width = new(50); }), P(Words(1)))),
        ("w6", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 250, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(6, t => { t.Columns[0].Width = new(30); t.Columns[1].Width = new(30); t.Columns[2].Width = new(30); }), P(Words(1)))),
        ("w7", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, new BlockUIContainer(Box(Colors.Red, 50, 30)), P(Words(1)))),
        ("w8", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, new BlockUIContainer(new Border { Background = Brushes.Red, Height = 20 }), P(Words(1)))),
        ("w9", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, new BlockUIContainer(Box(Colors.Red, 300, 30)), P(Words(1)))),
        ("wa", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 100, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Floater(P(Words(1) + "More")) { Width = 100, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wb", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 340, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wc", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 100, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wd", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => { t.Columns.Clear(); t.ClearFloaters = WrapDirection.Both; }), P(Words(1)))),
        ("we", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => { t.Columns.Clear(); t.Margin = new(20, 5, 10, 0); }), P(Words(1)))),
        ("wf", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 120, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Gold }, new Run("Text") } }, new List { ListItems = { new ListItem { Blocks = { Table(3, t => t.Columns.Clear()) } } } }, P(Words(1)))),
        ("wg", () => Doc(new Paragraph { Inlines = { Fig(FigureHorizontalAnchor.ColumnLeft, FigureVerticalAnchor.ParagraphTop).Also(f => { f.HorizontalOffset = 70; f.Height = new(100); }), new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wh", () => Doc(new Paragraph { Inlines = { Fig(FigureHorizontalAnchor.ColumnLeft, FigureVerticalAnchor.ParagraphTop).Also(f => { f.HorizontalOffset = 180; f.Height = new(100); }), new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wi", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(1))) { Width = 338, Background = Brushes.Gold }, new Run("T") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wj", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(5))) { Width = 200, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wk", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(5))) { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Gold }, new Run("Text") } }, Table(3, t => t.Columns.Clear()), P(Words(1)))),
        ("wl", () => Doc(new Paragraph { Inlines = { new Floater(P(Words(2))) { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Gold }, new Run("Text") } }, Table(9, t => t.Columns.Clear()), P(Words(1)))),
        ("wm", () => Doc(P(Words(6)), new Paragraph { Inlines = { new Run("Text"), new Floater(P(Words(5))) { Width = 200, Background = Brushes.Gold }, new Run("Text") } }, Table(9, t => t.Columns.Clear()), P(Words(1)))),
        ("wn", () => Doc(P(Words(4)), new Paragraph { Inlines = { new Run("Text"), new Floater(P(Words(1))) { Width = 300, Background = Brushes.Gold }, new Run("Text") } }, Table(9, t => t.Columns.Clear()), P(Words(1)))),
        ("wo", () => Doc(new Paragraph { Inlines = { new Run("Text"), new Floater(P(Words(8))) { Width = 60, FontSize = 11, Background = Brushes.Gold }, new Run("Text") } }, P(Words(5)), Table(9, t => t.Columns.Clear()), P(Words(1)))),
        ("narrow", () => Doc(new Section(P("The qu a bb ccc d, e fg.  h i")) { Margin = new(0, 0, 378, 0) }, new Section(P("The qu a bb ccc d, e fg.  h i")) { Margin = new(0, 0, 370, 0) }, new Section(P("The qu a bb ccc d, e fg.  h i")) { Margin = new(0, 0, 360, 0) })),
    ];

    static Figure Fig(FigureHorizontalAnchor h, FigureVerticalAnchor v, Action<Figure>? more = null)
    {
        var f = new Figure(P($"{h} {v}")) { Width = new(110), Height = new(60), HorizontalAnchor = h, VerticalAnchor = v, Background = Brushes.Orange };
        more?.Invoke(f);
        return f;
    }

    static T Also<T>(this T f, Action<T> more) { more(f); return f; }

    static Figure[] Figs(int count, FigureHorizontalAnchor h, FigureVerticalAnchor v, double width, params double[] heights) =>
        Enumerable.Range(0, count).Select(i => new Figure(P(i.ToString())) { Width = new(width), Height = new(heights[i % heights.Length]), HorizontalAnchor = h, VerticalAnchor = v, Background = Brushes.Orange }).ToArray();

    static Paragraph Anchored(string before, params Figure[] figures)
    {
        var p = new Paragraph();
        if (before != "") p.Inlines.Add(new Run(before));
        foreach (var f in figures) p.Inlines.Add(f);
        p.Inlines.Add(new Run(Words(2)));
        return p;
    }

    public static readonly (string, Func<double, FlowDocument>)[] Growing =
    [
        ("block", h => Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), P(Words(8)))),
        ("figure", h => Doc(Anchored("", Fig(FigureHorizontalAnchor.PageLeft, FigureVerticalAnchor.PageTop).Also(f => { f.Width = new(370); f.Height = new(h); })), P(Words(8)))),
        ("cell", h => { var t = Table(1, t => { }); ((Paragraph)t.RowGroups[0].Rows[0].Cells[1].Blocks.FirstBlock).Inlines.Add(new Run(Words(4))); return Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), t); }),
        ("broken", h => Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), new Paragraph { Inlines = { new Floater(P(Words(8))) { Width = 350 }, new Run(Words(1)) } })),
        ("list", h => Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), new Section(new List { ListItems = { new ListItem(P(Words(8))) } }) { BorderThickness = new(1), BorderBrush = Brushes.Red, Padding = new(3) })),
        ("columns", h => Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), P(Words(12))).Also(d => { d.ColumnWidth = 170; d.ColumnGap = 20; })),
        ("left", h => Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), P(Words(8), p => p.TextAlignment = TextAlignment.Left))),
        ("big", h => Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), P(Words(8), p => p.FontSize = 20))),
        ("short", h => Doc(new BlockUIContainer(Box(Colors.Red, 50, h)), P("One"), P("Two"), P("Three"), P("Four"), P("Five"), P("Six"), P("Seven"), P("Eight"))),
        ("floater", h => Doc(new Paragraph { Inlines = { new Floater(new BlockUIContainer(Box(Colors.Red, 50, h))) { Width = 370 }, new Run(Words(3)) } }, P(Words(8)))),
    ];

    static Table Table(int rows, Action<Table> more)
    {
        var t = new Table { Columns = { new TableColumn { Width = new(80) }, new TableColumn { Width = new(150) }, new TableColumn() } };
        var g = new TableRowGroup();
        t.RowGroups.Add(g);
        for (var r = 0; r < rows; r++)
        {
            var row = new TableRow { Background = r % 2 == 0 ? Brushes.WhiteSmoke : null };
            for (var c = 0; c < 3; c++)
                row.Cells.Add(new TableCell(P(c == 1 && r % 2 == 1 ? Text : $"Cell {r}.{c}")) { BorderThickness = new(1), BorderBrush = Brushes.Gray, Padding = new(3) });
            g.Rows.Add(row);
        }
        more(t);
        return t;
    }

    static string N(double d) => double.IsInfinity(d) || double.IsNaN(d) ? "-" : Math.Round(d, 1).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    public static FlowDocumentScrollViewer Viewer(FlowDocument d) =>
        new() { Document = d, Width = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Background = Brushes.White };

    /// <summary>All documents in numbers. Those that grow tell only at which heights the second page begins elsewhere.</summary>
    public static IEnumerable<(string Name, string[] Lines)> Numbers()
    {
        foreach (var (name, make) in All)
        {
            var d = make();
            var v = Viewer(d);
            v.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            v.Arrange(new(v.DesiredSize));
            v.UpdateLayout();
            yield return (name, [.. Lines(d), .. Pages(make()).Item2]);
        }
        foreach (var (name, make) in Growing)
        {
            List<string> all = [];
            var last = "";
            for (var h = 60.0; h < 100; h += 0.25)
            {
                var now = string.Join(" ", Pages(make(h)).Item2.Skip(2).Take(2));
                if (now != last) all.Add(h.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + now);
                last = now;
            }
            yield return ("growing " + name, [.. all]);
        }
    }

    /// <summary>The place of every line of the document.</summary>
    public static IEnumerable<string> Lines(FlowDocument d)
    {
        var at = d.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        for (var i = 0; i < 500 && at != null; i++)
        {
            var r = at.GetCharacterRect(LogicalDirection.Forward);
            var next = at.GetLineStartPosition(1, out var moved);
            var text = new TextRange(at, moved == 1 ? next : d.ContentEnd).Text.Replace("\r\n", "|");
            yield return $"{N(r.X)} {N(r.Y)} {N(r.Height)}  {text}";
            if (moved != 1) break;
            at = next;
        }
    }

    /// <summary>The pages side by side, and where each begins.</summary>
    public static (Visual, List<string>) Pages(FlowDocument d)
    {
        var size = new Size(400, 300);
        var p = (DynamicDocumentPaginator)((IDocumentPaginatorSource)d).DocumentPaginator;
        p.PageSize = size;
        p.ComputePageCount();
        List<string> text = [$"pages {p.PageCount}"];
        var all = new ContainerVisual();
        for (var i = 0; i < Math.Min(p.PageCount, 6); i++)
        {
            var page = p.GetPage(i);
            text.Add($"{i}: {d.ContentStart.GetOffsetToPosition((TextPointer)p.GetPagePosition(page))} {N(page.Size.Width)}x{N(page.Size.Height)}");
            var frame = new DrawingVisual { Transform = new TranslateTransform(i * (size.Width + 8), 0) };
            using (var dc = frame.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new(size));
                dc.DrawRectangle(new VisualBrush(page.Visual) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(size) }, null, new(size));
            }
            all.Children.Add(frame);
        }
        return (all, text);
    }
}
