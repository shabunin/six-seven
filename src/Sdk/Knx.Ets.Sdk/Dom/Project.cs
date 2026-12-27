// The project itself, its installations, buildings and trades, and the roll of changes.

using System.Collections;
using System.Globalization;
using System.Net;
using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Common.Types.Interfaces;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.UndoRedo;
using SixSeven.Core;

namespace Knx.Ets.Sdk.Project
{
    public sealed partial class Project
    {
        private XElement Info => Model.File.Information;
        private T Of<T>(string attribute, T absent = default!) => (string?)Info.Attribute(attribute) is { } s ? XmlValue.Parse(s, absent) : absent is null && typeof(T) == typeof(string) ? (T)(object)"" : absent;
        private void SetInfo(string attribute, object? value) => Edit("Project." + attribute, () => Info.SetAttributeValue(attribute, XmlValue.Format(value)));
        private T InfoItems<T>(string path) where T : DomCollectionBase
        {
            var c = Make<T>(path, () => XmlNames.Select(Info, path).Select(e => Model.Wrap(e)!));
            (c.Xml, c.Path) = (Info, path);
            return c;
        }
        public override string ToString() => Name;

        public string Name { get => Of<string>("Name"); set => SetInfo("Name", value); }
        public string Comment { get => Of<string>("Comment"); set => SetInfo("Comment", value); }
        public string ProjectNumber { get => Of<string>("ProjectNumber"); set => SetInfo("ProjectNumber", value); }
        public string ContractNumber { get => Of<string>("ContractNumber"); set => SetInfo("ContractNumber", value); }
        public CompletionStatus CompletionStatus { get => Of<CompletionStatus>("CompletionStatus"); set => SetInfo("CompletionStatus", value); }
        public ProjectType ProjectType { get => Of<ProjectType>("ProjectType"); set => SetInfo("ProjectType", value); }
        public DateTime ProjectStart { get => Of<DateTime>("ProjectStart"); set => SetInfo("ProjectStart", value); }
        public DateTime ProjectEnd { get => Of<DateTime>("ProjectEnd"); set => SetInfo("ProjectEnd", value); }
        public DateTime LastModified => Of<DateTime>("LastModified");
        public DateTime ImportDate => Of<DateTime>("ImportDate");
        public Guid ProjectGuid => Of<Guid>("Guid");
        public GroupAddressStyle GroupAddressStyle => Of("GroupAddressStyle", GroupAddressStyle.ThreeLevel);
        public ProjectTracingLevels ProjectTracingLevel => Of<ProjectTracingLevels>("ProjectTracingLevel");
        public ProjectEncoding CodePage => Enum.TryParse<ProjectEncoding>(Of<string>("CodePage").Replace('-', '_'), true, out var e) ? e : ProjectEncoding.Iso_8859_1;
        public bool Hide16BitGroupsFromLegacyPlugins { get => Of<bool>("Hide16BitGroupsFromLegacyPlugins"); set => SetInfo("Hide16BitGroupsFromLegacyPlugins", value); }
        public bool IsPasswordProtected => ProjectPassword != null;
        public string? ProjectPassword => Model.File.Password;
        /// <summary>The number in P-04B9, unless another one was given.</summary>
        public ushort ProjectId
        {
            get => Of("ProjectId", ushort.TryParse(Id.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n) ? n : (ushort)0);
            set => SetInfo("ProjectId", value);
        }

        public InstallationCollection Installations => Items<InstallationCollection>("Installations/Installation");
        public Installation DefaultInstallation => Installations.At<Installation>(0);
        public ProjectHistoryCollection ProjectHistories => InfoItems<ProjectHistoryCollection>("HistoryEntries/HistoryEntry");
        public ProjectTraceCollection ProjectTraces => InfoItems<ProjectTraceCollection>("ProjectTraces/ProjectTrace");
        public ToDoItemCollection ToDoItems => InfoItems<ToDoItemCollection>("ToDoItems/ToDoItem");
        public UserFileCollection UserFiles => InfoItems<UserFileCollection>("UserFiles/UserFile");
        public AddinDataCollection AddinData => InfoItems<AddinDataCollection>("AddinData/AddinData");
        public CertificateCollection DeviceCertifcates => InfoItems<CertificateCollection>("DeviceCertificates/DeviceCertificate");
        public TagCollection Tags => InfoItems<TagCollection>("Tags/Tag");
        public UndoManager UndoManager => _undo ??= new UndoManager { History = Model.File.History };
        private UndoManager? _undo;
    }

    public sealed partial class Installation
    {
        public override string ToString() => Name.Length > 0 ? Name : Model.Project.Name;
        internal override string? Key(string name) => name == "installationId" ? XmlValue.Format(InstallationId) : base.Key(name);

        public DeviceCollection AllDevices => Make<DeviceCollection>("All", () => XmlNames.Select(Xml, "Topology//DeviceInstance").Select(Model.Wrap<Device>));
        public ReadOnlyGroupAddressCollection AllGroupAddresses => Make<ReadOnlyGroupAddressCollection>("All", () => XmlNames.Select(Xml, "GroupAddresses//GroupAddress").Select(Model.Wrap<GroupAddress>));
        public ReadOnlyGroupRangeCollection AllGroupRanges => Make<ReadOnlyGroupRangeCollection>("All", () => XmlNames.Select(Xml, "GroupAddresses//GroupRange").Select(Model.Wrap<GroupRange>));
        public RefUnassignedDeviceCollection UnassignedDevices => Make<RefUnassignedDeviceCollection>("All", () => XmlNames.Select(Xml, "Topology/UnassignedDevices/DeviceInstance").Select(Model.Wrap<Device>));
        public Line CurrentLine { get => AllLines.FirstOrDefault()!; set => throw SdkGap.Missing("Installation.CurrentLine = "); }
        private IEnumerable<Line> AllLines => XmlNames.Select(Xml, "Topology/Area/Line").Select(Model.Wrap<Line>);

        private Dictionary<ushort, GroupAddress> _byAddress = [];
        private int _version = -1;
        internal Dictionary<ushort, GroupAddress> ByAddress
        {
            get
            {
                if (_version == Model.Version) return _byAddress;
                var all = new Dictionary<ushort, GroupAddress>();
                foreach (var g in AllGroupAddresses.Of<GroupAddress>()) all.TryAdd(g.Address, g);
                _version = Model.Version;
                return _byAddress = all;
            }
        }
        /// <summary>The group addresses in use.</summary>
        internal ICollection<int> Addresses => [.. ByAddress.Keys.Select(a => (int)a)];

        public IPAddress RoutingMulticastAddress
        {
            get => IPAddress.TryParse(Read("IPRoutingMulticastAddress"), out var a) ? a : KnxMulticastAddress.DefaultMulticastAddress;
            set => Set("IPRoutingMulticastAddress", value?.ToString());
        }

        public void Move(GroupRange sourceGroupRange, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Move([sourceGroupRange], addressAllocations, startAddressOrOffset);
        public void Move(IEnumerable<GroupRange> sourceGroupRanges, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => GroupRanges.Take(sourceGroupRanges, addressAllocations, startAddressOrOffset);
    }

    public sealed partial class SplitInfo
    {
        public ProjectRelatedObject SplitRootObject => (Model.Find(Read("ObjectPath")) as ProjectRelatedObject)!;
    }

    // ---------------------------------------------------------------- buildings and trades

    public sealed partial class BuildingPart
    {
        public BuildingPartType Type => Get<BuildingPartType>("Type");
        public RefDeviceCollection Devices => Make<RefDeviceCollection>("All", () => Holder.Devices(this));
        public void Link(Device device) => Link([device]);
        public void Link(IEnumerable<Device> devices) => Holder.Link(this, devices);
        public void Unlink(Device device) => Unlink([device]);
        public void Unlink(IEnumerable<Device> devices) => Holder.Unlink(this, devices);
        public void Move(BuildingPart sourceBuildingPart) => Move([sourceBuildingPart]);
        public void Move(IEnumerable<BuildingPart> sourceBuildingParts) => Holder.Move(this, sourceBuildingParts);
        public void Move(IEnumerable<BuildingFunction> sourceBuildingFunctions) => Holder.Move(this, sourceBuildingFunctions);
    }

    /// <summary>What buildings and trades have in common: they name devices that are elsewhere.</summary>
    internal static class Holder
    {
        public static IEnumerable<Device> Devices(DomObject of) => XmlNames.Select(of.Xml, "DeviceInstanceRef").Select(r => of.Model.Find((string?)r.Attribute("RefId"))).OfType<Device>();

        /// <summary>A device is in one building only, and in one trade.</summary>
        public static void Link(DomObject to, IEnumerable<Device> devices) => to.Edit(to.GetType().Name + ".Link", () =>
        {
            foreach (var d in devices.ToList())
            {
                foreach (var other in to.Model.HolderOf(d.Id).Where(h => h.GetType() == to.GetType()).ToList()) Unlink(other, [d]);
                to.Xml.Add(new XElement(to.Model.Ns + "DeviceInstanceRef", new XAttribute("RefId", d.Id)));
            }
        });

        public static void Unlink(DomObject from, IEnumerable<Device> devices) => from.Edit(from.GetType().Name + ".Unlink", () =>
        {
            var ids = devices.Select(d => d.Id).ToHashSet();
            XmlNames.Select(from.Xml, "DeviceInstanceRef").Where(r => ids.Contains((string?)r.Attribute("RefId") ?? "")).ToList().ForEach(r => r.Remove());
        });

        public static void Move(DomObject to, IEnumerable<DomObject> parts) => to.Edit(to.GetType().Name + ".Move", () =>
        {
            foreach (var p in parts.ToList())
            {
                if (to.Xml.AncestorsAndSelf().Contains(p.Xml)) throw new InvalidOperationException($"{p} cannot be moved into itself.");
                p.Xml.Remove();
                to.Xml.Add(p.Xml);
            }
        });

        public static List<T> Copy<T>(DomCollectionBase to, IEnumerable<T> sources, int count, GroupAddressStrategy? strategy) where T : DomObject => to.Edit(typeof(T).Name + ".Copy", () =>
        {
            var all = sources.ToList();
            return Enumerable.Range(0, count).SelectMany(_ => all.Select(s =>
            {
                var e = to.Model.Copy(s.Xml, to.InstallationXml);
                e.SetAttributeValue("Name", to.UniqueCopy(s.Read("Name") ?? ""));
                // A device is in one place only, so the copy gets copies of the devices.
                var refs = e.Descendants().Where(r => r.Name.LocalName == "DeviceInstanceRef").ToList();
                var devices = refs.Select(r => (Place: r.Parent!, Device: to.Model.Find((string?)r.Attribute("RefId")) as Device)).ToList();
                refs.ForEach(r => r.Remove());
                var copy = to.Append<T>(e);
                foreach (var (place, d) in devices)
                    if (d != null && to.Model.Wrap(place) is { } h) d.Installation.AllDevices.CopyInto(d, h, strategy ?? GroupAddressStrategy.DontCopy());
                return copy;
            }).ToList()).ToList();
        });
    }

    public sealed partial class DeviceCollection
    {
        internal void CopyInto(Device d, DomObject holder, GroupAddressStrategy strategy) => Copies([d], s => s.Segment, holder, 1, strategy, AddressAllocations.FirstFree, 0);
    }

    public sealed partial class BuildingPartCollection
    {
        public IEnumerable<BuildingPart> Add(BuildingPartType buildingPartType) => Add("", buildingPartType);
        public IEnumerable<BuildingPart> Add(string name, BuildingPartType buildingPartType) => Add(name, 1, buildingPartType);
        public IEnumerable<BuildingPart> Add(string name, ushort count, BuildingPartType buildingPartType) => Add(name, count, null, buildingPartType);
        public IEnumerable<BuildingPart> Add(string name, ushort count, SpaceUsage? spaceUsage, BuildingPartType buildingPartType = BuildingPartType.Room) => Edit("BuildingPartCollection.Add", () =>
            Enumerable.Range(0, count).Select(_ => Append<BuildingPart>(Model.New(Model.File.SchemaVersion >= 20 || InstallationXml.Elements().Any(e => e.Name.LocalName == "Locations") ? "Space" : "BuildingPart", "BP", InstallationXml,
                new XAttribute("Type", buildingPartType), spaceUsage is null ? null : new XAttribute("Usage", spaceUsage.Id), new XAttribute("Name", Unique(string.IsNullOrEmpty(name) ? "New " + buildingPartType switch
                {
                    BuildingPartType.BuildingPart => "building part",
                    BuildingPartType.DistributionBoard => "cabinet",
                    var t => t.ToString().ToLowerInvariant(),
                } : name, count > 1))))).ToList());
        public IEnumerable<BuildingPart> Copy(IEnumerable<BuildingPart> sourceBuildingParts, ushort copyCount) => Copy(sourceBuildingParts, copyCount, GroupAddressStrategy.DontCopy());
        public IEnumerable<BuildingPart> Copy(IEnumerable<BuildingPart> sourceBuildingParts, ushort copyCount, GroupAddressStrategy groupAddressStrategy) => Holder.Copy(this, sourceBuildingParts, copyCount, groupAddressStrategy);
    }

    public sealed partial class BuildingFunction
    {
        public FunctionTypes? Type => Enum.TryParse<FunctionTypes>(Read("Type"), out var t) ? t : null;
        public IEnumerable<GroupAddressRef> Link(IEnumerable<GroupAddress> groupAddresses) => Edit("BuildingFunction.Link", () => groupAddresses.ToList().Select(g =>
            GroupAddressRefs.Append<GroupAddressRef>(Model.New("GroupAddressRef", "GF", InstallationXml, new XAttribute("RefId", g.Id), new XAttribute("Name", "")))).ToList());
        public void Unlink(IEnumerable<GroupAddressRef> groupAddressRefs) => Edit("BuildingFunction.Unlink", () => Model.Remove(groupAddressRefs.Select(r => r.Xml).ToList()));
    }

    public sealed partial class GroupAddressRef
    {
        public int MaxNameLength => 255;
        public int MaxRoleLength => 255;
    }

    public sealed partial class BuildingFunctionCollection
    {
        public IEnumerable<BuildingFunction> Add(IEnumerable<string> names, ushort count = 1) => Edit("BuildingFunctionCollection.Add", () =>
            Enumerable.Range(0, count).SelectMany(_ => names.Select(n => Append<BuildingFunction>(Model.New("Function", "F", InstallationXml, new XAttribute("Type", "FT-0"), new XAttribute("Name", n))))).ToList());
        public IEnumerable<BuildingFunction> Copy(IEnumerable<BuildingFunction> sourceBuildingFunction, ushort copyCount, GroupAddressStrategy? strategy = null) => Holder.Copy(this, sourceBuildingFunction, copyCount, strategy);
    }

    public sealed partial class Trade
    {
        public Installation Installation => ParentInstallation;
        public RefDeviceCollection Devices => Make<RefDeviceCollection>("All", () => Holder.Devices(this));
        public void Link(Device device) => Link([device]);
        public void Link(IEnumerable<Device> devices) => Holder.Link(this, devices);
        public void Unlink(Device device) => Unlink([device]);
        public void Unlink(IEnumerable<Device> devices) => Holder.Unlink(this, devices);
        public void Move(Trade sourceTrade) => Move([sourceTrade]);
        public void Move(IEnumerable<Trade> sourceTrades) => Holder.Move(this, sourceTrades);
    }

    public sealed partial class TradeCollection
    {
        public IEnumerable<Trade> Add() => Add("");
        public IEnumerable<Trade> Add(string name) => Add(name, 1);
        public IEnumerable<Trade> Add(string name, ushort count) => Edit("TradeCollection.Add", () =>
            Enumerable.Range(0, count).Select(_ => Append<Trade>(Model.New("Trade", "T", InstallationXml, new XAttribute("Name", Unique(string.IsNullOrEmpty(name) ? "New trade" : name, count > 1))))).ToList());
        public IEnumerable<Trade> Copy(IEnumerable<Trade> sourceTrades, ushort copyCount) => Copy(sourceTrades, copyCount, GroupAddressStrategy.DontCopy());
        public IEnumerable<Trade> Copy(IEnumerable<Trade> sourceTrades, ushort copyCount, GroupAddressStrategy groupAddressStrategy) => Holder.Copy(this, sourceTrades, copyCount, groupAddressStrategy);
    }

    // ---------------------------------------------------------------- what is kept along with the project

    public sealed partial class ProjectHistoryCollection
    {
        public ProjectHistory Add(string text) => Edit("ProjectHistoryCollection.Add", () => Append<ProjectHistory>(new XElement(Model.Ns + "HistoryEntry",
            new XAttribute("Date", XmlValue.Format(DateTime.UtcNow)!), new XAttribute("User", Environment.UserName), new XAttribute("Text", text))));
    }

    public sealed partial class ProjectTrace
    {
        public string Detail => Xml.Value;
    }

    public sealed partial class ProjectTraceCollection
    {
        public ProjectTrace Add(string description, string details) => Edit("ProjectTraceCollection.Add", () => Append<ProjectTrace>(new XElement(Model.Ns + "ProjectTrace",
            new XAttribute("Date", XmlValue.Format(DateTime.UtcNow)!), new XAttribute("UserName", Environment.UserName), new XAttribute("Comment", description), details)));
    }

    public sealed partial class ToDoItemCollection
    {
        public ToDoItem Add(string description, string objectPath, ToDoItemStatus status) => Edit("ToDoItemCollection.Add", () => Append<ToDoItem>(new XElement(Model.Ns + "ToDoItem",
            new XAttribute("Description", description), new XAttribute("ObjectPath", objectPath ?? ""), new XAttribute("Status", status))));
    }

    public sealed partial class AddinData
    {
        public byte[] Data
        {
            get => Convert.FromBase64String(Xml.Value);
            // Meant so by the SDK: undoing does not bring back older data of an app.
            set => Model.File.History.Quietly(() => Xml.Value = Convert.ToBase64String(value));
        }
    }

    public sealed partial class AddinDataCollection
    {
        public AddinData Add(string name, byte[] data) => string.IsNullOrEmpty(name) ? throw new MissingRequiredValueException { Text = "A name is required." }
            : name.Length > 50 ? throw new ValueOutOfRangeException { Text = "The name must not exceed 50 characters." }
            : !name.All(c => char.IsAsciiLetterOrDigit(c) || "-_.".Contains(c)) ? throw new ArgumentException("The name may only contain the letters A to Z, digits and - _ .", nameof(name))
            : Edit("AddinDataCollection.Add", () => Append<AddinData>(new XElement(Model.Ns + "AddinData", new XAttribute("AddinId", Model.CurrentApp), new XAttribute("Name", name), Convert.ToBase64String(data))));
    }

    public sealed partial class UserFile
    {
        internal override string? Key(string name) => name == "name" ? Filename : base.Key(name);
        private string Path => $"{Model.File.Id}/UserFiles/{Filename}";
        public ulong DataLength => (ulong)(Model.File.Archive.Read(Path)?.LongLength ?? 0);
    }

    public sealed partial class UserFileCollection
    {
        public UserFile Add(string filename) => Add(filename, "");
        public UserFile Add(string filename, string comment) => Edit("UserFileCollection.Add", () =>
        {
            var name = System.IO.Path.GetFileName(filename);
            Model.File.Archive.Write($"{Model.File.Id}/UserFiles/{name}", File.ReadAllBytes(filename));
            return Append<UserFile>(new XElement(Model.Ns + "UserFile", new XAttribute("Filename", name), new XAttribute("Comment", comment ?? "")));
        });
    }

    public sealed partial class Tag
    {
        public bool Equals(IProjectTag? other) => other != null && other.Label == Label && other.Color == Color;
        public override bool Equals(object? obj) => obj is IProjectTag t && Equals(t);
        public override int GetHashCode() => HashCode.Combine(Label, Color);
    }

    public sealed partial class TagCollection
    {
        public Tag Add(string label, System.Drawing.Color color) => Edit("TagCollection.Add", () => Append<Tag>(new XElement(Model.Ns + "Tag", new XAttribute("Text", label), new XAttribute("Color", $"#{color.R:X2}{color.G:X2}{color.B:X2}"))));
    }
}

namespace Knx.Ets.Sdk.UndoRedo
{
    public sealed partial class UndoManager
    {
        internal History History { get; init; } = null!;
        private Marker Wrap(HistoryStep s) => new() { History = History, Step = s };

        // The newest one is the first.
        public IEnumerable<IUndoMarker> UndoMarkers => History.Undoable.Reverse().Select(Wrap).ToList();
        public IEnumerable<IRedoMarker> RedoMarkers => History.Redoable.Reverse().Select(Wrap).ToList();
        public Marker OpenMarker(string description) => Wrap(History.Begin(description));
        /// <summary>For a script, which need not change anything. Where nothing may be changed its first change is refused.</summary>
        internal Marker OpenScript(string description) => Wrap(History.Begin(description, asksLater: true));
        /// <summary>For what is taken back at its end in any case.</summary>
        internal Marker OpenTrial(string description) => Wrap(History.Begin(description, true));
        public void Undo() { Marker.NothingOpen(History.Current, null); History.Undo(); }
        public void Redo() { Marker.NothingOpen(History.Current, null); History.Redo(); }
        public void UndoTo(IUndoMarker marker) { Marker.NothingOpen(History.Current, null); History.UndoTo(Marker.Known(marker, History.Undoable)); }
        public void RedoTo(IRedoMarker marker) { Marker.NothingOpen(History.Current, null); History.RedoTo(Marker.Known(marker, History.Redoable)); }
        /// <summary>An operation of the app, done already, that goes back and forth with the changes of the project.</summary>
        public void Add(UndoableOperation operation) => History.Add(operation.Description, operation.Undo, operation.Redo);
        public void Dispose() { }
    }

    public sealed partial class Marker
    {
        internal History History { get; init; } = null!;
        internal HistoryStep Step { get; init; } = null!;

        private static UndoRedoMarkerException Error(UndoRedoMarkerException.Reason reason, string text) => new() { Text = text, ErrorReason = reason };
        internal static void NothingOpen(HistoryStep? current, HistoryStep? own)
        {
            if (current != own) throw Error(UndoRedoMarkerException.Reason.DescendantMarkerPending, "A marker is still open.");
        }
        internal static HistoryStep Known(object marker, IReadOnlyList<HistoryStep> steps) => marker is Marker m && steps.Contains(m.Step) ? m.Step : throw Error(UndoRedoMarkerException.Reason.UnknownMarker, "The marker is not in the list.");
        private void Check()
        {
            if (!History.IsOpen(Step)) throw Error(UndoRedoMarkerException.Reason.MarkerClosed, "The marker is already committed or discarded.");
            NothingOpen(History.Current, Step);
        }

        public string Description => Step.Description;
        public DateTime Timestamp => Step.Time;
        public Marker Open(string description) { Check(); return new() { History = History, Step = History.Begin(description) }; }
        public void Commit() { Check(); History.Commit(Step); }
        public void Discard() { Check(); History.Discard(Step); }
        /// <summary>What was not committed is taken back.</summary>
        public void Dispose() { if (History.IsOpen(Step)) History.Discard(Step); }

        // Inside of an open marker there is nothing to go back to yet: its steps are parts of it.
        public void Undo() => Check();
        public void Redo() => Check();
        public void UndoTo(IUndoMarker marker) { Check(); Known(marker, []); }
        public void RedoTo(IRedoMarker marker) { Check(); Known(marker, []); }
        public override bool Equals(object? obj) => obj is Marker m && m.Step == Step;
        public override int GetHashCode() => Step.GetHashCode();
    }
}
