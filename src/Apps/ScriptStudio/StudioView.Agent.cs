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
        AgentBus.Text = "It belongs to nobody then. Each change is a proposal that waits for your yes, and it does nothing on the bus. To give it more, take it over in the panel Session, or invite it from the menu Session in the first place.";
        (CopyCommand.Content, CopySettings.Content) = ("Copy", "Copy");
        AgentPopup.IsOpen = true;
    }

    private void CopyAgent(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(sender == CopyCommand ? AgentCommand.Text : AgentSettings.Text);
        ((System.Windows.Controls.Button)sender).Content = "Copied";
    }
}
