using Knx.Ets.Sdk.External;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.UnifiedCatalog;
using SixSeven.Core;

// Products that the project does not have yet: those of other projects, and those of the product databases that
// the program knows. Each of them is opened as a project of its own, so that the same objects read it.
namespace Knx.Ets.Sdk
{
    internal partial interface IHost
    {
        /// <summary>The other projects that are open.</summary>
        IEnumerable<Model> Others { get; }
        /// <summary>What the product databases have.</summary>
        IReadOnlyList<CatalogEntry> Library { get; }
        /// <summary>The products of one of their files.</summary>
        Model Products(string file);
        /// <summary>Takes product databases over, so that their files are not needed any more.</summary>
        /// <returns>False when one of them has no products that can be read.</returns>
        bool AddProducts(IReadOnlyList<string> files);
    }

    public sealed partial class Root
    {
        public IEnumerable<UnifiedManufacturer> UnifiedManufacturers => Manufacturers.Of<Manufacturer>()
            .Concat((Host?.Library ?? []).Select(e => e.ManufacturerId).Distinct().Select(Model.Find).OfType<Manufacturer>()).Distinct().OrderBy(m => m.KnxManufacturerId).Select(m => new UnifiedManufacturer { Of = m }).ToList();

        public IEnumerable<ExternalManufacturer> GlobalProductStoreManufacturers => Host is not { } host ? [] : host.Library.GroupBy(e => e.ManufacturerId).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new ExternalManufacturer
        {
            Name = g.First().Manufacturer,
            KnxManufacturerId = Convert.ToUInt16(g.Key[2..], 16),
            All = () => g.Select(e => e.File).Distinct().SelectMany(f => ExternalManufacturer.HardwareOf(host.Products(f), g.Key)).DistinctBy(h => h.Id),
            For = Model,
        }).ToList();

        public IEnumerable<ExternalOpenedProject> OtherOpenedProjects => (Host?.Others ?? []).Select(m => new ExternalOpenedProject { Of = m.Project, For = Model }).ToList();

        public bool ImportProductData(string fileName) => ImportProductData([fileName]);
        public bool ImportProductData(IEnumerable<string> fileNames) => Host?.AddProducts([.. fileNames]) == true;

        public void InternalizeProductData(UnifiedCatalogItem unifiedCatalogItem)
        {
            ArgumentNullException.ThrowIfNull(unifiedCatalogItem);
            if (unifiedCatalogItem.Entry is { } entry) Bring(entry.File, f => Model.File.Import(f, entry.Id));
        }

        public void InternalizeProductData(string hardwareId)
        {
            // The identifier of an entry of a catalog begins with that of the hardware.
            if ((Host?.Library ?? []).FirstOrDefault(e => e.Id.StartsWith(hardwareId + "_", StringComparison.Ordinal)) is { } entry) Bring(entry.File, f => Model.File.ImportHardware(f, hardwareId));
            else if (Model.Find(hardwareId) is not Hardware) throw new ArgumentException($"Hardware {hardwareId} is missing in the catalog.", nameof(hardwareId));
        }

        public void InternalizeProductData(string sourceProjectId, string hardwareId)
        {
            var from = (Host?.Others ?? []).FirstOrDefault(m => m.Project.Id == sourceProjectId) ?? throw new ArgumentException($"Project {sourceProjectId} is not open.", nameof(sourceProjectId));
            Edit("Import", () => Model.File.ImportHardware(from.File.Archive, hardwareId));
        }

        private void Bring(string file, Action<KnxArchive> work) => Edit("Import", () => work(Host!.Products(file).File.Archive));
    }
}

namespace Knx.Ets.Sdk.External
{
    public partial class ExternalOpenedProject
    {
        internal Project.Project Of { get; init; } = null!;
        internal Model For { get; init; } = null!;
        public string Id => Of.Id;
        public string Name => Of.Name;
        public IEnumerable<ExternalManufacturer> Manufacturers => Of.Root.Manufacturers.Of<Manufacturer>()
            .Select(m => new ExternalManufacturer { Name = m.Name, KnxManufacturerId = (ushort)m.KnxManufacturerId, All = () => ExternalManufacturer.HardwareOf(Of.Model, m.Id), For = For }).ToList();
        public override bool Equals(object? obj) => obj is ExternalOpenedProject p && p.Of == Of;
        public override int GetHashCode() => Of.GetHashCode();
    }

    public partial class ExternalManufacturer
    {
        internal Func<IEnumerable<Hardware>> All { get; init; } = () => [];
        internal Model For { get; init; } = null!;
        public string Name { get; internal init; } = "";
        public ushort KnxManufacturerId { get; internal init; }
        public IEnumerable<ExternalHardware> HardwareCollection => All().Select(h => new ExternalHardware { Of = h, For = For }).ToList();
        internal static IEnumerable<Hardware> HardwareOf(Model m, string manufacturer) => (m.Find(manufacturer) as Manufacturer)?.Hardware.Of<Hardware>() ?? [];
    }

    public partial class ExternalHardware
    {
        internal Hardware Of { get; init; } = null!;
        internal Model For { get; init; } = null!;
        public string Id => Of.Id;
        public string Name => Of.Name;
        public ushort Version => Of.Get<ushort>("VersionNumber");
        public bool HasIndividualAddress => Of.Get<bool>("HasIndividualAddress");
        public bool HasApplicationProgram => Of.Get<bool>("HasApplicationProgram");
        public bool HasApplicationProgram2 => Of.Get<bool>("HasApplicationProgram2");
        public bool IsAccessory => Of.Get<bool>("IsAccessory");
        public bool IsChoke => Of.Get<bool>("IsChoke");
        public bool IsCoupler => Of.Get<bool>("IsCoupler");
        public bool IsPowerSupply => Of.Get<bool>("IsPowerSupply");
        public IEnumerable<ExternalProduct> Products => Of.Products.Of<Product.Product>().Select(p => new ExternalProduct { Of = p }).ToList();
        public IEnumerable<ExternalHardware2Program> Hardware2Programs => Of.Hardware2Programs.Of<Hardware2Program>().Select(p => new ExternalHardware2Program { Of = p, For = For }).ToList();
    }

    public partial class ExternalProduct
    {
        internal Product.Product Of { get; init; } = null!;
        public string Id => Of.Id;
        public string OrderNumber => Of.OrderNumber;
        public string Text => Of.Text;
    }

    public partial class ExternalHardware2Program
    {
        internal Hardware2Program Of { get; init; } = null!;
        internal Model For { get; init; } = null!;
        // The identifiers have all that is asked for, and the programs themselves may be large: M-00FA_A-0001-10-ABCD.
        private string[] Programs => [.. XmlNames.Select(Of.Xml, "ApplicationProgramRef").Select(e => (string?)e.Attribute("RefId")).OfType<string>()];
        private uint Part(int program, int part) => uint.TryParse(Programs.ElementAtOrDefault(program)?.Split('_')[^1].Split('-').ElementAtOrDefault(part), System.Globalization.NumberStyles.HexNumber, null, out var n) ? n : 0;

        public string Id => Of.Id;
        public string ApplicationProgramId => Programs.ElementAtOrDefault(0)!;
        public ushort ApplicationProgramNumber => (ushort)Part(0, 1);
        public byte ApplicationProgramVersion => (byte)Part(0, 2);
        public string ApplicationProgram2Id => Programs.ElementAtOrDefault(1)!;
        public ushort ApplicationProgram2Number => (ushort)Part(1, 1);
        public byte ApplicationProgram2Version => (byte)Part(1, 2);
        // Those of the project that asks, as apps compare them with its own.
        public IEnumerable<MediumType> MediumTypes => Of.MediumTypes.Select(m => For.Find(m.Id)).OfType<MediumType>().ToList();
        public string OriginalManufacturerId => Of.Read("OriginalManufacturer")!;
    }
}
