using System.Web.Script.Serialization;

namespace SixSeven.Host.Tests;

public sealed class ConfigurationJsonTests
{
    private sealed class Channel
    {
        public int Number;
        public string? Name { get; set; }
        [ScriptIgnore] public string? Temporary { get; set; }
    }

    [Fact]
    public void The_framework_serializer_preserves_configuration_fields_and_ignores_temporary_properties()
    {
        var serializer = new JavaScriptSerializer();
        var copy = serializer.Serialize(new[] { new Channel { Name = "Room", Number = 3, Temporary = "transient" } });
        Assert.DoesNotContain("Temporary", copy);
        var channel = Assert.Single(serializer.Deserialize<Channel[]>(copy)!);
        Assert.Equal(3, channel.Number);
        Assert.Equal("Room", channel.Name);
        Assert.Null(channel.Temporary);
        Assert.Equal(4, serializer.Deserialize<Channel>("""{"number":4}""")!.Number);
    }
}
