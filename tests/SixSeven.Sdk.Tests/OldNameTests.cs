using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Sdk.Tests;

/// <summary>Names that only older versions of the SDK had. Apps still refer to them.</summary>
public sealed class OldNameTests
{
    private sealed class Counting(List<string> done) : UndoableOperation
    {
        public override string Description { get; set; } = "Count";
        public override string LocalizedDescription { get; set; } = "Count";
        public override void Undo() => done.Add("undo");
        public override void Redo() => done.Add("redo");
    }

    private sealed class TooManyLamps : ObjectModelException
    {
        public TooManyLamps(int number) : base(typeof(OldNameTests), "There are {0} lamps.", number) { }
        public TooManyLamps(Exception why) : base(why, typeof(OldNameTests), "There are too many lamps.") { }
    }

    [Fact]
    public void An_operation_of_an_app_goes_back_and_forth_with_the_project()
    {
        var model = GatewaySample.Open();
        var done = new List<string>();
        var undo = model.Project.UndoManager;
        undo.Add(new Counting(done));
        undo.Undo();
        undo.Redo();
        Assert.Equal(["undo", "redo"], done);
        Assert.True(undo.Enabled);
        undo.Enabled = true;
        Assert.Contains("UndoManager.Enabled", Assert.Throws<NotImplementedException>(() => undo.Enabled = false).Message);
    }

    [Fact]
    public void An_exception_of_an_app_has_the_text_that_it_was_given()
    {
        Assert.Equal("There are 65 lamps.", new TooManyLamps(65).Message);
        var why = new InvalidOperationException("the reason");
        Assert.Same(why, new TooManyLamps(why).InnerException);
    }

    [Fact]
    public void Old_names_give_what_the_files_hold()
    {
        var model = GatewaySample.Open();
        var program = GatewaySample.Gateway(model, 20).Hardware2Program.ApplicationProgram;
        XElement Named(string element, string id) => program.Xml.Descendants(model.File.Ns + element).Single(e => (string?)e.Attribute("Id") == GatewaySample.ProgramId + id);
        Named("ParameterType", "_PT-Name").SetAttributeValue("Plugin", "Names.dll");
        Named("ComObject", "_O-1").SetAttributeValue("VisibleDescription", "Switches all lamps");
        Assert.Equal("Names.dll", program.ParameterTypes.Of<ParameterType>().Single(t => t.Name == "Name").Plugin);
        Assert.Equal("Switches all lamps", program.ComObjectRefs.Of<ComObjectRef>().First().VisibleDescription);
        var line = GatewaySample.Gateway(model, 20).Line;
        Assert.False(line.DomainAddressIsChecked);
        line.DomainAddressIsChecked = true;
        Assert.True(line.DomainAddressIsChecked);
        model.Project.UndoManager.Undo();
        Assert.False(line.DomainAddressIsChecked);
        Assert.Equal((1, 12, 13, 78), (InterfaceObjectPropertyIds.PID_OBJECT_TYPE, InterfaceObjectPropertyIds.PID_MANUFACTURER_ID, InterfaceObjectPropertyIds.PID_PROGRAM_VERSION, InterfaceObjectPropertyIds.PID_HARDWARE_TYPE));
    }

    [Fact]
    public void A_name_whose_meaning_nobody_tells_says_which_it_is()
    {
        var device = GatewaySample.Gateway(GatewaySample.Open(), 20);
        Assert.Equal("Device.RoleAddress of the ETS SDK is not implemented yet.", Assert.Throws<NotImplementedException>(() => device.RoleAddress).Message);
    }
}
