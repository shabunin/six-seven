using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host;

public sealed partial class ProjectView
{
    private PageTabs PanelGroup()
    {
        var group = new PageTabs { Ground = Palette.PanelBack };
        group.SelectionChanged += (_, e) => { if (!_restoring && !_isQuiet && group.IsVisible && e.OriginalSource == group) Use(); };
        // A click on the tab that is in front already goes to its panel too. What is in a panel can have tabs as well.
        group.PreviewMouseDown += (_, e) => { if (Around<PageTab>(e.OriginalSource) is { } tab && tab == group.SelectedItem) Use(); };
        return group;

        void Use() { if (group.SelectedItem is TabItem { Content: FrameworkElement body }) ActivatePanel(_panels.FirstOrDefault(p => p.Body == body)); }
    }

    private void AppendPanel(TabControl group, FrameworkElement body)
    {
        var panel = body == Primary ? ProjectPanel : _panels.Single(p => p.Body == body);
        group.Items.Add(new PageTab { Header = panel == ProjectPanel ? ProjectKind : panel.Title, Icon = IconOf(panel), Content = body });
    }

    private void JoinPanel(FrameworkElement target, WorkPanel panel)
    {
        var group = PanelDock.Group(target);
        if (group == null)
        {
            group = PanelGroup();
            PanelDock.Replace(target, group);
            AppendPanel(group, target);
        }
        AppendPanel(group, panel.Body);
        group.SelectedIndex = group.Items.Count - 1;
    }

    internal WorkPanel AddPanelTab(string kind, WorkPanel? relative = null)
    {
        var panel = CreatePanel(kind);
        if (relative is not { IsDocked: true }) relative = ProjectPanel.IsDocked ? ProjectPanel : _panels.LastOrDefault(p => p != panel && p.IsDocked);
        if (relative == null) PutIn(panel, Dock.Top);
        else JoinPanel(relative.Body, panel);
        FocusPanel(panel);
        return panel;
    }
}
