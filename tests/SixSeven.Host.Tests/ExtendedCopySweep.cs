using System.Diagnostics;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Copies the largest things of real projects, in memory only. SIXSEVEN_PROJECTS names the folder that they are in.</summary>
public sealed class ExtendedCopySweep(ITestOutputHelper output)
{
    public static TheoryData<string> Files() => new(Environment.GetEnvironmentVariable("SIXSEVEN_PROJECTS") is { Length: > 0 } f ? Directory.GetFiles(f, "*.knxproj") : [""]);

    [Theory]
    [MemberData(nameof(Files))]
    public void Copies_are_whole_and_can_be_taken_back(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        KnxProject file;
        try { file = KnxProject.Open(path); } catch (Exception e) when (e is PasswordException or InvalidDataException) { Assert.Skip("It has a password."); return; }
        using var _ = file;
        var m = new ProjectWorkspace(file);
        var i = m.Project.DefaultInstallation;
        static DomObject? Largest(IEnumerable<DomObject> all) => all.MaxBy(o => o.Element().DescendantsAndSelf().Count());
        var lines = i.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()).ToList();
        DomObject?[] sources =
        [
            Largest(i.Areas.Of<Area>()), Largest(lines), Largest(lines.SelectMany(l => l.Segments.Of<Segment>())), Largest(i.AllDevices.Of<Device>()),
            Largest(i.GroupRanges.Of<GroupRange>()), Largest(i.AllGroupAddresses.Of<GroupAddress>()), Largest(i.Buildings.Of<BuildingPart>()), Largest(i.Trades.Of<Trade>()),
        ];
        // In a project of ETS 5 the line is its own and only segment.
        foreach (var source in sources.OfType<DomObject>().Where(ExtendedCopy.CanCopy))
            foreach (var isNew in new[] { false, true })
            {
                var copy = new ExtendedCopy([source]) { Count = 2 };
                if (isNew)
                {
                    foreach (var level in new[] { CopyLevel.Associations, CopyLevel.MiddleGroups, CopyLevel.BuildingParts }) copy[level].Mode = CopyMode.Create;
                    foreach (var level in new[] { CopyLevel.MainGroups, CopyLevel.MiddleGroups }) copy[level].Reuses = true;
                }
                var before = Text();
                var time = Stopwatch.StartNew();
                CopyPlan plan;
                try { plan = copy.Plan(); }
                catch (ValueException e) { output.WriteLine($"{source.GetType().Name} {isNew}: {e.Message}"); continue; }
                var nodes = plan.Preview();
                Assert.True(before == Text(), "The plan has changed something: " + Difference(before, Text()));
                var planned = time.Elapsed.TotalSeconds;
                copy.Make();
                output.WriteLine($"{source.GetType().Name} {isNew}: {plan.Items.Count} items ({plan.Items.Count(x => x.IsMoved)} moved), planned in {planned:0.00} s, made in {time.Elapsed.TotalSeconds - planned:0.00} s");
                // Modules in devices have short identifiers, which are the same in many devices.
                var ids = m.File.Data.Descendants().Attributes("Id").Select(a => a.Value).Where(x => x.StartsWith("P-", StringComparison.Ordinal)).ToList();
                Unique(ids);
                Unique(i.AllGroupAddresses.Of<GroupAddress>().Select(g => (int)g.Address));
                foreach (var l in i.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>())) Unique(l.AllDevicesInLine.Of<Device>().Select(d => d.Address ?? -1).Where(a => a >= 0));
                Unique(m.File.Data.Descendants().Where(e => e.Name.LocalName == "DeviceInstanceRef" && e.Parent!.Name.LocalName is "Space" or "BuildingPart").Select(e => (string)e.Attribute("RefId")!));
                // Everything that is pointed at is there.
                var known = ids.ToHashSet();
                Assert.All(m.File.Data.Descendants().Where(e => e.Name.LocalName is "DeviceInstanceRef" or "GroupAddressRef").Attributes("RefId"), a => Assert.True(known.Contains(a.Value) || before.Contains($"RefId=\"{a.Value}\"", StringComparison.Ordinal)));
                Assert.Empty(EtsHabits.New(m.File, path));
                m.File.History.Undo();
                Assert.True(before == Text(), "It is not as before: " + Difference(before, Text()));
            }

        // Taking back puts an attribute at the end, and the order means nothing.
        string Text()
        {
            var all = new XElement(m.File.Data);
            foreach (var e in all.DescendantsAndSelf()) e.ReplaceAttributes(e.Attributes().OrderBy(a => a.Name.LocalName, StringComparer.Ordinal).ToList());
            return all.ToString();
        }
        static string Difference(string a, string b)
        {
            var (x, y) = (a.Split('\n'), b.Split('\n'));
            var at = Enumerable.Range(0, Math.Min(x.Length, y.Length)).FirstOrDefault(n => x[n] != y[n]);
            return $"line {at} of {x.Length} and {y.Length}: {x[at].Trim()} | {y[at].Trim()}";
        }
        static void Unique<T>(IEnumerable<T> all) { var list = all.ToList(); Assert.True(list.Count == list.Distinct().Count(), "Something is there twice: " + string.Join(", ", list.GroupBy(x => x).Where(g => g.Count() > 1).Take(5).Select(g => g.Key))); }
    }
}
