// What a device is made of: group objects with their links, parameters, channels, modules.

using System.Collections.ObjectModel;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using SixSeven.Core;

namespace Knx.Ets.Sdk.Project
{
    public sealed partial class Device
    {
        private readonly Dictionary<string, ComObjectInstanceRef> _objects = [];
        private readonly Dictionary<string, ParameterInstanceRef> _parameters = [];
        private DeviceValues _shownFor = [];
        private Shown? _shown;
        private string? _shownBy;

        internal ApplicationProgram? Program => Hardware2Program?.ApplicationProgram;

        /// <summary>The identifier of something in this device that stands for a part of its program.</summary>
        internal string IdOf(string fullId) => Id + "_" + (Program is { } p && fullId.StartsWith(p.Id + "_", StringComparison.Ordinal) ? fullId[(p.Id.Length + 1)..] : fullId);

        /// <summary>The full identifier of a part of the program: newer files leave out the program in O-1_R-1.</summary>
        internal string FullId(string refId) => refId.StartsWith("M-", StringComparison.Ordinal) && refId.Contains("_A-") || Program is not { } p ? refId : p.Id + "_" + refId;

        /// <summary>The elements that the file has for a kind of part, by full identifier.</summary>
        private Dictionary<string, XElement> Stored(string path)
        {
            var found = new Dictionary<string, XElement>();
            foreach (var e in XmlNames.Select(Xml, path)) if ((string?)e.Attribute("RefId") is { } id) found[FullId(id)] = e;
            return found;
        }

        private Dictionary<string, XElement> _storedObjects = [], _storedParameters = [];
        private int _storedVersion = -1;

        private void Refresh()
        {
            if (_storedVersion == Model.Version) return;
            _storedObjects = Stored("ComObjectInstanceRefs/ComObjectInstanceRef");
            _storedParameters = Stored("ParameterInstanceRefs/ParameterInstanceRef");
            foreach (var (id, e) in _storedObjects) if (_objects.TryGetValue(id, out var o)) Model.Tie(o.Xml = e, o);
            foreach (var (id, e) in _storedParameters) if (_parameters.TryGetValue(id, out var p)) Model.Tie(p.Xml = e, p);
            _values = null;
            _storedVersion = Model.Version;
        }

        /// <summary>Tells the objects of a part whose element has come or gone.</summary>
        internal void PartChanged(XElement e)
        {
            if (FullId((string?)e.Attribute("RefId") ?? "") is not { Length: > 0 } id) return;
            foreach (var o in new DomObject?[] { _objects.GetValueOrDefault(id), _parameters.GetValueOrDefault(id) })
            {
                if (o == null) continue;
                // Somebody else may have made another element for it, and what was made here is thrown away.
                if (e.Document != null && o.Xml.Document == null) Model.Tie(o.Xml = e, o);
                foreach (var a in e.Attributes().Select(a => a.Name.LocalName).Where(a => a != "RefId").ToArray()) o.RaiseFor(a);
            }
        }

        internal override void Touched(string attribute) => KnxProject.Changed(Xml, attribute == "Address" ? "IndividualAddressLoaded" : null);

        /// <summary>Sets parameters with all that follows from it.</summary>
        internal void Configure(IEnumerable<KeyValuePair<string, string>> values) => After(() => Model.File.Configuration(Xml)!.Set(values, true));
        /// <summary>Gives a new device the values that its program assigns.</summary>
        internal void Begin() => After(() => Model.File.Configuration(Xml)?.Open());

        private void After(Action change)
        {
            var before = Shown;
            change();
            var after = Shown;
            // Each change of a value makes a new one, and most of these say the same.
            if (before == after || before.ObjectSet.SetEquals(after.ObjectSet) && before.ParameterSet.SetEquals(after.ParameterSet) && before.Given.SetEquals(after.Given)) return;
            IsActivityChanged = true;
            foreach (var (id, o) in _objects) if (before.ObjectSet.Contains(id) != after.ObjectSet.Contains(id)) o.Raise("IsActive");
            foreach (var (id, p) in _parameters) if (IsInUse(before, id) != IsInUse(after, id)) p.Raise("IsActive");
        }

        /// <summary>An app may ask for a parameter that nobody sees, because the program has just given it a value.</summary>
        internal static bool IsInUse(Shown shown, string parameter) => shown.ParameterSet.Contains(parameter) || shown.Given.Contains(parameter);

        private bool IsActivityChanged { get; set; }
        public bool HasAnyActivityChangedSinceLastCall { get { var was = IsActivityChanged; IsActivityChanged = false; return was; } }

        private T Of<T>(Dictionary<string, T> known, Dictionary<string, XElement> stored, string element, string fullId) where T : DomObject
        {
            if (known.TryGetValue(fullId, out var o)) return o;
            var e = stored.GetValueOrDefault(fullId) ?? new XElement(Model.Ns + element, new XAttribute("RefId", Model.File.SchemaVersion >= 20 && element[0] == 'C' && Program is { } p ? fullId[(p.Id.Length + 1)..] : fullId));
            var made = known[fullId] = Model.Create<T>(e, this);
            Model.Tie(e, made);
            return made;
        }

        internal ComObjectInstanceRef Object(string refId)
        {
            lock (Model.CollectionGate) { Refresh(); return Of(_objects, _storedObjects, "ComObjectInstanceRef", FullId(refId)); }
        }

        internal ParameterInstanceRef Parameter(string refId)
        {
            lock (Model.CollectionGate) { Refresh(); return Of(_parameters, _storedParameters, "ParameterInstanceRef", FullId(refId)); }
        }

        /// <summary>The instance of a module that a part belongs to, if it belongs to one.</summary>
        internal ModuleInstance? Module(string id) => ModuleOf(id) is { Length: > 0 } name ? ModuleInstances.Of<ModuleInstance>().FirstOrDefault(m => ModuleOf(m.Id) == name) : null;

        /// <summary>The values that the file has, by the full identifiers of the references.</summary>
        internal DeviceValues StoredValues
        {
            get
            {
                lock (Model.CollectionGate)
                {
                    Refresh();
                    return _values ??= Model.File.Configuration(Xml)?.Values()
                        ?? new(_storedParameters.Where(p => p.Value.Attribute("Value") != null).Select(p => KeyValuePair.Create(p.Key, (string)p.Value.Attribute("Value")!)));
                }
            }
        }
        private DeviceValues? _values;

        /// <summary>Which parameters and group objects the values of the parameters bring up.</summary>
        internal Shown Shown
        {
            get
            {
                var values = StoredValues;
                if (_shown is { } known && _shownBy == Program?.Id && values.IsSame(_shownFor)) return known;
                (_shownFor, _shownBy) = (values, Program?.Id);
                if (Program is { } p) return _shown = p.DynamicPart.Evaluate(values);
                // Without the program there is only what ETS noted when it saved the project.
                var noted = (Read("GroupObjectTree/GroupObjectInstances") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(FullId).ToList();
                return _shown = new Shown(_storedParameters.Keys, noted.Count > 0 ? noted : _storedObjects.Keys);
            }
        }

        internal IEnumerable<ComObjectInstanceRef> Objects(string module = "")
        {
            Refresh();
            var ids = module.Length > 0 ? [] : Program is { } p ? p.ComObjectRefs.List.Select(r => r.Id) : _storedObjects.Keys;
            return ids.Concat(_storedObjects.Keys).Concat(Shown.Objects).Distinct().Where(id => ModuleOf(id) == module).Select(Object).ToList();
        }

        internal IEnumerable<ParameterInstanceRef> AllParameters(string module = "")
        {
            Refresh();
            // An instance also owns the references hidden by the current dynamic choices.
            IEnumerable<string> ids = [];
            if (module.Length == 0 && Program is { } p) ids = p.ParameterRefs.List.Select(r => r.Id);
            else if (module.Length > 0)
            {
                var instance = FullId(module);
                var definition = DynamicPart.Definition(instance);
                if (Model.Find(definition) is ModuleDef m)
                    ids = m.ParameterRefs.List.Where(r => r.Id.StartsWith(definition + "_", StringComparison.Ordinal))
                        .Select(r => instance + r.Id[definition.Length..]);
            }
            return ids.Concat(_storedParameters.Keys.Concat(Shown.Parameters).Where(id => ModuleOf(id) == module)).Distinct().Select(Parameter).ToList();
        }

        /// <summary>MD-1_M-2_MI-1 for a part of an instance of a module, and nothing for others.</summary>
        internal static string ModuleOf(string id) => ModuleName().Match(id) is { Success: true } m ? m.Value : "";
        [GeneratedRegex(@"MD-\d+_M-\d+_MI-\d+(_SM-\d+_M-\d+_MI-\d+)*")] private static partial Regex ModuleName();

        public ComObjectInstanceRefCollection ComObjectInstanceRefs => Make<ComObjectInstanceRefCollection>("All", () => Objects());
        public ParameterInstanceRefCollection ParameterInstanceRefs => Make<ParameterInstanceRefCollection>("All", () => AllParameters());
        public RefComObjectInstanceRefCollection ActiveComObjectInstanceRefs => Make<RefComObjectInstanceRefCollection>("Active", () => Shown.ObjectSet.Select(Object).OrderBy(o => o.Number));
        public RefParameterInstanceRefCollection ActiveParameterInstanceRefs => Make<RefParameterInstanceRefCollection>("Active", () => Shown.Parameters.Concat(Shown.Given).Distinct().Where(id => ModuleOf(id).Length == 0).Select(Parameter));
        public bool HasActiveCommunicationObjects => Shown.Objects.Count > 0;

        // ------------------------------------------------------------ channels and modules

        public ChannelInstanceCollection ChannelInstances => Make<ChannelInstanceCollection>("All", () =>
        {
            var stored = Stored("ChannelInstances/ChannelInstance");
            return stored.Values.Select(e => (DomObject)Model.Wrap<ChannelInstance>(e)).Concat(
                Program is { } p ? XmlNames.Select(p.Xml, "Dynamic//Channel").Where(c => (string?)c.Attribute("Id") is { } id && !stored.ContainsKey(id)).Select(Thought) : []);
        });

        private readonly Dictionary<string, ChannelInstance> _channels = [];

        private ChannelInstance Thought(XElement channel)
        {
            var id = (string)channel.Attribute("Id")!;
            return _channels.TryGetValue(id, out var c) ? c : _channels[id] = Model.Create<ChannelInstance>(new XElement(Model.Ns + "ChannelInstance", new XAttribute("RefId", id)), this);
        }

        public RefChannelInstanceCollection ActiveChannelInstances => Make<RefChannelInstanceCollection>("Active", () => ChannelInstances.List.Where(c => ((ChannelInstance)c).IsActive));
        public RefChannelIndependentComObjectInstanceRefCollection ActiveChannelIndependentComObjectInstances =>
            Make<RefChannelIndependentComObjectInstanceRefCollection>("Active", () => ActiveComObjectInstanceRefs.List.Where(o => o is ComObjectInstanceRef { ChannelId: "" } c && ModuleOf(c.RefId).Length == 0));
        public ModuleInstanceCollection ModuleInstances => Items<ModuleInstanceCollection>("ModuleInstances/ModuleInstance");
        public GroupObjectTree GroupObjectTree => _tree ??= new GroupObjectTree { Of = this };
        private GroupObjectTree? _tree;

        // ------------------------------------------------------------ what it is

        public Product.Product Product => Ref<Product.Product>("ProductRefId");
        public Hardware2Program Hardware2Program => Ref<Hardware2Program>("Hardware2ProgramRefId");
        private Hardware? Hardware => Product?.Parent;
        public CatalogItem CatalogItem => (Product?.Parent?.Parent?.AllCatalogItems ?? []).FirstOrDefault(c => c.Read("ProductRefId") == Read("ProductRefId") && c.Read("Hardware2ProgramRefId") == Read("Hardware2ProgramRefId"))!;
        public bool IsCoupler => Hardware?.IsCoupler == true;
        public bool IsPlRepeater => Hardware?.IsPowerLineRepeater == true;
        public bool IsRfRuntimeUnidirectional => Hardware2Program?.RuntimeUnidirectional == true;
        public bool HasIndividualAddress => Hardware?.HasIndividualAddress ?? true;
        public bool HasEtsLegacyPlugins => Program?.Extension is { } x && (x.Ets3UiPlugin != default || x.Ets3DataPlugin != default || x.Ets3HawkPlugin != default);
        public bool HasParameterDialog => Program is { } p && (p.ParameterRefs.Count > 0 || p.Extension.EtsUiPlugin.Length > 0);
        public bool HasPropertyPages => false;
        public bool HasContextMenuItems => false;
        public bool HasTransferParametersImplementation => false;
        public uint MaxAddresses => Program?.AddressTable.MaxEntries ?? 0;
        public uint MaxAssociations => Program?.AssociationTable.MaxEntries ?? 0;
        public bool IsBrokenForEditing => Program is null;
        public bool IsLockedForEditing { get; set; }
        public bool LockedForEditing => IsLockedForEditing;
        public bool IsSecureEnabled => Program?.IsSecureEnabled == true;
        public RFRxCapabilities? RfRxCapabilities => Hardware2Program?.RfRxCapabilities;
        public RFTxCapabilities? RfTxCapabilities => Hardware2Program?.RfTxCapabilities;
        // A number that stays the same for as long as the device is in the project.
        public Guid PersistedUniqueIdentifier => new(Puid, 0, 0, [.. Model.Project.ProjectGuid.ToByteArray()[..8]]);

        public IPConfig IpConfig
        {
            get
            {
                if (!XmlNames.Select(Xml, "IPConfig").Any()) return IPConfig.None;
                static IPAddress Ip(string? s) => IPAddress.TryParse(s, out var a) ? a : IPAddress.None;
                return new IPConfig(Get<IpConfigAssignments>("IPConfig/Assign"), Ip(Read("IPConfig/IPAddress")), Ip(Read("IPConfig/SubnetMask")), Ip(Read("IPConfig/DefaultGateway")),
                    MacAddress.TryParse(Read("IPConfig/MACAddress") ?? "", out var mac) ? mac : MacAddress.None);
            }
            set => Edit("Device.IpConfig", () =>
            {
                Set("IPConfig/Assign", value.Assign);
                foreach (var (name, ip) in new[] { ("IPAddress", value.IpAddress), ("SubnetMask", value.SubnetMask), ("DefaultGateway", value.DefaultGateway) }) Set("IPConfig/" + name, ip is null || ip.Equals(IPAddress.None) ? null : ip.ToString());
            });
        }

        public bool DeviceSecurityMode
        {
            get => Read("IsSecureMode") is "true" or "1" || Read("Security/ToolKey") is { Length: > 0 };
            set => Set("IsSecureMode", value);
        }
        public bool IsToolKeyLoaded => Read("Security/LoadedToolKey") is { Length: > 0 };
        public ulong? SequenceNumber => Get<ulong?>("Security/SequenceNumber");
    }

    public sealed partial class ComObjectInstanceRef
    {
        private Device Device => Up<Device>();
        internal string RefId => Device.FullId(Read("RefId") ?? "");
        internal override string MadeId => Device.IdOf(RefId);
        internal override DomObject? Defaults => ComObjectRef;
        internal override void Attach()
        {
            if (Xml.Parent != null) return;
            Model.Container(Device.Xml, "ComObjectInstanceRefs").Add(Xml);
            Model.File.Configuration(Device.Xml)?.NoteActive();
        }
        internal override string? Key(string name) => name == "name" ? Name : base.Key(name);
        internal override IEnumerable<string> Dependents(string attribute) => attribute == "Links" ? ["Connectors", "SendingConnector"] : [];
        internal override void Touched(string attribute) => KnxProject.Changed(Device.Xml, attribute is "Text" or "FunctionText" or "Description" or "Context" ? null : "CommunicationPartLoaded");

        private ComObjectRef? _ref;
        public ComObjectRef ComObjectRef => _ref ??= (Model.Find(DynamicPart.Definition(RefId)) as ComObjectRef)!;
        public uint Number
        {
            get
            {
                var o = ComObjectRef?.ComObject;
                if (o == null) return uint.TryParse(Regex.Match(RefId, @"O-(\d+)").Groups[1].Value, out var n) ? n : 0;
                // In a module the numbers are counted from the value of an argument.
                return (uint)(o.Number + (o.Read("BaseNumber") is { } argument ? ParentModuleInstance?.Argument(argument) ?? 0 : 0));
            }
        }
        public string Name => ComObjectRef?.ComObject?.Name ?? "";
        public ModuleInstance ParentModuleInstance => Device.Module(RefId)!;
        public string Text { get => Expand(Read("Text") ?? ComObjectRef?.Text ?? ""); set => Set("Text", value); }
        public string FunctionText { get => Expand(Read("FunctionText") ?? ComObjectRef?.FunctionText ?? ""); set => Set("FunctionText", value); }
        public string Description { get => Read("Description") ?? ""; set => Set("Description", value); }
        public string Context { get => Read("Context") ?? ""; set => Set("Context", value); }
        public ObjectSize ObjectSize => Get<ObjectSize>("ObjectSize");
        public Priority Priority { get => Get<Priority>("Priority"); set => Set("Priority", value); }
        public ComObjectSecurityRequirements ComObjectSecurity => Get<ComObjectSecurityRequirements>("SecurityRequired");
        public bool CommunicationFlag { get => Get("CommunicationFlag", true); set => Set("CommunicationFlag", value); }
        public bool ReadFlag { get => Get<bool>("ReadFlag"); set => Set("ReadFlag", value); }
        public bool WriteFlag { get => Get<bool>("WriteFlag"); set => Set("WriteFlag", value); }
        public bool TransmitFlag { get => Get<bool>("TransmitFlag"); set => Set("TransmitFlag", value); }
        public bool UpdateFlag { get => Get<bool>("UpdateFlag"); set => Set("UpdateFlag", value); }
        public bool ReadOnInitFlag { get => Get<bool>("ReadOnInitFlag"); set => Set("ReadOnInitFlag", value); }
        public RefDatapointTypeCollection DatapointTypes => Make<MasterData.RefComObjectInstanceRefDatapointTypeCollection>("DatapointTypes", () => ComObjectBase.Datapoints(this));
        public bool IsActive => Device.Shown.ObjectSet.Contains(RefId);
        public string ChannelId => Device.Shown.Channels.GetValueOrDefault(RefId) ?? Read("ChannelId") ?? "";

        /// <summary>
        /// Puts the value of a parameter into a text: {{0:Channel A}} has its text for an empty value. In a module
        /// {{Number}} stands for an argument.
        /// </summary>
        private string Expand(string text) => !text.Contains("{{") ? text : Placeholder().Replace(text, m =>
        {
            var by = ComObjectRef?.Read("TextParameterRefId");
            if (m.Groups[1].Value != "0" && ParentModuleInstance?.ArgumentByName(m.Groups[1].Value) is { } argument) return argument;
            if (by == null) return m.Groups[2].Value.Trim();
            var module = Device.ModuleOf(RefId);
            if (module.Length > 0 && by.IndexOf("_MD-", StringComparison.Ordinal) is >= 0 and var at) by = RefId[..(RefId.IndexOf(module, StringComparison.Ordinal) + module.Length)] + by[(by.IndexOf('_', at + 1))..];
            var value = Device.Parameter(by).DisplayText;
            return value.Length > 0 ? value : m.Groups[2].Value.Trim();
        });

        [GeneratedRegex(@"\{\{\s*(\w+)\s*(?::([^}]*))?\}\}")] private static partial Regex Placeholder();

        // ------------------------------------------------------------ links to group addresses

        private readonly Dictionary<string, Connector> _connectors = [];

        /// <summary>The elements that older files have for links: Connectors with Send and Receive.</summary>
        internal IEnumerable<XElement> OldLinks => XmlNames.Select(Xml, "Connectors/Send|Connectors/Receive");

        /// <summary>The group addresses as the element names them: newer files in one attribute, and older ones in elements.</summary>
        internal static IEnumerable<string> LinksOf(XElement e) => (string?)e.Attribute("Links") is { } links ? links.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : XmlNames.Select(e, "Connectors/Send|Connectors/Receive").Select(c => (string?)c.Attribute("GroupAddressRefId")).OfType<string>();

        /// <summary>The identifiers of the group addresses, the sending one first.</summary>
        internal IReadOnlyList<string> Links
        {
            get => LinksOf(Xml).Select(id => Model.FindElement(id)).OfType<XElement>().Select(e => (string)e.Attribute("Id")!).Distinct().ToList();
            private set
            {
                if (Read("Links") == null && (Model.File.SchemaVersion < 20 || OldLinks.Any()))
                {
                    Attach();
                    var c = Model.Container(Xml, "Connectors");
                    var kept = c.Elements().ToDictionary(e => (string?)e.Attribute("GroupAddressRefId") ?? "");
                    c.RemoveNodes();
                    foreach (var (id, i) in value.Select((id, i) => (id, i)))
                        c.Add(new XElement(Model.Ns + (i == 0 ? "Send" : "Receive"), kept.TryGetValue(id, out var old) ? old.Attributes() : new XAttribute("GroupAddressRefId", id)));
                    if (value.Count == 0) c.Remove();
                    Touched("Links");
                }
                else Set("Links", value.Count == 0 ? null : string.Join(' ', value.Select(id => id[(id.IndexOf('_') + 1)..])));
            }
        }

        internal Connector To(string groupAddressId) => _connectors.TryGetValue(groupAddressId, out var c) ? c
            : _connectors[groupAddressId] = Model.Create<Connector>(new XElement(Model.Ns + "Connector", new XAttribute("GroupAddressRefId", groupAddressId)), this);

        internal void SetSending(string id, bool send) => Edit("Connector.Send", () =>
        {
            var rest = Links.Where(l => l != id).ToList();
            if (send) Links = [id, .. rest];
            else if (rest.Count > 0 && Links[0] == id) Links = [rest[0], id, .. rest.Skip(1)];
        });

        public ConnectorCollection Connectors => Make<ConnectorCollection>("All", () => Links.Select(To));
        public Connector SendingConnector => Links is [var first, ..] ? To(first) : null!;

        public Connector Link(GroupAddress groupAddress) => Link([groupAddress]).First();
        public IEnumerable<Connector> Link(IEnumerable<GroupAddress> groupAddresses) => Edit("ComObjectInstanceRef.Link", () =>
        {
            var all = groupAddresses.Select(g => g.Id).ToList();
            Links = [.. Links, .. all.Except(Links)];
            return all.Select(To).ToList();
        });
        public void Unlink(GroupAddress groupAddress) => Unlink([groupAddress]);
        public void Unlink(IEnumerable<GroupAddress> groupAddresses) => Edit("ComObjectInstanceRef.Unlink", () => Links = Links.Except(groupAddresses.Select(g => g.Id)).ToList());
        /// <summary>Puts the links into another order. The first one is the one that the object sends to.</summary>
        internal void Arrange(IReadOnlyList<GroupAddress> order) => Edit("Order of links", () =>
        {
            var now = Links;
            // Somebody else may have linked or unlinked something in the meantime: that stays.
            var wanted = order.Select(g => g.Id).Where(now.Contains).Distinct().ToList();
            wanted.AddRange(now.Except(wanted));
            if (!wanted.SequenceEqual(now)) Links = wanted;
        });

        public IGroupObjectTreeElement ParentTreeElement => Device.GroupObjectTree.ParentOf(this)!;
        public ObservableCollection<IGroupObjectTreeElement> ChildGroupTreeElements { get; } = [];
    }

    public sealed partial class Connector
    {
        private ComObjectInstanceRef Object => (ComObjectInstanceRef)Owner!;
        public GroupAddress GroupAddress => Ref<GroupAddress>("GroupAddressRefId");
        public bool Send { get => Object.Links is [var first, ..] && first == Read("GroupAddressRefId"); set => Object.SetSending(Read("GroupAddressRefId")!, value); }
        private XElement? Old => Object.OldLinks.FirstOrDefault(e => (string?)e.Attribute("GroupAddressRefId") == Read("GroupAddressRefId"));
        public bool Acknowledge { get => (string?)Old?.Attribute("Acknowledge") is "true" or "1"; set => Old?.SetAttributeValue("Acknowledge", value ? "true" : "false"); }
        public override string ToString() => GroupAddress?.AddressString ?? Read("GroupAddressRefId")!;
    }

    public sealed partial class ParameterInstanceRef
    {
        private Device Device => Up<Device>();
        internal string RefId => Device.FullId(Read("RefId") ?? "");
        internal override string MadeId => Device.IdOf(RefId);
        private string? Stored => Device.StoredValues.GetValueOrDefault(RefId);
        internal string RawValue => Stored ?? InstanceDefault;
        // A module can give a parameter another number in each of its instances.
        private string InstanceDefault => ParameterRef?.Parameter?.Read("BaseValue") != null && Device.Program is { } p ? p.DynamicPart.Default(RefId, Device.StoredValues) : ParameterRef?.RawValue ?? "";
        internal override void Attach() { if (Xml.Parent == null) Model.Container(Device.Xml, "ParameterInstanceRefs").Add(Xml); }
        internal override string? Key(string name) => name == "name" ? Name : base.Key(name);
        private ParameterRef? _ref;
        public ParameterRef ParameterRef => _ref ??= (Model.Find(DynamicPart.Definition(RefId)) as ParameterRef)!;
        // In the lists of ETS the name is the text that the user sees.
        public string Name => ParameterRef?.Text ?? "";
        public ModuleInstance ParentModuleInstance => Device.Module(RefId)!;
        public string InternalName => ParameterRef?.Name ?? "";
        public string UniqueId => RefId;
        public bool IsActive => Device.IsInUse(Device.Shown, RefId);
        internal bool IsShown => Device.Shown.ParameterSet.Contains(RefId);
        /// <summary>The value as the user knows it: the text of a choice, a number with its unit.</summary>
        internal string DisplayValue
        {
            get
            {
                var text = DisplayText;
                return (ParameterRef?.Read("SuffixText") ?? ParameterRef?.Parameter?.Read("SuffixText")) is { Length: > 0 } unit && Device.Model.File.Program(Device.Program?.Id)?.Format(RefId).Kind != ValueKind.Choice ? $"{text} {unit}" : text;
            }
        }
        internal string DisplayText => Device.Program is { } p && Model.File.Program(p.Id) is { } part && part.Dynamic.Knows(RefId) ? part.Format(RefId).Show(RawValue) : RawValue;
        public bool IsDefault => Stored is not { } v || v == InstanceDefault;
        public object? Value
        {
            get => global::Knx.Ets.Sdk.Product.Parameter.ParseValue(RawValue, ParameterRef?.Parameter?.ParameterType);
            set
            {
                var text = XmlValue.Format(value is Enum e ? Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture) : value) ?? "";
                if (Device.Program is null) { Set("Value", text); return; }
                try { Device.Configure([new(RefId, text)]); }
                catch (ValueException x) { throw new ArgumentException(x.Message, nameof(value), x); }
            }
        }
    }

    public sealed partial class ParameterInstanceRefCollection
    {
        public ParameterInstanceRef FindByName(string name) => this.Of<ParameterInstanceRef>().FirstOrDefault(p => p.InternalName == name)!;
        public ParameterInstanceRef this[ushort index] => At<ParameterInstanceRef>(index);
    }

    public sealed partial class ChannelInstance
    {
        private Device Device => Up<Device>();
        internal string RefId => Device.FullId(Read("RefId") ?? "");
        private XElement? Channel => Device.Program is { } p ? XmlNames.Select(p.Xml, "Dynamic//Channel").FirstOrDefault(c => (string?)c.Attribute("Id") == RefId) : null;
        internal override void Attach() { if (Xml.Parent == null) Model.Container(Device.Xml, "ChannelInstances").Add(Xml); }
        public string Text => (string?)Channel?.Attribute("Text") ?? "";
        public bool IsActive => Device.Shown.ActiveChannels.Contains(RefId);
        public ObservableCollection<ComObjectInstanceRef> ActiveComObjectInstances => [.. Device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Where(o => o.ChannelId == RefId)];
        public ObservableCollection<IGroupObjectTreeElement> ChildGroupTreeElements => [.. Device.GroupObjectTree.ChildrenOf(this)];
        public IGroupObjectTreeElement ParentTreeElement => Device.GroupObjectTree.ParentOf(this)!;
    }

    public sealed partial class ModuleInstance
    {
        private Device Device => Up<Device>();
        private string Name => Device.ModuleOf(Id.Length > 0 ? Id : Read("RefId") ?? "");
        public ModuleDef ModuleDef => (Model.Find(Device.FullId(Regex.Replace(Name, @"_M-\d+_MI-\d+", ""))) as ModuleDef)!;
        public string ModuleDefId => ModuleDef?.Id ?? "";
        public string ModuleId => Read("RefId") ?? "";
        public string SubModuleDefId => "";
        public string SubModuleId => "";
        public ModuleArgumentCollection ModuleArguments => Items<ModuleArgumentCollection>("Arguments/Argument");
        internal string? ArgumentByName(string name) =>
            (string?)XmlNames.Select(Xml, "Arguments/Argument").FirstOrDefault(a => (string?)Model.FindElement(Device.FullId((string?)a.Attribute("RefId") ?? ""))?.Attribute("Name") == name)?.Attribute("Value");
        internal long Argument(string refId) => XmlNames.Select(Xml, "Arguments/Argument").Where(a => Device.FullId((string?)a.Attribute("RefId") ?? "") == refId).Select(a => (long?)a.Attribute("Value")).FirstOrDefault() ?? 0;
        public ComObjectInstanceRefCollection ComObjectInstanceRefs => Make<ComObjectInstanceRefCollection>("All", () => Device.Objects(Name));
        public ParameterInstanceRefCollection ParameterInstanceRefs => Make<ParameterInstanceRefCollection>("All", () => Device.AllParameters(Name));
        public RefComObjectInstanceRefCollection ActiveComObjectInstanceRefs => Make<RefComObjectInstanceRefCollection>("Active", () => ComObjectInstanceRefs.List.Where(o => ((ComObjectInstanceRef)o).IsActive));
        public RefParameterInstanceRefCollection ActiveParameterInstanceRefs => Make<RefParameterInstanceRefCollection>("Active", () => ParameterInstanceRefs.List.Where(o => ((ParameterInstanceRef)o).IsActive));
        public RefChannelIndependentComObjectInstanceRefCollection ActiveChannelIndependentComObjectInstances =>
            Make<RefChannelIndependentComObjectInstanceRefCollection>("Active", () => ActiveComObjectInstanceRefs.List.Where(o => ((ComObjectInstanceRef)o).ChannelId.Length == 0));
        public ChannelInstanceCollection ChannelInstances => Items<ChannelInstanceCollection>("ChannelInstances/ChannelInstance");
        public RefChannelInstanceCollection ActiveChannelInstances => Make<RefChannelInstanceCollection>("Active", () => ChannelInstances.List.Where(c => ((ChannelInstance)c).IsActive));
    }
}

namespace Knx.Ets.Sdk.MasterData
{
    public abstract partial class RefDatapointTypeCollection
    {
        private void Change(Func<List<string>, IEnumerable<string>> change) => Owner!.Set("DatapointType", string.Join(' ', change([.. List.Select(d => d.Id)]).Distinct()));
        public void AddDatapointType(DatapointType datapointType) => AddDatapointTypes([datapointType]);
        public void AddDatapointTypes(IEnumerable<DatapointType> datapointTypes) => Change(l => l.Concat(datapointTypes.Select(d => d.Id)));
        public void AddDatapointSubType(DatapointSubtype datapointSubType) => AddDatapointSubTypes([datapointSubType]);
        public void AddDatapointSubTypes(IEnumerable<DatapointSubtype> datapointSubTypes) => Change(l => l.Concat(datapointSubTypes.Select(d => d.Id)));
        public void RemoveDatapointTypes(IEnumerable<DatapointType> datapointTypes) => Change(l => l.Except(datapointTypes.Select(d => d.Id)));
        public void RemoveDatapointSubtypes(IEnumerable<DatapointSubtype> datapointSubtypes) => Change(l => l.Except(datapointSubtypes.Select(d => d.Id)));
        public void Clear() => Change(_ => []);
    }
}
