using System.Globalization;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

[Doc("A main or a middle group.")]
internal sealed class GroupApi(Scope scope, GroupRange dom) : ApiObject<GroupRange>(scope, dom)
{
    public override string ToString() => $"{Address} {Dom.Name}".Trim();

    [Doc("\"2\" for a main group, \"2/1\" for a middle group; null when the project has free addresses.")]
    public string? Address => Dom.Address is not { } n ? null : Dom.ParentRange?.Address is { } main ? $"{main}/{n}" : n.ToString(CultureInfo.InvariantCulture);
    [Doc("The number of the group alone. Setting it moves the group with all addresses in it.")]
    public int? Number
    {
        get => Dom.Address;
        set
        {
            if (value is not { } n) throw new ScriptMistake("A group number is required.");
            Change("number", Dom.Address, (ushort)n, () => { Dom.Address = checked((ushort)n); Scope.AddressesChanged(); });
        }
    }
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("The names from the top: \"Light/Switching\".")]
    public string Path => Dom.ParentRange is { } p ? $"{Scope.Of<GroupApi>(p).Path}/{Dom.Name}" : Dom.Name;
    [Doc("Couplers let all telegrams of this group through.")]
    public bool Unfiltered { get => Dom.Unfiltered; set => Change("unfiltered", Dom.Unfiltered, value, () => Dom.Unfiltered = value); }
    [Doc("How its addresses are used with KNX Data Secure.")]
    public SecurityMode Security { get => Dom.SecurityMode; set => Change("security", Dom.SecurityMode, value, () => Dom.SecurityMode = value); }
    [Doc("The first address that belongs to the group, as a number.")]
    public int Start => Dom.RangeStart;
    [Doc("The last address that belongs to the group, as a number.")]
    public int End => Dom.RangeEnd;
    [Doc("The main group of a middle group.")]
    public GroupApi? Parent => (GroupApi?)Scope.Of(Dom.ParentRange);
    [Doc("The middle groups of a main group.")]
    public GroupApi[] Groups => Scope.All<GroupApi>(Dom.GroupRanges);
    [Doc("The group addresses directly in this group.")]
    public GroupAddressApi[] Addresses => Scope.All<GroupAddressApi>(Dom.GroupAddresses);
    [Doc("The group addresses in this group and in all groups below.")]
    public GroupAddressApi[] AllAddresses => Scope.All<GroupAddressApi>(Dom.AllGroupAddressesInRange);

    [Doc("Adds a group address. The number is the last part of the address; null takes the first free one.")]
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

    [Doc("Adds a middle group to a main group. null takes the first free number.")]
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

    [Doc("The first number in this group that no address has, or null when it is full.")]
    public int? FreeNumber()
    {
        for (int a = Dom.RangeStart; a <= Dom.RangeEnd; a++) if (!Scope.Addresses.ContainsKey((ushort)a)) return Scope.Dom.GroupAddressStyle == GroupAddressStyle.Free ? a : a - Dom.RangeStart / 256 * 256;
        return null;
    }

    [Doc("Moves a middle group with its addresses to another main group. Without a number it gets the first free one. The links stay.")]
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

    [Doc("Removes the group with all addresses in it, and the links to them.")]
    public void Remove()
    {
        Gone(() => Dom.ParentRangeCollection().Delete(Dom));
        Scope.AddressesChanged();
    }
}

[Doc("A group address.")]
internal sealed class GroupAddressApi(Scope scope, GroupAddress dom) : ApiObject<GroupAddress>(scope, dom)
{
    public override string ToString() => $"{Dom.AddressString} {Dom.Name}".Trim();

    [Doc("The address in the style of the project: \"2/1/5\". Setting it moves the address; its links stay.")]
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
    [Doc("The address as one number, 1 to 65535.")]
    public int Number => Dom.Address;
    [Doc("The last part of the address: 5 of 2/1/5.")]
    public int Sub => Dom.SubGroupAddress;
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("The datapoint type: \"1.001\", \"5\" for any of its main type, or null.")]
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
    [Doc("The size of its values: \"1 bit\", \"2 bytes\"; null when neither a type nor a link tells it.")]
    public string? Size => Dom.ObjectSize is { } s ? Scope.NameOf(s) : null;
    [Doc("It is a central address, which many devices listen to.")]
    public bool Central { get => Dom.Central; set => Change("central", Dom.Central, value, () => Dom.Central = value); }
    [Doc("Couplers let its telegrams through in any case.")]
    public bool Unfiltered { get => Dom.Unfiltered; set => Change("unfiltered", Dom.Unfiltered, value, () => Dom.Unfiltered = value); }
    [Doc("Whether its telegrams are encrypted by KNX Data Secure.")]
    public SecurityMode Security { get => Dom.SecurityMode; set => Change("security", Dom.SecurityMode, value, () => Dom.SecurityMode = value); }
    [Doc("The group that it is in.")]
    public GroupApi Group => Scope.Of<GroupApi>(Dom.Parent);
    [Doc("Some group object is linked to it.")]
    public bool IsLinked => Dom.IsConnected;
    [Doc("The group objects that are linked to it.")]
    public GroupObjectApi[] Objects => Scope.All<GroupObjectApi>(Dom.Connectors.Of<Connector>().Select(c => c.Parent));
    [Doc("The devices with a group object that is linked to it.")]
    public DeviceApi[] Devices => [.. Objects.Select(o => o.Device).Distinct()];

    [Doc("Links group objects to it. With { sending: true } it becomes the address that they send to.")]
    public void Link(GroupObjectApi[] objects, LinkOptions? options = null) { foreach (var o in objects) o.Link([this], options); }
    [Doc("Takes away the links to these group objects, or all links.")]
    public void Unlink(GroupObjectApi[]? objects = null) { foreach (var o in objects ?? Objects) o.Unlink([this]); }

    [Doc("Removes the address and all links to it.")]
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
    [Doc("It becomes the address that the object sends to.")]
    public bool Sending { get; set; }
}

[Doc("A datapoint type: what the bits of a value mean.")]
internal sealed class DatapointTypeApi(Scope scope, DomObject dom) : ApiObject<DomObject>(scope, dom)
{
    public override string ToString() => $"{Dpt} {Text}";
    [Doc("The number, as group addresses have it: \"1.001\".")]
    public string Dpt => Scope.NameOf(Dom)!;
    [Doc("The name in the specification: \"DPT_Switch\".")]
    public string Name => Dom is DatapointSubtype s ? s.Name : ((DatapointType)Dom).Name;
    [Doc("What it is for.")]
    public string Text => Dom is DatapointSubtype s ? s.Text : ((DatapointType)Dom).Text;
    [Doc("How many bits a value has.")]
    public int Bits => (int)(Dom is DatapointSubtype s ? s.Parent : (DatapointType)Dom).SizeInBit;
}

internal static class Ranges
{
    /// <summary>The collection that a range is in: that of another one, or that of the installation.</summary>
    public static GroupRangeCollection ParentRangeCollection(this GroupRange r) => r.ParentRange?.GroupRanges ?? r.ParentInstallation.GroupRanges;
}
