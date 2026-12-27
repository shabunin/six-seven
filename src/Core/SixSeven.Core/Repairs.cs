using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// Puts right what comes out when a step meets the work of others, though nobody has done anything wrong: two things have
/// got the same address, one person has linked what another has deleted, a device is in two rooms. Only what the step has
/// brought or changed is looked at, for a file may have come with such things.
/// </summary>
internal sealed class Repairs(KnxProject file, Meeting own, bool isUndo)
{
    private const string Addressed = "IndividualAddressLoaded", Linked = "CommunicationPartLoaded";

    /// <summary>What has come into the project, with all that is in it.</summary>
    private readonly List<XElement> _came = [];
    /// <summary>What was changed, with the value that it had before.</summary>
    private readonly Dictionary<(XElement Of, string Name), string?> _changed = [];
    /// <summary>The group ranges that are somewhere else now because there was no room.</summary>
    private readonly HashSet<XElement> _shifted = [];

    /// <param name="mixed">Devices with parameters of several people.</param>
    public void Do(IReadOnlyList<HistoryEdit> edits, IEnumerable<XElement> mixed)
    {
        var known = new HashSet<XElement>();
        foreach (var edit in edits)
            if (edit is PartEdit { HasCome: true, Part: XElement part } && IsHere(part)) _came.AddRange(part.DescendantsAndSelf().Where(known.Add));
            else if (edit is ValueEdit v && IsHere(v.Of)) _changed.TryAdd((v.Of, v.Name.LocalName), v.From);
        Names([.. edits.OfType<PartEdit>().Where(p => !p.HasCome && p.Part is XElement e && !IsHere(e)).SelectMany(p => ((XElement)p.Part).DescendantsAndSelf()).Where(ProjectParts.IsThing).Select(e => ProjectParts.Short((string?)e.Attribute("Id") ?? ""))]);
        Return();
        Rooms();
        Ranges();
        GroupAddresses();
        foreach (var name in new[] { "Area", "Line", "Segment" }) foreach (var (e, was) in Numbered(name, name == "Segment" ? "Number" : "Address")) Number(e, was);
        Devices();
        // To turn the parameters round once more has to turn that round as well.
        file.History.EndRepairs();
        foreach (var d in mixed)
        {
            if (!IsHere(d)) continue;
            try { file.Configuration(d)?.Follow(); }
            catch (ValueException e) { own.Refuse(e.Message); }
        }
    }

    private bool IsHere(XElement e) => e.Document == file.Data.Document;
    private string NameOf(XElement e) => file.Tracing.NameOf(e);
    private static int? Value(XElement e, string name) => (int?)e.Attribute(name);
    private void Give(XElement e, string name, int number) => own.Give(e, name, number.ToString(CultureInfo.InvariantCulture));

    /// <summary>The things of a kind that have come or have got another number, with the number that they had when they were here before.</summary>
    private List<(XElement Of, int? Was)> Numbered(string kind, string name) =>
        [.. _came.Where(e => e.Name.LocalName == kind && IsHere(e)).Select(e => (e, (int?)null)),
            .. _changed.Where(c => c.Key.Name == name && c.Key.Of.Name.LocalName == kind && IsHere(c.Key.Of) && !_came.Contains(c.Key.Of)).Select(c => (c.Key.Of, int.TryParse(c.Value, CultureInfo.InvariantCulture, out var n) ? n : (int?)null))];

    // ------------------------------------------------------------ names of things

    /// <summary>What names something that is not there any more.</summary>
    /// <param name="gone">What has gone. The step may not know of all that names it, for some of that was not there when it was made.</param>
    private void Names(HashSet<string> gone)
    {
        var naming = gone.Count == 0 ? [] : file.Data.Descendants().Where(e => ProjectParts.NamedBy(e).Any(n => gone.Contains(ProjectParts.Short(n))));
        foreach (var e in _came.Concat(_changed.Keys.Where(c => ProjectParts.Named(c.Name, "any").Length > 0).Select(c => c.Of)).Concat(naming).Distinct().ToList())
        {
            if (!IsHere(e)) continue;
            if (ProjectParts.Named(e) is { } one && file.Find(one) == null)
            {
                own.TellGone(one);
                var around = e.Parent!;
                var isLink = around.Name.LocalName == "Connectors";
                own.Partings.Add(isLink ? new(ProjectParts.Short(one), around.Parent!, null, ObjectLinks.Of(around.Parent!)) : new(ProjectParts.Short(one), e, around, []));
                e.Remove();
                if (isLink) { Unload(around, Linked); if (!around.HasElements) around.Remove(); }
                continue;
            }
            foreach (var a in e.Attributes().ToList())
            {
                var all = ProjectParts.Named(a.Name.LocalName, a.Value);
                if (all.Where(id => file.Find(id) == null).ToList() is not { Count: > 0 } lost) continue;
                foreach (var id in lost) own.TellGone(id);
                if (a.Name.LocalName == "Links") foreach (var id in lost) own.Partings.Add(new(ProjectParts.Short(id), e, null, ObjectLinks.Of(e)));
                e.SetAttributeValue(a.Name, all.Length == lost.Count ? null : string.Join(' ', all.Except(lost)));
                if (a.Name.LocalName == "Links") Unload(e, Linked);
            }
        }
    }

    /// <summary>What was gone for a moment only, and is there again, is in its room and has its links as before.</summary>
    private void Return()
    {
        if (own.Partings is not { Count: > 0 } all) return;
        var back = _came.Where(e => ProjectParts.IsThing(e) && IsHere(e)).Select(e => ProjectParts.Short((string?)e.Attribute("Id") ?? "")).ToHashSet();
        foreach (var p in all.Where(p => back.Contains(p.Id)).ToList())
        {
            all.Remove(p);
            if (p.Around == null)
            {
                if (own.At(p.Of) is not { } of || ObjectLinks.Of(of) is var now && now.Contains(p.Id)) continue;
                ObjectLinks.Set(file, of, ObjectLinks.Meet([.. p.Links.Where(l => l != p.Id)], p.Links, now, p.Links[0] == p.Id));
            }
            else if (own.At(p.Around) is { } to && ProjectParts.Find(to, p.Of) == null && (p.Of.Name.LocalName != "DeviceInstanceRef" || !Meeting.Places(file).Any(o => Meeting.PlaceOf(o) == Meeting.PlaceOf(p.Of, to)))) own.Insert(to, p.Of, null);
        }
    }

    /// <summary>A device is in one room and in one trade. Who comes last has put it there, but what comes back does not.</summary>
    private void Rooms()
    {
        var came = _came.Where(e => e.Name.LocalName == "DeviceInstanceRef" && IsHere(e)).ToHashSet();
        if (came.Count == 0) return;
        var all = Meeting.Places(file).ToLookup(Meeting.PlaceOf);
        // Of several that have come, only one stays.
        foreach (var e in came.Where(IsHere))
            foreach (var other in all[Meeting.PlaceOf(e)])
            {
                if (other == e || !IsHere(e) || !IsHere(other)) continue;
                var (stays, goes) = isUndo && !came.Contains(other) ? (other, e) : (e, other);
                if (isUndo && file.Find((string?)e.Attribute("RefId")) is { } device) own.Tell($"{NameOf(device)} remains in {NameOf(stays.Parent!)}.");
                goes.Remove();
            }
    }

    /// <summary>What was loaded into the device that something is in is not true any more.</summary>
    private void Unload(XElement within, string mark)
    {
        if (within.AncestorsAndSelf().FirstOrDefault(d => d.Name.LocalName == "DeviceInstance") is { } device) KnxProject.Changed(device, mark);
    }

    // ------------------------------------------------------------ group addresses

    private static (int First, int Last) Span(XElement? range) => range?.Name.LocalName == "GroupRange" ? (Value(range, "RangeStart") ?? 1, Value(range, "RangeEnd") ?? 65535) : (1, 65535);
    /// <summary>Nothing has the address 0, so the first range begins with 1.</summary>
    private static int Begin(int first) => first == 1 ? 0 : first;

    private bool IsFree(XElement range, int first, int last) => !range.Parent!.Elements(range.Name).Any(o => o != range && Span(o) is var s && s.First <= last && s.Last >= first);

    private void Ranges()
    {
        foreach (var (r, _) in Numbered("GroupRange", "RangeStart").Concat(Numbered("GroupRange", "RangeEnd")).Distinct().ToList())
        {
            var (first, last) = Span(r);
            var (from, to) = Span(r.Parent);
            var (isOutside, isNew) = (first < from || last > to, _came.Contains(r));
            // In a range that was moved it has the same place as before.
            var wanted = isOutside ? Begin(from) + Begin(first) % (to - Begin(from) + 1) : Begin(first);
            if ((isOutside || !IsFree(r, first, last)) && (isNew || isOutside && Fits(r, wanted) || !Keep(r))) Fit(r, wanted);
            if (own.IsRefused) return;
            if (isNew) continue;
            // What others have put into it has not moved along.
            (first, last) = Span(r);
            var by = Was(r, "RangeStart") is { } old ? Begin(first) - Begin(old) : 0;
            foreach (var inside in r.Elements(r.Name).Where(o => Span(o) is var s && (s.First < first || s.Last > last)).ToList()) Fit(inside, Begin(Span(inside).First) + by);
        }
    }

    /// <summary>The number that something had before the step has changed it.</summary>
    private int? Was(XElement e, string name) => _changed.TryGetValue((e, name), out var was) && int.TryParse(was, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Gives a range the numbers back that it had before the step, when these are still free, and so all that has moved along with it.</summary>
    private bool Keep(XElement range)
    {
        var ((now, end), (from, to)) = (Span(range), Span(range.Parent));
        var (first, last) = (Was(range, "RangeStart") ?? now, Was(range, "RangeEnd") ?? end);
        if (first < from || last > to || !IsFree(range, first, last)) return false;
        foreach (var e in range.DescendantsAndSelf())
            foreach (var name in e.Name == range.Name ? new[] { "RangeStart", "RangeEnd" } : e.Name.LocalName == "GroupAddress" ? ["Address"] : [])
                if (Was(e, name) is { } was) Give(e, name, was);
        // What was loaded with the other number has come back with it, and is not true with this one.
        Moved([.. range.Descendants(file.Ns + "GroupAddress")], true);
        _shifted.Add(range);
        own.TellNumber(range, $"{NameOf(range)} keeps its number {Said(range)}. The other number is in use.");
        return true;
    }

    /// <summary>Moves a range with all that is in it, to a place or to the next free one after it.</summary>
    private void Fit(XElement range, int wanted)
    {
        var (first, before) = (Span(range).First, Said(range));
        var places = range.Parent!.Elements(range.Name).Where(o => o != range).Select(o => Span(o).Last + 1).Append(Begin(Span(range.Parent).First)).Order().ToList();
        foreach (var place in places.Where(p => p > wanted).Prepend(wanted).Concat(places.Where(p => p < wanted)))
        {
            if (!Fits(range, place)) continue;
            Shift(range, place - Begin(first));
            own.TellNumber(range, $"{NameOf(range)} is now {Said(range)}. {before} is already in use.");
            return;
        }
        own.Refuse($"No free number for {NameOf(range)}.");
    }

    /// <summary>Whether a range can begin there with as many addresses as it has.</summary>
    private bool Fits(XElement range, int place)
    {
        var ((first, last), (from, to)) = (Span(range), Span(range.Parent));
        var width = last - Begin(first) + 1;
        return place >= Begin(from) && place + width - 1 <= to && (width is not (256 or 2048) || place % width == 0) && IsFree(range, Math.Max(1, place), place + width - 1);
    }

    /// <summary>The numbers of a range as people know them.</summary>
    private string Said(XElement range)
    {
        var (first, last) = Span(range);
        return (string?)file.Information.Attribute("GroupAddressStyle") switch { "Free" => $"{first}-{last}", "TwoLevel" => $"{first >> 11}", _ => range.Parent!.Name.LocalName == "GroupRange" ? $"{first >> 11}/{first >> 8 & 7}" : $"{first >> 11}" };
    }

    private void Shift(XElement range, int by)
    {
        // What others have put into it may not have moved along yet, and gets its numbers later.
        var span = Span(range);
        var all = range.Descendants(file.Ns + "GroupAddress").Where(g => Value(g, "Address") is var n && n >= span.First && n <= span.Last).ToList();
        foreach (var r in range.DescendantsAndSelf(range.Name).Where(r => Span(r) is var s && s.First >= span.First && s.Last <= span.Last).ToList())
        {
            var (first, last) = Span(r);
            Give(r, "RangeStart", Math.Max(1, Begin(first) + by));
            Give(r, "RangeEnd", last + by);
            _shifted.Add(r);
        }
        foreach (var g in all) Give(g, "Address", (Value(g, "Address") ?? 0) + by);
        Moved(all);
    }

    /// <summary>The devices with these group addresses have to be loaded again.</summary>
    /// <param name="isKept">The addresses are as they were before the step. So it is only about those that count as loaded by the step.</param>
    private void Moved(IReadOnlyCollection<XElement> groups, bool isKept = false)
    {
        if (groups.Count == 0) return;
        var ids = groups.Select(g => ProjectParts.Short((string?)g.Attribute("Id") ?? "")).ToHashSet();
        foreach (var o in file.Data.Descendants(file.Ns + "ComObjectInstanceRef")) if (ObjectLinks.Of(o).Any(ids.Contains) && (!isKept || o.Ancestors(file.Ns + "DeviceInstance").FirstOrDefault() is { } d && _changed.TryGetValue((d, Linked), out var was) && was == null)) Unload(o, Linked);
    }

    private void GroupAddresses()
    {
        var mine = Numbered("GroupAddress", "Address");
        // Others may have put an address into a range that was moved, or into one that they have moved. And there is no address 0.
        foreach (var r in _changed.Keys.Where(c => c.Name is "RangeStart" or "RangeEnd").Select(c => c.Of).Concat(_shifted).Distinct())
            if (IsHere(r)) mine.AddRange(r.Elements(file.Ns + "GroupAddress").Where(g => Span(r) is var s && Value(g, "Address") is { } n && (n < s.First || n > s.Last) && !mine.Exists(m => m.Of == g)).Select(g => (g, (int?)null)));
        if (mine.Count == 0) return;
        var moved = new List<XElement>();
        foreach (var all in mine.GroupBy(m => m.Of.Ancestors(file.Ns + "Installation").First()))
        {
            var used = all.Key.Descendants(file.Ns + "GroupAddress").GroupBy(g => Value(g, "Address") ?? 0).ToDictionary(g => g.Key, g => g.Count());
            foreach (var (g, was) in all)
            {
                var (now, (first, last)) = (Value(g, "Address") ?? 0, Span(g.Parent));
                var isInside = now >= first && now <= last;
                if (isInside && used[now] == 1) continue;
                bool IsGood(int n) => n >= first && n <= last && !used.ContainsKey(n);
                // In a range that was moved it has the same place as before.
                var width = last - Begin(first) + 1;
                var wanted = isInside ? now : width is 256 or 2048 ? Begin(first) + now % width : first;
                var before = NameOf(g);
                if ((was is { } old && IsGood(old) ? old : Enumerable.Range(wanted, Math.Max(0, last - wanted + 1)).Concat(Enumerable.Range(first, Math.Max(0, wanted - first))).Where(IsGood).Select(n => (int?)n).FirstOrDefault()) is not { } free)
                {
                    own.Refuse($"No free address for {before}.");
                    return;
                }
                if (--used[now] == 0) used.Remove(now);
                used[free] = 1;
                Give(g, "Address", free);
                moved.Add(g);
                own.TellNumber(g, free == was ? $"{NameOf(g)} keeps its address. The other address is in use." : $"{before} is now {NameOf(g)}. The previous address is {(isInside ? "already in use" : "outside of the group range")}.");
            }
        }
        Moved(moved);
    }

    // ------------------------------------------------------------ areas, lines and devices

    /// <summary>Gives an area, a line or a segment another number when there is one beside it with the same.</summary>
    private void Number(XElement e, int? was)
    {
        var name = e.Name.LocalName == "Segment" ? "Number" : "Address";
        var used = e.Parent!.Elements(e.Name).Where(o => o != e).Select(o => Value(o, name)).ToHashSet();
        if (Value(e, name) is not { } now || !used.Contains(now)) return;
        var before = NameOf(e);
        // The number 0 is for the backbone, so it is given last.
        var free = was != null && !used.Contains(was) ? was : Enumerable.Range(now + 1, Math.Max(0, 15 - now)).Concat(Enumerable.Range(1, Math.Max(0, now - 1))).Append(0).Select(n => (int?)n).FirstOrDefault(n => !used.Contains(n));
        if (free == null) { own.Refuse($"No free number for {before}."); return; }
        Give(e, name, free.Value);
        if (name == "Number") return;
        foreach (var d in e.Descendants(file.Ns + "DeviceInstance").ToList()) KnxProject.Changed(d, Addressed);
        own.TellNumber(e, free == was ? $"{NameOf(e)} keeps its number. The other number is in use." : $"{before} is now {NameOf(e)}. The previous number is already in use.");
    }

    /// <summary>A device and each of its tunnels have an address of their own in the line.</summary>
    private void Devices()
    {
        var mine = Numbered("DeviceInstance", "Address").Concat(Numbered("Address", "Address").Where(a => a.Of.Parent?.Name.LocalName == "AdditionalAddresses"));
        foreach (var line in mine.Select(m => (m.Of, m.Was, Line: m.Of.Ancestors(file.Ns + "Line").FirstOrDefault())).Where(m => m.Line != null).GroupBy(m => m.Line!).ToList())
        {
            var used = line.Key.Descendants(file.Ns + "DeviceInstance").SelectMany(d => d.Elements(file.Ns + "AdditionalAddresses").Elements().Prepend(d)).Select(a => Value(a, "Address") & 0xFF).OfType<int>().GroupBy(n => n).ToDictionary(g => g.Key, g => g.Count());
            foreach (var (e, was, _) in line)
            {
                if (Value(e, "Address") is not { } whole || (whole & 0xFF) is var now && used[now] == 1) continue;
                var device = e.Name.LocalName == "Address" ? e.Parent!.Parent! : e;
                var before = NameOf(device);
                var free = was is { } old && !used.ContainsKey(old & 0xFF) ? old & 0xFF : Enumerable.Range(now + 1, 255 - now).Concat(Enumerable.Range(1, Math.Max(0, now - 1))).Where(n => !used.ContainsKey(n)).Select(n => (int?)n).FirstOrDefault();
                if (--used[now] == 0) used.Remove(now);
                if (free is { } n) used[n] = 1;
                if (device != e)
                {
                    if (free == null) e.Remove(); else e.SetAttributeValue("Address", whole & ~0xFF | free);
                    KnxProject.Changed(device, "MediumConfigLoaded");
                    own.Tell(free == null ? $"A tunnel of {before} was removed. No free address." : $"A tunnel of {before} has a new address. The previous address is already in use.");
                    continue;
                }
                if (free is { } given) Give(e, "Address", given); else e.SetAttributeValue("Address", null);
                KnxProject.Changed(e, Addressed);
                own.TellNumber(e, free == null ? $"{before} has no address. No free address in its line." : free == (was & 0xFF) ? $"{NameOf(e)} keeps its address. The other address is in use." : $"{before} is now {NameOf(e)}. The previous address is already in use.");
            }
        }
    }
}
