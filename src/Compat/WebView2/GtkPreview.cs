using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace Microsoft.Web.WebView2.Wpf;

public interface IWebView2 : IDisposable
{
    CoreWebView2? CoreWebView2 { get; }
    Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null);
}

public sealed class WebView2 : Grid, IWebView2
{
    private readonly Image _preview = new() { Stretch = System.Windows.Media.Stretch.Uniform };
    public CoreWebView2? CoreWebView2 { get; private set; }

    public WebView2()
    {
        if (Portable.Windows.Desktop.Main.Host is not Portable.Windows.HiddenHost)
            throw new PlatformNotSupportedException("The WebKit preview is available only in the test host.");
        Children.Add(_preview);
        Unloaded += (_, _) => Dispose();
    }

    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null)
    {
        CoreWebView2 ??= new(Show, error => throw new InvalidOperationException(error));
        return Task.CompletedTask;
    }

    private void Show(byte[] png)
    {
        using var stream = new MemoryStream(png);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        _preview.Source = bitmap;
    }

    public void Dispose()
    {
        CoreWebView2?.Dispose();
        CoreWebView2 = null;
    }
}
