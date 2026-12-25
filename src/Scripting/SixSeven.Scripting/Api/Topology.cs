using System.Globalization;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

[Doc("An area.")]
internal sealed class AreaApi(Scope scope, Area dom) : ApiObject<Area>(scope, dom)
{
    public override string ToString() => $"{Address} {Dom.Name}".Trim();
    [Doc("The address: \"1\".")]
    public string Address => Dom.Address.ToString(CultureInfo.InvariantCulture);
    [Doc("The number, 0 to 15. Setting it changes the addresses of all devices in it.")]
    public int Number
    {
        get => Dom.Address;
        set
        {
            LineApi.CheckNumber("area", value, Scope.Installation.Areas.Of<Area>().Where(a => a != Dom).Select(a => (int)a.Address));
            Change("number", (int)Dom.Address, value, () => { Dom.Address = (ushort)value; Scope.DevicesChanged(); });
        }
    }
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("Its lines.")]
    public LineApi[] Lines => Scope.All<LineApi>(Dom.Lines);
    [Doc("All devices in its lines.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Dom.AllDevicesInArea);

    [Doc("Adds a line. null takes the first free number; the medium is \"TP\" when none is given.")]
    public LineApi AddLine(int? number, string name, string? medium = null)
    {
        Named(name);
        if (number is { } n) LineApi.CheckNumber("line", n, Dom.Lines.Of<Line>().Select(l => (int)l.Address));
        var made = Dom.Lines.Add(name, 1, number == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(number ?? 0), Scope.MediumOf(medium ?? "TP")).First();
        if (name.Length > 0 && made.Name != name) made.Name = name;
        var api = Scope.Of<LineApi>(made);
        Scope.Note(ChangeKind.Add, api.Label);
        return api;
    }

    [Doc("Removes the area with its lines and devices.")]
    public void Remove() { Gone(() => Scope.Installation.Areas.Delete(Dom)); Scope.DevicesChanged(); }
}

[Doc("A line.")]
internal sealed class LineApi(Scope scope, Line dom) : ApiObject<Line>(scope, dom)
{
    public override string ToString() => $"{Dom.AddressString} {Dom.Name}".Trim();

    internal static void CheckNumber(string what, int number, IEnumerable<int> used)
    {
        if (number is < 0 or > 15) throw new ScriptMistake($"There is no {what} {number}: they go from 0 to 15.");
        if (used.Contains(number)) throw new ScriptMistake($"The {what} {number} exists already.");
    }

    [Doc("The address: \"1.1\".")]
    public string Address => Dom.AddressString;
    [Doc("The number in its area, 0 to 15. Setting it changes the addresses of all devices in it.")]
    public int Number
    {
        get => Dom.Address;
        set
        {
            CheckNumber("line", value, Dom.Parent.Lines.Of<Line>().Where(l => l != Dom).Select(l => (int)l.Address));
            Change("number", (int)Dom.Address, value, () => { Dom.Address = (ushort)value; Scope.DevicesChanged(); });
        }
    }
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("The medium: \"TP\", \"IP\", \"RF\" or \"PL\". Its devices have to fit to it.")]
    public string Medium { get => Dom.MediumType?.Name ?? "TP"; set => Change("medium", Medium, Scope.MediumOf(value).Name, () => Dom.ChangeMediumType(Scope.MediumOf(value))); }
    [Doc("The multicast address, for a line with the medium IP: \"224.0.23.12\".")]
    public string MulticastAddress
    {
        get => Dom.RoutingMulticastAddress.MulticastAddress.ToString();
        set => Change("multicast address", MulticastAddress, value, () => Dom.RoutingMulticastAddress = Multicast(value));
    }
    internal static KnxMulticastAddress Multicast(string text)
    {
        try { return new(text); }
        catch (Exception e) when (e is FormatException or ArgumentException) { throw new ScriptMistake($"\"{text}\" is no multicast address for KNX: they go from {KnxMulticastAddress.MinValue} to {KnxMulticastAddress.MaxValue}."); }
    }
    [Doc("Group addresses that the coupler of this line lets through, though nothing in the line is linked to them. Set the whole list to change it.")]
    public string[] ExtraAddresses
    {
        get => [.. Dom.AdditionalGroupAddresses.Select(a => Scope.Text(a))];
        set
        {
            var (old, now) = (Dom.AdditionalGroupAddresses.ToList(), value.Select(v => Scope.AddressOf(v) ?? throw new ScriptMistake($"\"{v}\" is no group address.")).Distinct().ToList());
            Change("extra addresses", string.Join(", ", old.Select(a => Scope.Text(a))), string.Join(", ", now.Select(a => Scope.Text(a))), () =>
            {
                Dom.AdditionalGroupAddresses.Delete(old.Except(now).ToList());
                Dom.AdditionalGroupAddresses.Add(now.Except(old).ToList());
            });
        }
    }
    [Doc("The area that it is in.")]
    public AreaApi Area => Scope.Of<AreaApi>(Dom.Parent);
    [Doc("Its segments. Most lines have only one.")]
    public SegmentApi[] Segments => Scope.All<SegmentApi>(Dom.Segments);
    [Doc("All devices in it.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Dom.AllDevicesInLine);

    [Doc("Adds a device. Its product has to be in the project already: see project.products.")]
    public DeviceApi AddDevice(ProductApi product, DeviceOptions? options = null)
    {
        options ??= new();
        if (options.Number is { } n)
        {
            if (n is < 0 or > 255) throw new ScriptMistake($"{n} is no number of a device: they go from 0 to 255.");
            if (Scope.Devices.TryGetValue($"{Dom.AddressString}.{n}", out var taken)) throw new ScriptMistake($"{Dom.AddressString}.{n} is in use: {Scope.Of(taken)!.Label}.");
        }
        var made = Scope.Installation.AllDevices.Add(Dom, product.Dom, 1, options.Number == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(options.Number ?? 0)).First();
        if (options.Name is { } name) made.Name = Named(name);
        if (options.Description is { } text) made.Description = text;
        options.Space?.Dom.Link(made);
        Scope.DevicesChanged();
        var api = Scope.Of<DeviceApi>(made);
        Scope.Note(ChangeKind.Add, api.Label, $"product {product}");
        return api;
    }

    [Doc("Adds a segment. Only projects of ETS 6 have them.")]
    public SegmentApi AddSegment(string name = "", string? medium = null)
    {
        if (Dom.Segments.Count >= Dom.Segments.MaximumAllowedSegments) throw new ScriptMistake($"{Label} has {Dom.Segments.Count} segments already, and there can be no more.");
        try
        {
            var api = Scope.Of<SegmentApi>(Dom.Segments.Add([Named(name)], 1, 0, medium == null ? Dom.MediumType : Scope.MediumOf(medium)).First());
            Scope.Note(ChangeKind.Add, api.Label);
            return api;
        }
        catch (NotSupportedException e) { throw new ScriptMistake(e.Message); }
    }
    [Doc("Moves it with its devices to another area. Without a number it gets the first free one.")]
    public void MoveTo(AreaApi area, int? number = null)
    {
        if (area.Dom == Dom.Parent) { if (number is { } same) Number = same; return; }
        if (number is { } n) CheckNumber("line", n, area.Dom.Lines.Of<Line>().Select(l => (int)l.Address));
        var label = Label;
        area.Dom.Move(Dom, number == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(number ?? 0));
        Scope.DevicesChanged();
        Scope.Note(ChangeKind.Move, label, $"to {Address}");
    }

    [Doc("The first number in this line that no device has, or null when it is full.")]
    public int? FreeNumber()
    {
        var used = Dom.AllDevicesInLine.Of<Device>().Select(d => (int?)d.Address).ToHashSet();
        return Enumerable.Range(1, 255).Cast<int?>().FirstOrDefault(n => !used.Contains(n));
    }

    [Doc("Removes the line with its devices.")]
    public void Remove() { Gone(() => Dom.Parent.Lines.Delete(Dom)); Scope.DevicesChanged(); }
}

[Doc("A segment of a line.")]
internal sealed class SegmentApi(Scope scope, Segment dom) : ApiObject<Segment>(scope, dom)
{
    public override string ToString() => $"{Dom.Parent.AddressString}:{Dom.Number} {Dom.Name}".Trim();
    [Doc("Its number in the line; 0 is the main segment.")]
    public int Number => Dom.Number;
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The medium: \"TP\", \"IP\", \"RF\" or \"PL\".")]
    public string Medium { get => Dom.MediumType?.Name ?? "TP"; set => Change("medium", Medium, Scope.MediumOf(value).Name, () => Dom.ChangeMediumType(Scope.MediumOf(value))); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("Puts devices of its line into it.")]
    public void Put(DeviceApi[] devices)
    {
        foreach (var d in devices.Where(d => d.Dom.Segment != Dom))
        {
            var label = d.Label;
            Dom.Link([d.Dom]);
            Scope.DevicesChanged();
            Scope.Note(ChangeKind.Move, label, $"to segment {this}");
        }
    }
    [Doc("Removes it.")]
    public void Remove()
    {
        if (Number == 0) throw new ScriptMistake("The main segment of a line cannot be removed.");
        Gone(() => Dom.Parent.Segments.Delete([Dom]));
        Scope.DevicesChanged();
    }
    [Doc("The line that it is in.")]
    public LineApi Line => Scope.Of<LineApi>(Dom.Parent);
    [Doc("The devices in it.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Dom.Devices);
}

[Doc("A product whose data are in the project: devices of it can be added.")]
internal sealed class ProductApi(Scope scope, CatalogItem dom) : ApiObject<CatalogItem>(scope, dom)
{
    public override string ToString() => $"{Name} ({Manufacturer} {OrderNumber})";
    [Doc("The name in the catalog.")]
    public string Name => Dom.Name;
    [Doc("The description in the catalog.")]
    public string Description => Dom.VisibleDescription;
    [Doc("The manufacturer.")]
    public string Manufacturer => Dom.ParentManufacturer?.Name ?? "";
    [Doc("The order number.")]
    public string OrderNumber => Dom.Product?.OrderNumber ?? "";
    [Doc("The name of the application program.")]
    public string Program => Dom.Hardware2Program?.ApplicationProgram?.Name ?? "";
    [Doc("The version of the application program: \"1.2\".")]
    public string ProgramVersion => Dom.Hardware2Program?.ApplicationProgram is { } p ? $"{p.ApplicationVersion >> 4}.{p.ApplicationVersion & 15}" : "";
    [Doc("The media that it works with: [\"TP\"].")]
    public string[] Media => [.. Dom.MediumTypes.Select(m => m.Name)];
    [Doc("What it takes from the bus, in mA.")]
    public double BusCurrent => Dom.Product?.Parent?.BusCurrent ?? 0;
    [Doc("It works with KNX Data Secure.")]
    public bool IsSecure => Dom.Hardware2Program?.ApplicationProgram?.IsSecureEnabled ?? false;
    [Doc("It is a line or area coupler.")]
    public bool IsCoupler => Dom.Product?.Parent?.IsCoupler ?? false;
    [Doc("The devices of this product in the project.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Scope.Installation.AllDevices.Of<Device>().Where(d => d.Product == Dom.Product && d.Hardware2Program == Dom.Hardware2Program));
}
