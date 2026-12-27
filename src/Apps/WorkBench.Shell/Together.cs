using System.Windows;
using SixSeven.Bus;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>
/// What all windows have in common. A tab can be pulled out of one into a window of its own, and dropped into another.
/// </summary>
internal sealed class OpenWindows
{
    /// <summary>The windows that are open, the one that was used last first.</summary>
    internal List<MainWindow> Windows { get; } = [];
    internal IEnumerable<ProjectView> Tabs => Windows.SelectMany(w => w.Tabs);
    internal List<ProjectView.RecentProject> Recent { get; } = [];
    /// <summary>The tags that the user gave to project files, by the path of the file.</summary>
    internal Dictionary<string, string> Tags { get; } = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    /// <summary>How many devices a project file had when it was here, by the path of the file.</summary>
    internal Dictionary<string, int> Devices { get; } = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    /// <summary>The apps that come with the program, by the folders that they are in, see <see cref="AppPackage.Folder"/>.</summary>
    internal HashSet<string> OwnApps { get; } = [];
    /// <summary>The files with the three lists above are read already.</summary>
    internal bool IsRead { get; set; }
    /// <summary>What the windows had when the user has ended the program: they are closed one after the other then. Null otherwise.</summary>
    internal WindowsLeft? Leaving { get; set; }
    /// <summary>The files that were open in those that are closed already.</summary>
    internal List<string> Left { get; } = [];
    internal string? LeftActive { get; set; }
    /// <summary>The sessions that projects were in when they were closed, by what the projects are known by.</summary>
    internal Dictionary<string, SessionThen> InSessions { get; } = [];
    /// <summary>What agents have left in the background was offered already.</summary>
    internal bool HasOffered { get; set; }
    /// <summary>The projects are opened again at the next start.</summary>
    internal bool KeepsSession { get; set; }
}

/// <summary>A session that a project was in when it was closed.</summary>
internal sealed record SessionThen(string Name, DateTime Started)
{
    /// <summary>Whether one is still the same. Later there may be another one with its name.</summary>
    /// <param name="known">What the project was known by, see <see cref="ProjectView.Known"/>.</param>
    internal bool IsThis(SessionInfo now, string known) => (now.Started - Started).Duration() < TimeSpan.FromSeconds(1) || now.Path is { } path && ProjectView.IsSamePath(Path.GetFullPath(path), known);
}

/// <summary>Which tab stood in which window when the program was ended, so that the next start can put them there again.</summary>
internal sealed class WindowsLeft(IEnumerable<MainWindow> windows)
{
    internal sealed record One(MainWindow Window, WindowPlacement? Place, ProjectView.WorkPage[] Tabs, ProjectView.WorkPage? Active);

    /// <summary>The windows as they were, the one that was used last first.</summary>
    internal One[] Windows { get; } = [.. windows.Select(w => new One(w, WindowPlacement.Of(w), [.. w.Strip], w.Current.Model == null ? null : w.Current.Work[w.Current.WorkIndex]))];
    private readonly Dictionary<ProjectView.WorkPage, ProjectView.WorkPage> _next = [];
    private readonly Dictionary<ProjectView.WorkPage, (string, int)> _kept = [];

    /// <summary>A window has gone, and one of its views is remembered by another window with the same project.</summary>
    internal void GoesOn(ProjectView.WorkPage view, ProjectView.WorkPage with) => _next[view] = with;

    /// <summary>The views of a project were written down in this order.</summary>
    internal void Kept(string file, IReadOnlyList<ProjectView.WorkPage> views) { for (var i = 0; i < views.Count; i++) _kept[views[i]] = (file, i); }

    /// <summary>Which view of which file a tab was; null when it is not there at the next start.</summary>
    internal (string File, int View)? Where(ProjectView.WorkPage tab)
    {
        while (_next.TryGetValue(tab, out var next)) tab = next;
        return _kept.TryGetValue(tab, out var kept) ? kept : null;
    }
}

public sealed partial class ProjectView
{
    /// <summary>What the windows have in common that show the same project. Each has a tree, tables and apps of its own.</summary>
    private sealed class Together
    {
        /// <summary>The first one speaks for all: it writes the log and asks the user.</summary>
        internal List<ProjectView> Views { get; } = [];
        internal string? CopySource;
        internal FileStamp? OpenedFile;
        internal SessionClient? Session;
        internal BusWay? Way;
        /// <summary>What was heard on the bus. It is the same in all windows.</summary>
        internal readonly Monitors Monitors = new();
        /// <summary>There was no connection before the Bus Monitor was started, so none is left when it is stopped.</summary>
        internal bool HadNoBus;
        internal readonly NoticeList Notices = [];
        /// <summary>The interface that the user has heard of because it is in no line of the project.</summary>
        internal (ushort Address, BusWay Way)? InterfaceTold;
        /// <summary>The break of the line to the session that the user was told of last.</summary>
        internal DateTime? AwayTold;
        /// <summary>What was said to be missing in the session. Once is enough.</summary>
        internal string? MissingTold;
        /// <summary>The numbers of the agents that the user knows of. Null until it is known who was there before.</summary>
        internal HashSet<int>? Agents;
        /// <summary>The questions and proposals that the user has heard of, by the topics of their notices, and whether they were asked then.</summary>
        internal readonly Dictionary<string, bool> Asked = [];
        /// <summary>The questions that were answered here. They are there until the session has heard that.</summary>
        internal readonly HashSet<int> Answered = [];
        /// <summary>The apps that agents work in here.</summary>
        internal readonly List<AgentPanel> AgentApps = [];
        /// <summary>As long as this is there, an agent that wants the file gets a session from here.</summary>
        internal IDisposable? Offered;
        internal string? OfferedPath;
        /// <summary>Another window has the same file open. It may be closed by then.</summary>
        internal DateTime OfferAgain;

        // The copy of what is not saved.
        internal RecoverySlot? Slot;
        internal int KeptChanges;
        internal Task Keeping = Task.CompletedTask;

        /// <summary>The keys of closed devices that the user has entered. They are not written down.</summary>
        internal readonly List<uint> Keys = [];
        /// <summary>What is done with devices, as all windows show it.</summary>
        internal readonly JobList Jobs = new();
        // One thing is done after the other, for they are on the same bus. These wait for their turn.
        internal readonly List<Operation> Operations = [];
        internal Operation? Operating;
        /// <summary>The window that does it.</summary>
        internal ProjectView? Operator;
        internal bool WantsSerials;

        internal Together() => (Jobs.Stop, Jobs.Arrange) = (Stop, Arrange);

        /// <summary>Ends what is done now, or takes out what waits.</summary>
        internal void Stop(JobLine line)
        {
            if (Operating is { } now && now.Line == line) { ProjectView.Stop(now); return; }
            if (Operations.Find(o => o.Line == line) is not { } waiting) return;
            Operations.Remove(waiting);
            End(waiting, Knx.Ets.Common.Types.OnlineOperationState.Canceled, "Not started");
        }

        /// <summary>Puts those that wait into another order. What has begun or was taken out in the meantime is left alone, and so is what has come since then.</summary>
        private void Arrange(IReadOnlyList<JobLine> order)
        {
            var next = new Queue<Operation>(order.Distinct().Select(l => Operations.Find(o => o.Line == l)).OfType<Operation>());
            var moved = next.Select(o => o.Line).ToHashSet();
            for (var i = 0; i < Operations.Count; i++) if (moved.Contains(Operations[i].Line)) Operations[i] = next.Dequeue();
            Jobs.Follow([.. Operations.Select(o => o.Line!)]);
        }
    }

    private Together _together;
    private bool IsFirst => _together.Views[0] == this;
    private IEnumerable<ProjectView> Beside => _together.Views.Where(v => v != this);

    private string? _copySource { get => _together.CopySource; set => _together.CopySource = value; }
    private FileStamp? _openedFile { get => _together.OpenedFile; set => _together.OpenedFile = value; }
    private SessionClient? _session { get => _together.Session; set => _together.Session = value; }
    private BusWay? _way { get => _together.Way; set => _together.Way = value; }
    private RecoverySlot? _slot { get => _together.Slot; set => _together.Slot = value; }
    private int _keptChanges { get => _together.KeptChanges; set => _together.KeptChanges = value; }
    private Task _keeping { get => _together.Keeping; set => _together.Keeping = value; }
    private List<Operation> _operations => _together.Operations;
    private Operation? _operating { get => _together.Operating; set => _together.Operating = value; }
    private bool _wantsSerials { get => _together.WantsSerials; set => _together.WantsSerials = value; }

    /// <summary>The project is not shown here any more, and goes on elsewhere.</summary>
    private void LeaveOthers()
    {
        if (_together.Session is { } s) Unlisten(s);
        _together.Views.Remove(this);
        // Whoever is first now takes care of the copies.
        _together = new() { Views = { this } };
        NoticeBar.Notices = _together.Notices;
        SidebarOperations.Show(Jobs);
        UseBus();
    }

    /// <summary>A view for the same project in another window.</summary>
    internal ProjectView Twin(MainWindow frame) =>
        new(frame, _runtime.Beside(), _together) { Person = Person, Ui = Ui, StartSession = StartSession, SearchInterfaces = SearchInterfaces };

    /// <summary>Shows the project of the others, with a layout that one of them had.</summary>
    internal WorkPage Begin(SavedWorkspace state, int number)
    {
        _runtime.Attach(Beside.First()._model!);
        _work[0].Number = number;
        Restore(state);
        return _work[0];
    }

    /// <summary>The view of the same project that is in a window.</summary>
    internal ProjectView? In(MainWindow frame) => _together.Views.Find(v => v.Frame == frame);

    /// <summary>Brings the project into sight, in whatever window it is.</summary>
    internal void Come()
    {
        Frame.Switch(this);
        if (Frame.Desk.Windows[0] == Frame) return;
        if (Frame.WindowState == System.Windows.WindowState.Minimized) Frame.WindowState = System.Windows.WindowState.Normal;
        Frame.Activate();
    }

    /// <summary>The user works in this window now, and is done with what was written in the others.</summary>
    internal void ComeToFront(Window window)
    {
        if (_model == null) return;
        foreach (var v in _together.Views) v.EndEdit(window);
        _runtime.ComeToFront();
        // What is done from now on is done by the user, or by the app that is seen here.
        ActivateApp();
    }

    /// <summary>Goes into another window, with the panels that have windows of their own.</summary>
    internal void MoveTo(MainWindow frame)
    {
        Frame = frame;
        foreach (var panel in _work.SelectMany(w => w.AllPanels)) if (panel.Floating is { } window) window.Owner = frame;
        foreach (var (window, _) in _following) window.Owner = frame;
    }

    /// <summary>Closes the project in all windows.</summary>
    internal bool CloseEverywhere()
    {
        foreach (var v in _together.Views.OrderBy(v => v == this).ToList()) if (!v.Frame.CloseTab(v, v != this)) return false;
        return true;
    }
}
