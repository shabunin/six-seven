using System.Xml.Linq;

namespace SixSeven.Core.Sessions;

/// <summary>A value that two have set.</summary>
/// <param name="Id">The thing that it belongs to.</param>
/// <param name="What">What it is, such as Name of Device 1.1.5.</param>
/// <param name="Own">The value that was set here, for the user.</param>
/// <param name="Other">The value of the other one. It is empty when nobody may see it.</param>
public sealed record SameValue(string Id, string What, string Own, string Other);

/// <summary>
/// The same values were set here and by somebody else at the same moment, and neither knew of the other. Those that came
/// last to the session count, and both are told.
/// </summary>
public sealed class SameValues
{
    private const int Most = 100;

    private readonly KnxProject _file;
    private readonly Func<Done> _done;
    private readonly HashSet<(XElement Of, XName Name)> _keys;

    private SameValues(KnxProject file, string other, bool isOwn, Func<Done> done, HashSet<(XElement, XName)> keys, IReadOnlyList<SameValue> values) =>
        (_file, Other, IsOwn, _done, _keys, Values) = (file, other, isOwn, done, keys, values);

    /// <summary>Who has set the same.</summary>
    public string Other { get; }
    /// <summary>The own values count now. Otherwise those of the other do.</summary>
    public bool IsOwn { get; }
    /// <summary>What they are. When there are very many, only the first of them are told.</summary>
    public IReadOnlyList<SameValue> Values { get; }
    public int Count => _keys.Count;

    /// <summary>What has happened, in a sentence or two for the user.</summary>
    public string Text => Count > 1 ? $"{Other} changed {Count} of the same values at the same time, such as {Values[0].What}. Your values were {(IsOwn ? "kept" : "replaced")}."
        : IsShown(Values[0]) ? $"{Other} changed {Values[0].What} to {Quoted(Values[0].Other)} at the same time. Your value {Quoted(Values[0].Own)} was {(IsOwn ? "kept" : "replaced")}."
        : $"{Other} changed {Values[0].What} at the same time. Your value was {(IsOwn ? "kept" : "replaced")}.";

    /// <summary>What was set, one line for each value.</summary>
    public IEnumerable<string> Lines => Values.Select(v => IsShown(v) ? $"{v.What}: own {Quoted(v.Own)}, {Other} {Quoted(v.Other)}" : v.What);

    /// <summary>There is nothing to tell of values that nobody may see.</summary>
    private static bool IsShown(SameValue v) => v.Own != v.Other;
    private static string Quoted(string value) => value.Length == 0 ? "(empty)" : $"“{value}”";

    /// <param name="done">What has set those that count now.</param>
    /// <returns>Null when it is nothing that anybody would want to know.</returns>
    internal static SameValues? Of(KnxProject file, string other, bool isOwn, Func<Done> done, IEnumerable<(XElement Of, XName Name)> keys)
    {
        var (all, known) = (new List<SameValue>(), new HashSet<(XElement, XName)>());
        var edits = done().Edits.OfType<ValueEdit>().ToLookup(v => (v.Of, v.Name));
        foreach (var key in keys)
        {
            var (part, name) = key;
            // What follows from other values, and what only names something else, is no choice of theirs.
            if (!edits.Contains(key) || ProjectTracing.Silent.Contains(name.LocalName) || name.LocalName.EndsWith("RefId", StringComparison.Ordinal) || known.Contains(key)) continue;
            if (ProjectTracing.OwnerOf(part) is not { } owner || file.Tracing.Called(owner, part, name.LocalName) is not { } called) continue;
            known.Add(key);
            if (all.Count == Most) continue;
            // They have been set one after the other, and may have been set again within the same step.
            string Shown(string? value) => called.Show?.Invoke(value) ?? "";
            var (before, now) = (Shown(edits[key].First().From), Shown(edits[key].Last().To));
            // The name itself is told anyway.
            var of = part == owner && name.LocalName == "Name" ? file.Tracing.KindOf(owner) : file.Tracing.NameOf(owner);
            all.Add(new((string?)owner.Attribute("Id") ?? "", $"{called.What} of {of}", isOwn ? now : before, isOwn ? before : now));
        }
        return known.Count == 0 ? null : new(file, other, isOwn, done, known, all);
    }

    /// <summary>Lets the other values count: those that do not now. That is one step of the one who does it.</summary>
    /// <returns>False when nothing was done, for they were changed again since. <see cref="SessionClient.Met"/> tells it.</returns>
    public bool Turn()
    {
        Done Set() { var done = _done(); return done with { Edits = [.. done.Edits.OfType<ValueEdit>().Where(v => _keys.Contains((v.Of, v.Name)))] }; }
        var what = _keys.Count == 1 ? "value" : $"{_keys.Count} values";
        return _file.History.TakeBack(IsOwn ? $"Use {what} of {Other}" : $"Restore own {what}", () => [Set()], isPart: true);
    }
}
