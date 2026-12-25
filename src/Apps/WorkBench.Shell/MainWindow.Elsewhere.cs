using System.IO;
using System.Windows;
using System.Windows.Input;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// Sessions on other computers. They are reached over ssh, and one works in them as in those here. What is different: it may take
// a while until one is there, the file of the project is on that computer, and the bus is reached from there.
public sealed partial class ProjectView
{
    private const string SavingTopic = "saving";

    /// <summary>The computer that the session of the project is on. Null when it is this one, or when there is no session.</summary>
    private string? Computer => _session?.Computer;

    // ------------------------------------------------------------ waiting

    /// <summary>After this time a window says what is waited for.</summary>
    internal static TimeSpan SilentWait { get; set; } = TimeSpan.FromSeconds(0.4);

    /// <summary>Does something in the background that may take a while, and waits for it. When it takes longer than a moment, a window says so, and the user can give it up there.</summary>
    /// <param name="what">What is done, in a few words.</param>
    /// <exception cref="OperationCanceledException">The user did not want to wait any longer.</exception>
    private T Patiently<T>(string what, Func<CancellationToken, T> work)
    {
        var stop = new CancellationTokenSource();
        var done = Task.Run(() => work(stop.Token));
        Mouse.OverrideCursor = Cursors.Wait;
        try { Task.WaitAny([done], SilentWait); }
        finally { Mouse.OverrideCursor = null; }
        if (!done.IsCompleted)
        {
            // It may be a question of another window that has to be answered first.
            var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Frame;
            new WaitWindow(owner, what, done).ShowDialog();
        }
        if (done.IsCompleted) return done.GetAwaiter().GetResult();
        // What it still brings is not wanted any more.
        stop.Cancel();
        done.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) (t.Result as IDisposable)?.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        throw new OperationCanceledException();
    }

    internal bool HasSession(string name) => SessionStore.ComputerOf(name) == null ? Sessions.Find(name) != null : Patiently(ComingTo(name), _ => Sessions.Find(name)) != null;

    private static string ComingTo(string session) => SessionStore.ComputerOf(session) is { } computer ? $"Connecting to {computer}…" : $"Opening the session {session}…";

    // ------------------------------------------------------------ the file there

    /// <summary>Saves the project on the computer of its session. One can go on meanwhile.</summary>
    /// <param name="path">Another file there. Null for the one that it has.</param>
    /// <param name="isReplacing">The user knows that there is another file.</param>
    private async void SaveThere(string? path = null, bool isReplacing = false)
    {
        if (_session is not { Computer: { } computer } s || _model is not { } model) return;
        // What is still being written belongs to the project too.
        foreach (var v in _together.Views) v.EndEdit();
        if (path == null && s.FilePath == null) { new FormWindow(Frame, SaveThereForm(computer)).ShowDialog(); return; }
        if (!MayLoseSignature(model.File, s.FilePath == null)) return;
        Notices.Close(SavingTopic);
        Word.Text = $"Saving on {computer}…";
        try
        {
            var there = await s.SavingThere(path, isReplacing);
            Word.Text = $"Saved on {computer}: {there.Path}";
            Log.Write("Session", "INFO", Word.Text);
        }
        catch (FileIsThereException e)
        {
            Word.Text = "";
            Notices.Tell(new($"{e.Message} The project is not saved yet.", new NoticeAction("Replace It", () => SaveThere(path, true)), new NoticeAction("Another Name…", () => new FormWindow(Frame, SaveThereForm(computer)).ShowDialog()))
                { Kind = NoticeKind.Warning, Topic = SavingTopic });
        }
        catch (Exception e) when (e is IOException or ValueException)
        {
            Word.Text = "";
            Log.Write("Session", "ERROR", $"The project was not saved on {computer}: {e.Message}");
            // It may be over by now, and then there is only the project here.
            NoticeAction copy = new("Save a Copy Here…", () => Save(null)) { Stays = true };
            Notices.Tell(new($"The project was not saved on {computer}. {e.Message}", _session == s ? [new NoticeAction("Save Again", () => SaveThere(path, isReplacing)), copy] : [copy]) { Kind = NoticeKind.Error, Topic = SavingTopic });
        }
        foreach (var v in _together.Views) v.Refreshed();
    }

    internal Form SaveThereForm(string computer)
    {
        var name = Form.Text("File", $"{_model!.File.Name}.knxproj");
        return new($"Save on {computer}", "Save",
        [
            Form.Note($"The project is in a session on {computer}, and its file is there too. Without a folder it goes into your home folder there. With Save As you get a copy on this computer."), name,
        ], () =>
        {
            if (name.Value.Trim() is not { Length: > 0 } path) throw new ValueException("The file needs a name.");
            // What comes next may have something to say in the window itself.
            Dispatcher.BeginInvoke(() => SaveThere(path));
            return [];
        });
    }

    // ------------------------------------------------------------ the bus there

    /// <summary>Looks for interfaces from where the bus is reached.</summary>
    private Func<CancellationToken, Task<IReadOnlyList<BusChoice>>> InterfaceSearch => _session is { Computer: not null } s ? s.Bus.Search
        : SearchInterfaces ?? (c => BusChoice.Search(told: t => Log.Write("Bus", "INFO", t), cancel: c));

    /// <summary>The interfaces that were used before are remembered for each computer. An address of one network means nothing in another one.</summary>
    internal string WaysFile => Path.Combine(_settings.Folder, Computer is { } c ? $"bus of {string.Concat(c.Select(l => char.IsLetterOrDigit(l) || l is '.' or '-' ? l : '_'))}.json" : "bus.json");

    // ------------------------------------------------------------ which computers there are

    /// <summary>The computers that somebody has gone to from here, the last one first, and those that the user has told ssh about.</summary>
    private static IReadOnlyList<string> Computers => [.. Preferences.Current.Computers.Concat(SessionStore.ComputersOfSsh()).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static void RememberComputer(string? computer)
    {
        if (computer == null || Preferences.Current.Computers.FirstOrDefault() == computer) return;
        Preferences.Current.Computers = [computer, .. Preferences.Current.Computers.Where(c => !string.Equals(c, computer, StringComparison.OrdinalIgnoreCase)).Take(9)];
        try { Preferences.Current.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Settings", "WARN", e.Message); }
    }

    /// <summary>Asks for a computer, and then for a session on it.</summary>
    private QuickStep ComputerStep() => new("Computer", () =>
    [
        new("Computers", Computers.Select(c => LineTo(c, c))) { Does = "look there", Most = 12 },
        new("", text => text.Trim() is { Length: > 0 } t && !Computers.Contains(t, StringComparer.OrdinalIgnoreCase) ? [SessionStore.IsComputer(t) ? LineTo($"The sessions on {t}", t) : new(t) { Off = "This cannot be the name of a computer" }] : [])
            { Does = "look there", Weight = 0.5 },
        new("", Computers.Count == 0 ? [new QuickLine("Type the name of the computer. ssh has to be able to sign in there with a key.") { IsText = true }] : []) { When = QuickWhen.Empty },
    ]) { Hint = "Its name, or user@name, as for ssh" };

    private QuickLine LineTo(string name, string computer) => new(name) { Icon = Icons.Link, Next = () => ThereStep(computer) };

    private QuickGroup SessionLines(IReadOnlyList<SessionInfo> all) => new("Sessions", all.Select(s => LineOf(s.Name, SessionStore.ComputerOf(s.Name) is { } c ? s.Name[..^(c.Length + 1)] : s.Name,
        Join(s.Project, string.Join(", ", s.People.Select(p => p.Name)), StateOf(s))))) { Does = "attach" };

    private QuickLine LineOf(string session, string name, string? details = null) => new(name, () => Try(() => { SetOverview(false); Attach(session); })) { Icon = Icons.Project, Details = details };

    /// <summary>For who knows already what the session is called: "house@computer".</summary>
    private IEnumerable<QuickLine> TypedSession(string text) =>
        SessionStore.ComputerOf(text) is { } computer && SessionStore.IsComputer(computer) && SessionStore.IsName(text[..^(computer.Length + 1)]) ? [LineOf(text, $"The session {text}", "over ssh")] : [];

    /// <summary>Asks for a session on another computer. They come when that has answered.</summary>
    private QuickStep ThereStep(string computer)
    {
        IReadOnlyList<SessionInfo>? all = null;
        string? why = null;
        var stop = new CancellationTokenSource();
        _ = Ask();
        return new(computer, () => [all is { Count: > 0 } ? SessionLines(all) : new("", _ => Told())]) { Hint = "Which session", Left = stop.Cancel };

        IEnumerable<QuickLine> Told()
        {
            yield return new(all != null ? $"There are no sessions on {computer}. Begin one there, or from here as house@{computer}." : why ?? $"Connecting to {computer}…") { IsText = true };
            if (why != null) yield return new("Try again") { Icon = Icons.Refresh, Next = () => ThereStep(computer) };
        }

        async Task Ask()
        {
            try
            {
                all = await Task.Run(() => Sessions.On(computer, null, stop.Token).Sessions);
                RememberComputer(computer);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
            ShowWords();
        }
    }
}
