// The interfaces that a device offers to others, such as the tunnels of an IP interface.

using System.Xml.Linq;
using Knx.Ets.Sdk.Product;

namespace Knx.Ets.Sdk.Project
{
    public sealed partial class Device
    {
        private readonly Dictionary<string, BusInterface> _busInterfaces = [];

        // The program says which there are; the file has only those that something was written to.
        public BusInterfaceCollection BusInterfaces => Make<BusInterfaceCollection>("All", () =>
        {
            var stored = Stored("BusInterfaces/BusInterface");
            var ids = Program is { } p ? XmlNames.Select(p.Xml, "Static/BusInterfaces/BusInterface").Select(b => (string?)b.Attribute("Id")).OfType<string>() : [];
            return ids.Concat(stored.Keys).Distinct().Select(id =>
            {
                if (!_busInterfaces.TryGetValue(id, out var b)) _busInterfaces[id] = b = Model.Create<BusInterface>(new XElement(Model.Ns + "BusInterface", new XAttribute("RefId", id)), this);
                if (stored.GetValueOrDefault(id) is { } e) b.Xml = e;
                return b;
            });
        });
        public BusInterface BusInterface => BusInterfaces.Of<BusInterface>().FirstOrDefault()!;
    }

    public sealed partial class BusInterface
    {
        private Device Device => (Device)Owner!;
        private XElement? Definition => Device.Program is { } p ? XmlNames.Select(p.Xml, "Static/BusInterfaces/BusInterface").FirstOrDefault(b => (string?)b.Attribute("Id") == RefId) : null;
        internal override void Attach() { if (Xml.Parent == null) Model.Container(Device.Xml, "BusInterfaces").Add(Xml); }
        internal override string? Key(string name) => name == "addressIndex" ? XmlValue.Format(AddressIndex) : base.Key(name);

        public Device Parent => Device;
        public string RefId => Device.FullId(Read("RefId") ?? "");
        public byte AddressIndex => (byte?)(int?)Definition?.Attribute("AddressIndex") ?? 0;
        // The first one has the address of the device, the others have the additional ones.
        public ushort? IndividualAddress => AddressIndex == 0 ? Device.Line != null ? Device.IndividualAddress : null
            : Device.AdditionalAddresses.Select(a => (ushort?)a).ElementAtOrDefault(AddressIndex - 1);

        public BusInterfaceConnectorCollection Connectors => Items<BusInterfaceConnectorCollection>("Connectors/Connector");
        internal override IEnumerable<string> Dependents(string attribute) => [];

        public IEnumerable<BusInterfaceConnector> Link(IEnumerable<GroupRange> groupRanges) => Link(groupRanges.SelectMany(g => g.Xml.Descendants()).Select(e => Model.Wrap(e)).OfType<GroupAddress>().ToList());
        public IEnumerable<BusInterfaceConnector> Link(IEnumerable<GroupAddress> groupAddresses) => Edit("BusInterface.Link", () =>
        {
            Attach();
            var to = Model.Container(Xml, "Connectors");
            var known = Connectors.Of<BusInterfaceConnector>().Select(c => c.GroupAddress).ToHashSet();
            return groupAddresses.Where(known.Add).Select(g =>
            {
                var e = new XElement(Model.Ns + "Connector", new XAttribute("GroupAddressRefId", Model.File.SchemaVersion >= 20 ? g.Id[(g.Id.IndexOf('_') + 1)..] : g.Id));
                to.Add(e);
                return (BusInterfaceConnector)Model.Wrap(e)!;
            }).ToList();
        });
        public void Unlink(IEnumerable<BusInterfaceConnector> connectors) => Edit("BusInterface.Unlink", () => { foreach (var c in connectors.ToList()) c.Xml.Remove(); });
    }

    public sealed partial class BusInterfaceConnector
    {
        public GroupAddress GroupAddress => Ref<GroupAddress>("GroupAddressRefId");
    }

    public sealed partial class GroupAddress
    {
        public RefBusInterfaceCollection BusInterfaces => Make<RefBusInterfaceCollection>("All", () =>
            XmlNames.Select(Model.File.Data, "/BusInterface").Where(b => XmlNames.Select(b, "Connectors/Connector").Any(c => Model.Find((string?)c.Attribute("GroupAddressRefId")) == this))
                .SelectMany(b => Model.Wrap(b.Ancestors().First(d => d.Name.LocalName == "DeviceInstance")) is Device d ? d.BusInterfaces.List.Where(i => i.Xml == b) : []));
    }
}
