using System.Globalization;
using System.Net;
using System.Xml;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Sdk.UnifiedCatalog;

namespace Knx.Ets.Sdk
{
    public sealed partial class Root
    {
        /// <summary>What the program around the project does when an app asks it to; nothing where it can not.</summary>
        internal IHost? Host { get; set; }

        public KnxMasterData KnxMasterData => Model.Wrap<KnxMasterData>(Model.File.Master);
        public ProjectCollection Projects => Make<ProjectCollection>("All", () => [Model.Project]);
        public ManufacturerCollection Manufacturers => Make<ManufacturerCollection>("All", () => Model.File.ManufacturerIds.Select(Model.Find).OfType<Manufacturer>().OrderBy(m => m.KnxManufacturerId));
        public CultureInfo PresentationLanguage => Model.Language;
        public CultureInfo ProductLanguage => Model.Language;
        public uint LicenseDeviceLimit => uint.MaxValue;
        public IXmlNamespaceResolver NamespaceResolver
        {
            get
            {
                var m = new XmlNamespaceManager(new NameTable());
                m.AddNamespace("knx", Model.Ns.NamespaceName);
                return m;
            }
        }

        public bool ExportProject(FileInfo file, bool includeCatalog = true) => ExportProject(file.FullName, includeCatalog);
        public bool ExportProject(string filename, bool includeCatalog = true)
        {
            Model.File.Archive.Save(filename, false);
            return true;
        }

        /// <summary>That is for devices of KNX IoT, which are not loaded here yet.</summary>
        public bool StartFirmwareUpdate(Device device, string updatePackage) => false;

        public bool NavigateToArea(Area area) => Navigate(area);
        public bool NavigateToLine(Line line) => Navigate(line);
        public bool NavigateToSegment(Segment segment) => Navigate(segment);
        public bool NavigateToDevice(Device device) => Navigate(device);
        public bool NavigateToParameterDialog(Device device) => Navigate(device);
        public bool NavigateToAdditionalAddress(AdditionalDeviceAddressInfo additionalAddress) => Navigate(additionalAddress);
        public bool NavigateToComObjectInstanceRef(ComObjectInstanceRef comObjectInstanceRef) => Navigate(comObjectInstanceRef);
        public bool NavigateToGroupAddress(GroupAddress groupAddress) => Navigate(groupAddress);
        public bool NavigateToGroupRange(GroupRange groupRange) => Navigate(groupRange);
        public bool NavigateToBuildingPart(BuildingPart buildingPart) => Navigate(buildingPart);
        public bool NavigateToBuildingFunction(BuildingFunction buildingFunction) => Navigate(buildingFunction);
        public bool NavigateToTrade(Trade trade) => Navigate(trade);
        private bool Navigate(DomObject to) => Host?.Navigate(to ?? throw new ArgumentNullException(nameof(to))) == true;
    }

    /// <summary>The program that shows the project.</summary>
    internal partial interface IHost
    {
        bool Navigate(DomObject to);
    }

    public partial class KnxMulticastAddress
    {
        public static IPAddress DefaultMulticastAddress { get; } = IPAddress.Parse("224.0.23.12");
        public static IPAddress MinValue => DefaultMulticastAddress;
        public static IPAddress MaxValue { get; } = IPAddress.Parse("239.255.255.255");
        public IPAddress MulticastAddress { get; } = DefaultMulticastAddress;
        public KnxMulticastAddress() { }
        public KnxMulticastAddress(string multicastAddressString) : this(IPAddress.Parse(multicastAddressString)) { }
        public KnxMulticastAddress(IPAddress multicastAddress)
        {
            static uint Number(IPAddress a) => BitConverter.ToUInt32([.. a.GetAddressBytes().Reverse()]);
            if (multicastAddress.GetAddressBytes().Length != 4 || Number(multicastAddress) < Number(MinValue) || Number(multicastAddress) > Number(MaxValue))
                throw new ArgumentOutOfRangeException(nameof(multicastAddress), $"The address has to be between {MinValue} and {MaxValue}.");
            MulticastAddress = multicastAddress;
        }
        public override string ToString() => MulticastAddress.ToString();
        public override bool Equals(object? obj) => obj is KnxMulticastAddress a && a.MulticastAddress.Equals(MulticastAddress);
        public override int GetHashCode() => MulticastAddress.GetHashCode();
    }

    /// <summary>Writes into the log of the program; nothing is kept unless somebody listens.</summary>
    public partial class Logger
    {
        internal static event Action<string, string, string, Exception?>? Written;
        private readonly string _name;
        public Logger(string name) => _name = name;
        public Logger(Type type) : this(type.FullName ?? type.Name) { }

        private void Write(string level, object? message, Exception? e = null) => Written?.Invoke(_name, level, message?.ToString() ?? "", e);
        private void Write(string level, IFormatProvider? provider, string format, object?[]? args)
        {
            if (Written == null) return;
            string text;
            // A mistake in the text of a message is no reason to stop an app.
            try { text = args is { Length: > 0 } ? string.Format(provider, format, args) : format; } catch (FormatException) { text = format; }
            Write(level, text);
        }

        public bool IsDebugEnabled => Written != null;
        public bool IsInfoEnabled => Written != null;
        public bool IsWarnEnabled => Written != null;
        public bool IsErrorEnabled => Written != null;
        public bool IsFatalEnabled => Written != null;
        public void Debug(object message) => Write("DEBUG", message);
        public void Debug(object message, Exception exception) => Write("DEBUG", message, exception);
        public void DebugFormat(string format, params object[] args) => Write("DEBUG", CultureInfo.CurrentCulture, format, args);
        public void DebugFormat(IFormatProvider provider, string format, params object[] args) => Write("DEBUG", provider, format, args);
        public void Info(object message) => Write("INFO", message);
        public void Info(object message, Exception exception) => Write("INFO", message, exception);
        public void InfoFormat(string format, params object[] args) => Write("INFO", CultureInfo.CurrentCulture, format, args);
        public void InfoFormat(IFormatProvider provider, string format, params object[] args) => Write("INFO", provider, format, args);
        public void Warn(object message) => Write("WARN", message);
        public void Warn(object message, Exception exception) => Write("WARN", message, exception);
        public void WarnFormat(string format, params object[] args) => Write("WARN", CultureInfo.CurrentCulture, format, args);
        public void WarnFormat(IFormatProvider provider, string format, params object[] args) => Write("WARN", provider, format, args);
        public void Error(object message) => Write("ERROR", message);
        public void Error(object message, Exception exception) => Write("ERROR", message, exception);
        public void ErrorFormat(string format, params object[] args) => Write("ERROR", CultureInfo.CurrentCulture, format, args);
        public void ErrorFormat(IFormatProvider provider, string format, params object[] args) => Write("ERROR", provider, format, args);
        public void Fatal(object message) => Write("FATAL", message);
        public void Fatal(object message, Exception exception) => Write("FATAL", message, exception);
        public void FatalFormat(string format, params object[] args) => Write("FATAL", CultureInfo.CurrentCulture, format, args);
        public void FatalFormat(IFormatProvider provider, string format, params object[] args) => Write("FATAL", provider, format, args);
    }
}

namespace Knx.Ets.Sdk.UnifiedCatalog
{
    public partial class UnifiedManufacturer
    {
        internal Manufacturer Of { get; init; } = null!;
        public string Name => Of.Name;
        public ushort KnxManufacturerId => (ushort)Of.KnxManufacturerId;
        public ushort? CompatibilityGroup => Of.Get<ushort?>("CompatibilityGroup");
        public Root Root => Of.Root;
        public IEnumerable<UnifiedCatalogItem> AllCatalogItems
        {
            get
            {
                var all = Of.AllCatalogItems.Select(c => new UnifiedCatalogItem { Own = c, ParentManufacturer = this }).ToList();
                var known = all.Select(i => i.Id).ToHashSet();
                all.AddRange((Root.Host?.Library ?? []).Where(e => e.ManufacturerId == Of.Id && !known.Contains(e.Id)).Select(e => new UnifiedCatalogItem { Entry = e, ParentManufacturer = this }));
                return all;
            }
        }
        public override bool Equals(object? obj) => obj is UnifiedManufacturer m && m.Of == Of;
        public override int GetHashCode() => Of.GetHashCode();
    }

    public partial class UnifiedCatalogItem
    {
        /// <summary>The item in the project, or else what is known of it in a product database.</summary>
        internal CatalogItem? Own { get; init; }
        internal SixSeven.Core.CatalogEntry? Entry { get; init; }
        // To open a product database takes a moment, and most want no more than what the entry has.
        private CatalogItem Of => Own ?? (field ??= ParentManufacturer.Root.Host!.Products(Entry!.File).Find(Entry.Id) as CatalogItem ?? throw new InvalidOperationException($"{Entry.File} does not have {Entry.Id} any more."));
        public UnifiedManufacturer ParentManufacturer { get; internal init; } = null!;
        private Product.Product? Product => Of.Product;
        private Hardware? Hardware => Product?.Parent;
        private ApplicationProgram? Program => Of.Hardware2Program?.ApplicationProgram;
        public string Id => Entry?.Id ?? Of.Id;
        public string Name => Entry?.Name ?? Of.Name;
        public int Number => int.TryParse(Entry?.Number ?? Of.Read("Number"), out var n) ? n : 0;
        public string Description => Entry?.Description ?? Of.VisibleDescription;
        public string Path => Entry != null ? string.Join(" > ", Entry.Sections) : string.Join(" > ", Of.Xml.Ancestors().Where(e => e.Name.LocalName == "CatalogSection").Reverse().Select(e => (string?)e.Attribute("Name")));
        public string ProductName => Entry?.Product ?? Product?.Text ?? "";
        public string OrderNumber => Entry?.OrderNumber ?? Product?.OrderNumber ?? "";
        public bool IsRailMounted => Product?.IsRailMounted == true;
        public float? WidthInMillimeter => Product?.Get<float?>("WidthInMillimeter");
        public float? BusCurrent => Hardware?.Get<float?>("BusCurrent");
        public bool IsCoupler => Hardware?.IsCoupler == true;
        public ushort NonRegRelevantDataVersion => Of.NonRegRelevantDataVersion;
        public IEnumerable<MediumType> MediumTypes => Of.MediumTypes.Select(m => ParentManufacturer.Root.Model.Find(m.Id)).OfType<MediumType>().ToList();
        public string ApplicationProgramName => Program?.Name ?? "";
        public ushort? ApplicationProgramNumber => Program?.ApplicationNumber;
        public byte? ApplicationProgramVersion => Program?.ApplicationVersion;
        public ushort? Fingerprint => ushort.TryParse(Program?.Fingerprint, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var f) ? f : null;
        public bool IsSecureEnabled => Program?.IsSecureEnabled == true;
        public bool RequiresExternalSoftware => Program?.RequiresExternalSoftware == true;
        public bool IsAvailableLocally => true;
        public bool Broken => Program is null;
        public bool ReImportRequired => false;
        private string Attribute(string name) => Product?.ProductAttributes[name]?.Value ?? "";
        public string Color => Attribute("Color");
        public string Series => Attribute("Series");
        public override bool Equals(object? obj) => obj is UnifiedCatalogItem c && c.Id == Id;
        public override int GetHashCode() => Id.GetHashCode(StringComparison.Ordinal);
    }
}
