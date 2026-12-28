using System.IO.Compression;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Sdk;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>A product file with several devices, each written in a language of its own, and one with the program of another manufacturer.</summary>
public class ProductFileTests
{
    private const string Maker = "M-00FA", Other = "M-00FB";

    private static string Hardware(string key, string program, string text, string language) => $"""
        <Hardware Id="{Maker}_H-{key}-1" Name="{text}" SerialNumber="{key}" VersionNumber="1" HasIndividualAddress="true" HasApplicationProgram="true">
          <Products><Product Id="{Maker}_H-{key}-1_P-{key}" Text="{text}" OrderNumber="{key}" DefaultLanguage="{language}" /></Products>
          <Hardware2Programs><Hardware2Program Id="{Maker}_H-{key}-1_HP-{key}" MediumTypes="MT-0"><ApplicationProgramRef RefId="{program}" /></Hardware2Program></Hardware2Programs>
        </Hardware>
        """;

    private static string Item(string key, string text, string language) =>
        $"""<CatalogItem Id="{Maker}_H-{key}-1_HP-{key}_CI-{key}-1" Name="{text}" Number="1" ProductRefId="{Maker}_H-{key}-1_P-{key}" Hardware2ProgramRefId="{Maker}_H-{key}-1_HP-{key}" DefaultLanguage="{language}" />""";

    private static string Language(string name, string attribute, params (string Id, string Text)[] texts) =>
        $"""<Language Identifier="{name}"><TranslationUnit RefId="{Maker}">{string.Concat(texts.Select(t => $"""<TranslationElement RefId="{t.Id}"><Translation AttributeName="{attribute}" Text="{t.Text}" /></TranslationElement>"""))}</TranslationUnit></Language>""";

    private static string Languages(string attribute, Func<string, string> id, string more = "") => "<Languages>" +
        Language("fr-FR", attribute, (id("C"), "Poussoir")) +
        Language("en-GB", attribute, (id("C"), "Push button")) +
        Language("it-IT", attribute, (id("B"), "Tapparella")) +
        Language("en-US", attribute, (id("B"), "Blind")) +
        Language("de-DE", attribute, (id("A"), "Schalter")).Replace("</TranslationUnit>", more + "</TranslationUnit>", StringComparison.Ordinal) + "</Languages>";

    private static string ProgramId(string key) => key switch { "A" => $"{Maker}_A-0001-10-AAAA", "B" => $"{Maker}_A-0002-10-BBBB", _ => $"{Other}_A-0003-10-CCCC" };

    private static string Program(string key)
    {
        var id = ProgramId(key);
        var texts = "<Languages>" + string.Concat(new[] { ("de-DE", "Kanäle"), ("pl-PL", "Kanały") }.Select(t => Language(t.Item1, "Text", (id + "_P-1", t.Item2)))) + "</Languages>";
        return Sample.Program.Replace("M-00FA_A-0001-10-ABCD", id, StringComparison.Ordinal).Replace("<Manufacturer RefId=\"M-00FA\"", $"<Manufacturer RefId=\"{id.Split('_')[0]}\"", StringComparison.Ordinal)
            .Replace("<ApplicationProgram ", key == "C" ? "<ApplicationProgram IsSecureEnabled=\"true\" " : "<ApplicationProgram ", StringComparison.Ordinal)
            .Replace("</ApplicationPrograms></Manufacturer>", "</ApplicationPrograms>" + texts + "</Manufacturer>", StringComparison.Ordinal);
    }

    private static MemoryStream Database()
    {
        var hardware = $"""<ManufacturerData><Manufacturer RefId="{Maker}"><Hardware>{Hardware("A", ProgramId("A"), "Switch", "en-US")}{Hardware("B", ProgramId("B"), "Jalousie", "de-DE")}{Hardware("C", ProgramId("C"), "Taster", "de-DE")}</Hardware>{Languages("Text", k => $"{Maker}_H-{k}-1_P-{k}")}</Manufacturer></ManufacturerData>""";
        var section = $"""<TranslationElement RefId="{Maker}_CS-7"><Translation AttributeName="Name" Text="Geräte" /></TranslationElement>""";
        var catalog = $"""<ManufacturerData><Manufacturer RefId="{Maker}"><Catalog><CatalogSection Id="{Maker}_CS-7" Name="Devices" Number="1" DefaultLanguage="en-US">{Item("A", "Switch", "en-US")}{Item("B", "Jalousie", "de-DE")}{Item("C", "Taster", "de-DE")}</CatalogSection></Catalog>{Languages("Name", k => $"{Maker}_H-{k}-1_HP-{k}_CI-{k}-1", section)}</Manufacturer></ManufacturerData>""";
        var master = Sample.Master.Replace("</Manufacturers>", $"""<Manufacturer Id="{Other}" KnxManufacturerId="251" Name="Another maker" /></Manufacturers>""", StringComparison.Ordinal);
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var (name, text) in new[] { ("knx_master.xml", master), (Maker + "/Hardware.xml", hardware), (Maker + "/Catalog.xml", catalog) }.Concat(new[] { "A", "B", "C" }.Select(k => ($"{ProgramId(k).Split('_')[0]}/{ProgramId(k)}.xml", Program(k)))))
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(Sample.File(text));
            }
        to.Position = 0;
        return to;
    }

    public static TheoryData<string, string, string[]> Readers() => new()
    {
        { "en-US", "Devices", ["Switch", "Blind", "Push button"] },
        { "de-DE", "Geräte", ["Schalter", "Jalousie", "Taster"] },
        // Another country with the same language.
        { "de-AT", "Geräte", ["Schalter", "Jalousie", "Taster"] },
        // Who does not find the own language gets English, whatever the maker wrote first.
        { "it-IT", "Devices", ["Switch", "Tapparella", "Push button"] },
        { "fr-CA", "Devices", ["Switch", "Blind", "Poussoir"] },
        { "ja-JP", "Devices", ["Switch", "Blind", "Push button"] },
    };

    [Theory, MemberData(nameof(Readers))]
    public void Each_device_of_a_file_is_offered_in_the_language_of_the_user(string language, string section, string[] names)
    {
        using var products = new ProductDatabase(KnxArchive.Open(Database()), new(language));
        var all = products.Entries().ToList();
        Assert.Equal(names, all.Select(e => e.Name));
        Assert.Equal(names, all.Select(e => e.Product));
        Assert.Equal(["A", "B", "C"], all.Select(e => e.OrderNumber));
        Assert.All(all, e => Assert.Equal([section], e.Sections));
        // The program of the last one is in the folder of another manufacturer.
        Assert.Equal([false, false, true], all.Select(e => e.IsSecure));
    }

    [Theory, MemberData(nameof(Readers))]
    public void Devices_of_a_file_come_one_by_one_and_keep_their_languages(string language, string section, string[] names)
    {
        using var products = new ProductDatabase(KnxArchive.Open(Database()), new(language));
        var m = new Model(KnxProject.Open(Sample.Zip())) { Language = new(language) };
        var line = m.Project.DefaultInstallation.Areas.Of<Area>().First().Lines.Of<Line>().First();
        var all = products.Entries().ToList();
        for (var i = 0; i < all.Count; i++)
        {
            m.File.Import(products.Archive, all[i].Id);
            // Only the chosen one comes, not all of the file.
            Assert.Equal(i + 1, new[] { "A", "B", "C" }.Count(k => m.File.Archive.Has($"{ProgramId(k).Split('_')[0]}/{ProgramId(k)}.xml")));
            m.Project.DefaultInstallation.AllDevices.Add(line, (CatalogItem)m.Find(all[i].Id)!, 1, Knx.Ets.Common.Types.Strategies.AddressAllocations.FirstFree);
        }
        Check(m);
        var path = Path.GetTempFileName();
        try
        {
            m.File.Save(path);
            using var again = KnxProject.Open(path);
            Check(new(again) { Language = new(language) });
        }
        finally { File.Delete(path); }

        void Check(Model m)
        {
            var devices = m.Project.DefaultInstallation.AllDevices.Of<Device>().Where(d => d.Product.OrderNumber is "A" or "B" or "C").OrderBy(d => d.Product.OrderNumber).ToList();
            Assert.Equal(names, devices.Select(d => d.Product.Text));
            Assert.Equal(names, all.Select(e => ((CatalogItem)m.Find(e.Id)!).Name));
            // The catalog of the project has them all in one file now.
            var own = new ProductDatabase(m.File.Archive, new(language)).Entries().Where(e => e.OrderNumber is "A" or "B" or "C").OrderBy(e => e.OrderNumber).ToList();
            Assert.Equal(names, own.Select(e => e.Name));
            Assert.All(own, e => Assert.Equal([section], e.Sections));
            var channels = language.StartsWith("de", StringComparison.Ordinal) ? "Kanäle" : "Channels";
            Assert.All(devices, d => Assert.Equal(channels, d.ParameterInstanceRefs.FindByName("channels").Name));
            // A project does not grow by languages that nobody here reads.
            Assert.DoesNotContain("pl-PL", System.Text.Encoding.UTF8.GetString(m.File.Archive.Read($"{Maker}/{ProgramId("A")}.xml")!));
        }
    }

    /// <summary>The user may work in another language later, and English is there for everybody.</summary>
    [Fact]
    public void English_comes_into_a_project_of_a_German()
    {
        using var products = new ProductDatabase(KnxArchive.Open(Database()));
        var m = new Model(KnxProject.Open(Sample.Zip())) { Language = new("de-DE") };
        foreach (var e in products.Entries().ToList()) m.File.Import(products.Archive, e.Id);
        m.Language = new("en-US");
        Assert.Equal(["Switch", "Blind", "Push button"], products.Entries().Select(e => ((CatalogItem)m.Find(e.Id)!).Name));
    }
}

/// <summary>A copy of a project as it is at one moment, while the work goes on.</summary>
public sealed class SnapshotTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-snapshot-").FullName;
    private string At(string name) => Path.Combine(_folder, name);
    public void Dispose() => Directory.Delete(_folder, true);

    private static Dictionary<string, string> Contents(KnxArchive a) => a.Names.ToDictionary(n => n, n => Convert.ToHexString(a.Read(n)!), StringComparer.Ordinal);
    private static GroupAddress First(Model m) => (GroupAddress)m.Project.DefaultInstallation.AllGroupAddresses[(ushort)1];

    [Theory, InlineData(null), InlineData("secret")]
    public void It_has_what_was_there_and_nothing_that_came_later(string? password)
    {
        var path = At("house.knxproj");
        using (var made = KnxProject.Open(Sample.Zip())) { made.Password = password; made.Save(path); }
        var file = KnxProject.Open(path, password);
        var m = new Model(file);
        Assert.False(file.IsChanged);
        file.Archive.Snapshot()(At("same.knxproj"));
        using (var same = KnxArchive.Open(At("same.knxproj"), password)) Assert.Equal(Contents(file.Archive), Contents(same));

        // A new password is a change as well, so that file was saved without the signature.
        var signed = password == null;
        First(m).Name = "Before";
        Assert.Equal(signed, file.LosesSignature);
        var (changes, snapshot) = (file.Changes, file.Archive.Snapshot());
        First(m).Name = "After";
        Assert.True(file.Changes > changes);
        file.Archive.Delete("M-00FA/Catalog.xml");
        snapshot(At("copy.knxproj"));
        // The project itself does not notice.
        Assert.Equal((true, signed), (file.IsChanged, file.LosesSignature));
        Assert.Equal("After", First(m).Name);
        Assert.Equal([At("copy.knxproj"), path, At("same.knxproj")], Directory.GetFiles(_folder).Order(StringComparer.Ordinal));

        if (password != null) Assert.Throws<PasswordException>(() => KnxProject.Recover(At("copy.knxproj"), path));
        using var again = KnxProject.Recover(At("copy.knxproj"), path, password);
        Assert.Equal((path, true, signed), (again.Path, again.IsChanged, again.LosesSignature));
        Assert.Equal("Before", First(new(again)).Name);
        Assert.True(again.Archive.Has("M-00FA/Catalog.xml"));

        // It is saved like any other, with its password and without the signature.
        again.Save(path);
        Assert.False(again.IsChanged || again.LosesSignature);
        if (password != null) Assert.Throws<PasswordException>(() => KnxProject.Open(path));
        using var saved = KnxProject.Open(path, password);
        Assert.Equal("Before", First(new(saved)).Name);
    }

    [Fact]
    public void A_copy_with_a_first_password_knows_that_the_file_has_none()
    {
        var path = At("house.knxproj");
        using var file = KnxProject.Open(Sample.Zip());
        file.Save(path);
        file.Password = "first";
        file.Archive.Snapshot()(At("copy.knxproj"));
        using var again = KnxProject.Recover(At("copy.knxproj"), path, "first");
        Assert.Equal(("first", null), (again.Password, again.SavedPassword));
        again.Save(path);
        Assert.Equal("first", again.SavedPassword);
        using var next = KnxProject.Recover(At("copy.knxproj"), path, "first");
        Assert.Equal("first", next.SavedPassword);
    }

    [Fact]
    public void A_project_that_never_had_a_file_has_a_copy_too()
    {
        using var master = KnxArchive.Open(Sample.Zip());
        using var made = KnxProject.Create("My house", master.Read("knx_master.xml")!);
        made.Archive.Snapshot()(At("copy.knxproj"));
        using var again = KnxProject.Recover(At("copy.knxproj"), null);
        Assert.Equal(("My house", null, true, false), (again.Name, again.Path, again.IsChanged, again.LosesSignature));
        Assert.Equal(Contents(made.Archive), Contents(again.Archive));
    }
}
