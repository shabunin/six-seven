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
            { State: AgentAppState.Taken } => $"You have taken this over from {app.By}.{(app.Draft > 0 ? " It works in the proposal, and not in the project itself." : "")}",
            { State: AgentAppState.Lent } => $"{app.By} asks you: {app.Words}",
            { IsAsked: true } => $"{app.By} waits for your answer to the question at the bottom of the window.",
            { State: AgentAppState.Opening } => $"{app.By} opens the app.",
            { State: AgentAppState.Closing } => $"{app.By} is done here.",
            { State: AgentAppState.Working, Words.Length: > 0 } => $"{app.By} {app.Words}",
            _ => $"{app.By} works here{(app.Draft > 0 ? ", in a proposal" : "")}.",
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
