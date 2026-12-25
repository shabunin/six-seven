using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.PlugIn;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Sdk.UnifiedCatalog;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Products that the project does not have yet: those of another project, and those of product databases.</summary>
public sealed class ForeignTests : IDisposable
{
    private const string Hardware = "M-00FA_H-1-1", Item = "M-00FA_H-1-1_HP-0001-10-ABCD_CI-SW2-1";
    private readonly string _folder = Directory.CreateTempSubdirectory("six-foreign-").FullName;
    private readonly Program _program;
    private readonly Model _model;
    private Root Root => _model.Root;

    private sealed class Program(string folder) : IHost
    {
        private readonly Dictionary<string, Model> _open = [];
        public List<Model> Projects { get; } = [];
        public IEnumerable<Model> Others => Projects;
        public IReadOnlyList<CatalogEntry> Library { get; private set; } = [];
        public Model Products(string file) => _open.TryGetValue(file, out var m) ? m : _open[file] = new(KnxProject.Around(KnxArchive.Open(file)));
        public bool AddProducts(IReadOnlyList<string> files)
        {
            Library = [.. Library, .. files.SelectMany(f => { using var d = ProductDatabase.Open(f); return d.Entries().ToList(); })];
            return true;
        }
        public string Add(string name, MemoryStream content)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, content.ToArray());
            return path;
        }
        public void Close() { foreach (var m in _open.Values.Concat(Projects)) m.File.Dispose(); }

        public IBusStation? Bus => null;
        public bool Navigate(DomObject to) => false;
        public void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent) { }
        public void CancelOperations() { }
        public void ShowTelegrams(string path, bool isReused, bool isReplaced) { }
    }

    public ForeignTests()
    {
        _program = new(_folder);
        // An empty project, so that all products come from elsewhere.
        _model = new(KnxProject.Create("New", System.Text.Encoding.UTF8.GetBytes($"""<KNX xmlns="http://knx.org/xml/project/23">{Sample.Master}</KNX>"""))) { Language = new("en-US") };
        Root.Host = _program;
    }

    public void Dispose()
    {
        _program.Close();
        _model.File.Dispose();
        Directory.Delete(_folder, true);
    }

    private UnifiedCatalogItem FromLibrary()
    {
        Assert.True(Root.ImportProductData(_program.Add("a.knxprod", Sample.Zip())));
        return Assert.Single(Assert.Single(Root.UnifiedManufacturers).AllCatalogItems);
    }

    [Fact]
    public void Library_is_in_the_catalog_of_the_project()
    {
        var i = FromLibrary();
        Assert.Equal((Item, "Switch 2-fold", "SW2", "Switches", true, 5f), (i.Id, i.Name, i.OrderNumber, i.Path, i.IsRailMounted, i.BusCurrent));
        Assert.Equal(((ushort?)1, (byte?)0x10, "TP"), (i.ApplicationProgramNumber, i.ApplicationProgramVersion, Assert.Single(i.MediumTypes).Name));
        Assert.Empty(Root.Manufacturers);

        var h = Assert.Single(Assert.Single(Root.GlobalProductStoreManufacturers).HardwareCollection);
        Assert.Equal((Hardware, "SW2", (ushort)1, (byte)0x10), (h.Id, Assert.Single(h.Products).OrderNumber, Assert.Single(h.Hardware2Programs).ApplicationProgramNumber, h.Hardware2Programs.First().ApplicationProgramVersion));
    }

    /// <summary>The first device brings its product.</summary>
    [Fact]
    public void Device_is_made_from_the_library()
    {
        var d = Root.Projects[0].Installations[0].AllDevices.Add(Root.Projects[0].Installations[0].Areas[0].Lines[0], FromLibrary(), 1, AddressAllocations.FirstFree).Single();
        Assert.Equal(("SW2", "Switch 2-fold", "0.0.1"), (d.Product.OrderNumber, d.Hardware2Program.ApplicationProgram.Name, d.IndividualAddressString));
        Assert.Equal(1, d.ActiveComObjectInstanceRefs.Count);
        // Now it is one of the project, and there only once.
        Assert.Equal(Item, Assert.Single(Assert.Single(Root.UnifiedManufacturers).AllCatalogItems).Id);
        Assert.Equal(Item, Assert.Single(Root.Manufacturers[0].AllCatalogItems).Id);
    }

    [Fact]
    public void Hardware_comes_from_the_library()
    {
        _ = FromLibrary();
        Root.InternalizeProductData(Hardware);
        Root.InternalizeProductData(Hardware);
        Assert.Equal("SW2", Root.Manufacturers[0].Hardware.Of<Hardware>().Single().Products[0].OrderNumber);
        Assert.NotNull(_model.Find("M-00FA_A-0001-10-ABCD") as ApplicationProgram);
        Assert.Throws<ArgumentException>(() => Root.InternalizeProductData("M-00FA_H-9-9"));
    }

    [Fact]
    public void Hardware_comes_from_another_project()
    {
        Assert.Empty(Root.OtherOpenedProjects);
        _program.Projects.Add(Sample.Open());
        var other = Assert.Single(Root.OtherOpenedProjects);
        Assert.Equal(("P-0001", "Sample"), (other.Id, other.Name));
        var program = Assert.Single(Assert.Single(Assert.Single(other.Manufacturers).HardwareCollection).Hardware2Programs);
        // The medium is the one of the own project.
        Assert.Same(Root.KnxMasterData.MediumTypes[0], Assert.Single(program.MediumTypes));
        Assert.Equal("M-00FA_A-0001-10-ABCD", program.ApplicationProgramId);

        Root.InternalizeProductData(other.Id, Hardware);
        Assert.Equal(Item, Assert.Single(Root.Manufacturers[0].AllCatalogItems).Id);
        Assert.Equal("Switch 2-fold", (_model.Find(program.ApplicationProgramId) as ApplicationProgram)?.Name);
        Assert.Throws<ArgumentException>(() => Root.InternalizeProductData("P-9999", Hardware));
    }

    [Fact]
    public void Products_are_saved_with_the_project()
    {
        Root.InternalizeProductData(FromLibrary());
        var path = Path.Combine(_folder, "b.knxproj");
        _model.File.Save(path);
        using var file = KnxProject.Open(path);
        Assert.Equal("SW2", new Model(file).Root.Manufacturers[0].AllCatalogItems.First().Product.OrderNumber);
    }
}
