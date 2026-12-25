using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.MasterData;
using SixSeven.Core;

namespace Knx.Ets.Sdk.Product
{
    public sealed partial class Manufacturer
    {
        /// <summary>The element Manufacturer in one of the files of this manufacturer, which holds the things themselves.</summary>
        private XElement? In(string file) => Model.File.Archive.Document($"{Id}/{file}") is { Root: { } r } ? XmlNames.Select(r, "ManufacturerData/Manufacturer").FirstOrDefault() : null;

        private T Of<T>(string file, string path) where T : DomCollectionBase => Make<T>(path, () => In(file) is { } m ? XmlNames.Select(m, path).Select(e => Model.Wrap(e)!) : []);

        public HardwareCollection Hardware => Of<HardwareCollection>("Hardware.xml", "Hardware/Hardware");
        public CatalogSectionCollection CatalogSections => Of<CatalogSectionCollection>("Catalog.xml", "Catalog/CatalogSection");
        public BaggageCollection Baggages => Of<BaggageCollection>("Baggages.xml", "Baggages/Baggage");
        public IEnumerable<CatalogItem> AllCatalogItems => In("Catalog.xml") is { } m ? XmlNames.Select(m, "Catalog//CatalogItem").Select(Model.Wrap<CatalogItem>) : [];
        public ApplicationProgramCollection ApplicationPrograms => Make<ApplicationProgramCollection>("ApplicationPrograms", () => Model.File.Archive.Names
            .Where(n => n.StartsWith($"{Id}/{Id}_A-", StringComparison.OrdinalIgnoreCase)).Order().Select(n => Model.Find(n[(Id.Length + 1)..^4])).OfType<ApplicationProgram>());
        public ManufacturerCollection CompatibilityGroup => Make<ManufacturerCollection>("CompatibilityGroup", () =>
            Read("CompatibilityGroup") is { } g ? Xml.Parent!.Elements().Where(m => (string?)m.Attribute("CompatibilityGroup") == g).Select(e => Model.Wrap(e)!) : [this]);
    }

    public sealed partial class Hardware2Program
    {
        private IEnumerable<ApplicationProgram> Programs => XmlNames.Select(Xml, "ApplicationProgramRef").Select(e => Model.Find((string?)e.Attribute("RefId"))).OfType<ApplicationProgram>();
        public ApplicationProgram ApplicationProgram => Programs.FirstOrDefault()!;
        public ApplicationProgram ApplicationProgram2 => Programs.ElementAtOrDefault(1)!;
        public IEnumerable<MediumType> MediumTypes => (Read("MediumTypes") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Model.Find).OfType<MediumType>().ToList();
        public RegistrationInfo RegistrationInfo => new() { Part = Part.One(this, "RegistrationInfo") };
        public bool IsBrokenForEditing => ApplicationProgram is null;
    }

    public sealed partial class Product
    {
        public RegistrationInfo RegistrationInfo => new() { Part = Part.One(this, "RegistrationInfo") };
    }

    public sealed partial class ProductBaggage
    {
        public Baggage Baggage => Ref<Baggage>("RefId");
    }

    public sealed partial class ProductAttributeCollection
    {
        public bool HasName(string name) => this[name] != null;
    }

    public sealed partial class CatalogItem
    {
        public IEnumerable<MediumType> MediumTypes => Hardware2Program?.MediumTypes ?? [];
    }

    public partial class Baggage
    {
        public bool Hidden => Read("FileInfo/Hidden") is "true" or "1";
        public bool ReadOnly => Read("FileInfo/ReadOnly") is "true" or "1";
        public DateTime TimeInfo => Get<DateTime>("FileInfo/TimeInfo");
    }

    public sealed partial class ApplicationProgram
    {
        internal DynamicPart DynamicPart => Model.File.Program(Id)!.Dynamic;

        internal static XmlDocument ToDocument(DomObject of, string path)
        {
            var d = new XmlDocument();
            if (XmlNames.Select(of.Xml, path).FirstOrDefault() is not { } e) return d;
            if (path == "Dynamic")
            {
                e = new XElement(e);
                foreach (var node in e.DescendantsAndSelf())
                {
                    node.Name = node.Name.LocalName;
                    node.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
                }
            }
            using var r = e.CreateReader();
            d.Load(r);
            return d;
        }

        public Manufacturer Manufacturer => Up<Manufacturer>();
        public AddressTable AddressTable => new() { Part = Part.One(this, "Static/AddressTable") };
        public AssociationTable AssociationTable => new() { Part = Part.One(this, "Static/AssociationTable") };
        public ApplicationOptions ApplicationProgramOptions => new() { Part = Part.One(this, "Static/Options") };
        public ApplicationExtension Extension => new() { Part = Part.One(this, "Static/Extension") };
        public ApplicationParameter Parameters => new() { Of = this };
        public IList<Allocator> Allocators => Part.Of(this, "Static/Allocators/Allocator").Select(p => new Allocator { Part = p }).ToList();
        public IEnumerable<ApplicationProgramBusInterface> BusInterfaces => Part.Of(this, "Static/BusInterfaces/BusInterface").Select(p => new ApplicationProgramBusInterface { Part = p }).ToList();
        public IEnumerable<ApplicationProgramSecurityRole> SecurityRoles => Part.Of(this, "Static/SecurityRoles/SecurityRole").Select(p => new ApplicationProgramSecurityRole { Part = p }).ToList();
        public IEnumerable<ApplicationMessage> Messages => Part.Of(this, "Static/Messages/Message").Select(p => new ApplicationMessage { Part = p }).ToList();
        public IEnumerable<ApplicationFixUp> FixUpList => Part.Of(this, "Static/FixupList/Fixup").Select(p => new ApplicationFixUp { Part = p }).ToList();
        public uint ComObjectTableOffset => Get<uint>("Static/ComObjectTable/Offset");
        public ApplicationAbsoluteSegment CommunicationObjectTableSegment => Ref<ApplicationAbsoluteSegment>("Static/ComObjectTable/CodeSegment");
        public XmlDocument Dynamic => ToDocument(this, "Dynamic");
        public string DynamicAsString => Dynamic.OuterXml;
        public XmlDocument LoadProcedures => ToDocument(this, "Static/LoadProcedures");
        public XmlDocument DeviceCompare => ToDocument(this, "Static/DeviceCompare");
        public string DeviceCompareAsString => DeviceCompare.OuterXml;
        public string Script => XmlNames.Select(Xml, "Static/Script").FirstOrDefault()?.Value ?? "";
        // The last part of M-00FA_A-0001-10-ABCD.
        public string Fingerprint => Id.Split('_')[^1].Split('-').ElementAtOrDefault(3) ?? "";
        public byte[] HardwareType => XmlNames.Select(Xml, "Static/LoadProcedures//LdCtrlCompareProp").Where(e => (string?)e.Attribute("PropId") == "78")
            .Select(e => Convert.FromHexString((string?)e.Attribute("InlineData") ?? "")).FirstOrDefault() ?? [];
        public IEnumerable<byte> ReplacesVersions => Bytes("ReplacesVersions");
        public IEnumerable<byte> TunnelingAddressIndices => Bytes("TunnelingAddressIndices");
        private List<byte> Bytes(string name) => (Read(name) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => byte.Parse(t, CultureInfo.InvariantCulture)).ToList();
        public bool RequiresExternalSoftware => Extension is var x && (x.EtsUiPlugin.Length > 0 || x.EtsDownloadPlugin.Length > 0 || x.EtsDataHandlerPlugin.Length > 0
            || x.Ets3UiPlugin != default || x.Ets3DataPlugin != default || x.Ets3HawkPlugin != default);
        public bool IsRegistered => Manufacturer?.Hardware.Of<Hardware>().SelectMany(h => h.Hardware2Programs.Of<Hardware2Program>()).FirstOrDefault(p => p.ApplicationProgram == this)?.RegistrationInfo.RegistrationStatus
            is RegistrationStatus.Registered or RegistrationStatus.Certified;
        public string CustomerAdjustableParameters => string.Join(" ", ParameterRefs.Of<ParameterRef>().Where(r => r.CustomerAdjustable).Select(r => r.Id));
    }

    public partial class ModuleDef
    {
        public IEnumerable<Allocator> Allocators => Part.Of(this, "Static/Allocators/Allocator").Select(p => new Allocator { Part = p }).ToList();
        public IEnumerable<Argument> Arguments => Part.Of(this, "Arguments/Argument").Select(p => new Argument { Part = p }).ToList();
        public ApplicationParameter Parameters => new() { Of = this };
        public XmlDocument Dynamic => ApplicationProgram.ToDocument(this, "Dynamic");
        public XmlDocument LoadProcedures => ApplicationProgram.ToDocument(this, "Static/LoadProcedures");
    }

    public sealed partial class ApplicationBinaryData
    {
        public string Name => Get<string>("Name");
        public byte[] Data => Convert.FromBase64String(XmlNames.Select(Xml, "Data").FirstOrDefault()?.Value ?? "");
    }

    public abstract partial class ApplicationSegment
    {
        public byte[] Data => Convert.FromBase64String(XmlNames.Select(Xml, "Data").FirstOrDefault()?.Value ?? "");
        public byte[] Mask => Convert.FromBase64String(XmlNames.Select(Xml, "Mask").FirstOrDefault()?.Value ?? "");
    }

    public abstract partial class ComObjectBase
    {
        public virtual IEnumerable<DomObject> DatapointType => Datapoints(this);

        internal static List<DomObject> Datapoints(DomObject of)
        {
            for (var d = of; d != null; d = d.Defaults)
                if (d.Read("DatapointType") is { } text) return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(of.Model.Find).OfType<DomObject>().ToList();
            return [];
        }
    }

    public sealed partial class ComObjectRef
    {
        internal override DomObject? Defaults => ComObject;
        public IEnumerable<DomObject> DatapointType => ComObjectBase.Datapoints(this);
        public List<string> Roles => [.. (Read("Roles") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)];
    }

    public partial class Parameter
    {
        public ApplicationProgram ApplicationProgram => Up<ApplicationProgram>();
        public virtual object? Value => ParseValue(Read("Value") ?? "", Ref<ParameterType>("ParameterType"));

        /// <summary>The value of a parameter as the type of the parameter means it.</summary>
        internal static object? ParseValue(string text, ParameterType? type) => type switch
        {
            ParameterTypeNumber or ParameterTypeTime => XmlValue.Parse(text, typeof(long)),
            ParameterTypeFloat => XmlValue.Parse(text, typeof(double)),
            ParameterTypeRaw => XmlValue.Parse(text, typeof(byte[])),
            // The base only tells what goes into the device. What is chosen is a number in any case.
            ParameterTypeRestriction => XmlValue.Parse(text, typeof(uint)) ?? text,
            ParameterTypeColor => XmlValue.Parse(text, typeof(System.Drawing.Color)) ?? text,
            ParameterTypeNone => null,
            _ => text,
        };
    }

    public partial class IoTPointParameter
    {
        public string PointReference => Read("IoT/PointReference") ?? "";
    }

    public sealed partial class ParameterRef
    {
        internal override DomObject? Defaults => Parameter;
        internal string RawValue => Read("Value") ?? Parameter?.Read("Value") ?? "";
        public object? DefaultValue => Value;
        public object? Value => global::Knx.Ets.Sdk.Product.Parameter.ParseValue(RawValue, Parameter?.ParameterType);
    }

    public sealed partial class ParameterTypeRaw
    {
        public uint MaxSize => Get("TypeRawData/MaxSize", Get<uint>("TypeRaw/MaxSize"));
    }

    public sealed partial class ParameterTypeDate
    {
        public ParameterTypeDateEncoding Encoding => ParameterTypeDateEncoding.DPT_11;
    }

    public sealed partial class ParameterTypeFloat
    {
        public ParameterTypeFloatEncoding Encoding => Enum.TryParse<ParameterTypeFloatEncoding>(Regex.Replace(Read("TypeFloat/Encoding") ?? "", "[ -]", "_"), true, out var e) ? e : default;
    }

    public sealed partial class ParameterCalculation
    {
        public ICollection<CalculationParameter> LParameters => Part.Of(this, "LParameters/ParameterRefRef").Select(p => new CalculationParameter { Part = p }).ToList();
        public ICollection<CalculationParameter> RParameters => Part.Of(this, "RParameters/ParameterRefRef").Select(p => new CalculationParameter { Part = p }).ToList();
    }

    public sealed partial class ParameterValidation
    {
        public ICollection<ValidationParameter> Parameters => Part.Of(this, "ParameterRefRef").Select(p => new ValidationParameter { Part = p }).ToList();
    }
}

namespace Knx.Ets.Sdk.MasterData
{
    public sealed partial class KnxMasterData
    {
        public RefFunctionTypeCollection FunctionTypes => Make<RefFunctionTypeCollection>("FunctionTypes", () => AllFunctionTypes.List.Where(f => f.Xml.Parent?.Name.LocalName == "FunctionTypes"));
        public RefFunctionGroupCollection FunctionGroups => Make<RefFunctionGroupCollection>("FunctionGroups", () => AllFunctionGroups.List.Where(f => f.Xml.Parent?.Name.LocalName != "FunctionGroup"));
    }

    public sealed partial class DatapointType
    {
        // 1 bit is the first of the sizes, 8 bits the eighth.
        public ObjectSize ObjectSize => SizeInBit < 8 ? (ObjectSize)(SizeInBit - 1) : (ObjectSize)(6 + SizeInBit / 8);
    }

    public sealed partial class MediumType
    {
        public bool SupportsDomainAddress => DomainAddressLength > 0;
    }

    public sealed partial class FunctionPoint
    {
        public IEnumerable<string> Characteristics => (Read("Characteristics") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    public sealed partial class FunctionType
    {
        public Uri? IconUri => null;
    }

    public sealed partial class SpaceUsage
    {
        public Uri? IconUri => null;
        public IEnumerable<string> Relations => (Read("Relations") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    public sealed partial class InterfaceObjectProperty
    {
        public IReadOnlyList<PropertyDataType> PropertyDataTypes => (Read("PDT") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Model.Find).OfType<PropertyDataType>().ToList();
        public PropertyDataType? PropertyDataType => PropertyDataTypes.FirstOrDefault();
    }

    public sealed partial class HawkConfigurationData
    {
        public uint LegacyVersion => Get<uint>("LegacyVersion");
        public string ConfigurationData => Xml.ToString(SaveOptions.DisableFormatting);
        public XmlDocument ConfigurationDataXml { get { var d = new XmlDocument(); d.LoadXml(ConfigurationData); return d; } }
    }

    public sealed partial class MaskVersion
    {
        public ReadOnlyCollection<HawkConfigurationData> HawkConfigurationData => XmlNames.Select(Xml, "HawkConfigurationData").Select(Model.Wrap<HawkConfigurationData>).ToList().AsReadOnly();
        public RefMaskVersionCollection DownwardCompatibleMasks => Make<RefMaskVersionCollection>("DownwardCompatibleMasks", () =>
            XmlNames.Select(Xml, "DownwardCompatibleMasks/DownwardCompatibleMask").Select(e => Model.Find((string?)e.Attribute("RefId"))).OfType<DomObject>());
    }
}
