using System.Windows;
using System.Windows.Controls;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>Asks how much an AI agent may do that is invited into the session.</summary>
internal sealed partial class InviteWindow
{
    private readonly (RadioButton Button, AgentLevel Level)[] _usual;
    private bool _isFitting;

    /// <param name="notes">What else there is to know now.</param>
    internal InviteWindow(Window owner, string notes)
    {
        InitializeComponent();
        Owner = owner;
        About.Text = notes;
        _usual = [(Minimal, AgentLevel.Minimal), (ProjectOnly, AgentLevel.ProjectOnly), (ProjectAndBus, AgentLevel.ProjectAndBus), (Full, AgentLevel.Full)];
        foreach (var (about, level) in new[] { (AboutMinimal, AgentLevel.Minimal), (AboutProject, AgentLevel.ProjectOnly), (AboutBoth, AgentLevel.ProjectAndBus), (AboutFull, AgentLevel.Full) }) about.Text = level.Text;
        // Both have the order of the rights.
        InProject.ItemsSource = new[] { "Read-only", "Proposals only, to be accepted by the owner", "Edit and save" };
        OnBus.ItemsSource = new[] { "No access", "Read, write with confirmation", "Read and write without confirmation" };
        Choose(AgentLevel.Minimal);
    }

    /// <summary>What the agent may do.</summary>
    internal AgentLevel Level { get; private set; }
    /// <summary>The settings for another program are wanted, and not the line.</summary>
    internal bool WantsSettings { get; private set; }

    internal void Choose(AgentLevel level)
    {
        (Level, _isFitting) = (level, true);
        foreach (var (button, of) in _usual) button.IsChecked = of == level;
        (InProject.SelectedIndex, OnBus.SelectedIndex) = ((int)level.Project, (int)level.Bus);
        _isFitting = false;
    }

    private void Picked(object sender, RoutedEventArgs e) { if (!_isFitting) Choose(_usual.First(u => u.Button == sender).Level); }
    private void SetApart(object sender, SelectionChangedEventArgs e) { if (!_isFitting) Choose(new((Right)InProject.SelectedIndex, (BusRight)OnBus.SelectedIndex)); }

    private void TakeLine(object sender, RoutedEventArgs e) => DialogResult = true;
    private void TakeSettings(object sender, RoutedEventArgs e) => (WantsSettings, DialogResult) = (true, true);
}
