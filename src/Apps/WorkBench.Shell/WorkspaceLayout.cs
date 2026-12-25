using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host;

public sealed partial class ProjectView
{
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
        // Apps are not started by a layout, so it is written as if they were not there.
        PaneLayout? Describe(FrameworkElement element)
        {
            if (element == page.Main.Body) return new(ProjectKind);
            if (element is TabControl group)
            {
                var tabs = group.Items.Cast<TabItem>().Select(t => (Pane: Describe((FrameworkElement)t.Content), t.IsSelected)).Where(t => t.Pane != null).ToList();
                return tabs.Count < 2 ? tabs.FirstOrDefault().Pane :
                    new("Tabs", Tabs: [.. tabs.Select(t => t.Pane!)], Selected: Math.Max(0, tabs.FindIndex(t => t.IsSelected)));
            }
            if (element is Grid split && split.Tag is Dock side)
            {
                var rows = side is Dock.Top or Dock.Bottom;
                double length = rows ? split.RowDefinitions[0].ActualHeight : split.ColumnDefinitions[0].ActualWidth;
                double total = length + (rows ? split.RowDefinitions[2].ActualHeight : split.ColumnDefinitions[2].ActualWidth);
                var (first, second) = (Describe((FrameworkElement)split.Children[0]), Describe((FrameworkElement)split.Children[2]));
                if (first == null || second == null) return first ?? second;
                return new(rows ? "Rows" : "Columns", total > 0 ? length / total : 0.5, first, second);
            }
            var panel = page.Panels.Single(p => p.Body == element);
            return panel.IsOfApp ? null : new(panel.Kind, State: CapturePanel(panel));
        }
        var floating = page.AllPanels.Where(p => p.Floating != null && !p.IsOfApp).ToList();
        var all = (page.IsCurrent ? DockRoot : page.Stored).Children;
        var root = all.Count == 0 ? null : Describe((FrameworkElement)all[0]);
        // Without its apps the view would begin with nothing in it.
        if (root == null && floating.Count == 0 && page.Panels.Count > 0) root = new(ProjectKind);
        return rest with
        {
            Root = root ?? new(NoKind), Floating = [.. floating.Select(p => p.Kind)],
            Bounds = [.. floating.Select(p => WindowPlacement.Of(p.Floating!))], FloatingState = [.. floating.Select(CapturePanel)],
        };
    }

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
        int Count(PaneLayout? n) => n?.Kind switch
        {
            ProjectKind => 1,
            "Columns" or "Rows" => Count(n.First) + Count(n.Second),
            "Tabs" when n.Tabs is { Length: >= 2 } tabs &&
                tabs.All(t => t != null && (t.Kind == ProjectKind || Kinds.Contains(t.Kind))) => tabs.Sum(Count),
            { } kind when Kinds.Contains(kind) => 0,
            _ => throw new InvalidDataException("Invalid panel type.")
        };
        // The panel of the project may be closed, but there are never two of it.
        if (layout?.Floating == null || (layout.Root?.Kind == NoKind ? 0 : Count(layout.Root)) + layout.Floating.Count(k => k == ProjectKind) > 1 ||
            layout.Floating.Any(kind => kind != ProjectKind && !Kinds.Contains(kind)))
            throw new InvalidDataException("Invalid workspace.");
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
                var panel = CreatePanel(n.Kind);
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
        SetOverview(false);
        var apps = TakeApps(_work[_workIndex]);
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
                var floating = layout.Floating[i] == ProjectKind ? ProjectPanel : CreatePanel(layout.Floating[i]);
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
    }
}
