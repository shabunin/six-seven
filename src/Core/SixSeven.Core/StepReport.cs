using System.Xml.Linq;

namespace SixSeven.Core;

public enum StepChange { Changed, New, Gone }

/// <summary>Something of the project that a step was about.</summary>
/// <param name="Id">Its identifier. It may not be there any more.</param>
/// <param name="Name">What it is called now, such as Device 1.1.5 Lamp.</param>
/// <param name="Lines">What has changed: what it was before, and what it was after the step.</param>
public sealed record StepThing(string Id, string Name, StepChange Change, IReadOnlyList<string> Lines)
{
    /// <summary>All of it in one line.</summary>
    public string Text => Change switch { StepChange.New => $"New: {Name}", StepChange.Gone => $"Gone: {Name}", _ => $"{Name}: {string.Join("; ", Lines)}" };
}

/// <summary>Tells what a step has done, for the user.</summary>
internal static class StepReport
{
    /// <summary>More of them say nothing to anybody.</summary>
    private const int MostThings = 100, MostLines = 20;

    private sealed class Thing(XElement of)
    {
        public readonly XElement Of = of;
        /// <summary>Whether there is one more or one less of it than before.</summary>
        public bool HasCome, HasGone;
        /// <summary>Where it was before the step, if it was taken out of that, and the last place that the step has put it into or has taken it from.</summary>
        public XElement? From, Last;
        public readonly List<string> Lines = [];
        /// <summary>What was changed, with the first value and the last one.</summary>
        public readonly Dictionary<string, (XElement Part, string Name, string? From, string? To)> Values = [];
        /// <summary>The same for the texts that parts of it have in them.</summary>
        public readonly Dictionary<XElement, (string From, string To)> Texts = [];
    }

    /// <param name="more">How many things there are that are not told.</param>
    public static IReadOnlyList<StepThing> Of(KnxProject file, IReadOnlyList<HistoryEdit> edits, out int more)
    {
        // What has come and gone first, for the rest often follows from it.
        var placed = new Dictionary<XElement, Thing>();
        foreach (var edit in edits)
        {
            if (edit is not PartEdit { Part: XElement part } p || !ProjectTracing.IsOwner(part)) continue;
            if (!placed.TryGetValue(part, out var t)) placed[part] = t = new(part);
            // What is taken from one place and put into another is neither new nor gone.
            t.Last = p.Around;
            if (p.HasCome) { if (t.HasGone) t.HasGone = false; else t.HasCome = true; }
            else if (t.HasCome) t.HasCome = false;
            else (t.HasGone, t.From) = (true, t.From ?? p.Around);
        }
        // What is in something that is new or gone goes without saying.
        bool IsWithin(XElement? e)
        {
            for (; e != null; e = ProjectParts.HomeOf(e)) if (placed.TryGetValue(e, out var t) && (t.HasCome || t.HasGone)) return true;
            return false;
        }

        var (things, others) = (new Dictionary<XElement, Thing>(), new HashSet<XElement>());
        Thing? Get(XElement e)
        {
            if (things.TryGetValue(e, out var t)) return t;
            if (things.Count == MostThings) { others.Add(e); return null; }
            return things[e] = placed.GetValueOrDefault(e) ?? new(e);
        }
        foreach (var t in placed.Values)
            // It may have been there only while the step went on.
            if ((t.HasCome || t.HasGone || t.From != null) && !IsWithin(t.Last)) Get(t.Of);

        foreach (var edit in edits)
            switch (edit)
            {
                case PartEdit { Part: XElement { Name.LocalName: "DeviceInstanceRef" } name } p: Say(name, p.Around, p.HasCome ? "Put into" : "Taken out of"); break;
                case PartEdit { Part: XElement { Name.LocalName: "GroupAddressRef" } name } p: Say(name, p.Around, p.HasCome ? "Linked with" : "Unlinked from"); break;
                case PartEdit { Part: XElement part } p when part.Name.LocalName != ProjectParts.Tree && !AppData.IsNote(part) && !placed.ContainsKey(part) && ProjectTracing.OwnerOf(p.Around) is { } owner:
                    // What it was like then: it may have been changed since.
                    foreach (var e in (p.Copy ?? part).DescendantsAndSelf())
                        foreach (var a in e.Attributes()) Note(owner, e, a.Name.LocalName, p.HasCome ? null : a.Value, p.HasCome ? a.Value : null);
                    break;
                case ValueEdit v when ProjectTracing.OwnerOf(v.Of) is { } owner: Note(owner, v.Of, v.Name.LocalName, v.From, v.To); break;
                case PartEdit { Part: XText text } p when ProjectTracing.OwnerOf(p.Around) is { } owner: Write(owner, p.Around, p.HasCome ? "" : text.Value, p.HasCome ? text.Value : ""); break;
                case TextEdit { Of.Parent: { } part } x when ProjectTracing.OwnerOf(part) is { } owner: Write(owner, part, x.From, x.To); break;
            }

        void Say(XElement name, XElement place, string how)
        {
            if (file.Find((string?)name.Attribute("RefId") ?? "") is { } of && !IsWithin(of) && !IsWithin(place) && Get(of) is { } t) t.Lines.Add($"{how} {file.Tracing.NameOf(place)}");
        }

        void Note(XElement owner, XElement part, string name, string? from, string? to)
        {
            if (ProjectTracing.Silent.Contains(name) || part != owner && name.EndsWith("RefId", StringComparison.Ordinal) && part.Name.LocalName is not ("Send" or "Receive") || IsWithin(owner) || Get(owner) is not { } t) return;
            var key = part == owner ? name : $"{part.Name.LocalName} {(string?)part.Attribute("RefId")} {name}";
            t.Values[key] = (part, name, t.Values.TryGetValue(key, out var known) ? known.From : from, to);
        }

        void Write(XElement owner, XElement part, string from, string to)
        {
            if (!IsWithin(owner) && Get(owner) is { } t) t.Texts[part] = (t.Texts.TryGetValue(part, out var known) ? known.From : from, to);
        }

        var gone = new Lazy<Dictionary<string, XElement>>(() => placed.Values.Where(t => t.HasGone).SelectMany(t => t.Of.DescendantsAndSelf()).Where(e => e.Name.LocalName == "GroupAddress")
            .GroupBy(e => ProjectParts.Short((string?)e.Attribute("Id") ?? "")).ToDictionary(g => g.Key, g => g.First()));
        var all = new List<StepThing>();
        foreach (var t in things.Values)
        {
            List<string> lines = [];
            if (!t.HasCome && !t.HasGone)
            {
                if (t.From is { } from && t.Last is { } now && Places(from, now) is { } moved) lines.Add(moved);
                lines.AddRange(t.Lines.Distinct());
                foreach (var (part, name, before, after) in t.Values.Values)
                {
                    if ((before ?? "") == (after ?? "") || file.Tracing.Called(t.Of, part, name, id => gone.Value.GetValueOrDefault(ProjectParts.Short(id))) is not { } called) continue;
                    if (called.Show == null) lines.Add($"{called.What} changed");
                    else if ((Was: called.Show(before), Is: called.Show(after)) is var (was, now2) && was != now2) lines.Add($"{called.What}{(name == "Links" ? " links" : "")}: {(was.Length > 0 ? was : "nothing")} → {(now2.Length > 0 ? now2 : "nothing")}");
                }
                foreach (var (part, (before, after)) in t.Texts)
                    if (before == after) continue;
                    else if (ProjectScripts.Is(part) && ProjectScripts.Read(before) is { } old && ProjectScripts.Read(after) is { } script)
                    {
                        if (old.Name != script.Name) lines.Add($"Name: {old.Name} → {script.Name}");
                        if (old.Code != script.Code) lines.Add($"Code: {LineDifference.Of(old.Code, script.Code).Words}");
                    }
                    else if (file.Tracing.Called(t.Of, part, "") is { } called) lines.Add($"{called.What} changed");
                if (lines.Count == 0) continue;
                if (lines.Count > MostLines) lines = [.. lines.Take(MostLines), $"and {lines.Count - MostLines} more"];
            }
            all.Add(new((string?)t.Of.Attribute("Id") ?? "", file.Tracing.NameOf(t.Of, t.HasGone || t.Of.Parent == null ? t.Last : null), t.HasCome ? StepChange.New : t.HasGone ? StepChange.Gone : StepChange.Changed, lines));
        }
        more = others.Count;
        return all;

        string? Places(XElement from, XElement now)
        {
            if (from == now) return null;
            var (a, b) = (Place(from), Place(now));
            // Most lines have one segment, which nobody has ever heard of.
            if (a.Name.LocalName == "Segment" && a.Parent is { } was && b.Name.LocalName == "Segment" && b.Parent is { } line && was != line) (a, b) = (was, line);
            else if (a.Name.LocalName == "Segment" && b.Name.LocalName != "Segment" && a.Parent is { } left) a = left;
            else if (b.Name.LocalName == "Segment" && a.Name.LocalName != "Segment" && b.Parent is { } into) b = into;
            return a == b ? null : $"Moved from {Named(a)} to {Named(b)}";
        }

        static XElement Place(XElement e) => e.AncestorsAndSelf().FirstOrDefault(a => a.Name.LocalName == "UnassignedDevices" || ProjectTracing.IsOwner(a)) ?? e;
        string Named(XElement e) => e.Name.LocalName == "UnassignedDevices" ? "the devices without a line" : file.Tracing.NameOf(e);
    }
}
