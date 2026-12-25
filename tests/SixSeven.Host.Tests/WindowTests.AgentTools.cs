using System.Text.RegularExpressions;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;
using Agent = SixSeven.Scripts.Tests.Agent;
using Device = Knx.Ets.Sdk.Project.Device;

namespace SixSeven.Host.Tests;

/// <summary>The whole way: the program of an agent with its tools, the session, and the app in the window of the user.</summary>
public sealed partial class WindowTests
{
    private const string NoBusHere = "no connection";

    /// <summary>The program of an agent, started with an invitation of Anna. It keeps all that is its own in the folder of the test.</summary>
    private void WithTools(AgentLevel level, Action<Agent> test, VirtualBus? bus = null) => WithAgents(() =>
    {
        string Own(string name) => Path.Combine(_folder, "of-agent", name);
        string[] with = ["--session", "sample", "--invitation", _window.Session!.Invite(level), "--sessions-in", _window.Sessions.Folder, "--folder", AgentsFolder, "--scripts", Own("scripts"), "--catalog", Own("catalog"), "--journal", Own("journal")];
        var agent = Meanwhile(Task.Run(() => Agent.Start(with, Serve, new() { Name = "claude", Version = "1" })));
        try { test(agent); }
        finally { Meanwhile(Task.Run(async () => { await agent.DisposeAsync(); return true; })); }
    }, bus);

    /// <summary>An ordinary app belongs to no device. The agent works in it with the same tool, and is asked for each address that it wants to send to.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public void An_agent_works_in_an_ordinary_app_with_its_tools(int step)
    {
        var level = step switch { 1 => AgentLevel.Minimal, 2 => AgentLevel.ProjectOnly, 3 => AgentLevel.ProjectAndBus, _ => AgentLevel.Full };
        var (isProposal, hasBus) = (step == 1, step >= 3);
        var bus = new VirtualBus { Devices = { new VirtualDevice(0x1101) { Groups = { [1] = [0], [2] = [1] } }, new VirtualDevice(0x1114) } };
        WithTools(level, agent =>
        {
            string App(params string[] actions) => Tool(agent, "use_app", new { actions });
            string? Comment() => _window.Model!.Project.DefaultInstallation.AllDevices.Cast<Device>().Single(d => d.IndividualAddressString == "1.1.20").Comment;
            string[] Names() => [.. _window.Model!.Project.DefaultInstallation.AllGroupAddresses.Cast<GroupAddress>().Select(g => g.Name)];
            _window.Add(TestApps.PackList(_folder));
            _says = q => !q.What.EndsWith("0/0/2", StringComparison.Ordinal);

            Assert.StartsWith("- Gateway, for 1.1.20 Gateway in the office; 1.1.21 Gateway in the hall\n- Address list, for no certain device\n\n# In the panel of an app\n", Tool(agent, "use_app"));
            Assert.Equal($"""
                {(isProposal ? "App 2, Address list, is open in sample+1. The project itself stays as it is, and the app has no bus there." : "App 1, Address list, is open.")}
                1 button "Read values"
                2 button "Switch"
                3 button "Show in the project"
                - 3 group addresses in Sample
                4 field "Filter" = 
                - Selected in the project
                - No device
                5 button "Write comment"
                6 button "Ask devices"
                7 field "Comment" = 
                8 list (Table), 3 rows: Address | Name | Value
                9 row 0/0/1 | Kitchen | -
                10 row 0/0/2 | Hall | -
                11 row 2/1/1 | Everything off | -
                """, Tool(agent, "use_app", new { app = "address list" }));

            // Values may be read without a question: nothing is changed by that.
            var read = App("set \"Kitchen\"/Name = Kitchen light", "press \"Read values\"", hasBus ? "wait for \"have a value\" 10" : "wait for \"no connection\"");
            Assert.StartsWith($"Changed in the {(isProposal ? "proposal" : "project")}: “Change name of group address”\n", read);
            Assert.Contains(hasBus ? "- 2 of 3 have a value\n9 row 0/0/1 | Kitchen light | 00\n10 row 0/0/2 | Hall | 01" : $"- {NoBus}\n9 row 0/0/1 | Kitchen light | -", read);

            // To send something is another matter. Each address has its own yes, which counts until the app is given back.
            string Switch(string which, string how) => App($"press \"{which}\"", "press \"Switch\"", $"press \"Switch {how}\"");
            Assert.Contains(hasBus ? "- 0/0/1 is on\n" : $"- 0/0/1 was not sent. {NoBus}\n", Switch("Kitchen light", "on"));
            var other = Switch("Hall", "off");
            Assert.Contains(step switch { 3 => "- 0/0/2 was not sent: Anna does not want that", 4 => "- 0/0/2 is off\n", _ => $"- 0/0/2 was not sent. {NoBus}\n" }, other);
            Assert.Equal(step == 4, other.Contains("1 telegram was sent.", StringComparison.Ordinal));
            // The menu that was pressed is closed again, and nobody is told of it.
            Assert.DoesNotContain("Switch on", other);
            Assert.Contains(hasBus ? "- 0/0/1 is off\n" : $"- 0/0/1 was not sent. {NoBus}\n", Switch("Kitchen light", "off"));
            Assert.Equal((0, step == 4 ? 0 : 1, hasBus ? 2 : 0), (bus.Devices[0].Groups[1][0], bus.Devices[0].Groups[2][0], bus.Said.Count(t => t.IsGroup && t.Destination == 1 && t.Service == Service.GroupValueWrite)));

            // The agent selects for the app what a person would select in the tree of the project.
            Assert.Contains("- 1.1.20 Gateway in the office\n", App("select 1.1.20", "set \"Comment\" = Checked", "press \"Write comment\""));
            Assert.Contains(hasBus ? "- 1.1.20 is MV-07B0" : $"- {NoBus}", App("press \"Ask devices\"", $"wait for \"{(hasBus ? "1.1.20 is" : "no connection")}\" 10"));
            Assert.Equal("The app points to 0/0/1 Kitchen light in the project.\n- 0/0/1 is shown", App("press \"Show in the project\""));
            var end = App("leave");
            Assert.StartsWith("The app Address list is closed.", end);

            if (isProposal)
            {
                Assert.Contains("This is in your proposal sample+1", end);
                Assert.Equal(("", "Kitchen"), (Comment(), Names()[0]));
                Until(() => NoticesNow.Any(n => n.Contains("proposes", StringComparison.Ordinal)));
                InWindow<MergeWindow>(() => Answer("Look at Changes…"), w => Click(w.Ok));
                Until(() => Comment() == "Checked");
            }
            else
            {
                Assert.Equal("Checked", Comment());
                Assert.StartsWith("Taken back: Write comments", Tool(agent, "undo"));
                Assert.Equal("", Comment());
            }
            Assert.Equal(["Kitchen light", "Hall", "Everything off"], Names());
            Assert.Equal(step switch
            {
                4 => [],
                3 => ["use the app Address list", "let the app Address list work with 0/0/1", "let the app Address list work with 0/0/2", "let the app Address list work with 1.1.20"],
                _ => new[] { "use the app Address list" },
            }, _asked);
        }, bus);
    }

    /// <summary>Our own app for scripts is an ordinary app too. The user has it open as well, and what stands there stays as it is.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public void An_agent_works_in_the_scripts_app_with_its_tools(int step) => WithScriptsFolder(() =>
    {
        var level = step switch { 1 => AgentLevel.Minimal, 2 => AgentLevel.ProjectOnly, 3 => AgentLevel.ProjectAndBus, _ => AgentLevel.Full };
        var (isProposal, hasBus) = (step == 1, step >= 3);
        var bus = new VirtualBus { Devices = { new VirtualDevice(0x1101) { Groups = { [1] = [0], [2] = [1] } } } };
        WithTools(level, agent =>
        {
            string App(params string[] actions) => Tool(agent, "use_app", new { actions });
            string Name() => _window.Model!.Project.DefaultInstallation.AllDevices.Cast<Device>().Single(d => d.IndividualAddressString == "1.1.20").Name;
            _says = q => !q.What.EndsWith("0/0/2", StringComparison.Ordinal);
            var own = _window.Start(AddScripts())!;
            Settle();
            var editor = (FrameworkElement)own.UI!.FindName("Editor");
            Write(editor, "log('mine');");

            var open = Tool(agent, "use_app", new { app = "scripts" });
            Assert.StartsWith(isProposal ? "App 2, Scripts, is open in sample+1. The project itself stays as it is, and the app has no bus there.\n" : "App 1, Scripts, is open.\n", open);
            Assert.Contains("field \"Script\" = /**\\n * @name New script\\n", open);

            // A script is written and tried. Then it is done for real, which is a step of the agent.
            var tried = App("set \"Script\" = /**\\n * @name Names\\n */\\nproject.device('1.1.20').name = 'By script';", "press \"Try\"");
            Assert.Contains("row ~ | Device | 1.1.20 Gateway in the office | name: \"Gateway in the office\" → \"By script\"\n", tried);
            Assert.DoesNotContain("Changed in the", tried);
            var place = isProposal ? "proposal" : "project";
            Assert.StartsWith($"Changed in the {place}: “Script: Names”\n", App($"press {Regex.Match(open, "([0-9]+) button \"Apply\"").Groups[1].Value}"));
            Assert.Equal(isProposal ? "Gateway in the office" : "By script", Name());

            // What it sends needs a yes for each address.
            string Send(string group) => App($"set \"Console input\" = bus.write('{group}', 1)", "key Enter");
            App("set \"Bus\" = Write", "press \"Console\"");
            Assert.Contains(hasBus ? "1 telegram was sent." : NoBusHere, Send("0/0/1"));
            Assert.Contains(step switch { 3 => "Anna does not want that", 4 => "1 telegram was sent.", _ => NoBusHere }, Send("0/0/2"));
            Assert.Equal((hasBus ? 1 : 0, 1), (bus.Devices[0].Groups[1][0], bus.Devices[0].Groups[2][0]));

            // The app asks before a script is lost. The agent answers that as a person does.
            Assert.Contains("- \"Names\" is not saved. Close Scripts all the same?", Meanwhile(Task.Run(() => agent.Fail("use_app", new { actions = new[] { "leave" } }))));
            var end = App("press \"OK\"");
            Assert.StartsWith("The app Scripts is closed.", end);
            if (isProposal)
            {
                Assert.Contains("This is in your proposal sample+1", end);
                Until(() => NoticesNow.Any(n => n.Contains("proposes", StringComparison.Ordinal)));
                InWindow<MergeWindow>(() => Answer("Look at Changes…"), w => Click(w.Ok));
                Until(() => Name() == "By script");
            }
            else
            {
                Assert.StartsWith("Taken back: Script: Names", Tool(agent, "undo"));
                Assert.Equal("Gateway in the office", Name());
            }
            Assert.Equal(step switch
            {
                4 => [],
                3 => ["use the app Scripts", "let the app Scripts work with 0/0/1", "let the app Scripts work with 0/0/2"],
                _ => new[] { "use the app Scripts" },
            }, _asked);
            Until(() => AgentPanels.Length == 0 && _window.Session!.Apps.Count == 0);
            Assert.Equal("log('mine');", TextOf(editor));
            Assert.Empty(Scripts);
        }, bus);
    });

    /// <summary>What a tool answers. The window works meanwhile.</summary>
    private string Tool(Agent agent, string tool, object? with = null) => Meanwhile(Task.Run(() => agent.Do(tool, with)));

    /// <summary>"Set up the gateway 1.1.20." The agent has nothing but its tools, and goes as far as its level allows.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public void An_agent_sets_up_a_gateway_with_its_tools(int step)
    {
        var level = step switch { 1 => AgentLevel.Minimal, 2 => AgentLevel.ProjectOnly, 3 => AgentLevel.ProjectAndBus, _ => AgentLevel.Full };
        var (isProposal, hasBus, bus) = (step == 1, step >= 3, GatewayBus());
        WithTools(level, agent =>
        {
            string App(params string[] actions) => Tool(agent, "use_app", new { actions });

            Assert.Contains(isProposal ? "Your level is “Minimal”" : "You are Claude (Anna).", Tool(agent, "describe_project"));
            Assert.StartsWith("- Gateway, for 1.1.20 Gateway in the office; 1.1.21 Gateway in the hall\n\n# In the panel of an app\n", Tool(agent, "use_app"));
            var panel = Tool(agent, "use_app", new { device = "1.1.20" });
            Assert.StartsWith(isProposal ? $"App 2, {InOffice}, is open in sample+1. The project itself stays as it is, and the app has no bus there.\n- Gateway 1.1.20 in Sample\n1 tab \"General\" (open)\n"
                : $"App 1, {InOffice}, is open.\n- Gateway 1.1.20 in Sample\n1 tab \"General\" (open)\n", panel);
            Assert.Contains("\"Name\" = Office", App("set \"Name\" = Office", "set \"Operation\" = In groups"));

            // It looks for the lamps on the bus. Where it may not, somebody has written them down.
            var found = App("press \"Lamps\"", "press \"Search\"");
            if (hasBus) Assert.Contains("- 3 lamps found\n", found);
            else
            {
                Assert.Contains(NoBus, found);
                File.WriteAllText(Path.Combine(AgentsFolder, "office.lamps"), "0;LED;0;Lamp 0\n1;LED;0;Lamp 1\n5;Emergency;0;Lamp 5");
                Assert.Contains("- 3 lamps imported\n", App("press \"Import…\"", "set \"File name\" = office.lamps", "press \"Open\""));
            }
            Assert.Contains("row 5 | Emergency | Exit | 4", App("set \"Lamp 5\"/Name = Exit", "set \"Exit\"/Group = 4"));
            Assert.Contains("Desk", App("double \"Lamp 1\"", "set \"Name\" = Desk", "press \"OK\"", "press \"Groups\"", "drag \"Desk\" to \"Group 1\"", "drag \"Lamp 0\" to \"Group 1\""));

            // The password is for the user. They see it in the window, and type it in there.
            var part = Task.Run(() => agent.Do("use_app", new { actions = new[] { "press \"Service\"", "ask type in the password", "press \"General\"", "press \"Service\"" } }));
            Until(() => NoticesNow.Any(n => n.Contains("asks you to do something in the app", StringComparison.Ordinal)));
            Assert.Contains($"Warning: Claude (Anna) asks you to do something in the app {InOffice}: type in the password", NoticesNow);
            Answer("Show");
            var its = ItsPanel;
            ClickAt(InApp(its, e => e is PasswordBox));
            Type("secret");
            ClickAt(InApp(its, e => e is Button { Content: "Set password" }));
            Until(() => its.App.Dispatcher.Invoke(() => Roots(its).SelectMany(Below).OfType<TextBlock>().Any(t => t.Text == "The password is set")));
            Click(its.Page.DoneButton);
            Assert.Contains("- The password is set", Meanwhile(part));

            // Another tool finds what was done there.
            Assert.Contains("Office", Tool(agent, "run_script", new { code = "return project.device('1.1.20').parameters.find(p => p.name === 'Name').text" }));
            var end = App("leave");
            Assert.StartsWith($"The app {InOffice} is closed.", end);
            if (isProposal)
            {
                Assert.Contains("This is in your proposal sample+1", end);
                Assert.Equal(("Gateway", ""), (Setting("name"), Kept(_window.Model!.Model)));
                Until(() => NoticesNow.Any(n => n.Contains("proposes", StringComparison.Ordinal) || n.Contains("proposal", StringComparison.Ordinal)));
                InWindow<MergeWindow>(() => Answer("Look at Changes…"), w => Click(w.Ok));
                Until(() => Setting("name") is "Office");
            }
            else
            {
                Assert.DoesNotContain("proposal", end);
                Assert.Contains("sample.knxproj", Tool(agent, "save_project", new { file = "sample.knxproj" }));
                Assert.True(File.Exists(Path.Combine(AgentsFolder, "sample.knxproj")));
            }

            // It is the same in the end, whoever had to say yes to it.
            Assert.Equal(("Office", 1, 3), (Setting("name"), Convert.ToInt32(Setting("operation")), Convert.ToInt32(Setting("lamps"))));
            Assert.Equal("TEST-2 lamps-1.1.20: 0;LED;1;Lamp 0 1;LED;1;Desk 5;Emergency;4;Exit", Kept(_window.Model!.Model));
            Assert.Equal(step switch
            {
                4 => [],
                3 => [$"use the app {InOffice}", "let the app Gateway work with 1.1.20 Gateway in the office"],
                _ => new[] { $"use the app {InOffice}" },
            }, _asked);
            Until(() => AgentPanels.Length == 0 && _window.Session!.Apps.Count == 0);
            Assert.DoesNotContain("secret", string.Join('\n', agent.Told));
        }, bus);
    }
}
