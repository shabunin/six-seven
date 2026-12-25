using System.Diagnostics;
using System.Windows.Documents;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using HiddenHost = Portable.Windows.HiddenHost;

namespace SixSeven.Host.Tests;

// The project on paper.
public sealed partial class WindowTests
{
    private static string TextOf(FlowDocument d) => new TextRange(d.ContentStart, d.ContentEnd).Text;

    private void Report(IReadOnlyList<Device> selected, Action<ReportWindow> use)
    {
        var w = new ReportWindow(_frame, _window.Model!, selected);
        w.Show();
        Settle(50);
        try { use(w); } finally { w.Close(); }
    }
    private static void Tick(ReportWindow w, string text)
    {
        Click(Below(w).OfType<CheckBox>().Single(b => b.Content is string s && s.Replace("_", "") == text));
        Settle(50);
    }

    [Fact]
    public void A_report_has_the_chapters_that_are_wanted() => With(() =>
    {
        var m = Open();
        Report([], w =>
        {
            var text = TextOf(w.View.Document as FlowDocument ?? throw new InvalidOperationException());
            Assert.Contains("2 devices, 3 group addresses", text);
            foreach (var word in new[] { "Devices", "Two channels", "Test maker", "Buildings", "Kitchen", "Group addresses" }) Assert.Contains(word, text);
            Assert.DoesNotContain("Devices in detail", text);
            Tick(w, "Devices");
            Tick(w, "Parameters of devices");
            Tick(w, "Group objects of devices");
            text = TextOf((FlowDocument)w.View.Document);
            Assert.DoesNotContain("Order number", text);
            Assert.Contains("Channel B", text);
            Assert.Contains("Changed parameters", text);
            // The first device has nothing changed, the second has two channels.
            Assert.Contains("All are as the manufacturer has set them.", text);
        });
        Report([m.Project.Installations[0].AllDevices.Of<Device>().Single(d => d.Name == "Two channels")], w =>
        {
            var text = TextOf((FlowDocument)w.View.Document);
            Assert.DoesNotContain("All are as the manufacturer has set them.", text);
            Assert.Contains("Channel B", text[text.IndexOf("Devices in detail", StringComparison.Ordinal)..]);
        });
    });

    [Fact]
    public void A_report_becomes_a_file() => With(() =>
    {
        Open();
        var path = Path.Combine(_folder, "report.pdf");
        HiddenHost.Picker = _ => [path];
        try { Report([], w => { Click(Below(w).OfType<Button>().Single(b => b.Content is "Save as P_DF…")); Settle(); }); }
        finally { HiddenHost.Picker = null; }
        Assert.StartsWith("%PDF-", File.ReadAllText(path));
    });

    /// <summary>All of a real project, with every parameter. SIXSEVEN_KEEP names a folder for the files.</summary>
    [Theory, MemberData(nameof(LocalWindows.Files), MemberType = typeof(LocalWindows))]
    public void A_report_of_a_real_project(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        With(() =>
        {
            var watch = Stopwatch.StartNew();
            var m = new Model(KnxProject.Open(path));
            _window.Show(ProjectWorkspace.Of(m));
            var opened = watch.Elapsed;
            watch.Restart();
            var d = Host.Report.Of(ProjectWorkspace.Of(m), (Chapters)31, new(793.7, 1122.5));
            var made = watch.Elapsed;
            var pages = new ReportPages(d, m.Project.Name);
            TestContext.Current.TestOutputHelper?.WriteLine($"{Path.GetFileName(path)}: {pages.PageCount} pages, opened in {opened.TotalSeconds:0.0} s, made in {made.TotalSeconds:0.0} s, laid out in {(watch.Elapsed - made).TotalSeconds:0.0} s");
            Assert.True(pages.PageCount > 0);
            if (Environment.GetEnvironmentVariable("SIXSEVEN_KEEP") is not { Length: > 0 } keep) return;
            HiddenHost.Picker = _ => [Path.Combine(keep, Path.ChangeExtension(Path.GetFileName(path), "pdf"))];
            try { System.Printing.PrintQueue.CreateXpsDocumentWriter(new System.Printing.LocalPrintServer().GetPrintQueue("PDF file")).Write(pages); }
            finally { HiddenHost.Picker = null; }
        }, 900);
    }
}
