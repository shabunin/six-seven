using System.IO.Compression;
using System.Text;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What a manufacturer says about parameters: packed texts that the program names.</summary>
public class ParameterHelpTests
{
    private static byte[] Pack(Encoding? names, params (string Name, byte[] Text)[] files)
    {
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true, names))
            foreach (var (name, text) in files)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(text);
            }
        return to.ToArray();
    }

    private static byte[] Utf8(string text) => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)];

    [Fact]
    public void Names_may_be_those_of_DOS_and_texts_of_old_Windows()
    {
        var h = new ParameterHelp(Pack(CodePagesEncodingProvider.Instance.GetEncoding(437), ("Verzögerung.txt", Utf8("Wait\r\n")), ("sub/old.TXT", [0x47, 0xFC, 0x74]), ("picture.png", [1, 2])));
        Assert.Equal(2, h.Count);
        Assert.Equal("Wait", h.Find("verzögerung"));
        // The same letter, made of two signs.
        Assert.Equal("Wait", h.Find("Verzögerung"));
        Assert.Equal("Güt", h.Find("old"));
        Assert.Null(h.Find("nothing"));
        Assert.Null(h.Find(null));
    }

    [Fact]
    public void Names_in_unicode_are_read_as_well() =>
        Assert.Equal("a", new ParameterHelp(Pack(null, ("Сцена.txt", Utf8("a")))).Find("Сцена"));

    private static KnxProject Make(byte[] help, string languages = "")
    {
        var body = Sample.Program
            .Replace("<ApplicationProgram ", "<ApplicationProgram ContextHelpFile=\"M-00FA_BG--Help.5Fen.2Ezip\" ", StringComparison.Ordinal)
            .Replace("<ParameterBlock ", "<ParameterBlock HelpContext=\"Page\" ", StringComparison.Ordinal)
            .Replace("<ParameterRefRef ", "<ParameterRefRef HelpContext=\"Mode\" ", StringComparison.Ordinal)
            .Replace("</ApplicationPrograms></Manufacturer>", "</ApplicationPrograms>" + languages + "</Manufacturer>", StringComparison.Ordinal);
        var p = KnxProject.Open(Sample.Zip(body: body));
        p.Language = new("en-US");
        string Baggage(string name) => $"""<Baggage TargetPath="" Name="Help_{name}.zip" Id="M-00FA_BG--Help.5F{name}.2Ezip"><FileInfo TimeInfo="2026-01-02T03:04:05Z" /></Baggage>""";
        p.Archive.Write("M-00FA/Baggages.xml", Encoding.UTF8.GetBytes($"""<KNX xmlns="{Sample.Ns}"><ManufacturerData><Manufacturer RefId="M-00FA"><Baggages>{Baggage("en")}{Baggage("de")}</Baggages></Manufacturer></ManufacturerData></KNX>"""));
        p.Archive.Write("M-00FA/Baggages/Help_en.zip", help);
        return p;
    }

    private static ProgramPart ProgramOf(KnxProject p) => p.Program("M-00FA_A-0001-10-ABCD")!;

    [Fact]
    public void Pages_and_parameters_name_their_texts()
    {
        var p = Make(Pack(null, ("Page.txt", Utf8("About the page")), ("Mode.txt", Utf8("About *the* mode"))));
        var help = p.HelpFor(ProgramOf(p))!;
        Assert.Same(help, p.HelpFor(ProgramOf(p)));
        var device = p.Data.Descendants().First(e => e.Name.LocalName == "DeviceInstance");
        var pages = p.Configuration(device)!.Pages().SelectMany(g => g.All).ToList();
        Assert.Contains(pages, g => help.Find(g.Help) == "About the page");
        Assert.Contains(pages.SelectMany(g => g.Items), i => i is ParameterItem && help.Find(i.Help) == "About *the* mode");
    }

    [Fact]
    public void The_file_is_taken_in_the_language_of_the_user()
    {
        var p = Make(Pack(null, ("Mode.txt", Utf8("English"))), """
            <Languages><Language Identifier="de-DE"><TranslationUnit RefId="M-00FA_A-0001-10-ABCD"><TranslationElement RefId="M-00FA_A-0001-10-ABCD"><Translation AttributeName="ContextHelpFile" Text="M-00FA_BG--Help.5Fde.2Ezip" /></TranslationElement></TranslationUnit></Language></Languages>
            """);
        p.Archive.Write("M-00FA/Baggages/Help_de.zip", Pack(null, ("Mode.txt", Utf8("Deutsch"))));
        Assert.Equal("English", p.HelpFor(ProgramOf(p))!.Find("Mode"));
        p.Language = new("de-DE");
        Assert.Equal("Deutsch", p.HelpFor(ProgramOf(p))!.Find("Mode"));
    }

    [Fact]
    public void A_damaged_file_is_no_help()
    {
        var p = Make([1, 2, 3]);
        Assert.Null(p.HelpFor(ProgramOf(p)));
    }
}
