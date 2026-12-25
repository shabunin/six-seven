using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SixSeven.Toolkits.Tests;
using SixSeven.TryApps;

namespace SixSeven.Host.Tests;

public sealed class WebKitPreviewTests : Desk
{
    [Fact]
    public void The_preview_loads_a_local_mapping_and_exchanges_messages()
    {
        if (!File.Exists("/usr/bin/xvfb-run") || !File.Exists("/usr/bin/python3"))
            Assert.Skip("The WebKit preview needs Python and Xvfb.");
        using var probe = System.Diagnostics.Process.Start("/usr/bin/python3",
            "-I -c \"import gi, cairo; gi.require_version('WebKit2', '4.1'); from gi.repository import WebKit2, Gtk\"")!;
        probe.WaitForExit();
        if (probe.ExitCode != 0) Assert.Skip("The WebKitGTK bindings are missing.");
        On(() =>
        {
            var folder = Directory.CreateTempSubdirectory("preview-");
            using var view = new WebView2();
            var window = new Window { Width = 480, Height = 320, Content = view };
            try
            {
                File.WriteAllText(Path.Combine(folder.FullName, "index.html"), """
                    <body style="background:teal">Local panel<script>
                    chrome.webview.addEventListener("message", e => chrome.webview.postMessage(e.data));
                    chrome.webview.postMessage("ready");
                    </script></body>
                    """);
                window.Show();
                view.EnsureCoreWebView2Async().GetAwaiter().GetResult();
                var browser = view.CoreWebView2!;
                string? reply = null;
                browser.WebMessageReceived += (_, message) =>
                {
                    if (message.WebMessageAsJson == "\"ready\"") browser.PostWebMessageAsJson("42");
                    else reply = message.WebMessageAsJson;
                };
                browser.SetVirtualHostNameToFolderMapping("local.test", folder.FullName, CoreWebView2HostResourceAccessKind.Allow);
                Assert.Throws<NotSupportedException>(() => browser.Navigate("https://unmapped.test/"));
                browser.Navigate("https://local.test/index.html");
                long end = Environment.TickCount64 + 30000;
                while ((reply == null || !PanelControls.Browser(view)) && Environment.TickCount64 < end) Settle(25);
                Assert.Equal("42", reply);
                Assert.True(PanelControls.Browser(view));
            }
            finally
            {
                window.Close();
                view.Dispose();
                folder.Delete(true);
            }
        }, 90);
    }
}
