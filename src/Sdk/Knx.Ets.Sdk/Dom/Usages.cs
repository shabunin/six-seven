using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Sdk.Templates;
using Knx.Ets.Sdk.Usage;
using SixSeven.Core;

// How the user wants to see the group objects of all devices with the same program. It is no part of a project, and
// is known for as long as the project is open.
namespace Knx.Ets.Sdk
{
    public sealed partial class Root
    {
        private readonly XElement _usages = new("Usages");
        public UsageCollection Usages => Make<UsageCollection>("All", () => _usages.Elements().Select(Model.Wrap<Usage.Usage>));
        internal void Add(XElement usage) { _usages.Add(usage); Model.Renew(); }
        /// <summary>Templates of devices are made in ETS by hand; here are none.</summary>
        public DeviceTemplateCollection DeviceTemplates { get; } = [];
    }
}

namespace Knx.Ets.Sdk.Usage
{
    public sealed partial class Usage
    {
        internal override string? Key(string name) => name == "applicationProgramId" ? ApplicationProgramId : base.Key(name);
        public string ApplicationProgramId => Read("ApplicationProgramId") ?? "";
        public string Name => Read("Name") ?? "";
        public UsageChannelCollection Channels => Items<UsageChannelCollection>("UsageChannel");
        public UsageComObjectReferenceCollection ChannelIndependentComObjectRefs => Items<UsageComObjectReferenceCollection>("UsageComObjectReference");
        public void Link(IEnumerable<ComObjectInstanceRef> comObjectInstanceRefs) => Link(Xml, Model, comObjectInstanceRefs.Select(o => o.ComObjectRef.Id));
        public void Unlink(IEnumerable<ComObjectInstanceRef> comObjectInstanceRefs) => Unlink(Xml, Model, comObjectInstanceRefs);

        internal static void Link(XElement to, Model model, IEnumerable<string> ids)
        {
            foreach (var id in ids.Except(to.Elements("UsageComObjectReference").Select(e => (string)e.Attribute("ComObjectRefId")!)).ToList()) to.Add(new XElement("UsageComObjectReference", new XAttribute("ComObjectRefId", id)));
            model.Renew();
        }

        internal static void Unlink(XElement from, Model model, IEnumerable<ComObjectInstanceRef> objects)
        {
            var ids = objects.Select(o => o.ComObjectRef.Id).ToHashSet();
            from.Elements("UsageComObjectReference").Where(e => ids.Contains((string)e.Attribute("ComObjectRefId")!)).Remove();
            model.Renew();
        }
    }

    public sealed partial class UsageCollection
    {
        /// <summary>Begins with the channels that the program has itself.</summary>
        public Usage Add(Device device)
        {
            var program = device?.Program ?? throw new ArgumentException("The device has no application program.", nameof(device));
            if (this.Of<Usage>().FirstOrDefault(u => u.ApplicationProgramId == program.Id) is { } known) return known;
            var e = new XElement("Usage", new XAttribute("ApplicationProgramId", program.Id), new XAttribute("Name", program.Name));
            static IEnumerable<string> Objects(IEnumerable<XElement> all) => all.Where(o => o.Name.LocalName == "ComObjectRefRef").Select(o => (string?)o.Attribute("RefId")).OfType<string>().Distinct();
            var dynamic = XmlNames.Select(program.Xml, "Dynamic").FirstOrDefault();
            var channels = dynamic?.Descendants().Where(c => c.Name.LocalName == "Channel").ToList() ?? [];
            foreach (var (c, i) in channels.Select((c, i) => (c, i)))
            {
                var channel = new XElement("UsageChannel", new XAttribute("Name", Model.File.Text(c, "Text") ?? Model.File.Text(c, "Name") ?? ""), new XAttribute("Index", i), new XAttribute("DisplayEmpty", false));
                Usage.Link(channel, Model, Objects(c.Descendants()));
                e.Add(channel);
            }
            Usage.Link(e, Model, Objects(dynamic?.Descendants().Where(o => !o.Ancestors().Any(a => a.Name.LocalName == "Channel")) ?? []));
            Model.Root.Add(e);
            return Model.Wrap<Usage>(e);
        }
    }

    public sealed partial class UsageChannel
    {
        public string Name { get => Read("Name") ?? ""; set => Put("Name", value); }
        public int Index { get => Get<int>("Index"); set => Put("Index", value); }
        public bool DisplayEmpty { get => Get<bool>("DisplayEmpty"); set => Put("DisplayEmpty", value); }
        public UsageComObjectReferenceCollection ComObjectsRefs => Items<UsageComObjectReferenceCollection>("UsageComObjectReference");
        public void Link(IEnumerable<ComObjectInstanceRef> comObjectInstanceRefs) => Usage.Link(Xml, Model, comObjectInstanceRefs.Select(o => o.ComObjectRef.Id));
        public void Unlink(IEnumerable<ComObjectInstanceRef> comObjectInstanceRefs) => Usage.Unlink(Xml, Model, comObjectInstanceRefs);
        // It is not in the project, so it is not in its history either.
        private void Put(string name, object value) { Xml.SetAttributeValue(name, value); Model.Renew(); Raise(name); }
    }

    public sealed partial class UsageChannelCollection
    {
        public UsageChannel Add(string name, bool displayEmpty = true, int? index = null) => Add([name], displayEmpty, index);
        public UsageChannel Add(IEnumerable<string> names, bool displayEmpty = true, int? index = null, ushort count = 1)
        {
            XElement? last = null;
            for (var i = 0; i < count; i++)
                foreach (var n in names)
                {
                    last = new XElement("UsageChannel", new XAttribute("Name", Unique(n)), new XAttribute("Index", index ?? this.Of<UsageChannel>().Select(c => c.Index).DefaultIfEmpty(-1).Max() + 1), new XAttribute("DisplayEmpty", displayEmpty));
                    Xml.Add(last);
                    Model.Renew();
                }
            return last == null ? throw new ArgumentException("A name is required.", nameof(names)) : Model.Wrap<UsageChannel>(last);
        }
    }

    public sealed partial class UsageComObjectReference
    {
        public string ComObjectRefId => Read("ComObjectRefId") ?? "";
    }
}

namespace Knx.Ets.Sdk.Templates
{
    public partial class DeviceTemplate
    {
        public string ApplicationProgramName { get; internal init; } = "";
        public string ApplicationProgramVersion { get; internal init; } = "";
        public string BusCurrent { get; internal init; } = "";
        public string Comment { get; internal init; } = "";
        public string DefaultGateway { get; internal init; } = "";
        public string DeviceDescription { get; internal init; } = "";
        public string Hardware2ProgramId { get; internal init; } = "";
        public string HardwareId { get; internal init; } = "";
        public string InstallationHints { get; internal init; } = "";
        public string IpAddress { get; internal init; } = "";
        public ApplicationProgramIpConfig IpConfig { get; internal init; }
        public string IpConfigAssign { get; internal init; } = "";
        public bool IsCommunicationObjectVisibilityCalculated { get; internal init; }
        public bool IsCoupler { get; internal init; }
        public bool IsRailMounted { get; internal init; }
        public bool IsRfRetransmitter { get; internal init; }
        public bool IsSecureEnabled { get; internal init; }
        public bool LegacyProxyCommunicationObjects { get; internal init; }
        public string MacAddress { get; internal init; } = "";
        public string ManufacturerId { get; internal init; } = "";
        public string ManufacturerName { get; internal init; } = "";
        public ushort MaskVersion { get; internal init; }
        public List<string> MediumTypes { get; internal init; } = [];
        public string PeiProgramName { get; internal init; } = "";
        public string ProductId { get; internal init; } = "";
        public string ProductOrderNumber { get; internal init; } = "";
        public string ProductText { get; internal init; } = "";
        public bool RequiresExternalSoftware { get; internal init; }
        public string SubnetMask { get; internal init; } = "";
    }

    public partial class DeviceTemplateCollection
    {
        public new DeviceTemplate this[int index] => base[index];
        public new IEnumerator<DeviceTemplate> GetEnumerator() => base.GetEnumerator();
        public void Initialize() { }
    }
}
