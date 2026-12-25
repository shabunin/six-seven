using System.Drawing;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Sdk.Tests;

/// <summary>An app gets the value of a parameter as the type of the parameter means it, and gives it back so.</summary>
public sealed class ParameterValueTests
{
    private static ParameterInstanceRef Of(Device device, string name) => device.ParameterInstanceRefs.FindByName(name);

    [Fact]
    public void A_choice_is_a_number_also_when_other_bytes_go_into_the_device()
    {
        var m = GatewaySample.Open();
        var device = GatewaySample.Gateway(m, 20);
        var operation = Of(device, "operation");
        var type = Assert.IsType<ParameterTypeRestriction>(operation.ParameterRef.Parameter.ParameterType);
        Assert.Equal(BaseTypes.BinaryValue, type.BaseType);
        Assert.Equal(0u, operation.Value);
        Assert.Equal(0u, operation.ParameterRef.DefaultValue);
        Assert.Equal(0u, operation.ParameterRef.Parameter.Value);
        // It is one of the numbers in the list, as an app looks for it there.
        var groups = type.Enumerations.Of<TypeRestrictionEnumeration>().Single(e => e.Text == "In groups");
        operation.Value = groups.Value;
        Assert.Equal(1u, operation.Value);
        Assert.False(operation.IsDefault);
        Assert.Equal([0x10], groups.BinaryValue);
        Assert.True(Of(device, "fade1").IsActive);
        // The usual kind stays what it was.
        Assert.Equal(0u, Of(device, "emergency").Value);
    }

    /// <summary>There are apps that set all parameters of a device, whatever they are. With a large program that must not take minutes.</summary>
    [Fact]
    public void The_same_value_again_changes_nothing()
    {
        var m = GatewaySample.Open();
        var device = GatewaySample.Gateway(m, 20);
        Of(device, "lamps").Value = 5u;
        var (before, steps) = (device.Xml.ToString(), m.File.History.Undoable.Count);
        foreach (var p in device.ParameterInstanceRefs.Of<ParameterInstanceRef>()) p.Value = p.Value;
        Assert.Equal((before, steps), (device.Xml.ToString(), m.File.History.Undoable.Count));
    }

    [Fact]
    public void A_colour_is_a_colour()
    {
        var m = GatewaySample.Open();
        var light = Of(GatewaySample.Gateway(m, 20), "light");
        Assert.Equal(Color.FromArgb(0x00, 0xCC, 0x66), light.Value);
        light.Value = Color.FromArgb(0x12, 0x03, 0xFF);
        Assert.Equal(Color.FromArgb(0x12, 0x03, 0xFF), light.Value);
        Assert.Equal("#1203FF", light.Xml.Attribute("Value")!.Value);
        // As text it is taken too.
        light.Value = "#00CC66";
        Assert.True(light.IsDefault);
    }
}
