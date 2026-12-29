using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Native = Portable.Windows.Window;

namespace SixSeven.Toolkits.Tests;

/// <summary>A desktop in memory with the windows of a test on it, and a user who types and clicks. It is all on the port of WPF.</summary>
public abstract class Desk
{
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var t = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "ui" };
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    });

    private static readonly List<Window> Open = [];

    // Whether no test is at work on the thread of the windows.
    private static readonly ManualResetEventSlim Free = new(true);

    /// <summary>
    /// The time of the hand. WPF counts on when clicks come soon after each other at one place, and the test before this one may have ended
    /// with some there. So this clock goes ahead by a second with each test.
    /// </summary>
    protected static int Clock => Portable.Windows.MessageQueue.Now + _seconds * 1000;
    private static int _seconds;
    /// <summary>The next click is one of its own, and not the second one of a double click.</summary>
    protected static void Pause() => _seconds++;

    protected static void On(Action test, int seconds = 60)
    {
        // A test that runs out of its time goes on there all the same. One that began meanwhile would run inside of it, wherever
        // it waits, and both would see the windows of the other.
        if (!Free.Wait(TimeSpan.FromSeconds(seconds))) throw new TimeoutException("A test before this one has not come to its end yet.");
        Free.Reset();
        Pause();
        Exception? error = null;
        Ui.Value.BeginInvoke(() =>
        {
            try { test(); }
            catch (Exception e) { error = e; }
            finally
            {
                foreach (var w in Open.ToArray()) w.Close();
                Open.Clear();
                // What a test has left open must not lie over the windows of the next one, which would click into it. Not every
                // window lets itself be closed: an app may want to stay.
                foreach (var w in Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToArray()) w.Hide();
                Settle();
                Free.Set();
            }
        });
        if (!Free.Wait(TimeSpan.FromSeconds(seconds))) throw new TimeoutException($"The test does not come to an end. {Seen()}");
        if (error != null) ExceptionDispatchInfo.Throw(error);
    }

    /// <summary>What is on the screen when a test does not end. Mostly that is a window that nobody answers.</summary>
    private static string Seen()
    {
        try
        {
            var seen = Ui.Value.InvokeAsync(() => $"Open: {string.Join(", ", Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).Select(w => $"{w.GetType().Name} \"{w.Title}\""))}\n{Text}", DispatcherPriority.Send);
            return seen.Wait(TimeSpan.FromSeconds(5)) == DispatcherOperationStatus.Completed ? seen.Result : "The thread of the windows does not answer.";
        }
        // It must not take the place of the failure that it belongs to.
        catch (Exception e) { return $"What is open cannot be told: {e.Message}"; }
    }

    /// <summary>The same with the numbers and dates of one country, wherever the computer is.</summary>
    protected static void In(string country, Action test) => On(() =>
    {
        // What is set here stays with the thread, and the next test runs on it as well.
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new(country);
        try { test(); } finally { CultureInfo.CurrentCulture = before; }
    });

    /// <summary>Lets everything happen that is on its way.</summary>
    protected static void Settle(int milliseconds = 0)
    {
        var until = Environment.TickCount64 + milliseconds;
        do
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            if (milliseconds > 0) Thread.Sleep(5);
        }
        while (Environment.TickCount64 < until);
        // On a busy computer the last sleep can take long. What has become due in it happens now.
        if (milliseconds > 0) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    protected static Window Show(string title, UserControl page)
    {
        var w = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, Content = page, Left = 60, Top = 60 };
        Open.Add(w);
        w.Show();
        Settle();
        return w;
    }

    protected static T Named<T>(Window w, string name) where T : class => (T)((FrameworkElement)w.Content!).FindName(name)!;

    // ---------------------------------------------------------------- what is seen

    protected static IEnumerable<DependencyObject> Below(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            yield return c;
            foreach (var x in Below(c)) yield return x;
        }
    }

    protected static IEnumerable<Visual> Roots() => PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => !s.IsDisposed && s.Dispatcher == Dispatcher.CurrentDispatcher && s.RootVisual is UIElement { IsVisible: true }).Select(s => s.RootVisual!);

    private static string TextOf(DependencyObject v) => v switch
    {
        PasswordBox p => new string(p.PasswordChar, p.Password.Length),
        TextBox t => t.Text,
        TextBlock b => new TextRange(b.ContentStart, b.ContentEnd).Text,
        RichTextBox r => new TextRange(r.Document.ContentStart, r.Document.ContentEnd).Text,
        _ => "",
    };

    private static IEnumerable<(UIElement Element, string Text)> Texts() =>
        Roots().SelectMany(r => Below(r).Prepend(r)).OfType<UIElement>().Where(e => e.IsVisible).Select(e => (e, TextOf(e))).Where(x => x.Item2.Length > 0);

    protected static string Text => string.Join("\n", Texts().Select(t => t.Text));

    private static UIElement FindText(string text, int nth) => Texts().Where(t => t.Text.Contains(text, StringComparison.Ordinal)).Skip(nth).Select(t => t.Element).FirstOrDefault()
        ?? throw new InvalidOperationException($"\"{text}\" is not on the screen:\n{Text}");

    /// <summary>The middle of an element on the screen.</summary>
    protected static Point Place(UIElement e) => e.PointToScreen(new Point(e.RenderSize.Width / 2, e.RenderSize.Height / 2));
    protected static Point Find(string text, int nth = 0) => Place(FindText(text, nth));

    private static Native? WindowAt(Point at) => Native.At((int)at.X, (int)at.Y)?.Root;

    /// <summary>Whether a text can really be seen: nothing lies over it, and it is in the part of a list that is scrolled to.</summary>
    protected static bool Sees(string text)
    {
        foreach (var (e, t) in Texts())
        {
            if (t != text) continue;
            var at = Place(e);
            var source = (HwndSource)PresentationSource.FromVisual(e)!;
            if (WindowAt(at)?.Handle != source.Handle) continue;
            var root = (UIElement)source.RootVisual!;
            // Also where the mouse goes through it, but nothing that is hidden.
            Visual? hit = null;
            VisualTreeHelper.HitTest(root, d => d is UIElement { IsVisible: false } ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
                r => { hit = r.VisualHit as Visual; return HitTestResultBehavior.Stop; }, new PointHitTestParameters(root.PointFromScreen(at)));
            if (hit != null && (hit == e || e.IsAncestorOf(hit) || hit.IsAncestorOf(e))) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- what the user does

    /// <summary>Holds a key while something is done. It is let go of in any case: the keyboard is there for all tests that follow.</summary>
    protected static void Hold(int key, Action work)
    {
        try { Native.Key(key, true); work(); }
        finally { Native.Key(key, false); }
    }

    protected static void Press(int key, bool control = false)
    {
        if (control) Hold(0xA2, () => Hold(key, () => { })); else Hold(key, () => { });
        Settle();
    }
    protected const int Enter = 13, A = 'A';

    protected static void Type(string text)
    {
        foreach (var c in text)
        {
            var key = char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : c == ' ' ? 0x20 : 0xC0;
            Hold(key, () => Native.Type(c.ToString()));
            Settle();
        }
    }

    protected static void ClickAt(Point at, int times = 1, int button = 0)
    {
        var w = WindowAt(at) ?? throw new InvalidOperationException($"There is no window at {at}.");
        Portable.Windows.Mouse.Move(w, (int)at.X, (int)at.Y);
        Settle();
        // Two clicks are a double click, however busy the computer is.
        var now = Clock;
        for (var i = 0; i < times * 2; i++)
        {
            Portable.Windows.Mouse.Press(w, button, i % 2 == 0, (int)at.X, (int)at.Y, now + i * 40);
            Settle();
        }
    }

    protected static void Click(string text, int nth = 0, int times = 1) => ClickAt(Find(text, nth), times);
    protected static void Click(UIElement e, int times = 1, int button = 0) => ClickAt(Place(e), times, button);

    /// <summary>The hand goes on while WPF waits for the end of a drag with something to drop.</summary>
    /// <param name="before">What is done when the mouse is there, before the button is let go of.</param>
    protected static void Drag(Point from, Point to, int steps = 12, Action? before = null)
    {
        var w = WindowAt(from)!;
        Portable.Windows.Mouse.Move(w, (int)from.X, (int)from.Y);
        Settle();
        Portable.Windows.Mouse.Press(w, 0, true, (int)from.X, (int)from.Y, Clock);
        Settle();
        var (step, over) = (0, false);
        var hand = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(15) };
        hand.Tick += (_, _) =>
        {
            var at = from + (to - from) * Math.Min(++step, steps) / steps;
            if (step <= steps) { Portable.Windows.Mouse.Move(w, (int)at.X, (int)at.Y); return; }
            hand.Stop();
            try { before?.Invoke(); }
            finally
            {
                Portable.Windows.Mouse.Press(w, 0, false, (int)to.X, (int)to.Y, Clock);
                over = true;
            }
        };
        hand.Start();
        for (var i = 0; i < 100 && !over; i++) Settle(20);
        Settle();
    }

    /// <summary>The window as it would be on the screen, in a file.</summary>
    /// <param name="scale">How many dots there are for one of the window, for whoever wants to look closer.</param>
    protected static byte[]? Picture(Window w, int scale = 1) => Picture(new WindowInteropHelper(w).Handle, scale);

    /// <summary>What an open menu shows. It has a window of its own.</summary>
    protected static byte[]? Picture(Visual menu, int scale = 1) => PresentationSource.FromVisual(menu) is HwndSource source ? Picture(source.Handle, scale) : null;

    private static byte[]? Picture(nint handle, int scale)
    {
        if (Native.Find(handle) is not { } native) return null;
        using var b = new SkiaSharp.SKBitmap(native.Client.Width * scale, native.Client.Height * scale);
        using (var c = new SkiaSharp.SKCanvas(b))
        {
            c.Scale(scale);
            native.DrawWithInside(c);
        }
        using var data = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
