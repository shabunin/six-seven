using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;

namespace SixSeven.Host.Tests;

public sealed class PackageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-host-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private string Pack(params (string Name, string Text)[] files)
    {
        var path = Path.Combine(_folder, "some.etsapp");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text);
        }
        return path;
    }

    private AppPackage Open(string path) => AppPackage.Open(path, Path.Combine(_folder, "cache"));

    [Theory]
    [InlineData(437, "images/weiß.png", "images/weiß2.png")]
    [InlineData(65001, "images/昼.png", "images/夜.png")]
    public void Package_file_names_keep_their_characters(int page, string first, string second)
    {
        var path = Path.Combine(_folder, "names.etsapp");
        var encoding = page == 65001 ? System.Text.Encoding.UTF8 : System.Text.CodePagesEncodingProvider.Instance.GetEncoding(page);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create, encoding))
        {
            using (var w = new StreamWriter(zip.CreateEntry("AddInManifest.xml").Open())) w.Write(TestApps.Manifest());
            zip.CreateEntry(first);
            zip.CreateEntry(second);
        }
        var package = Open(path);
        Assert.True(File.Exists(package.File(first)));
        Assert.True(File.Exists(package.File(second)));
    }

    [Fact]
    public void Reads_the_manifest()
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new("de-AT");
        try
        {
            var p = Open(Pack(("AddInManifest.xml", TestApps.Manifest()), ("images/one.PNG", ""), ("Help/help-en.html", ""), ("Help/help-de.html", ""), ("TestApp.dll", "")));
            Assert.Equal(("TEST-1", "Probe"), (p.AppId, p.Name));
            Assert.EndsWith("one.PNG", p.Icon);
            Assert.EndsWith("help-de.html", p.HelpFile);
            Assert.Equal(["Erster", "Second", "Fail", "More"], p.Buttons.Select(b => b.Text));
            Assert.Equal(["MenuA", "MenuB"], p.Buttons[3].Menu.Select(m => m.Id));
            Assert.True(p.WantsProjectOpened && p.WantsProjectClosing && !p.HasConfigurationDialog && !p.IsForDevices);
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public void Files_with_dos_attributes_can_be_read_from_the_private_cache()
    {
        var path = Pack(("AddInManifest.xml", TestApps.Manifest()), ("TestApp.dll", "sample"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            foreach (var e in zip.Entries) e.ExternalAttributes = 0x00120000;
        var package = Open(path);
        Assert.Equal("sample", File.ReadAllText(package.Assembly));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(package.Assembly).HasFlag(UnixFileMode.UserRead));
    }

    [Fact]
    public void Writes_nothing_outside_of_its_folder()
    {
        var p = Pack(("AddInManifest.xml", TestApps.Manifest()), ("../../evil.txt", "!"));
        Assert.Throws<InvalidDataException>(() => Open(p));
        Assert.DoesNotContain(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories), f => f.EndsWith("evil.txt", StringComparison.Ordinal));
    }

    [Fact]
    public void A_panel_finds_its_own_behavior_types_before_loading_a_template()
    {
        const string name = "System.Windows.Interactivity";
        Assembly LoadPanel(int version)
        {
            var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"behaviors-{version}")).FullName;
            File.WriteAllText(Path.Combine(folder, "AddInManifest.xml"), TestApps.Manifest());
            var made = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = new(version, 0, 0, 0) }, typeof(object).Assembly);
            made.DefineDynamicModule(name).DefineType("Test.Behavior", TypeAttributes.Public).CreateType();
            using (var file = File.Create(Path.Combine(folder, name + ".dll"))) made.Save(file);
            var context = new AppLoadContext(AppPackage.Open(folder));
            context.LoadPanelDependencies();
            context.LoadPanelDependencies();
            var library = Assert.Single(context.Assemblies, a => a.GetName().Name == name);
            Assert.Same(context, System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(library));
            Assert.Equal(version, library.GetName().Version!.Major);
            return library;
        }
        Assert.NotSame(LoadPanel(1), LoadPanel(2));
    }

    [Fact]
    public void An_app_gets_its_own_copy_of_a_library_that_the_program_uses_too()
    {
        // Not in the folder of the test: what is loaded stays open until the process ends.
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "own-library")).FullName;
        File.WriteAllText(Path.Combine(folder, "AddInManifest.xml"), TestApps.Manifest());
        foreach (var name in new[] { "Jint", "System.Text.Json" })
        {
            var made = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = new(0, 1, 0, 0) }, typeof(object).Assembly);
            made.DefineDynamicModule(name).DefineType(name + ".Engine", TypeAttributes.Public).CreateType();
            using var to = File.Create(Path.Combine(folder, name + ".dll"));
            made.Save(to);
        }
        var context = new AppLoadContext(AppPackage.Open(folder));
        Assert.Equal(new Version(0, 1, 0, 0), context.LoadFromAssemblyName(new("Jint")).GetName().Version);
        // What belongs to .NET is the same for all.
        Assert.Same(typeof(System.Text.Json.JsonDocument).Assembly, context.LoadFromAssemblyName(new("System.Text.Json")));
        Assert.NotNull(context.LoadFromAssemblyName(new("Acornima")));
    }

    [Fact]
    public void Says_what_is_missing()
    {
        Assert.Contains("AddInManifest.xml", Assert.Throws<InvalidDataException>(() => Open(Pack(("readme.txt", "")))).Message);
        // A folder with what is in such a file does as well.
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "unpacked")).FullName;
        File.WriteAllText(Path.Combine(folder, "AddInManifest.xml"), TestApps.Manifest());
        var package = AppPackage.Open(folder);
        Assert.Contains("testapp.DLL", Assert.Throws<FileNotFoundException>(() => package.Assembly).Message);
    }
}
