using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// How a step meets what others have done to the project since it was made. Done once more, it is the last word: its
/// values count, and lists are put together. Taken back, it takes only what is still as the step has left it. In both
/// ways nothing goes that others have worked on in the meantime, and nothing comes to a place that is not there any more.
/// </summary>
internal sealed class Meeting
{
    private const string Device = "DeviceInstance", Parameter = "ParameterInstanceRef", Program = "program";
    private static readonly HashSet<string> Marks = ["IndividualAddressLoaded", "ApplicationProgramLoaded", "ParametersLoaded", "CommunicationPartLoaded", "MediumConfigLoaded", "LoadedImage", "CheckSums", "LastDownload"];

    private readonly KnxProject _file;
    private readonly History _history;
    /// <summary>Somebody has worked on something.</summary>
    /// <param name="Number">The number of what was done.</param>
    /// <param name="When">When it was, by the clock of the history.</param>
    /// <param name="By">Who it was, and nobody for the one who works here.</param>
    private readonly record struct Touched(int Number, long When, string? By);

    /// <summary>What was done to each thing, and at which element.</summary>
    private readonly Dictionary<string, Dictionary<XElement, List<Touched>>> _touched = [];
    /// <summary>What was done to a part of a device, by a name such as P-1-0_DI-1/ParameterInstanceRefs.</summary>
    private readonly Dictionary<string, List<Touched>> _parts = [];
    /// <summary>What was done to each single value, link and place, see <see cref="SpotOf(XElement, XElement?)"/>.</summary>
    private readonly Dictionary<object, List<Touched>> _spots = [];
    /// <summary>The numbers of what is as if it had never been; of what was no work, and only took something back or brought it again; and of what was taken back.</summary>
    private readonly HashSet<int> _void = [], _ways = [], _gone = [];
    /// <summary>Who has taken something back, and the number of the step that did it.</summary>
    private readonly Dictionary<int, List<(int Number, string? By)>> _takers = [];
    /// <summary>What is taken back now, and the numbers of all that is taken back with it.</summary>
    private (Done What, HashSet<int> With)? _back;
    /// <summary>What is done after what is turned now, when several things are turned at once.</summary>
    private IEnumerable<HistoryEdit> _ahead = [];
    /// <summary>The numbers that something has because the one that it should have was taken. When it goes on from there, the other one counts.</summary>
    private readonly Dictionary<(XElement Of, XName Name), (string? Wanted, string? Given)> _instead = [];
    /// <summary>What is gone, or counts again, by what was taken back before in the same step.</summary>
    private readonly Dictionary<int, bool> _turned = [];
    /// <summary>Who has taken something out: a thing by its identifier, or a device out of a room. What has only moved is not in it.</summary>
    private readonly Dictionary<object, List<Touched>> _out = [];
    /// <summary>What others have deleted, and what it was called, or what it has gone with.</summary>
    private readonly Dictionary<string, (string By, string Name)> _deleted = [];
    private readonly List<(object? About, string Text)> _news = [];
    private string? _refusal;
    /// <summary>The values that took the place of others which nobody here knew of, since this was emptied the last time.</summary>
    public List<(XElement Of, XName Name)> Over { get; } = [];
    /// <summary>When somebody else has done something the last time, or a step was undone or done again together with that. What began before cannot be turned just as it was made.</summary>
    private long _last;

    public Meeting(KnxProject file)
    {
        (_file, _history) = (file, file.History);
        _history.Meeting = this;
        _history.Edited += Edited;
        // The data of an app have changed in their file only.
        file.Archive.Replaced += (name, _) => { if ((_history.Author != null || _history.IsFollowed && !_history.IsSilent) && file.DataOf(name) is { } id && file.Find(id) is { } e)
            {
                if (_history.Author != null) _last = ++_history.Clock;
                Touch(e, e, new(_history.Number, _history.Clock, _history.Author));
            }
        };
    }

    // ------------------------------------------------------------ what others do

    private static string? IdOf(XElement e) => (string?)e.Attribute("Id");

    /// <param name="why">What they have made or changed. As long as it is there, the thing is needed.</param>
    private void Touch(XElement? e, XElement why, Touched now)
    {
        for (; e != null; e = e.Parent) if (ProjectParts.IsThing(e) && IdOf(e) is { } id) Touch(id, why, now);
    }

    private void Touch(string id, XElement why, Touched now)
    {
        if (!_touched.TryGetValue(id, out var all)) _touched[id] = all = [];
        if (!all.TryGetValue(why, out var each)) all[why] = each = [];
        Touch(each, now);
    }

    private void TouchPart(string name, Touched now)
    {
        if (!_parts.TryGetValue(name, out var each)) _parts[name] = each = [];
        Touch(each, now);
    }

    private void TouchSpot(object spot, Touched now)
    {
        if (!_spots.TryGetValue(spot, out var each)) _spots[spot] = each = [];
        Touch(each, now);
    }

    /// <summary>What stands for a part also when it has gone and come again: the identifier of a thing, which device is in a room, and of others what they are known by in their place.</summary>
    private static object SpotOf(XElement e, XElement? around = null)
    {
        if (ProjectParts.IsThing(e) && IdOf(e) is { } id) return id;
        if ((around ?? ProjectParts.HomeOf(e)) is not { } to) return e;
        if (e.Name.LocalName == "DeviceInstanceRef") return PlaceOf(e, to);
        return ProjectParts.KeyOf(e, to) is { } key ? (SpotOf(to), key) : e;
    }

    /// <summary>A parameter is there for its value, and has the usual one when it is not there. So both are the same.</summary>
    private static object SpotOf(XElement of, string value) => value == "Value" && of.Name.LocalName == Parameter ? SpotOf(of) : (SpotOf(of), "@" + value);
    private static object SpotOfLink(XElement of, string id) => (SpotOf(of), "@Links " + id);

    /// <param name="hasCome">It has come. When the same step had taken it out, it was only moved.</param>
    private void TouchOut(object key, Touched now, bool hasCome)
    {
        if (!_out.TryGetValue(key, out var each)) { if (hasCome) return; _out[key] = each = []; }
        if (!hasCome) Touch(each, now); else if (each.Count > 0 && each[^1].Number == now.Number) each.RemoveAt(each.Count - 1);
    }

    private static void Touch(List<Touched> each, Touched now) { if (each.Count > 0 && each[^1].Number == now.Number) each[^1] = now; else each.Add(now); }

    /// <summary>Something was done.</summary>
    /// <param name="words">What was taken back with it and what counts again, one after the other.</param>
    /// <param name="by">Who it was, when it was somebody else.</param>
    /// <returns>What is another now.</returns>
    public Taken Note(int number, bool isWork, IEnumerable<(int Number, bool IsGone)> words, string? by = null)
    {
        if (!isWork) _ways.Add(number);
        var (back, again) = (new List<int>(), new List<int>());
        foreach (var (n, isGone) in words.Reverse().DistinctBy(w => w.Number))
        {
            if (isGone) { if (_takers.TryGetValue(n, out var all)) all.Add((number, by)); else _takers[n] = [(number, by)]; }
            if (isGone ? _gone.Add(n) : _gone.Remove(n)) (isGone ? back : again).Add(n);
        }
        return new(back, again);
    }

    /// <summary>It is as if something had never been done.</summary>
    public void Forget(Done done)
    {
        Forget(done.Number);
        _gone.ExceptWith(done.Taken.Back);
        _gone.UnionWith(done.Taken.Again);
    }

    public void Forget(int number) => _void.Add(number);

    public string? TakenBackBy(int number) => IsGone(number) ? TakerOf(number)?.By ?? You : null;
    /// <summary>What has taken something back the last time.</summary>
    private (int Number, string? By)? TakerOf(int number) => _takers.TryGetValue(number, out var all) && all.FindLastIndex(t => !_void.Contains(t.Number)) is var at and >= 0 ? all[at] : null;
    private bool IsGone(int number) => _turned.TryGetValue(number, out var isGone) ? isGone : _gone.Contains(number);

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        if (around == null) return;
        var (part, name) = (x as XElement, (x as XAttribute)?.Name.LocalName);
        var by = _history.Author;
        if (by != null) _last = ++_history.Clock;
        // Who has deleted it the last time is not somebody else.
        else if (_deleted.Count > 0 && part != null && change == XObjectChange.Remove) foreach (var d in part.DescendantsAndSelf()) if (IdOf(d) is { } id) _deleted.Remove(id);
        // While nobody else is there, no step is taken back but the last one.
        if (by == null && (!_history.IsFollowed || _history.IsSilent)) return;
        // What is set to the value that it has already is not another now, and nobody has said that they want it so.
        if (change == XObjectChange.Value && _history.Old == x switch { XAttribute a => a.Value, XText t => t.Value, _ => "" }) return;
        var now = new Touched(_history.Number, _history.Clock, by);
        // These follow from other changes. But when somebody has loaded a device, they have worked on it.
        if (name is "LastModified" or "Puid" or "LastUsedPuid" || name != null && change == XObjectChange.Remove && Marks.Contains(name)) return;
        if (name == "Links") foreach (var id in ObjectLinks.Between(change == XObjectChange.Value ? _history.Old : null, ((XAttribute)x).Value)) TouchSpot(SpotOfLink(around, id), now);
        else if (name != null) TouchSpot(SpotOf(around, name), now);
        else if (part != null) TouchSpot(SpotOf(part, around), now);
        if (part != null)
        {
            var isOut = change == XObjectChange.Remove;
            if (part.Name.LocalName == "DeviceInstanceRef") TouchOut(PlaceOf(part, around), now, !isOut);
            else if (ProjectParts.IsThing(part)) foreach (var d in part.DescendantsAndSelf()) if (ProjectParts.IsThing(d) && IdOf(d) is { } id) TouchOut(id, now, !isOut);
        }
        if (part != null && change == XObjectChange.Remove)
        {
            // To take something out of a place says nothing of what else is there.
            if (part.Name.LocalName == "DeviceInstanceRef") return;
            if (ProjectParts.IsThing(part))
            {
                if (by == null) return;
                var called = _file.Tracing.NameOf(part, around);
                foreach (var d in part.DescendantsAndSelf()) if (ProjectParts.IsThing(d) && IdOf(d) is { } id) _deleted[id] = (by, called);
                return;
            }
        }
        Touch(around, change == XObjectChange.Remove ? around : part ?? around, now);
        var inner = part;
        for (var e = around; e != null; (inner, e) = (e, e.Parent))
        {
            if (e.Name.LocalName != Device) continue;
            if (inner != null) TouchPart($"{IdOf(e)}/{inner.Name.LocalName}", now);
            else if (name is "Hardware2ProgramRefId" or "ProductRefId") TouchPart($"{IdOf(e)}/{Program}", now);
            break;
        }
        if (change == XObjectChange.Remove) return;
        // Whoever links a group address, or puts a device into a room, needs it.
        if (part == null) foreach (var n in ProjectParts.Named(name ?? "", (x as XAttribute)?.Value).Except(change == XObjectChange.Value ? ProjectParts.Named(name ?? "", _history.Old) : [])) Touch(_file.Find(n), around, now);
        else
            foreach (var d in part.DescendantsAndSelf())
            {
                if (ProjectParts.IsThing(d) && IdOf(d) is { } id) Touch(id, d, now);
                foreach (var n in ProjectParts.NamedBy(d)) Touch(_file.Find(n), d, now);
            }
    }

    /// <summary>Who has worked on a thing since then. What was taken back, or has gone to another place, does not count.</summary>
    private string? TouchedBy(XElement thing, long since)
    {
        bool IsReason(XElement why) => IsLive(why) && (why.AncestorsAndSelf().Contains(thing) || ProjectParts.NamedBy(why).Any(n => _file.Find(n)?.AncestorsAndSelf().Contains(thing) == true));
        if (IdOf(thing) is { } id && _touched.TryGetValue(id, out var all)) foreach (var (why, each) in all) if (Later(each, since, true) is { } who && IsReason(why)) return who;
        return null;
    }

    /// <summary>Whether nobody else has worked on just this since then, be it a value, a link or a place.</summary>
    private bool IsFree(object spot, long since) => !_spots.TryGetValue(spot, out var each) || Later(each, since, true) == null;

    /// <summary>Who has taken something out since then, and that stands.</summary>
    private string? TakenOutBy(object key, long since) => _out.TryGetValue(key is XElement e ? IdOf(e) ?? "" : key, out var each) ? Later(each, since, true) : null;

    private string? TouchedBy(XElement device, string part, long since) => _parts.TryGetValue($"{IdOf(device)}/{part}", out var each) ? Later(each, since, part == Program) : null;

    /// <summary>Who has worked on something after the step that is turned now.</summary>
    /// <param name="isWork">What was taken back does not count. What follows from the parameters is worked out anew all the same.</param>
    private string? Later(List<Touched> each, long since, bool isWork)
    {
        for (var i = each.Count - 1; i >= 0; i--)
        {
            var (number, when, by) = each[i];
            if (_back is { } b ? number <= b.What.Number : when <= since) break;
            // When the last step is taken back, all that was done here is as it was then.
            if (_back is { } own ? own.With.Contains(number) : by == null) continue;
            if (!_void.Contains(number) && !(isWork && (_ways.Contains(number) || IsGone(number)))) return by ?? You;
        }
        return null;
    }

    internal const string You = "You";
    private static string Has(string by) => by == You ? "You have" : $"{by} has";

    // ------------------------------------------------------------ what is told

    /// <summary>All that was in the last step is gone with it when it was taken back, or there when it was done again.</summary>
    public bool IsWhole { get; private set; } = true;
    /// <summary>It cannot be done at all, and has to be as if it had not been tried.</summary>
    public bool IsRefused => _refusal != null;
    public void Refuse(string why) => _refusal ??= why;
    public void Tell(string text) => Tell(text, null);
    /// <param name="about">It is told only if nothing comes of this thing later.</param>
    private void Tell(string text, object? about) { if (!_news.Exists(n => n.Text == text)) _news.Add((about, text)); }

    /// <summary>Tells that something is not there any more, when others have deleted it.</summary>
    /// <returns>Whether it was somebody else.</returns>
    public bool TellGone(string? id)
    {
        if (id == null || !_deleted.TryGetValue(id, out var gone) && !_deleted.TryGetValue($"{_file.Id}-0_{id}", out gone)) return false;
        Tell($"{gone.Name} no longer exists. {Has(gone.By)} deleted it.");
        return true;
    }

    private string NameOf(XElement e) => _file.Tracing.NameOf(e);

    public IReadOnlyList<string> TakeNews()
    {
        List<string> all = _refusal != null ? [_refusal] : [.. _news.Select(n => n.Text)];
        _refusal = null;
        _news.Clear();
        return all;
    }

    // ------------------------------------------------------------ what stands for what

    public void SetFile(string name, byte[]? data) => _file.SetFile(name, data);

    private bool IsLive(XElement e) => e.Document is { } d && _file.IsCurrent(d);

    /// <summary>What stands for an element now: itself, or what is there in its place when it was taken out. A thing with an identifier has nothing in its place.</summary>
    /// <param name="make">Whether it is made when there is none.</param>
    public XElement? At(XElement e, bool make = false)
    {
        if (e.Document is { } d) return _file.IsCurrent(d) ? e : _file.InCurrent(e);
        if (ProjectParts.HomeOf(e) is not { } home || ProjectParts.KeyOf(e, home) == null || At(home, make) is not { } around) return null;
        if (ProjectParts.Find(around, e) is { } same) return same;
        if (!make) return null;
        var made = ProjectParts.IsEmpty(e, home) ? e : new XElement(e.Name, e.Attributes().Where(a => ProjectParts.IsKey(e, home, a.Name)));
        Insert(around, made, null);
        return made;
    }

    /// <summary>Something that had to go because a thing was gone that it names: a device out of a room, or a link.</summary>
    /// <param name="Id">The thing.</param>
    /// <param name="Of">What had named it.</param>
    /// <param name="Around">Where that was, when it had to go as a whole.</param>
    /// <param name="Links">All links that a group object had before.</param>
    public sealed record Parting(string Id, XElement Of, XElement? Around, List<string> Links);

    private readonly List<Parting> _partings = [];
    private int _partedIn;

    /// <summary>What had to go in the present step. Several steps may be turned in one, and what is gone after the first of them may be there again after the last.</summary>
    public List<Parting> Partings
    {
        get
        {
            if (_partedIn != _history.Number) (_partedIn, _) = (_history.Number, _partings.RemoveAll(_ => true));
            return _partings;
        }
    }

    public void Insert(XElement to, XElement part, XNode? next)
    {
        _history.Loosen(part);
        if (next?.Parent == to) next.AddBeforeSelf(part); else ProjectParts.Place(to, part);
    }

    /// <summary>Everything that says where a device is, among the rooms and among the trades.</summary>
    public static IEnumerable<XElement> Places(KnxProject file) =>
        file.Data.Elements(file.Ns + "Installations").Elements().Elements().Where(e => e.Name.LocalName is "Locations" or "Buildings" or "Trades").Descendants(file.Ns + "DeviceInstanceRef");

    /// <summary>The device, and whether it is about a trade. A device is in one room and in one trade.</summary>
    public static (string Device, bool IsTrade) PlaceOf(XElement name) => PlaceOf(name, name.Parent!);
    public static (string Device, bool IsTrade) PlaceOf(XElement name, XElement around) => (ProjectParts.Short((string?)name.Attribute("RefId") ?? ""), around.Name.LocalName == "Trade");

    // ------------------------------------------------------------ turning a step

    /// <summary>Takes back what is not the last step here.</summary>
    /// <param name="wanted">What is taken back together.</param>
    /// <param name="former">All that was done. What of it was taken back before goes too as far as it shows again now.</param>
    /// <param name="isPart">These are only some of its values. What had followed from them has to be worked out anew.</param>
    /// <param name="begin">Told before each of them. It gives the way back.</param>
    /// <returns>What is gone by it, and what counts again.</returns>
    public Taken TakeBack(IReadOnlyList<Done> wanted, IEnumerable<Done> former, bool isPart, Func<Done, IReadOnlyList<HistoryEdit>> begin)
    {
        // What is done on the way back is nobody's work.
        HashSet<int> together = [.. wanted.Select(d => d.Number), _history.Number];
        var newest = wanted.Max(d => d.Number);
        List<Done> all = isPart ? [.. wanted] : [.. wanted.Concat(former.Where(d => d.Number < newest && !together.Contains(d.Number))).OrderByDescending(d => d.Number)];
        // What is turned now. Several go together when something has its place only with the next one.
        var (rounds, some, isWhole, shown) = (new List<IReadOnlyList<HistoryEdit>>(), new List<Done>(), true, new Shown(this));
        Dictionary<int, bool>? before = null;
        _turned.Clear();
        Begin();
        try
        {
            for (var i = 0; i < all.Count && !IsRefused; i++)
            {
                var isWanted = together.Contains(all[i].Number);
                // Somebody else was faster, or it was taken back before.
                if (!isPart && IsGone(all[i].Number))
                {
                    _back = (all[i], together);
                    var isAlone = rounds.Count == 0;
                    foreach (var r in rounds) shown.Add(r);
                    if (shown.Of(all[i], isWanted) is not { Count: > 0 } rest) continue;
                    begin(all[i]);
                    foreach (var e in rest) (e.IsQuiet, e.IsRest) = (false, true);
                    rounds.AddRange(Rounds(rest));
                    if (isAlone) InRounds(rounds, [], false, Turn);
                    continue;
                }
                if (!isWanted) continue;
                _back = (all[i], together);
                some.Add(all[i]);
                rounds.AddRange(Rounds(begin(all[i])));
                var isDone = InRounds(rounds, Following(i + 1), true, Turn);
                isWhole &= IsWhole;
                if (!isDone) before ??= new(_turned);
                Count(isDone);
            }
            // The next one was not to be turned after all.
            if (rounds.Count > 0 && !IsRefused) { InRounds(rounds, [], false, Turn); isWhole &= IsWhole; Count(true); }
            return new([.. _turned.Where(t => t.Value).Select(t => t.Key)], [.. _turned.Where(t => !t.Value).Select(t => t.Key)]);
        }
        finally { _back = null; _turned.Clear(); }

        int Turn(IReadOnlyList<HistoryEdit> way, int most) => new Turn(this, way, true, _back!.Value.What.Clock, isPart).Run(most);

        // What it had taken back itself counts again from here on. An older one of them has to leave what that needs.
        void Count(bool isDone)
        {
            if (isPart) { some.Clear(); return; }
            if (isDone && before != null) { _turned.Clear(); foreach (var (n, isGone) in before) _turned[n] = isGone; before = null; }
            foreach (var d in some) Turned(_turned, d, isWhole || !isDone);
            if (isDone) { some.Clear(); isWhole = true; }
        }

        IEnumerable<HistoryEdit> Following(int next)
        {
            var turned = new Dictionary<int, bool>(_turned);
            foreach (var d in some) Turned(turned, d, true);
            foreach (var d in all.Skip(next))
            {
                if (!together.Contains(d.Number) || !isPart && (turned.TryGetValue(d.Number, out var isGone) ? isGone : _gone.Contains(d.Number))) continue;
                Turned(turned, d, true);
                foreach (var e in d.Edits.Reverse()) yield return e.Reversed;
            }
        }

        static void Turned(Dictionary<int, bool> turned, Done d, bool isWhole)
        {
            foreach (var n in d.Taken.Back) turned[n] = false;
            if (isWhole) foreach (var n in d.Taken.Again.Append(d.Number)) turned[n] = true;
        }
    }

    /// <summary>
    /// What has become another in a step that takes something back. Something that was taken back before may show again by
    /// that: a value that had been covered by a later one, or a thing that was not there then.
    /// </summary>
    private sealed class Shown(Meeting own)
    {
        /// <summary>The values, links and places, see <see cref="SpotOf(XElement, XElement?)"/>.</summary>
        private readonly HashSet<object> _spots = [];
        /// <summary>What was taken out, and what has come from nowhere, with all that is in it.</summary>
        private readonly HashSet<XElement> _out = [], _came = [];
        private int _seen;

        public void Add(IEnumerable<HistoryEdit> all)
        {
            foreach (var edit in all)
                switch (edit)
                {
                    case ValueEdit { Name.LocalName: "Links" } v: foreach (var id in ObjectLinks.Between(v.From, v.To)) _spots.Add(SpotOfLink(v.Of, id)); break;
                    case ValueEdit v: _spots.Add(SpotOf(v.Of, v.Name.LocalName)); break;
                    case PartEdit { Part: XElement e } p:
                        _spots.Add(SpotOf(e, p.Around));
                        if (ProjectParts.IsThing(e)) { if (!p.HasCome) _out.Add(e); else if (!_out.Remove(e)) _came.Add(e); }
                        else if (p.HasCome && ProjectParts.KeyOf(e, p.Around) != null) _came.Add(e);
                        break;
                }
        }

        /// <summary>The way back from something, as far as it shows again. Nobody else may have worked on just that since.</summary>
        /// <param name="isWanted">It shall be taken back now too. Otherwise nothing goes away that has come just now.</param>
        public List<HistoryEdit> Of(Done done, bool isWanted)
        {
            var recent = own._history.Recent;
            Add(recent.Skip(_seen));
            _seen = recent.Count;
            var ways = done.Edits.OfType<PartEdit>().Where(p => p.Part is XElement e && Turn.KeyOf(e, p.Around) != null).ToLookup(p => Turn.KeyOf((XElement)p.Part, p.Around)!);
            return [.. done.Edits.Reverse().Select(Back).OfType<HistoryEdit>()];

            HistoryEdit? Back(HistoryEdit edit) => edit switch
            {
                // It is worked out anew from the parameters.
                PartEdit { Part: XElement { Name.LocalName: ProjectParts.Tree } } => null,
                ValueEdit { Name.LocalName: "Links" } v => own.At(v.Of) is { } of ? Links(v, of) : null,
                ValueEdit v when !Turn.IsBook(v) => Value(v),
                PartEdit { Part: XElement e } p when Turn.KeyOf(e, p.Around) is { } key => SpotOf(e, p.Around) is var spot && (isWanted || !ways[key].First().HasCome) && IsFree(spot)
                    && (IsNew(spot) || ways[key].Any(w => IsIn(w.Around))) ? p.Reversed : null,
                PartEdit { Part: XElement e } p when Turn.RecordOf(p, e) == null => There(p.Around) is { } to && SpotOf(e, p.Around) is var spot && (IsIn(to) || IsNew(spot))
                    && (ProjectParts.IsHolder(e) || IsFree(spot)) ? p.Reversed : null,
                _ => null,
            };

            HistoryEdit? Value(ValueEdit v)
            {
                // A parameter is not there while it has its usual value.
                var now = own.At(v.Of);
                if ((now ?? (v.Of.Name.LocalName == Parameter ? There(ProjectParts.HomeOf(v.Of)) : null)) is not { } of) return null;
                var spot = SpotOf(now ?? v.Of, v.Name.LocalName);
                return (IsIn(of) || IsNew(spot)) && IsFree(spot) && (ProjectParts.IsThing(of) || ProjectParts.IsHolder(of) || IsFree(SpotOf(of))) ? v.Reversed : null;
            }

            // What only holds others is not there when there is nothing in it.
            XElement? There(XElement? around)
            {
                for (var e = around; e != null; e = ProjectParts.HomeOf(e)) if (own.At(e) is { } now) return now; else if (!ProjectParts.IsHolder(e)) break;
                return null;
            }

            // Only some of the links may show again.
            HistoryEdit? Links(ValueEdit v, XElement of)
            {
                var all = ObjectLinks.Between(v.From, v.To).ToList();
                var some = all.Where(id => SpotOfLink(of, id) is var spot && (IsIn(of) || IsNew(spot)) && IsFree(spot)).ToHashSet();
                if (some.Count == 0 || some.Count == all.Count) return some.Count == 0 ? null : v.Reversed;
                var (from, to) = (ObjectLinks.Split(v.From), ObjectLinks.Split(v.To));
                return new ValueEdit(v.Of, v.Name, v.To, string.Join(' ', from.Where(id => to.Contains(id) || some.Contains(id)).Concat(to.Where(id => !from.Contains(id) && !some.Contains(id))))) { Round = v.Round };
            }

            bool IsFree(object spot) => own.IsFree(spot, done.Clock);
            // It has become another now. Or it was covered when the step was taken back, and shows since something else has uncovered it.
            bool IsNew(object spot) => _spots.Contains(spot) || isWanted && own.TakerOf(done.Number) is { } taker && !(own._spots.TryGetValue(spot, out var each) && each.Exists(t => t.Number == taker.Number));
        }

        private bool IsIn(XElement e) => own.IsLive(e) && e.AncestorsAndSelf().Any(_came.Contains);
    }

    /// <summary>Some things are turned now, one after the other. What was before does not matter to them.</summary>
    public void Begin() => _instead.Clear();

    private static List<IReadOnlyList<HistoryEdit>> Rounds(IReadOnlyList<HistoryEdit> all)
    {
        if (all.All(e => e.Round == all[0].Round)) return all.Count == 0 ? [] : [all];
        var rounds = new List<IReadOnlyList<HistoryEdit>>();
        for (int start = 0, end; start < all.Count; start = end)
        {
            for (end = start + 1; end < all.Count && all[end].Round == all[start].Round;) end++;
            rounds.Add([.. all.Skip(start).Take(end - start)]);
        }
        return rounds;
    }

    /// <summary>What was done in several rounds is turned in as many. In between each thing is where it was then, and whatever counts for one counts there.</summary>
    /// <param name="rounds">What is to be done. What was done is taken out.</param>
    /// <param name="ahead">What follows after all of it.</param>
    /// <param name="canWait">What cannot be done alone may be left, to be done together with that.</param>
    /// <param name="turn">Does a round. It tells how much of what follows has to be done together with it, and has done nothing then. So much of it can be.</param>
    /// <returns>Whether all is done.</returns>
    private bool InRounds(List<IReadOnlyList<HistoryEdit>> rounds, IEnumerable<HistoryEdit> ahead, bool canWait, Func<IReadOnlyList<HistoryEdit>, int, int> turn)
    {
        var (isWhole, isDone, left) = (true, true, rounds.Sum(r => r.Count));
        while (rounds.Count > 0 && isDone && !IsRefused)
        {
            (IsWhole, _ahead) = (true, rounds.Skip(1).SelectMany(r => r).Concat(ahead));
            _history.BeginRound();
            var next = left - rounds[0].Count;
            var more = turn(rounds[0], canWait ? int.MaxValue : next);
            if (more > next) isDone = false;
            else if (more > 0)
            {
                var together = rounds[0].ToList();
                var count = 1;
                for (; more > 0; count++) { together.AddRange(rounds[count]); more -= rounds[count].Count; }
                rounds.RemoveRange(1, count - 1);
                rounds[0] = together;
            }
            else
            {
                rounds.RemoveAt(0);
                (left, isWhole) = (next, isWhole && IsWhole);
            }
        }
        (IsWhole, _ahead) = (isWhole, []);
        return isDone;
    }

    /// <param name="wanted">What is to be done, one after the other.</param>
    /// <param name="isUndo">A step is taken back.</param>
    /// <param name="since">When the step began.</param>
    /// <param name="ahead">What is done after it, when several steps are turned at once.</param>
    public void Do(IReadOnlyList<HistoryEdit> wanted, bool isUndo, long since, IEnumerable<HistoryEdit>? ahead = null) => InRounds(Rounds(wanted), ahead ?? [], false, (way, most) =>
    {
        if (_last > since)
        {
            var more = new Turn(this, way, isUndo, since).Run(most);
            // What comes out of that may be other than it was, also for a step that is done again after this one and began when the others were through.
            if (more == 0 && ahead != null) _last = ++_history.Clock;
            return more;
        }
        // Nobody else has done anything since then, so all is as it was.
        foreach (var e in way)
        {
            _history.Begin(e);
            if (!Products(e, isUndo)) _history.Exactly(e);
        }
        return 0;
    });

    /// <summary>Gives something another number than it should have, because that one is taken.</summary>
    public void Give(XElement e, XName name, string given)
    {
        var now = (string?)e.Attribute(name);
        if (now == given) return;
        _instead[(e, name)] = (_instead.TryGetValue((e, name), out var i) && i.Given == now ? i.Wanted : now, given);
        e.SetAttributeValue(name, given);
    }

    /// <summary>Tells what has become of a number. That is of no interest when the thing goes on to another one.</summary>
    public void TellNumber(XElement e, string text) => Tell(text, e);

    /// <summary>Whether something has a number only because this one was taken.</summary>
    private bool IsInstead(XElement e, XName name, string? wanted, string? now)
    {
        if (!_instead.TryGetValue((e, name), out var i) || i.Given != now || i.Wanted != wanted) return false;
        _news.RemoveAll(n => n.About == e);
        return true;
    }

    /// <summary>Products are only added to a project that several people work in. What one of them has brought in may be in use elsewhere.</summary>
    private bool Products(HistoryEdit edit, bool isUndo)
    {
        switch (edit)
        {
            case FileEdit f when KnxProject.IsOfProducts(f.Name):
                if (!isUndo && f.To is { } data) _file.Bring(f.Name, data);
                return true;
            case PartEdit p when ProjectParts.IsOfProducts(p.Around):
                if (isUndo || p is not { HasCome: true, Part: XElement e } || At(p.Around) is not { } to) return true;
                if (ProjectParts.Find(to, e) is { } same) KnxProject.Join(same, e); else Insert(to, e.Parent == null ? e : new(e), p.Next);
                return true;
            case ValueEdit v when ProjectParts.IsOfProducts(v.Of):
                if (!isUndo && v.To != null) At(v.Of)?.SetAttributeValue(v.Name, v.To);
                return true;
            default: return false;
        }
    }

    /// <summary>
    /// Where something is taken from in a step, and where it comes to. The places between do not matter: it stays where it is
    /// until it goes to the last one. But what is done to it on the way does matter.
    /// </summary>
    private sealed class Way(XElement part, XElement? from, int first, bool isName)
    {
        public XElement Part = part;
        public XElement? From = from;
        /// <summary>Where it has come from nowhere.</summary>
        public XElement? Came;
        public XElement? To;
        public XNode? Next;
        public int First = first, Last;
        /// <summary>It is no thing itself, and only says that a device is in a room or in a trade.</summary>
        public readonly bool IsName = isName;
        public bool IsLeaving => From != null && To == null;
        /// <summary>It is left where it is.</summary>
        public bool Stays;
        /// <summary>Several steps are turned together, and somebody else has moved it between two of them. It goes no further than that.</summary>
        public bool IsBroken;
        /// <summary>It was taken from where it was, and it has come to where it goes.</summary>
        public bool HasLeft, IsOver;
        /// <summary>What has to wait for it, because it is not there now.</summary>
        public readonly List<int> Later = [];
        public bool? CanCome;
        public bool IsDecided;
        /// <summary>It goes away later in any case, so it does not matter that it has no place now.</summary>
        public bool IsPassing;
        /// <summary>What was in it and goes on from there. It comes by itself, for this one has no place.</summary>
        public readonly List<Way> Saved = [];
    }

    /// <summary>The links of a group object in older files, where each is an element. All of them are written anew when one changes.</summary>
    private sealed class OldLinks(XElement record)
    {
        public readonly XElement Record = record;
        public readonly List<XElement> From = [], To = [];
        public int Last;
    }

    private sealed class Turn(Meeting own, IReadOnlyList<HistoryEdit> wanted, bool isUndo, long since, bool isPart = false)
    {
        private readonly KnxProject _file = own._file;
        private readonly History _history = own._history;
        private readonly Dictionary<object, Way> _ways = [];
        private readonly Dictionary<XElement, OldLinks> _links = [];
        /// <summary>What comes back or is new, by the short identifier.</summary>
        private readonly HashSet<string> _coming = [];
        /// <summary>Devices that the step leaves alone, and those of which it leaves alone what belongs to their program.</summary>
        private readonly HashSet<XElement> _closed = [], _others = [];
        /// <summary>Devices whose parameters are put together from those of several people.</summary>
        private readonly HashSet<XElement> _mixed = [];
        /// <summary>What says nothing yet, and shall come with the first thing in it.</summary>
        private readonly HashSet<XElement> _empty = [];
        /// <summary>Devices that the step wants to change, and those that it has changed.</summary>
        private readonly HashSet<XElement> _tried = [], _done = [];
        /// <summary>What has another number or another place now. The devices in it, or linked with it, still have the old number.</summary>
        private readonly HashSet<XElement> _renumbered = [];
        private readonly List<ValueEdit> _marks = [];
        private readonly List<FileEdit> _files = [];
        /// <summary>Something was done, and there was something to do besides the marks.</summary>
        private bool _isAny, _isMore;
        private ILookup<(string, bool), XElement>? _names;

        /// <param name="most">So much of what follows may be done together with it.</param>
        /// <returns>So much of it has to be. Nothing is done then.</returns>
        public int Run(int most)
        {
            var start = _history.Recent.Count;
            Look();
            Place();
            if (Needed(most) is > 0 and var more) return more;
            Decide();
            if (own.IsRefused) return 0;
            for (var i = 0; i < wanted.Count; i++) Do(i);
            foreach (var edit in wanted) if (edit is PartEdit { HasCome: false, Was: not null } p) p.Return();
            // Two of them wait for each other: a house comes back with a floor in it, and shall be in that floor. Better nothing than a half.
            if (_ways.Values.FirstOrDefault(w => w.Later.Count > 0) is { } stuck) { own.Refuse(NoWay(stuck)); return 0; }
            foreach (var f in _files) { _history.Begin(f); var before = _history.Count; File(f); _isAny |= _history.Count > before; }
            foreach (var v in _marks) if (_isAny || !_isMore) Mark(v);
            if (own.IsRefused) return 0;
            _history.BeginRepairs();
            new Repairs(_file, own, isUndo).Do([.. _history.Recent.Skip(start)], _mixed);
            return 0;
        }

        private void Do(int i)
        {
            var edit = wanted[i];
            if (Awaited(i, edit) is { } first) { first.Later.Add(i); return; }
            var (before, way) = (_history.Count, WayOf(edit));
            // What is noted of a device has to be there before it goes.
            if (_isAny && way is { IsLeaving: true, Stays: false } && _marks.Count > 0)
                foreach (var v in _marks.Where(v => v.Of.AncestorsAndSelf().Contains(way.Part)).ToList()) { Mark(v); _marks.Remove(v); }
            _history.Begin(edit);
            if (IsBook(edit)) { _marks.Add((ValueEdit)edit); return; }
            Do(i, edit);
            _isMore = true;
            var isDone = _history.Count > before;
            _isAny |= isDone;
            if (DeviceOf(edit) is { } device) { _tried.Add(device); if (isDone) _done.Add(device); }
            else if (isDone && edit is ValueEdit { Name.LocalName: "Address", Of: var of } && own.At(of) is { } other) _renumbered.Add(other);
            else if (isDone && edit is PartEdit { Part: XElement { Name.LocalName: "Line" or "Segment" } part }) _renumbered.Add(part);
            if (way?.Last != i) return;
            way.IsOver = true;
            var all = way.Later.ToList();
            way.Later.Clear();
            foreach (var later in all) Do(later);
        }

        /// <summary>What has to come first, when an edit is about something that is not there now, and that the step brings later.</summary>
        private Way? Awaited(int i, HistoryEdit edit)
        {
            if (WayOf(edit) is { } w)
            {
                var first = i != w.Last || w.Stays ? null : (w.HasLeft ? null : On(w.IsName ? w.From : w.Part.Parent)) ?? On(w.To) ?? In(w);
                // That comes together with it.
                return first != null && w.Saved.Contains(first) ? null : first;
            }
            return IsBook(edit) ? null : On(edit switch { ValueEdit v => v.Of, TextEdit t => t.Of.Parent, PartEdit p => p.Around, _ => null });

            // The place is in what shall go there, and goes out of it later.
            Way? In(Way w)
            {
                if (w.IsName || w.To?.Ancestors().Contains(w.Part) != true) return null;
                return w.To.AncestorsAndSelf().TakeWhile(e => e != w.Part).Select(e => _ways.GetValueOrDefault(e)).FirstOrDefault(v => v is { IsOver: false, Stays: false, To: not null });
            }

            // Whether a place is on its way itself.
            Way? On(XElement? place)
            {
                for (var e = place; e != null && !own.IsLive(e); e = ProjectParts.HomeOf(e)) if (_ways.TryGetValue(e, out var way) && way is { IsOver: false, Stays: false, To: not null }) return way;
                return null;
            }
        }

        private string NoWay(Way w) => $"{own.NameOf(w.Part)} cannot be moved to its location.";

        private Way? WayOf(HistoryEdit edit) => edit is PartEdit { Part: XElement e } p && RecordOf(p, e) == null && KeyOf(e, p.Around) is { } key ? _ways.GetValueOrDefault(key) : null;

        /// <summary>Something stays that should have gone, or the other way round.</summary>
        private void Leave(bool isOnlyMissing)
        {
            // When what it was done to is not there any more, nothing is left of the step either.
            if (!isOnlyMissing || !isUndo) own.IsWhole = false;
        }

        /// <summary>Whether nobody has set or moved just this since the step that is taken back. When it is the same as then because somebody wants it so, it stays.</summary>
        private bool IsFree(object spot) => !isUndo || own.IsFree(spot, since);

        /// <summary>What only keeps book of a device: when it was changed, and what was loaded into it.</summary>
        public static bool IsBook(HistoryEdit e) => e is ValueEdit { Name.LocalName: var name } v && (name == "LastModified" || v.Of.Name.LocalName == Device && Marks.Contains(name));

        private void Do(int i, HistoryEdit edit)
        {
            if (own.Products(edit, isUndo)) return;
            switch (edit)
            {
                case ForeignEdit: _history.Exactly(edit); break;
                // What an app keeps with a device lies in a file that goes with its element.
                case FileEdit f: _files.Add(f); break;
                case ValueEdit v: Value(v); break;
                case TextEdit t when t.Of.Parent is { } around && own.IsLive(around): if (!isUndo || t.Of.Value == t.From) t.Of.Value = t.To; break;
                case PartEdit { Part: XText t } p: Text(p, t); break;
                case PartEdit { Part: XElement e } p:
                    if (RecordOf(p, e) is { } record) { if (_links.TryGetValue(record, out var l) && l.Last == i) Link(l); }
                    else if (KeyOf(e, p.Around) is { } key) Go(_ways[key], i);
                    else Part(p, e);
                    break;
            }
        }

        // ------------------------------------------------------------ what the step is about

        public static object? KeyOf(XElement e, XElement around) => ProjectParts.IsThing(e) ? e : e.Name.LocalName == "DeviceInstanceRef" ? PlaceOf(e, around) : null;

        public static XElement? RecordOf(PartEdit p, XElement e) => e.Name.LocalName == "Connectors" ? p.Around.Name.LocalName == "ComObjectInstanceRef" ? p.Around : null
            : p.Around.Name.LocalName == "Connectors" && ProjectParts.HomeOf(p.Around) is { Name.LocalName: "ComObjectInstanceRef" } record ? record : null;

        private static XElement? DeviceOf(HistoryEdit edit)
        {
            for (var e = edit switch { ValueEdit v => v.Of, PartEdit { Part: XElement { Name.LocalName: Device } d } => d, PartEdit p => p.Around, _ => null }; e != null; e = ProjectParts.HomeOf(e)) if (e.Name.LocalName == Device) return e;
            return null;
        }

        private void Look()
        {
            for (var i = 0; i < wanted.Count; i++)
            {
                if (wanted[i] is not PartEdit { Part: XElement e } p || ProjectParts.IsOfProducts(p.Around)) continue;
                if (RecordOf(p, e) is { } record)
                {
                    if (!_links.TryGetValue(record, out var l)) _links[record] = l = new(record);
                    l.Last = i;
                    // The element around them comes and goes empty, or with all of them.
                    var isAll = e.Name.LocalName == "Connectors";
                    foreach (var link in isAll ? (p.Copy ?? e).Elements() : [e])
                        if (!p.HasCome) { if (!l.To.Remove(link)) l.From.Add(link); }
                        else if (p.Next is XElement next && l.To.IndexOf(next) is var at and >= 0) l.To.Insert(at, link);
                        else if (link.Name.LocalName == "Send") l.To.Insert(0, link);
                        else l.To.Add(link);
                }
                else if (KeyOf(e, p.Around) is { } key)
                {
                    if (!_ways.TryGetValue(key, out var w)) _ways[key] = w = new(e, p.HasCome ? null : p.Around, i, key != e) { Came = p.HasCome ? p.Around : null, HasLeft = p.HasCome };
                    else if (w.IsBroken |= !p.HasCome && w.To != p.Around) continue;
                    (w.To, w.Next, w.Last) = (p.HasCome ? p.Around : null, p.Next, i);
                    if (p.HasCome) w.Part = e;
                }
            }
        }

        /// <summary>Finds the place that each thing comes to.</summary>
        private void Place()
        {
            // What goes into something that is there only for a moment goes with it.
            while (_ways.Values.Where(w => w.To != null && Within(w.To) is { From: null, To: null }).ToList() is { Count: > 0 } more) foreach (var w in more) w.To = null;
            foreach (var w in _ways.Values.Where(w => w.To != null).ToList()) if (!CanCome(w) && w is { From: null, IsName: false } && !own.IsLive(w.Part) && Save(w, w.Part)) CanCome(w);
        }

        /// <summary>How much of what follows has to be done together with this. Something has no place now, but goes on to one that is not there yet.</summary>
        private int Needed(int most)
        {
            var without = _ways.Where(w => w.Value is { To: not null, IsPassing: false, IsBroken: false } v && !CanCome(v)).ToDictionary(w => w.Key, w => w.Value.To!);
            if (most == 0 || without.Count == 0) return 0;
            var (count, needed, places) = (0, 0, new Dictionary<XElement, XElement?>());
            foreach (var edit in own._ahead)
            {
                if (++count > most) break;
                if (edit is not PartEdit { Part: XElement e } p || KeyOf(e, p.Around) is not { } key) continue;
                if (key == e) places[e] = p.HasCome ? p.Around : null;
                if (!p.HasCome) continue;
                // It goes on to another place, or its place comes itself.
                if (without.ContainsKey(key)) without[key] = p.Around;
                foreach (var (k, to) in without) if (WillBe(to)) { without.Remove(k); needed = count; }
            }
            return needed;

            bool WillBe(XElement place)
            {
                var e = place;
                for (var n = 0; e != null; n++)
                {
                    // Two of them are in each other.
                    if (n > 1000) return false;
                    if (ProjectParts.IsThing(e))
                    {
                        if (places.TryGetValue(e, out var around)) { if (around == null) return false; e = around; continue; }
                        if (own.IsLive(e)) return true;
                        if (_ways.TryGetValue(e, out var w)) return w.To != null && CanCome(w);
                        if (e.Parent == null) return false;
                    }
                    e = ProjectParts.HomeOf(e);
                }
                return true;
            }
        }

        private void Decide()
        {
            foreach (var edit in wanted) if (DeviceOf(edit) is { } device && own.IsLive(device)) Decide(device, edit);
            Leave();
            var things = _ways.Values.Where(w => w is { IsName: false, To: not null }).ToList();
            foreach (var w in things) Decide(w);
            foreach (var w in things.SelectMany(w => w.Saved).Where(w => !w.IsName).ToList()) Decide(w);
            // The place that it should have left has to stay with it.
            foreach (var w in things)
                if (w is { Stays: true, From: not null } && own.IsLive(w.Part) && Keep(w.Part, false).FindLast(w.Part.Ancestors().Contains) is { } place)
                    own.Tell($"{own.NameOf(place)} is not deleted, it contains {own.NameOf(w.Part)}.");
            foreach (var w in things.Concat(things.SelectMany(w => w.Saved))) if (w is { Stays: false, From: null }) foreach (var d in w.Part.DescendantsAndSelf()) if (IdOf(d) is { } id) _coming.Add(ProjectParts.Short(id));
            foreach (var w in _ways.Values) if (w.IsName) DecideName(w);
        }

        /// <summary>With another program the parameters and the group objects of a device mean something else.</summary>
        private void Decide(XElement device, HistoryEdit edit)
        {
            if (edit is ValueEdit { Name.LocalName: "Hardware2ProgramRefId" or "ProductRefId" } v && v.Of == device && v.From != v.To && own.TouchedBy(device, since) is { } by)
            {
                Leave(false);
                if (_closed.Add(device)) own.Tell($"{own.NameOf(device)} keeps its application program. {Has(by)} edited it since.");
            }
            else if (own.TouchedBy(device, Program, since) is { } other)
            {
                Leave(false);
                if (_others.Add(device)) own.Tell($"{own.NameOf(device)} has a different application program. {Has(other)} changed it.");
            }
        }

        /// <summary>What others have worked on stays, with all that it needs.</summary>
        private void Leave()
        {
            var touched = new Dictionary<XElement, string>();
            foreach (var w in _ways.Values) if (w is { IsName: false, IsLeaving: true } && own.IsLive(w.Part) && own.TouchedBy(w.Part, since) is { } by) touched[w.Part] = by;
            // A line that stays for one of its devices need not be told.
            foreach (var (e, by) in touched) if (!touched.Keys.Any(o => o != e && o.Ancestors().Contains(e))) own.Tell($"{own.NameOf(e)} is not deleted. {Has(by)} edited it since.");
            foreach (var e in touched.Keys) Keep(e, true);
        }

        /// <summary>Keeps something that should go, or only that which something is in, with all that this needs.</summary>
        /// <returns>What stays because of it, from the inside out.</returns>
        private List<XElement> Keep(XElement what, bool isItself)
        {
            var (kept, queue) = (new List<XElement>(), new Queue<XElement>());
            void Stay(IEnumerable<XElement> those)
            {
                foreach (var e in those)
                {
                    if (!_ways.TryGetValue(e, out var w)) continue;
                    // It goes somewhere else itself, with all that is in it.
                    if (w is { To: not null, Stays: false }) return;
                    if (!w.IsLeaving || w.Stays) continue;
                    w.Stays = true;
                    Leave(false);
                    kept.Add(e);
                    queue.Enqueue(e);
                }
            }
            Stay(isItself ? what.AncestorsAndSelf() : what.Ancestors());
            while (queue.TryDequeue(out var s)) foreach (var n in ProjectParts.AllNamed(s).Distinct()) if (_file.Find(n) is { } named) Stay(named.AncestorsAndSelf());
            return kept;
        }

        /// <summary>What something is in when the step is done, from the inside out, and itself first.</summary>
        private IEnumerable<XElement> Up(XElement? e)
        {
            // Two that shall be in each other would never end.
            for (var n = 0; e != null && n < 1000; n++)
            {
                yield return e;
                e = _ways.TryGetValue(e, out var w) && w is { To: { } to, Stays: false } ? to : ProjectParts.HomeOf(e);
            }
        }

        private void Decide(Way w)
        {
            if (w.IsDecided) return;
            w.IsDecided = true;
            // First of all what it is in, and what it comes to, for that may not come back.
            foreach (var place in new[] { w.Part.Parent, w.To })
                for (var e = place; e != null; e = ProjectParts.HomeOf(e)) if (_ways.TryGetValue(e, out var around) && around is { IsName: false, To: not null }) Decide(around);
            if (IsLeft(w.To!)) w.CanCome = null;
            // What the step brings may have something in it that goes on from there.
            var (isHere, isIn) = (own.IsLive(w.Part), w.From != null && IsComing(w.Part.Parent));
            // Also when that has no place itself, or does not stay.
            if (w.From != null && !isHere && !isIn && IsWithout(w.Part.Parent)) (w.From, w.Came, w.HasLeft) = (null, w.To, true);
            if (w.From == null)
            {
                // Somebody else has brought it already. When it is where it had come to first, it goes on from there.
                if (isHere)
                {
                    if (w.To == w.Came || w.Part.Parent is not { } first || own.At(w.Came!) != first || !CanCome(w) || Up(w.To).Contains(w.Part)) w.Stays = true;
                    else (w.From, w.HasLeft) = (first, false);
                }
                else if (isUndo && own.TakenOutBy(w.Part, since) is { } by) { w.Stays = true; own.Tell($"{own.NameOf(w.Part)} is not restored. {Has(by)} deleted it since."); }
                else if (!CanCome(w) && !(Save(w, w.Part) && CanCome(w))) { w.Stays = true; if (!w.IsPassing) { Leave(false); TellPlace(w); } }
                else
                    foreach (var d in w.Part.DescendantsAndSelf())
                    {
                        if (IdOf(d) is not { } id || _file.Find(id) is not { } other || other == d || _file.CameTwice(id)) continue;
                        if (_ways.TryGetValue(other, out var old) && old.IsLeaving) { w.Stays |= old.Stays; continue; }
                        own.Refuse($"The identifier {id} is already in use.");
                        return;
                    }
            }
            else if (!isHere && !isIn) { w.Stays = true; Leave(true); Miss(w.Part); }
            else if (isUndo && (isIn ? w.From : own.At(w.From)) != w.Part.Parent || !isIn && !IsFree(SpotOf(w.Part)))
            {
                w.Stays = true;
                // It may be where it should go. A place in between was not there any more, or somebody else has put it there.
                if (own.At(w.To!) != w.Part.Parent) own.Tell($"{own.NameOf(w.Part)} is not moved.{(own.TouchedBy(w.Part, since) is { } by ? $" {Has(by)} moved it since." : "")}");
            }
            // Somebody has put the place into what should go there.
            else if (!CanCome(w) || Up(w.To).Contains(w.Part)) { w.Stays = true; if (!w.IsPassing) { Leave(false); TellPlace(w); } }
        }

        /// <summary>What has no place does not come, but what was in it may go on from there to a place that is there. It may even go into that itself then.</summary>
        /// <returns>Whether there was something.</returns>
        private bool Save(Way w, XElement from)
        {
            foreach (var e in from.Elements())
            {
                var key = KeyOf(e, from);
                if (key != null && _ways.ContainsKey(key)) continue;
                if (key == null || Further(key, out _) is not { } to) { Save(w, e); continue; }
                w.Saved.Add(_ways[key] = new(e, null, w.First, key != e) { Came = to, To = to, Last = w.Last, HasLeft = true });
                w.CanCome = null;
            }
            return w.Saved.Count > 0;
        }

        private void DecideName(Way w)
        {
            var name = (string?)w.Part.Attribute("RefId") ?? "";
            // It was there only for a moment.
            if (w is { From: null, To: null }) return;
            if (w.IsLeaving) { w.Stays = Stays(name) || !IsFree(PlaceOf(w.Part, w.From!)); return; }
            if (IsLeft(w.To!)) w.CanCome = null;
            if (!WillBeThere(name) || !CanCome(w)) { w.Stays = true; if (!w.IsPassing) Leave(!WillBeThere(name)); return; }
            if (!isUndo) return;
            // It goes back only from where the step has put it. When that room is not there any more, the device may be in none.
            var now = NamesOf(w).ToList();
            w.Stays = w.From == null ? now.Count > 0 || own.TakenOutBy(PlaceOf(w.Part, w.Came!), since) != null
                : !IsComing(w.From) && (own.At(w.From) is { } from ? !now.Exists(n => n.Parent == from) || !IsFree(PlaceOf(w.Part, w.From)) : now.Count > 0);
            if (w.Stays && _file.Find(name) is { } device && now is [{ Parent: { } room }, ..] && own.At(w.To!) != room) own.Tell($"{own.NameOf(device)} remains in {own.NameOf(room)}.");
        }

        /// <summary>The elements that name the same device in the rooms or in the trades.</summary>
        private IEnumerable<XElement> NamesOf(Way w)
        {
            _names ??= Places(_file).ToLookup(PlaceOf);
            return _names[PlaceOf(w.Part, w.To ?? w.From!)].Where(own.IsLive);
        }

        /// <summary>Whether something is not there now, and comes with something that the step brings.</summary>
        private bool IsComing(XElement? e) => e != null && !own.IsLive(e) && e.AncestorsAndSelf().Any(a => _ways.TryGetValue(a, out var w) && w is { From: null, To: not null, Stays: false });

        /// <summary>Whether a place will be there when something comes to it.</summary>
        private bool IsThere(XElement place)
        {
            for (var e = place; e != null; e = ProjectParts.HomeOf(e))
            {
                if (!ProjectParts.IsThing(e)) continue;
                if (own.IsLive(e)) return true;
                if (_ways.TryGetValue(e, out var w)) return w is { To: not null, Stays: false } && CanCome(w);
                if (e.Parent == null) return false;
            }
            return true;
        }

        /// <summary>Whether a place, or what it is in, does not come back though the step would bring it.</summary>
        private bool IsLeft(XElement place) => Up(place).Any(e => _ways.TryGetValue(e, out var w) && w is { Stays: true, To: not null } && !own.IsLive(e));

        private bool CanCome(Way w)
        {
            if (w.CanCome is { } known) return known;
            // Should they lie in each other, none of them can.
            w.CanCome = false;
            if (!w.IsName && w.From != null && !own.IsLive(w.Part) && !IsComing(w.Part.Parent) && !IsWithout(w.Part.Parent)) return false;
            // Its place is not there any more. But it goes on from there, and that is where it comes to now.
            if (!IsThere(w.To!) && Further(w.IsName ? PlaceOf(w.Part, w.To!) : w.Part, out w.IsPassing) is { } to) (w.To, w.Next) = (to, null);
            w.CanCome = IsThere(w.To!);
            return w.CanCome.Value;
        }

        /// <summary>The next place that something goes to later, of those that are there.</summary>
        /// <param name="isGone">There is none, and in the end it is gone.</param>
        private XElement? Further(object key, out bool isGone)
        {
            isGone = false;
            foreach (var edit in own._ahead)
            {
                if (edit is not PartEdit { Part: XElement e } p || KeyOf(e, p.Around) is not { } other || !other.Equals(key)) continue;
                isGone = !p.HasCome;
                if (p.HasCome && !(key is XElement self && Up(p.Around).Contains(self)) && IsThere(p.Around)) return p.Around;
            }
            return null;
        }

        /// <summary>The next thing around a place that comes or goes itself.</summary>
        private Way? Within(XElement? place)
        {
            for (var e = place; e != null; e = ProjectParts.HomeOf(e)) if (_ways.TryGetValue(e, out var w)) return w;
            return null;
        }

        /// <summary>Whether something lies in what comes with this step, and that has no place or goes again at once.</summary>
        private bool IsWithout(XElement? e) => e != null && !own.IsLive(e) && e.AncestorsAndSelf().Any(a => _ways.TryGetValue(a, out var w) && w is { From: null } && (w.To == null || !CanCome(w)));

        /// <summary>Whether something that is named somewhere will be there in the end.</summary>
        private bool WillBeThere(string name) => _file.Find(name) is { } e ? !Up(e).Any(a => _ways.TryGetValue(a, out var w) && w is { IsLeaving: true, Stays: false }) : _coming.Contains(ProjectParts.Short(name));

        /// <summary>Whether something should have gone and stays.</summary>
        private bool Stays(string name) => _file.Find(name) is { } e && Up(e).Any(a => _ways.TryGetValue(a, out var w) && w is { IsLeaving: true, Stays: true });

        private void TellPlace(Way w)
        {
            for (var e = w.To; e != null; e = ProjectParts.HomeOf(e)) if (ProjectParts.IsThing(e) && !own.IsLive(e) && own.TellGone(IdOf(e))) break;
            own.Tell(w.From != null ? $"{own.NameOf(w.Part)} is not moved." : $"{own.NameOf(w.Part)} has no location.");
        }

        private void Miss(XElement e)
        {
            for (var t = e; t != null; t = ProjectParts.HomeOf(t)) if (ProjectParts.IsThing(t) && !own.IsLive(t) && own.TellGone(IdOf(t))) return;
        }

        /// <summary>Whether nothing is done in a place.</summary>
        private bool IsClosed(XElement place) =>
            Up(place).Any(e => _closed.Contains(e) || e != place && _others.Contains(e) || _ways.TryGetValue(e, out var w) && w is { IsLeaving: true, Stays: true });

        // ------------------------------------------------------------ things

        private void Go(Way w, int i)
        {
            if (i == w.Last)
                foreach (var s in w.Saved)
                    if (!s.Stays && own.At(s.To!) is { } place && (!s.IsName || _file.Find((string?)s.Part.Attribute("RefId")) != null && !NamesOf(s).Any())) { Come(s, place, null); s.IsOver = true; }
            if (w.Stays) return;
            // It comes from nowhere, and goes on later. What is done to it on the way is done where it was then, if that is still there.
            if (i == w.First && i != w.Last && w is { From: null, To: not null, IsName: false } && w.Came != w.To && own.At(w.Came!) is { } first)
            {
                Come(w, first, null);
                (w.From, w.HasLeft) = (first, false);
            }
            if (i != w.Last) return;
            if (w.To == null) { Depart(w); return; }
            if (own.At(w.To, true) is not { } to) { own.Refuse($"The location of {own.NameOf(w.Part)} no longer exists."); return; }
            if (to.AncestorsAndSelf().Contains(w.Part)) { own.Refuse(NoWay(w)); return; }
            Depart(w);
            // Who comes last has put it there.
            if (w.IsName) foreach (var n in NamesOf(w).ToList()) n.Remove();
            Come(w, to, w.Next);
        }

        private void Come(Way w, XElement to, XNode? next)
        {
            // What has gone with something else has to be in there when that comes back.
            own.Insert(to, w.IsName && w.Part.Parent != null ? new(w.Part) : w.Part, next);
            // A room comes with the names of the devices in it.
            if (!w.IsName && w.Part.Descendants(_file.Ns + "DeviceInstanceRef").Any()) _names = null;
        }

        private void Depart(Way w)
        {
            if (w.HasLeft || w.From == null) return;
            w.HasLeft = true;
            if (w.IsName) { if (own.At(w.From) is { } from) NamesOf(w).FirstOrDefault(n => n.Parent == from)?.Remove(); }
            else if (!own.IsLive(w.Part)) Miss(w.Part);
            else
            {
                // What is in it and goes somewhere else does not go with it.
                if (w.To == null)
                    foreach (var o in _ways.Values)
                        if (o is { HasLeft: false, From: not null, To: not null, Stays: false } && (o.IsName ? o.From : o.Part).Ancestors().Prepend(o.IsName ? o.From : null).Contains(w.Part)) Depart(o);
                w.Part.Remove();
            }
        }

        // ------------------------------------------------------------ values

        private void Value(ValueEdit v)
        {
            var name = v.Name.LocalName;
            if (IsClosed(v.Of)) return;
            if (name == "Links") { Link(v.Of, ObjectLinks.Split(v.From), ObjectLinks.Split(v.To), isUndo); return; }
            // It goes on with the numbers that were given.
            if (name == "LastUsedPuid" && (isUndo || (int?)v.Of.Attribute(v.Name) >= int.Parse(v.To ?? "0", CultureInfo.InvariantCulture))) return;
            if (name == "Address" && _ways.TryGetValue(v.Of, out var w) && w.Stays) return;
            if (IsMixed(v.Of, null, v.IsRest) && name == "IsActive") return;
            if (!ProjectParts.Named(name, v.To).All(WillBeThere)) { Leave(true); return; }
            // What the step brings back comes with its first value. When it is not there, it has none, and one that was another does not come again.
            var isNew = v.To != null && (!isUndo || v.From == null && (isPart || _empty.Contains(v.Of)) && IsFree(SpotOf(v.Of, name)));
            if (own.At(v.Of, isNew) is not { } e) { if (v.To != null) Leave(true); Miss(v.Of); return; }
            if (e != v.Of && ProjectParts.HomeOf(v.Of) is { } home && ProjectParts.IsKey(v.Of, home, v.Name)) return;
            var now = (string?)e.Attribute(v.Name);
            if (now == v.To || isUndo && now != v.From && !own.IsInstead(e, v.Name, v.From, now) || !IsFree(SpotOf(e, name))) return;
            if (isPart && ProjectParts.HomeOf(e) is { Name.LocalName: "ParameterInstanceRefs", Parent: { } device }) _mixed.Add(device);
            Set(e, v.Name, v.To, !isUndo && now != v.From, v.IsOver);
            // Without a value there is nothing to say of a parameter.
            if (v.To != null || e.Name.LocalName != Parameter || e.Parent is not { } all || !ProjectParts.IsEmpty(e, all)) return;
            e.Remove();
            if (!all.HasElements) all.Remove();
        }

        /// <param name="isMet">Somebody else has set another value at the same moment. The last one counts.</param>
        /// <param name="wasOver">That was so already when the others were faster the last time.</param>
        private void Set(XElement e, XName name, string? value, bool isMet, bool wasOver)
        {
            if (isMet) own.Over.Add((e, name));
            _history.SetOver(e, name, value, isMet || wasOver);
        }

        private void Text(PartEdit p, XText t)
        {
            if (IsClosed(p.Around) || own.At(p.Around, p.HasCome) is not { } e || e.HasElements) return;
            if (!p.HasCome) { if (!isUndo || e.Value == t.Value) e.RemoveNodes(); }
            else if (e.Value != t.Value && (!isUndo || e.Value.Length == 0)) e.Value = t.Value;
        }

        private void Mark(ValueEdit v)
        {
            if (IsClosed(v.Of) || own.At(v.Of) is not { } e) return;
            // What it was set for has not been done. But it may have gone off for something else in the step.
            if (_tried.Contains(v.Of) && !_done.Contains(v.Of) && !(v.To == null && v.Name.LocalName switch
            {
                "IndividualAddressLoaded" => e.Ancestors().Any(_renumbered.Contains),
                "CommunicationPartLoaded" => _renumbered.Any(r => r.Name.LocalName == "GroupAddress"),
                _ => false,
            })) return;
            _history.Begin(v);
            var now = (string?)e.Attribute(v.Name);
            if (now == v.To || (isUndo ? now != v.From : v.Name.LocalName == "LastModified" && IsLater(now, v.To))) return;
            e.SetAttributeValue(v.Name, v.To);
        }

        private static bool IsLater(string? a, string? b) => DateTime.TryParse(a, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var x) && DateTime.TryParse(b, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var y) && x > y;

        private void File(FileEdit f)
        {
            if (_file.DataOf(f.Name) is { } id && _file.Find(id) != null != (f.To != null)) return;
            var now = _file.Archive.Read(f.Name);
            static bool Same(byte[]? a, byte[]? b) => a == null || b == null ? a == b : a.AsSpan().SequenceEqual(b);
            if (Same(now, f.To) || isUndo && !Same(now, f.From)) return;
            _file.SetFile(f.Name, f.To);
        }

        // ------------------------------------------------------------ links

        private void Link(OldLinks l)
        {
            static List<string> Of(List<XElement> links) => [.. links.Select(e => ObjectLinks.Of((string?)e.Attribute("GroupAddressRefId")))];
            // When a group address was deleted only its link was taken out, and the others are not in the lists.
            if (!IsClosed(l.Record)) Link(l.Record, Of(l.From), Of(l.To), isUndo && l.To.Exists(e => e.Name.LocalName == "Send"));
        }

        /// <param name="isFirst">The object shall send to the first one.</param>
        private void Link(XElement record, List<string> from, List<string> to, bool isFirst)
        {
            foreach (var id in to.Where(id => !from.Contains(id) && !WillBeThere(id)).ToList()) { to.Remove(id); Leave(true); own.TellGone(id); }
            foreach (var id in from.Except(to).Concat(to.Except(from)).Where(id => !IsFree(SpotOfLink(record, id))).ToList()) { from.Remove(id); to.Remove(id); }
            if (from.Exists(id => !to.Contains(id) && Stays(id))) to = [.. from.Where(id => to.Contains(id) || Stays(id)), .. to.Except(from)];
            if (to.SequenceEqual(from)) return;
            if (own.At(record, to.Except(from).Any()) is not { } e) { Leave(true); Miss(record); return; }
            var now = ObjectLinks.Of(e);
            var met = ObjectLinks.Meet(from, to, now, isFirst);
            if (!met.SequenceEqual(now)) ObjectLinks.Set(_file, e, met);
        }

        // ------------------------------------------------------------ parts of things

        /// <summary>Whether something belongs to the parameters of a device that others have changed too. What follows from them is worked out anew then.</summary>
        /// <param name="isRest">Not all that was done with it is turned, so that what had followed from it does not fit either.</param>
        private bool IsMixed(XElement around, XElement? part, bool isRest)
        {
            for (var e = around; e != null; (part, e) = (e, ProjectParts.HomeOf(e)))
            {
                if (e.Name.LocalName != Device) continue;
                if (part?.Name.LocalName is not ("ParameterInstanceRefs" or "ModuleInstances" or "ComObjectInstanceRefs" or ProjectParts.Tree)) return false;
                if (!isRest && !new[] { "ParameterInstanceRefs", "ModuleInstances", ProjectParts.Tree }.Any(p => own.TouchedBy(e, p, since) != null)) return false;
                _mixed.Add(e);
                return true;
            }
            return false;
        }

        private void Part(PartEdit p, XElement e)
        {
            if (IsClosed(p.Around)) return;
            if (IsMixed(p.Around, e, p.IsRest) && (e.Name.LocalName == ProjectParts.Tree || p.HasCome && e.Name.LocalName == "ModuleInstance")) return;
            // Two of these are never put together. When there is another one than there was, a step before has come out different.
            if (e.Name.LocalName == ProjectParts.Tree && own.At(p.Around) is { } device && ProjectParts.Find(device, e) is { } tree && (p.HasCome || tree != e)) { _mixed.Add(device); return; }
            if (ProjectParts.Named(e) is { } name && (p.HasCome ? !WillBeThere(name) : Stays(name))) { Leave(true); return; }
            if (p.HasCome) Put(p, e); else Take(p, e);
        }

        private void Put(PartEdit p, XElement e)
        {
            if (own.IsLive(e)) return;
            ProjectParts.Leave(e, p.Around);
            if (ProjectParts.IsEmpty(e, p.Around)) { _empty.Add(e); return; }
            if (!ProjectParts.IsHolder(e) && !IsFree(SpotOf(e, p.Around))) return;
            if (own.At(p.Around, true) is not { } to) { Leave(true); Miss(p.Around); return; }
            if (ProjectParts.Find(to, e) is { } there) Merge(there, e); else own.Insert(to, e, p.Next);
        }

        /// <summary>Two have made the same part. What was taken back comes only where there is nothing now.</summary>
        private void Merge(XElement to, XElement from)
        {
            foreach (var a in from.Attributes())
            {
                if (a.IsNamespaceDeclaration || ProjectParts.IsKey(from, to.Parent!, a.Name)) continue;
                if (a.Name.LocalName == "Links") Link(to, [], ObjectLinks.Split(a.Value), false);
                else if ((string?)to.Attribute(a.Name) is var now && now != a.Value && (!isUndo || now == null && IsFree(SpotOf(to, a.Name.LocalName)))) Set(to, a.Name, a.Value, now != null, false);
            }
            foreach (var c in from.Elements().ToList())
                if (ProjectParts.KeyOf(c, to) == null ? to.Elements().FirstOrDefault(o => ProjectParts.IsSame(o, c)) is not null : false) continue;
                else if (ProjectParts.Find(to, c) is { } same) Merge(same, c);
                else own.Insert(to, c, null);
            if (!from.HasElements && !to.HasElements && from.Value.Length > 0 && from.Value != to.Value && (!isUndo || to.Value.Length == 0)) to.Value = from.Value;
        }

        private void Take(PartEdit p, XElement e)
        {
            var now = own.IsLive(e) ? e : own.At(p.Around) is { } around ? ProjectParts.Find(around, e) : null;
            if (now?.Parent == null) return;
            // To take a parameter out is to give it its usual value, and somebody else has given it another one.
            if (!isUndo && e.Name.LocalName == Parameter && p.Copy?.Attribute("Value") is { } mine && now.Attribute("Value") is { } theirs && mine.Value != theirs.Value) Set(now, theirs.Name, null, true, false);
            if (!ProjectParts.IsHolder(e) && !IsFree(SpotOf(e, p.Around))) return;
            if (isUndo && p.Copy != null) Shrink(now, p.Copy);
            // Somebody has put something there since it was empty.
            else if (p.Copy == null || !ProjectParts.IsEmpty(p.Copy, p.Around) || ProjectParts.IsEmpty(now, now.Parent)) now.Remove();
        }

        /// <summary>Takes away what the step has brought, and leaves what others have done to it.</summary>
        private void Shrink(XElement now, XElement mine)
        {
            var around = now.Parent!;
            if (ProjectParts.IsSame(now, mine) && now.DescendantsAndSelf().All(e => e.Attributes().All(a => IsFree(SpotOf(e, a.Name.LocalName))))) { now.Remove(); return; }
            // One of its own has become that of somebody else.
            if (ProjectParts.KeyOf(now, around) == null) return;
            foreach (var a in mine.Attributes())
            {
                if (a.IsNamespaceDeclaration || ProjectParts.IsKey(now, around, a.Name)) continue;
                if (a.Name.LocalName == "Links") Link(now, ObjectLinks.Split(a.Value), [], false);
                else if ((string?)now.Attribute(a.Name) == a.Value && IsFree(SpotOf(now, a.Name.LocalName))) now.SetAttributeValue(a.Name, null);
            }
            foreach (var c in mine.Elements())
                if ((ProjectParts.KeyOf(c, now) != null ? ProjectParts.Find(now, c) : now.Elements().FirstOrDefault(o => ProjectParts.IsSame(o, c))) is { } same) Shrink(same, c);
            if (ProjectParts.IsEmpty(now, around)) now.Remove();
        }
    }
}
