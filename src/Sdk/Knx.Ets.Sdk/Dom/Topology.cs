// Areas, lines, segments and the devices on them.

using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.UnifiedCatalog;

namespace Knx.Ets.Sdk.Project
{
    public sealed partial class Area
    {
        internal override IEnumerable<string> Dependents(string attribute) => Addresses.Below(this, attribute);
        internal override void Touched(string attribute) { if (attribute == "Address") Addresses.Renumbered(Xml, Model); }
        public override string ToString() => $"{Address} {Name}".Trim();
        public RefDeviceCollection AllDevicesInArea => Make<RefDeviceCollection>("All", () => XmlNames.Select(Xml, "/DeviceInstance").Select(Model.Wrap<Device>));
        public void Move(Line sourceLine, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Move([sourceLine], addressAllocations, startAddressOrOffset);
        public void Move(IEnumerable<Line> sourceLines, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Edit("Area.Move", () =>
        {
            foreach (var l in sourceLines.ToList())
            {
                var (address, isOther) = (Lines.Next(addressAllocations, startAddressOrOffset, l.Address), l.Area != this);
                isOther |= address != l.Address;
                l.Xml.Remove();
                Xml.Add(l.Xml);
                // Not before: the history does not see what happens to an element that is nowhere.
                l.Xml.SetAttributeValue("Address", address);
                if (isOther) Addresses.Renumbered(l.Xml, Model);
            }
        });
    }

    internal static class Addresses
    {
        /// <summary>The devices in an area, a line or a segment have another address now than the one that was loaded.</summary>
        public static void Renumbered(XElement around, Model model)
        {
            foreach (var d in XmlNames.Select(around, "/DeviceInstance").ToList()) model.Wrap<Device>(d).Touched("Address");
        }

        /// <summary>The address of an area or a line is a part of those of all devices in it.</summary>
        public static IEnumerable<string> Below(DomObject of, string attribute)
        {
            if (attribute != "Address") return [];
            foreach (var d in Model.Below<Device>(of.Xml)) foreach (var p in new[] { "IndividualAddress", "IndividualAddressString" }) d.Raise(p);
            foreach (var l in Model.Below<Line>(of.Xml)) l.Raise("AddressString");
            return ["AddressString"];
        }

        /// <summary>Repeats the sources and gives each copy an address.</summary>
        public static List<T> Copies<T>(DomCollectionBase to, IEnumerable<T> sources, int count, AddressAllocations how, int start, GroupAddressStrategy? strategy, Func<T, int?> addressOf, Func<AddressAllocations, int, int?, int> next) where T : DomObject =>
            to.Edit(typeof(T).Name + ".Copy", () =>
            {
                var all = sources.ToList();
                var result = new List<T>();
                for (var i = 1; i <= count; i++)
                {
                    var made = new Dictionary<string, GroupAddress>();
                    foreach (var s in all)
                    {
                        var copy = to.Model.Copy(s.Xml, to.InstallationXml);
                        copy.SetAttributeValue("Address", next(how, how == AddressAllocations.WithOffset ? start * i : start, addressOf(s)));
                        result.Add(to.Append<T>(copy));
                        strategy?.Apply(to.Model, copy, made);
                    }
                }
                return result;
            });
    }

    public sealed partial class AreaCollection
    {
        public static ushort MaximumAreas => 16;
        private int Next(AddressAllocations how, int start, int? source = null) => Free.Next([.. this.Of<Area>().Select(a => (int)a.Address)], how == AddressAllocations.FirstFree ? 1 : 0, MaximumAreas - 1, how, start, source);

        public IEnumerable<Area> Add() => Add("");
        public IEnumerable<Area> Add(string name) => Add(name, 1);
        public IEnumerable<Area> Add(string name, ushort count) => Add(name, count, AddressAllocations.FirstFree);
        public IEnumerable<Area> Add(string name, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Edit("AreaCollection.Add", () =>
            Enumerable.Range(0, count).Select(_ => Append<Area>(Model.New("Area", "A", InstallationXml,
                new XAttribute("Address", Next(addressAllocations, startAddressOrOffset)), new XAttribute("Name", Unique(string.IsNullOrEmpty(name) ? "New area" : name, count > 1))))).ToList());

        public IEnumerable<Area> Copy(IEnumerable<Area> sourceAreas, ushort copyCount) => Copy(sourceAreas, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<Area> Copy(IEnumerable<Area> sourceAreas, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceAreas, copyCount, GroupAddressStrategy.DontCopy(), addressAllocations, startAddressOrOffset);
        public IEnumerable<Area> Copy(IEnumerable<Area> sourceAreas, ushort copyCount, GroupAddressStrategy groupAddressStrategy, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) =>
            Addresses.Copies(this, sourceAreas, copyCount, addressAllocations, startAddressOrOffset, groupAddressStrategy, a => a.Address, Next);
    }

    public sealed partial class Line
    {
        private AdditionalGroupAddressCollection? _additional;
        public AdditionalGroupAddressCollection AdditionalGroupAddresses => _additional ??= Model.Create<AdditionalGroupAddressCollection>(Xml, this);

        internal override IEnumerable<string> Dependents(string attribute) => Addresses.Below(this, attribute);
        internal override void Touched(string attribute) { if (attribute == "Address") Addresses.Renumbered(Xml, Model); }
        public override string ToString() => $"{AddressString} {Name}".Trim();
        public Area Area => Parent;
        public string AddressString => $"{Parent?.Address}.{Address}";
        /// <summary>The segments; a line of an older file is its own only segment.</summary>
        public SegmentCollection Segments => Make<SegmentCollection>("Segments", () =>
            XmlNames.Select(Xml, "Segment").Any() ? XmlNames.Select(Xml, "Segment").Select(Model.Wrap<Segment>) : [Model.Wrap<Segment>(Xml)]);
        internal Segment MainSegment => Segments.At<Segment>(0);
        public RefDeviceCollection AllDevicesInLine => Make<RefDeviceCollection>("All", () => XmlNames.Select(Xml, "/DeviceInstance").Select(Model.Wrap<Device>));
        public RefDeviceCollection Devices => Make<RefDeviceCollection>("Main", () => MainSegment.Devices.List);
        public MediumType MediumType => MainSegment.MediumType;
        public ulong DomainAddress { get => MainSegment.DomainAddress; set => MainSegment.DomainAddress = value; }
        public KnxMulticastAddress RoutingMulticastAddress
        {
            get => Read("IPRoutingMulticastAddress") is { Length: > 0 } a ? new KnxMulticastAddress(a) : new KnxMulticastAddress();
            set => Set("IPRoutingMulticastAddress", value?.MulticastAddress?.ToString());
        }
        public void ChangeMediumType(MediumType newMediumType) => MainSegment.ChangeMediumType(newMediumType);
        public void Link(IEnumerable<Device> devices) => MainSegment.Link(devices);
        public void Link(IEnumerable<Device> devices, AddressAllocations addressAllocationsFallback, ushort startAddressOrOffset = 0) => MainSegment.Link(devices, addressAllocationsFallback, startAddressOrOffset);
        public void Move(IEnumerable<Segment> sourceSegments) => Edit("Line.Move", () =>
        {
            foreach (var s in sourceSegments.ToList())
            {
                if (s.Xml.Name.LocalName != "Segment") throw new InvalidOperationException("The only segment of a line cannot be moved.");
                var (number, isOther) = (XmlNames.Select(Xml, "Segment").Select(e => (int?)e.Attribute("Number") ?? 0).DefaultIfEmpty(-1).Max() + 1, s.Parent != this);
                s.Xml.Remove();
                Xml.Add(s.Xml);
                s.Xml.SetAttributeValue("Number", number);
                if (isOther) Addresses.Renumbered(s.Xml, Model);
            }
        });
    }

    public sealed partial class LineCollection
    {
        public static ushort MaximumLines => 16;
        public ushort MaximumAllowedLines => MaximumLines;
        internal int Next(AddressAllocations how, int start, int? source = null) => Free.Next([.. this.Of<Line>().Select(a => (int)a.Address)], how == AddressAllocations.FirstFree && Count > 0 ? 1 : 0, MaximumLines - 1, how, start, source);

        public IEnumerable<Line> Add(MediumType? mediumType = null) => Add("", mediumType);
        public IEnumerable<Line> Add(string name, MediumType? mediumType = null) => Add(name, 1, mediumType);
        public IEnumerable<Line> Add(string name, ushort count, MediumType? mediumType = null) => Add(name, count, AddressAllocations.FirstFree, 0, mediumType);
        public IEnumerable<Line> Add(string name, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0, MediumType? mediumType = null) => Edit("LineCollection.Add", () =>
            Enumerable.Range(0, count).Select(_ =>
            {
                var e = Model.New("Line", "L", InstallationXml, new XAttribute("Address", Next(addressAllocations, startAddressOrOffset)), new XAttribute("Name", Unique(string.IsNullOrEmpty(name) ? "New line" : name, count > 1)));
                var medium = new XAttribute("MediumTypeRefId", mediumType?.Id ?? "MT-0");
                // Segments came with ETS 6.
                if (Model.File.SchemaVersion >= 21) e.Add(Model.New("Segment", "S", InstallationXml, new XAttribute("Number", 0), medium)); else e.Add(medium);
                return Append<Line>(e);
            }).ToList());

        public IEnumerable<Line> Copy(IEnumerable<Line> sourceLines, ushort copyCount) => Copy(sourceLines, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<Line> Copy(IEnumerable<Line> sourceLines, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceLines, copyCount, GroupAddressStrategy.DontCopy(), addressAllocations, startAddressOrOffset);
        public IEnumerable<Line> Copy(IEnumerable<Line> sourceLines, ushort copyCount, GroupAddressStrategy groupAddressStrategy, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) =>
            Addresses.Copies(this, sourceLines, copyCount, addressAllocations, startAddressOrOffset, groupAddressStrategy, l => l.Address, Next);
    }

    public sealed partial class Segment
    {
        public override string ToString() => $"{Parent?.AddressString}:{Number} {Name}".Trim();
        public string Name { get => Get<string>("Name"); set => Set("Name", value); }
        public int Number => Get<int>("Number");
        public MediumType MediumType => Ref<MediumType>("MediumTypeRefId");
        public ulong DomainAddress { get => Get<ulong>("DomainAddress"); set => Set("DomainAddress", value); }
        public RefDeviceCollection Devices => Make<RefDeviceCollection>("All", () => XmlNames.Select(Xml, "DeviceInstance").Select(Model.Wrap<Device>));
        public void ChangeMediumType(MediumType newMediumType) => SetRef("MediumTypeRefId", newMediumType);

        /// <summary>The addresses that the devices of the line and their tunnels have. Of a tunnel the file has only the last part.</summary>
        /// <param name="but">A tunnel that gets another address now.</param>
        private HashSet<int> Used(XElement? but = null) => [.. Parent.AllDevicesInLine.Of<Device>().SelectMany(d =>
            XmlNames.Select(d.Xml, "AdditionalAddresses/Address").Where(t => t != but).Select(t => (int?)t.Attribute("Address") & 0xFF).Append(d.Address)).OfType<int>()];

        // 0 is for the coupler of the line.
        internal int Next(AddressAllocations how, int start, int? source = null) => Free.Next(Used(), how == AddressAllocations.FirstFree ? 1 : 0, 255, how, start, source);

        /// <summary>
        /// Gives a tunnel of a device that is new in the line an address of its own: the one that it has where that is free,
        /// or else the first free one.
        /// </summary>
        /// <param name="far">How far the copy is from its source, when the copies are counted on from it.</param>
        internal void Renumber(XElement tunnel, int far)
        {
            if ((int?)tunnel.Attribute("Address") is not { } old) return;
            var (used, wanted) = (Used(tunnel), (old & 0xFF) + far);
            var now = wanted is > 0 and <= 255 && !used.Contains(wanted) ? wanted : Free.Next(used, 1, 255, AddressAllocations.FirstFree);
            if (now != old) tunnel.SetAttributeValue("Address", now);
        }

        public void Link(IEnumerable<Device> devices) => Link(devices, AddressAllocations.FirstFree);
        /// <summary>Brings devices here; they keep their addresses where these are free, and so do their tunnels.</summary>
        public void Link(IEnumerable<Device> devices, AddressAllocations addressAllocationsFallback, ushort startAddressOrOffset = 0) => Edit("Segment.Link", () =>
        {
            foreach (var d in devices.ToList())
            {
                // The tunnels of a router have addresses in the line too.
                var taken = Parent.AllDevicesInLine.Of<Device>().Any(o => o != d && (o.Address == d.Address || o.AdditionalAddresses.Any(a => (a & 0xFF) == d.Address)));
                d.Xml.Remove();
                Model.File.Place(Xml, d.Xml);
                // Not before: now its own tunnels are in the line, and it does not take the address of one of them.
                var address = d.Address is { } own && !taken ? own : Next(addressAllocationsFallback, startAddressOrOffset, d.Address);
                d.Xml.SetAttributeValue("Address", address);
                foreach (var t in XmlNames.Select(d.Xml, "AdditionalAddresses/Address").ToList()) Renumber(t, 0);
                d.Touched("Address");
            }
        });

        public IReadOnlyDictionary<byte, Device> GetFastAckSlots(GroupAddress groupAddress, RFRxCapabilities mode) =>
            Devices.Of<Device>().SelectMany(d => d.RfFastAckSlots.Of<RfFastAckSlot>().Where(s => s.GroupAddress == groupAddress).Select(s => (Slot: (byte)s.Slot, Device: d))).GroupBy(s => s.Slot).ToDictionary(g => g.Key, g => g.First().Device);
    }

    public sealed partial class SegmentCollection
    {
        public ushort MaximumAllowedSegments => 16;
        public IEnumerable<Segment> Add(IEnumerable<string> names, ushort count, ulong domainAddress = 0, MediumType? mediumType = null) => Edit("SegmentCollection.Add", () =>
        {
            if (Model.File.SchemaVersion < 21) throw new NotSupportedException("Projects of ETS 5 have no segments.");
            return Enumerable.Range(0, count).SelectMany(_ => names.Select(n => Append<Segment>(Model.New("Segment", "S", InstallationXml, new XAttribute("Number", this.Of<Segment>().Max(s => s.Number) + 1), new XAttribute("Name", n),
                new XAttribute("MediumTypeRefId", mediumType?.Id ?? "MT-0"), domainAddress == 0 ? null : new XAttribute("DomainAddress", domainAddress))))).ToList();
        });

        public IEnumerable<Segment> Copy(IEnumerable<Segment> sourceSegments, ushort copyCount, GroupAddressStrategy groupAddressStrategy) => Edit("SegmentCollection.Copy", () =>
        {
            var all = sourceSegments.ToList();
            var result = new List<Segment>();
            for (var i = 0; i < copyCount; i++)
                foreach (var s in all)
                {
                    var to = Add([UniqueCopy(s.Name)], 1, s.DomainAddress, s.MediumType).First();
                    // A line has every address only once, also in its other segments.
                    if (s.Devices.Count > 0) AllDevices.Copy(s.Devices.Of<Device>().ToList(), to, 1, groupAddressStrategy ?? GroupAddressStrategy.DontCopy(), AddressAllocations.FirstFree);
                    result.Add(to);
                }
            return result;
        });
        private DeviceCollection AllDevices => Parent.Parent.Parent.AllDevices;
    }

    public sealed partial class Device
    {
        internal override IEnumerable<string> Dependents(string attribute) => attribute switch
        {
            "Address" => ["IndividualAddress", "IndividualAddressString"],
            "Hardware2ProgramRefId" => ["Hardware2Program"],
            "ProductRefId" => ["Product"],
            _ => [],
        };
        internal override string? Key(string name) => name == "individualAddress" ? XmlValue.Format(IndividualAddress) : base.Key(name);
        public override string ToString() => $"{IndividualAddressString} {(Name.Length > 0 ? Name : Product?.Text)}".Trim();

        public Installation Installation => Parent;
        public Line Line => Up<Line>();
        public Segment Segment => Up<Segment>() ?? Line?.MainSegment!;
        public ushort? IndividualAddress => Line is { } l && Address is { } a ? (ushort)(l.Parent.Address << 12 | l.Address << 8 | a) : null;
        public string IndividualAddressString => Line is not { } l ? "-.-.-" : $"{l.Parent.Address}.{l.Address}.{Address?.ToString() ?? "-"}";
        public BuildingPart Building => Model.HolderOf(Id).OfType<BuildingPart>().FirstOrDefault()!;
        public Trade Trade => Model.HolderOf(Id).OfType<Trade>().FirstOrDefault()!;
        public AdditionalDeviceAddressCollection AdditionalAddresses => _additional ??= Model.Create<AdditionalDeviceAddressCollection>(Xml, this);
        private AdditionalDeviceAddressCollection? _additional;
    }

    public sealed partial class AdditionalDeviceAddressCollection
    {
        private AdditionalDeviceAddressInfoCollection Infos => ((Device)Owner!).AdditionalAddressInfos;
        private List<ushort> All => [.. Infos.Of<AdditionalDeviceAddressInfo>().Select(i => (ushort)i.Address)];
        public void Add(ushort additionalAddress) => Add([additionalAddress]);
        public void Add(IEnumerable<ushort> additionalAddresses) => Infos.Add(additionalAddresses);
        public IEnumerator<ushort> GetEnumerator() => All.GetEnumerator();
        public int Count => Infos.Count;
        public ushort this[int index] => All[index];
    }

    public sealed partial class AdditionalDeviceAddressInfo
    {
        public byte Index => (byte)Xml.ElementsBeforeSelf().Count();
    }

    public sealed partial class AdditionalDeviceAddressInfoCollection
    {
        public void Add(IEnumerable<ushort> additionalAddresses) => Edit("AdditionalDeviceAddressInfoCollection.Add", () =>
        {
            foreach (var a in additionalAddresses) Append<AdditionalDeviceAddressInfo>(new XElement(Model.Ns + "Address", new XAttribute("Address", a)));
        });
    }

    public sealed partial class DeviceBinaryData
    {
        public Product.ApplicationBinaryData ApplicationBinaryData => Ref<Product.ApplicationBinaryData>("RefId");

        /// <summary>ETS keeps the data in a file of their own beside the project.</summary>
        public byte[] Data
        {
            // An uninitialized entry has no stream. An explicitly saved empty stream has zero bytes.
            get => XmlNames.Select(Xml, "Data").FirstOrDefault() is { } within ? Convert.FromBase64String(within.Value) : Model.File.Archive.Read(Model.File.BinaryFile(Id))!;
            set => Edit("DeviceBinaryData.Data", () =>
            {
                XmlNames.Select(Xml, "Data").FirstOrDefault()?.Remove();
                Model.File.SetFile(Model.File.BinaryFile(Id), value);
            });
        }
    }

    public sealed partial class DeviceBinaryDataCollection
    {
        public DeviceBinaryData Add(string name) => Edit("DeviceBinaryDataCollection.Add", () => Append<DeviceBinaryData>(new XElement(Model.Ns + "BinaryData", new XAttribute("Id", FreeId(name)), new XAttribute("Name", name), new XAttribute("DoNotCopy", "false"))));

        /// <summary>The identifier is that of the device and the name, with all but letters and digits written as numbers.</summary>
        private string FreeId(string name)
        {
            var id = $"{Up<Device>().Id}_{string.Concat(System.Text.Encoding.UTF8.GetBytes(name).Select(b => char.IsAsciiLetterOrDigit((char)b) ? $"{(char)b}" : $".{b:X2}"))}";
            var n = 1;
            var free = id;
            while (Model.File.Find(free) != null) free = $"{id}.2E{++n}";
            return free;
        }
    }

    public sealed partial class RefUnassignedDeviceCollection
    {
        public void Move(Device sourceDevice) => Move([sourceDevice]);
        public void Move(IEnumerable<Device> sourceDevices) => Edit("UnassignedDevices.Move", () =>
        {
            var to = Model.Container(InstallationXml, "Topology/UnassignedDevices");
            foreach (var d in sourceDevices.ToList())
            {
                d.Xml.Remove();
                to.Add(d.Xml);
            }
        });
    }

    public sealed partial class DeviceCollection
    {
        private List<Device> Make(Segment? segment, DomObject? holder, Product.Product product, Hardware2Program program, int count, AddressAllocations how, int start) => Edit("DeviceCollection.Add", () =>
        {
            ArgumentNullException.ThrowIfNull(product);
            return Enumerable.Range(0, count).Select(_ =>
            {
                var e = Model.New("DeviceInstance", "DI", InstallationXml, segment == null ? null : new XAttribute("Address", segment.Next(how, start)),
                    new XAttribute("ProductRefId", product.Id), program is null ? null : new XAttribute("Hardware2ProgramRefId", program.Id),
                    Model.File.NewDevice());
                Model.File.Place(segment?.Xml ?? Model.Container(InstallationXml, "Topology/UnassignedDevices"), e);
                var d = Model.Wrap<Device>(e);
                d.Begin();
                (holder as BuildingPart)?.Link(d);
                (holder as Trade)?.Link(d);
                return d;
            }).ToList();
        });

        private static (Product.Product, Hardware2Program) Of(CatalogItem c) => (c.Product, c.Hardware2Program);
        private (Product.Product, Hardware2Program) Of(UnifiedCatalogItem c)
        {
            // One of a product database comes into the project with its first device.
            Model.Root.InternalizeProductData(c);
            return Of(Model.Find(c.Id) as CatalogItem ?? throw new InvalidOperationException($"The product {c.Name} is not in the project."));
        }
        private List<Device> Make(Segment? s, DomObject? holder, (Product.Product Product, Hardware2Program Program) what, int count, AddressAllocations how, int start) => Make(s, holder, what.Product, what.Program, count, how, start);

        public IEnumerable<Device> Add(CatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(null, null, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(UnifiedCatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(null, null, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(BuildingPart buildingPart, CatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(Line(buildingPart), buildingPart, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(BuildingPart buildingPart, UnifiedCatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(Line(buildingPart), buildingPart, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Line line, CatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(line.MainSegment, null, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Line line, Product.Product product, Hardware2Program hardware2Program, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(line.MainSegment, null, product, hardware2Program, count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Line line, UnifiedCatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(line.MainSegment, null, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Segment segment, CatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(segment, null, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Segment segment, Product.Product product, Hardware2Program hardware2Program, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(segment, null, product, hardware2Program, count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Segment segment, UnifiedCatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(segment, null, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Trade trade, CatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(null, trade, Of(catalogItem), count, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Add(Trade trade, UnifiedCatalogItem catalogItem, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Make(null, trade, Of(catalogItem), count, addressAllocations, startAddressOrOffset);

        /// <summary>The line that a building, or the one around it, names for new devices.</summary>
        private static Segment? Line(BuildingPart? b) => b == null ? null : b.CurrentLine?.MainSegment ?? Line(b.ParentBuildingPart);

        private List<Device> Copies(IEnumerable<Device> sources, Func<Device, Segment?> target, DomObject? holder, int count, GroupAddressStrategy? strategy, AddressAllocations how, int start) => Edit("DeviceCollection.Copy", () =>
        {
            var all = sources.ToList();
            var result = new List<Device>();
            var tunnels = new List<(XElement Tunnel, Segment In, int Far)>();
            for (var i = 1; i <= count; i++)
            {
                var made = new Dictionary<string, GroupAddress>();
                foreach (var s in all)
                {
                    var copy = Model.Copy(s.Xml, InstallationXml);
                    var segment = target(s);
                    if (segment != null)
                    {
                        copy.SetAttributeValue("Address", segment.Next(how, how == AddressAllocations.WithOffset ? start * i : start, s.Address));
                        tunnels.AddRange(XmlNames.Select(copy, "AdditionalAddresses/Address").Select(t => (t, segment, how == AddressAllocations.WithOffset ? start * i : 0)));
                    }
                    Model.File.Place(segment?.Xml ?? Model.Container(InstallationXml, "Topology/UnassignedDevices"), copy);
                    strategy?.Apply(Model, copy, made);
                    var d = Model.Wrap<Device>(copy);
                    ((holder ?? s.Building) as BuildingPart)?.Link(d);
                    (holder as Trade ?? s.Trade)?.Link(d);
                    result.Add(d);
                }
            }
            // A device and each of its tunnels have an address of their own in the line, so those of a copy cannot be those
            // of its source. They come last, so that no tunnel takes what a device wants.
            foreach (var (tunnel, segment, far) in tunnels) segment.Renumber(tunnel, far);
            return result;
        });

        // A copy has no links, unless the app asks for them.
        private static readonly GroupAddressStrategy Plain = GroupAddressStrategy.DontCopy();
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, ushort copyCount) => Copy(sourceDevices, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceDevices, copyCount, Plain, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, ushort copyCount, GroupAddressStrategy groupAddressStrategy, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copies(sourceDevices, d => d.Segment, null, copyCount, groupAddressStrategy, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, BuildingPart targetBuildingPart, ushort copyCount) => Copy(sourceDevices, targetBuildingPart, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, BuildingPart targetBuildingPart, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceDevices, targetBuildingPart, copyCount, Plain, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, BuildingPart targetBuildingPart, ushort copyCount, GroupAddressStrategy groupAddressStrategy, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copies(sourceDevices, d => d.Segment, targetBuildingPart, copyCount, groupAddressStrategy, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Line targetLine, ushort copyCount) => Copy(sourceDevices, targetLine, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Line targetLine, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceDevices, targetLine, copyCount, Plain, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Line targetLine, ushort copyCount, GroupAddressStrategy groupAddressStrategy, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceDevices, targetLine.MainSegment, copyCount, groupAddressStrategy, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Segment targetSegment, ushort copyCount) => Copy(sourceDevices, targetSegment, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Segment targetSegment, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceDevices, targetSegment, copyCount, Plain, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Segment targetSegment, ushort copyCount, GroupAddressStrategy groupAddressStrategy, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copies(sourceDevices, _ => targetSegment, null, copyCount, groupAddressStrategy, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Trade targetTrade, ushort copyCount) => Copy(sourceDevices, targetTrade, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Trade targetTrade, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copy(sourceDevices, targetTrade, copyCount, Plain, addressAllocations, startAddressOrOffset);
        public IEnumerable<Device> Copy(IEnumerable<Device> sourceDevices, Trade targetTrade, ushort copyCount, GroupAddressStrategy groupAddressStrategy, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Copies(sourceDevices, d => d.Segment, targetTrade, copyCount, groupAddressStrategy, addressAllocations, startAddressOrOffset);
    }
}
