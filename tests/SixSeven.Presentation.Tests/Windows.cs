using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace SixSeven.Presentation.Tests;

public class Windows
{
    [Fact]
    public void AWindowTellsWhatHappensToIt() => Program.Do(() =>
    {
        var said = "";
        var w = new Window { Content = new Border(), Width = 300, Height = 200, Left = 50, Top = 60, Title = "One" };
        w.SourceInitialized += (_, _) => said += "source ";
        w.Loaded += (_, _) => said += "loaded ";
        w.Activated += (_, _) => said += "active ";
        w.ContentRendered += (_, _) => said += "drawn ";
        w.Closing += (_, _) => said += "closing ";
        w.Closed += (_, _) => said += "closed ";
        using (var r = new Robot(w))
        {
            Assert.Equal(new Rect(50, 60, 300, 200), w.RestoreBounds);
            Assert.Equal((300.0, 200.0), (w.ActualWidth, w.ActualHeight));
            var p = Portable.Windows.Window.Find(new System.Windows.Interop.WindowInteropHelper(w).Handle)!;
            Assert.Equal("One", p.Text);
            w.Title = "Two";
            Assert.Equal("Two", p.Text);
            (w.Left, w.Width) = (70, 400);
            Robot.Wait();
            Assert.Equal((70, 60, 400, 200), (p.Bounds.Left, p.Bounds.Top, p.Bounds.Width, p.Bounds.Height));
            w.WindowState = WindowState.Maximized;
            Robot.Wait();
            Assert.True(p.IsMaximized);
            Assert.True(w.ActualWidth > 700);
            w.WindowState = WindowState.Normal;
            Robot.Wait();
            Assert.Equal(400, w.ActualWidth);
        }
        Assert.Equal("source active loaded drawn closing closed ", said);
    });

    [Fact]
    public void AWindowMayGrowWithItsContent() => Program.Do(() =>
    {
        var b = new Border { Width = 123, Height = 45 };
        using var r = new Robot(new Window { SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Content = b });
        Assert.Equal((123.0, 45.0), (r.Window.ActualWidth, r.Window.ActualHeight));
        b.Width = 200;
        Robot.Wait();
        Assert.Equal(200, r.Window.ActualWidth);
    });

    [Fact]
    public void AWindowWithItsOwnFrameIsDraggedByIt() => Program.Do(() =>
    {
        var close = new Button { Content = "x", Width = 30, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        var clicks = 0;
        close.Click += (_, _) => clicks++;
        var w = new Window { Width = 300, Height = 200, Left = 100, Top = 100, Content = new Grid { Background = Brushes.White, Children = { close } } };
        WindowChrome.SetWindowChrome(w, new() { CaptionHeight = 30, ResizeBorderThickness = new(5) });
        using var r = new Robot(w);
        var root = (UIElement)w.Content;
        var native = Portable.Windows.Window.Find(new System.Windows.Interop.WindowInteropHelper(w).Handle)!;
        int Hit(int x, int y) => (int)native.Send(0x84, 0, Portable.Windows.Window.Pair(native.Bounds.Left + x, native.Bounds.Top + y));
        Assert.Equal(2, Hit(100, 15));
        Assert.Equal(1, Hit(100, 100));
        Assert.Equal(10, Hit(1, 100));
        Assert.Equal(17, Hit(299, 199));
        r.Click(close);
        Assert.Equal(1, clicks);
    });

    [Fact]
    public void AWindowThatGoesWithTheMouseDoesNotStayBehind() => Program.Do(() =>
    {
        using var r = new Robot(new Window { Content = new Border { Background = Brushes.White }, Width = 300, Height = 200, Left = 50, Top = 60 });
        var w = r.Window;
        var p = Portable.Windows.Window.Find(new WindowInteropHelper(w).Handle)!;
        Point grip = default;
        w.MouseDown += (_, e) => { grip = e.GetPosition(w); w.CaptureMouse(); };
        w.MouseMove += (_, e) =>
        {
            if (!w.IsMouseCaptured) return;
            var by = e.GetPosition(w) - grip;
            (w.Left, w.Top) = (w.Left + by.X, w.Top + by.Y);
        };
        w.MouseUp += (_, _) => w.ReleaseMouseCapture();
        Portable.Windows.Mouse.Move(p, 90, 110);
        Portable.Windows.Mouse.Press(p, 0, true, 90, 110);
        Robot.Wait();
        // All steps are equally long, so each finds the mouse at the same place of the window.
        for (var i = 1; i <= 4; i++)
        {
            Portable.Windows.Mouse.Move(p, 90 + 30 * i, 110 + 20 * i);
            Robot.Wait();
            Assert.Equal((50 + 30 * i, 60 + 20 * i), (p.Bounds.Left, p.Bounds.Top));
        }
        Portable.Windows.Mouse.Press(p, 0, false, 210, 190);
        Robot.Wait();
        Assert.Equal((170, 140), (p.Bounds.Left, p.Bounds.Top));
    });

    [Fact]
    public void OneWindowAtATimeIsActive() => Program.Do(() =>
    {
        using var a = new Robot(new TextBox());
        using var b = new Robot(new TextBox());
        Assert.True(b.Window.IsActive);
        Assert.False(a.Window.IsActive);
        ((TextBox)b.Window.Content).Focus();
        b.Type("b");
        a.Window.Activate();
        Robot.Wait();
        ((TextBox)a.Window.Content).Focus();
        a.Type("a");
        Assert.Equal("a", ((TextBox)a.Window.Content).Text);
        Assert.Equal("b", ((TextBox)b.Window.Content).Text);
        a.Window.Close();
        Robot.Wait();
        Assert.True(b.Window.IsActive);
    });

    [Fact]
    public void AnActiveWindowIsBeforeTheOthers() => Program.Do(() =>
    {
        Window Make(string name, Window? owner = null) { var w = new Window { Title = name, Owner = owner, Left = 100, Top = 100, Width = 300, Height = 200 }; w.Show(); Robot.Wait(); return w; }
        var (a, b) = (Make("a"), Make("b"));
        var tool = Make("tool of a", a);
        string AtFront() => new[] { a, b, tool }.Single(w => new System.Windows.Interop.WindowInteropHelper(w).Handle == Portable.Windows.Window.At(200, 200)!.Root.Handle).Title;
        Assert.Equal("tool of a", AtFront());
        b.Activate();
        Robot.Wait();
        Assert.Equal("b", AtFront());
        // What belongs to a window is always before it.
        a.Activate();
        Robot.Wait();
        Assert.Equal("tool of a", AtFront());
        tool.Hide();
        Assert.Equal("a", AtFront());
        b.Topmost = true;
        a.Activate();
        Robot.Wait();
        Assert.Equal("b", AtFront());
        a.Close();
        b.Close();
    });

    [Fact]
    public void AnOwnerTakesItsWindowsAlong() => Program.Do(() =>
    {
        var closed = 0;
        var a = new Robot(new Border());
        var b = new Window { Owner = a.Window, Width = 100, Height = 100 };
        b.Closed += (_, _) => closed++;
        b.Show();
        Robot.Wait();
        a.Window.Close();
        Robot.Wait();
        Assert.Equal(1, closed);
    });

    /// <summary>Long work says that it is done, from a thread that has no windows.</summary>
    [Fact]
    public void AMessageFromWorkInTheBackgroundIsShown() => Program.Do(() =>
    {
        using var r = new Robot(new Border());
        var (answer, isClean) = (0, false);
        var work = Task.Run(() =>
        {
            answer = Portable.Windows.Host.AskAbove!(null, "Go on?", "All lamps are found", 4);
            // The thread goes on to other work, and nothing of the window stays with it.
            isClean = Dispatcher.FromThread(Thread.CurrentThread) == null;
        }, TestContext.Current.CancellationToken);
        HwndSource? source = null;
        for (var i = 0; i < 200 && source == null; i++)
        {
            Robot.Wait();
            Thread.Sleep(10);
            if (Portable.Windows.Window.Everyone.FirstOrDefault(static w => w is { IsVisible: true, Text: "All lamps are found" }) is { } w) source = HwndSource.FromHwnd(w.Handle);
        }
        Assert.NotNull(source);
        Assert.False(source.CheckAccess());
        source.Dispatcher.Invoke(() => Robot.All<Button>(source.RootVisual).First().RaiseEvent(new(ButtonBase.ClickEvent)), DispatcherPriority.ContextIdle);
        for (var i = 0; i < 200 && !work.IsCompleted; i++) { Robot.Wait(); Thread.Sleep(10); }
        Assert.Equal((true, 6, true), (work.IsCompletedSuccessfully, answer, isClean));
    });

    /// <summary>The window for files names what is wrong with a name, and stays open.</summary>
    [Fact]
    public void AFileOrFolderThatCannotBeTakenIsNamed() => Program.Do(() =>
    {
        var folder = Directory.CreateTempSubdirectory("files-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "one.txt"), "1");
            string Take(Portable.Windows.Pick what, string name)
            {
                List<string> said = [];
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    var w = Application.Current.Windows.Cast<Window>().Single(static w => w.GetType().Name == "FileWindow");
                    Robot.All<TextBox>(w).Last(static t => t.IsVisible && t.Name.Length == 0).Text = name;
                    said = Robot.Said(() => Robot.All<Button>(w).Single(static b => b.IsDefault).RaiseEvent(new(ButtonBase.ClickEvent)));
                    w.Close();
                });
                Assert.Empty(Portable.Windows.Host.PickAbove!(null, what with { Start = folder })!);
                return Assert.Single(said);
            }
            Assert.Equal($"The file {Path.Combine(folder, "two.txt")} does not exist.", Take(new("Open"), "two.txt"));
            Assert.Equal($"The folder {Path.Combine(folder, "more")} does not exist.", Take(new("Select folder", Folder: true), "more"));
            Assert.Equal($"The folder {Path.Combine(folder, "more")} does not exist.", Take(new("Save as", Save: true), Path.Combine("more", "one.txt")));
            Assert.Equal("one.txt already exists. Replace it?", Take(new("Save as", Save: true), "one.txt"));
        }
        finally { Directory.Delete(folder, true); }
    });

    /// <summary>
    /// A window may belong to a window of another thread. It goes with its owner, and it goes on its own thread: there it
    /// hears of it, so that it is closed, and what waits for that goes on.
    /// </summary>
    [Fact]
    public void AWindowOfAnotherThreadGoesWithItsOwner() => Program.Do(() =>
    {
        var r = new Robot(new Border());
        var owner = new WindowInteropHelper(r.Window).Handle;
        using var shown = new ManualResetEventSlim();
        var closedOn = 0;
        var thread = new Thread(() =>
        {
            var owned = new System.Windows.Window { Content = new Border(), Width = 200, Height = 100 };
            new WindowInteropHelper(owned).Owner = owner;
            owned.Closed += (_, _) => { closedOn = Environment.CurrentManagedThreadId; Dispatcher.CurrentDispatcher.InvokeShutdown(); };
            owned.Show();
            shown.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        for (var i = 0; i < 500 && !shown.IsSet; i++) { Robot.Wait(); Thread.Sleep(10); }
        Assert.True(shown.IsSet);
        r.Dispose();
        for (var i = 0; i < 500 && thread.IsAlive; i++) { Robot.Wait(); Thread.Sleep(10); }
        Assert.Equal((false, thread.ManagedThreadId), (thread.IsAlive, closedOn));
    });

    [Fact]
    public void WorkFromOtherThreadsComesBack() => Program.Do(() =>
    {
        var t = new TextBlock();
        using var r = new Robot(t);
        var frame = new DispatcherFrame();
        Task.Run(() =>
        {
            t.Dispatcher.Invoke(() => t.Text = "a");
            t.Dispatcher.BeginInvoke(() => { t.Text += "b"; frame.Continue = false; });
        });
        Dispatcher.PushFrame(frame);
        Assert.Equal("ab", t.Text);
        async Task Later() { await Task.Delay(20); t.Text += "c"; frame.Continue = false; }
        frame = new();
        _ = Later();
        Dispatcher.PushFrame(frame);
        Assert.Equal("abc", t.Text);
    });

    [Fact]
    public void PicturesAreReadAndWritten() => Program.Do(() =>
    {
        var v = new DrawingVisual();
        using (var c = v.RenderOpen())
        {
            c.DrawRectangle(Brushes.Red, null, new(0, 0, 10, 10));
            c.DrawRectangle(Brushes.Blue, null, new(10, 0, 10, 10));
        }
        var b = new RenderTargetBitmap(20, 10, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        foreach (BitmapEncoder e in new BitmapEncoder[] { new PngBitmapEncoder(), new BmpBitmapEncoder(), new TiffBitmapEncoder(), new GifBitmapEncoder(), new JpegBitmapEncoder { QualityLevel = 100 } })
        {
            e.Frames.Add(BitmapFrame.Create(b));
            using var s = new MemoryStream();
            e.Save(s);
            s.Position = 0;
            var back = new FormatConvertedBitmap(BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
            Assert.Equal((20, 10), (back.PixelWidth, back.PixelHeight));
            var p = new byte[20 * 4 * 10];
            back.CopyPixels(p, 80, 0);
            Assert.True(p[2 * 4 + 2] > 200 && p[2 * 4] < 60, e.GetType().Name);
            Assert.True(p[17 * 4] > 200 && p[17 * 4 + 2] < 60, e.GetType().Name);
        }
        var w = new WriteableBitmap(4, 4, 96, 96, PixelFormats.Bgr32, null);
        w.WritePixels(new(1, 1, 2, 2), Enumerable.Repeat((byte)255, 16).ToArray(), 8, 0);
        using var r = new Robot(new Image { Source = w, Width = 40, Height = 40, Stretch = Stretch.Fill });
        var i = (Image)r.Window.Content;
        Assert.Equal(Colors.White, r.At(i, 20, 20));
        Assert.Equal(Colors.Black, r.At(i, 2, 2));
        w.WritePixels(new(0, 0, 1, 1), new byte[] { 0, 0, 255, 0 }, 4, 0);
        // It comes with the next frame.
        Robot.Wait(100);
        Assert.Equal(Colors.Red, r.At(i, 2, 2));
    });

    /// <summary>Libraries that make PDF files write a picture as BMP first, and look into its header themselves.</summary>
    [Fact]
    public void ABmpHasTheBitsOfItsPicture() => Program.Do(() =>
    {
        // White, but for the last three points of each row. The rows are not a whole number of bytes long.
        var points = Enumerable.Range(0, 11 * 3 * 3).Select(i => (byte)(i / 3 % 11 < 8 ? 255 : 0)).ToArray();
        var picture = BitmapSource.Create(11, 3, 96, 96, PixelFormats.Bgr24, null, points, 33);
        var colors = new BitmapPalette([Colors.Black, Colors.White]);
        foreach (var (format, bits) in new[]
        {
            (PixelFormats.Bgra32, 32), (PixelFormats.Pbgra32, 32), (PixelFormats.Bgr32, 32), (PixelFormats.Bgr24, 24), (PixelFormats.Rgb24, 24), (PixelFormats.Gray8, 8), (PixelFormats.Gray4, 4),
            (PixelFormats.Gray2, 4), (PixelFormats.BlackWhite, 1), (PixelFormats.Indexed8, 8), (PixelFormats.Indexed4, 4), (PixelFormats.Indexed2, 4), (PixelFormats.Indexed1, 1),
        })
        {
            var made = new FormatConvertedBitmap(picture, format, format.ToString().StartsWith("Indexed", StringComparison.Ordinal) ? colors : null, 0);
            Assert.Equal(format, made.Format);
            var e = new BmpBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(made));
            using var s = new MemoryStream();
            e.Save(s);
            var file = s.ToArray();
            int At(int at) => BitConverter.ToInt32(file, at);
            Assert.Equal((format, bits), (format, BitConverter.ToInt16(file, 28)));
            Assert.Equal((file.Length, 40, 11, 3, 0), (At(2), At(14), At(18), At(22), At(30)));
            Assert.Equal((54 + 4 * At(46), true), (At(10), At(46) <= (bits < 24 ? 1 << bits : 0)));
            s.Position = 0;
            var back = new byte[33 * 3];
            new FormatConvertedBitmap(BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgr24, null, 0).CopyPixels(back, 33, 0);
            Assert.Equal((format, Convert.ToHexString(points)), (format, Convert.ToHexString(back)));
        }
    });

    [Fact]
    public void RichTextIsEdited() => Program.Do(() =>
    {
        var t = new RichTextBox { Width = 300, Height = 100 };
        using var r = new Robot(t);
        r.Click(t, 20, 20).Type("bold ").Key(Robot.Ctrl, 'B').Type("text");
        var range = new TextRange(t.Document.ContentStart, t.Document.ContentEnd);
        Assert.Equal("bold text\r\n", range.Text);
        var runs = ((Paragraph)t.Document.Blocks.FirstBlock).Inlines.ToArray();
        Assert.Equal(FontWeights.Bold, runs[^1].FontWeight);
        using var s = new MemoryStream();
        range.Save(s, DataFormats.Rtf);
        Assert.Contains("\\b", System.Text.Encoding.ASCII.GetString(s.ToArray()));
    });

    [Fact]
    public void PasswordsAreHidden() => Program.Do(() =>
    {
        var p = new PasswordBox { Width = 100 };
        using var r = new Robot(p);
        r.Click(p).Type("secret");
        Assert.Equal("secret", p.Password);
    });
}
