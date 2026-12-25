using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SixSeven.Toolkits.Tests;
using SixSeven.TryApps;

namespace SixSeven.Host.Tests;

public sealed class WebViewTests : Desk
{
    [Fact]
    public void The_browser_panel_renders_local_content_and_releases_the_controller() => On(() =>
    {
        try { _ = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { Assert.Skip("The WebView2 runtime is missing."); }
        var folder = Directory.CreateTempSubdirectory("six-edge-");
        var view = new WebView2();
        var window = new Window { Width = 480, Height = 320, Content = view };
        static void WaitFor(Func<bool> ready)
        {
            long end = Environment.TickCount64 + 20000;
            while (!ready() && Environment.TickCount64 < end) Settle(25);
            Assert.True(ready());
        }
        try
        {
            window.Show();
            var environment = CoreWebView2Environment.CreateAsync(userDataFolder: folder.FullName);
            WaitFor(() => environment.IsCompleted);
            var opening = view.EnsureCoreWebView2Async(environment.GetAwaiter().GetResult());
            WaitFor(() => opening.IsCompleted);
            opening.GetAwaiter().GetResult();
            view.CoreWebView2!.NavigateToString("<body style='background:teal'>Local panel</body>");
            WaitFor(() => PanelControls.Browser(view));
            Assert.NotNull(Assert.Single(view.Children.OfType<Image>()).Source);
            view.Dispose();
            Assert.Null(view.CoreWebView2);
            Assert.Throws<ObjectDisposedException>(() => { _ = view.EnsureCoreWebView2Async(); });
        }
        finally
        {
            view.Dispose();
            window.Close();
            for (int attempt = 0; attempt < 30; attempt++)
            {
                try { folder.Delete(true); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Settle(100); }
            }
        }
    }, 90);
}
