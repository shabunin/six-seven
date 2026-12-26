using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>The project writes down what is done to it.</summary>
public sealed class ProjectTracingTests : IDisposable
{
    private readonly Model _model = Sample.Open();
    private KnxProject File => _model.File;
    private ProjectTracing Log => File.Tracing;
    private Device Device(int n) => _model.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == $"1.1.{n}");
    public void Dispose() => File.Dispose();

    [Fact]
    public void Nothing_is_written_before_it_is_wanted()
    {
        Device(1).Name = "Lamp";
        Log.Note("Something", "");
        Assert.Empty(Log.Entries);
        Assert.Null(File.Information.Element(File.Information.Name.Namespace + "ProjectTraces"));
    }

    [Fact]
    public void Edits_and_their_undoing_are_written_down()
    {
        Log.Level = TraceLevel.Detailed;
        Assert.Equal("Detailed", (string?)File.Information.Attribute("ProjectTracingLevel"));
        Assert.Empty(File.History.Undoable);
        _model.Edit("Rename", () => { Device(1).Name = "Lamp"; Device(1).Description = "By the door"; });
        File.History.Undo();
        File.History.Redo();
        var said = Log.Entries.Skip(1).ToList();
        Assert.Equal(["Rename", "Undo Rename", "Redo Rename"], said.Select(e => e.Text));
        Assert.Equal("Device 1.1.1 Lamp: Name = Lamp; Description = By the door", said[0].Detail);
        Assert.All(said, e => Assert.Equal((Environment.UserName, false), (e.User, e.IsForeign)));
        Assert.True((DateTime.Now - said[0].Time).Duration() < TimeSpan.FromMinutes(1));
        // The log itself cannot be taken back.
        Assert.Single(File.History.Undoable);
        File.History.Undo();
        Assert.Equal(5, Log.Entries.Count);
        // It is what the SDK shows to apps too.
        Assert.Equal("Rename", _model.Project.ProjectTraces.Of<ProjectTrace>().ElementAt(1).Description);
    }

    [Fact]
    public void Details_are_in_words()
    {
        Log.Level = TraceLevel.Detailed;
        string Last(Action edit) { _model.Edit("Edit", edit); return Log.Entries[^1].Detail; }
        Assert.Equal("Device 1.1.2 Two channels: Delay = 33 s", Last(() => Device(2).ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == "delay").Value = 33));
        Assert.Equal("Device 1.1.2 Two channels: Object 2 linked with nothing", Last(() => { var o = Device(2).ComObjectInstanceRefs.Of<ComObjectInstanceRef>().Single(o => o.Number == 2); o.Unlink(o.Connectors.Of<Connector>().Single().GroupAddress); }));
        Assert.Equal("Group address 0/0/2 Lobby: Name = Lobby", Last(() => _model.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().Single(g => g.AddressString == "0/0/2").Name = "Lobby"));
        var gone = Last(() => _model.Remove([Device(2).Xml]));
        Assert.StartsWith("Gone: Device 1.1.2 Two channels", gone);
        // What was given up has not happened.
        var count = Log.Entries.Count;
        Assert.Throws<ValueException>(() => _model.Edit("No", () => { Device(1).Name = "x"; throw new ValueException("No."); }));
        Assert.Equal(count, Log.Entries.Count);
        _model.Edit("Nothing", () => { });
        Assert.Equal(count, Log.Entries.Count);
        // Passwords are nobody's business.
        Assert.DoesNotContain("s3cret", Last(() => Device(1).Xml.Add(new System.Xml.Linq.XElement(_model.Ns + "Security", new System.Xml.Linq.XAttribute("DeviceManagementPassword", "s3cret")))));
        Log.Level = TraceLevel.Operations;
        Assert.Equal("", Last(() => Device(1).Name = "y"));
    }

    /// <summary>Whoever knows the key that a device was made with can take the device over. So the log says that there is one, and not which.</summary>
    [Fact]
    public void Keys_of_devices_are_not_told()
    {
        Log.Level = TraceLevel.Detailed;
        // As it is printed on a device: 36 letters and digits.
        var certificate = _model.Project.DeviceCertifcates.Add("ABCDEF-GHIJKL-MNOPQR-STUVWX-YZ2345-67ABCD");
        var key = Convert.ToBase64String(certificate.FDSK);
        Assert.Contains("FDSK", Log.Entries[^1].Detail);
        Assert.DoesNotContain(key, Log.Entries[^1].Detail);
        // Nor is told what is made of a password: a device takes that in place of the password itself.
        _model.Edit("Edit", () => Device(1).Xml.Add(new System.Xml.Linq.XElement(_model.Ns + "Security", new System.Xml.Linq.XAttribute("DeviceAuthenticationCodeHash", "c2VjcmV0IGhhc2g="))));
        Assert.Contains("hash", Log.Entries[^1].Detail);
        Assert.DoesNotContain("c2VjcmV0IGhhc2g=", Log.Entries[^1].Detail);
        Assert.DoesNotContain(key, string.Concat(File.Information.Element(File.Information.Name.Namespace + "ProjectTraces")!.Elements().Select(e => $"{e}")));
    }

    [Fact]
    public void It_is_saved_and_can_be_emptied()
    {
        Log.Level = TraceLevel.Operations;
        Log.Note("Download all: 1.1.1", "Loaded");
        var traces = File.Information.Element(File.Information.Name.Namespace + "ProjectTraces")!;
        // As another program writes them: nobody else can read it.
        traces.Add(new System.Xml.Linq.XElement(traces.Name.Namespace + "ProjectTrace", new System.Xml.Linq.XAttribute("Date", "2025-01-02T03:04:05Z"), new System.Xml.Linq.XAttribute("UserName", "Someone"), new System.Xml.Linq.XAttribute("Comment", "ä ( ) ö(ᖛ): QUJDREVGR0hJSktMTU5PUFFSU1RVVldYWVo=")));
        var path = Path.GetTempFileName();
        try
        {
            File.Save(path);
            using var again = KnxProject.Open(path);
            Assert.Equal(TraceLevel.Operations, again.Tracing.Level);
            Assert.Equal([("The log is on, without details", false), ("Download all: 1.1.1", false)], again.Tracing.Entries.Take(2).Select(e => (e.Text, e.IsForeign)));
            Assert.True(again.Tracing.Entries[2].IsForeign);
            again.Tracing.Clear();
            Assert.Equal("The log was emptied", Assert.Single(again.Tracing.Entries).Text);
            again.Tracing.Level = TraceLevel.None;
            Assert.Null(again.Information.Attribute("ProjectTracingLevel"));
            Assert.Equal(2, again.Tracing.Entries.Count);
        }
        finally { System.IO.File.Delete(path); }
    }
}
