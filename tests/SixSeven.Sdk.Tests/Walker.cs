using System.Collections;
using System.Reflection;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;

namespace SixSeven.Sdk.Tests;

/// <summary>Asks every object of a project for all it has, and notes what goes wrong.</summary>
internal sealed class Walker
{
    private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object What, string From)> _todo = [];
    public SortedDictionary<string, (int Times, string First)> Errors { get; } = [];
    public SortedSet<string> Gaps { get; } = [];
    public Dictionary<Type, int> Kinds { get; } = [];
    public int Asked { get; private set; }
    /// <summary>How many objects of a kind are looked at; the parts of large programs are many and alike.</summary>
    public int Most { get; init; } = int.MaxValue;

    public string Report => string.Join("\n", Errors.Select(e => $"{e.Value.Times}x {e.Key}\n    {e.Value.First}"));

    public Walker Walk(object from)
    {
        Add(from, "");
        while (_todo.TryDequeue(out var next)) Visit(next.What, next.From);
        return this;
    }

    private void Add(object? value, string from)
    {
        if (value is null or string || value.GetType() is { IsValueType: true } or { IsArray: true }) return;
        if (value.GetType().Assembly != typeof(DomObject).Assembly && value is not IEnumerable) return;
        if (value is System.Xml.Linq.XObject or System.Xml.XmlNode || !_seen.Add(value)) return;
        if (Kinds.TryGetValue(value.GetType(), out var n) && n >= Most) return;
        Kinds[value.GetType()] = n + 1;
        _todo.Enqueue((value, from));
    }

    private void Visit(object what, string from)
    {
        var type = what.GetType();
        if (type.Assembly == typeof(DomObject).Assembly)
        {
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod?.IsPublic == true))
                Ask($"{type.Name}.{p.Name}", from, () => p.GetValue(what));
            Ask($"{type.Name}.ToString()", from, what.ToString);
        }
        if (what is IEnumerable all) Ask($"{type.Name}[]", from, () => { foreach (var x in all) Add(x, $"{from}/{type.Name}[]"); return null; });
    }

    private void Ask(string name, string from, Func<object?> get)
    {
        Asked++;
        try { Add(get(), $"{from}/{name}"); }
        catch (Exception e)
        {
            while (e is TargetInvocationException { InnerException: { } inner }) e = inner;
            if (e is NotImplementedException) { Gaps.Add(name); return; }
            var key = $"{name}: {e.GetType().Name} {e.Message}";
            Errors[key] = Errors.TryGetValue(key, out var old) ? (old.Times + 1, old.First) : (1, $"{from}{string.Concat((e.StackTrace ?? "").Split('\n').Where(l => l.Contains("Knx.Ets.", StringComparison.Ordinal)).Take(4).Select(l => "\n    " + l.Trim()))}");
        }
    }
}
