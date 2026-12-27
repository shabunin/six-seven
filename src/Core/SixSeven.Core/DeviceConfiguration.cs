using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>What a program is made of, worked out once for all devices that have it.</summary>
public sealed class ProgramPart
{
    private readonly Dictionary<string, XElement> _types = [];
    private readonly Dictionary<string, ValueFormat> _formats = [];
    private readonly List<XElement> _calculations, _validations;
    private Dictionary<XElement, int>? _places;

    public ProgramPart(XElement program, Translations? texts = null)
    {
        Xml = program;
        Texts = texts ?? new Translations(program.Document!, CultureInfo.CurrentUICulture);
        Dynamic = new DynamicPart(program);
        foreach (var e in program.Descendants().Where(e => e.Name.LocalName == "ParameterType")) if ((string?)e.Attribute("Id") is { } id) _types[id] = e;
        _calculations = [.. program.Descendants().Where(e => e.Name.LocalName == "ParameterCalculation")];
        _validations = [.. program.Descendants().Where(e => e.Name.LocalName == "ParameterValidation")];
        Scripts = new ProgramScripts(program, Format, r => (string?)Dynamic.Reference(r)?.Attribute("Name") ?? (string?)Dynamic.Parameter(r)?.Attribute("Name") ?? "");
        TextEncodingName = (string?)program.Elements().Where(e => e.Name.LocalName == "Static").Elements().FirstOrDefault(e => e.Name.LocalName == "Options")?.Attribute("TextParameterEncoding") ?? "";
        TextEncoding = EncodingOf(TextEncodingName);
    }

    /// <summary>How the program says that its texts are written into the device. Empty when it does not say.</summary>
    public string TextEncodingName { get; }

    /// <summary>
    /// How the texts of the parameters become bytes. It is asked in one place, so that a text is as long for who sets it
    /// as for the device, and is read from the memory as it was written. Null when the program names a way that is not known here.
    /// </summary>
    public System.Text.Encoding? TextEncoding { get; }

    private static System.Text.Encoding? EncodingOf(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "" or "utf-8": return System.Text.Encoding.UTF8;
            // A device takes the bytes above 127 as they come.
            case "iso-8859-1" or "latin1" or "us-ascii": return System.Text.Encoding.Latin1;
        }
        try { return System.Text.Encoding.GetEncoding(name); }
        // .NET itself knows few names. The others are in a table that nobody has turned on for the whole program.
        catch (ArgumentException) { return System.Text.CodePagesEncodingProvider.Instance.GetEncoding(name); }
    }

    public XElement Xml { get; }
    public string Id => (string)Xml.Attribute("Id")!;
    public DynamicPart Dynamic { get; }
    public Translations Texts { get; }
    internal ProgramScripts Scripts { get; }

    /// <summary>Whether the settings are made in a window of the manufacturer that runs only inside ETS. Some or all of them may be in data that nobody else can read.</summary>
    public bool HasOwnWindow => Plugin("EtsUiPlugin");
    /// <summary>Whether a program of the manufacturer that runs only inside ETS loads the device.</summary>
    public bool HasDownloadPlugin => Plugin("EtsDownloadPlugin");
    private bool Plugin(string name) => Xml.Elements().Where(e => e.Name.LocalName == "Static").Elements().Any(e => e.Name.LocalName == "Extension" && (string?)e.Attribute(name) is { Length: > 0 });
    internal IReadOnlyList<XElement> Calculations => _calculations;
    internal IReadOnlyList<XElement> Validations => _validations;

    /// <summary>What stands before a parameter in its dialog.</summary>
    public string? TextOf(string reference) => Texts.Read(Dynamic.Reference(reference), "Text") ?? Texts.Read(Dynamic.Parameter(reference), "Text");

    /// <summary>The same for a list of changes, where nobody knows what fills the gaps in it.</summary>
    public string? PlainTextOf(string reference) => TextOf(reference) is { } text && ParameterPages.WithoutGaps(text).Trim(' ', ':') is { Length: > 0 } plain ? plain : null;

    /// <summary>What stands behind the value of a parameter, such as its unit.</summary>
    public string SuffixOf(string reference) => Texts.Read(Dynamic.Reference(reference), "SuffixText") ?? Texts.Read(Dynamic.Parameter(reference), "SuffixText") ?? "";

    /// <summary>The type of the parameter that a reference is for.</summary>
    public ValueFormat Format(string reference)
    {
        var type = (string?)Dynamic.Parameter(reference)?.Attribute("ParameterType") ?? "";
        return _formats.TryGetValue(type, out var f) ? f : _formats[type] = new ValueFormat(_types.GetValueOrDefault(type), Texts, TextEncoding);
    }

    /// <summary>Whether two values of a parameter are the same, however the numbers are written.</summary>
    public bool IsSame(string reference, string a, string b) =>
        a == b || Format(reference).Kind is ValueKind.Number or ValueKind.Float or ValueKind.Time
        && double.TryParse(a, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, CultureInfo.InvariantCulture, out var y) && Math.Abs(x - y) <= 1e-12 * Math.Max(Math.Abs(x), Math.Abs(y));

    /// <summary>None: nobody sees it. Read: the user sees it and cannot change it.</summary>
    public string Access(string reference) => (string?)Dynamic.Reference(reference)?.Attribute("Access") ?? (string?)Dynamic.Parameter(reference)?.Attribute("Access") ?? "ReadWrite";

    /// <summary>The identifier as the parts of the program have it: newer projects leave out the program.</summary>
    public string Full(string id) => id.StartsWith(Id + "_", StringComparison.Ordinal) ? id : id.StartsWith("M-", StringComparison.Ordinal) && id.Contains("_A-", StringComparison.Ordinal) ? id : Id + "_" + id;
    public string Short(string id) => id.StartsWith(Id + "_", StringComparison.Ordinal) ? id[(Id.Length + 1)..] : id;

    /// <summary>What the project has for the instances of the modules of a device.</summary>
    internal ModuleArguments ArgumentsOf(XElement device)
    {
        var all = new ModuleArguments();
        foreach (var m in device.Elements().Where(e => e.Name.LocalName == "ModuleInstances").Elements())
        {
            var name = Full((string?)m.Attribute("Id") ?? "");
            var made = DynamicPart.Definition(name);
            foreach (var a in m.Descendants().Where(e => e.Name.LocalName == "Argument"))
                if (Full((string?)a.Attribute("RefId") ?? "") is var id && id.StartsWith(made + "_", StringComparison.Ordinal) && (string?)a.Attribute("Value") is { } value) all[name + id[made.Length..]] = value;
        }
        return all;
    }

    /// <summary>How ETS names an instance of a module by the places of the elements that bring it: 215x3 216x1.</summary>
    internal string RepeatIndex(ModuleScope m)
    {
        if (_places == null)
        {
            _places = [];
            foreach (var d in Xml.Descendants().Where(e => e.Name.LocalName == "Dynamic"))
                foreach (var (e, i) in d.DescendantsAndSelf().Select((e, i) => (e, i))) _places[e] = i;
        }
        string Of(XElement e, int turn) => string.Create(CultureInfo.InvariantCulture, $"{_places.GetValueOrDefault(e)}x{turn}");
        return string.Join(' ', new[] { m.Outer == null ? null : RepeatIndex(m.Outer), m.Repeat == null ? null : Of(m.Repeat, m.Turn), Of(m.Call, 1) }.Where(s => s != null));
    }
}

/// <summary>A parameter that has got another value: by the user, or by the program itself.</summary>
public sealed record ParameterChange(string Reference, string Value, bool IsOwn);

/// <summary>The parameters of one device: changes them as the dialog of ETS does, with all that follows from it.</summary>
public sealed class DeviceConfiguration(KnxProject file, XElement device, ProgramPart program)
{
    private DynamicPart Dynamic => program.Dynamic;

    /// <summary>The values that the project has for the device, by the full identifiers of the references.</summary>
    public DeviceValues Values()
    {
        var values = new DeviceValues([], program.ArgumentsOf(device));
        foreach (var e in Instances()) if ((string?)e.Attribute("Value") is { } v) values[program.Full((string)e.Attribute("RefId")!)] = v;
        return values;
    }

    private IEnumerable<XElement> Instances() => device.Element(file.Ns + "ParameterInstanceRefs")?.Elements().Where(e => e.Attribute("RefId") != null) ?? [];

    /// <summary>What the values bring up, and the pages that the user sees of it.</summary>
    public Shown Shown() => Dynamic.Evaluate(Values());
    public IReadOnlyList<ParameterPage> Pages()
    {
        var values = Values();
        var shown = Evaluate(values);
        return new ParameterPages(file, device, program, values).Build(shown);
    }

    private Shown Evaluate(DeviceValues values)
    {
        var shown = Dynamic.Evaluate(values);
        values.Arguments = shown.Arguments;
        return shown;
    }

    /// <summary>Sets parameters.</summary>
    /// <param name="wanted">The values as the file has them, by the references.</param>
    /// <param name="isFree">Whether hidden parameters may be set too, and those that are only to be read.</param>
    /// <exception cref="ValueException">A value is not allowed; nothing has been changed then.</exception>
    public IReadOnlyList<ParameterChange> Set(IEnumerable<KeyValuePair<string, string>> wanted, bool isFree = false)
    {
        var (values, all) = (Values(), new List<ParameterChange>());
        // That takes the longest with large programs, and there are apps that set thousands of values which are there already.
        Shown? before = null, shown = null;
        foreach (var (id, text) in wanted)
        {
            var reference = program.Full(id);
            if (!Dynamic.Knows(reference)) throw new ValueException($"The application program has no parameter {id}.");
            if (!isFree) shown ??= before = Evaluate(values);
            if (!isFree && (!shown!.ParameterSet.Contains(reference) || program.Access(reference) != "ReadWrite")) throw new ValueException($"Parameter {Name(reference)} is not available or read-only.");
            var value = program.Format(reference).Check(text);
            if (program.IsSame(reference, Dynamic.Value(reference, values), value)) continue;
            shown ??= before = Evaluate(values);
            (values, shown) = Apply(values, shown, [new(reference, value, false)], false, all);
            Judge(reference, values, shown);
        }
        if (all.Count > 0) Write(values, before!, shown!, all);
        return all;
    }

    /// <summary>
    /// What ETS does when the dialog of a device is opened for the first time: the values that the program gives itself
    /// are assigned, and the group objects are noted.
    /// </summary>
    public IReadOnlyList<ParameterChange> Open()
    {
        var all = new List<ParameterChange>();
        var (values, shown) = Apply(Values(), null, [], true, all);
        Write(values, all.Count > 0 ? Shown() : shown, shown, all);
        return all;
    }

    /// <summary>Presses a button that the program has among its parameters.</summary>
    public IReadOnlyList<ParameterChange> Press(ViewNode button)
    {
        var values = Values();
        string? Find(string key)
        {
            var full = button.Scope?.In(program.Full(key)) ?? program.Full(key);
            if (Dynamic.Knows(full)) return full;
            return Dynamic.Evaluate(values).Parameters.FirstOrDefault(p => (string?)Dynamic.Parameter(p)?.Attribute("Name") == key);
        }
        return Set(program.Scripts.Press(button.Element, Find, r => Dynamic.Value(r, values)).Select(c => new KeyValuePair<string, string>(c.Reference, c.Value)), true);
    }

    private string Name(string reference) => program.TextOf(reference) ?? reference;

    private static string Beside(string reference, string definition) => DynamicPart.Beside(reference, definition);
    private static string Instance(string reference) => DynamicPart.Instance(reference);

    /// <summary>Takes changes over, with the assignments and calculations that follow, until nothing changes any more.</summary>
    private (DeviceValues, Shown) Apply(DeviceValues values, Shown? before, List<ParameterChange> changes, bool isFresh, List<ParameterChange> all)
    {
        var now = values.Copy();
        var calculated = new Dictionary<(XElement, string), bool>();
        var queue = new Queue<ParameterChange>(changes);
        var whens = before?.Whens ?? [];
        for (var round = 0; round < 32; round++)
        {
            while (queue.TryDequeue(out var c))
            {
                if (program.IsSame(c.Reference, Dynamic.Value(c.Reference, now), c.Value)) continue;
                now[c.Reference] = c.Value;
                all.RemoveAll(o => o.Reference == c.Reference);
                all.Add(c);
                foreach (var follows in Calculated(c.Reference, now, calculated)) queue.Enqueue(follows);
            }
            var after = Evaluate(now);
            foreach (var a in after.Assignments)
            {
                if (a.When == null ? !isFresh || round > 0 : whens.Contains((a.When, a.Module)) || !after.Whens.Contains((a.When, a.Module))) continue;
                if (!Dynamic.Knows(a.Target) || a.Value == null && (a.Source == null || !Dynamic.Knows(a.Source))) continue;
                var value = a.Value ?? Dynamic.Value(a.Source!, now);
                if (!program.IsSame(a.Target, Dynamic.Value(a.Target, now), value)) queue.Enqueue(new(a.Target, value, true));
            }
            whens = after.Whens;
            if (queue.Count == 0) return (now, after);
            calculated.Clear();
        }
        throw new ValueException("The application program assigns its parameters in a loop.");
    }

    /// <summary>What the calculations make of a parameter that has changed.</summary>
    private IEnumerable<ParameterChange> Calculated(string reference, DeviceValues values, Dictionary<(XElement, string), bool> done)
    {
        var definition = DynamicPart.Definition(reference);
        foreach (var c in program.Calculations)
        {
            var (left, right) = program.Scripts.Sides(c);
            var isLeft = left.Exists(l => l.Reference == definition);
            if (!isLeft && !right.Exists(r => r.Reference == definition)) continue;
            // What a calculation has set does not start it again from the other side.
            if (done.TryGetValue((c, Instance(reference)), out var wasLeft) && wasLeft != isLeft) continue;
            done[(c, Instance(reference))] = isLeft;
            foreach (var (r, v) in program.Scripts.Calculate(c, isLeft, r => Dynamic.Value(Beside(reference, r), values)))
            {
                var target = Beside(reference, r);
                if (!program.IsSame(target, Dynamic.Value(target, values), v)) yield return new(target, v, true);
            }
        }
    }

    /// <summary>Asks the checks that the program has for a parameter.</summary>
    private void Judge(string reference, DeviceValues values, Shown shown)
    {
        var definition = DynamicPart.Definition(reference);
        foreach (var v in program.Validations)
        {
            var parts = v.Descendants().Where(e => e.Name.LocalName == "ParameterRefRef").Select(e => (string?)e.Attribute("RefId") ?? "").ToList();
            if (!parts.Contains(definition) || !parts.All(p => shown.ParameterSet.Contains(Beside(reference, p)))) continue;
            if (!program.Scripts.IsValid(v, r => Dynamic.Value(Beside(reference, r), values))) throw new ValueException($"The value of {Name(reference)} is not compatible with: {string.Join(", ", parts.Where(p => p != definition).Select(Name))}.");
        }
    }

    // ------------------------------------------------------------ the file

    private void Write(DeviceValues values, Shown before, Shown shown, List<ParameterChange> changes) => file.History.Do(StepNames.Of("Device.Parameters"), () =>
    {
        if (changes.Count > 0)
        {
            var kept = Instances().GroupBy(e => program.Full((string)e.Attribute("RefId")!)).ToDictionary(g => g.Key, g => g.First());
            foreach (var c in changes)
            {
                // The project has only the values that are not the default.
                var isDefault = program.IsSame(c.Reference, values[c.Reference], Dynamic.Default(c.Reference, values));
                if (!kept.TryGetValue(c.Reference, out var e))
                {
                    if (isDefault) continue;
                    e = new(file.Ns + "ParameterInstanceRef", new XAttribute("RefId", c.Reference));
                    // Whether somebody has set another value meanwhile is asked for each value, and not for what it is in.
                    if (!file.History.IsLate) e.SetAttributeValue("Value", values[c.Reference]);
                    file.Container(device, "ParameterInstanceRefs").Add(e);
                }
                if (!isDefault) { if ((string?)e.Attribute("Value") != values[c.Reference]) e.SetAttributeValue("Value", values[c.Reference]); continue; }
                if (file.History.IsLate) e.SetAttributeValue("Value", null);
                e.Remove();
            }
            if (device.Element(file.Ns + "ParameterInstanceRefs") is { HasElements: false } empty) empty.Remove();
            // What is in the device is not what is in the project any more.
            KnxProject.Changed(device, "ParametersLoaded");
            // The table of the group objects is loaded with the links, and not with the parameters alone.
            if (!before.ObjectSet.SetEquals(shown.ObjectSet)) device.SetAttributeValue("CommunicationPartLoaded", null);
        }
        Follow(shown);
    });

    /// <summary>Works out anew what follows from the parameters, after those of several people have come together.</summary>
    internal void Follow() { if (Follow(Shown())) device.SetAttributeValue("CommunicationPartLoaded", null); }

    /// <returns>Whether other group objects were noted before.</returns>
    private bool Follow(Shown shown)
    {
        WriteModules(shown);
        var isOther = NoteActive(shown);
        var (old, tree) = (device.Element(file.Ns + "GroupObjectTree"), GroupObjectTree.Build(shown, program.Id, file.Ns, file.SchemaVersion == 20));
        if (old == null ? tree == null || !file.HasTrees : tree != null && Same(old, tree)) return isOther;
        old?.Remove();
        if (tree != null) file.Place(device, tree);
        return isOther || old != null;
    }

    /// <summary>Notes in the group objects which of them there are, in projects of the versions that have it there.</summary>
    public void NoteActive() { if (file.NotesActive) NoteActive(Shown()); }

    private bool NoteActive(Shown shown)
    {
        if (!file.NotesActive) return false;
        var (missing, isOther) = (shown.Objects.Distinct().ToList(), false);
        foreach (var e in device.Element(file.Ns + "ComObjectInstanceRefs")?.Elements() ?? [])
        {
            if ((string?)e.Attribute("RefId") is not { } id) continue;
            var isActive = shown.ObjectSet.Contains(program.Full(id));
            if (isActive) missing.Remove(program.Full(id));
            var was = (string?)e.Attribute("IsActive");
            if (was != null && was is "true" or "1" == isActive) continue;
            isOther |= was != null;
            e.SetAttributeValue("IsActive", file.YesNo(isActive));
        }
        foreach (var id in missing) file.Container(device, "ComObjectInstanceRefs").Add(new XElement(file.Ns + "ComObjectInstanceRef", new XAttribute("RefId", id), new XAttribute("IsActive", file.YesNo(true))));
        return isOther;
    }

    /// <summary>Whether two notes of the group objects say the same; ETS has an order of its own.</summary>
    private static bool Same(XElement a, XElement b)
    {
        static string Text(XElement e) => $"{e.Name.LocalName} {e.Attribute("Type")?.Value} {e.Attribute("RefId")?.Value} {string.Join(' ', (e.Attribute("GroupObjectInstances")?.Value ?? "").Split(' ').Order(StringComparer.Ordinal))}({string.Join(',', e.Elements().Select(Text))})";
        return Text(a) == Text(b);
    }

    /// <summary>Notes the instances of modules that have come into use, each with numbers of its own from the allocators.</summary>
    private void WriteModules(Shown shown)
    {
        if (shown.Modules.Count == 0) return;
        var known = (device.Element(file.Ns + "ModuleInstances")?.Elements() ?? []).Select(e => program.Full((string?)e.Attribute("Id") ?? "")).ToHashSet();
        foreach (var m in shown.Modules)
        {
            if (!known.Add(m.Name)) continue;
            var arguments = new XElement(file.Ns + "Arguments");
            foreach (var id in m.Call.Elements().Where(a => a.Name.LocalName is "NumericArg" or "TextArg").Select(a => (string)a.Attribute("RefId")!))
                arguments.Add(new XElement(file.Ns + "Argument", new XAttribute("RefId", program.Short(id)), new XAttribute("Value", shown.Arguments.GetValueOrDefault(m.In(id)) ?? throw new ValueException("The maximum number of modules of the application program is reached."))));
            file.Container(device, "ModuleInstances").Add(new XElement(file.Ns + "ModuleInstance", new XAttribute("Id", program.Short(m.Name)), new XAttribute("RefId", program.Short((string)m.Call.Attribute("Id")!)), new XAttribute("RepeatIndex", program.RepeatIndex(m)), arguments));
        }
    }
}
