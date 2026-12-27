using System.IO;
using System.Windows;
using SixSeven.Core.Sessions;

namespace ScriptStudio;

/// <summary>How an AI agent gets to this project. It does not go through this panel: another program of ours joins the session.</summary>
public partial class StudioView
{
    private void ShowAgent(object sender, RoutedEventArgs e)
    {
        List<string> with = ["mcp"];
        if (_runner.ProjectPath is { } path) with.AddRange(["--folder", Path.GetDirectoryName(path)!]);
        AgentCommand.Text = $"claude mcp add knx -- {string.Join(' ', with.Prepend(AgentProgram.File).Select(AgentProgram.Quoted))}";
        AgentSettings.Text = AgentProgram.Settings(with);
        AgentBus.Text = "This agent has no owner. Its changes are proposals, and it has no access to the bus. For more rights take ownership in the panel Session, or invite the agent from the menu Session.";
        (CopyCommand.Content, CopySettings.Content) = ("Copy", "Copy");
        AgentPopup.IsOpen = true;
    }

    private void CopyAgent(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(sender == CopyCommand ? AgentCommand.Text : AgentSettings.Text);
        ((System.Windows.Controls.Button)sender).Content = "Copied";
    }
}
