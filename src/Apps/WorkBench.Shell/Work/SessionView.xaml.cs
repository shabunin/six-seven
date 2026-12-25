using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>Somebody in the session, or who has worked in it and has left. Without a name it stands for all.</summary>
internal sealed class FolkLine(string? name) : Observable
{
    private string _about = "", _where = "";
    private IReadOnlyList<Person> _marks = [];

    /// <summary>The name in the steps, or null for everybody.</summary>
    internal string? Who { get; } = name;
    /// <summary>Null when they have left.</summary>
    internal Person? Person { get; private set; }
    public string Name => Who ?? "Everyone";
    public string About { get => _about; private set => Set(ref _about, value); }
    public string Where { get => _where; private set { Set(ref _where, value); Raise(nameof(IsSomewhere)); } }
    public bool IsSomewhere => _where.Length > 0;
    /// <summary>There is something to go to.</summary>
    public bool CanGo { get; private set { if (field != value) { field = value; Raise(nameof(CanGo)); } } }
    public IReadOnlyList<Person> Marks { get => _marks; private set { if (!_marks.SequenceEqual(value)) Set(ref _marks, value); } }

    /// <param name="number">The number in the session. It gives the colour.</param>
    internal void Fit(Person? person, int number, bool isMe)
    {
        Person = person;
        // The mark does not change with the place.
        if (Who != null) Marks = [new(number, Who, "") { Away = person == null ? DateTime.MinValue : person.Away }];
        About = string.Join(", ", new[]
        {
            isMe ? "you" : "",
            person?.Ui switch { null => Who == null ? "" : "has left", "agent" => "AI agent", "script" => "script", "terminal" => "terminal", _ => "" },
            person is { IsAgent: true } ? "" : person?.Right switch { Right.Look => "only looks", Right.Draft => "makes drafts", _ => "" },
            person?.Away is { } away ? $"away since {away:t}" : "",
        }.Where(t => t.Length > 0));
        // The name of an agent is long already, so its level stands below it, before the place.
        Where = isMe ? "" : string.Join(", ", new[] { person is { IsAgent: true } ? person.May.Name : "", person?.Where ?? "" }.Where(t => t.Length > 0));
        CanGo = !isMe && person is { At.Length: > 0 };
    }
}

/// <summary>One of the drafts of the project.</summary>
internal sealed class DraftLine : Observable
{
    internal DraftLine(Draft draft, bool isMine) => (Draft, _isMine) = (draft, isMine);

    private bool _isMine;
    internal Draft Draft { get; private set; }
    public string Name => Draft.About;
    public string About => $"{(_isMine ? "yours" : $"of {Draft.By}")}, {(Draft.State != DraftState.Ready ? "at work" : Draft.IsOfAgent ? $"waits since {Time(Draft.Since)}" : $"ready since {Time(Draft.Since)}")}";
    public string Whole => $"{Draft.About}\nBegun by {Draft.By}, {Draft.Started.ToString("g", CultureInfo.CurrentCulture)}{(Draft.Words.Length > 0 ? $"\n{Draft.Words}" : "")}";
    public IReadOnlyList<Person> Marks => [new(Draft.Person, Draft.By, "")];

    private static string Time(DateTime at) => at.ToString(at.Date == DateTime.Today ? "t" : "g", CultureInfo.CurrentCulture);

    internal void Fit(Draft draft, bool isMine)
    {
        if (Draft == draft && _isMine == isMine) return;
        (Draft, _isMine) = (draft, isMine);
        Raise("");
    }
}

/// <summary>One of the steps in the list of a session.</summary>
internal sealed class StepLine : Observable
{
    private string? _by;
    private IReadOnlyList<StepThing>? _report;
    private int _more;

    internal StepLine(SessionStep step) => (Step, _by, Marks) = (step, step.TakenBackBy, [new(step.Person, step.By, "")]);

    public SessionStep Step { get; }
    public string Time => Step.Time.ToString(Step.Time.Date == DateTime.Today ? "T" : "g", CultureInfo.CurrentCulture);
    public string By => Step.By;
    public IReadOnlyList<Person> Marks { get; }
    public string What => $"{Step.Description}{(Step.IsWaiting ? " – on its way" : _by != null ? $" – taken back by {_by}" : "")}";
    public bool IsPale => _by != null || Step.IsWaiting;
    /// <summary>It is worked out when the line comes into sight.</summary>
    private IReadOnlyList<StepThing> Report => _report ??= Step.Report(out _more);
    public string Changes => Report.Count == 0 ? "" : $"{Report[0].Text}{(Report.Count + _more > 1 ? $" and {Report.Count + _more - 1} more" : "")}";

    /// <summary>All that the step has done, one below the other.</summary>
    internal string Whole
    {
        get
        {
            var all = new StringBuilder($"{Step.Description}\n{Step.By}, {Step.Time.ToString("G", CultureInfo.CurrentCulture)}{(Step.IsWaiting ? ", on its way" : _by != null ? $", taken back by {_by}" : "")}");
            foreach (var t in Report)
            {
                all.Append('\n').Append(t.Change switch { StepChange.New => $"New: {t.Name}", StepChange.Gone => $"Gone: {t.Name}", _ => t.Name });
                foreach (var l in t.Lines) all.Append("\n    ").Append(l);
            }
            if (_more > 0) all.Append(CultureInfo.CurrentCulture, $"\nand {_more} more");
            return all.ToString();
        }
    }

    internal bool Has(string word) => new[] { Time, By, What, Changes }.Any(t => t.Contains(word, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Somebody may have taken it back, or brought it back.</summary>
    internal bool Renew()
    {
        var by = Step.TakenBackBy;
        if (by == _by) return false;
        _by = by;
        Raise("");
        return true;
    }
}

/// <summary>Who is in the session and where, and what was done in it. The newest step comes first.</summary>
public sealed partial class SessionView : UserControl
{
    private SessionClient? _session;
    private readonly ObservableCollection<FolkLine> _folk = [new(null)];
    private readonly ObservableCollection<DraftLine> _drafts = [];
    private ObservableCollection<StepLine> _lines = [];
    /// <summary>How many steps of the session were looked at, and how many lines at the top have not arrived there yet.</summary>
    private int _known, _waiting;
    private bool _isLooking, _isFitting;
    private string[] _words = [];

    public SessionView()
    {
        InitializeComponent();
        Folk.ItemsSource = _folk;
        Drafts.ItemsSource = _drafts;
        Folk.SelectedIndex = 0;
        IsVisibleChanged += (_, _) => { if (IsVisible) Look(); };
        Put([]);
    }

    internal Action? Begin { get; init; }
    internal Action? Attach { get; init; }
    internal Action? Detach { get; init; }
    internal Action? End { get; init; }
    internal Action<Person>? GoToPerson { get; init; }
    internal Action<SessionStep>? GoToStep { get; init; }
    internal Action<IReadOnlyList<SessionStep>>? TakeBack { get; init; }
    /// <summary>What somebody may do, and whether an agent loads devices without a question.</summary>
    internal Action<Person, AgentLevel, bool>? Allow { get; init; }
    /// <summary>Makes an agent that has no owner the one of this user.</summary>
    internal Action<Person>? Adopt { get; init; }
    /// <summary>Asks what an agent may do, and gives the user the line that brings it here.</summary>
    internal Action? Invite { get; init; }
    internal Action? BeginDraft { get; init; }
    /// <summary>Shows what is different in a draft, to take over what is wanted.</summary>
    internal Action<Draft>? LookAt { get; init; }
    /// <summary>Takes over all of a proposal.</summary>
    internal Action<Draft>? AcceptAll { get; init; }
    internal Action<Draft>? OpenDraft { get; init; }
    internal Action<Draft>? ThrowAway { get; init; }

    /// <summary>Shows a session, or what has changed in it. Many changes that come one after the other are looked at once.</summary>
    /// <param name="session">Null when there is none, or when nobody looks at it any more.</param>
    internal void Show(SessionClient? session)
    {
        if (_session != session)
        {
            (_session, _known, _waiting) = (session, 0, 0);
            Put([]);
            Folk.SelectedIndex = 0;
            while (_folk.Count > 1) _folk.RemoveAt(1);
            _drafts.Clear();
            Look();
            return;
        }
        if (_isLooking || !IsVisible) return;
        _isLooking = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _isLooking = false; if (IsVisible) Look(); });
    }

    private void Look()
    {
        Alone.Visibility = _session == null ? Visibility.Visible : Visibility.Collapsed;
        Together.Visibility = _session == null ? Visibility.Collapsed : Visibility.Visible;
        if (_session is not { } s) return;
        Title.Text = s.Draft is { } own ? $"Draft of {own.Session}: {own.About}" : $"Session {s.Name}";
        var waiting = s.Waiting == 0 ? "" : s.Waiting == 1 ? ", 1 step waits" : $", {s.Waiting} steps wait";
        State.Text = s.Away is { } away ? $"cannot be reached since {away:t}{waiting}" : s.Trouble is { } trouble ? $"{trouble}{waiting}" : s.Others.Count(p => p.Away == null) switch { 0 => "only you", 1 => "you and 1 other", var n => $"you and {n} others" };
        if (s is { Away: null, Trouble: null, Right: not Right.Work }) State.Text += s.Right == Right.Look ? ". You can only look" : ". You work in drafts";
        State.Ink = s.Away != null || s.Trouble != null ? Palette.Error : Palette.TextSoft;
        EndButton.IsEnabled = s.Forbidden == null;
        InviteButton.IsEnabled = s.CanAllow;
        // An agent comes into the project itself, and works in a draft from there.
        InviteButton.Visibility = s.Draft == null ? Visibility.Visible : Visibility.Collapsed;
        (EndButton.Content, EndButton.ToolTip) = s.Draft == null ? ("End…", "Ends the session for all. The project stays open with everyone.") : ("Throw Away…", "Ends the draft. The project stays as it is.");
        DetachButton.ToolTip = s.Draft == null ? "Closes the project here. The session goes on, and you can attach to it again." : "Closes the draft here. It goes on, and you can open it again.";
        FitSteps(s);
        FitFolk(s);
        FitDrafts(s);
        Tell();
    }

    // ------------------------------------------------------------ people

    private void FitFolk(SessionClient s)
    {
        var numbers = new Dictionary<string, int>();
        for (var i = _lines.Count - 1; i >= 0; i--) numbers[_lines[i].By] = _lines[i].Step.Person;
        var here = s.People.OrderBy(p => p != s.Me).ToList();
        // Whoever has left is still there with what they have done.
        var wanted = here.Select(p => (p.Name, Person: (Person?)p, p.Number)).Concat(numbers.Where(n => here.All(p => p.Name != n.Key)).Select(n => (Name: n.Key, Person: (Person?)null, Number: n.Value))).ToList();
        _isFitting = true;
        for (var i = 0; i < wanted.Count; i++)
        {
            var (name, person, number) = wanted[i];
            var at = i + 1;
            while (at < _folk.Count && _folk[at].Who != name) at++;
            if (at == _folk.Count) _folk.Insert(at = i + 1, new(name)); else if (at != i + 1) _folk.Move(at, i + 1);
            _folk[i + 1].Fit(person, number, person != null && person == s.Me);
        }
        while (_folk.Count > wanted.Count + 1) _folk.RemoveAt(_folk.Count - 1);
        _isFitting = false;
        if (Folk.SelectedItem == null) Folk.SelectedIndex = 0;
    }

    /// <summary>The one whose steps are shown, or null for all.</summary>
    private string? Chosen => (Folk.SelectedItem as FolkLine)?.Who;

    private void FolkChosen(object sender, SelectionChangedEventArgs e) { if (!_isFitting && Folk.SelectedItem != null) Refilter(); }

    private void GoThere(object sender, RoutedEventArgs e) => Visit(((FrameworkElement)sender).DataContext as FolkLine);
    private void Visit(FolkLine? line) { if (line is { CanGo: true, Person: { } person }) GoToPerson?.Invoke(person); }
    private void VisitFolk(object sender, MouseButtonEventArgs e) => Visit(LineAt<ListBoxItem, FolkLine>(e.OriginalSource));

    private void FolkKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Folk.SelectedItem is FolkLine { CanGo: true } line) { e.Handled = true; Visit(line); }
        else if (e.Key == Key.Escape && Folk.SelectedIndex > 0) { e.Handled = true; Folk.SelectedIndex = 0; }
    }

    /// <summary>Whoever asks for the menu of somebody still wants to see the steps of all.</summary>
    private void KeepChoice(object sender, MouseButtonEventArgs e) => e.Handled = LineAt<ListBoxItem, FolkLine>(e.OriginalSource) != null;

    private void FolkMenu(object sender, ContextMenuEventArgs e)
    {
        var line = LineAt<ListBoxItem, FolkLine>(e.OriginalSource) ?? Folk.SelectedItem as FolkLine;
        if (line == null || _session is not { } s) { e.Handled = true; return; }
        if (line.Who is not { } who)
        {
            Fill(Folk.ContextMenu, [new("_Invite an AI agent…", s is { CanAllow: true, Draft: null }, () => Invite?.Invoke())]);
            return;
        }
        // Those that are gone already go along, for one of the others may bring them back.
        var all = _lines.Where(l => l.By == who).Select(l => l.Step).ToList();
        var count = all.Count(s => s.CanTakeBack);
        List<MenuLine> lines =
        [
            new("_Go there", line.CanGo, () => Visit(line)), new("Show _only what they have done", line != Folk.SelectedItem, () => Folk.SelectedItem = line),
            new(count == 1 ? "_Take back their 1 step" : $"_Take back all {count} steps of theirs", count > 0 && s.Forbidden == null, () => TakeBack?.Invoke(all)),
        ];
        if (line.Person is { } person && person != s.Me)
        {
            lines.Add(MenuLine.Between);
            lines.AddRange(person.IsAgent ? Levels(person, s) : Rights(person.Right, s.CanAllow, right => Allow?.Invoke(person, new(right, BusRight.Free), false)));
        }
        Fill(Folk.ContextMenu, lines);
    }

    /// <summary>How much an agent may do, for a menu. What this one cannot give it is off.</summary>
    private IEnumerable<MenuLine> Levels(Person agent, SessionClient s)
    {
        if (agent.Owner == null)
        {
            yield return new("Take it _over", s.CanAllow, () => Adopt?.Invoke(agent));
            yield return MenuLine.Between;
        }
        foreach (var level in AgentLevel.Usual) yield return Line(level.Name, level);
        yield return MenuLine.Between;
        foreach (var (right, name) in new[] { (Right.Look, "Project: only look"), (Right.Draft, "Project: make proposals"), (Right.Work, "Project: change and save it") }) yield return Line(name, agent.Level with { Project = right });
        yield return MenuLine.Between;
        foreach (var (bus, name) in new[] { (BusRight.None, "Bus: nothing"), (BusRight.Ask, "Bus: read, and ask before each write"), (BusRight.Free, "Bus: read and write without a question") }) yield return Line(name, agent.Level with { Bus = bus });
        yield return new("Loads devices _without a question", agent.Level.Bus == BusRight.Ask && s.WhyNotAllow(agent, agent.Level, !agent.LoadsFreely) == null, () => Allow?.Invoke(agent, agent.Level, !agent.LoadsFreely)) { IsOn = agent.LoadsFreely };

        MenuLine Line(string name, AgentLevel level) => new(name, level == agent.Level || s.WhyNotAllow(agent, level, agent.LoadsFreely) == null, () => { if (level != agent.Level) Allow?.Invoke(agent, level, agent.LoadsFreely); }) { IsOn = level == agent.Level };
    }

    /// <summary>What somebody may do, for a menu. One of them is on.</summary>
    private static IEnumerable<MenuLine> Rights(Right now, bool can, Action<Right> set) => new[] { (Right.Work, "May _change the project"), (Right.Draft, "May make _drafts only"), (Right.Look, "May only _look") }
        .Select(r => new MenuLine(r.Item2, can, () => { if (r.Item1 != now) set(r.Item1); }) { IsOn = r.Item1 == now });

    private sealed record MenuLine(string Header, bool Can, Action Do)
    {
        /// <summary>A line between others.</summary>
        public static readonly MenuLine Between = new("", false, () => { });
        /// <summary>For what is on or off.</summary>
        public bool? IsOn { get; init; }
    }

    private static void Fill(ContextMenu menu, IEnumerable<MenuLine> all)
    {
        menu.Items.Clear();
        foreach (var line in all)
        {
            if (line == MenuLine.Between) { menu.Items.Add(new Separator()); continue; }
            var item = new MenuItem { Header = line.Header, IsEnabled = line.Can, IsCheckable = line.IsOn != null, IsChecked = line.IsOn == true };
            item.Click += (_, _) => line.Do();
            menu.Items.Add(item);
        }
    }

    private static TLine? LineAt<TItem, TLine>(object? what) where TItem : FrameworkElement where TLine : class
    {
        for (var v = what as DependencyObject; v is Visual; v = VisualTreeHelper.GetParent(v)) if (v is TItem { DataContext: TLine line }) return line;
        return null;
    }

    // ------------------------------------------------------------ drafts

    private void FitDrafts(SessionClient s)
    {
        // There are none of a draft.
        DraftsPart.Visibility = s.Draft == null ? Visibility.Visible : Visibility.Collapsed;
        var all = s.Drafts;
        for (var i = 0; i < all.Count; i++)
        {
            var at = i;
            while (at < _drafts.Count && _drafts[at].Draft.Number != all[i].Number) at++;
            var isMine = all[i].Person == s.Number;
            if (at == _drafts.Count) _drafts.Insert(i, new(all[i], isMine)); else if (at != i) _drafts.Move(at, i);
            _drafts[i].Fit(all[i], isMine);
        }
        while (_drafts.Count > all.Count) _drafts.RemoveAt(_drafts.Count - 1);
        NewDraft.IsEnabled = s.Right != Right.Look;
        NoDrafts.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Drafts.Visibility = DraftButtons.Visibility = all.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (Drafts.SelectedItem == null && all.Count > 0) Drafts.SelectedItem = _drafts.FirstOrDefault(d => d.Draft.State == DraftState.Ready) ?? _drafts[0];
    }

    private Draft? ChosenDraft => (Drafts.SelectedItem as DraftLine)?.Draft;

    private void DraftChosen(object sender, SelectionChangedEventArgs e) => LookButton.IsEnabled = OpenButton.IsEnabled = ChosenDraft != null;
    private void NewDraftClick(object sender, RoutedEventArgs e) => BeginDraft?.Invoke();
    private void LookClick(object sender, RoutedEventArgs e) { if (ChosenDraft is { } d) LookAt?.Invoke(d); }
    private void OpenDraftClick(object sender, RoutedEventArgs e) { if (ChosenDraft is { } d) OpenDraft?.Invoke(d); }
    private void VisitDraft(object sender, MouseButtonEventArgs e) { if (LineAt<ListBoxItem, DraftLine>(e.OriginalSource) is { } line) LookAt?.Invoke(line.Draft); }

    private void DraftKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Delete) || ChosenDraft is not { } d) return;
        e.Handled = true;
        if (e.Key == Key.Enter) LookAt?.Invoke(d); else if (MayThrowAway(d)) ThrowAway?.Invoke(d);
    }

    private bool MayThrowAway(Draft d) => _session?.MayThrowAway(d) == true;

    private void DraftMenu(object sender, ContextMenuEventArgs e)
    {
        if ((LineAt<ListBoxItem, DraftLine>(e.OriginalSource)?.Draft ?? ChosenDraft) is not { } d) { e.Handled = true; return; }
        Fill(Drafts.ContextMenu,
        [
            new("_Look at changes…", true, () => LookAt?.Invoke(d)), .. d.IsOfAgent ? [new MenuLine("_Accept all", _session?.IsAsked(d) == true, () => AcceptAll?.Invoke(d))] : Array.Empty<MenuLine>(), new("_Open", true, () => OpenDraft?.Invoke(d)),
            MenuLine.Between, new(d.IsOfAgent ? "_Reject…" : "_Throw away…", MayThrowAway(d), () => ThrowAway?.Invoke(d)),
        ]);
    }

    // ------------------------------------------------------------ steps

    private void FitSteps(SessionClient s)
    {
        // The program notes some things by itself. They have no name, and there is nothing to take back.
        var more = s.Steps.Skip(_known).Where(t => t.Description.Length > 0).Select(t => new StepLine(t)).Reverse().ToList();
        _known = s.Steps.Count;
        // What was done here arrives at once, and only when it does not it is of interest that it is on its way.
        List<StepLine> pending = s.Away != null || s.Trouble != null ? [.. s.Pending.Where(t => t.Description.Length > 0).Select(t => new StepLine(t)).Reverse()] : [];
        var isSame = more.Count == 0 && pending.Count == _waiting && pending.Zip(_lines).All(p => p.First.Step.Time == p.Second.Step.Time && p.First.What == p.Second.What);
        if (!isSame)
        {
            List<StepLine> top = [.. pending, .. more];
            if (top.Count > 50) Put([.. top, .. _lines.Skip(_waiting)]);
            else
            {
                // Whoever reads further down goes on reading there.
                var (scroll, before) = (Scroll, _lines.Count(IsWanted));
                var offset = scroll?.VerticalOffset ?? 0;
                for (; _waiting > 0; _waiting--) _lines.RemoveAt(0);
                for (var i = 0; i < top.Count; i++) _lines.Insert(i, top[i]);
                if (offset > 0) scroll!.ScrollToVerticalOffset(offset + _lines.Count(IsWanted) - before);
            }
            _waiting = pending.Count;
        }
        var isOther = false;
        foreach (var l in _lines) isOther |= l.Renew();
        if (isOther) ShowWhole();
    }

    private ScrollViewer? Scroll => Find(Steps);
    private static ScrollViewer? Find(DependencyObject at)
    {
        if (at is ScrollViewer found) return found;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) if (Find(VisualTreeHelper.GetChild(at, i)) is { } below) return below;
        return null;
    }

    private void Put(IEnumerable<StepLine> lines)
    {
        var chosen = Selected.Select(l => l.Step).ToHashSet();
        _lines = new(lines);
        Steps.ItemsSource = new ListCollectionView(_lines) { Filter = o => IsWanted((StepLine)o) };
        foreach (var l in _lines) if (chosen.Contains(l.Step)) Steps.SelectedItems.Add(l);
    }

    private bool IsWanted(StepLine line) => (Chosen is not { } who || line.By == who) && Array.TrueForAll(_words, line.Has);

    private void Filter(object sender, TextChangedEventArgs e)
    {
        _words = Query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Refilter();
    }

    private void Refilter()
    {
        (Steps.ItemsSource as ListCollectionView)?.Refresh();
        Tell();
    }

    private IEnumerable<StepLine> Selected => Steps.SelectedItems.OfType<StepLine>();

    private void StepChosen(object sender, SelectionChangedEventArgs e)
    {
        ShowWhole();
        Tell();
    }

    private void ShowWhole()
    {
        var text = Selected.Take(2).ToList() is [var one] ? one.Whole : "";
        Whole.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Whole.Text != text) Whole.Text = text;
    }

    private void Tell()
    {
        var (chosen, shown) = (Selected.ToList(), Steps.Items.Count);
        var can = chosen.Count(l => l.Step.CanTakeBack);
        TakeButton.IsEnabled = can > 0 && _session?.Forbidden == null;
        VisitButton.IsEnabled = chosen.Count == 1;
        About.Text = chosen.Count == 0 ? shown == _lines.Count ? Count(shown) : $"{shown} of {Count(_lines.Count)}"
            : $"{(chosen.Count == 1 ? "" : $"{Count(chosen.Count)} chosen. ")}{(can == chosen.Count ? "" : chosen.Count > 1 ? $"{(can == 0 ? "None" : $"{can}")} of them can be taken back." : chosen[0].Step switch
            {
                { IsWaiting: true } => "It has not arrived in the session yet.",
                { TakenBackBy: not null } => "It is taken back already.",
                _ => "What it has changed is not known here any more.",
            })}";
        None.Text = shown > 0 ? "" : _lines.Count == 0 ? "Nothing was done in the session yet." : "No step is like that.";
        static string Count(int n) => n == 1 ? "1 step" : $"{n} steps";
    }

    private void Take() { if (Selected.Select(l => l.Step).ToList() is var all && all.Exists(s => s.CanTakeBack)) TakeBack?.Invoke(all); }
    private void Visit(StepLine? line) { if (line != null) GoToStep?.Invoke(line.Step); }

    private void TakeClick(object sender, RoutedEventArgs e) => Take();
    private void VisitClick(object sender, RoutedEventArgs e) => Visit(Selected.FirstOrDefault());
    private void VisitStep(object sender, MouseButtonEventArgs e) => Visit(LineAt<DataGridRow, StepLine>(e.OriginalSource));

    private void StepKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Selected.FirstOrDefault() is not { } line) return;
        e.Handled = true;
        Visit(line);
    }

    private void StepMenu(object sender, ContextMenuEventArgs e)
    {
        if (Selected.ToList() is not { Count: > 0 } all) { e.Handled = true; return; }
        var (first, who) = (all[0], all[0].By);
        Fill(Steps.ContextMenu,
        [
            new("_Go to", all.Count == 1, () => Visit(first)), new("_Take back", _session?.Forbidden == null && all.Exists(l => l.Step.CanTakeBack), Take),
            new($"Show _only what {who.Replace("_", "__", StringComparison.Ordinal)} has done", Chosen == null, () => Folk.SelectedItem = _folk.FirstOrDefault(f => f.Who == who)),
        ]);
    }

    // ------------------------------------------------------------ the rest

    private void BeginClick(object sender, RoutedEventArgs e) => Begin?.Invoke();
    private void AttachClick(object sender, RoutedEventArgs e) => Attach?.Invoke();
    private void InviteClick(object sender, RoutedEventArgs e) => Invite?.Invoke();
    private void DetachClick(object sender, RoutedEventArgs e) => Detach?.Invoke();
    private void EndClick(object sender, RoutedEventArgs e) { if (_session?.Draft is { } d) ThrowAway?.Invoke(d); else End?.Invoke(); }

    private const string AboutDrafts = "There are none. In a draft something can be tried while the project stays as it is. What agents propose is here too.";

    private void BodySized(object sender, SizeChangedEventArgs e)
    {
        // The people come first. Where there are only a few lines, the rest is told in a tip.
        var isLow = e.NewSize.Height < Looks.Grow(Looks.InCells ? 400 : 280);
        (NoDrafts.Text, NoDrafts.ToolTip) = isLow ? ("There are none.", AboutDrafts) : (AboutDrafts, null);
        var isNarrow = e.NewSize.Width < Looks.Grow(560);
        if (isNarrow == (Bar.Visibility == Visibility.Collapsed)) return;
        Bar.Visibility = isNarrow ? Visibility.Collapsed : Visibility.Visible;
        // In a narrow place the people get a few lines above the steps.
        Grid.SetColumnSpan(Who, isNarrow ? 3 : 1);
        Grid.SetRowSpan(Who, isNarrow ? 1 : 2);
        Folk.MaxHeight = isNarrow ? Looks.Grow(132) : double.PositiveInfinity;
        Drafts.MaxHeight = Looks.Grow(isNarrow ? 84 : 190);
        Grid.SetColumn(Done, isNarrow ? 0 : 2);
        Grid.SetColumnSpan(Done, isNarrow ? 3 : 1);
        Grid.SetRow(Done, isNarrow ? 1 : 0);
        Grid.SetRowSpan(Done, isNarrow ? 1 : 2);
    }
}
