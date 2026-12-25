using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

// What the quick menu finds in the project: each device, group address, line and room, the group objects, and the parameters of
// the device that is chosen. From each of them it goes on to what can be done with it, and to what is in it.
public sealed partial class ProjectView
{
    /// <summary>So long it may take before the menu is there. In a project of the usual size all is ready then.</summary>
    private static readonly TimeSpan AtOnce = TimeSpan.FromMilliseconds(40);

    private ProjectWords? _words;
    private Habits? _usedHere;

    /// <summary>What was used in this project. It lies beside the view of the project, and never in its file.</summary>
    private Habits UsedHere
    {
        get
        {
            var file = ProjectLayout is { } layout ? Path.ChangeExtension(layout, "used.json") : null;
            return _usedHere is { } known && known.File == file ? known : _usedHere = new(file);
        }
    }

    /// <summary>The words of this project. They follow it as long as somebody looks for something.</summary>
    internal ProjectWords? Words
    {
        get
        {
            if (_words?.Project == _model) return _words;
            _words?.Stop();
            _usedHere = null;
            return _words = _model == null ? null : new(_model, Dispatcher, ShowWords);
        }
    }

    // ------------------------------------------------------------ the groups

    /// <summary>All that is in the project. Group objects and parameters come only when their names fit much better: there are very many of them.</summary>
    private IEnumerable<QuickGroup> ProjectThings(Chosen c)
    {
        if (Words is not { } words) yield break;
        // What belongs to the chosen things comes a little earlier than the rest.
        var near = c.Things.SelectMany(t => new[] { t, HomeOf(t) }).OfType<DomObject>().ToHashSet();
        var used = UsedHere.Last.Select(k => (Thing: ThingOf(k), Lift: UsedHere.Lift(k))).Where(u => u.Thing != null).ToList();
        yield return Things("Devices", ShelfOf.Devices);
        yield return Things("Group addresses", ShelfOf.GroupAddresses);
        yield return Things("Areas and lines", ShelfOf.Lines);
        yield return Things("Main and middle groups", ShelfOf.Ranges);
        yield return Things("Buildings and trades", ShelfOf.Buildings);
        if (words.Device is { } device && words.Parameters is { Count: > 0 } parameters)
            yield return new($"Parameters of {device.IndividualAddressString}", words.ParameterWords, i => LineOf(parameters[i])) { When = QuickWhen.Typed, Does = "go to it", Weight = 0.75 };
        yield return Things("Group objects", ShelfOf.GroupObjects, 0.7);
        // A whole address that nobody has comes first. What may be a part of one, or any other number, comes after what is found.
        var number = _model!.Project.GroupAddressStyle == GroupAddressStyle.Free ? Thing.GroupAddress : Thing.None;
        yield return New((Thing.Device | Thing.GroupAddress) & ~number, 1.2);
        yield return New(Thing.Line | Thing.MiddleGroup | number, 0.6);
        QuickGroup New(Thing kinds, double weight) => new("New", t => ByAddress(t, c.Target, kinds) is { } one ? [one] : []) { When = QuickWhen.Typed, Does = "make it", Weight = weight };

        QuickGroup Things(string name, ShelfOf kind, double weight = 1)
        {
            var shelf = words[kind];
            var lifts = new Dictionary<int, double>();
            foreach (var (thing, lift) in used) if (shelf.IndexOf(thing!) is >= 0 and var at) lifts[at] = lift;
            return new(name, shelf.Words, i => LineOf(shelf.Things[i]))
            {
                When = QuickWhen.Typed, Does = "show it", Weight = weight,
                Lift = i => lifts.GetValueOrDefault(i) + (near.Count > 0 && shelf.Homes[i] is { } home && near.Contains(home) ? 0.03 : 0),
            };
        }
    }

    /// <summary>What a thing is in, as far as it matters for what belongs together.</summary>
    private static DomObject? HomeOf(DomObject o) => o switch
    {
        Device d => d.Up<Line>(),
        ComObjectInstanceRef c => c.Parent,
        GroupAddress g => g.Parent,
        _ => null,
    };

    // ------------------------------------------------------------ one line for each

    /// <summary>It is still in the project, and was not deleted meanwhile.</summary>
    private bool IsThere(DomObject o) => _model != null && o.Workspace() == _model && o.IsInProject() && o is not ComObjectInstanceRef { IsActive: false };

    private QuickLine LineOf(DomObject o)
    {
        if (!IsThere(o)) return new("…") { Off = "It is not there any more" };
        return new(TitleOf(o), () => Visit(o)) { Icon = IconOf(o), Details = DetailsOf(o), Next = () => StepFor(new([o])) };
    }

    /// <summary>Shows a thing where the project is shown, with the keyboard on it.</summary>
    private void Visit(DomObject o)
    {
        if (!IsThere(o)) return;
        UsedHere.Note(KeyOf(o));
        SetOverview(false);
        VisitFromPanel(o);
        FocusChosen();
    }

    /// <summary>The address and the name, as the tree has them.</summary>
    private static string TitleOf(DomObject o)
    {
        if (AddressOf(o) is not { } address) return Chosen.NameOf(o);
        var name = o switch { Device d => ProjectTree.NameOf(d), GroupAddress g => g.Name, Area a => a.Name, Line l => l.Name, GroupRange r => r.Name, _ => null };
        return string.IsNullOrEmpty(name) ? address : $"{address}  {name}";
    }

    private static string? AddressOf(DomObject o) => o switch
    {
        Device d => d.IndividualAddressString,
        GroupAddress g => g.AddressString,
        Area a => $"{a.Address}",
        Line l => l.AddressString,
        GroupRange r => ProjectTree.NumberOf(r, r.Workspace().Project.GroupAddressStyle),
        _ => null,
    };

    private static ImageSource IconOf(DomObject o) => o is BuildingPart b ? EtsIcons.Of(b.Type) : IconOf(new Chosen([o]));

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct());

    /// <summary>Where it is and what it is, in a few words.</summary>
    private static string DetailsOf(DomObject o)
    {
        static string? Some(int count, string one, string? many = null) => count == 0 ? null : $"{count} {(count == 1 ? one : many ?? one + "s")}";
        switch (o)
        {
            case Device d:
                var product = d.Product;
                return Join(d.Building is { } room ? ProjectWords.PlaceOf(room) : null, string.IsNullOrEmpty(d.Name) ? null : product?.Text, product?.OrderNumber, d.Description);
            case GroupAddress g: return Join(g.Parent is { } range ? ProjectWords.NameOf(range) : null, Tables.NameOf(g.DatapointTypeObject), g.Description);
            case ComObjectInstanceRef c: return Join(Chosen.NameOf(c.Parent), Workbench.LinksOf(c), c.Description);
            case Area a: return Join(Some(a.Lines.Count, "line"), a.Description);
            case Line l: return Join(l.Parent?.Name, Some(l.Segments.Of<Segment>().Sum(s => s.Devices.Count), "device"), l.Description);
            case Segment s: return Join(s.Parent?.Name, Some(s.Devices.Count, "device"), s.Description);
            case GroupRange r: return Join(r.ParentRange?.Name, Some(r.GroupRanges.Count, r.ParentRange == null ? "middle group" : "group"), Some(r.GroupAddresses.Count, "group address", "group addresses"), r.Description);
            case BuildingPart b:
                return Join(b.ParentBuildingPart is { } above ? ProjectWords.PlaceOf(above) : null, b.Number, Some(b.BuildingParts.Count, "part"), Some(b.BuildingFunctions.Count, "function"), Some(b.Devices.Count, "device"), b.Description);
            case BuildingFunction f: return Join(f.ParentBuildingPart is { } part ? ProjectWords.PlaceOf(part) : null, f.FunctionType?.Text, f.Description);
            case Trade t: return Join(t.ParentTrade?.Name, t.Number, Some(t.Trades.Count, "trade"), Some(t.Devices.Count, "device"), t.Description);
            default: return "";
        }
    }

    // ------------------------------------------------------------ what was used here

    private static string KeyOf(DomObject o) => o is ComObjectInstanceRef c ? $"{c.Parent.Id}|{c.ReferenceId()}" : o.Id;

    /// <summary>What a key stands for, when it is still there.</summary>
    private DomObject? ThingOf(string key)
    {
        if (_model is not { } m) return null;
        var at = key.IndexOf('|');
        if (at < 0) return m.Find(key) is { } thing && IsThere(thing) ? thing : null;
        return m.Find(key[..at]) is Device d && IsThere(d) ? d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().FirstOrDefault(o => o.ReferenceId() == key[(at + 1)..]) : null;
    }

    // ------------------------------------------------------------ what is in a thing

    /// <summary>What a thing has in it, and what it is linked with. So one goes from a device to its group objects, to their group addresses, and to the other devices there.</summary>
    private IEnumerable<QuickGroup> Inside(DomObject o)
    {
        switch (o)
        {
            case Device d:
                yield return Some("Group objects", d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>(), LinkedLine);
                yield return Some("Group addresses", d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().SelectMany(GroupsOf).Distinct().OrderBy(g => g.Address));
                yield return Some("Where it is", [d.Up<Line>(), d.Building, d.Trade]);
                break;
            case ComObjectInstanceRef c:
                yield return Some("Linked with", GroupsOf(c));
                yield return Some("Where it is", [c.Parent]);
                break;
            case GroupAddress g:
                yield return Some("Linked with", g.Connectors.Of<Connector>().Select(c => c.Parent).Distinct(), ObjectLine);
                yield return Some("Where it is", [g.Parent, .. Functions.Of(g).Select(u => u.Function).Distinct()]);
                break;
            case Area a:
                yield return Some("Lines", a.Lines.Of<Line>().OrderBy(l => l.Address));
                yield return Some("Devices", new Chosen([a]).Devices);
                break;
            case Line l:
                if (l.Segments.Count > 1) yield return Some("Segments", l.Segments.Of<Segment>());
                yield return Some("Devices", new Chosen([l]).Devices);
                yield return Some("Where it is", [l.Parent]);
                break;
            case Segment s:
                yield return Some("Devices", new Chosen([s]).Devices);
                yield return Some("Where it is", [s.Parent]);
                break;
            case GroupRange r:
                yield return Some(r.ParentRange == null ? "Middle groups" : "Groups", r.GroupRanges.Of<GroupRange>().OrderBy(n => n.RangeStart));
                yield return Some("Group addresses", AllIn(r));
                yield return Some("Where it is", [r.ParentRange]);
                break;
            case BuildingPart b:
                yield return Some("Parts", b.BuildingParts.Of<BuildingPart>());
                yield return Some("Functions", b.BuildingFunctions.Of<BuildingFunction>());
                yield return Some("Devices", new Chosen([b]).Devices);
                yield return Some("Where it is", [b.ParentBuildingPart]);
                break;
            case BuildingFunction f:
                yield return Some("Group addresses", f.GroupAddressRefs.Of<GroupAddressRef>().Select(r => r.GroupAddress));
                yield return Some("Where it is", [f.ParentBuildingPart]);
                break;
            case Trade t:
                yield return Some("Trades", t.Trades.Of<Trade>());
                yield return Some("Devices", new Chosen([t]).Devices);
                yield return Some("Where it is", [t.ParentTrade]);
                break;
        }
        QuickGroup Some(string name, IEnumerable<DomObject?> things, Func<DomObject, QuickLine>? line = null)
        {
            DomObject[] all = [.. things.OfType<DomObject>()];
            return new(name, [.. all.Select(t => new Words(TitleOf(t), (DetailsOf(t), 0.6), (t is ComObjectInstanceRef c ? LinkedWith(c) : null, 0.6)))], i => (line ?? LineOf)(all[i])) { Does = "show it" };
        }
        // Here the devices are what matters, for all of them have the same group address.
        QuickLine ObjectLine(DomObject o)
        {
            var (line, c) = (LineOf(o), (ComObjectInstanceRef)o);
            return line.Off != null ? line : new(Chosen.NameOf(c.Parent), line.Act) { Icon = Icons.Device, Details = Chosen.NameOf(c), Next = line.Next };
        }
        // And here all of them are in one device, so it is told what they are linked with.
        QuickLine LinkedLine(DomObject o)
        {
            var line = LineOf(o);
            if (line.Off == null) line.Details = LinkedWith((ComObjectInstanceRef)o);
            return line;
        }
        static string LinkedWith(ComObjectInstanceRef c) => string.Join(", ", GroupsOf(c).Select(g => $"{g}"));
        static IEnumerable<GroupAddress> GroupsOf(ComObjectInstanceRef c) => c.Connectors.Of<Connector>().Select(l => l.GroupAddress).Where(g => g != null);
        static IEnumerable<GroupAddress> AllIn(GroupRange r) => r.GroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address).Concat(r.GroupRanges.Of<GroupRange>().OrderBy(n => n.RangeStart).SelectMany(AllIn));
    }

    // ------------------------------------------------------------ parameters

    private QuickLine LineOf(PlacedParameter p)
    {
        var (item, format) = (p.Item, p.Item.Format);
        var value = format.IsCheckBox ? item.Value == "0" ? "off" : "on" : format.Show(item.Value);
        var line = new QuickLine(item.Label, () => GoTo(p)) { Icon = Icons.Parameters, Details = p.Path, Note = item.Unit.Length > 0 && value.Length > 0 ? $"{value} {item.Unit}" : value };
        // Where one chooses from a list, that can be done right here.
        var choices = format.IsCheckBox ? [new("1", "on"), new("0", "off")] : format.Choices;
        if (choices.Count > 0 && !item.IsReadOnly) line.Next = () => new(item.Label, new QuickGroup(p.Path, choices.Select(c => new QuickLine(c.Text, () => Set(p, c.Value)) { Note = c.Value == item.Value ? "now" : null }))
        {
            Does = "take it", Now = choices.ToList().FindIndex(c => c.Value == item.Value),
        }) { Hint = $"{Chosen.NameOf(p.Device)}: another value" };
        return line;
    }

    private void Set(PlacedParameter p, string value) => Try(() =>
    {
        if (!IsThere(p.Device) || p.Device.Workspace().File.Configuration(p.Device.Element()) is not { } device) return;
        device.Set([new(p.Item.Reference, value)]);
        Word.Text = $"{p.Item.Label}: {p.Item.Format.Show(value)}";
    });

    /// <summary>Shows the page with the parameter, and puts the keyboard into its field.</summary>
    private void GoTo(PlacedParameter p)
    {
        if (!IsThere(p.Device)) return;
        SetOverview(false);
        EditParameters(new([p.Device]));
        Parameters.GoTo(p.Item.Reference, true);
    }
}
