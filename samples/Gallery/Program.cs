using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using SixSeven.Host;

namespace Gallery;

/// <summary>Gallery [--ui wpf|console] shows the window. Gallery --picture file.png [page] writes how it looks on a desktop.</summary>
public static class Program
{
    /// <summary>What shows the window.</summary>
    public static string Drawer { get; private set; } = "";

    [STAThread]
    public static int Main(string[] args)
    {
        var at = Array.IndexOf(args, "--ui");
        Drawer = at >= 0 && at + 1 < args.Length ? args[at + 1] : Desktop.IsThere ? "wpf" : "console";
        if (at >= 0) args = [.. args[..at], .. args.Skip(at + 2)];
        if (args is ["--picture", var file, ..]) return Draw(file, args.Length > 2 ? int.Parse(args[2]) : 0);
        return Drawer == "console" ? Portable.Windows.On.TerminalHost.Run(Show) : Portable.Windows.On.AvaloniaHost.Run(Show);
    }

    private static int Show() => new Application().Run(new MainWindow());

    private static int Draw(string file, int page)
    {
        var w = new MainWindow();
        w.Show();
        w.Pages.SelectedIndex = page;
        // It draws from time to time, not after each change.
        for (var i = 0; i < 20; i++)
        {
            w.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(15);
        }
        var native = Portable.Windows.Window.Find(new WindowInteropHelper(w).Handle)!;
        using var b = new SkiaSharp.SKBitmap(native.Client.Width, native.Client.Height);
        using (var c = new SkiaSharp.SKCanvas(b)) native.DrawWithInside(c);
        using var data = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(file, data.ToArray());
        return 0;
    }
}
