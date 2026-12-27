using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;

namespace WorkBench;

internal sealed class Place(Installation installation, Part part)
{
    public Installation Installation { get; } = installation;
    public Part Part { get; } = part;
    public override bool Equals(object? obj) => obj is Place other && other.Installation == Installation && other.Part == Part;
    public override int GetHashCode() => Installation.GetHashCode() ^ (int)Part;
}

internal enum TableKind { Devices, Groups, Objects, Links, Function }

/// <summary>Values as they were when the row was read. Check them again before applying an edit.</summary>
public sealed class Row
{
    internal DomObject Item { get; }
    public string Address { get; } = "";
    public string Name { get; } = "";
    public string Description { get; } = "";
    public string Product { get; } = "";
    public string OrderNumber { get; } = "";
    public string Application { get; } = "";
    public string Room { get; } = "";
    public string Type { get; } = "";
    public string Size { get; } = "";
    public string Links { get; } = "";
    public string DeviceName { get; } = "";
    public string Flags { get; } = "";
    public string Function { get; } = "";
    public string Role { get; } = "";

    private static string TypeName(object? type) => type switch
    {
        DatapointSubtype s => $"{s.Parent?.Number}.{s.Number:000} {s.Text}",
        DatapointType t => $"{t.Number}.* {t.Text}",
        _ => ""
    };

    private static string SizeName(ObjectSize size)
    {
        var name = size.ToString();
        var end = 4;
        while (end < name.Length && char.IsDigit(name[end])) end++;
        return end == 4 ? name : name.Substring(4, end - 4) + " " + name.Substring(end).ToLowerInvariant();
    }

    internal Row(DomObject item)
    {
        Item = item;
        if (item is Device d)
        {
            Address = d.IndividualAddressString ?? "";
            Name = d.Name ?? "";
            Description = d.Description ?? "";
            Product = d.Product?.Text ?? "";
            OrderNumber = d.Product?.OrderNumber ?? "";
            Application = d.Hardware2Program?.ApplicationProgram?.Name ?? "";
            Room = d.Building?.Name ?? "";
        }
        else if (item is ComObjectInstanceRef o)
        {
            DeviceName = $"{o.Parent.IndividualAddressString}  {ProjectTree.NameOf(o.Parent)}";
            Address = o.Number.ToString(CultureInfo.InvariantCulture);
            Name = o.Text ?? "";
            Function = o.FunctionText ?? "";
            Description = o.Description ?? "";
            Links = string.Join(", ", o.Connectors.OfType<Connector>().Select(c => c.GroupAddress?.AddressString).OfType<string>());
            Type = string.Join(", ", o.DatapointTypes.OfType<DomObject>().Select(TypeName));
            Size = SizeName(o.ObjectSize);
            Flags = string.Concat(o.CommunicationFlag ? "C" : "-", o.ReadFlag ? "R" : "-", o.WriteFlag ? "W" : "-",
                o.TransmitFlag ? "T" : "-", o.UpdateFlag ? "U" : "-", o.ReadOnInitFlag ? "I" : "-");
        }
        else
        {
            var reference = item as GroupAddressRef;
            Role = reference?.Role ?? "";
            if ((item as GroupAddress ?? reference?.GroupAddress) is not { } g) return;
            Address = g.AddressString ?? "";
            Name = g.Name ?? "";
            Description = g.Description ?? "";
            Type = TypeName(g.DatapointTypeObject);
            Size = g.ObjectSize is { } size ? SizeName(size) : "";
            Links = string.Join(", ", g.Connectors.OfType<Connector>().Select(c => $"{c.Parent.Parent.IndividualAddressString} {c.Parent.Text}"));
        }
    }

    internal static (TableKind Kind, List<Row> Rows) For(Wanted node)
    {
        switch (node.Key)
        {
            case Device d:
                return (TableKind.Objects, d.ActiveComObjectInstanceRefs.OfType<ComObjectInstanceRef>().Select(o => new Row(o)).ToList());
            case GroupAddress g:
                return (TableKind.Links, g.Connectors.OfType<Connector>().Select(c => new Row(c.Parent)).ToList());
            case BuildingFunction f:
                return (TableKind.Function, f.GroupAddressRefs.OfType<GroupAddressRef>().Select(r => new Row(r)).ToList());
        }
        var below = node.All.Select(n => n.Key);
        if (node.Key is GroupRange or Place { Part: Part.GroupAddresses })
            return (TableKind.Groups, below.OfType<GroupAddress>().Distinct().OrderBy(g => g.Address).Select(g => new Row(g)).ToList());
        return (TableKind.Devices, below.OfType<Device>().Distinct().OrderBy(d => d.IndividualAddress).Select(d => new Row(d)).ToList());
    }

    internal bool Matches(string term) => term.Length == 0 || new[] { Address, Name, Product, OrderNumber, Application, Room,
        Description, Links, Function, Type, DeviceName, Flags, Role, Size }.Any(s => s.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0);

    internal void Apply(Project project, string address, string name, string description)
    {
        var current = new Row(Item);
        if (current.Name != Name || current.Description != Description || current.Address != Address)
            throw new InvalidOperationException("The project has changed. Refresh the table first.");
        using var marker = project.UndoManager.OpenMarker("Edit " + Address);
        if (Item is Device d)
        {
            if (address != Address) Move(d, address);
            if (name != Name) d.Name = name;
            if (description != Description) d.Description = description;
        }
        else if (Item is GroupAddress g)
        {
            if (name != Name) g.Name = name;
            if (description != Description) g.Description = description;
        }
        else throw new InvalidOperationException("This row is read-only.");
        marker.Commit();
    }

    private static void Move(Device device, string address)
    {
        var parts = address.Trim().Split('.').Select(p =>
            byte.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (int)n : -1).ToArray();
        if (parts.Length is not (1 or 3) || parts.Contains(-1) || parts.Length == 3 && (parts[0] > 15 || parts[1] > 15))
            throw new ArgumentException("The address must be a device number or a full address, for example 1.1.5.");
        var line = parts.Length == 1 ? device.Line : device.Installation.Areas.OfType<Area>().FirstOrDefault(a => a.Address == parts[0])
            ?.Lines.OfType<Line>().FirstOrDefault(l => l.Address == parts[1]);
        if (line == null) throw new ArgumentException(parts.Length == 1 ? "The device is not assigned to a line. Enter the full address, for example 1.1.5." : "The line of this address does not exist.");
        var number = (ushort)parts.Last();
        if (line.AllDevicesInLine.OfType<Device>().Any(d => d != device && d.Address == number))
            throw new ArgumentException($"{line.AddressString}.{number} is already in use.");
        if (line != device.Line) line.Link(new[] { device });
        if (device.Address != number) device.Address = number;
    }
}
