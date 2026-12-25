using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>An instance of a module: the identifiers of its parts name the instance too.</summary>
/// <param name="Definition">The module that it is made from.</param>
/// <param name="Name">What stands in place of the definition in the identifiers: M-00FA_A-0001-10-ABCD_MD-1_M-2_MI-3.</param>
/// <param name="Call">The element Module or SubModule that calls it, with the arguments.</param>
/// <param name="Repeat">The element Repeat around the call, if there is one, and which of its turns this is.</param>
public sealed record ModuleScope(string Definition, string Name, XElement Call, XElement? Repeat, int Turn, ModuleScope? Outer)
{
    /// <summary>The identifier that a part of the definition has in this instance.</summary>
    public string In(string id) => id.StartsWith(Definition + "_", StringComparison.Ordinal) ? Name + id[Definition.Length..] : Outer?.In(id) ?? id;
}

/// <summary>Something that the dynamic part shows now: a channel, a block, a parameter, a group object, a separator.</summary>
public sealed class ViewNode(XElement element, string id, ModuleScope? scope)
{
    /// <summary>The element of the dynamic part.</summary>
    public XElement Element { get; } = element;
    public string Kind => Element.Name.LocalName;
    /// <summary>What it refers to, or else its own identifier. In a module it names the instance.</summary>
    public string Id { get; } = id;
    public ModuleScope? Scope { get; } = scope;
    public List<ViewNode> Children { get; } = [];
    /// <summary>The element Rename that is active for it, with another text.</summary>
    public XElement? Renamed { get; internal set; }
    public string? Read(string attribute) => (string?)Element.Attribute(attribute);
    public bool Is(string attribute) => Read(attribute) is "true" or "1";
    public IEnumerable<ViewNode> All => Children.SelectMany(c => c.All.Prepend(c));
    public override string ToString() => $"{Kind} {Id}";
}

/// <summary>What the dynamic part of an application program shows for the parameters of one device.</summary>
public sealed class Shown
{
    /// <param name="parameters">Where there is no program, only what the project has is known.</param>
    public Shown(IEnumerable<string> parameters, IEnumerable<string> objects) =>
        (Parameters, Objects) = ([.. parameters], [.. objects]);

    internal Shown(ViewNode root)
    {
        Root = root;
        var (parameters, objects, channels) = (new List<string>(), new List<string>(), new Dictionary<string, string>());
        Walk(root, null);
        (Parameters, Objects, Channels) = (parameters, objects, channels);

        void Walk(ViewNode at, string? channel)
        {
            foreach (var n in at.Children)
                switch (n.Kind)
                {
                    case "ParameterRefRef": parameters.Add(n.Id); break;
                    case "ComObjectRefRef":
                        objects.Add(n.Id);
                        if (channel == null) break;
                        // An object that is in several channels belongs to none of them.
                        if (!channels.TryAdd(n.Id, channel) && channels[n.Id] != channel) channels[n.Id] = "";
                        break;
                    case "Channel": ActiveChannels.Add(n.Id); Walk(n, n.Id); break;
                    default: Walk(n, channel); break;
                }
        }
    }

    /// <summary>The channels and blocks with what is in them; nothing without the program.</summary>
    public ViewNode? Root { get; }
    public IReadOnlyList<string> Parameters { get; }
    public IReadOnlyList<string> Objects { get; }
    /// <summary>The channel of each group object that is in one.</summary>
    public IReadOnlyDictionary<string, string> Channels { get; } = new Dictionary<string, string>();
    /// <summary>All channels that are reached, those without group objects too.</summary>
    public HashSet<string> ActiveChannels { get; } = [];
    public HashSet<string> ParameterSet => _parameters ??= [.. Parameters];
    public HashSet<string> ObjectSet => _objects ??= [.. Objects];
    /// <summary>The parameters that the program itself gives a value with the conditions as they are now. For ETS they are in use like those that users see.</summary>
    public HashSet<string> Given => _given ??= [.. Assignments.Select(a => a.Target)];
    private HashSet<string>? _parameters, _objects, _given;

    /// <summary>The conditions that are met, each in its instance of a module.</summary>
    internal HashSet<(XElement When, string? Module)> Whens { get; init; } = [];
    internal IReadOnlyList<Assignment> Assignments { get; init; } = [];
    /// <summary>The instances of modules that are in use, in their order.</summary>
    public IReadOnlyList<ModuleScope> Modules { get; init; } = [];
    /// <summary>What they were made with, and what those get that have just come into use.</summary>
    internal IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();
}

/// <summary>The value that a parameter takes when a condition comes to be met.</summary>
internal sealed record Assignment(XElement? When, string? Module, string Target, string? Value, string? Source);

/// <summary>
/// The dynamic part of an application program decides, by the values of the parameters, which parameters are shown
/// and which group objects a device has. The rules are those of tiny-knx-go, where they were checked against ETS:
/// a choose takes the value of its parameter only if that one is shown, or is never shown at all, or is stored for
/// the device; one that is never shown but gets its value from the program counts when it has got it; and since
/// that depends on what is shown, the evaluation repeats until nothing changes.
/// </summary>
public sealed partial class DynamicPart
{
    private enum Kind { Other, Choose, Parameter, Object, Named, Assign, Rename, Module, Repeat }

    /// <summary>An element of the dynamic part, read once and walked many times.</summary>
    private sealed class Step
    {
        public required XElement Element;
        public Kind Kind;
        public string Id = "";
        public string? By;
        public Step[] Children = [];
        // Of a when.
        public Condition[]? Test;
        public bool IsDefault;
        // Of a module.
        public Given[] Given = [];
    }

    private readonly record struct Condition(string Operator, string Text, double? Number);

    /// <summary>What a module is called with: a number from an allocator, one that is counted on from an argument of the module around it, or a value.</summary>
    private sealed record Given(string Argument, string? Allocator, string? Base, string? Value);

    private sealed class Pass(DeviceValues values, Pass? before, HashSet<string>? seen)
    {
        public readonly DeviceValues Values = values;
        /// <summary>The parameters that the pass before has shown, and those that were shown at some time.</summary>
        public readonly HashSet<string>? Before = before?.Parameters, Seen = seen;
        public readonly HashSet<string>? AssignedBefore = before?.Targets;
        public readonly HashSet<string> Parameters = [], Targets = [];
        /// <summary>Only the last pass has to tell what is where.</summary>
        public bool Builds;
        public ViewNode? Root;
        public readonly HashSet<(XElement, string?)> Whens = [];
        public readonly List<Assignment> Assignments = [];
        public readonly Dictionary<string, XElement> Renames = [];
        public readonly List<ModuleScope> Modules = [];
        /// <summary>What the instances of modules were made with, and what those get that the project does not have yet.</summary>
        public IReadOnlyDictionary<string, string> Arguments => (IReadOnlyDictionary<string, string>?)_given ?? Values.Noted;
        private Dictionary<string, string>? _given;
        public void Give(string argument, string value) => (_given ??= new(Values.Noted))[argument] = value;
        public readonly Dictionary<string, HashSet<long>> Taken = [];
    }

    private readonly Dictionary<string, XElement> _parameters, _references;
    private readonly Dictionary<string, Step> _modules, _calls = [];
    private readonly Dictionary<string, (long First, long Last)> _allocators = [];
    private readonly Dictionary<string, long> _sizes = [];
    /// <summary>The parameters that get their number from an argument of their module, and what is added to it.</summary>
    private readonly Dictionary<string, (string Argument, long More)> _counted = [];
    private readonly HashSet<string> _everShown, _calculated, _assigned = [], _triggers = [];
    private readonly Step _dynamic;

    public DynamicPart(XElement program)
    {
        Program = program;
        var ns = program.Name.Namespace;
        _parameters = ById(program.Descendants(ns + "Parameter"));
        _references = ById(program.Descendants(ns + "ParameterRef"));
        _everShown = [];
        _calculated = [.. program.Descendants(ns + "ParameterCalculation").Descendants(ns + "ParameterRefRef").Select(e => (string?)e.Attribute("RefId")).OfType<string>()];
        _modules = [];
        foreach (var m in program.Descendants(ns + "ModuleDef"))
            if ((string?)m.Attribute("Id") is { } id && m.Element(ns + "Dynamic") is { } d) _modules[id] = Read(d);
        _dynamic = program.Element(ns + "Dynamic") is { } dynamic ? Read(dynamic) : new Step { Element = program };
        if (_modules.Count == 0) return;
        foreach (var (id, r) in _references)
            if (_parameters.GetValueOrDefault((string?)r.Attribute("RefId") ?? "") is { } p && (string?)p.Attribute("BaseValue") is { } argument && Whole(Own(id)) is { } value)
                _counted[id] = (argument, value - (Least(program.Descendants(ns + "ParameterType").FirstOrDefault(t => (string?)t.Attribute("Id") == (string?)p.Attribute("ParameterType"))) ?? 0));
        foreach (var a in program.Descendants(ns + "Allocator")) if ((string?)a.Attribute("Id") is { } id) _allocators[id] = (Whole((string?)a.Attribute("Start")) ?? 0, Whole((string?)a.Attribute("maxInclusive")) ?? long.MaxValue);
        foreach (var a in program.Descendants(ns + "Argument")) if ((string?)a.Attribute("Id") is { } id && Whole((string?)a.Attribute("Allocates")) is { } size and > 0) _sizes[id] = size;
    }

    public XElement Program { get; }

    private static Dictionary<string, XElement> ById(IEnumerable<XElement> all)
    {
        var d = new Dictionary<string, XElement>();
        foreach (var e in all) if ((string?)e.Attribute("Id") is { } id) d[id] = e;
        return d;
    }

    private Step Read(XElement e)
    {
        var s = new Step { Element = e };
        (s.Kind, s.Id, s.By) = e.Name.LocalName switch
        {
            "choose" => (Kind.Choose, "", (string?)e.Attribute("ParamRefId") ?? ""),
            "ParameterRefRef" => (Kind.Parameter, (string?)e.Attribute("RefId") ?? "", null),
            "ComObjectRefRef" => (Kind.Object, (string?)e.Attribute("RefId") ?? "", null),
            "Assign" => (Kind.Assign, (string?)e.Attribute("TargetParamRefRef") ?? "", (string?)e.Attribute("SourceParamRefRef")),
            "Rename" => (Kind.Rename, (string?)e.Attribute("RefId") ?? "", null),
            "Module" or "SubModule" => (Kind.Module, (string?)e.Attribute("Id") ?? "", (string?)e.Attribute("RefId")),
            "Repeat" => (Kind.Repeat, (string?)e.Attribute("Id") ?? "", (string?)e.Attribute("ParameterRefId")),
            "Dynamic" or "when" => (Kind.Other, "", (string?)null),
            _ => (Kind.Named, (string?)e.Attribute("Id") ?? "", null),
        };
        if (s.Kind == Kind.Parameter) _everShown.Add(s.Id);
        if (s.Kind == Kind.Assign) _assigned.Add(s.Id);
        if (s.Kind is Kind.Choose or Kind.Repeat && s.By != null) _triggers.Add(s.By);
        if (s.Kind == Kind.Module)
        {
            s.Given = [.. e.Elements().Where(a => a.Name.LocalName is "NumericArg" or "TextArg").Select(a =>
                new Given((string?)a.Attribute("RefId") ?? "", (string?)a.Attribute("AllocatorRefId"), (string?)a.Attribute("BaseValue"), (string?)a.Attribute("Value")))];
            _calls[s.Id] = s;
        }
        if (e.Name.LocalName == "when")
        {
            if ((string?)e.Attribute("test") is { Length: > 0 } test) s.Test = Parse(test);
            s.IsDefault = (string?)e.Attribute("default") is "true" or "1";
        }
        // The rows and columns of a table are no part of what is in it.
        if (e.HasElements && s.Kind is not Kind.Module) s.Children = [.. e.Elements().Where(c => c.Name.LocalName is not "Rows" and not "Columns").Select(Read)];
        return s;
    }

    /// <summary>The part of a program that a part of an instance of a module is made from: MD-1_M-2_MI-1_O-3 is made from MD-1_O-3.</summary>
    public static string Definition(string id) => id.Contains("_MI-", StringComparison.Ordinal) ? Instances().Replace(Inner().Replace(id, ""), "") : id;

    // A module in a module is called MD-1_M-2_MI-1_SM-3_M-1_MI-1, and its parts are defined as MD-1_SM-3_O-2.
    [GeneratedRegex(@"_M-\d+_MI-\d+(?=_|$)")] private static partial Regex Instances();
    [GeneratedRegex(@"(?<=_MD-\d+)_M-\d+_MI-\d+(?=_SM-)")] private static partial Regex Inner();

    /// <summary>The instance of a module that a reference is in, or nothing.</summary>
    internal static string Instance(string reference)
    {
        var at = reference.LastIndexOf("_MI-", StringComparison.Ordinal);
        return at < 0 ? "" : reference[..(reference.IndexOf('_', at + 1) is >= 0 and var end ? end : reference.Length)];
    }

    /// <summary>What stands for a part of a definition in the instance of a module that a reference is in, or in one around it.</summary>
    internal static string Beside(string reference, string definition)
    {
        for (var at = Instance(reference); at.Length > 0; at = at.LastIndexOf("_SM-", StringComparison.Ordinal) is >= 0 and var sub ? Instance(at[..sub]) : "")
            if (Definition(at) is var made && definition.StartsWith(made + "_", StringComparison.Ordinal)) return at + definition[made.Length..];
        return definition;
    }

    /// <summary>Whether there are values with which the user sees it, of whatever kind.</summary>
    public bool IsEverShown(string reference) => _everShown.Contains(Definition(reference));
    /// <summary>Whether the program itself gives it a value sometimes.</summary>
    public bool IsAssigned(string reference) => _assigned.Contains(Definition(reference));
    public bool Knows(string reference) => _references.ContainsKey(Definition(reference));
    public XElement? Reference(string reference) => _references.GetValueOrDefault(Definition(reference));
    public XElement? Parameter(string reference) => Reference(reference) is { } r && (string?)r.Attribute("RefId") is { } p ? _parameters.GetValueOrDefault(p) : null;

    /// <summary>The value of a parameter where the device has none of its own.</summary>
    /// <param name="values">Tells what the modules of the device were made with, for the parameters that get their number from there.</param>
    public string Default(string reference, DeviceValues? values = null)
    {
        var definition = Definition(reference);
        return values != null && _counted.TryGetValue(definition, out var c) && Count(c, values.Arguments.GetValueOrDefault(Beside(reference, c.Argument))) is { } number ? number : Own(definition);
    }

    private string Own(string definition) =>
        _references.GetValueOrDefault(definition) is not { } r ? "" : (string?)r.Attribute("Value") ?? ((string?)r.Attribute("RefId") is { } p && _parameters.TryGetValue(p, out var parameter) ? (string?)parameter.Attribute("Value") ?? "" : "");

    public string Value(string reference, DeviceValues values) => values.TryGetValue(reference, out var v) ? v : Default(reference, values);

    // ------------------------------------------------------------ the numbers of modules

    /// <summary>
    /// What an argument makes of the value of a parameter. The documentation of the SDK only says that the argument moves the value.
    /// In the programs of all makers that use it the value is the least one of its type, such as 1 of 1 to 64, and the conditions
    /// count from the argument itself: the first module has the argument 1, and 1 is what is asked for, not 2.
    /// </summary>
    private static string? Count((string Argument, long More) c, string? argument) => Whole(argument) is { } n ? (n + c.More).ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>Whether a parameter is just the argument of its module. No program is known that adds something to it, and so nobody has seen what ETS makes of that.</summary>
    internal bool IsArgument(string reference) => _counted.TryGetValue(Definition(reference), out var c) && c.More == 0;

    private static long? Whole(string? text) => long.TryParse(text, CultureInfo.InvariantCulture, out var n) ? n : null;
    private static long? Least(XElement? type) => type?.Elements().FirstOrDefault() is not { } t ? null
        : t.Name.LocalName == "TypeRestriction" ? t.Elements().Select(e => Whole((string?)e.Attribute("Value"))).Min() : Whole((string?)t.Attribute("minInclusive"));

    /// <summary>What a module gets for an argument when it comes into use.</summary>
    /// <returns>Nothing when the program has no room for one more.</returns>
    private string? Next(Given given, ModuleScope? outer, Pass pass)
    {
        if (given.Allocator is { } allocator && _allocators.TryGetValue(allocator, out var room))
        {
            if (!pass.Taken.TryGetValue(allocator, out var taken)) pass.Taken[allocator] = taken = [.. (pass.Values.Noted.Taken ??= Taken(pass.Values.Noted)).GetValueOrDefault(allocator) ?? []];
            for (var n = room.First; n <= room.Last; n += _sizes.GetValueOrDefault(given.Argument, 1)) if (taken.Add(n)) return n.ToString(CultureInfo.InvariantCulture);
            return null;
        }
        if (given.Base is not { } from) return given.Value ?? "";
        return ((Whole(pass.Arguments.GetValueOrDefault(outer?.In(from) ?? from)) ?? 0) + (Whole(given.Value) ?? 0)).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The numbers that are taken from each allocator. A module may be called in several places, and each of them can count for itself: the groups and the devices of a gateway.</summary>
    private Dictionary<string, HashSet<long>> Taken(ModuleArguments noted)
    {
        var all = new Dictionary<string, HashSet<long>>();
        foreach (var (id, value) in noted)
            if (Whole(value) is { } n && Instance(id) is { Length: > 0 } name && _calls.TryGetValue(Definition(name[..name.LastIndexOf("_MI-", StringComparison.Ordinal)]), out var call)
                && Definition(id) is var argument && Array.Find(call.Given, g => g.Argument == argument)?.Allocator is { } allocator)
                (all.TryGetValue(allocator, out var taken) ? taken : all[allocator] = []).Add(n);
        return all;
    }

    // ------------------------------------------------------------ what is shown

    /// <param name="values">The values that the device has, by the full identifiers of the references.</param>
    public Shown Evaluate(DeviceValues values)
    {
        var last = Settle(values, Seen(values), true);
        if (last.Renames.Count > 0) foreach (var n in last.Root!.All) n.Renamed = last.Renames.GetValueOrDefault(n.Id);
        return new Shown(last.Root!) { Whens = last.Whens, Assignments = last.Assignments, Modules = last.Modules, Arguments = last.Arguments };
    }

    /// <summary>Repeats the evaluation until it shows the parameters that it takes for shown.</summary>
    private Pass Settle(DeviceValues values, HashSet<string>? seen, bool builds)
    {
        Pass? before = null;
        for (var i = 0; i < 8; i++)
        {
            var pass = new Pass(values, before, seen);
            Walk(_dynamic, pass, null, null, null);
            if (before != null && pass.Parameters.SetEquals(before.Parameters) && pass.Targets.SetEquals(before.Targets)) break;
            before = pass;
        }
        if (!builds) return before!;
        var last = new Pass(values, before, seen) { Builds = true, Root = new ViewNode(_dynamic.Element, "", null) };
        Walk(_dynamic, last, null, last.Root, null);
        return last;
    }

    /// <summary>
    /// The parameters that were shown on the way to these values. ETS begins without the values that a program gives
    /// itself, assigns them one after the other, and what has been shown once keeps its value when it is hidden again.
    /// </summary>
    private HashSet<string>? Seen(DeviceValues values)
    {
        if (_assigned.Count == 0) return null;
        bool IsOwn(string reference) => Definition(reference) is var d && _assigned.Contains(d) && !_everShown.Contains(d);
        var now = new DeviceValues(values.Where(v => !IsOwn(v.Key)), values.Noted);
        var seen = new HashSet<string>();
        var done = new HashSet<(XElement, string?)>();
        for (var round = 0; round < 32; round++)
        {
            var pass = Settle(now, seen, true);
            now.Arguments = pass.Arguments;
            seen.UnionWith(pass.Parameters);
            var isChanged = false;
            foreach (var a in pass.Assignments)
            {
                if (a.When == null || done.Contains((a.When, a.Module)) || !IsOwn(a.Target)) continue;
                var value = a.Value ?? Value(a.Source ?? "", now);
                if (Value(a.Target, now) == value) continue;
                now[a.Target] = value;
                isChanged = true;
                if (_triggers.Contains(Definition(a.Target))) seen.UnionWith(Settle(now, seen, false).Parameters);
            }
            done.UnionWith(pass.Whens);
            if (!isChanged) break;
        }
        return seen;
    }

    private void Walk(Step at, Pass pass, ModuleScope? scope, ViewNode? node, XElement? when)
    {
        foreach (var s in at.Children)
        {
            ViewNode? Add()
            {
                if (node == null) return null;
                var n = new ViewNode(s.Element, scope?.In(s.Id) ?? s.Id, scope);
                node.Children.Add(n);
                return n;
            }
            switch (s.Kind)
            {
                case Kind.Choose:
                    foreach (var w in Active(s, pass, scope))
                    {
                        if (pass.Builds) pass.Whens.Add((w.Element, scope?.Name));
                        Walk(w, pass, scope, node, w.Element);
                    }
                    break;
                case Kind.Parameter: pass.Parameters.Add(scope?.In(s.Id) ?? s.Id); Add(); break;
                case Kind.Assign:
                    pass.Targets.Add(scope?.In(s.Id) ?? s.Id);
                    if (pass.Builds) pass.Assignments.Add(new(when, scope?.Name, scope?.In(s.Id) ?? s.Id, (string?)s.Element.Attribute("Value"), s.By is { } by ? scope?.In(by) ?? by : null));
                    break;
                case Kind.Rename: if (pass.Builds) pass.Renames[scope?.In(s.Id) ?? s.Id] = s.Element; break;
                case Kind.Module: Module(s, null, 1, pass, scope, node); break;
                case Kind.Repeat:
                    var count = s.By is { } parameter ? Value(parameter, scope, pass) : (string?)s.Element.Attribute("Count");
                    for (var i = 1; i <= (int.TryParse(count, out var n) ? Math.Min(n, 1000) : 0); i++)
                        foreach (var m in s.Children) if (m.Kind == Kind.Module) Module(m, s.Element, i, pass, scope, node);
                    break;
                case Kind.Other: Walk(s, pass, scope, node, when); break;
                case Kind.Object: Add(); break;
                default: Walk(s, pass, scope, Add(), when); break;
            }
        }
    }

    private void Module(Step call, XElement? repeat, int turn, Pass pass, ModuleScope? outer, ViewNode? node)
    {
        if (call.By is not { } definition || !_modules.TryGetValue(definition, out var dynamic)) return;
        var scope = new ModuleScope(definition, (outer?.In(call.Id) ?? call.Id) + "_MI-" + turn.ToString(CultureInfo.InvariantCulture), call.Element, repeat, turn, outer);
        foreach (var g in call.Given)
            if (scope.In(g.Argument) is var id && !pass.Arguments.ContainsKey(id) && Next(g, outer, pass) is { } value) pass.Give(id, value);
        if (pass.Builds) pass.Modules.Add(scope);
        Walk(dynamic, pass, scope, node, null);
    }

    /// <summary>The value of a parameter while the evaluation is on its way.</summary>
    private string Value(string definition, ModuleScope? scope, Pass pass) =>
        pass.Values.TryGetValue(scope?.In(definition) ?? definition, out var v) ? v
        : _counted.TryGetValue(definition, out var c) && Count(c, pass.Arguments.GetValueOrDefault(scope?.In(c.Argument) ?? c.Argument)) is { } number ? number : Own(definition);

    private IEnumerable<Step> Active(Step choose, Pass pass, ModuleScope? scope)
    {
        var definition = choose.By!;
        var by = scope?.In(definition) ?? definition;
        var found = false;
        if (_references.ContainsKey(definition) && (pass.Before == null || pass.Before.Contains(by) || pass.Values.ContainsKey(by) || pass.Seen?.Contains(by) == true || pass.AssignedBefore!.Contains(by) || !_everShown.Contains(definition) && !_assigned.Contains(definition) || _calculated.Contains(definition) && !_assigned.Contains(definition)))
        {
            var value = Value(definition, scope, pass);
            double? number = double.TryParse(value, CultureInfo.InvariantCulture, out var n) ? n : null;
            foreach (var w in choose.Children)
                if (w.Test != null && Matches(w.Test, value, number)) { found = true; yield return w; }
        }
        if (found) yield break;
        foreach (var w in choose.Children) if (w.Test == null && w.IsDefault) yield return w;
    }

    private static Condition[] Parse(string test) => [.. test.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(part =>
    {
        var op = Array.Find(["<=", ">=", "!=", "<", ">", "="], o => part.StartsWith(o, StringComparison.Ordinal));
        var text = op == null ? part : part[op.Length..];
        return new Condition(op ?? "=", text, double.TryParse(text, CultureInfo.InvariantCulture, out var n) ? n : null);
    })];

    private static bool Matches(Condition[] test, string value, double? number)
    {
        foreach (var (op, text, wanted) in test)
            if (number is { } v && wanted is { } w)
            {
                if (op switch { "=" => v == w, "!=" => v != w, "<" => v < w, "<=" => v <= w, ">" => v > w, _ => v >= w }) return true;
            }
            else if (op == "=" && value == text || op == "!=" && value != text) return true;
        return false;
    }

    /// <summary>Whether a value meets one of the conditions of a test, such as "1 3 >=7".</summary>
    public static bool Matches(string test, string value) => Matches(Parse(test), value, double.TryParse(value, CultureInfo.InvariantCulture, out var n) ? n : null);
}
