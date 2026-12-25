using System.Resources;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.LoadControls;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Sdk.Reconstruction;
using Knx.Ets.Sdk.Usage;

namespace SixSeven.Sdk.Tests;

/// <summary>The smaller parts of the SDK, each with a test or two.</summary>
public sealed class PartTests : IDisposable
{
    private readonly Model _model = Sample.Open();
    private Root Root => _model.Root;
    private Project Project => Root.Projects[0];
    private Installation Installation => Project.Installations[0];
    private Device Device(int i) => Installation.AllDevices.Of<Device>().First(d => d.Address == i);
    public void Dispose() => _model.File.Dispose();

    // ------------------------------------------------------------ exceptions

    private static class Texts
    {
        internal static string Full => "The line {0} is full.";
        internal static ResourceManager ResourceManager { get; } = new("nothing", typeof(Texts).Assembly);
    }

    [Fact]
    public void Exceptions_find_their_texts()
    {
        var inner = new InvalidOperationException("why");
        var e = new DifferentHashException(inner, typeof(Texts), "Full", "1.1");
        Assert.Equal(("The line 1.1 is full.", "The line 1.1 is full.", inner), (e.Message, e.LocalizedMessage, e.InnerException));
        // A name that nobody has is better than nothing, and so is a text with a mistake in it.
        Assert.Equal("Nothing", new DifferentHashException(typeof(Texts), "Nothing").Message);
        Assert.Equal("The line {0} is full.", new DifferentHashException(typeof(Texts), "Full").Message);
    }

    [Fact]
    public void Exceptions_keep_what_they_are_given()
    {
        var e = new DevicePluginAlreadyInUseException(typeof(Texts), "Full", ["1.2"], "a device", "a product", "a maker");
        Assert.Equal(("The line 1.2 is full.", "a device", "a product", "a maker"), (e.Message, e.DeviceInfo, e.ProductInfo, e.ManufacturerInfo));
    }

    /// <summary>All of them can be made, whatever they are given.</summary>
    [Fact]
    public void Every_exception_has_a_message()
    {
        var all = typeof(ObjectModelException).Assembly.GetExportedTypes().Where(t => t.IsSubclassOf(typeof(Exception)) && !t.IsAbstract).SelectMany(t => t.GetConstructors()).ToList();
        Assert.True(all.Count > 100);
        foreach (var c in all)
        {
            var e = (Exception)c.Invoke([.. c.GetParameters().Select(p => p.ParameterType == typeof(string) ? "Full" : p.ParameterType == typeof(Type) ? typeof(Texts)
                : p.ParameterType == typeof(object[]) ? new object[] { "1.1" } : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)]);
            Assert.False(string.IsNullOrEmpty(e.Message), c.ToString());
            Assert.NotEmpty(e.ToString());
            foreach (var p in e.GetType().GetProperties()) _ = p.GetValue(e);
        }
    }

    // ------------------------------------------------------------ certificates

    private static string Code(byte[] all)
    {
        const string Digits = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(all.Select(b => b.ToString("b8"))) + "0000";
        return string.Concat(bits.Chunk(5).Select(c => Digits[Convert.ToInt32(new string(c), 2)]));
    }

    [Fact]
    public void Certificate_of_a_device()
    {
        byte[] serial = [0, 0xFA, 1, 2, 3, 4], key = [.. Enumerable.Range(0xA0, 16).Select(i => (byte)i)];
        Device(2).SerialNumber = serial;
        var code = string.Join('-', Code([.. serial, .. key]).Chunk(6).Select(c => new string(c)));
        Assert.Equal(41, code.Length);
        var c = Project.DeviceCertifcates.Add(code);
        Assert.Equal(serial, c.SerialNumber);
        Assert.Equal(key, c.FDSK);
        Assert.Equal(code, c.RawData);
        Assert.Same(Device(2), c.Device);
        Assert.Same(c, Project.DeviceCertifcates.Add(code.ToLowerInvariant().Replace("-", "")));
        Assert.Same(c, Assert.Single(Project.DeviceCertifcates));
        Assert.Throws<FormatException>(() => Project.DeviceCertifcates.Add("ABC"));
        Assert.Throws<FormatException>(() => Project.DeviceCertifcates.Add(new string('1', 36)));

        Project.DeviceCertifcates.Delete(c);
        Assert.Empty(Project.DeviceCertifcates);
    }

    // ------------------------------------------------------------ the tree of group objects

    [Fact]
    public void Group_objects_stand_in_their_channels()
    {
        var d = Device(2);
        var tree = d.GroupObjectTree.TreeElements;
        Assert.Equal(["Channel A", "Channel B"], tree.Cast<ChannelInstance>().Select(c => c.Text));
        var b = (ComObjectInstanceRef)Assert.Single(tree[1].ChildGroupTreeElements);
        Assert.Equal(2, (int)b.Number);
        Assert.Same(tree[1], b.ParentTreeElement);
        Assert.Null(tree[1].ParentTreeElement);
        Assert.Single(Device(1).GroupObjectTree.TreeElements);
    }

    [Fact]
    public void Segments_are_copied()
    {
        var line = Installation.Areas[0].Lines[0];
        var first = line.Segments[0];
        var copy = line.Segments.Copy([first], 1, GroupAddressStrategy.DontCopy()).Single();
        Assert.Equal((2, 1), (line.Segments.Count, (int)copy.Number));
        Assert.Equal([3, 4], copy.Devices.Of<Device>().Select(d => (int)d.Address!));
        Assert.Empty(copy.Devices.Of<Device>().SelectMany(d => d.ComObjectInstanceRefs.Of<ComObjectInstanceRef>()).SelectMany(o => o.Connectors.Of<DomObject>()));
    }

    // ------------------------------------------------------------ usages

    [Fact]
    public void Usage_begins_with_the_channels_of_the_program()
    {
        Assert.Empty(Root.Usages);
        Assert.Null(Root.Usages["M-00FA_A-0001-10-ABCD"]);
        var u = Root.Usages.Add(Device(1));
        Assert.Same(u, Root.Usages.Add(Device(2)));
        Assert.Same(u, Root.Usages["M-00FA_A-0001-10-ABCD"]);
        Assert.Equal(("M-00FA_A-0001-10-ABCD", "Switch 2-fold"), (u.ApplicationProgramId, u.Name));
        Assert.Equal(["Channel A", "Channel B"], u.Channels.Of<UsageChannel>().Select(c => c.Name));
        Assert.Equal("M-00FA_A-0001-10-ABCD_O-2_R-2", u.Channels[1].ComObjectsRefs[0].ComObjectRefId);

        var mine = u.Channels.Add("Mine");
        mine.Link(Device(2).ActiveComObjectInstanceRefs);
        Assert.Equal((2, 2, true), (mine.ComObjectsRefs.Count, mine.Index, mine.DisplayEmpty));
        mine.Unlink(Device(1).ActiveComObjectInstanceRefs);
        Assert.Single(mine.ComObjectsRefs);
        u.Channels.Delete([mine]);
        Assert.Equal(2, u.Channels.Count);
        Root.Usages.Delete([u]);
        Assert.Empty(Root.Usages);
        Assert.Empty(Root.DeviceTemplates);
    }

    // ------------------------------------------------------------ downloads

    [Fact]
    public void Image_of_a_device()
    {
        var image = Root.ReconstructionSupport.ConstructDeviceImage(Device(2), Root.KnxMasterData.MaskVersions[0], null!, default, null!);
        byte[] Of(int i) => image.Single(s => s.ResourceLocation.InterfaceObjectRef == i).Data;
        Assert.All(image, s => Assert.Equal(ResourceAddressSpace.RelativeMemory, s.ResourceLocation.AddressSpace));
        Assert.Equal([0, 1, 0, 2], Of(1));
        Assert.Equal([0, 1, 0, 1, 0, 2], Of(2));
        Assert.Equal([2, 5], Of(4)[..2]);
        var e = Assert.Throws<ReconstructionException>(() => Root.ReconstructionSupport.ReconstructDeviceByPlugin(Device(2), null!, null!, default, null!, default, null!));
        Assert.Equal(ReconstructionExceptionReason.PluginDoesNotSupportReconstruction, e.Reason);
    }

    /// <summary>An app makes them itself, to say what is to be done.</summary>
    [Fact]
    public void Steps_of_a_download_keep_what_they_are_given()
    {
        var all = typeof(LoadControl).Assembly.GetExportedTypes().Where(t => t.IsSubclassOf(typeof(LoadControl)) && !t.IsAbstract).ToList();
        Assert.True(all.Count > 20);
        foreach (var t in all)
            foreach (var c in t.GetConstructors())
            {
                var given = c.GetParameters().Select((p, i) => p.ParameterType == typeof(byte[]) ? (object)new byte[] { 1, 2 } : p.ParameterType == typeof(string) ? "text" : p.ParameterType == typeof(bool) ? true : p.ParameterType == typeof(ResourceAddressSpace) ? ResourceAddressSpace.UserMemory
                    : p.ParameterType.IsPrimitive ? Convert.ChangeType(i + 3, p.ParameterType) : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
                var made = c.Invoke(given);
                Assert.NotEmpty(made.ToString()!);
                foreach (var (p, v) in c.GetParameters().Zip(given, (a, b) => (a, b)))
                    if (t.GetProperties().FirstOrDefault(q => q.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase) && q.PropertyType == p.ParameterType) is { } q) Assert.True(Equals(v, q.GetValue(made)), $"{t.Name}.{q.Name}");
            }
    }

    // ------------------------------------------------------------ for plug-ins

    [Fact]
    public void Lines_of_reports()
    {
#pragma warning disable CS0618 // Tests the deprecated plug-in report types.
        Assert.Equal("2 of 3", new CheckProjectReportEntry(null, ProjectCheckSeverity.Warning, "{0} of {1}", 2, 3).Text);
        Assert.Equal(("%", "50", false), (CustomDeviceReportParameterInfo.CreateLabelValue("Level", 50, "%").SuffixText, CustomDeviceReportParameterInfo.CreateLabelValue("Level", 50).ValueAsString, CustomDeviceReportParameterInfo.CreateLabelValue("Level", 50).IsPageHeader));
        Assert.True(CustomDeviceReportParameterInfo.CreateChannelHeader("A").IsChannelHeader);
        Assert.Equal(("Open", "id", null), (new ContextMenuItemInfo("Open", "id").Label, new ContextMenuItemInfo("Open", "id").UniqueIdentifier, new ContextMenuItemInfo("Open", "id").ToolTipText));
#pragma warning restore CS0618
    }
}
