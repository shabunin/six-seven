using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host;

public sealed partial class ProjectView
{
    // One project editor belongs to the runtime. Inactive layouts keep their live
    // auxiliary controls and a slot for that editor when the user comes back.
    internal sealed class WorkPage(ProjectView view)
    {
        internal ProjectView View => view;
        /// <summary>The number in its name. It keeps it, wherever its tab is moved to.</summary>
        internal int Number { get; set; }
        /// <summary>The panels besides that of the project.</summary>
        internal readonly List<WorkPanel> Panels = [];
        /// <summary>The panel of the project in this view. It is always there, but it can be closed.</summary>
        internal WorkPanel Main => _main ??= new MainPanel(this);
        private WorkPanel? _main;
        internal IEnumerable<WorkPanel> AllPanels => Panels.Append(Main);
        internal bool IsCurrent => view._work[view._workIndex] == this;
        /// <summary>Stands for the editor of the project while another view has it.</summary>
        internal readonly Grid Slot = new();
        /// <summary>Holds the panels of a view that is not shown.</summary>
        internal readonly Grid Stored = new();
        /// <summary>It was shown before, so its panels are there.</summary>
        internal bool IsBuilt;
        internal SavedWorkspace? State;
    }

    private readonly List<WorkPage> _work;
    private int _workIndex;
    internal int WorkIndex => _workIndex;
    internal int WorkCount => _work.Count;
    internal IReadOnlyList<WorkPage> Work => _work;
    /// <summary>The views of the project in all windows.</summary>
    private IEnumerable<WorkPage> AllWork => _together.Views.SelectMany(v => v._work);
    private int FreeNumber => Enumerable.Range(1, int.MaxValue).First(n => AllWork.All(p => p.Number != n));
    /// <summary>How a view looks: what is open in it and what is chosen.</summary>
    internal SavedWorkspace StateOf(WorkPage page) => page == _work[_workIndex] ? Snapshot() : page.State!;

    /// <summary>The names of the panels that are open in a view, for its tab: those in the window from the top and the left, then those with windows of their own.</summary>
    internal string PanelsOf(WorkPage page)
    {
        var project = TitleOf(page.IsCurrent ? _treePart : page.State?.Section);
        string NameOf(WorkPanel panel) => panel == page.Main ? project : panel.Title;
        IEnumerable<string> Docked(FrameworkElement? place) => place switch
        {
            TabControl group => group.Items.OfType<TabItem>().SelectMany(t => Docked(t.Content as FrameworkElement)),
            Grid { Tag: Dock } split => split.Children.OfType<FrameworkElement>().SelectMany(Docked),
            _ => page.AllPanels.Where(p => p.Body == place).Select(NameOf),
        };
        // A view that was not shown since the start has only what was written down of it.
        IEnumerable<string> Named(string kind) => kind == ProjectKind ? [project] : !IsOfApp(kind) ? [kind] : OwnApp(kind) is { } app ? [app.Name] : [];
        IEnumerable<string> Kept(PaneLayout? n) => n?.Kind switch
        {
            null or NoKind => [],
            "Tabs" => (n.Tabs ?? []).SelectMany(Kept),
            "Rows" or "Columns" => Kept(n.First).Concat(Kept(n.Second)),
            var kind => Named(kind),
        };
        var names = page.IsCurrent || page.IsBuilt
            ? Docked((page.IsCurrent ? DockRoot : page.Stored).Children.OfType<FrameworkElement>().FirstOrDefault()).Concat(page.AllPanels.Where(p => p.Floating != null).Select(NameOf))
            : Kept(page.State?.Root).Concat((page.State?.Floating ?? []).SelectMany(Named)).Concat(page.Panels.Select(NameOf));
        var all = names.GroupBy(n => n).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ×{g.Count()}").ToList();
        return all.Count == 0 ? "No panels" : string.Join(", ", all);
    }

    private void AddWorkView(object sender, RoutedEventArgs e) => NewWorkTab();

    internal void NewWorkTab()
    {
        if (_model == null) return;
        var state = CaptureView() with { Page = nameof(TablePage) };
        AddWorkTab(new(new("Project"), [], View: state), FreeNumber);
    }

    /// <returns>Null when what is written now cannot be left.</returns>
    internal WorkPage? AddWorkTab(SavedWorkspace state, int number)
    {
        var page = new WorkPage(this) { State = state, Number = number };
        _work.Add(page);
        SwitchWorkTab(_work.Count - 1);
        if (_workIndex == _work.Count - 1) return page;
        _work.Remove(page);
        return null;
    }

    /// <summary>Takes views in that are only remembered, for the next time.</summary>
    /// <param name="told">Is told for each of them, by its number in the order, what it is here.</param>
    private void Adopt(ProjectLayouts others, Action<int, WorkPage> told)
    {
        for (var i = 0; i < others.Views.Length; i++)
        {
            _work.Add(new(this) { State = others.Views[i], Number = FreeNumber });
            told(i, _work[^1]);
        }
    }

    /// <summary>Puts the views into the order that their tabs have.</summary>
    internal void Arrange(IEnumerable<WorkPage> order)
    {
        var current = _work[_workIndex];
        var wanted = order.Where(_work.Contains).ToList();
        if (wanted.Count != _work.Count) return;
        _work.Clear();
        _work.AddRange(wanted);
        _workIndex = _work.IndexOf(current);
    }

    internal void Choose(WorkPage page) => SwitchWorkTab(_work.IndexOf(page));
    /// <param name="keepsApps">Its apps go on in the view that is shown then. They cannot go into another window.</param>
    internal void Close(WorkPage page, bool keepsApps = false) => CloseWorkTab(_work.IndexOf(page), keepsApps);

    internal void SwitchWorkTab(int index)
    {
        SetOverview(false);
        if (index == _workIndex || index < 0 || index >= _work.Count || _model == null) return;
        if (!Table.CommitEdit(DataGridEditingUnit.Cell, true) || !Table.CommitEdit(DataGridEditingUnit.Row, true)) return;
        // A panel that is held over the tab of the view stays in the hand, and its window is the one that has the mouse.
        if (_dragging is not { IsOpening: true }) EndDockDrag();
        var old = _work[_workIndex];
        old.State = Snapshot();
        foreach (var panel in old.AllPanels) if (panel != _dragging?.Panel) panel.Floating?.Hide();
        _activePanel = _lastTree = null;
        if (old.Main.IsOpen) PanelDock.Replace(Primary, old.Slot);
        Carry(DockRoot, old.Stored);
        old.IsBuilt = true;
        _workIndex = index;
        var page = _work[index];
        var state = page.State!;
        if (!page.IsBuilt) Restore(state);
        else
        {
            Carry(page.Stored, DockRoot);
            if (page.Slot.Parent != null) PanelDock.Replace(page.Slot, Primary);
            page.IsBuilt = false;
            _restoring = true;
            try
            {
                SetTreePart(state.Section);
                ApplyView(state.View);
            }
            finally { _restoring = false; }
            RefreshPanels();
            ConnectPanels();
            foreach (var panel in page.AllPanels)
            {
                panel.Project?.RefreshValues();
                if (Frame.Current == this && panel.Floating is { } window) { window.ShowActivated = false; window.Show(); }
            }
        }
        UpdateEngineering();
        PanelsChanged();
        ShowSelection();
        ActivateApp();
        Frame.RefreshHeader();
        if (!IsVisible) return;
        if (Primary.IsVisible) Pages.Focus();
        else FocusNext();
    }

    private static void Carry(Grid from, Grid to)
    {
        if (from.Children.Count == 0) return;
        var all = from.Children[0];
        from.Children.Clear();
        to.Children.Add(all);
    }

    private void ReleaseWorkPage(int index)
    {
        var current = _workIndex;
        _workIndex = index;
        _restoring = true;
        try
        {
            foreach (var panel in _panels.ToArray()) RemovePanel(panel);
            CloseWindow(_work[index].Main);
        }
        finally { _restoring = false; _workIndex = current; }
    }

    internal void CloseWorkTab(int index, bool keepsApps = false)
    {
        if (index < 0 || index >= _work.Count) return;
        if (_work.Count == 1) { CloseProject(); return; }
        // An app may ask, and then the view stays.
        if (!keepsApps && _work[index].Panels.Select(p => p.App).OfType<AppPage>().ToList().Any(a => !CloseApp(a.Package))) return;
        if (index == _workIndex) SwitchWorkTab(index == 0 ? 1 : index - 1);
        if (index == _workIndex) return;
        // One that was only about to start does so where the view goes.
        foreach (var app in _work[index].Panels.Select(p => p.App).OfType<AppPage>().Where(a => a.IsWaiting).ToList()) CloseApp(app.Package);
        // Those that agents work in go on: they are not the user's to end with a view.
        PutBack(TakeApps(_work[index]));
        ReleaseWorkPage(index);
        _work.RemoveAt(index);
        if (index < _workIndex) _workIndex--;
        Frame.RefreshHeader();
    }

    private void ClearWorkTabs()
    {
        _restoreVersion++;
        // The apps end with the project, which tells them so first. Only their places go now.
        _restoring = true;
        try { foreach (var panel in _work.SelectMany(w => w.Panels).Where(p => p.IsOfApp).ToList()) Discard(panel); }
        finally { _restoring = false; }
        for (int i = 0; i < _work.Count; i++)
            if (i != _workIndex) ReleaseWorkPage(i);
        ResetPanels();
        _work.Clear();
        _work.Add(new(this) { Number = 1 });
        _workIndex = 0;
    }
}
