using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Microsoft.Web.WebView2.Wpf;

// The subset used by panels that supply their own environment and work through CoreWebView2.
public interface IWebView2 : IDisposable
{
    CoreWebView2? CoreWebView2 { get; }
    Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null);
}

/// <summary>Hosts the Edge controller directly. The portable presentation layer has no native HwndHost.</summary>
public sealed class WebView2 : Grid, IWebView2
{
    private readonly Image _preview = new() { Stretch = System.Windows.Media.Stretch.Fill };
    private readonly DispatcherTimer _timer;
    private readonly bool _hidden = !Portable.Windows.Host.Current.ShowsOthers;
    private CoreWebView2Controller? _controller;
    private Task? _creating;
    private nint _parent;
    private bool _disposed, _loaded, _capturing, _pumping;
    private long _next;

    public WebView2()
    {
        if (_hidden) Children.Add(_preview);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += Tick;
        _timer.Start();
        Loaded += (_, _) => { if (!_disposed) _timer.Start(); };
        Unloaded += (_, _) =>
        {
            if (_controller != null) _controller.IsVisible = false;
            _timer.Stop();
        };
    }

    public CoreWebView2? CoreWebView2 => _controller?.CoreWebView2;
    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        VerifyAccess();
        return _creating ??= Create(environment);
    }

    private async Task Create(CoreWebView2Environment? environment)
    {
        environment ??= await CoreWebView2Environment.CreateAsync();
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Edge requires a real HWND, even when the host only takes snapshots.
        _parent = CreateWindowExW(0, "STATIC", null, unchecked((int)0x80000000), 0, 0, 1200, 900, 0, 0, 0, 0);
        if (_parent == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        var controller = await environment.CreateCoreWebView2ControllerAsync(_parent);
        if (_disposed) { controller.Close(); return; }
        _controller = controller;
        controller.CoreWebView2.NavigationStarting += (_, _) => { _loaded = false; _preview.Source = null; };
        controller.CoreWebView2.NavigationCompleted += (_, e) => _loaded = e.IsSuccess;
        Position(controller);
    }

    private void Position(CoreWebView2Controller controller)
    {
        if (!IsVisible || ActualWidth < 1 || ActualHeight < 1 || PresentationSource.FromVisual(this) is not HwndSource source)
        {
            if (controller.IsVisible) controller.IsVisible = false;
            return;
        }
        var point = TranslatePoint(new Point(), (UIElement)source.RootVisual);
        var scale = source.CompositionTarget.TransformToDevice;
        if (!_hidden && controller.ParentWindow != source.Handle) controller.ParentWindow = source.Handle;
        var area = new System.Drawing.Rectangle(_hidden ? 0 : (int)(point.X * scale.M11), _hidden ? 0 : (int)(point.Y * scale.M22),
            (int)(ActualWidth * scale.M11), (int)(ActualHeight * scale.M22));
        if (controller.Bounds != area) controller.Bounds = area;
        if (!controller.IsVisible) controller.IsVisible = true;
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (_disposed || _pumping) return;
        _pumping = true;
        try
        {
            // The portable Dispatcher pumps its own queue. Edge posts to the Windows STA queue.
            for (int i = 0; i < 100 && PeekMessageW(out var message, 0, 0, 0, 1); i++)
            {
                if (message.Id == 0x12) { PostQuitMessage((int)message.W); break; }
                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
            if (_controller is not { } controller) return;
            Position(controller);
            if (_hidden && _loaded && !_capturing && controller.IsVisible && Environment.TickCount64 >= _next)
                Capture(controller.CoreWebView2);
        }
        finally { _pumping = false; }
    }

    private async void Capture(CoreWebView2 browser)
    {
        _capturing = true;
        try
        {
            using var png = new MemoryStream();
            await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png);
            if (_disposed || !_loaded) return;
            png.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = png;
            bitmap.EndInit();
            _preview.Source = bitmap;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException) { if (!_disposed) throw; }
        finally { _capturing = false; _next = Environment.TickCount64 + 500; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
        _controller?.Close();
        _controller = null;
        if (_parent != 0) DestroyWindow(_parent);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public int Id; public nint W, L; public uint Time; public int X, Y, Private; }
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowExW(int ex, string kind, string? title, int style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint data);
    [DllImport("user32")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] private static extern bool PeekMessageW(out Message m, nint hwnd, int first, int last, int remove);
    [DllImport("user32")] private static extern bool TranslateMessage(ref Message m);
    [DllImport("user32")] private static extern nint DispatchMessageW(ref Message m);
    [DllImport("user32")] private static extern void PostQuitMessage(int exit);
}
