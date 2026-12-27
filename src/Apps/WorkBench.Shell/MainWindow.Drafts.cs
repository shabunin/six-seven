using System.Windows;
using System.Windows.Input;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// Drafts: copies of the project of a session, in which somebody works on something while the project stays as it is. An agent does
// so, or a person who wants to try something. In the end somebody looks at what is different, and takes over what is wanted.
public sealed partial class ProjectView
{
    private const string DraftTopic = "draft ";

    /// <summary>What is worked on here, when it is a draft and not the project itself.</summary>
    internal Draft? OwnDraft => _session?.Draft;

    /// <summary>What the project is called in the window.</summary>
    private string ShownName(string number = "") => OwnDraft is { } d ? $"Draft: {d.About}{number}" : $"{_model!.File.Name}{number}{(_model.File.IsChanged ? " *" : "")}";

    /// <summary>Why the project cannot be saved in its place; null when it can.</summary>
    private string? NoFile => OwnDraft == null ? null : "A draft has no file. It is kept until it is merged or discarded";

    /// <summary>Why no draft can be begun here; null when one can.</summary>
    private string? NoDraft => NoProject ?? (_session is not { } s ? "Requires a session" : s.Draft != null ? "Already a draft" : s.Right == Right.Look ? "Read-only access to this session" : null);

    private ProjectView? TabOf(string session) => Frame.Desk.Tabs.FirstOrDefault(t => t.Session?.Name == session);

    // ------------------------------------------------------------ beginning and opening

    private void AskForDraft()
    {
        Draft? made = null;
        new FormWindow(Frame, DraftForm(d => made = d)).ShowDialog();
        if (made != null) OpenDraft(made);
    }

    internal Form DraftForm(Action<Draft> isMade)
    {
        var about = Form.Text("Title", "", "Example: Blinds on the first floor");
        return new("New Draft", "Create",
        [
            Form.Note("A draft is a copy of the current project, visible to all members of the session. Its changes can be merged into the project in whole or in part."),
            about,
        ], () =>
        {
            if (!EndEdit()) return [];
            isMade(Patiently("Creating draft…", _session!.BeginningDraft(about.Value)));
            return [];
        });
    }

    /// <summary>Shows a draft in a tab of its own.</summary>
    internal void OpenDraft(Draft d)
    {
        if (TabOf(d.Name) is { } there) { there.Come(); return; }
        if (Over(d) is { } over) throw new Core.ValueException(over);
        Frame.OpenSessionTab(d.Name, _model?.File.Password);
    }

    /// <summary>Goes from a draft to the project that it was made of. That is opened when no tab has it.</summary>
    private ProjectView? OpenProjectOf(Draft d)
    {
        if (TabOf(d.Session) is { } there) { there.Come(); return there; }
        return Frame.OpenSessionTab(d.Session, _model?.File.Password) ? TabOf(d.Session) : null;
    }

    /// <summary>What has become of a draft that is over. Null when it goes on, as far as one knows here.</summary>
    private string? Over(Draft d) => _session?.FormerDrafts.FirstOrDefault(f => f.Number == d.Number) is { } f ? $"Draft “{f.About}” is closed. {f.Words}" : null;

    // ------------------------------------------------------------ taking over

    /// <summary>Shows what is different in a draft, and takes over what the user wants of it. That is one step.</summary>
    internal void TakeOver(Draft draft) => TakeOver(draft, false);
    /// <summary>Takes over all of a proposal. When the project was changed at the same places since, the user looks at that first.</summary>
    internal void AcceptAll(Draft draft) => TakeOver(draft, true);

    private void TakeOver(Draft draft, bool wantsAll) => Try(() =>
    {
        try { TakeOverNow(draft, wantsAll); }
        catch (OperationCanceledException) { }
    });

    private void TakeOverNow(Draft draft, bool wantsAll)
    {
        // The project is in another tab.
        if (OwnDraft != null) { OpenProjectOf(draft)?.TakeOver(draft); return; }
        if (_session is not { } s || _model is not { } m || !EndEdit()) return;
        // What was just written in the draft belongs to it too.
        foreach (var t in Frame.Desk.Tabs.Where(t => t.Session?.Name == draft.Name).ToList()) { t.EndEdit(); t.Session!.Arrive(Patience); }
        ProjectMerge? last = null;
        var ends = true;
        while (true)
        {
            if (Over(draft) is { } over) throw new Core.ValueException(over);
            using var copy = Unlock($"Draft “{draft.About}”", password =>
            {
                var then = ProjectMerge.StepsTaken(m.File, draft);
                return Patiently($"Comparing draft “{draft.About}”…", stop => SessionClient.Look(Sessions, draft, Person, Ui, password ?? m.File.Password, then, s.Pass, stop));
            });
            if (copy == null) return;
            copy.Before.Language = copy.Now.Language = m.Language;
            foreach (var then in copy.Then) then.Language = m.Language;
            var version = m.Version;
            var merge = new ProjectMerge(m, copy);
            // Without a conflict there is nothing to choose for who wants all of it.
            if (last == null && wantsAll && merge.Items.All(i => !i.IsConflict)) { }
            else if (last == null || !merge.Follow(last))
            {
                var window = new MergeWindow(Frame, merge, last != null ? MergeWindow.Again : wantsAll ? MergeWindow.Crossed : copy.Draft.State == DraftState.Open && draft.Person != s.Number ? $"Not yet marked as ready by {draft.By}." : null,
                    s.CanAllow ? s.WhyNotDecide(draft) : s.Forbidden ?? "Merging requires full access to the project.");
                window.Ends.IsChecked = ends;
                Dress(window);
                var isDone = window.ShowDialog() == true;
                if (_session != s) return;
                if (window.IsRejected) ThrowAway(draft);
                if (!isDone) return;
                ends = window.Ends.IsChecked == true;
            }
            last = merge;
            if (Over(draft) is { } gone) throw new Core.ValueException(gone);
            // Nothing is done in it from now on. When something was done while the user was looking, here or there, both are compared once more.
            using var hold = s.Hold(draft);
            if (hold.Steps != copy.Steps || m.Version != version) continue;
            // Somebody has done the same meanwhile, or another proposal had it too.
            var isThere = merge.Items.Count == 0;
            if (isThere) ends = true;
            var words = isThere ? [] : merge.Do(ends);
            // The tab of the draft has nothing to show any more.
            if (ends) TabOf(draft.Name)?.LeaveSession();
            s.HasTaken(copy.Draft, isThere ? "no differences to the project." : merge.Told, ends);
            Notices.Close($"{DraftTopic}{draft.Number}");
            var n = merge.Items.Count(i => i.Take != MergeTake.Nothing);
            foreach (var w in words) Log.Write("Draft", "INFO", w);
            Refresh();
            Word.Text = isThere ? $"“{draft.About}”: no differences to the project" : $"{n} {(n == 1 ? "change" : "changes")} merged from “{draft.About}”";
            if (words.Count > 0) Tell($"Merged from “{draft.About}”: {string.Join(" ", words.Take(3))}{(words.Count > 3 ? $" {words.Count - 3} more in the messages." : "")}", NoticeKind.News);
            return;
        }
    }

    /// <summary>Ends a draft without taking anything of it.</summary>
    internal void ThrowAway(Draft d) => Try(() =>
    {
        if (_session is not { } s) return;
        if (d.IsOfAgent)
        {
            // It is said in the project itself what becomes of it.
            if (s.Draft != null) OpenProjectOf(d)?.ThrowAway(d); else new FormWindow(Frame, RejectForm(d)).ShowDialog();
            return;
        }
        var text = $"Discard the draft “{d.About}”{(IsMine(d) ? "" : $" of {d.By}")}? Its changes will be deleted. The project is not changed.";
        if (MessageBox.Show(Frame, text, "Discard Draft", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK || _session != s) return;
        if (s.Draft != null)
        {
            s.End();
            LeaveSession();
            return;
        }
        TabOf(d.Name)?.LeaveSession();
        s.ThrowAway(d);
        Word.Text = $"Draft “{d.About}” discarded";
    });

    /// <summary>An agent hears why its proposal is not wanted, so that it can do better.</summary>
    internal Form RejectForm(Draft d)
    {
        var why = Form.Text("Reason", "", $"Sent to {d.By}", true);
        return new("Reject Proposal", "Reject", [Form.Note($"The changes of the proposal “{d.About}” of {d.By} will be deleted. The project is not changed."), why], () =>
        {
            TabOf(d.Name)?.LeaveSession();
            _session?.ThrowAway(d, why.Value.Trim());
            Word.Text = $"Proposal “{d.About}” rejected";
            return [];
        });
    }

    private bool IsMine(Draft d) => !d.IsOfAgent && d.By == Person;

    /// <summary>Tells the others that they can look at the draft, or that it is worked on again.</summary>
    private void SayReady()
    {
        if (OwnDraft is not { } d) return;
        if (d.State == DraftState.Ready) { Try(() => _session!.SetReady(false, "")); return; }
        var words = Form.Text("Summary", "", "Shown to the other members", true);
        new FormWindow(Frame, new("Mark Draft as Ready", "Mark as Ready", [Form.Note("The other members are notified that the draft can be reviewed. It can still be changed."), words], () =>
        {
            if (EndEdit()) _session?.SetReady(true, words.Value);
            return [];
        })).ShowDialog();
    }

    // ------------------------------------------------------------ what is told of them

    /// <summary>The bar at the top of a draft. Nobody should take it for the project itself.</summary>
    private void ShowDraft()
    {
        DraftBar.Visibility = OwnDraft == null ? Visibility.Collapsed : Visibility.Visible;
        if (OwnDraft is not { } d) return;
        DraftWords.Text = $"{(IsMine(d) ? "Your draft" : $"{(d.IsOfAgent ? "Proposal" : "Draft")} of {d.By}")} “{d.About}” in session {d.Session}{(d.State != DraftState.Ready ? "" : d.IsOfAgent ? $", pending since {d.Since:t}" : $", ready since {d.Since:t}")}. The project is not changed until {(d.IsOfAgent ? "the proposal is accepted" : "the draft is merged")}.";
        (TakeDraftButton.Content, ThrowDraftButton.Content) = d.IsOfAgent ? ("Accept…", "Reject…") : ("Merge…", "Discard…");
        // An agent says itself when it is ready.
        ReadyButton.Visibility = d.IsOfAgent ? Visibility.Collapsed : Visibility.Visible;
        ReadyButton.Content = d.State == DraftState.Ready ? "Resume" : "Mark as Ready…";
        ReadyButton.ToolTip = d.State == DraftState.Ready ? "Notify the other members that the draft is being edited again" : "Notify the other members that the draft can be reviewed";
    }

    /// <summary>A draft was begun, is ready or is over. In a draft that is the one itself.</summary>
    private void HaveDrafts(IReadOnlyList<Draft> changed)
    {
        ShowPeople();
        ShowDraft();
        Frame.RefreshHeader();
        if (!IsFirst || _session is not { } s) return;
        if (s.Draft is { } own)
        {
            var isNew = own.Words.Length > 0 && changed.Count > 0;
            if (isNew) Notices.Tell(new(own.State == DraftState.Ready ? $"Draft marked as ready. {own.Words}" : own.Words) { Kind = own.State == DraftState.Ready ? NoticeKind.Good : NoticeKind.News, Topic = DraftTopic });
            else Notices.Close(DraftTopic);
            return;
        }
        foreach (var d in changed)
        {
            var (topic, isMine) = ($"{DraftTopic}{d.Number}", d.Person == s.Number);
            // Who has done something hears it where they have done it.
            var isOwnDoing = s.Me is { } me && d.Words.StartsWith($"{me.Name} has ", StringComparison.Ordinal);
            if (d.IsProposal) { TellProposal(s, d, true); continue; }
            _together.Asked.Remove(topic);
            if (d.State == DraftState.Ready && !isMine)
            {
                var text = $"Draft of {d.By} ready: {d.About}.{(d.Words.Length > 0 ? $" {d.Words}" : "")}";
                Log.Write("Draft", "INFO", text);
                Notices.Tell(new(text, new("Review Changes…", () => TakeOver(d)) { Stays = true, Details = "Compare the draft with the project and merge the selected changes" }, new("Open", () => Try(() => OpenDraft(d))) { Stays = true, Details = "Open the draft in a separate tab" })
                    { Kind = NoticeKind.Good, Topic = topic });
                continue;
            }
            Notices.Close(topic);
            if (isOwnDoing) continue;
            if (isMine && d.Words.Length > 0 && d.State != DraftState.Ready) Tell($"Your draft “{d.About}”: {d.Words}", NoticeKind.News);
            else if (!isMine) Word.Text = d.IsOver ? $"{(d.IsOfAgent ? "Proposal" : "Draft")} “{d.About}”: {d.Words}"
                : d.Since == d.Started ? $"{(d.IsOfAgent ? "Proposal" : "Draft")} created by {d.By}: {d.About}" : $"{(d.IsOfAgent ? "Proposal" : "Draft")} resumed by {d.By}: {d.About}";
        }
    }

    /// <summary>Tells of a proposal that waits. Who is asked can decide right there, and the others hear who does.</summary>
    /// <param name="isNew">Otherwise it is only told when somebody else is asked now. Who has closed the notice finds the proposal in the panel Session.</param>
    private void TellProposal(SessionClient s, Draft d, bool isNew)
    {
        var (topic, why) = ($"{DraftTopic}{d.Number}", s.WhyNotDecide(d));
        if (!isNew && _together.Asked.TryGetValue(topic, out var was) && was == (why == null)) return;
        _together.Asked[topic] = why == null;
        var text = $"Proposal of {d.By}: {d.About.TrimEnd('.')}.{(d.Words.Length > 0 ? $" {d.Words}" : "")}";
        if (isNew) Log.Write("Draft", "INFO", text);
        var look = new NoticeAction("Review Changes…", () => TakeOver(d)) { Stays = true, Details = why == null ? "Compare the proposal with the project and accept the selected changes" : "Compare the proposal with the project" };
        if (why != null) { Notices.Tell(new($"{text} {why}", look) { Topic = topic }); return; }
        Notices.Tell(new(text, look, new("Accept All", () => AcceptAll(d)) { Stays = true, Details = "Accept all changes. Conflicts with later changes of the project are shown first." },
            new("Reject…", () => ThrowAway(d)) { Stays = true, Details = "The project is not changed. The reason is sent to the agent." }) { Kind = NoticeKind.Good, Topic = topic });
    }

    private void CloseDraftNotices()
    {
        foreach (var n in Notices.Where(n => n.Topic?.StartsWith(DraftTopic, StringComparison.Ordinal) == true).ToList()) Notices.Remove(n);
        foreach (var t in _together.Asked.Keys.Where(t => t.StartsWith(DraftTopic, StringComparison.Ordinal)).ToList()) _together.Asked.Remove(t);
    }

    private void TakeDraftClick(object sender, RoutedEventArgs e) { if (OwnDraft is { } d) TakeOver(d); }
    private void ReadyClick(object sender, RoutedEventArgs e) => SayReady();
    private void ThrowDraftClick(object sender, RoutedEventArgs e) { if (OwnDraft is { } d) ThrowAway(d); }
}
