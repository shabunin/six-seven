using System.Collections.Concurrent;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

/// <summary>
/// Plans the download of real programs, when SIXSEVEN_PRODUCTS names a folder with product databases. SIXSEVEN_ONLY names some of
/// the programs by their numbers, such as 9A1B,3342, and SIXSEVEN_SHOW=1 tells the steps of each.
/// </summary>
public sealed class DownloadSweep(ITestOutputHelper output)
{
    [Fact]
    public void Real_programs_have_a_plan()
    {
        if (Environment.GetEnvironmentVariable("SIXSEVEN_PRODUCTS") is not { Length: > 0 } folder) { Assert.Skip("SIXSEVEN_PRODUCTS is not set."); return; }
        var only = Environment.GetEnvironmentVariable("SIXSEVEN_ONLY")?.Split(',');
        var all = new List<CatalogEntry>();
        byte[]? master = null;
        var newest = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "*.knxprod", SearchOption.AllDirectories))
        {
            using var db = ProductDatabase.Open(f);
            all.AddRange(db.Entries().Select(e => e with { File = f }));
            // Some have only the masks that they need: the one with the most of them.
            if (db.Archive.Document("knx_master.xml")?.Root is { } data && data.Descendants().Count(x => x.Name.LocalName == "MaskVersion") is var v && v > newest) (newest, master) = (v, db.Archive.Read("knx_master.xml"));
        }
        var said = new ConcurrentBag<(string Error, string Program, string Steps)>();
        Parallel.ForEach(all.Where(e => e.ProgramNumber.Length > 0 && only?.Contains(e.ProgramNumber) != false).DistinctBy(e => (e.ManufacturerId, e.ProgramNumber, e.Version)), new ParallelOptions { MaxDegreeOfParallelism = 8 }, e =>
        {
            var name = $"{e.ManufacturerId} {e.ProgramNumber} {e.Version}";
            try
            {
                var m = new ProjectWorkspace(KnxProject.Create("Try", master!, "ThreeLevel", "MT-5", "MT-0"));
                var d = Workbench.AddDevices(m, e, null, 1)[0];
                var i = m.Project.DefaultInstallation;
                if (d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().FirstOrDefault() is { } o) Workbench.Link([o], [Workbench.GroupAddressOf(i, 1, "")]);
                name += $" {(string?)m.File.ProgramOf(d.Element())?.Xml.Attribute("MaskVersion")} {(string?)m.File.ProgramOf(d.Element())?.Xml.Attribute("LoadProcedureStyle")}";
                var plans = new[] { DownloadKind.Full, DownloadKind.Parameters, DownloadKind.Groups }.Select(k => DownloadPlan.Of(m.File, d.Element(), k)).ToList();
                said.Add(("", name, string.Join("\n", plans[0].Steps.Select(s => $"      {s}"))));
                m.File.Dispose();
            }
            catch (DownloadException x) { said.Add((x.Message, name, "")); }
            catch (Exception x) { said.Add(($"!! {x.GetType().Name} {x.Message} {x.StackTrace?.Split('\n').FirstOrDefault()}", name, "")); }
        });
        foreach (var g in said.GroupBy(s => s.Error).OrderBy(g => g.Key.Length > 0).ThenByDescending(g => g.Count()))
        {
            output.WriteLine($"{g.Count()} x {(g.Key.Length == 0 ? "can be loaded" : g.Key)}");
            foreach (var s in g.OrderBy(s => s.Program).Where(_ => g.Key.Length > 0 || only != null))
                output.WriteLine($"    {s.Program}" + (Environment.GetEnvironmentVariable("SIXSEVEN_SHOW") == "1" ? "\n" + s.Steps : ""));
        }
        Assert.DoesNotContain(said, s => s.Error.StartsWith("!!", StringComparison.Ordinal));
    }
}
