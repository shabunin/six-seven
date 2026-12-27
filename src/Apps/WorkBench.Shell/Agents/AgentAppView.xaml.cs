using System.Windows;
using System.Windows.Controls;
using SixSeven.Core.Sessions;
using Portable;

namespace SixSeven.Host;

/// <summary>An app that an agent works in, as the user sees it. The user only looks on, unless the agent asks them to do a part or they take it over.</summary>
internal sealed partial class AgentAppView : UserControl
{
    public AgentAppView(StageView stage)
    {
        InitializeComponent();
        Place.Child = Stage = stage;
    }

    public StageView Stage { get; }
    /// <summary>The user wants to go on by themselves, or wants that nothing goes on.</summary>
    public event Action? TakenOver, Stopped;
    /// <summary>What the agent has asked the user to do is done, or it is not.</summary>
    public event Action<bool>? Answered;

    /// <summary>Tells how it stands.</summary>
    public void Show(AgentApp app)
    {
        var state = app.State;
        Mark.People = [new(app.Person, app.By, "agent")];
        Words.Text = app switch
        {
            { State: AgentAppState.Taken } => $"Taken over from {app.By}.{(app.Draft > 0 ? " Changes apply to the proposal, not to the project." : "")}",
            { State: AgentAppState.Lent } => $"Request of {app.By}: {app.Words}",
            { IsAsked: true } => $"{app.By} waits for permission, see the notice at the bottom of the window.",
            { State: AgentAppState.Opening } => $"{app.By} is opening the app…",
            { State: AgentAppState.Closing } => $"{app.By} has finished.",
            { State: AgentAppState.Working, Words.Length: > 0 } => $"{app.By} {app.Words}",
            _ => $"In use by {app.By}{(app.Draft > 0 ? " (proposal)" : "")}",
        };
        DoneButton.Visibility = NotButton.Visibility = Seen(state == AgentAppState.Lent);
        TakeButton.Visibility = Seen(state is not (AgentAppState.Taken or AgentAppState.Closing));
        StopButton.Visibility = Seen(state is not (AgentAppState.Taken or AgentAppState.Closing or AgentAppState.Lent));
        // The mouse of the agent is not needed when the user has their own there.
        Stage.Stage.ShowsMouse = app.IsWithAgent;
        Stage.IsForUser = !app.IsWithAgent;
    }

    private static Visibility Seen(bool isIt) => isIt ? Visibility.Visible : Visibility.Collapsed;

    private void SayDone(object sender, RoutedEventArgs e) => Answered?.Invoke(true);
    private void SayNot(object sender, RoutedEventArgs e) => Answered?.Invoke(false);
    private void TakeOver(object sender, RoutedEventArgs e) => TakenOver?.Invoke();
    private void Stop(object sender, RoutedEventArgs e) => Stopped?.Invoke();
}
