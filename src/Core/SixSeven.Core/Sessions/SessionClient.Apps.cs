namespace SixSeven.Core.Sessions;

/// <summary>Apps that agents work in: what an agent wants of them, and what the window does that has them.</summary>
public sealed partial class SessionClient
{
    /// <summary>All apps that agents work in now. In a draft there are none: they are known to its session.</summary>
    public IReadOnlyList<AgentApp> Apps { get; private set; } = [];
    /// <summary>Raised when one is opened or closed, and when it stands otherwise with one.</summary>
    public event Action? AppsChanged;

    /// <summary>
    /// Does here what is wanted of an app, on the thread of the project. The session has looked whether that may be. The agent gets
    /// what comes back, or the words of the exception. Without this no app runs in this window for an agent.
    /// </summary>
    public Func<AppOrder, Task<string?>>? AppHost { get; set; }

    /// <summary>For an agent: wants something of an app. The task is over when it was done, and that can take long.</summary>
    /// <returns>What has come of it.</returns>
    /// <exception cref="NotAllowedException">It was not done, and why. It is told in the task.</exception>
    /// <exception cref="IOException">The session cannot be reached now.</exception>
    public Task<string?> ForApp(AppOrder order) => Want(Say.App, w => w.Write(order.ToText()));

    /// <summary>For the window that has an app: tells how it stands with it. The session has the last word, see <see cref="Apps"/>.</summary>
    /// <param name="words">What is done there, or why it is over.</param>
    public void Note(int app, AgentAppState state, string words = "") { if (_line != null) Tell(Say.AppIs, w => { w.Write(app); w.Write((byte)state); w.Write(words); }); }

    /// <summary>For the same window: asks before each thing that the agent does in the app. When the agent may do less by now, nothing new is begun.</summary>
    /// <param name="words">What is done now.</param>
    /// <exception cref="NotAllowedException">It may not be done any more, and why. It is told in the task.</exception>
    public Task Next(int app, string words) => Want(Say.AppIs, w => { w.Write(app); w.Write((byte)AgentAppState.Working); w.Write(words); });

    /// <summary>The agent is not to go on with an app. When it wants to use that app again, its owner is asked again.</summary>
    /// <param name="words">Why, for the agent.</param>
    public void Close(AgentApp app, string words = "") { if (_line != null) Tell(Say.AppEnd, w => { w.Write(app.Number); w.Write(words); }); }

    /// <summary>What a window is to do with apps. It does not have to do with the project of the window, so it is not held up when somebody is in the middle of a step there.</summary>
    private readonly System.Collections.Concurrent.ConcurrentQueue<(Line Line, Message Message)> _toDo = [];

    private void PutToDo(Line line, Message m)
    {
        _toDo.Enqueue((line, m));
        if (!_left.IsCancellationRequested) _post(Pump);
    }

    private void DoWhatIsToDo() { while (IsOpen && _toDo.TryDequeue(out var next)) _ = DoHere(next.Line, next.Message); }

    private async Task DoHere(Line line, Message m)
    {
        using var r = m.Open();
        var (id, order) = (r.ReadInt32(), AppOrder.Of(r.ReadString()));
        string? why = null, value = null;
        try { value = await (AppHost ?? throw new NotAllowedException("No app can be opened in this window for an agent."))(order); }
        catch (Exception e) when (e is not OutOfMemoryException) { why = e.Message; }
        line.Send(Message.Of(Say.AppDone, w => { w.Write(id); w.WriteOptional(why); w.WriteOptional(value); }));
    }
}
