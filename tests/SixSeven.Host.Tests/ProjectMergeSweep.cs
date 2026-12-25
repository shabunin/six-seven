using System.Diagnostics;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Splits real projects, works in both files and merges them. SIXSEVEN_PROJECTS names the folder with the projects.</summary>
public sealed class ProjectMergeSweep(ITestOutputHelper output)
{
    public static TheoryData<string> Files() => new(Environment.GetEnvironmentVariable("SIXSEVEN_PROJECTS") is { Length: > 0 } f ? Directory.GetFiles(f, "*.knxproj") : [""]);

    /// <summary>All that a project says, without an order. A device goes by its address, for its identifier may be another one.</summary>
    private static string Text(ProjectWorkspace m)
    {
        var names = new Dictionary<string, string>();
        foreach (var d in m.File.Data.Descendants().Where(e => e.Name.LocalName == "DeviceInstance")) names[(string)d.Attribute("Id")!] = d.Attribute("Address") == null ? $"{(string?)d.Attribute("Puid")}" : string.Join(".", d.AncestorsAndSelf().Where(a => a.Name.LocalName is "Area" or "Line" or "DeviceInstance").Select(a => (string?)a.Attribute("Address")).Reverse());
        string Value(string value)
        {
            if (names.TryGetValue(value, out var name)) return name;
            var end = value.StartsWith(m.File.Id, StringComparison.Ordinal) && value.IndexOf('_') is var i and > 0 ? value.IndexOf('_', i + 1) : -1;
            return end > 0 && names.TryGetValue(value[..end], out name) ? name + value[end..] : value;
        }
        return string.Join("\n", m.File.Data.DescendantsAndSelf().Select(e => $"{e.Name.LocalName} {string.Join(' ', e.Attributes().Where(a => a.Name.LocalName is not ("LastModified" or "Puid")).Select(a => $"{a.Name.LocalName}={Value(a.Value)}").Order(StringComparer.Ordinal))}").Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Work_in_two_files_comes_together(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        KnxProject file;
        try { file = KnxProject.Open(path); } catch (Exception e) when (e is PasswordException or InvalidDataException) { Assert.Skip("It has a password."); return; }
        using var _ = file;
        var m = new ProjectWorkspace(file);
        var folder = Directory.CreateTempSubdirectory("six-merge-").FullName;
        try
        {
            var devices = m.Project.DefaultInstallation.AllDevices.Of<Device>().Where(d => d.Up<Line>() != null && d.Hardware2Program != null).ToList();
            Assert.SkipWhen(devices.Count < 3, "It has too few devices.");
            var line = devices.GroupBy(d => d.Up<Line>()!).MaxBy(g => g.Count())!.Key;
            var (split, before) = (Path.Combine(folder, "split.knxproj"), Text(m));
            ProjectSplit.Make(m, [line], "Split", split);
            using (var same = KnxProject.Open(split)) Assert.Empty(new ProjectMerge(m, same).Items);

            // There: copies of some devices with their group addresses, another one gone, names changed.
            var back = Path.Combine(folder, "back.knxproj");
            string wanted;
            int count;
            using (var there = KnxProject.Open(split))
            {
                var s = new ProjectWorkspace(there);
                var own = s.Wrap<Line>(there.Find((string)line.Element().Attribute("Id")!)!).Devices.Of<Device>().Where(d => d.Hardware2Program != null).ToList();
                s.Edit("Work", () =>
                {
                    s.Remove([own[^1].Element()]);
                    foreach (var d in own.SkipLast(1).Take(5)) d.Name = $"{d.Name} there";
                    s.Project.DefaultInstallation.AllDevices.Copy(own.SkipLast(1).Take(3), 1);
                    foreach (var g in there.Data.Descendants().Where(e => e.Name.LocalName == "GroupAddress").Take(20)) g.SetAttributeValue("Name", $"{(string?)g.Attribute("Name")} there");
                });
                (wanted, count) = (Text(s), there.Data.Descendants().Count(e => e.Name.LocalName == "DeviceInstance"));
                there.Save(back);
            }

            // Nothing was done here: then the result is what is there. Undo makes it as it was.
            var clock = Stopwatch.StartNew();
            using (var there = KnxProject.Open(back))
            {
                var merge = new ProjectMerge(m, there);
                var compared = clock.ElapsedMilliseconds;
                Assert.DoesNotContain(merge.Items, i => i.IsConflict);
                Assert.Empty(merge.Do());
                output.WriteLine($"{file.Data.Descendants().Count()} elements, {merge.Items.Count} changes, compared in {compared} ms, merged in {clock.ElapsedMilliseconds - compared} ms");
            }
            Assert.Equal(wanted, Text(m));
            Assert.Empty(EtsHabits.New(m.File, path));
            m.File.History.Undo();
            Assert.Equal(before, Text(m));

            // Work here too: the same identifiers for other things, and other names.
            var ours = devices.First(d => d.Element().Document != null);
            var made = m.Project.DefaultInstallation.AllDevices.Copy([ours], 2).ToList();
            made[0].Name = "Ours";
            using (var there = KnxProject.Open(back)) new ProjectMerge(m, there).Do();
            Assert.Equal(count + 2, m.File.Data.Descendants().Count(e => e.Name.LocalName == "DeviceInstance"));
            Assert.Equal("Ours", made[0].Name);
            Assert.Empty(EtsHabits.New(m.File, path));
            var ids = m.File.Data.Descendants().Where(e => e.Name.LocalName is "DeviceInstance" or "GroupAddress" or "GroupAddressRef").Select(e => (string)e.Attribute("Id")!).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            foreach (var l in m.File.Data.Descendants().Where(e => e.Name.LocalName == "Line")) { var all = l.Descendants().Where(e => e.Name.LocalName == "DeviceInstance").Select(e => (string?)e.Attribute("Address")).OfType<string>().ToList(); if (before.Length > 0) Assert.Equal(all.Count, all.Distinct().Count()); }
            foreach (var links in m.File.Data.Descendants().Select(e => (string?)e.Attribute("Links")).OfType<string>()) Assert.All(links.Split(' '), l => Assert.NotNull(m.File.Find(l)));
            using (var there = KnxProject.Open(back)) Assert.DoesNotContain(new ProjectMerge(m, there).Items, i => i.Kind is MergeKind.New or MergeKind.Gone);
        }
        finally { Directory.Delete(folder, true); }
    }
}
