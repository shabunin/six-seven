using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

/// <summary>
/// Tries the update with real programs, when SIXSEVEN_PRODUCTS names a folder with product databases. SIXSEVEN_ONLY names some of
/// the programs by their numbers, such as 9A1B,3342, and SIXSEVEN_SHOW=1 tells each group object.
/// </summary>
public sealed class ProgramUpdateSweep(ITestOutputHelper output)
{
    [Fact]
    public void Real_programs_go_up_and_down()
    {
        if (Environment.GetEnvironmentVariable("SIXSEVEN_PRODUCTS") is not { Length: > 0 } folder) { Assert.Skip("SIXSEVEN_PRODUCTS is not set."); return; }
        var all = new List<CatalogEntry>();
        byte[]? master = null;
        var newest = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "*.knxprod", SearchOption.AllDirectories))
        {
            using var db = ProductDatabase.Open(f);
            all.AddRange(db.Entries().Select(e => e with { File = f }));
            if (db.Archive.Document("knx_master.xml")?.Root?.Elements().First() is { } data && (int?)data.Attribute("Version") is { } v && v > newest) (newest, master) = (v, db.Archive.Read("knx_master.xml"));
        }
        void Say(string text) => output.WriteLine(text);
        var failed = new List<string>();
        foreach (var pair in all.Where(e => e.Version.Length > 0 && (Environment.GetEnvironmentVariable("SIXSEVEN_ONLY") is not { } only || only.Split(',').Contains(e.ProgramNumber))).GroupBy(e => (e.ManufacturerId, e.ProgramNumber)).Where(g => g.Select(e => e.Version).Distinct().Count() > 1))
        {
            var two = pair.DistinctBy(e => e.Version).OrderBy(e => e.Version, StringComparer.Ordinal).ToList();
            foreach (var (from, to) in new[] { (two[0], two[^1]), (two[^1], two[0]) })
            {
                var name = $"{from.ManufacturerId} {from.ProgramNumber} {from.Version} -> {to.Version}";
                try
                {
                    var m = new ProjectWorkspace(KnxProject.Create("Try", master!, "ThreeLevel", "MT-5", "MT-0"));
                    var d = Workbench.AddDevices(m, from, null, 1)[0];
                    var i = m.Project.DefaultInstallation;
                    // Some values that are not the default, and a link for each object.
                    var changed = 0;
                    var start = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var p in new DeviceConfiguration(m.File, d.Element(), m.File.ProgramOf(d.Element())!).Pages().SelectMany(p => p.All).SelectMany(p => p.Items).OfType<ParameterItem>().Where(p => !p.IsReadOnly && p.Format.Kind == ValueKind.Choice).ToList())
                    {
                        if (changed > 12 || p.Format.Choices.FirstOrDefault(c => c.Value != p.Value) is not { } other) continue;
                        try { new DeviceConfiguration(m.File, d.Element(), m.File.ProgramOf(d.Element())!).Set([new(p.Reference, other.Value)]); changed++; }
                        catch (ValueException) { }
                    }
                    d = i.AllDevices.Of<Device>().Single();
                    var n = 1;
                    foreach (var o in d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().ToList()) Workbench.Link([o], [Workbench.GroupAddressOf(i, n++, "")]);
                    Say($"  made ready in {start.Elapsed.TotalSeconds:0.0} s, {n - 1} objects");
                    var before = m.File.Data.ToString();
                    var had = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => $"{o.ReferenceId()} n{o.Number} {o.ObjectSize} links {o.Connectors.Count}").ToList();
                    var time = System.Diagnostics.Stopwatch.StartNew();
                    var report = new ProgramUpdate(m).Do([d], to)[0];
                    var lines = report.Lost.Count;
                    Say($"{name}: {changed} changed, {report.Parameters} parameters, {report.Links} of {n - 1} links, {lines} lost, {report.Added.Count} new, {time.Elapsed.TotalSeconds:0.0} s");
                    foreach (var l in report.Lost.Take(6)) Say($"    {l}");
                    // All links are either there or named.
                    if (Environment.GetEnvironmentVariable("SIXSEVEN_SHOW") == "1") { foreach (var h in had) Say("  was " + h); foreach (var o in d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>()) Say($"  now {o.ReferenceId()} n{o.Number} {o.ObjectSize} links {o.Connectors.Count}"); }
                    var now = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Sum(o => o.Connectors.Count);
                    if (now != report.Links || now + report.Lost.Count(l => l.Contains("its links are gone", StringComparison.Ordinal)) != n - 1) failed.Add($"{name}: {now} links");
                    try { _ = new DeviceJob(m.File, d.Element(), DeviceTask.Program); } catch (DownloadException e) { Say($"    download: {e.Message}"); }
                    m.File.History.Undo();
                    if (m.File.Data.ToString() != before) failed.Add($"{name}: Undo does not bring it back");
                    m.File.Dispose();
                }
                catch (Exception e) when (e is not Xunit.Sdk.XunitException) { failed.Add($"{name}: {e.GetType().Name} {e.Message}"); }
            }
        }
        Assert.Empty(failed);
    }
}
