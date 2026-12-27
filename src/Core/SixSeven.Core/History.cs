using System.Xml.Linq;
using SixSeven.Core.Sessions;

namespace SixSeven.Core;

/// <summary>A change that can be taken back: several edits under one description.</summary>
public sealed class HistoryStep(string description)
{
    internal List<HistoryEdit> Edits { get; set; } = [];
    public string Description { get; set; } = description;
    public DateTime Time { get; } = DateTime.Now;
    /// <summary>What the clock of the history said when it began.</summary>
    internal long Began { get; set; }
    /// <summary>The number of what was done, by which those who follow know it. Nobody did when it is 0.</summary>
    internal int Number { get; set; }
    /// <summary>What it has taken back, when it is not work of its own.</summary>
    internal Taken? Taken { get; set; }
    /// <summary>What it is there to take back, the newest first. When others were faster it is taken back once more from this.</summary>
    internal Func<IReadOnlyList<Done>>? Source { get; init; }
    /// <summary>All that was done, whoever has done it. What of it was taken back before stays gone, also when it shows again now.</summary>
    internal Func<IEnumerable<Done>>? Before { get; init; }
    /// <summary>These are only some of the values that were set, and the rest stays.</summary>
    internal bool IsPart { get; init; }
}

/// <summary>What was taken back by something, and what counts again since then: the numbers of that.</summary>
internal sealed record Taken(IReadOnlyList<int> Back, IReadOnlyList<int> Again)
{
    public static readonly Taken Nothing = new([], []);
}

/// <summary>All that has happened to a project since the last time: a step, or taking some back, or something quiet.</summary>
/// <param name="Back">Makes it as if it had never been there. Nothing else may have happened since.</param>
/// <param name="Again">Does it once more after that, with what is there then. Nothing may be left of it.</param>
/// <param name="IsTurn">Steps were taken back or done again.</param>
/// <param name="IsNote">It only tells of the one before, and is worth nothing without that.</param>
internal sealed record HistoryMove(string Description, Action Back, Action Again, bool IsTurn, bool IsNote)
{
    /// <summary>What it has done, to take it back when it is not the last one any more.</summary>
    public required Func<Done> Done { get; init; }
}

/// <summary>What was done at once, by one who works in the project.</summary>
/// <param name="Clock">What the clock of the history said before it, or after it when somebody else has done it.</param>
/// <param name="Number">All that is done has a number, one after the other. What is done once more gets a new one.</param>
/// <param name="IsWork">It is not only the way back from something, or to it again.</param>
internal sealed record Done(IReadOnlyList<HistoryEdit> Edits, long Clock, int Number, bool IsWork, Taken Taken);

/// <summary>What has become of something that was taken back or done again after others had worked on the project.</summary>
/// <param name="Description">What it was.</param>
/// <param name="IsGone">Nothing is left of it.</param>
/// <param name="Texts">What is another now than one would expect, and why.</param>
/// <param name="IsTurn">Something was taken back or done again. Otherwise it was new, and has met what others had done at the same moment.</param>
public sealed record HistoryNews(string Description, bool IsGone, IReadOnlyList<string> Texts, bool IsTurn)
{
    /// <summary>All of it for the user.</summary>
    public string Text => $"{Description}: {(!IsGone ? "" : !IsTurn ? "not applied. " : Texts.Count == 0 ? "no effect, all of it was changed since." : "no effect. ")}{string.Join(" ", Texts)}".TrimEnd();
}

/// <summary>Records every change of the documents that it watches.</summary>
public sealed class History
{
    private readonly List<HistoryStep> _undo = [], _redo = [];
    private readonly Stack<HistoryStep> _open = [];
    private Mode _mode;
    /// <summary>All since the last time that something was told, for those who follow.</summary>
    private readonly List<HistoryEdit> _since = [];
    /// <summary>What is really done of the step that is taken back or done again now.</summary>
    private List<HistoryEdit>? _doing;
    /// <summary>It is put right just now what has come out of that and the work of others. That is no part of the step.</summary>
    private bool _isRepairing;
    // Something is done once more as it was, and not taken back or done again by the user.
    private bool _isAgain, _hasStep, _isQuietNow, _isTelling;
    /// <summary>Somebody else does something, and it is written down to be taken back one day.</summary>
    private bool _isKeeping;

    private enum Mode { Recorded, Quiet, Turning, Silent }

    public IReadOnlyList<HistoryStep> Undoable => _undo;
    public IReadOnlyList<HistoryStep> Redoable => _redo;
    /// <summary>Raised after each edit: the changed object, the element around it, and what happened.</summary>
    public event Action<XObject, XElement?, XObjectChange>? Edited;
    /// <summary>Raised when the lists of steps have changed.</summary>
    public event Action? Changed;
    /// <summary>Raised when something that was taken back or done again has met what others have done.</summary>
    public event Action<HistoryNews>? Met;

    /// <summary>Whether someone follows what happens, with the next three.</summary>
    public bool IsFollowed { get; set { field = value; IsShared |= value; } }
    /// <summary>Somebody has followed at some time, so others may have gone on from what was done here.</summary>
    internal bool IsShared { get; private set; }
    /// <summary>Raised when some changes are complete.</summary>
    internal event Action<HistoryMove>? Settled;
    /// <summary>Raised when all that was done since the last time is as if it had not been.</summary>
    public event Action? Discarded;
    /// <summary>Raised before steps are taken back or done again.</summary>
    internal event Action? Turning;
    /// <summary>Raised when steps were taken back or done again. What is changed then goes with it, but is no part of a step.</summary>
    internal event Action? Turned;
    /// <summary>Raised when a step was done once more after others: what it had changed before, what it has changed now, and whether it was an undo or a redo.</summary>
    internal event Action<Done, Done, bool>? Remade;
    /// <summary>Tells which marks of devices are off that a step has to do with. It is the last one now, and will be done once more.</summary>
    internal Func<IReadOnlyList<HistoryEdit>, IReadOnlySet<(string Device, string Mark)>>? AsksWhatIsOff;
    /// <summary>What was off after the step that is done once more now, when it was done the first time.</summary>
    internal IReadOnlySet<(string Device, string Mark)>? WasOff { get; private set; }
    /// <summary>Goes on when something comes from elsewhere that a step does not know of, such as what a device was loaded with. The time of the day may go back.</summary>
    internal long Clock { get; set; }
    /// <summary>When the step began that is taken back or done again now; before that, when the first one of them did.</summary>
    internal long Since { get; private set; }
    /// <summary>Raised before a step begins that lies in no other.</summary>
    internal event Action? Beginning;
    /// <summary>Raised before such a step ends well. What is changed then still belongs to it.</summary>
    internal event Action? Completing;
    /// <summary>Raised when the last open step has ended, in whichever way.</summary>
    public event Action? Closed;
    /// <summary>Raised for each step that was done here, taken back or done again, with its description.</summary>
    internal event Action<string>? Told;
    /// <summary>What is changed now belongs to a step, and can be taken back.</summary>
    internal bool IsRecording => _mode == Mode.Recorded;
    /// <summary>A step is being taken back or done again.</summary>
    internal bool IsTurning => _mode == Mode.Turning;
    /// <summary>What is changed now belongs to no step.</summary>
    internal bool IsQuiet => _mode == Mode.Quiet;
    /// <summary>Something is made as if it had not been.</summary>
    internal bool IsSilent => _mode == Mode.Silent;
    /// <summary>Who does what is changed now, when it is somebody else.</summary>
    internal string? Author { get; private set; }
    /// <summary>The number of what is done now.</summary>
    internal int Number { get; private set; } = 1;
    /// <summary>Steps are taken back that are not the last ones, or that others have made. Nobody knows then what was loaded in between.</summary>
    internal bool IsTakingBack { get; private set; }
    /// <summary>The number of the round that something is done in. These only go up.</summary>
    internal int Round { get; private set; }
    internal void BeginRound() => (Round, _isRepairing) = (Round + 1, false);
    /// <summary>Knows how a step goes together with what others have done. Without it a step is turned as it was made.</summary>
    internal Meeting? Meeting { get; set; }

    // ------------------------------------------------------------ what is changed

    /// <summary>Where the element was that is removed just now, counted among its siblings.</summary>
    public int RemovedAt { get; private set; }
    /// <summary>The value that something had which has got another one just now.</summary>
    internal string? Old { get; private set; }
    /// <summary>What is set now takes the place of a value that nobody knew of who has made the step.</summary>
    internal bool IsOver { get; private set; }
    /// <summary>Tells whether somebody else has set a value since a time.</summary>
    internal Func<XElement, XName, long, bool>? IsNewSince { get; set; }
    private bool _isOver;
    private long? _late;
    /// <summary>What is done now was decided before, see <see cref="Late"/>.</summary>
    internal bool IsLate => _late != null;

    /// <summary>The time in the project. It goes on when somebody else does something.</summary>
    public long Time => Clock;

    /// <summary>
    /// Does something that was decided before, such as to write a text that somebody began to type at that time. They have not seen
    /// the values that others have set since. So both are told, as when they set the same at the same moment.
    /// </summary>
    /// <param name="since">What <see cref="Time"/> was then.</param>
    public void Late(long since, Action work)
    {
        var before = _late;
        _late = since;
        try { work(); } finally { _late = before; }
    }
    private XElement? _removedFrom, _copy;
    private XNode? _next;
    /// <summary>What was taken out of something that is deleted, and from where.</summary>
    private (XNode Part, XElement Around, XNode? Next)? _loose;

    public void Watch(XDocument d)
    {
        d.Changing += Changing;
        d.Changed += Done;
    }

    private void Changing(object? sender, XObjectChangeEventArgs e)
    {
        if (_asksLater) Ask();
        var x = (XObject)sender!;
        if (e.ObjectChange == XObjectChange.Value) Old = x switch { XAttribute a => a.Value, XText t => t.Value, _ => null };
        else if (e.ObjectChange == XObjectChange.Remove && x.Parent is { } parent)
        {
            (_removedFrom, _next, _copy) = (parent, (x as XNode)?.NextNode, null);
            if (x is not XElement part) return;
            if (IsFollowed) RemovedAt = part.ElementsBeforeSelf().Count();
            if (_mode != Mode.Silent) _copy = ProjectParts.CopyOf(part);
            ProjectParts.Leave(part, parent);
        }
    }

    private void Done(object? sender, XObjectChangeEventArgs e)
    {
        var x = (XObject)sender!;
        var around = e.ObjectChange == XObjectChange.Remove ? _removedFrom : x.Parent;
        HistoryEdit? made = null;
        IsOver = _isOver || _late is { } since && x is XAttribute late && around != null && IsNewSince?.Invoke(around, late.Name, since) == true;
        if (around != null && (_mode == Mode.Recorded || _mode != Mode.Silent && KeepsAll))
        {
            made = (e.ObjectChange, x) switch
            {
                (XObjectChange.Value, XAttribute a) => new ValueEdit(around, a.Name, Old, a.Value) { IsOver = IsOver },
                (XObjectChange.Value, XText t) => new TextEdit(t, Old!, t.Value),
                (XObjectChange.Add, XAttribute a) => new ValueEdit(around, a.Name, null, a.Value) { IsOver = IsOver },
                (XObjectChange.Add, XNode n) => new PartEdit(around, n, n.NextNode, true, ProjectParts.CopyOf(n)) { Was = _loose is { } l && l.Part == n ? (l.Around, l.Next) : null },
                (XObjectChange.Remove, XAttribute a) => new ValueEdit(around, a.Name, a.Value, null) { IsOver = IsOver },
                (XObjectChange.Remove, XNode n) => new PartEdit(around, n, _next, false, _copy),
                _ => null,
            };
            if (made != null) Record(made);
        }
        var isStep = made != null && _mode == Mode.Recorded && _open.Count == 0;
        if (made != null && _mode == Mode.Recorded && !isStep) _open.Peek().Edits.Add(made);
        Count++;
        Edited?.Invoke(x, around, e.ObjectChange);
        // A change by itself is a step, and the step is told of when the change is.
        if (isStep) Push("", made!);
    }

    /// <summary>Grows with each edit.</summary>
    internal int Count { get; private set; }

    /// <summary>Something that belongs to no step is done once more, since others were faster.</summary>
    internal bool IsQuietAgain => _isAgain && !_hasStep;

    /// <summary>Whether all that happens is written down, and not only what a step needs.</summary>
    private bool KeepsAll => IsFollowed || _isKeeping || IsShared && _mode == Mode.Turning;

    /// <summary>What has happened since the last time that something was told.</summary>
    internal IReadOnlyList<HistoryEdit> Recent => _since;

    private void Record(HistoryEdit made)
    {
        if (_mode == Mode.Silent) return;
        made.IsQuiet = _mode == Mode.Turning ? _isQuietNow : _mode != Mode.Recorded;
        made.Round = Round;
        if (KeepsAll) _since.Add(made);
        if (_mode == Mode.Turning && !_isRepairing) _doing?.Add(made);
    }

    /// <summary>Takes in something that was done elsewhere and can be taken back.</summary>
    public void Add(string description, Action undo, Action redo) => Add(description, new ForeignEdit(undo, redo));

    internal void Add(string description, HistoryEdit made)
    {
        if (_asksLater) Ask();
        Count++;
        Record(made);
        if (_mode != Mode.Recorded) return;
        if (_open.Count > 0) _open.Peek().Edits.Add(made); else Push(description, made);
    }

    /// <summary>Changes that are no part of the history.</summary>
    public void Quietly(Action work)
    {
        var isWhole = _mode == Mode.Recorded && _open.Count == 0;
        As(Mode.Quiet, work);
        if (isWhole) Settle("");
    }

    /// <summary>Changes that somebody else has made. When they cannot be done to the end, nothing of them stays.</summary>
    internal Done Quietly(string author, Action work)
    {
        var start = _since.Count;
        (Author, _isKeeping) = (author, true);
        try { As(Mode.Quiet, work); }
        catch { Refuse(start); throw; }
        finally { (Author, _isKeeping) = (null, false); }
        var done = _since[start..];
        _since.RemoveRange(start, done.Count);
        return new(done, Clock, Number++, true, Taken.Nothing);
    }

    private void As(Mode mode, Action what)
    {
        var before = _mode;
        _mode = mode;
        try { what(); } finally { _mode = before; }
    }

    // ------------------------------------------------------------ steps

    /// <summary>Why the user may not change anything now; null when they may.</summary>
    internal Func<string?>? Forbids { get; set; }
    /// <summary>Why nothing may be changed now, as in a session where the user may only look; null when they may.</summary>
    public string? Forbidden => Forbids?.Invoke();

    /// <exception cref="NotAllowedException">Nothing may be changed now.</exception>
    private void Ask() { if (_mode == Mode.Recorded && Forbidden is { } why) throw new NotAllowedException(why); }

    public bool IsOpen(HistoryStep step) => _open.Contains(step);
    /// <summary>The step that edits belong to now.</summary>
    public HistoryStep? Current => _open.TryPeek(out var s) ? s : null;

    /// <summary>The step that is open need not change anything, so it is only asked with its first change.</summary>
    private bool _asksLater;

    /// <summary>Begins a step; all edits until its end belong to it. Steps may lie in each other.</summary>
    /// <param name="isTrial">All of it is taken back at the end. So it can be done where nothing may be changed too.</param>
    /// <param name="asksLater">Nobody knows yet whether it will change anything. So where nothing may be changed the first change is refused, and not the step.</param>
    public HistoryStep Begin(string description, bool isTrial = false, bool asksLater = false)
    {
        if (_open.Count == 0)
        {
            if (!isTrial && !asksLater) Ask();
            _asksLater = asksLater;
            Beginning?.Invoke();
        }
        else if (_asksLater) Ask();
        var s = new HistoryStep(description) { Began = Clock };
        _open.Push(s);
        return s;
    }

    public void Commit(HistoryStep step)
    {
        if (_open.LastOrDefault() == step) Completing?.Invoke();
        Close(step);
        if (_open.Count > 0) { _open.Peek().Edits.AddRange(step.Edits); return; }
        if (step.Edits.Count == 0) Settle(""); else Push(step);
        Closed?.Invoke();
    }

    /// <summary>Ends a step and takes back what was done in it.</summary>
    public void Discard(HistoryStep step)
    {
        Close(step);
        // Something came from elsewhere while it was open, and that is not taken back with it.
        var isOld = step.Began < Clock;
        if (isOld) { Since = step.Began; Turning?.Invoke(); }
        As(Mode.Silent, () => { foreach (var e in Reversed(step.Edits)) Exactly(e); });
        if (IsFollowed)
        {
            var gone = step.Edits.ToHashSet();
            _since.RemoveAll(gone.Contains);
        }
        if (isOld) { _isQuietNow = true; As(Mode.Turning, () => Turned?.Invoke()); if (!IsFollowed) _since.Clear(); }
        if (_open.Count > 0) return;
        if (_since.Count == 0) { Meeting?.Forget(Number++); Discarded?.Invoke(); } else Settle("");
        Closed?.Invoke();
    }

    private void Close(HistoryStep step)
    {
        if (!_open.Contains(step)) throw new InvalidOperationException("This step has ended already.");
        while (_open.Peek() != step) Commit(_open.Peek());
        _open.Pop();
        if (_open.Count == 0) _asksLater = false;
    }

    /// <summary>One step for all that a piece of work does; nothing remains of it when it fails.</summary>
    public T Do<T>(string description, Func<T> work)
    {
        var s = Begin(description);
        T result;
        try { result = work(); }
        catch { Discard(s); throw; }
        Commit(s);
        return result;
    }

    public void Do(string description, Action work) => Do(description, () => { work(); return 0; });

    private void Push(string description, HistoryEdit edit)
    {
        var step = new HistoryStep(description) { Began = Clock };
        step.Edits.Add(edit);
        Push(step);
    }

    private void Push(HistoryStep step)
    {
        HistoryStep[] lost = [.. _redo];
        _undo.Add(step);
        _redo.Clear();
        Tell(step.Description, Settle(step.Description, step, lost));
    }

    private void Tell(string description, bool stays)
    {
        _isTelling = true;
        try { if (stays) Told?.Invoke(description); else Discarded?.Invoke(); }
        finally { _isTelling = false; }
        Changed?.Invoke();
    }

    // ------------------------------------------------------------ back and forth

    private static List<HistoryEdit> Reversed(IReadOnlyList<HistoryEdit> edits)
    {
        var all = new List<HistoryEdit>(edits.Count);
        for (var i = edits.Count - 1; i >= 0; i--) all.Add(edits[i].Reversed);
        return all;
    }

    /// <summary>Does what an edit says, when all is as it was then.</summary>
    internal void Exactly(HistoryEdit edit)
    {
        // The files of products are read anew when they come back.
        XElement Here(XElement e) => e.Document != null && Meeting?.At(e) is { } now ? now : e;
        switch (edit)
        {
            case ValueEdit v: SetOver(Here(v.Of), v.Name, v.To, v.IsOver && _isAgain); break;
            case TextEdit t: t.Of.Value = t.To; break;
            case PartEdit { HasCome: false } p:
                if (p.Part.Parent != null) (p.Part is XElement gone ? Here(gone) : p.Part).Remove();
                p.Return();
                break;
            case PartEdit p:
                var around = Here(p.Around);
                if (p.Part.Parent == around) break;
                Loosen(p.Part);
                if (p.Next?.Parent == around) p.Next.AddBeforeSelf(p.Part); else if (p.Part is XElement part && around != p.Around) ProjectParts.Place(around, part); else around.Add(p.Part);
                break;
            // Of the files of products that others bring nobody keeps what was there before. So what has come stays.
            case FileEdit { From: null, To: null }: break;
            case FileEdit f: Meeting!.SetFile(f.Name, f.To); break;
            case ForeignEdit f: f.Do(); Count++; Record(f.Copied()); break;
        }
    }

    /// <summary>Takes something out of where it is, to put it elsewhere at once.</summary>
    internal void Loosen(XNode part)
    {
        _loose = part.Parent is { Document: null } dead ? (part, dead, part.NextNode) : null;
        if (part.Parent != null) part.Remove();
    }

    /// <param name="isOver">The value takes the place of one that nobody knew of who has made the step.</param>
    internal void SetOver(XElement of, XName name, string? value, bool isOver)
    {
        _isOver = isOver;
        try { of.SetAttributeValue(name, value); } finally { _isOver = false; }
    }

    /// <summary>Whether an edit belongs to a step that is done once more now, or to none.</summary>
    internal void Begin(HistoryEdit edit) { if (_isAgain) _isQuietNow = edit.IsQuiet; }

    /// <summary>From now on it is put right what has come out of a step and the work of others. That belongs to the step only when it is done once more.</summary>
    internal void BeginRepairs() { if (_isAgain) _isQuietNow = !_hasStep; else _isRepairing = true; }

    /// <summary>What is done now belongs to the step in any case, for it follows from that alone.</summary>
    internal void EndRepairs() => _isRepairing = false;

    /// <summary>Some steps that go from one list into the other, the last one first, and what was in them before that.</summary>
    private sealed class Moved(List<HistoryStep> from, List<HistoryStep> to, List<HistoryStep> steps, bool isForward)
    {
        private readonly (List<HistoryEdit> Edits, int Number)[] _before = [.. steps.Select(s => (s.Edits, s.Number))];
        public readonly List<HistoryStep> From = from, To = to, Steps = steps;
        public readonly bool IsForward = isForward;
        /// <summary>Those that went with all that was in them.</summary>
        public readonly HashSet<HistoryStep> Whole = [];

        /// <summary>It brings back something that was work.</summary>
        public bool IsWork => IsForward && Steps.Exists(s => s.Taken == null);

        /// <summary>What is taken back with it, and what counts again.</summary>
        public IEnumerable<(int Number, bool IsGone)> Words()
        {
            foreach (var s in Steps)
            {
                var (back, again) = (s.Taken?.Back ?? [], s.Taken?.Again ?? []);
                foreach (var n in IsForward ? again : back) yield return (n, false);
                if (!Whole.Contains(s)) continue;
                foreach (var n in IsForward ? back : again) yield return (n, true);
                // Several may have been done again at once.
                if (!IsForward && s.Number > 0 && !From.Exists(o => o.Number == s.Number)) yield return (s.Number, true);
            }
        }

        /// <summary>What is still there of them.</summary>
        public Moved Again() => new(From, To, [.. Steps.Where(From.Contains)], IsForward);

        public void Back()
        {
            for (var i = Steps.Count - 1; i >= 0; i--)
            {
                if (To.LastIndexOf(Steps[i]) is var at and >= 0) To.RemoveAt(at);
                From.Add(Steps[i]);
                (Steps[i].Edits, Steps[i].Number) = _before[i];
            }
        }
    }

    /// <summary>Tells those who follow of all that has happened since the last time.</summary>
    /// <param name="step">The step that it was.</param>
    /// <param name="lost">What could have been done again before that step.</param>
    /// <param name="moved">Or the steps that were taken back or done again.</param>
    /// <returns>Whether it stays. Those who follow may have made it as if it had not been.</returns>
    private bool Settle(string description, HistoryStep? step = null, HistoryStep[]? lost = null, Moved? moved = null)
    {
        if (!IsFollowed || _since.Count == 0) return true;
        var (stays, done, off) = (true, Take(step?.Began ?? Clock), (IReadOnlySet<(string, string)>?)null);
        Settled?.Invoke(new(description, Back, Again, moved != null, _isTelling) { Done = () => done });
        return stays;

        // All that has happened gets its number.
        Done Take(long began)
        {
            var (number, isWork) = (Number++, moved?.IsWork ?? step?.Taken == null);
            // When nothing is left to do, nobody hears of it.
            var words = _since.Count == 0 ? [] : moved?.Words() ?? (step?.Taken is { } t ? [.. t.Again.Select(n => (n, false)), .. t.Back.Select(n => (n, true))] : []);
            var all = new Done([.. _since], began, number, isWork, Meeting?.Note(number, isWork, words) ?? Taken.Nothing);
            if (step != null) step.Number = number;
            if (moved is { IsForward: true }) foreach (var s in moved.Steps) s.Number = number;
            _since.Clear();
            return all;
        }

        void Back()
        {
            stays = false;
            off = step != null || moved != null ? AsksWhatIsOff?.Invoke(done.Edits) : null;
            Meeting?.Forget(done);
            As(Mode.Silent, () => { foreach (var e in Reversed(done.Edits)) Exactly(e); });
            if (step != null && _undo.LastIndexOf(step) is var at and >= 0) { _undo.RemoveAt(at); _redo.AddRange(lost!); }
            moved?.Back();
        }

        void Again()
        {
            WasOff = off;
            // One of them may not have come again itself.
            if (moved != null) Turn(moved = moved.Again());
            // What was done of it the first time does not tell why, and what others have changed since then has to stay as it would have then.
            else if (step?.Source != null) TakeBack(step);
            else
            {
                (_isAgain, _hasStep) = (true, step != null);
                try
                {
                    As(Mode.Turning, () =>
                    {
                        Since = done.Clock;
                        Turning?.Invoke();
                        if (Meeting is { } m) m.Do(done.Edits, false, done.Clock); else foreach (var e in done.Edits) { Begin(e); Exactly(e); }
                        _isQuietNow = true;
                        Turned?.Invoke();
                    });
                }
                finally { _isAgain = false; }
            }
            WasOff = null;
            if (Meeting?.IsRefused == true || step?.Source != null && _since.TrueForAll(e => e.IsQuiet))
            {
                Refuse(0);
                moved?.Back();
                moved = moved != null ? new(moved.From, moved.To, [], moved.IsForward) : null;
                Discarded?.Invoke();
            }
            // What it was done to may be another now, and that is what taking it back has to lead to.
            var before = done;
            done = Take(Clock);
            if (step != null || moved != null) Remade?.Invoke(before, done, moved != null);
            stays = done.Edits.Count > 0;
            if (step != null)
            {
                step.Began = done.Clock;
                step.Edits = [.. done.Edits.Where(e => !e.IsQuiet)];
                if (step.Edits.Count > 0) { lost = [.. _redo]; _undo.Add(step); _redo.Clear(); }
            }
            News(description, step != null ? step.Edits.Count == 0 : moved != null && done.Edits.Count == 0, moved != null || step?.Source != null);
            if (step != null || moved != null) Changed?.Invoke();
        }
    }

    /// <summary>Makes what has happened since then as if it had not been.</summary>
    private void Refuse(int start)
    {
        As(Mode.Silent, () => { foreach (var e in Reversed(_since[start..])) Exactly(e); });
        _since.RemoveRange(start, _since.Count - start);
        Meeting?.Forget(Number++);
    }

    private void News(string description, bool isGone, bool isTurn = true)
    {
        if (Meeting?.TakeNews() is { } texts && (isGone || texts.Count > 0)) Met?.Invoke(new(description, isGone, texts, isTurn));
    }

    /// <summary>Takes some steps from one list and does or undoes them into the other.</summary>
    private void Turn(Moved m)
    {
        if (m.Steps.Count == 0) return;
        _isQuietNow = true;
        As(Mode.Turning, () =>
        {
            Since = m.Steps.Min(s => s.Began);
            Turning?.Invoke();
            Meeting?.Begin();
            List<HistoryEdit> Way(HistoryStep s) => m.IsForward ? s.Edits : Reversed(s.Edits);
            for (var i = 0; i < m.Steps.Count; i++)
            {
                var s = m.Steps[i];
                Since = s.Began;
                m.From.RemoveAt(m.From.LastIndexOf(s));
                var (wanted, next) = (Way(s), i + 1);
                if (IsShared && Meeting is { } others)
                {
                    var done = _doing = [];
                    try { others.Do(wanted, !m.IsForward, s.Began, m.Steps.Skip(next).SelectMany(Way)); } finally { (_doing, _isRepairing) = (null, false); }
                    // The way back leads from what was really done. When that is nothing, there is no way back.
                    s.Edits = m.IsForward ? done : Reversed(done);
                    if (others.IsWhole) m.Whole.Add(s);
                    if (done.Count == 0) continue;
                }
                else foreach (var e in wanted) Exactly(e);
                m.To.Add(s);
            }
            Turned?.Invoke();
        });
    }

    /// <summary>Who has taken something back, or null when it stands.</summary>
    internal string? TakenBackBy(int number) => Meeting?.TakenBackBy(number);

    /// <summary>Takes something back that is not the last step here, or that others have done. What was built on it since stays. That is a step of its own.</summary>
    /// <param name="all">What it is, the newest first.</param>
    /// <param name="before">All that was done, whoever has done it.</param>
    /// <param name="isPart">These are only some of the values that were set, and the rest of the step stays.</param>
    /// <returns>False when nothing could be taken back.</returns>
    internal bool TakeBack(string description, Func<IReadOnlyList<Done>> all, Func<IEnumerable<Done>>? before = null, bool isPart = false)
    {
        if (_open.Count > 0) throw new InvalidOperationException("A step is still open.");
        Ask();
        var step = new HistoryStep(description) { Source = all, Before = before, IsPart = isPart };
        TakeBack(step);
        step.Edits = [.. _since.Where(e => !e.IsQuiet)];
        step.Began = Clock;
        var isDone = Meeting!.IsRefused != true && step.Edits.Count > 0;
        if (isDone) Push(step); else { Refuse(0); Discarded?.Invoke(); }
        News(description, !isDone);
        return isDone;
    }

    /// <summary>Takes back what a step is there for, with what is there now.</summary>
    private void TakeBack(HistoryStep step)
    {
        var all = step.Source!();
        (_isAgain, _hasStep, IsTakingBack) = (true, true, true);
        try
        {
            As(Mode.Turning, () =>
            {
                Since = all.Min(d => d.Clock);
                Turning?.Invoke();
                step.Taken = Meeting!.TakeBack(all, step.Before?.Invoke() ?? [], step.IsPart, d =>
                {
                    Since = d.Clock;
                    var way = Reversed(d.Edits);
                    foreach (var e in way) e.IsQuiet = false;
                    return way;
                });
                _isQuietNow = true;
                Turned?.Invoke();
            });
        }
        finally { (_isAgain, IsTakingBack) = (false, false); }
    }

    public void Undo() => Back(_undo.Count - 1);
    public void UndoTo(HistoryStep step) => Back(_undo.IndexOf(step));

    private void Back(int first)
    {
        if (first < 0) return;
        Move(_undo, _redo, _undo.Count - first, false);
    }

    public void Redo() => Forward(_redo.Count - 1);
    public void RedoTo(HistoryStep step) => Forward(_redo.IndexOf(step));

    private void Forward(int last)
    {
        if (last < 0) return;
        Move(_redo, _undo, _redo.Count - last, true);
    }

    private void Move(List<HistoryStep> from, List<HistoryStep> to, int count, bool isForward)
    {
        Ask();
        var description = $"{(isForward ? "Redo" : "Undo")} {from[^1].Description}".TrimEnd();
        var (start, moved) = (_since.Count, new Moved(from, to, [.. from.AsEnumerable().Reverse().Take(count)], isForward));
        Turn(moved);
        var isGone = !moved.Steps.Any(to.Contains);
        if (Meeting?.IsRefused == true)
        {
            Refuse(start);
            moved.Back();
            Tell(description, false);
        }
        else
        {
            if (!IsFollowed) _since.Clear();
            Tell(description, _open.Count > 0 || Settle(description, moved: moved));
        }
        News(description, isGone);
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke();
    }
}
