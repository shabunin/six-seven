using System.Collections.ObjectModel;
using System.Windows.Controls;
using System.Windows.Media;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>How the cells of a column look.</summary>
public enum ColumnLook
{
    /// <summary>Text from the left.</summary>
    Text,
    /// <summary>A few signs in the middle of a narrow column: a letter, a check or a dash.</summary>
    Sign,
    /// <summary>A shield where the thing is secured.</summary>
    Shield,
    /// <summary>The group addresses of an object, each as a chip of its own.</summary>
    Links,
    /// <summary>What of a device is loaded, as a row of chips: green when it is, grey when it is not.</summary>
    Chips,
    /// <summary>Bytes in hex, in the font of one width.</summary>
    Code,
}

/// <summary>A column of a table: what stands above it, the property of the rows, its part of the width, and whether the user may write into it.</summary>
public sealed record Column(string Header, string Property, double Width = 1, bool CanEdit = false)
{
    public ColumnLook Look { get; init; }
    /// <summary>It is not there until the user asks for it.</summary>
    public bool IsExtra { get; init; }
    /// <summary>The property that tells the order, when the text would sort wrongly: 1.1.10 comes after 1.1.2.</summary>
    public string? Order { get; init; }
    /// <summary>What the column means, when its heading is only a few letters.</summary>
    public string? Tip { get; init; }
    /// <summary>A text that there is always room for, when it is longer than the heading.</summary>
    public string? Sample { get; init; }

    /// <summary>A narrow column with a sign in each row.</summary>
    internal static Column Sign(string header, string property, string tip, bool isExtra = false) => new(header, property, 0) { Look = ColumnLook.Sign, Tip = tip, IsExtra = isExtra };
    internal static Column Secure() => new("Security", nameof(Row.IsSecure), 0) { Look = ColumnLook.Shield, Tip = "Secured with KNX Data Secure" };
}

public abstract class Row(DomObject of) : Observable
{
    /// <summary>The object that the row shows.</summary>
    public DomObject Of { get; } = of;

    /// <summary>The heading that the row stands under, when a table shows several things at once.</summary>
    public virtual string Group => "";
    public virtual bool IsSecure => false;

    private IReadOnlyList<Person> _people = [];
    /// <summary>Who else in the session has chosen it.</summary>
    internal IReadOnlyList<Person> People { get => _people; set { if (_people.SequenceEqual(value)) return; _people = value; Refresh(); } }
    /// <summary>There is a frame around the row in the colour of who is there. A line of a terminal has no room for one.</summary>
    public bool IsVisited => _people.Count > 0 && !Looks.InCells;
    public Brush? VisitColour => _people.Count > 0 ? PeopleMarks.ColourOf(_people[0].Number) : null;
    public string? Visitors => _people.Count > 0 ? PeopleMarks.Tell(_people) : null;

    /// <summary>Shows who else is where in a table.</summary>
    /// <param name="there">The people by what they have chosen.</param>
    internal static void Show(System.Collections.IEnumerable? rows, ILookup<string, Person>? there)
    {
        foreach (var r in rows?.OfType<Row>() ?? []) if (there != null || r.People.Count > 0) r.People = there == null ? [] : [.. there[r.Of.Id]];
    }

    /// <summary>Told when something cannot be written into a row.</summary>
    internal static event Action<string>? Refused;

    // ------------------------------------------------------------ a cell that somebody writes in

    /// <summary>What is written into, its field, what stood there when the writing began, and when that was.</summary>
    private (string Property, TextBox Box, string Was, long Since)? _open;
    private bool IsOpen => _open is { } o && TableGrid.Around<DataGridCell>(o.Box) is { IsEditing: true };
    private long Time => Of.Workspace().File.History.Time;
    private string Shown(string property) => GetType().GetProperty(property)?.GetValue(this)?.ToString() ?? "";

    /// <summary>Somebody begins to write in a cell of the row.</summary>
    internal void Open(string property, TextBox box) => _open = (property, box, Shown(property), Time);

    /// <summary>Something of the object may have changed.</summary>
    internal void Refresh()
    {
        if (!IsOpen) { Raise(""); return; }
        var o = _open!.Value;
        foreach (var p in GetType().GetProperties()) if (p.Name != o.Property) Raise(p.Name);
        // What is typed stays while others work. A binding would put the new value over it.
        if (o.Box.Text != o.Was) return;
        TextLine.Renew(o.Box, () => Raise(o.Property));
        _open = o with { Was = Shown(o.Property), Since = Time };
    }

    /// <summary>What stood in the cell when the writing began. After that it is known what others have made of it meanwhile.</summary>
    private protected string? Before()
    {
        if (_open is not { } o) return null;
        _open = o with { Since = Time };
        return o.Was;
    }

    /// <summary>Writes something into the object. When it was typed, others may have changed the same in the meantime.</summary>
    protected void Try(Action change)
    {
        var open = _open;
        _open = null;
        try { if (open is { } o) Of.Workspace().File.History.Late(o.Since, change); else change(); }
        catch (Exception e) when (ValueLine.IsRefusal(e)) { Refused?.Invoke(e.Message); Refresh(); }
    }

    /// <summary>A check for yes, a dash for no.</summary>
    protected static string Mark(bool isSo) => isSo ? "✓" : "–";

    /// <summary>What the row has in a column, as text.</summary>
    internal string Text(Column column) => column.Look == ColumnLook.Shield ? "" : GetType().GetProperty(column.Property)?.GetValue(this)?.ToString() ?? "";

    /// <summary>Makes the rows be as wanted. Those that stay are the same, so that they stay selected.</summary>
    internal static void Fit(ObservableCollection<Row> rows, IReadOnlyList<Row> wanted)
    {
        var known = new Dictionary<DomObject, Row>();
        foreach (var r in rows) known.TryAdd(r.Of, r);
        var keep = wanted.Select(w => w.Of).ToHashSet();
        for (var i = rows.Count - 1; i >= 0; i--) if (!keep.Contains(rows[i].Of)) rows.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < rows.Count && rows[i].Of == wanted[i].Of) { rows[i].Refresh(); continue; }
            if (!known.TryGetValue(wanted[i].Of, out var row)) { rows.Insert(i, wanted[i]); continue; }
            // A cell is closed when its row goes to another place, so the others go around the one that somebody writes in.
            if (row.IsOpen) while (rows[i] != row) rows.Move(i, rows.Count - 1);
            else if (rows.IndexOf(row) is >= 0 and var at) rows.Move(at, i);
            row.Refresh();
        }
    }

    /// <summary>Puts other rows into the places of those that are there. A grid keeps the rows and cells it has made for these places and only fills them anew, which is much less work than making them.</summary>
    internal static void Put(ObservableCollection<Row> rows, IReadOnlyList<Row> wanted)
    {
        for (var i = 0; i < wanted.Count && i < rows.Count; i++) rows[i] = wanted[i];
        while (rows.Count > wanted.Count) rows.RemoveAt(rows.Count - 1);
        for (var i = rows.Count; i < wanted.Count; i++) rows.Add(wanted[i]);
    }
}

public sealed class DeviceRow(Device d) : Row(d)
{
    public static readonly Column[] Columns =
    [
        Column.Secure(),
        new("Address", nameof(Address), 0.6, true) { Order = nameof(Number) },
        new("Name", nameof(Name), 1.3, true),
        new("Room", nameof(Room)),
        new("Description", nameof(Description), 1.0, true),
        new("Application Program", nameof(Application), 1.4),
        new("Download", nameof(Loaded), 0) { Look = ColumnLook.Chips, Order = nameof(LoadedParts), Tip = "Loaded parts" },
        new("Manufacturer", nameof(Manufacturer)),
        new("Serial Number", nameof(SerialNumber)) { IsExtra = true, Look = ColumnLook.Code },
        new("Order Number", nameof(OrderNumber)),
        new("Product", nameof(Product), 1.3),
        new("Trade", nameof(Trade)) { IsExtra = true },
        new("Last Modified", nameof(LastModified)) { IsExtra = true },
        new("Last Downloaded", nameof(LastDownloaded)) { IsExtra = true },
        new("Status", nameof(Status)) { IsExtra = true },
        new("Comment", nameof(Comment)) { IsExtra = true },
    ];
    public override bool IsSecure => d.DeviceSecurityMode;
    public int Number => d.IndividualAddress ?? int.MaxValue;
    public string Address { get => d.IndividualAddressString; set => Try(() => Workbench.SetAddress(d, value)); }
    public string Name { get => d.Name; set => Try(() => d.Name = value); }
    public string Description { get => d.Description; set => Try(() => d.Description = value); }
    public bool HasAddress => d.IndividualAddressLoaded;
    public bool HasProgram => d.ApplicationProgramLoaded;
    public bool HasParameters => d.ParametersLoaded;
    public bool HasGroups => d.CommunicationPartLoaded;
    public bool HasConfiguration => d.MediumConfigLoaded;
    /// <summary>The chips: the letters, what they stand for, and the property that tells whether it is loaded.</summary>
    internal static readonly (string Text, string Name, string Property)[] Parts =
    [
        ("ADR", "Individual address", nameof(HasAddress)), ("PRG", "Application program", nameof(HasProgram)), ("PAR", "Parameters", nameof(HasParameters)),
        ("GRP", "Group addresses", nameof(HasGroups)), ("CFG", "Medium configuration", nameof(HasConfiguration)),
    ];
    private bool[] Has => [HasAddress, HasProgram, HasParameters, HasGroups, HasConfiguration];
    /// <summary>The letters of what is loaded, for the search and for copying.</summary>
    public string Loaded => string.Join(" ", Parts.Where((_, i) => Has[i]).Select(p => p.Text));
    public int LoadedParts => Has.Count(h => h);
    public string Manufacturer => Workbench.ManufacturerOf(d);
    public string SerialNumber => Workbench.SerialOf(d);
    public string Product => d.Product?.Text ?? "";
    public string OrderNumber => d.Product?.OrderNumber ?? "";
    public string Application => d.Hardware2Program?.ApplicationProgram?.Name ?? "";
    public string Room => d.Building?.Name ?? "";
    public string Trade => d.Trade?.Name ?? "";
    public string LastModified => Fields.When(d.LastModified);
    public string LastDownloaded => Fields.When(d.LastDownload);
    public string Status => Fields.Words(d.CompletionStatus.ToString());
    public string Comment => d.Comment;
}

public sealed class GroupAddressRow(GroupAddress g) : Row(g)
{
    public static readonly Column[] Columns =
    [
        Column.Secure(),
        new("Address", nameof(Address), 0.6, true) { Order = nameof(Number) },
        new("Name", nameof(Name), 1.6, true),
        new("Description", nameof(Description), 1, true),
        Column.Sign("Central", nameof(Central), "Central address (not duplicated when rooms are copied)"),
        Column.Sign("Pass", nameof(Unfiltered), "Pass through line couplers"),
        new("Data Type", nameof(Type)),
        new("Length", nameof(Size), 0.5),
        new("Associations", nameof(Associations), 0.5) { Order = nameof(Count), Tip = "Number of linked group objects" },
        new("Last Value", nameof(Live), 0.8),
        new("Building Function", nameof(Function)) { IsExtra = true },
        new("Building Part", nameof(Part)) { IsExtra = true },
        new("Group Objects", nameof(Links), 2) { IsExtra = true },
        new("Comment", nameof(Comment)) { IsExtra = true },
    ];
    private string _live = "";
    public override bool IsSecure => g.SecurityMode == SecurityMode.On;
    public string Live { get => _live; internal set => Set(ref _live, value); }
    public int Number => g.Address;
    public string Address { get => g.AddressString; set => Try(() => Workbench.SetAddress(g, value)); }
    public string Name { get => g.Name; set => Try(() => g.Name = value); }
    public string Description { get => g.Description; set => Try(() => g.Description = value); }
    public string Central => Mark(g.Central);
    public string Unfiltered => Mark(g.Unfiltered);
    public string Type => Tables.NameOf(g.DatapointTypeObject);
    public string Size => g.ObjectSize is { } s ? Workbench.NameOf(s) : "";
    public int Count => g.Connectors.Count;
    public string Associations => $"{Count}";
    public string Function => string.Join(", ", Functions.Of(g).Select(f => f.Function.Name).Distinct());
    public string Part => string.Join(", ", Functions.Of(g).Select(f => f.Part.Name).Distinct());
    public string Comment => g.Comment;
    public string Links => string.Join(", ", g.Connectors.Of<Connector>().Select(c => $"{c.Parent.Parent.IndividualAddressString} {c.Parent.Text}"));
}

public sealed class GroupObjectRow(ComObjectInstanceRef o) : Row(o)
{
    public static readonly Column[] Columns =
    [
        Column.Secure(),
        new("Number", nameof(Number), 0.5),
        new("Name", nameof(Name), 1.5),
        new("Object Function", nameof(Function), 1.4),
        new("Linked with", nameof(LinkedWith), 1.7) { Tip = "Function or name of the group addresses" },
        new("Group Addresses", nameof(Groups), 1.2, true) { Look = ColumnLook.Links },
        new("Length", nameof(Size), 0.6),
        Column.Sign("C", nameof(C), "Communication"),
        Column.Sign("R", nameof(R), "Read"),
        Column.Sign("W", nameof(W), "Write"),
        Column.Sign("T", nameof(T), "Transmit"),
        Column.Sign("U", nameof(U), "Update"),
        Column.Sign("I", nameof(I), "Read on init", isExtra: true),
        new("Data Type", nameof(Type)),
        new("Priority", nameof(Priority), 0.6),
        new("Description", nameof(Description), 1, true) { IsExtra = true },
    ];
    /// <summary>For the objects of a group address, which are in different devices.</summary>
    public static readonly Column[] ColumnsWithDevice = [Columns[0], new("Device", nameof(Device), 1.4), .. Columns[1..]];
    public override string Group => Device;
    public override bool IsSecure => o.Connectors.Of<Connector>().Any(c => c.GroupAddress?.SecurityMode == SecurityMode.On);
    public string Device => $"{o.Parent.IndividualAddressString} {ProjectTree.NameOf(o.Parent)}";
    public int Number => (int)o.Number;
    public string Name => o.Text;
    public string Function => o.FunctionText;
    public string LinkedWith => string.Join(", ", o.Connectors.Of<Connector>().Select(c => c.GroupAddress).Where(g => g != null).Select(Functions.NameOf));
    public string Groups { get => Workbench.LinksOf(o); set { var links = Together(value); Try(() => Workbench.SetLinks(o, links)); } }

    /// <summary>What was typed, with what others have linked and unlinked in the meantime.</summary>
    private string Together(string typed)
    {
        static string[] Each(string all) => all.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (Before() is not { } was || Groups is var links && links == was) return typed;
        var (before, now) = (Each(was), Each(links));
        return string.Join(", ", Each(typed).Except(before.Except(now)).Union(now.Except(before)));
    }
    /// <summary>The same as objects, the one that is sent to first.</summary>
    public IReadOnlyList<GroupAddress> LinkedGroups => [.. o.Connectors.Of<Connector>().Select(c => c.GroupAddress).Where(g => g != null)];
    internal void Unlink(GroupAddress g) => Try(() => Workbench.Unlink([o], [g]));
    internal void Arrange(IReadOnlyList<GroupAddress> order) => Try(() => o.ArrangeLinks(order));
    public string Description { get => o.Description; set => Try(() => o.Description = value); }
    public string Size => Workbench.NameOf(o.ObjectSize);
    public string C => Flag(o.CommunicationFlag, "C");
    public string R => Flag(o.ReadFlag, "R");
    public string W => Flag(o.WriteFlag, "W");
    public string T => Flag(o.TransmitFlag, "T");
    public string U => Flag(o.UpdateFlag, "U");
    public string I => Flag(o.ReadOnInitFlag, "I");
    public string Priority => o.Priority.ToString();
    public string Type => string.Join(", ", o.DatapointTypes.Of<DomObject>().Select(Tables.NameOf));
    /// <summary>All flags in one word, for the report: CRWTU.</summary>
    internal string Flags => (C + R + W + T + U + I).Replace('–', '-');
    private static string Flag(bool isSet, string letter) => isSet ? letter : "–";
}

/// <summary>A group address in a function of a room.</summary>
public sealed class FunctionRow(GroupAddressRef r) : Row(r)
{
    public static readonly Column[] Columns = [new("Address", nameof(Address), 0.6) { Order = nameof(Number) }, new("Name", nameof(Name), 1.6), new("Role", nameof(Role), 1, true), new("Data Type", nameof(Type)), new("Group Objects", nameof(Links), 2)];
    private readonly GroupAddressRow? _row = r.GroupAddress is { } g ? new(g) : null;
    public int Number => _row?.Number ?? 0;
    public string Address => _row?.Address ?? "";
    public string Name => _row?.Name ?? "";
    public string Role { get => r.Role; set => Try(() => r.Role = value); }
    public string Type => _row?.Type ?? "";
    public string Links => _row?.Links ?? "";
}

/// <summary>A part of a building in the table of what is around it.</summary>
public sealed class BuildingPartRow(BuildingPart b) : Row(b)
{
    public static readonly Column[] Columns = [new("Name", nameof(Name), 1.5, true), new("Number", nameof(Number), 0.6, true), new("Type", nameof(Type)), new("Description", nameof(Description), 1.5, true), new("Current Line", nameof(Line)), new("Devices", nameof(Devices), 0.5), new("Status", nameof(Status)) { IsExtra = true }];
    public string Name { get => b.Name; set => Try(() => b.Name = value); }
    public string Number { get => b.Number; set => Try(() => b.Number = value); }
    public string Type => Workbench.KindOf(b);
    public string Description { get => b.Description; set => Try(() => b.Description = value); }
    public string Line => Workbench.CurrentLineOf(b);
    public int Devices => b.Devices.Count;
    public string Status => Fields.Words(b.CompletionStatus.ToString());
}

/// <summary>A function in the table of its room or building.</summary>
public sealed class RoomFunctionRow(BuildingFunction f) : Row(f)
{
    public static readonly Column[] Columns = [new("Name", nameof(Name), 1.5, true), new("Type", nameof(Type)), new("Building Part", nameof(Part)), new("Description", nameof(Description), 1.5, true), new("Group Addresses", nameof(Addresses), 1.5)];
    public string Name { get => f.Name; set => Try(() => f.Name = value); }
    public string Type => Workbench.FunctionTypes(f.Workspace()).FirstOrDefault(t => t.Value == f.Read("Type"))?.Text ?? "";
    public string Part => f.Up<BuildingPart>()?.Name ?? "";
    public string Description { get => f.Description; set => Try(() => f.Description = value); }
    public string Addresses => string.Join(", ", f.GroupAddressRefs.Of<GroupAddressRef>().Select(r => r.GroupAddress?.AddressString));
}

/// <summary>An area, a line or a segment of the topology.</summary>
public sealed class TopologyRow(DomObject of) : Row(of)
{
    public static readonly Column[] Columns = [new("Address", nameof(Address), 0.5) { Order = nameof(Number) }, new("Name", nameof(Name), 1.5, true), new("Description", nameof(Description), 1.5, true), new("Medium Type", nameof(Medium)), new("Devices", nameof(Devices), 0.5)];
    public int Number => Of switch { Area a => a.Address << 4, Line l => l.Parent.Address << 4 | l.Address, Segment s => s.Number, _ => 0 };
    public string Address => Of switch { Area a => $"{a.Address}", Line l => $"{l.Parent.Address}.{l.Address}", Segment s => $"{s.Number}", _ => "" };
    public string Name { get => Of.Read("Name") ?? ""; set => Try(() => Of.Set("Name", value)); }
    public string Description { get => Of.Read("Description") ?? ""; set => Try(() => Of.Set("Description", value)); }
    public string Medium => (Of switch { Line l => l.FirstSegment()?.MediumType, Segment s => s.MediumType, _ => null }) is { } m ? m.Text.Length > 0 ? m.Text : m.Name : "";
    public int Devices => Of switch { Area a => a.Lines.Of<Line>().Sum(l => l.AllDevicesInLine.Count), Line l => l.AllDevicesInLine.Count, Segment s => s.Devices.Count, _ => 0 };
}

/// <summary>A main or a middle group.</summary>
public sealed class GroupRangeRow(GroupRange r) : Row(r)
{
    public static readonly Column[] Columns = [new("Address", nameof(Address), 0.5) { Order = nameof(Number) }, new("Name", nameof(Name), 1.5, true), new("Description", nameof(Description), 1.5, true), Column.Sign("Pass", nameof(Unfiltered), "Pass through line couplers"), new("Group Addresses", nameof(Count), 0.7)];
    public int Number => r.RangeStart;
    public string Address => ProjectTree.NumberOf(r, r.Workspace().Project.GroupAddressStyle);
    public string Name { get => r.Name; set => Try(() => r.Name = value); }
    public string Description { get => r.Description; set => Try(() => r.Description = value); }
    public string Unfiltered => Mark(r.Unfiltered);
    public int Count => r.AllGroupAddressesInRange.Count;
}

/// <summary>A trade in the table of the one above it.</summary>
public sealed class TradeRow(Trade t) : Row(t)
{
    public static readonly Column[] Columns = [new("Name", nameof(Name), 1.5, true), new("Number", nameof(Number), 0.6, true), new("Description", nameof(Description), 1.5, true), new("Devices", nameof(Devices), 0.5)];
    public string Name { get => t.Name; set => Try(() => t.Name = value); }
    public string Number { get => t.Number; set => Try(() => t.Number = value); }
    public string Description { get => t.Description; set => Try(() => t.Description = value); }
    public int Devices => t.Devices.Count;
}

/// <summary>A table: what is in it, its columns, and how a row is made of a thing. The rows are made when they are asked for, for a tab needs their number only.</summary>
/// <summary>Columns under a name, by which the user's choice of them is kept.</summary>
internal class ColumnSet(string title, Column[] columns)
{
    public string Title => title;
    public Column[] Columns => columns;
}

internal sealed class Table(string title, Column[] columns, IReadOnlyList<DomObject> things, Func<DomObject, Row> make, ImageSource icon) : ColumnSet(title, columns)
{
    private IReadOnlyList<Row>? _rows;
    public ImageSource Icon => icon;
    public IReadOnlyList<DomObject> Things => things;
    public int Count => things.Count;
    public IReadOnlyList<Row> Rows => _rows ??= [.. things.Select(make)];
    /// <summary>The rows stand under headings, one for each of the things that were chosen together.</summary>
    public bool IsGrouped { get; init; }
    /// <summary>It is shown first where nobody has chosen another.</summary>
    public bool IsUsual { get; init; }

    /// <summary>One table with what is in several of the same kind.</summary>
    public Table Together(IEnumerable<Table> same) => new(Title, Columns, [.. same.SelectMany(t => t.Things).Distinct()], make, icon) { IsUsual = IsUsual };

    /// <summary>The rows that have a text in one of these columns.</summary>
    public IReadOnlyList<Row> With(string text, IReadOnlyCollection<Column> among) => text.Length == 0 ? Rows :
        [.. Rows.Where(r => among.Any(c => r.Text(c).Contains(text, StringComparison.CurrentCultureIgnoreCase)))];
}

/// <summary>The tables for what is selected in the tree.</summary>
internal static class Tables
{
    public static string NameOf(object? type) => type switch
    {
        DatapointSubtype s => $"{s.Parent?.Number}.{s.Number:000} {s.Text}",
        DatapointType t => $"{t.Number}.* {t.Text}",
        _ => "",
    };

    private static Table Devices(IEnumerable<Device> all) => new("Devices", DeviceRow.Columns, [.. all.OrderBy(d => d.IndividualAddress)], d => new DeviceRow((Device)d), Icons.Device) { IsUsual = true };
    private static Table Groups(IEnumerable<GroupAddress> all) => new("Group Addresses", GroupAddressRow.Columns, [.. all.OrderBy(g => g.Address)], g => new GroupAddressRow((GroupAddress)g), Icons.Address) { IsUsual = true };
    private static Table Objects(IEnumerable<Device> of, bool isGrouped = false) => new("Group Objects", GroupObjectRow.Columns, [.. of.SelectMany(d => d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>())], o => new GroupObjectRow((ComObjectInstanceRef)o), Icons.Objects) { IsGrouped = isGrouped, IsUsual = true };
    private static Table Associations(IEnumerable<GroupAddress> of) => new("Associations", GroupObjectRow.ColumnsWithDevice, [.. of.SelectMany(g => g.Connectors.Of<Connector>()).Select(c => c.Parent).Distinct()], o => new GroupObjectRow((ComObjectInstanceRef)o), Icons.Objects) { IsUsual = true };
    private static Table Parts(IEnumerable<BuildingPart> all) => new("Building Parts", BuildingPartRow.Columns, [.. all], b => new BuildingPartRow((BuildingPart)b), Icons.Room);
    private static Table InRoom(IEnumerable<BuildingFunction> all) => new("Functions", RoomFunctionRow.Columns, [.. all], f => new RoomFunctionRow((BuildingFunction)f), Icons.Function);
    private static Table Topology(string title, IEnumerable<DomObject> all, ImageSource icon) => new(title, TopologyRow.Columns, [.. all], t => new TopologyRow(t), icon);
    private static Table Ranges(string title, IEnumerable<GroupRange> all) => new(title, GroupRangeRow.Columns, [.. all.OrderBy(r => r.RangeStart)], r => new GroupRangeRow((GroupRange)r), Icons.Folder);

    /// <summary>All tables of a line of the tree, in the order of their tabs.</summary>
    public static IReadOnlyList<Table> All(ProjectNode? node)
    {
        if (node == null) return [];
        // All that is below the line, looked for only where a table shows it.
        List<DomObject>? all = null;
        List<DomObject> Under() => all ??= [.. Below(node).Select(n => n.Target).OfType<DomObject>().Distinct()];
        static IEnumerable<T> Next<T>(ProjectNode n) => n.Children.Select(c => c.Target).OfType<T>();
        switch (node.Key)
        {
            case Device d: return [Objects([d])];
            case GroupAddress g: return [Associations([g])];
            case BuildingFunction f:
                return [new("Group Addresses", FunctionRow.Columns, [.. f.GroupAddressRefs.Of<GroupAddressRef>()], r => new FunctionRow((GroupAddressRef)r), Icons.Address) { IsUsual = true }];
            case Place { Part: Part.Topology }: return [Topology("Areas", Next<Area>(node), Icons.Area), Topology("Lines", Under().OfType<Line>(), Icons.Line), Devices(Under().OfType<Device>())];
            case Area: return [Topology("Lines", Next<Line>(node), Icons.Line), Devices(Under().OfType<Device>())];
            case Line l when l.Segments.Count > 1: return [Topology("Segments", l.Segments.Of<Segment>(), Icons.Line), Devices(Under().OfType<Device>())];
            case Place { Part: Part.GroupAddresses }: return [Ranges("Main Groups", Next<GroupRange>(node)), Groups(Under().OfType<GroupAddress>())];
            case GroupRange when Next<GroupRange>(node).Any(): return [Ranges("Middle Groups", Next<GroupRange>(node)), Groups(Under().OfType<GroupAddress>())];
            case GroupRange: return [Groups(Under().OfType<GroupAddress>())];
            case Place { Part: Part.Buildings } or BuildingPart: return [Devices(Under().OfType<Device>()), InRoom(Under().OfType<BuildingFunction>()), Parts(Next<BuildingPart>(node))];
            case Place { Part: Part.Trades } or Trade: return [Devices(Under().OfType<Device>()), new("Trades", TradeRow.Columns, [.. Next<Trade>(node)], t => new TradeRow((Trade)t), Icons.Catalog)];
            case SearchFolders: return [];
            case SearchFolder { Kind: FolderKind.Cabinets }: return [Parts(node.Found.OfType<BuildingPart>())];
            case SearchFolder { IsForGroups: true }: return [Groups(node.Found.OfType<GroupAddress>())];
            case SearchFolder: return [Devices(node.Found.OfType<Device>())];
            default: return [Devices(Under().OfType<Device>())];
        }
    }

    /// <summary>What several lines of the tree have together: the objects of devices each under its device, or else all that is below them.</summary>
    public static IReadOnlyList<Table> All(IReadOnlyList<ProjectNode> nodes)
    {
        if (nodes.Count < 2) return All(nodes.FirstOrDefault());
        var chosen = nodes.Select(n => n.Target).OfType<DomObject>().Distinct().ToList();
        if (chosen.Count > 0 && chosen.All(o => o is Device)) return [Objects(chosen.Cast<Device>(), isGrouped: true)];
        if (chosen.Count > 0 && chosen.All(o => o is GroupAddress)) return [Associations(chosen.Cast<GroupAddress>())];
        // Each kind of table once, with what all of them have for it.
        return [.. nodes.SelectMany(All).GroupBy(t => t.Title).Select(same => same.First().Together(same))];
    }

    /// <summary>The table that is seen first.</summary>
    public static Table? For(ProjectNode? node) => Usual(All(node));
    public static Table? Usual(IReadOnlyList<Table> all) => all.FirstOrDefault(t => t.IsUsual) ?? all.FirstOrDefault();

    private static IEnumerable<ProjectNode> Below(ProjectNode n) => n.Children.SelectMany(c => Below(c).Prepend(c));
}
