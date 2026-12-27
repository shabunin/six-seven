using System.Globalization;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

[Doc("Main or middle group.")]
internal sealed class GroupApi(Scope scope, GroupRange dom) : ApiObject<GroupRange>(scope, dom)
{
    public override string ToString() => $"{Address} {Dom.Name}".Trim();

    [Doc("Address: \"2\" for a main group, \"2/1\" for a middle group; null with the group address style Free.")]
    public string? Address => Dom.Address is not { } n ? null : Dom.ParentRange?.Address is { } main ? $"{main}/{n}" : n.ToString(CultureInfo.InvariantCulture);
    [Doc("Number of the group. Setting it moves the group with all its addresses.")]
    public int? Number
    {
        get => Dom.Address;
        set
        {
            if (value is not { } n) throw new ScriptMistake("A group number is required.");
            Change("number", Dom.Address, (ushort)n, () => { Dom.Address = checked((ushort)n); Scope.AddressesChanged(); });
        }
    }
    [Doc("Name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("Path of names, for example \"Light/Switching\".")]
    public string Path => Dom.ParentRange is { } p ? $"{Scope.Of<GroupApi>(p).Path}/{Dom.Name}" : Dom.Name;
    [Doc("True if couplers forward the telegrams of this group without filtering.")]
    public bool Unfiltered { get => Dom.Unfiltered; set => Change("unfiltered", Dom.Unfiltered, value, () => Dom.Unfiltered = value); }
    [Doc("Use of KNX Data Secure for the addresses of the group.")]
    public SecurityMode Security { get => Dom.SecurityMode; set => Change("security", Dom.SecurityMode, value, () => Dom.SecurityMode = value); }
    [Doc("First address of the group, as a number.")]
    public int Start => Dom.RangeStart;
    [Doc("Last address of the group, as a number.")]
    public int End => Dom.RangeEnd;
    [Doc("Main group of a middle group, or null.")]
    public GroupApi? Parent => (GroupApi?)Scope.Of(Dom.ParentRange);
    [Doc("Middle groups of a main group.")]
    public GroupApi[] Groups => Scope.All<GroupApi>(Dom.GroupRanges);
    [Doc("Group addresses directly in this group.")]
    public GroupAddressApi[] Addresses => Scope.All<GroupAddressApi>(Dom.GroupAddresses);
    [Doc("Group addresses in this group and its subgroups.")]
    public GroupAddressApi[] AllAddresses => Scope.All<GroupAddressApi>(Dom.AllGroupAddressesInRange);

    [Doc("Adds a group address. number is the last part of the address; with null, the first free one is used.")]
    public GroupAddressApi Add(int? number, string name, string? dpt = null)
    {
        if (Dom.ParentRange == null && Scope.Dom.GroupAddressStyle == GroupAddressStyle.ThreeLevel) throw new ScriptMistake($"{Label} is a main group. Group addresses require a middle group: use addGroup() first, or project.ensureAddress(\"{Address}/0/1\", …).");
        var type = dpt == null ? null : Scope.TypeOf(dpt);
        Named(name);
        var free = Scope.Dom.GroupAddressStyle == GroupAddressStyle.Free;
        var n = number ?? FreeNumber() ?? throw new ScriptMistake($"No free address in {Label}.");
        var all = free ? n : Dom.RangeStart / 256 * 256 + n;
        if (n < 0 || all < Dom.RangeStart || all > Dom.RangeEnd) throw new ScriptMistake($"{n} is outside of {Label} ({Scope.Text(Dom.RangeStart)} to {Scope.Text(Dom.RangeEnd)}).");
        if (Scope.Addresses.TryGetValue((ushort)all, out var taken)) throw new ScriptMistake($"Group address {Scope.Text(all)} already exists: \"{taken.Name}\". Use project.ensureAddress() to get the existing one.");
        var made = Dom.GroupAddresses.AddAt(name, (ushort)all);
        if (type != null) made.DatapointTypeObject = type;
        Scope.Added(made);
        var api = Scope.Of<GroupAddressApi>(made);
        Scope.Note(ChangeKind.Add, api.Label, dpt == null ? "" : $"type {Scope.NameOf(type)}");
        return api;
    }

    [Doc("Adds a middle group to a main group. With null, the first free number is used.")]
    public GroupApi AddGroup(int? number, string name) => Make(Scope, Dom.GroupRanges, this, number, name);

    internal static GroupApi Make(Scope scope, GroupRangeCollection to, GroupApi? parent, int? number, string name)
    {
        Named(name);
        if (number is { } n)
        {
            var most = parent == null ? GroupRange.MaxMainGroups : GroupRange.MaxMiddleGroupsInMainGroup;
            if (scope.Dom.GroupAddressStyle != GroupAddressStyle.Free && (n < 0 || n >= most)) throw new ScriptMistake($"The number of a {(parent == null ? "main" : "middle")} group must be between 0 and {most - 1}, not {n}.");
            if (to.Of<GroupRange>().FirstOrDefault(r => r.Address == n) is { } taken) throw new ScriptMistake($"{scope.Of(taken)!.Label} already exists. Use project.ensureGroup() to get the existing one.");
        }
        var made = to.Add(name, 1, number == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(number ?? 0)).First();
        if (name.Length > 0 && made.Name != name) made.Name = name;
        var api = scope.Of<GroupApi>(made);
        scope.Note(ChangeKind.Add, api.Label);
        return api;
    }

    [Doc("First free address number in the group, or null if the group is full.")]
    public int? FreeNumber()
    {
        for (int a = Dom.RangeStart; a <= Dom.RangeEnd; a++) if (!Scope.Addresses.ContainsKey((ushort)a)) return Scope.Dom.GroupAddressStyle == GroupAddressStyle.Free ? a : a - Dom.RangeStart / 256 * 256;
        return null;
    }

    [Doc("Moves a middle group with its addresses to another main group. Without a number, the first free one is used. The links are kept.")]
    public void MoveTo(GroupApi main, int? number = null)
    {
        if (Dom.ParentRange == null) throw new ScriptMistake($"{Label} is a main group. Only middle groups can be moved. Set its number instead.");
        if (main.Dom.ParentRange != null) throw new ScriptMistake($"{main.Label} is a middle group. A main group is required.");
        if (main.Dom == Dom.ParentRange) { if (number != null) Number = number; return; }
        if (number is { } n && main.Dom.GroupRanges.Of<GroupRange>().FirstOrDefault(g => g.Address == n) is { } taken) throw new ScriptMistake($"{Scope.Of(taken)!.Label} already exists.");
        var label = Label;
        main.Dom.Move(Dom, number == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(number ?? 0));
        Scope.AddressesChanged();
        Scope.Note(ChangeKind.Move, label, $"to {Address}");
    }

    [Doc("Removes the group with its addresses and their links.")]
    public void Remove()
    {
        Gone(() => Dom.ParentRangeCollection().Delete(Dom));
        Scope.AddressesChanged();
    }
}

[Doc("Group address.")]
internal sealed class GroupAddressApi(Scope scope, GroupAddress dom) : ApiObject<GroupAddress>(scope, dom)
{
    public override string ToString() => $"{Dom.AddressString} {Dom.Name}".Trim();

    [Doc("Address in the style of the project, for example \"2/1/5\". Setting it moves the address; its links are kept.")]
    public string Address
    {
        get => Dom.AddressString;
        set
        {
            var to = Scope.AddressOf(value) ?? throw new ScriptMistake($"\"{value}\" is not a valid group address.");
            if (to == Dom.Address) return;
            if (Scope.Addresses.TryGetValue(to, out var taken)) throw new ScriptMistake($"Group address {Scope.Text(to)} is in use: \"{taken.Name}\".");
            Change("address", Dom.AddressString, Scope.Text(to), () =>
            {
                if (to >= Dom.Parent.RangeStart && to <= Dom.Parent.RangeEnd) Dom.Address = to;
                else Scope.Project.GroupFor(to).Dom.Move(Dom, AddressAllocations.StartWith, to);
                Scope.AddressesChanged();
            });
        }
    }
    [Doc("Address as a number, 1 to 65535.")]
    public int Number => Dom.Address;
    [Doc("Last part of the address, for example 5 in 2/1/5.")]
    public int Sub => Dom.SubGroupAddress;
    [Doc("Name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("Datapoint type, for example \"1.001\", or \"5\" for a main type without subtype; null if it is not defined.")]
    public string? Dpt
    {
        get => Scope.NameOf(Dom.DatapointTypeObject);
        set
        {
            var type = string.IsNullOrEmpty(value) ? null : Scope.TypeOf(value);
            if (type != null && Dom.Connectors.Of<Connector>().FirstOrDefault()?.Parent is { } o && SizeOf(type) is var size && size != o.ObjectSize)
                throw new ScriptMistake($"Size mismatch: {Label} is linked to objects of {Scope.NameOf(o.ObjectSize)}, {value} has {Scope.NameOf(size)}.");
            Change("type", Dpt, Scope.NameOf(type), () => Dom.DatapointTypeObject = type!);
        }
    }
    internal static ObjectSize SizeOf(DomObject type) => type is DatapointSubtype s ? s.Parent.ObjectSize : ((DatapointType)type).ObjectSize;
    [Doc("Size of the value, for example \"1 bit\" or \"2 bytes\"; null if neither a datapoint type nor a link defines it.")]
    public string? Size => Dom.ObjectSize is { } s ? Scope.NameOf(s) : null;
    [Doc("True for a central address (not duplicated when rooms are copied).")]
    public bool Central { get => Dom.Central; set => Change("central", Dom.Central, value, () => Dom.Central = value); }
    [Doc("True if couplers forward its telegrams without filtering.")]
    public bool Unfiltered { get => Dom.Unfiltered; set => Change("unfiltered", Dom.Unfiltered, value, () => Dom.Unfiltered = value); }
    [Doc("Use of KNX Data Secure for the telegrams of the address.")]
    public SecurityMode Security { get => Dom.SecurityMode; set => Change("security", Dom.SecurityMode, value, () => Dom.SecurityMode = value); }
    [Doc("Group of the address.")]
    public GroupApi Group => Scope.Of<GroupApi>(Dom.Parent);
    [Doc("True if a group object is linked.")]
    public bool IsLinked => Dom.IsConnected;
    [Doc("Linked group objects.")]
    public GroupObjectApi[] Objects => Scope.All<GroupObjectApi>(Dom.Connectors.Of<Connector>().Select(c => c.Parent));
    [Doc("Devices with a linked group object.")]
    public DeviceApi[] Devices => [.. Objects.Select(o => o.Device).Distinct()];

    [Doc("Links group objects to the address. With { sending: true }, it becomes their sending address.")]
    public void Link(GroupObjectApi[] objects, LinkOptions? options = null) { foreach (var o in objects) o.Link([this], options); }
    [Doc("Removes the links to these group objects, or all links.")]
    public void Unlink(GroupObjectApi[]? objects = null) { foreach (var o in objects ?? Objects) o.Unlink([this]); }

    [Doc("Removes the group address and its links.")]
    public void Remove()
    {
        var address = Dom.Address;
        Gone(() => Dom.ParentCollection.Delete(Dom));
        Scope.Removed(address);
    }
}

[Doc("Options for links.")]
internal sealed class LinkOptions : Options
{
    [Doc("True to make the address the sending address of the group object.")]
    public bool Sending { get; set; }
}

[Doc("Datapoint type.")]
internal sealed class DatapointTypeApi(Scope scope, DomObject dom) : ApiObject<DomObject>(scope, dom)
{
    public override string ToString() => $"{Dpt} {Text}";
    [Doc("Number, for example \"1.001\".")]
    public string Dpt => Scope.NameOf(Dom)!;
    [Doc("Name in the KNX specification, for example \"DPT_Switch\".")]
    public string Name => Dom is DatapointSubtype s ? s.Name : ((DatapointType)Dom).Name;
    [Doc("Description, for example \"switch\".")]
    public string Text => Dom is DatapointSubtype s ? s.Text : ((DatapointType)Dom).Text;
    [Doc("Size of the value in bits.")]
    public int Bits => (int)(Dom is DatapointSubtype s ? s.Parent : (DatapointType)Dom).SizeInBit;
}

internal static class Ranges
{
    /// <summary>The collection that a range is in: that of another one, or that of the installation.</summary>
    public static GroupRangeCollection ParentRangeCollection(this GroupRange r) => r.ParentRange?.GroupRanges ?? r.ParentInstallation.GroupRanges;
}
