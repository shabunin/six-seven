namespace SixSeven.Scripting.Tests;

/// <summary>The objects that scripts work with.</summary>
public sealed class ObjectTests : IDisposable
{
    private readonly Desk _desk = new();
    public void Dispose() => _desk.Dispose();

    [Theory]
    [InlineData("project.name", "Sample")]
    [InlineData("project.devices.length", "2")]
    [InlineData("project.device('1.1.2').name", "Two channels")]
    [InlineData("project.device('two channels').address", "1.1.2")]
    [InlineData("project.findDevice('1.1.77')", null)]
    [InlineData("`${project.device('1.1.1')}`", "1.1.1 Switch 2-fold")]
    [InlineData("project.device('1.1.1') === project.devices[0]", "true")]
    [InlineData("project.device('1.1.1').space.path", "House/Kitchen")]
    [InlineData("project.device('1.1.1').orderNumber", "SW2")]
    [InlineData("project.device('1.1.1').manufacturer", "Test maker")]
    [InlineData("project.device('1.1.1').programVersion", "1.0")]
    [InlineData("project.device('1.1.1').serialNumber", null)]
    [InlineData("project.line('1.1').devices.map(d => d.address)", "[\"1.1.1\", \"1.1.2\"]")]
    [InlineData("project.line('1.1').freeNumber()", "3")]
    [InlineData("project.area(1).name", "Ground floor")]
    [InlineData("project.group('0/0').name", "Switching")]
    [InlineData("project.group('Light/Switching').address", "0/0")]
    [InlineData("project.group('0/0').freeNumber()", "3")]
    [InlineData("project.address('0/0/1').name", "Kitchen")]
    [InlineData("project.address('Kitchen').address", "0/0/1")]
    [InlineData("project.address('0/0/1').dpt", "1.001")]
    [InlineData("project.address('0/0/2').dpt", null)]
    [InlineData("project.address('0/0/2').size", "1 bit")]
    [InlineData("project.address('2/1/1').central", "true")]
    [InlineData("project.address('0/0/1').objects.map(o => o.number)", "[1]")]
    [InlineData("project.address('0/0/1').devices.map(d => d.address)", "[\"1.1.1\"]")]
    [InlineData("project.device('1.1.1').object(1).links.map(a => a.address)", "[\"0/0/1\", \"2/1/1\"]")]
    [InlineData("project.device('1.1.1').object('Channel A').number", "1")]
    [InlineData("project.device('1.1.1').object(1).sending.address", "0/0/1")]
    [InlineData("project.device('1.1.1').object(1).size", "1 bit")]
    [InlineData("project.device('1.1.2').objects.length", "2")]
    [InlineData("project.device('1.1.1').allObjects.length", "2")]
    [InlineData("project.device('1.1.2').get('Channels')", "2")]
    [InlineData("project.device('1.1.2').parameter('channels').text", "two")]
    [InlineData("project.device('1.1.2').parameter('channels').choices.map(c => c.text)", "[\"one\", \"two\"]")]
    [InlineData("project.device('1.1.2').parameter('delay').max", "60")]
    [InlineData("project.space('Kitchen').type", "room")]
    [InlineData("project.space('House').allDevices.length", "1")]
    [InlineData("project.space('Kitchen').usage", "Kitchen")]
    [InlineData("project.products.map(p => p.orderNumber)", "[\"SW2\"]")]
    [InlineData("project.datapointTypes('switch').map(t => t.dpt)", "[\"1.001\"]")]
    [InlineData("project.groupAddressStyle", "threeLevel")]
    [InlineData("project.search('kitchen').length", "2")]
    [InlineData("project.isTrial", "?Project has no isTrial.")]
    [InlineData("typeof isTrial", "boolean")]
    public void Can_be_read(string code, string? value)
    {
        if (value is ['?', .. var message]) Assert.StartsWith(message, _desk.Error(code)); else Assert.Equal(value, _desk.Value(code));
    }

    [Theory]
    [InlineData("project.nmae", "Project has no nmae. Did you mean name?")]
    [InlineData("project.device('1.1.1').adress = '1.1.4'", "Device has no adress. Did you mean address")]
    [InlineData("project.device('1.1.1').product = 'x'", "Device.product is read-only.")]
    [InlineData("project.device('1.1.9')", "Device 1.1.9 does not exist. Devices on line 1.1 Living: 1.1.1 Switch 2-fold, 1.1.2 Two channels.")]
    [InlineData("project.device('3.1.9')", "Device 3.1.9 and line 3.1 do not exist.")]
    [InlineData("project.address('0/0/9')", "Group address 0/0/9 does not exist.")]
    [InlineData("project.addAddress('0/0/1', 'x')", "Group address 0/0/1 already exists: \"Kitchen\".")]
    [InlineData("project.addAddress('0/0/5', 'x', '77.001')", "Unknown data type \"77.001\".")]
    [InlineData("project.device('1.1.1').object(7)", "1.1.1 Switch 2-fold has no group object 7. Available: 1: Channel A - Switch.")]
    [InlineData("project.device('1.1.1').object(2)", "Group object 2 of 1.1.1 Switch 2-fold is not active with the current parameters.")]
    [InlineData("project.device('1.1.2').set('Channels', 'three')", "\"three\" is not a valid value of Parameter 1.1.2 Channels. Valid values: 1 \"one\", 2 \"two\".")]
    [InlineData("project.device('1.1.2').set('delay', 61)", "\"61\" is not a valid value of Parameter 1.1.2 Delay")]
    [InlineData("project.device('1.1.1').link()", "Device has no link. Did you mean maxLinks or line?")]
    [InlineData("project.device()", "Project.device() requires address: device(address: string): Device")]
    [InlineData("project.device('1.1.1', 2)", "Project.device() takes at most 1 argument: ")]
    [InlineData("project.device('1.1.1').object(1).link(project)", "addresses of GroupObject.link() must be a GroupAddress or its address or name, not a Project.")]
    [InlineData("project.device('1.1.1').object(1).link('0/0/2', { send: true })", "options of GroupObject.link() has no option send. Did you mean sending?")]
    [InlineData("project.addSpace('garden', 'x')", "type of Project.addSpace() must be \"building\" or \"part\"")]
    [InlineData("project.device('1.1.1').number = 2", "1.1.2 is in use: Device 1.1.2 Two channels.")]
    [InlineData("project.device('1.1.1').remove(); project.device('1.1.1')", "Device 1.1.1 does not exist.")]
    [InlineData("const d = project.device('1.1.1'); d.remove(); d.name", "Device 1.1.1 Switch 2-fold has been removed.")]
    [InlineData("const f = project.device('1.1.1').remove; f()", "remove is a member of Device. Use it as x.remove().")]
    [InlineData("project.device('1.1.1').name = 'x'.repeat(300)", "The name must not exceed 255 characters, it has 300")]
    [InlineData("const o = project.device('1.1.1').object(1); o.dpt = '5.001'", "Size mismatch: GroupObject 1.1.1 1: Channel A - Switch has 1 bit, 5.001 has 1 byte.")]
    [InlineData("project.address('0/0/1').dpt = '5.001'", "Size mismatch: GroupAddress 0/0/1 Kitchen is linked to objects of 1 bit, 5.001 has 1 byte.")]
    [InlineData("project.device('1.1.1').object(1).link(project.addAddress('0/0/8', 'Value', '5.001'))", "Size mismatch: GroupObject 1.1.1 1: Channel A - Switch has 1 bit, group address 0/0/8 Value has 1 byte.")]
    [InlineData("System.IO.File.ReadAllText('/etc/hostname')", "ReferenceError: System is not defined")]
    [InlineData("project.constructor.constructor('return 1')().GetType()", "")]
    public void Tell_what_is_wrong(string code, string message)
    {
        var before = _desk.Text;
        Assert.StartsWith(message, _desk.Error(code));
        Assert.Equal(before, _desk.Text);
    }

    [Theory]
    [InlineData("project.device('1.1.1').name = 'A'", "project.device('1.1.1').name", "A", "change Device 1.1.1 Switch 2-fold: name: \"\" → \"A\"")]
    [InlineData("project.device('1.1.1').address = '1.1.9'", "project.device('1.1.9').space.name", "Kitchen", "change Device 1.1.1 Switch 2-fold: number: 1 → 9")]
    [InlineData("project.ensureLine('2.3', 'New'); project.device('1.1.1').address = '2.3.7'", "project.line('2.3').devices[0].address", "2.3.7", "add Area 2 New area", "add Line 2.3 New", "move Device 1.1.1 Switch 2-fold: to 2.3.7")]
    [InlineData("project.device('1.1.1').unassign()", "project.unassignedDevices[0].address", null, "move Device 1.1.1 Switch 2-fold: out of its line")]
    [InlineData("project.device('1.1.1').space = null", "project.space('Kitchen').devices.length", "0", "change Device 1.1.1 Switch 2-fold: space: \"House/Kitchen\" → none")]
    [InlineData("project.ensureSpace('House/First floor/Bath').put('1.1.2')", "project.device('1.1.2').space.path", "House/First floor/Bath", "add Space House/First floor", "add Space House/First floor/Bath", "change Device 1.1.2 Two channels: space: none → \"House/First floor/Bath\"")]
    [InlineData("project.device('1.1.2').set('delay', 9)", "project.device('1.1.2').parameter('Delay').value", "9", "change Parameter 1.1.2 Delay: 5 s → 9 s")]
    [InlineData("project.device('1.1.1').set('Channels', 'two')", "project.device('1.1.1').objects.length", "2", "change Parameter 1.1.1 Channels: one → two")]
    [InlineData("project.device('1.1.1').object(1).flags = 'CRT'", "project.device('1.1.1').object(1).flags", "CRT", "change GroupObject 1.1.1 1: Channel A - Switch: flag R: no → yes", "change GroupObject 1.1.1 1: Channel A - Switch: flag W: yes → no", "change GroupObject 1.1.1 1: Channel A - Switch: flag T: no → yes")]
    [InlineData("project.device('1.1.1').object(1).link('0/0/2', { sending: true })", "project.device('1.1.1').object(1).links.map(l => l.address).join()", "0/0/2,0/0/1,2/1/1", "link GroupObject 1.1.1 1: Channel A - Switch: to 0/0/2 Hall", "change GroupObject 1.1.1 1: Channel A - Switch: sending address: \"0/0/1\" → \"0/0/2\"")]
    [InlineData("project.device('1.1.1').object(1).unlink()", "project.address('0/0/1').isLinked", "false", "unlink GroupObject 1.1.1 1: Channel A - Switch: from 0/0/1 Kitchen", "unlink GroupObject 1.1.1 1: Channel A - Switch: from 2/1/1 Everything off")]
    [InlineData("project.addAddress('5/3/20', 'New', '5.001')", "project.group('5/3').addresses[0].dpt", "5.001", "add Group 5 New main group", "add Group 5/3 New middle group", "add GroupAddress 5/3/20 New: type 5.001")]
    [InlineData("project.group('0/0').add(null, 'Kitchen')", "project.address('0/0/3').name", "Kitchen", "add GroupAddress 0/0/3 Kitchen")]
    [InlineData("project.address('0/0/2').address = '2/1/7'", "project.device('1.1.2').object(2).links[0].address", "2/1/7", "change GroupAddress 0/0/2 Hall: address: \"0/0/2\" → \"2/1/7\"")]
    [InlineData("project.address('0/0/1').remove()", "project.device('1.1.1').object(1).links.length", "1", "remove GroupAddress 0/0/1 Kitchen")]
    [InlineData("project.group('0').remove()", "project.addresses.length", "1", "remove Group 0 Light")]
    [InlineData("project.group('2').number = 4", "project.address('4/1/1').name", "Everything off", "change Group 2 Central: number: 2 → 4")]
    [InlineData("project.line('1.1').addDevice('SW2', { number: 10, name: 'Ten', space: 'Kitchen' })", "project.device('1.1.10').space.name", "Kitchen", "add Device 1.1.10 Ten: product Switch 2-fold (Test maker SW2)")]
    [InlineData("project.device('1.1.2').copy({ count: 2, name: 'Copy', links: 'keep' })", "project.address('0/0/2').objects.length", "3", "add Device 1.1.3 Copy 1: copy of 1.1.2 Two channels", "add Device 1.1.4 Copy 2: copy of 1.1.2 Two channels")]
    [InlineData("project.device('1.1.2').copy({ links: project.group('2/1') })", "project.device('1.1.3').addresses[0].address", "2/1/0", "add Device 1.1.3 Two channels: copy of 1.1.2 Two channels")]
    [InlineData("project.space('Kitchen').addFunction('Light', 'switchable light').link('0/0/1', 'SwitchOnOff')", "project.space('Kitchen').functions[0].roles.map(r => r.role + r.address.address).join()", "SwitchOnOff0/0/1", "add Function Light: in House/Kitchen", "link Function Light: to 0/0/1 Kitchen")]
    [InlineData("project.addTrade('Heating').put(['1.1.1', '1.1.2'])", "project.trade('Heating').devices.length", "2", "add Trade Heating", "change Device 1.1.1 Switch 2-fold: trade: none → \"Heating\"", "change Device 1.1.2 Two channels: trade: none → \"Heating\"")]
    [InlineData("project.addTodo('Look at 1.1.1')", "project.todos[0].text", "Look at 1.1.1", "add Todo Look at 1.1.1")]
    [InlineData("project.space('House').remove()", "project.devices.length", "2", "remove Space House")]
    public void Can_be_changed_and_taken_back(string code, string look, string? value, params string[] changes)
    {
        var before = _desk.Text;
        // A trial shows the same changes, and leaves nothing.
        var trial = _desk.Run(code, ScriptMode.Trial);
        Assert.True(trial.IsOk, trial.Error?.ToString());
        Assert.False(trial.IsApplied);
        Assert.Equal(before, _desk.Text);
        var done = _desk.Run(code);
        Assert.Equal(changes, done.Changes.Select(c => c.ToString()));
        Assert.Equal(changes, trial.Changes.Select(c => c.ToString()));
        Assert.True(done.IsApplied);
        Assert.Equal(value, _desk.Value(look));
        // All of it is one step.
        Assert.Equal("Script: script", Assert.Single(_desk.Model.File.History.Undoable).Description);
        _desk.Model.File.History.Undo();
        Assert.Equal(before, _desk.Text);
        _desk.Model.File.History.Redo();
        Assert.Equal(value, _desk.Value(look));
    }
}
