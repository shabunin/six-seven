using SkiaSharp;

namespace Portable.Printing;

public enum Sides { One, LongEdge, ShortEdge }

/// <summary>One side of a sheet as it comes out: what is on it, and its size with 96 units to the inch.</summary>
public sealed record Sheet(SKPicture Picture, double Width, double Height);

/// <summary>What is to be printed, and how.</summary>
public sealed class PrintWork(string name)
{
    public string Name { get; } = name;
    public List<Sheet> Sheets { get; } = [];
    public Paper? Paper { get; set; }
    public bool IsLandscape { get; set; }
    public int Copies { get; set; } = 1;
    public bool IsCollated { get; set; } = true;
    public Sides Sides { get; set; }
    public bool IsGrey { get; set; }
    /// <summary>Where it goes instead of to paper.</summary>
    public string? File { get; set; }

    /// <summary>It as a document: letters stay letters in it, and shapes are shapes.</summary>
    public void WritePdf(Stream to)
    {
        using var all = new SKManagedWStream(to);
        using var document = SKDocument.CreatePdf(all, new SKDocumentPdfMetadata { Title = Name, RasterDpi = 300, EncodingQuality = 90, Creation = DateTime.Now, Producer = "Skia" });
        const float points = 72f / 96;
        foreach (var s in Sheets)
        {
            var canvas = document.BeginPage((float)s.Width * points, (float)s.Height * points);
            canvas.Scale(points);
            canvas.DrawPicture(s.Picture);
            document.EndPage();
        }
        document.Close();
    }
}

/// <summary>It could not be printed.</summary>
public sealed class PrinterException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Something that prints. All the sizes are in tenths of a millimetre.</summary>
public abstract class Printer(string name)
{
    public string Name { get; } = name;
    public virtual string Driver => "Portable";
    public virtual string Port => "";
    public virtual string Comment => "";
    public virtual string Location => "";
    public virtual IReadOnlyList<Paper> Papers => Paper.Known;
    /// <summary>The paper it takes when nobody says anything.</summary>
    public virtual Paper Usual => (Papers.FirstOrDefault(p => p.Number == (System.Globalization.RegionInfo.CurrentRegion.IsMetric ? 9 : 1)) ?? Papers.FirstOrDefault())!;
    public virtual bool HasColor => true;
    public virtual bool HasTwoSides => false;
    public virtual int MostCopies => 1;
    public virtual int Resolution => 600;
    /// <summary>The edge that it cannot print on: from the left, the top, the right and the bottom.</summary>
    public virtual (int Left, int Top, int Right, int Bottom) Edge => (0, 0, 0, 0);

    /// <summary>What has to be asked before anything is drawn for it. False when the user has changed their mind.</summary>
    public virtual bool Prepare(PrintWork work) => true;
    /// <summary>The number that the system has given it, or 0. Null when the user has changed their mind.</summary>
    public abstract int? Print(PrintWork work);
    /// <summary>Gives it a document that is made already.</summary>
    public virtual int PrintFile(string path, string name) => throw new PrinterException($"{Name} takes no documents of others.");
}

/// <summary>All that prints here. There is always one at least: a file.</summary>
public static class Printers
{
    /// <summary>Tests put theirs here. With none of it, or with SIXSEVEN_PRINTERS=file, nothing is ever put on paper.</summary>
    public static Func<IReadOnlyList<Printer>>? Source { get; set; }

    private static readonly Lock One = new();
    private static (IReadOnlyList<Printer> All, string? Default, long Since)? _known;

    private static (IReadOnlyList<Printer> All, string? Default) Know()
    {
        if (Source is { } own) return (own(), null);
        lock (One)
        {
            // Asking takes a while, and nobody plugs a printer in every second.
            if (_known is not { } k || Environment.TickCount64 - k.Since > 30_000) _known = k = (Look(out var usual), usual, Environment.TickCount64);
            return (k.All, k.Default);
        }
    }

    private static IReadOnlyList<Printer> Look(out string? usual)
    {
        usual = null;
        Printer[] file = [new PdfPrinter()];
        if (Environment.GetEnvironmentVariable("SIXSEVEN_PRINTERS") == "file") return file;
        try { return [.. OperatingSystem.IsWindows() ? WindowsPrinter.All(out usual) : CupsPrinter.All(out usual), .. file]; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException) { return file; }
    }

    /// <summary>For a while this thread is to see some of them only, because a part of Windows will print.</summary>
    [ThreadStatic] public static Func<Printer, bool>? Only;

    /// <summary>Whoever works on a stage has only the file: paper is for the user.</summary>
    private static readonly IReadOnlyList<Printer> Apart = [new PdfPrinter()];

    public static IReadOnlyList<Printer> All => Windows.Desktop.Apart != null ? Apart : Only is { } only && Know().All.Where(only).ToList() is { Count: > 0 } some ? some : Know().All;
    /// <summary>The one that the user has chosen in the system, or else the file.</summary>
    public static Printer Default => All is var all && Know().Default is { } name && all.FirstOrDefault(p => p.Name == name) is { } p ? p : all[^1];
    public static Printer? Find(string name) => All.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Writes a PDF and asks where to.</summary>
public sealed class PdfPrinter() : Printer("PDF file")
{
    public override string Port => "FILE:";
    public override string Comment => "Writes a file instead of printing";

    public override bool Prepare(PrintWork work)
    {
        if (work.File != null) return true;
        var name = string.Join('_', work.Name.Split([.. "\\/:*?\"<>|", .. Enumerable.Range(0, 32).Select(i => (char)i)])).Trim();
        work.File = Ask(new("Print to a file", Save: true, Name: name.Length == 0 ? "print" : name[..Math.Min(name.Length, 100)], Extension: "pdf", Filters: [("PDF", ["*.pdf"])], Filter: 1));
        return work.File != null;
    }

    public override int? Print(PrintWork work)
    {
        if (!Prepare(work)) return null;
        try
        {
            using var to = File.Create(work.File!);
            work.WritePdf(to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PrinterException(e.Message, e); }
        return 0;
    }

    private static string? Ask(Windows.Pick what)
    {
        var owner = Windows.Window.Active;
        return (Windows.Host.Current.Pick(owner, what) ?? Windows.Host.PickAbove?.Invoke(owner, what)) is [var path, ..] ? path : null;
    }

    public override int PrintFile(string path, string name)
    {
        if (Ask(new("Print to a file", Save: true, Name: name, Extension: "pdf", Filters: [("PDF", ["*.pdf"])], Filter: 1)) is { } to) File.Copy(path, to, true);
        return 0;
    }
}
