using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;
using SixSeven.Host;
using SixSeven.Host.Tests;
using SixSeven.Sdk.Tests;
using SixSeven.Tui;
using Agent = SixSeven.Scripts.Tests.Agent;
using Key = SixSeven.Tui.Key;

namespace SixSeven.Terminal.Tests;

/// <summary>An agent works in the panel of an app, and the user looks on in a terminal.</summary>
public sealed class AgentApps : InSession
{
    private readonly (TimeSpan, TimeSpan, TimeSpan) _usual = (PanelHand.Way, StagedApp.Calm, StagedApp.CalmOnBus);

    public AgentApps(Terminal terminal) : base(terminal, GatewaySample.Open)
    {
        // Nobody is waited for longer than needed.
        (PanelHand.Way, StagedApp.Calm, StagedApp.CalmOnBus) = (TimeSpan.Zero, TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(250));
        terminal.Do(() => { _frame.Current.Sessions.Calm = TimeSpan.FromMilliseconds(400); _frame.Current.Add(TestApps.PackGateway(_folder)); });
    }

    public override void Dispose()
    {
        (PanelHand.Way, StagedApp.Calm, StagedApp.CalmOnBus) = _usual;
        // Nobody is there to be asked about it.
        _terminal.Do(() => _frame.Current.Model!.File.Save(Path.Combine(_folder, "sample.knxproj")));
        base.Dispose();
    }

    private string AgentsFolder => Directory.CreateDirectory(Path.Combine(_folder, "agent")).FullName;

    /// <summary>The program of an agent with an invitation of Anna.</summary>
    private Task<Agent> Come(AgentLevel level)
    {
        string Own(string name) => Path.Combine(_folder, "of-agent", name);
        return Agent.Start(["--session", "sample", "--invitation", _terminal.Get(() => _frame.Current.Session!.Invite(level)), "--sessions-in", Store.Folder, "--folder", AgentsFolder,
            "--scripts", Own("scripts"), "--catalog", Own("catalog"), "--journal", Own("journal")], Serve, new() { Name = "claude", Version = "1" });
    }

    private object? Setting(string name) => _terminal.Get(() => GatewaySample.Gateway(_frame.Current.Model!.Model, 20).ParameterInstanceRefs.FindByName(name).Value);

    /// <summary>From the first question to the end, with the tools of the agent and with what the user does meanwhile.</summary>
    [Fact]
    public async Task AnAgentSetsUpAGateway()
    {
        var bus = new VirtualBus { Devices = { VirtualGateway.At(0x1114, (0, 6, 1), (1, 6, 2), (5, 1, 0)), VirtualGateway.At(0x1115, (3, 6, 0)) } };
        using var at = new VirtualInterface(bus);
        _terminal.Do(() => _frame.Current.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port }));
        _terminal.Until("Bus connected");
        try
        {
            await using var agent = await Come(AgentLevel.ProjectAndBus);
            Task<string> App(params string[] actions) => agent.Do("use_app", new { actions });

            var opening = agent.Do("use_app", new { device = "1.1.20" });
            _terminal.Until("wants to use the app Gateway for 1.1.20 Gateway in the office.");
            Press("Allow", "Look at It");
            // The signs that a terminal draws with letters are not told.
            Assert.StartsWith("""
                App 1, Gateway for 1.1.20 Gateway in the office, is open.
                - Gateway 1.1.20 in Sample
                1 tab "General" (open)
                2 tab "Lamps"
                3 tab "Groups"
                4 tab "Service"
                5 tab "Parts"
                6 field "Name" = Gateway
                7 choice "Operation" = All lamps together (All lamps together | In groups)
                - Status light
                8 radio "Green" (on)
                9 radio "Orange"
                10 radio "Blue"
                11 toggle "More" (off)

                """, await opening);
            var rows = _terminal.Until("CA Claude (Anna) works here.");
            Assert.Contains(rows, r => r.Contains("Gateway 1.1.20: Claude (Anna)"));
            Assert.Contains(rows, r => r.StartsWith("Gateway 1.1.20 in Sample", StringComparison.Ordinal));
            await App("set \"Name\" = Office", "set \"Operation\" = In groups");
            _terminal.Until(all => all.Any(r => r.StartsWith(" Office", StringComparison.Ordinal)) && all.Any(r => r.StartsWith("  In groups", StringComparison.Ordinal)), "The new values");

            var search = App("press \"Lamps\"", "press \"Search\"");
            _terminal.Until("wants to let the app Gateway work with 1.1.20");
            Press("Allow", "Look at It");
            Assert.EndsWith("""
                20 list (Table), 3 rows: Number | Kind | Name | Group
                21 row 0 | LED | Lamp 0 | 1
                22 row 1 | LED | Lamp 1 | 2
                23 row 5 | Emergency | Lamp 5 | 0
                """, await search);
            Assert.EndsWith("23 row 5 | Emergency | Exit | 4 (chosen)", await App("set \"Lamp 5\"/Name = Exit", "set \"Exit\"/Group = 4"));
            _terminal.Until(all => all.Any(r => r.Contains(" Exit ") && r.Contains(" 4 ")), "The lamp in the table");

            // A window of the app stands over it, and only within its panel.
            Assert.StartsWith("Window \"Lamp 1\", to be answered before the app goes on:\n", await App("double \"Lamp 1\""));
            _terminal.Until("└──");
            _terminal.Until(" Lamp 1 ");
            var moved = await App("set \"Name\" = Desk", "press \"OK\"", "press \"Groups\"", "drag \"Desk\" to \"Group 1\"", "drag \"Lamp 0\" to \"Group 1\"");
            Assert.Contains("Window \"Lamp 1\" is closed.", moved);
            Assert.Matches("list \"Group 1\", 2 rows\n\\d+ row 0 Lamp 0 \\(chosen\\)\n\\d+ row 1 Desk\n", moved);

            // The password is for the user.
            var part = App("press \"Service\"", "ask type in the password", "press \"General\"", "press \"Service\"");
            _terminal.Until("asks you to do something in the app");
            _terminal.Until("Claude (Anna) asks you: type in the");
            var (x, y) = _terminal.Find("Password of the gateway");
            _terminal.Click(x + 2, y + 1);
            _terminal.Type("secret");
            _terminal.Until("••••••");
            _terminal.Click("Set password");
            _terminal.Until("The password is set");
            Press("Done", "I Will Not");
            Assert.Contains("- The password is set", await part);
            Assert.DoesNotContain("secret", string.Join('\n', agent.Told));

            Assert.Equal("The app Gateway for 1.1.20 Gateway in the office is closed.", (await App("leave")).Split('\n')[0]);
            _terminal.Gone("Claude (Anna) works here.");
            _terminal.Gone("Gateway 1.1.20: Claude (Anna)");
            Assert.Equal(("Office", 3), (Setting("name"), Convert.ToInt32(Setting("lamps"))));
        }
        finally { _terminal.Do(() => _frame.Current.Bus.Close()); }
    }

    /// <summary>What an agent with few rights does in an app is seen as a proposal, and becomes part of the project with one yes.</summary>
    [Fact]
    public async Task WhatIsDoneInAnAppIsAccepted()
    {
        await using var agent = await Come(AgentLevel.Minimal);
        var opening = agent.Do("use_app", new { device = "1.1.20" });
        _terminal.Until("wants to use the app Gateway for 1.1.20 Gateway in the office.");
        Press("Allow", "Look at It");
        Assert.Contains("is open in sample+1. The project itself stays as it is, and the app has no bus there.\n", await opening);
        _terminal.Until("CA Claude (Anna) works here, in a proposal.");
        await agent.Do("use_app", new { actions = new[] { "set \"Name\" = Office", "leave" } });
        Assert.Equal("Gateway", Setting("name"));
        _terminal.Until("Claude (Anna) proposes: ");
        _terminal.Click("Accept All");
        _terminal.Until(_ => Setting("name") is "Office", "The new name");
    }

    /// <summary>The user goes on by themselves with the keyboard and the mouse, or ends it.</summary>
    [Fact]
    public async Task TheUserTakesOverOrStops()
    {
        await using var agent = await Come(AgentLevel.Full);
        await agent.Do("use_app", new { device = "1.1.20" });
        _terminal.Until("CA Claude (Anna) works here.");
        // Until then the user only looks on.
        var (x, y) = _terminal.Find("Gateway 1.1.20 in Sample");
        _terminal.Click(x + 3, y + 3);
        _terminal.Type("No");
        Press("Take Over", "Stop");
        _terminal.Until("You have taken this over from Claude (Anna).");
        // It is theirs now, and has not the name of the agent any more.
        _terminal.Gone("Gateway 1.1.20: Claude (Anna)");
        Assert.Equal("Gateway", Setting("name"));
        _terminal.Click(x + 3, y + 3);
        _terminal.Until(_ => _terminal.Screen.Cursor == (x + 3, y + 3), "The cursor in the field");
        _terminal.Screen.Send(new KeyEvent(Key.Char, "a", KeyMods.Ctrl));
        _terminal.Type("Hall");
        _terminal.Press(Key.Tab);
        _terminal.Until(_ => Setting("name") is "Hall", "The name");
        Assert.Contains("Anna has taken over the app Gateway and goes on there.", await agent.Fail("use_app", new { actions = new[] { "press \"More\"" } }));
        Assert.Contains("Anna works in the app Gateway for 1.1.20 Gateway in the office now, and only one can do that at a time.", await agent.Fail("use_app", new { device = "1.1.20" }));

        // Another one opens behind what the user does, and says so.
        await agent.Do("use_app", new { device = "1.1.21" });
        var rows = _terminal.Until("Claude (Anna) works in the app Gateway for 1.1.21 Gateway in the hall now.");
        var line = Array.FindIndex(rows, r => r.Contains("Gateway in the hall now."));
        _terminal.Click(rows[line].IndexOf("Show", StringComparison.Ordinal), line);
        _terminal.Until("Gateway 1.1.21 in Sample");
        _terminal.Click("Stop");
        _terminal.Gone("Gateway 1.1.21: Claude (Anna)");
        _terminal.Until(_ => _terminal.Get(() => _frame.Current.Session!.Apps is [{ State: AgentAppState.Taken }]), "Only the app of the user");
        Assert.Contains("Anna has closed the app Gateway.", await agent.Fail("use_app", new { actions = new[] { "press \"More\"" } }));
    }
}
