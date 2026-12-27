using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SixSeven.Host;

public sealed partial class ProjectView
{
    /// <summary>What a layout has for an app: this, and the identifier of the app.</summary>
    private const string AppPrefix = AppKind + "/";
    private static string KindOf(WorkPanel panel) => panel.App is { } app ? AppPrefix + app.Package.AppId : panel.Kind;
    private static bool IsOfApp(string kind) => kind == AppKind || kind.StartsWith(AppPrefix, StringComparison.Ordinal);

    /// <summary>
    /// The app that a layout means, when it comes with the program. Only such an app is started by a layout. Others may ask for something
    /// at their start, or be made for work that is not wanted again, so the user starts them.
    /// </summary>
    private AppPackage? OwnApp(string kind) => !kind.StartsWith(AppPrefix, StringComparison.Ordinal) ? null :
        _runtime.Packages.FirstOrDefault(p => p.AppId == kind[AppPrefix.Length..] && !p.IsForDevices && Frame.Desk.OwnApps.Contains(p.Folder));

    internal void SaveLayout() => SaveLayout(LayoutFile, true);

    private SavedWorkspace Snapshot(bool manual = false)
    {
        // The overview hides the properties and their width, so the view is taken without it.
        SetOverview(false);
        var part = Tree.Items.Filter == null ? null : _treePart;
        return PanelsIn(_work[_workIndex], new(new(NoKind), [], part == Part.Topology, Main: manual ? WindowPlacement.Of(Frame) : null, View: CaptureView(), TreePart: part?.ToString()));
    }

    /// <summary>What is kept of a view, with its panels as they stand now. It was shown before, or is shown now.</summary>
    /// <param name="rest">All else that is kept of it.</param>
    private SavedWorkspace PanelsIn(WorkPage page, SavedWorkspace rest)
    {
        PaneLayout Describe(FrameworkElement element)
        {
            if (element == page.Main.Body) return new(ProjectKind);
            if (element is TabControl group)
                return new("Tabs", Tabs: [.. group.Items.Cast<TabItem>().Select(t => Describe((FrameworkElement)t.Content))], Selected: Math.Max(0, group.SelectedIndex));
            if (element is Grid split && split.Tag is Dock side)
            {
                var rows = side is Dock.Top or Dock.Bottom;
                double length = rows ? split.RowDefinitions[0].ActualHeight : split.ColumnDefinitions[0].ActualWidth;
                double total = length + (rows ? split.RowDefinitions[2].ActualHeight : split.ColumnDefinitions[2].ActualWidth);
                return new(rows ? "Rows" : "Columns", total > 0 ? length / total : 0.5,
                    Describe((FrameworkElement)split.Children[0]), Describe((FrameworkElement)split.Children[2]));
            }
            var panel = page.Panels.Single(p => p.Body == element);
            return new(KindOf(panel), State: CapturePanel(panel));
        }
        var floating = page.AllPanels.Where(p => p.Floating != null).ToList();
        var all = (page.IsCurrent ? DockRoot : page.Stored).Children;
        var whole = rest with
        {
            Root = all.Count == 0 ? new(NoKind) : Describe((FrameworkElement)all[0]), Floating = [.. floating.Select(KindOf)],
            Bounds = [.. floating.Select(p => WindowPlacement.Of(p.Floating!))], FloatingState = [.. floating.Select(CapturePanel)],
        };
        // An app that a layout does not start is not in it either.
        return whole.Without(kind => IsOfApp(kind) && OwnApp(kind) == null);
    }

    /// <summary>
    /// What goes with a view into another window. An app that runs cannot go there, and goes on here. One that was only about to start
    /// does so there.
    /// </summary>
    internal SavedWorkspace StateToGive(WorkPage page) => StateOf(page).Without(kind => IsOfApp(kind) && (OwnApp(kind) is not { } app || _open.GetValueOrDefault(app) is not { IsWaiting: true }));

    /// <summary>All views of the project in this window.</summary>
    private ProjectLayouts Layouts() => new([.. _work.Select(StateOf)], _workIndex);

    private void SaveLayout(string path, bool manual)
    {
        try
        {
            string json = manual ? JsonSerializer.Serialize(Snapshot(true)) :
                JsonSerializer.Serialize(Layouts());
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
            if (manual) Word.Text = "Workspace saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Word.Text = ex.Message; }
    }

    internal void LoadLayout() => LoadLayout(LayoutFile, true);

    private static void ValidateLayout(SavedWorkspace? layout)
    {
        static bool IsPanel(string? kind) => kind != null && (kind == ProjectKind || Kinds.Contains(kind) || kind.StartsWith(AppPrefix, StringComparison.Ordinal));
        static string[] KindsIn(PaneLayout? n) => n?.Kind switch
        {
            "Columns" or "Rows" => [.. KindsIn(n.First), .. KindsIn(n.Second)],
            "Tabs" when n.Tabs is { Length: >= 2 } tabs && tabs.All(t => t != null && IsPanel(t.Kind)) => [.. tabs.Select(t => t.Kind)],
            { } kind when IsPanel(kind) => [kind],
            _ => throw new InvalidDataException("Invalid panel type.")
        };
        if (layout?.Floating == null || !layout.Floating.All(IsPanel)) throw new InvalidDataException("Invalid workspace.");
        // The panel of the project may be closed, but there are never two of it, and also not of an app.
        var single = (layout.Root?.Kind == NoKind ? [] : KindsIn(layout.Root)).Concat(layout.Floating).Where(k => k == ProjectKind || IsOfApp(k)).ToList();
        if (single.Distinct().Count() < single.Count) throw new InvalidDataException("Invalid workspace.");
    }

    internal void LoadLayout(string path, bool manual)
    {
        if (!File.Exists(path)) { if (manual) Word.Text = "Save a workspace first."; return; }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid workspace.");
            if (!manual && doc.RootElement.TryGetProperty("Views", out _))
            {
                var saved = doc.RootElement.Deserialize<ProjectLayouts>();
                if (saved?.Views is not { Length: > 0 } views) throw new InvalidDataException("Missing project views.");
                foreach (var view in views) ValidateLayout(view);
                ClearWorkTabs();
                _work.Clear();
                foreach (var view in views) _work.Add(new(this) { State = view, Number = _work.Count + 1 });
                _workIndex = Math.Clamp(saved.Active, 0, views.Length - 1);
                Restore(views[_workIndex]);
                Frame.RefreshHeader();
            }
            else
            {
                var layout = doc.RootElement.Deserialize<SavedWorkspace>();
                ValidateLayout(layout);
                Restore(layout!, manual);
            }
            if (manual) Word.Text = "Workspace restored.";
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Word.Text = ex.Message;
        }
    }

    private void Restore(SavedWorkspace layout, bool manual = false)
    {
        var pending = new List<(WorkPanel Panel, PanelState? State)>();
        SetOverview(false);
        var apps = TakeApps(_work[_workIndex]);
        var waiting = new List<AppPage>();
        WorkPanel? Running(AppPackage app) => apps.Find(p => p.App?.Package == app);
        // An app that is open in another view stays there, and one that an agent works in stays with the agent.
        layout = layout.Without(kind => IsOfApp(kind) && (OwnApp(kind) is not { } app || Running(app) == null && (_open.ContainsKey(app) || AgentIn(app) != null)));
        WorkPanel PanelOf(string kind)
        {
            if (OwnApp(kind) is not { } app) return CreatePanel(kind);
            if (Running(app) is not { } panel)
            {
                waiting.Add(MakePage(app));
                return CreatePanel(waiting[^1]);
            }
            // It goes on with what it does, in the place that the layout has for it.
            apps.Remove(panel);
            CloseWindow(panel);
            _panels.Add(panel);
            return panel;
        }
        FrameworkElement Build(PaneLayout n)
        {
            if (n.Kind == ProjectKind) return Primary;
            if (n.Kind == "Tabs")
            {
                var group = PanelGroup();
                foreach (var item in n.Tabs!) AppendPanel(group, Build(item));
                group.SelectedIndex = Math.Clamp(n.Selected, 0, group.Items.Count - 1);
                return group;
            }
            if (n.Kind is not ("Rows" or "Columns"))
            {
                var panel = PanelOf(n.Kind);
                pending.Add((panel, n.State));
                return panel.Body;
            }
            var holder = new Grid();
            var a = Build(n.First!);
            var b = Build(n.Second!);
            holder.Children.Add(a);
            PanelDock.Split(a, b, n.Kind == "Rows" ? Dock.Bottom : Dock.Right, n.Ratio);
            var result = (Grid)holder.Children[0];
            holder.Children.Clear();
            return result;
        }
        ResetPanels();
        _restoring = true;
        try
        {
            DockRoot.Children.Clear();
            if (layout.Root.Kind != NoKind) DockRoot.Children.Add(Build(layout.Root));
            SetTreePart(layout.Section);
            if (manual) layout.Main?.Apply(Frame);
            ApplyView(layout.View);
            for (int i = 0; i < layout.Floating.Length; i++)
            {
                var floating = layout.Floating[i] == ProjectKind ? ProjectPanel : PanelOf(layout.Floating[i]);
                PopOut(floating, layout.Bounds?.ElementAtOrDefault(i));
                pending.Add((floating, layout.FloatingState?.ElementAtOrDefault(i)));
            }
            DockRoot.UpdateLayout();
            foreach (var (panel, state) in pending) ApplyPanel(panel, state);
        }
        finally
        {
            PutBack(apps);
            _restoring = false;
        }
        PanelsChanged();
        if (!ProjectPanel.IsOpen) ActivatePanel(_panels.FirstOrDefault(p => p.IsDocked) ?? _panels.FirstOrDefault());
        PanelActivated();
        RefreshPanels();
        // First the project is there and is seen.
        foreach (var page in waiting)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (_open.GetValueOrDefault(page.Package) != page) return;
                _runtime.Select(Selection);
                Run(page);
            });
    }
}
