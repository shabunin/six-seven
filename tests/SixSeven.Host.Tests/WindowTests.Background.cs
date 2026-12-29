using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core.Sessions;

namespace SixSeven.Host.Tests;

// An agent begins without the user: with a file that is open in the window, or in the background.
public sealed partial class WindowTests
{
    /// <summary>What the program of an agent has of the sessions: the same folder, and nothing else of the window.</summary>
    private SessionStore OfAgent(bool canStart = false)
    {
        var store = new SessionStore(_window.Sessions.Folder);
        store.Starter = name => { if (canStart) Serve(store, name); else throw new IOException("No session has to be started for that."); };
        return store;
    }

    [Fact]
    public void An_agent_gets_the_file_that_is_open_with_all_that_is_not_saved() => BeforeSession(() =>
    {
        var path = Save("house.knxproj");
        Assert.True(_window.Open(path));
        Settle();
        DeviceOf(new Model(_window.Model!.File), 0).Name = "Not saved";
        var store = OfAgent();
        string Ask() { var asked = Task.Run(() => store.SessionFor(path)); Until(() => asked.IsCompleted); return asked.GetAwaiter().GetResult(); }
        Assert.Equal("sample", Ask());
        Assert.Equal("sample", _window.Session?.Name);
        Assert.Contains("Session sample started for an agent", Text);
        using (var agent = Join("sample", "Claude", "agent")) Assert.Equal(("Not saved", "Claude (no owner)"), (DeviceOf(new Model(agent.File), 0).Name, agent.Me!.Name));
        // The next one comes into the same.
        Assert.Equal("sample", Ask());

        // The session has ended, and the file is still open here.
        Answer(true, () => Menu("Session", "_End the session…"));
        Assert.Null(_window.Session);
        lock (_serverLock) { _server!.Dispose(); _server = null; }
        Assert.Equal("sample", Ask());
        Assert.Equal("sample", _window.Session?.Name);
        Assert.Single(_window.Sessions.All());
    });

    [Fact]
    public void A_file_that_was_closed_is_opened_by_the_agent_itself() => BeforeSession(() =>
    {
        var path = Save("house.knxproj");
        Assert.True(_window.Open(path));
        Settle();
        // Under another name it is another file.
        Portable.Windows.HiddenHost.Picker = _ => [Path.Combine(_folder, "other.knxproj")];
        try { Menu("File", "Save _as…"); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Equal(Path.Combine(_folder, "other.knxproj"), _window.Model!.File.Path);
        var store = OfAgent(true);
        var asked = Task.Run(() => store.SessionFor(path));
        Until(() => asked.IsCompleted);
        Assert.Equal(("house", true), (asked.Result, store.Find("house")!.IsBackground));
        Assert.Null(_window.Session);
    });

    [Fact]
    public void What_an_agent_has_left_in_the_background_is_offered_at_the_start() => BeforeSession(() =>
    {
        var path = Save("house.knxproj");
        Leave(_frame);
        var store = OfAgent(true);
        Assert.Equal("house", store.SessionFor(path));
        using (var agent = SessionClient.Attach(store, "house", "Claude", "agent", _ => { }))
        {
            using var there = SessionClient.Attach(store, agent.BeginDraft(Blinds).Name, "Claude", "agent", _ => { }, pass: agent.Pass);
            DeviceOf(new Model(there.File), 0).Name = "Blind drive";
            there.SetReady(true, "One blind.");
            Arrive(agent, () => agent.Drafts.Any(d => d.IsProposal));
        }
        StartAgain();
        Until(() => NoticesNow.Length > 0);
        Assert.Equal(["News: An agent has worked on Sample in the background. Session house: 1 pending proposal."], NoticesNow);
        Assert.Equal(["Sessions:", "*house", "On another computer…"], AttachLines());
        Assert.Contains("in the background, 1 proposal pending", Text);
        CloseQuick();
        Answer("Join");
        Until(() => _window.Session?.Name == "house");
        // It has waited all the time, and nobody has accepted it.
        Until(() => NoticesNow is [$"Good: Proposal of Claude (no owner): {Blinds}. One blind."]);
        var m = new Model(_window.Model!.File);
        Assert.Equal("", DeviceOf(m, 0).Name ?? "");
        Answer("Accept All");
        Until(() => DeviceOf(m, 0).Name == "Blind drive");
        foreach (var s in _draftServers) s.Dispose();
    });

    [Fact]
    public void The_others_hear_all_that_is_selected() => InSession((m, other) =>
    {
        Person Anna() => other.People.Single(p => p.Name == "Anna");
        other.Pump();
        Select("1.1  ");
        Click(RowsNow[0]);
        Press('A', true);
        Settle();
        Arrive(other, () => Anna().Selected.Count == 2);
        Assert.Equal([DeviceOf(m, 0).Id, DeviceOf(m, 1).Id], Anna().Selected);
        Assert.Equal((DeviceOf(m, 0).Id, true), (Anna().At, Anna().Where.EndsWith(" and 1 more", StringComparison.Ordinal)));
        // Of a group object the others see its device in their tree.
        Select("1.1.1");
        var objects = RowsNow;
        Click(objects[0]);
        Settle();
        var one = Assert.IsType<ComObjectInstanceRef>(((Row)objects[0].Item).Of);
        Arrive(other, () => Anna().Selected is [var id] && id == one.Id);
        Assert.Equal(DeviceOf(m, 0).Id, Anna().At);
        // In a panel with a tree of its own it is the same. An agent takes it for what the user means.
        var tree = TopologyBeside();
        ClickLine(tree, "1.1.2");
        Arrive(other, () => Anna().Selected is [var id] && id == DeviceOf(m, 1).Id);
        Assert.Equal((DeviceOf(m, 1).Id, "1.1.2 Two channels"), (Anna().At, Anna().Where));
        var row = Below(_window.WorkPanels.Single().Project!.List).OfType<DataGridRow>().First();
        Click(row);
        Settle();
        one = Assert.IsType<ComObjectInstanceRef>(((Row)row.Item).Of);
        Arrive(other, () => Anna().Selected is [var id] && id == one.Id);
        Assert.Equal(DeviceOf(m, 1).Id, Anna().At);
        ClickLine(_window.Tree, "1.1.1");
        Arrive(other, () => Anna().At == DeviceOf(m, 0).Id);
    });

    /// <summary>Opens the panel Topology beside that of the project.</summary>
    /// <returns>Its tree.</returns>
    private TreeView TopologyBeside()
    {
        _frame.Height = 1000;
        var tree = _window.OpenPanel("Topology", Dock.Top).Project!.Outline;
        foreach (var n in NodesOf(tree)) n.IsExpanded = true;
        Settle();
        return tree;
    }
}
