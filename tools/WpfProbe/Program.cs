using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// probe <folder> [scenes]: draws the scenes into pictures, without a window. The documents (doc-*, or docs for all of them)
// also as numbers; "numbers" writes the numbers of all documents into one file, the one that the tests of the port read; "changes" looks
// whether a document that changes comes to the same as a new one; "random" writes the numbers of documents made by chance,
// "lines" those of single paragraphs.
var ok = true;
var thread = new Thread(() =>
{
    Directory.CreateDirectory(args[0]);
    foreach (var (name, make) in Scenes.All)
        if (args.Length < 2 || args.Skip(1).Contains(name))
            try { Draw(make(), Path.Combine(args[0], name + ".png")); Console.WriteLine($"ok   {name}"); }
            catch (Exception e) { ok = false; Console.WriteLine($"FAIL {name}: {e}"); }
    foreach (var (name, make) in Documents.All)
        if (args.Length < 2 || args.Skip(1).Contains("doc-" + name) || args.Contains("docs"))
            try { DrawDocument(make, Path.Combine(args[0], "doc-" + name)); Console.WriteLine($"ok   doc-{name}"); }
            catch (Exception e) { ok = false; Console.WriteLine($"FAIL doc-{name}: {e}"); }
    if (args.Contains("changes"))
        foreach (var onPages in new[] { false, true })
            for (var seed = int.Parse(Environment.GetEnvironmentVariable("FROM") ?? "0"); seed < int.Parse(Environment.GetEnvironmentVariable("TO") ?? "60"); seed++)
                try { foreach (var wrong in Changes.Compare(seed, seed + 1, onPages)) Console.WriteLine($"{(onPages ? "pages" : "endless")}, {wrong}\n"); }
                catch (Exception e) { Console.WriteLine($"{(onPages ? "pages" : "endless")}, seed {seed}: {e}\n"); }
    if (args.Contains("lines"))
        File.WriteAllLines(Path.Combine(args[0], "lines.txt"), Enumerable.Range(int.Parse(Environment.GetEnvironmentVariable("FROM") ?? "0"), 4000).SelectMany(seed => TextLines.Of(seed).Prepend($"# {seed}")));
    if (args.Contains("written"))
        File.WriteAllLines(Path.Combine(args[0], "written.txt"), File.ReadLines(args[^1]).Where(l => l.Length > 0).SelectMany(TextLines.Of));
    if (args.Contains("around")) File.WriteAllLines(Path.Combine(args[0], "around.txt"), TextLines.Around());
    if (args.Contains("alike")) File.WriteAllLines(Path.Combine(args[0], "alike.txt"), TextLines.Alike());
    if (args.Contains("classes")) File.WriteAllLines(Path.Combine(args[0], "classes.txt"), TextLines.Classes());
    if (args.Contains("pairs")) File.WriteAllLines(Path.Combine(args[0], "pairs.txt"), TextLines.Pairs());
    if (args.Contains("random"))
        File.WriteAllLines(Path.Combine(args[0], "random.txt"), Enumerable.Range(0, 300).SelectMany(seed => new[] { false, true }.Select(onPages =>
        {
            var c = new Changes(seed);
            for (var i = 0; i < seed % 15; i++) c.Step();
            return $"# {seed} {(onPages ? "pages" : "endless")}: {string.Join(" ", c.Done)}\n{new View(c.Document, onPages).Draw().Text}";
        })));
    if (args.Contains("numbers")) File.WriteAllLines(Path.Combine(args[0], "numbers.txt"), Documents.Numbers().SelectMany(d => d.Lines.Prepend("# " + d.Name)));
});
if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
return ok ? 0 : 1;

static void DrawDocument(Func<System.Windows.Documents.FlowDocument> make, string to)
{
    var d = make();
    Draw(Documents.Viewer(d), to + ".png");
    var text = Documents.Lines(d).ToList();
    var (pages, where) = Documents.Pages(make());
    File.WriteAllLines(to + ".txt", text.Concat(where));
    Draw(pages, to + "-pages.png");
}

static void Draw(Visual v, string to)
{
    if (File.Exists(to)) File.Delete(to);
    var size = v is ContainerVisual c ? c.Children.Count != 0 ? (Size)VisualTreeHelper.GetDescendantBounds(c).BottomRight : c.ContentBounds.Size : default;
    if (v is FrameworkElement { Name: "InWindow" } shown)
    {
        // This one only comes to rest in a window. It stands beyond the screens, and nobody sees it.
        var w = new Window { Content = shown, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        w.Show();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Send, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
        size = shown.RenderSize;
    }
    else if (v is FrameworkElement e)
    {
        for (var i = 0; i < 2; i++)
        {
            e.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            e.Arrange(new(e.DesiredSize));
            e.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }
        size = e.RenderSize;
        if (Environment.GetEnvironmentVariable("TREE") != null) Tree(e, 0);
    }
    var b = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
    b.Render(v);
    var p = new PngBitmapEncoder();
    p.Frames.Add(BitmapFrame.Create(b));
    using var f = File.Create(to);
    p.Save(f);
}

static void Tree(DependencyObject o, int depth)
{
    Console.WriteLine(new string(' ', depth * 2) + o.GetType().Name + (o is UIElement u ? $" {u.DesiredSize} {u.RenderSize}" : ""));
    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Tree(VisualTreeHelper.GetChild(o, i), depth + 1);
}
