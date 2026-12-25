using System.Xml.Linq;

namespace SixSeven.Scripting.Tests;

/// <summary>The scripts that come with the program.</summary>
public sealed class SampleTests : IDisposable
{
    private readonly Desk _desk = new();
    public void Dispose() => _desk.Dispose();

    private ScriptResult Run(string name, params (string Name, object? Value)[] parameters)
    {
        var r = _desk.Run(_desk.Library.Find(name)!.Code, ScriptMode.Apply, parameters);
        Assert.True(r.IsOk, $"{r.Error}\n{r.Error?.Excerpt}");
        return r;
    }

    [Fact]
    public void Each_says_what_it_is_for()
    {
        foreach (var s in _desk.Library.All())
        {
            Assert.True(s.IsSample);
            Assert.NotNull(s.Header.Name);
            Assert.NotEmpty(s.Header.Description);
            Assert.All(s.Header.Parameters, p => Assert.NotEmpty(p.Text));
            Assert.Null(ScriptRunner.Check(s.Code));
        }
    }

    [Fact]
    public void Rooms_are_made_once()
    {
        var r = Run("rooms");
        Assert.Equal(["House/Ground floor/Kitchen", "House/Ground floor/Living room", "House/Ground floor/Bedroom"], _desk.Model.Project.DefaultInstallation.Buildings.Cast<Knx.Ets.Sdk.Project.BuildingPart>().Single().BuildingParts
            .Cast<Knx.Ets.Sdk.Project.BuildingPart>().Single(p => p.Name == "Ground floor").BuildingParts.Cast<Knx.Ets.Sdk.Project.BuildingPart>().Select(p => $"House/Ground floor/{p.Name}"));
        Assert.Equal("[\"1/0/0 Kitchen light 1 1.001\", \"1/1/0 Kitchen light 1 1.001\"]", _desk.Value("project.space('House/Ground floor/Kitchen').functions[0].addresses.map(a => `${a} ${a.dpt}`)"));
        Assert.Equal(0, Run("rooms").ChangeCount);
        Assert.True(r.ChangeCount > 30);
    }

    /// <summary>The master data of ETS 4 and of the first ETS 5 have no types of functions.</summary>
    [Fact]
    public void Rooms_are_made_in_old_projects_too()
    {
        _desk.Model.File.Master.Descendants(_desk.Model.File.Ns + "FunctionTypes").Remove();
        Assert.Equal("[]", _desk.Value("project.functionTypes"));
        Assert.Contains("Leave the type out", _desk.Error("project.addSpace('building', 'B').addFunction('Light', 'switchable light')"));
        Assert.True(Run("rooms").ChangeCount > 30);
        Assert.Equal("[null, 2]", _desk.Value("const f = project.space('House/Ground floor/Kitchen').functions[0]; [f.type, f.addresses.length]"));
        Assert.Equal(0, Run("rooms").ChangeCount);
    }

    [Fact]
    public void Lists_are_written()
    {
        Assert.Equal("1 of 3 group objects are linked to nothing.", Run("unlinked-objects").Value);
        Assert.Contains("1.1.2;Two channels", Run("unlinked-objects").Files[0].Text.Replace(',', ';'));
        Assert.Equal("Sample.md", Run("project-report").Files[0].Name);
        var table = Run("addresses-to-csv").Files[0].Text;
        Assert.StartsWith("address;name;type;group;description;comment;devices\r\n0/0/1;Kitchen;1.001;Light/Switching;", table);
        // What was written can be read again, and changes nothing.
        Assert.Equal(0, Run("addresses-from-csv", ("table", table)).ChangeCount);
        Assert.Equal(3, Run("addresses-from-csv", ("table", "address,name,type\n3/0/1,\"A, B\",9.001\n")).ChangeCount);
        Assert.Contains("knx:\n  sensor:\n    - name: \"A, B\"\n      state_address: \"3/0/1\"\n      type: \"temperature\"\n", Run("home-assistant").Files[0].Text);
        Run("rooms");
        Assert.Contains("  light:\n    - name: \"Kitchen light 1\"\n      address: \"1/0/0\"\n      state_address: \"1/1/0\"\n", Run("home-assistant").Files[0].Text);
    }

    [Fact]
    public void Types_come_from_the_objects()
    {
        Assert.Equal(["change GroupAddress 0/0/2 Hall: type: nothing → \"1.001\"", "change GroupAddress 2/1/1 Everything off: type: nothing → \"1.001\""], Run("address-types").Changes.Select(c => c.ToString()));
    }
}
