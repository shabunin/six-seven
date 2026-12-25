using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Keeps devices of real projects as templates and puts them back in their own place. SIXSEVEN_PROJECTS names the folder with the projects.</summary>
public sealed class DeviceReplacementSweep(ITestOutputHelper output)
{
    public static TheoryData<string> Files() => new(Environment.GetEnvironmentVariable("SIXSEVEN_PROJECTS") is { Length: > 0 } f ? Directory.GetFiles(f, "*.knxproj") : [""]);

    [Theory]
    [MemberData(nameof(Files))]
    public void A_device_can_be_replaced_by_its_own_template(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        KnxProject file;
        try { file = KnxProject.Open(path); } catch (Exception e) when (e is PasswordException or InvalidDataException) { Assert.Skip("It has a password."); return; }
        using var _ = file;
        var m = new ProjectWorkspace(file);
        var folder = Directory.CreateTempSubdirectory("six-templates-").FullName;
        try
        {
            var library = new TemplateLibrary(folder);
            var most = int.TryParse(Environment.GetEnvironmentVariable("SIXSEVEN_DEVICES"), out var n) ? n : 4;
            // One device of each program, the one with the most links.
            foreach (var d in m.Project.DefaultInstallation.AllDevices.Of<Device>().Where(d => d.Hardware2Program?.ApplicationProgram != null).GroupBy(d => d.Hardware2Program.ApplicationProgram.Id)
                .Select(g => g.MaxBy(d => ProgramUpdate.ObjectsOf(d).Sum(o => o.Connectors.Count))!).OrderByDescending(d => ProgramUpdate.ObjectsOf(d).Sum(o => o.Connectors.Count)).Take(most))
            {
                static string Links(Device d) => string.Join("\n", ProgramUpdate.ObjectsOf(d).Where(o => o.Connectors.Count > 0).Select(o => $"{o.ReferenceId()}: {Workbench.LinksOf(o)}").Order());
                static string Parameters(Device d) => string.Join("\n", d.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => $"{p.InternalName}: {p.Value}"));
                // Undo puts attributes back at the end.
                static string Text(Device d) => string.Join("\n", d.Element().DescendantsAndSelf().Select(e => $"{e.Name.LocalName} {string.Join(" ", e.Attributes().Select(a => a.ToString()).Order())}"));
                var (text, links, parameters) = (Text(d), Links(d), Parameters(d));
                library.Add(d, "Device", "");
                using var r = DeviceReplacement.By(m, [d], DeviceSource.Open(library.All.Single().File));
                // Objects that are linked but hidden have nothing to go to.
                var hidden = r.Lost.Count;
                r.Do();
                if (hidden == 0) Assert.Equal(links, Links(d));
                Assert.Equal(parameters, Parameters(d));
                Assert.Empty(EtsHabits.New(file, path));
                output.WriteLine($"{r.Present.Count} linked objects of {r.Available.Count}, {hidden} hidden");
                m.File.History.Undo();
                Assert.Equal(text, Text(d));
                library.Delete(library.All.Single());
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
