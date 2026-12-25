using System.Diagnostics;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Toolkits.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Real projects in the window, which are not part of this repository. SIXSEVEN_PROJECTS names their folder.</summary>
public sealed class LocalWindows(ITestOutputHelper output) : Desk
{
    public static TheoryData<string> Files() => new(Environment.GetEnvironmentVariable("SIXSEVEN_PROJECTS") is { Length: > 0 } f ? Directory.GetFiles(f, "*.knxproj") : [""]);

    private static List<T> Some<T>(IEnumerable<T> all, int most) { var l = all.ToList(); return l.Count <= most ? l : [.. Enumerable.Range(0, most).Select(i => l[i * l.Count / most])]; }

    [Theory, MemberData(nameof(Files))]
    public void Everything_can_be_seen(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        var folder = Directory.CreateTempSubdirectory("six-host-").FullName;
        On(() =>
        {
            var logged = Log.Lines.Count;
            var frame = new MainWindow(new Settings(Path.Combine(folder, "settings")), Path.Combine(folder, "cache"));
            frame.Show();
            var w = frame.Current;
            try {
            var time = Stopwatch.StartNew();
            Assert.True(w.Open(path));
            Settle();
            output.WriteLine($"opened in {time.ElapsedMilliseconds} ms");
            (double Most, double Sum, int Count, string Where) At(string where, Action what, (double Most, double Sum, int Count, string Where) so)
            {
                time.Restart();
                what();
                Settle();
                var t = time.Elapsed.TotalMilliseconds;
                return (Math.Max(so.Most, t), so.Sum + t, so.Count + 1, t > so.Most ? where : so.Where);
            }
            void Tell(string what, (double Most, double Sum, int Count, string Where) so) { if (so.Count > 0) output.WriteLine($"{what}: {so.Count}x {so.Sum / so.Count:0} ms, at most {so.Most:0} ms{(so.Most > 300 ? " in " + so.Where : "")}"); }

            var all = w.Tree.Items.Cast<ProjectNode>().SelectMany(t => t.All).ToList();
            void Go(ProjectNode n) { w.GoTo(n.Target!); Settle(); Assert.Same(n.Target, (w.Tree.SelectedItem as ProjectNode)?.Target); }
            (double, double, int, string) nodes = default, pages = default, changes = default;
            foreach (var n in Some(all.Where(n => n.Target != null), 50)) nodes = At(n.Text, () => Go(n), nodes);
            Tell("lines of the tree", nodes);
            time.Restart();
            if (all.Where(n => Tables.For(n) != null).MaxBy(n => Tables.For(n)!.Rows.Count) is { } big)
            {
                time.Restart();
                var rows = Tables.For(big)!.Rows.Count;
                var asked = time.ElapsedMilliseconds;
                time.Restart();
                Assert.True(w.SelectNode(n => n == big));
                Settle();
                output.WriteLine($"the largest table: {rows} rows, asked in {asked} ms, shown in {time.ElapsedMilliseconds} ms");
            }
            w.ParametersPage.Visibility = System.Windows.Visibility.Visible;
            w.ParametersPage.IsSelected = true;
            Settle();
            foreach (var n in Some(all.Where(n => n.Target is Device), 20))
            {
                Go(n);
                Settle();
                foreach (var p in w.Parameters.PageTree.Items.Cast<PageNode>().SelectMany(p => p.All).Take(12).ToList()) pages = At(n.Text + " " + p.Title, () => p.IsSelected = true, pages);
            }
            Tell("pages of parameters", pages);
            var i = 0;
            foreach (var n in all.Where(n => n.Target is Device).Take(20)) changes = At(n.Text, () => ((Device)n.Target!).Description = $"Changed {++i}", changes);
            Tell("changes", changes);
            while (w.Model!.File.History.Undoable.Count > 0) w.Model.File.History.Undo();
            Settle();
            Assert.Empty(Log.Lines.Skip(logged).Where(l => l.Level is "ERROR" or "GAP").Select(l => l.Text));
            } finally { WindowTests.Leave(frame); }
        });
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    /// <summary>A device that is given everything of another one with the same program shows the same, and gets all of its own back.</summary>
    [Theory, MemberData(nameof(Files))]
    public void Devices_take_what_others_have(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        using var file = KnxProject.Open(path);
        var all = new Model(file).Project.DefaultInstallation.AllDevices.Of<Device>().ToList();
        static string Seen(Device d) => string.Join('\n', d.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => $"{p.RefId} = {p.Value}")
            .Concat(d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => $"{o.RefId} {o.Text} {o.FunctionText} {o.Description} {o.ObjectSize} {Workbench.LinksOf(o)}")));
        var (pairs, left) = (0, 0);
        foreach (var same in all.Where(d => d.Program != null).GroupBy(d => d.Program!.Id))
            foreach (var (from, to) in same.Zip(same.Skip(1)).Take(4))
            {
                var (before, wanted) = (Seen(to), Seen(from));
                var (_, without) = new PasteOnto { From = from, To = [to], Parameters = true, Texts = true, Links = LinkRule.Replace }.Make();
                Assert.Equal(wanted, Seen(to));
                file.History.Undo();
                Assert.Equal(before, Seen(to));
                Assert.Equal(wanted, Seen(from));
                Assert.Empty(file.History.Undoable);
                (pairs, left) = (pairs + 1, left + without);
            }
        Assert.Equal(0, left);
        output.WriteLine($"{pairs} pairs");
    }
}
