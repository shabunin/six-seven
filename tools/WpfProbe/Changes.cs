using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>Changes by chance, the same for the same seed.</summary>
sealed class Changes
{
    private const string Text = "The quick brown fox jumps over the lazy dog, then it rests under a tree for a while. ";
    private readonly Random _random;
    public FlowDocument Document { get; } = new() { FontFamily = new("Segoe UI"), FontSize = 13, PagePadding = new(10), ColumnWidth = 1000 };
    public List<string> Done { get; } = [];

    public Changes(int seed)
    {
        _random = new(seed);
        for (var i = 0; i < 4; i++) Document.Blocks.Add(NewBlock(1));
    }

    private string Words() => string.Concat(Enumerable.Repeat(Text, _random.Next(1, 4)));
    private Paragraph NewParagraph() => new(new Run(Words()));

    private Block NewBlock(int depth) => _random.Next(depth > 2 ? 3 : 7) switch
    {
        0 => new BlockUIContainer(new Border { Width = 60, Height = _random.Next(10, 60), Background = Brushes.Red }),
        1 => new Paragraph { Inlines = { new Run(Text), new Floater(NewParagraph()) { Width = 120, Background = Brushes.Gold }, new Run(Words()) } },
        3 => new List { ListItems = { new ListItem(NewParagraph()), new ListItem(NewParagraph()) } },
        4 => new Section { Blocks = { NewBlock(depth + 1), NewBlock(depth + 1) }, Padding = new(_random.Next(8)), BorderThickness = new(_random.Next(2)), BorderBrush = Brushes.Navy, Background = Brushes.AliceBlue },
        5 => new Table { RowGroups = { new TableRowGroup { Rows = { NewRow(), NewRow() } } } },
        _ => NewParagraph(),
    };

    private TableRow NewRow() => new() { Cells = { new TableCell(NewParagraph()) { BorderThickness = new(1), BorderBrush = Brushes.Gray }, new TableCell(new Paragraph(new Run("Cell"))), new TableCell(NewBlock(3)) } };

    private static IEnumerable<TextElement> All(DependencyObject of)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(of).OfType<TextElement>())
        {
            yield return child;
            foreach (var c in All(child)) yield return c;
        }
    }

    private T? Any<T>() where T : TextElement
    {
        var all = All(Document).OfType<T>().ToList();
        return all.Count == 0 ? null : all[_random.Next(all.Count)];
    }

    private static BlockCollection? Around(Block b) => b.Parent switch
    {
        FlowDocument d => d.Blocks,
        Section s => s.Blocks,
        ListItem i => i.Blocks,
        TableCell c => c.Blocks,
        AnchoredBlock a => a.Blocks,
        _ => null,
    };

    /// <summary>
    /// A document that is shown all the time and changes step by step has to come to the same as one that is shown only
    /// after the changes. Tells where it does not.
    /// </summary>
    public static IEnumerable<string> Compare(int from, int to, bool onPages, int steps = 12)
    {
        for (var seed = from; seed < to; seed++)
        {
            var shown = new Changes(seed);
            var view = new View(shown.Document, onPages);
            view.Draw();
            for (var step = 0; step < steps; step++)
            {
                shown.Step();
                var a = view.Draw();
                if (step % 4 != 3) continue;
                var hidden = new Changes(seed);
                for (var i = 0; i <= step; i++) hidden.Step();
                var b = new View(hidden.Document, onPages).Draw();
                var what = $"seed {seed}, step {step}: {string.Join(", ", shown.Done)}";
                if (a.Text != b.Text) yield return $"{what}\n{Difference(a.Text, b.Text)}";
                else if (!a.Pixels.AsSpan().SequenceEqual(b.Pixels)) yield return $"{what}: only the pictures differ";
                else continue;
                break;
            }
        }
    }

    private static string Difference(string a, string b)
    {
        var (x, y) = (a.Split('\n'), b.Split('\n'));
        var at = x.Zip(y).TakeWhile(p => p.First == p.Second).Count();
        static string Part(string[] all, int at) => string.Join("\n", all.Skip(Math.Max(at - 2, 0)).Take(6).Select(s => s.Length > 140 ? s[..140] : s));
        return $"line {at + 1}\n{Part(x, at)}\ninstead of\n{Part(y, at)}";
    }

    public void Step()
    {
        var what = _random.Next(13);
        Done.Add(what.ToString());
        switch (what)
        {
            case 0 when Any<Run>() is { } r: r.Text = r.Text.Insert(_random.Next(r.Text.Length + 1), "typed "); break;
            case 1 when Any<Run>() is { Text.Length: > 20 } r: r.Text = r.Text.Remove(_random.Next(r.Text.Length - 20), 20); break;
            case 2 when Any<Run>() is { } r: r.Text = Words(); break;
            case 3 when Any<Run>() is { } r: r.FontSize = _random.Next(10, 24); break;
            case 4 when Any<Block>() is { } b: b.Margin = new(_random.Next(30), _random.Next(30), 0, _random.Next(30)); break;
            case 5 when Any<Block>() is { } b: Around(b)!.InsertAfter(b, NewBlock(2)); break;
            case 6 when Any<Block>() is { } b: Around(b)!.InsertBefore(b, NewBlock(2)); break;
            case 7 when Any<Block>() is { } b && Around(b) is { Count: > 1 } all: all.Remove(b); break;
            case 8 when Any<Floater>() is { } f: f.Width = _random.Next(50, 250); break;
            case 9 when Any<TableRowGroup>() is { } g: g.Rows.Insert(_random.Next(g.Rows.Count + 1), NewRow()); break;
            case 10 when Any<Paragraph>() is { } p: p.TextAlignment = (TextAlignment)_random.Next(4); break;
            case 11 when Any<Paragraph>() is { Inlines.Count: > 0 } p: p.Inlines.InsertBefore(p.Inlines.FirstInline, new Floater(new Paragraph(new Run("Floater"))) { Width = 80, Background = Brushes.LightGreen }); break;
            case 12 when Any<Run>() is { } r && r.Parent is Paragraph: r.ContentStart.GetPositionAtOffset(_random.Next(r.Text.Length + 1))!.InsertParagraphBreak(); break;
            default: Document.FontSize = _random.Next(11, 15); break;
        }
    }
}

sealed class View(FlowDocument document, bool onPages)
{
    private readonly Control _control = onPages
        ? new FlowDocumentPageViewer { Document = document, Width = 400, Height = 300 }
        : new FlowDocumentScrollViewer { Document = document, Width = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };

    public (string Text, byte[] Pixels) Draw()
    {
        _control.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        _control.Arrange(new(_control.DesiredSize));
        _control.UpdateLayout();
        var pages = "";
        if (_control is FlowDocumentPageViewer viewer)
        {
            // It keeps to its text when something comes before that: here it goes back to the beginning.
            viewer.FirstPage();
            var p = (DynamicDocumentPaginator)((IDocumentPaginatorSource)document).DocumentPaginator;
            p.ComputePageCount();
            pages = string.Join(" ", Enumerable.Range(0, p.PageCount).Select(i => document.ContentStart.GetOffsetToPosition((TextPointer)p.GetPagePosition(p.GetPage(i))))) + "\n";
            _control.UpdateLayout();
        }
        _control.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        var b = new RenderTargetBitmap((int)_control.ActualWidth, (int)Math.Ceiling(_control.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        b.Render(_control);
        var pixels = new byte[b.PixelHeight * b.PixelWidth * 4];
        b.CopyPixels(pixels, b.PixelWidth * 4, 0);
        return (pages + string.Join("\n", Documents.Lines(document)), pixels);
    }
}
