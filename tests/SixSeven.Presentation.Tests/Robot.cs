using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Portable.Windows;
using Keys = Portable.Windows.Keys;
using Mouse = Portable.Windows.Mouse;

namespace SixSeven.Presentation.Tests;

/// <summary>One thread with the only application, as a program has it. Nothing of it comes to the screen.</summary>
public static class Program
{
    private static readonly Dispatcher Thread = Start();

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var t = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ready.SetResult(Dispatcher.CurrentDispatcher);
            if (Environment.GetEnvironmentVariable("SPY") is { } spy) Spy(int.Parse(spy));
            Dispatcher.Run();
        }) { IsBackground = true };
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    }

    /// <summary>After so many seconds tells what keeps the thread busy, and ends the program.</summary>
    private static void Spy(int seconds)
    {
        var (start, left) = (Environment.TickCount64, int.Parse(Environment.GetEnvironmentVariable("SPIES") ?? "150"));
        void Say(string what)
        {
            if (Environment.TickCount64 - start < seconds * 1000L) return;
            Console.WriteLine("spy: " + what);
            if (--left == 0) Environment.Exit(3);
        }
        var name = typeof(DispatcherOperation).GetProperty("Name", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Dispatcher.CurrentDispatcher.Hooks.OperationStarted += (_, e) => Say($"{e.Operation.Priority} {name?.GetValue(e.Operation)}");
        ComponentDispatcher.ThreadFilterMessage += (ref MSG m, ref bool _) => Say($"message {m.message:X} {m.wParam:X} to {m.hwnd:X}");
    }

    /// <summary>LIMIT=seconds ends a test that takes longer, and shows where it was.</summary>
    private static void Limited(Action what)
    {
        if (Environment.GetEnvironmentVariable("LIMIT") is not { } seconds) { what(); return; }
        AppDomain.CurrentDomain.FirstChanceException += static (_, e) =>
        {
            if (e.Exception is not ThreadAbortException) return;
            Console.WriteLine("stuck at " + Environment.StackTrace);
            Environment.Exit(5);
        };
        using var over = new CancellationTokenSource(TimeSpan.FromSeconds(int.Parse(seconds)));
#pragma warning disable SYSLIB0046 // Made for exactly this: to get out of code that does not end.
        System.Runtime.ControlledExecution.Run(what, over.Token);
#pragma warning restore SYSLIB0046
    }

    public static T Get<T>(Func<T> what) { T got = default!; Do(() => got = what()); return got; }

    public static void Do(Action what)
    {
        Exception? failed = null;
        Thread.Invoke(() => { try { Limited(what); } catch (Exception e) { failed = e; } });
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }
}

/// <summary>Works with a window as its user would: with the mouse and the keys, at places on the screen.</summary>
public sealed class Robot : IDisposable
{
    public System.Windows.Window Window { get; }

    public Robot(object content, double width = 500, double height = 400)
    {
        _robots++;
        Window = content as System.Windows.Window ?? new System.Windows.Window { Content = content, Width = width, Height = height, Left = 100, Top = 100 };
        Window.Show();
        Wait();
    }
    public static Robot Of(string xaml) => new(Markup(xaml));

    public static object Markup(string xaml)
    {
        var context = new System.Windows.Markup.ParserContext();
        context.XmlnsDictionary.Add("", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
        context.XmlnsDictionary.Add("x", "http://schemas.microsoft.com/winfx/2006/xaml");
        return System.Windows.Markup.XamlReader.Parse(xaml, context);
    }

    public void Dispose() { Window.Close(); Wait(); }

    /// <summary>Lets everything happen that is on its way.</summary>
    public static void Wait(int milliseconds = 0)
    {
        var until = Environment.TickCount64 + milliseconds;
        do
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            if (milliseconds > 0) System.Threading.Thread.Sleep(5);
        }
        while (Environment.TickCount64 < until);
    }

    /// <summary>What the messages say that something brings up. Each of them gets its default answer.</summary>
    public static List<string> Said(Action what)
    {
        var said = new List<string>();
        HiddenHost.Answer = text => { said.Add(text); return null; };
        try { what(); Wait(); }
        finally { HiddenHost.Answer = null; }
        return said;
    }

    public T Get<T>(string name) where T : class => (T)Window.FindName(name) ?? (Window.Content as FrameworkElement)?.FindName(name) as T ?? throw new InvalidOperationException("No " + name);

    public static IEnumerable<T> All<T>(DependencyObject from) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var c = VisualTreeHelper.GetChild(from, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }
    public T First<T>(Func<T, bool>? which = null) where T : DependencyObject => All<T>(Window).First(which ?? (static _ => true));

    // The mouse.

    /// <summary>The time of the hand. It goes ahead by a second with each robot, or WPF would count on where the last one has clicked.</summary>
    private static int Clock => MessageQueue.Now + _robots * 1000;
    private static int _robots;

    private static (Portable.Windows.Window Window, int X, int Y) Place(UIElement e, double? x, double? y)
    {
        var p = e.PointToScreen(new(x ?? e.RenderSize.Width / 2, y ?? e.RenderSize.Height / 2));
        var source = (HwndSource)PresentationSource.FromVisual(e);
        return (Portable.Windows.Window.Find(source.Handle)!.Root, (int)Math.Floor(p.X), (int)Math.Floor(p.Y));
    }

    public Robot Move(UIElement to, double? x = null, double? y = null)
    {
        var (w, px, py) = Place(to, x, y);
        Mouse.Move(w, px, py);
        Say($"moved to {to} {px},{py}"); Wait();
        return this;
    }
    private static void Say(string what) { if (Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine(what); }
    /// <param name="at">When it happens. The program may hear of it later.</param>
    public Robot Press(UIElement on, bool down, double? x = null, double? y = null, int button = 0, int? at = null)
    {
        var (w, px, py) = Place(on, x, y);
        Mouse.Press(w, button, down, px, py, at ?? Clock);
        Say($"pressed {on} {down} {px},{py}"); Wait();
        return this;
    }
    public Robot Click(UIElement on, double? x = null, double? y = null, int button = 0) => Move(on, x, y).Press(on, true, x, y, button).Press(on, false, x, y, button);
    /// <param name="pause">The time between the two clicks in milliseconds.</param>
    public Robot DoubleClick(UIElement on, double? x = null, double? y = null, int pause = 100)
    {
        Move(on, x, y);
        var now = Clock;
        for (var i = 0; i < 4; i++) Press(on, i % 2 == 0, x, y, at: now + i / 2 * pause);
        return this;
    }
    public Robot Wheel(UIElement over, int by)
    {
        var (w, px, py) = Place(over, null, null);
        Mouse.Wheel(w, by, false, px, py);
        Wait();
        return this;
    }
    public Robot Drag(UIElement from, double x, double y, double byX, double byY)
    {
        Move(from, x, y);
        var (w, px, py) = Place(from, x, y);
        Mouse.Press(w, 0, true, px, py, Clock);
        Wait();
        for (var i = 1; i <= 4; i++) { Mouse.Move(w, (int)(px + byX * i / 4), (int)(py + byY * i / 4)); Wait(); }
        Mouse.Press(w, 0, false, (int)(px + byX), (int)(py + byY), Clock);
        Wait();
        return this;
    }

    // The keys.

    public Robot Type(string text)
    {
        foreach (var c in text)
        {
            var key = char.ToUpperInvariant(c) is >= 'A' and <= 'Z' or >= '0' and <= '9' ? char.ToUpperInvariant(c) : c == ' ' ? 0x20 : 0xC0;
            Portable.Windows.Window.Key(key, true);
            Portable.Windows.Window.Type(c.ToString());
            Portable.Windows.Window.Key(key, false);
            Wait();
        }
        return this;
    }
    public const int Back = 8, Tab = 9, Enter = 13, Escape = 27, End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Delete = 0x2E, F4 = 0x73, Alt = 0xA4, Ctrl = 0xA2, Shift = 0xA0;
    public Robot Key(params int[] keys)
    {
        foreach (var k in keys) Portable.Windows.Window.Key(k, true);
        foreach (var k in keys.Reverse()) Portable.Windows.Window.Key(k, false);
        Wait();
        return this;
    }
    public Robot Hold(int key, Action<Robot> meanwhile)
    {
        Portable.Windows.Window.Key(key, true);
        Wait();
        meanwhile(this);
        Portable.Windows.Window.Key(key, false);
        Wait();
        return this;
    }

    /// <summary>The colour of a point of the window, as it would be on the screen.</summary>
    public Color At(UIElement e, double x, double y)
    {
        var (w, px, py) = Place(e, x, y);
        var b = new SkiaSharp.SKBitmap(1, 1);
        using var c = new SkiaSharp.SKCanvas(b);
        var (ox, oy) = w.Origin;
        c.Translate(ox - px, oy - py);
        w.DrawWithInside(c);
        var p = b.GetPixel(0, 0);
        return Color.FromArgb(p.Alpha, p.Red, p.Green, p.Blue);
    }
}
