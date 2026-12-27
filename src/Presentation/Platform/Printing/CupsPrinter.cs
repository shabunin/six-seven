using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Portable.Printing;

/// <summary>A printer of Linux or macOS. Both print with CUPS, and its own programs speak to it.</summary>
public sealed partial class CupsPrinter(string name) : Printer(name)
{
    private readonly Lazy<Dictionary<string, string[]>> _options = new(() => Options(Run("lpoptions", "-p", name, "-l") ?? ""));
    private readonly Lazy<string> _about = new(() => Run("lpstat", "-l", "-p", name) ?? "");
    private IReadOnlyList<Paper>? _papers;
    private Paper? _usual;

    public override string Driver => "CUPS";
    public override string Port => "CUPS";
    public override string Comment => AboutOf("Description");
    public override string Location => AboutOf("Location");
    private string AboutOf(string what) => Regex.Match(_about.Value, $@"^\s*{what}: *(.*)$", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value.Trim() : "";

    public override IReadOnlyList<Paper> Papers { get { Sort(); return _papers!; } }
    public override Paper Usual { get { Sort(); return _usual ?? base.Usual; } }

    private void Sort()
    {
        if (_papers != null) return;
        var all = _options.Value.GetValueOrDefault("PageSize") ?? _options.Value.GetValueOrDefault("media") ?? [];
        (_papers, _usual) = PapersOf(all);
    }

    /// <summary>The papers that a printer names, and the one with a star, which is its usual one.</summary>
    public static (IReadOnlyList<Paper>, Paper?) PapersOf(string[] all)
    {
        var found = new List<Paper>();
        Paper? usual = null;
        foreach (var o in all)
        {
            var key = o.TrimStart('*');
            // The same paper without an edge, or from another tray, is no other paper.
            if (key.Contains("Custom", StringComparison.Ordinal) || PaperOf(key.Split('.')[0], (short)(512 + found.Count)) is not { } p) continue;
            if (found.FirstOrDefault(f => f.Width == p.Width && f.Height == p.Height) is { } same) p = same;
            else found.Add(p = p with { Key = key });
            if (o[0] == '*') usual = p;
        }
        return (found.Count > 0 ? found : Paper.Known, usual);
    }

    private static Paper? PaperOf(string key, short number)
    {
        // Names like A4 or Letter, iso_a4_210x297mm, or just 210x297mm.
        var name = key;
        if (Size().Match(key) is { Success: true } m)
        {
            var unit = m.Groups[3].Value == "in" ? 254 : m.Groups[3].Value == "mm" ? 10 : 254 / 72.0;
            var (w, h) = ((int)Math.Round(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * unit), (int)Math.Round(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * unit));
            if (w <= 0 || h <= 0 || w > 30000 || h > 30000) return null;
            return Paper.Of(Paper.Known, w, h) ?? new(number, key[..m.Index].Trim('_', ' ') is { Length: > 0 } n ? n : key, Math.Min(w, h), Math.Max(w, h));
        }
        name = key.ToUpperInvariant() switch { "ENVDL" => "Envelope DL", "ENVC5" => "Envelope C5", "ENV10" => "Envelope #10", "B5" => "B5 (JIS)", "B4" => "B4 (JIS)", "LEDGER" => "Tabloid", _ => key };
        return Paper.Known.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)x(\d+(?:\.\d+)?)(mm|in|)$")]
    private static partial Regex Size();

    public override bool HasColor => _options.Value.GetValueOrDefault("ColorModel") is not { } all || all.Any(o => !o.Contains("Gray", StringComparison.OrdinalIgnoreCase) && !o.Contains("Black", StringComparison.OrdinalIgnoreCase));
    public override bool HasTwoSides => (_options.Value.GetValueOrDefault("Duplex") ?? _options.Value.GetValueOrDefault("sides")) is { Length: > 1 };
    public override int MostCopies => 999;
    public override (int, int, int, int) Edge => (42, 42, 42, 42);

    /// <summary>Lines like "PageSize/Media Size: *A4 Letter Legal".</summary>
    public static Dictionary<string, string[]> Options(string said)
    {
        var all = new Dictionary<string, string[]>();
        foreach (var line in said.Split('\n'))
            if (line.IndexOf(':') is > 0 and var at)
                all[line[..at].Split('/')[0].Trim()] = line[(at + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return all;
    }

    /// <summary>What the program lp is told.</summary>
    public static List<string> Arguments(string printer, PrintWork work, string file)
    {
        var all = new List<string> { "-d", printer, "-t", work.Name, "-n", $"{Math.Max(1, work.Copies)}" };
        void Say(string option) { all.Add("-o"); all.Add(option); }
        if (work.Paper is { } p) Say($"media={(p.Key.Length > 0 ? p.Key : p.Number < 256 ? p.Name.Replace("Envelope ", "Env").Replace(" (JIS)", "").Replace("#", "") : $"Custom.{p.Width / 10}x{p.Height / 10}mm")}");
        if (work.Copies > 1) Say(work.IsCollated ? "collate=true" : "collate=false");
        Say(work.Sides switch { Sides.LongEdge => "sides=two-sided-long-edge", Sides.ShortEdge => "sides=two-sided-short-edge", _ => "sides=one-sided" });
        if (work.IsGrey) Say("print-color-mode=monochrome");
        all.Add("--");
        all.Add(file);
        return all;
    }

    public override int? Print(PrintWork work)
    {
        if (work.File != null) return new PdfPrinter().Print(work);
        var file = Path.Combine(Path.GetTempPath(), $"print-{Guid.NewGuid():N}.pdf");
        try
        {
            using (var to = File.Create(file)) work.WritePdf(to);
            return Send(Arguments(Name, work, file));
        }
        finally { File.Delete(file); }
    }

    public override int PrintFile(string path, string name) => Send(["-d", Name, "-t", name, "--", path]);

    private int Send(List<string> arguments)
    {
        // It has a copy of the file when it answers: "request id is Printer-12 (1 file(s))".
        var said = Run("lp", [.. arguments]) ?? throw new PrinterException($"The print job could not be sent to {Name}.");
        return Regex.Match(said, @"-(\d+) \(") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }

    public static IReadOnlyList<Printer> All(out string? usual)
    {
        usual = Run("lpstat", "-d") is { } d && d.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at ? d[(at + 2)..].Trim() : null;
        return [.. (Run("lpstat", "-e") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => new CupsPrinter(n))];
    }

    /// <summary>What a program says, or null when it is not there, does not come to an end, or is not content.</summary>
    private static string? Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        start.Environment["LC_ALL"] = "C";
        foreach (var a in arguments) start.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(start)!;
            p.StandardInput.Close();
            var said = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (p.WaitForExit(10_000)) return p.ExitCode == 0 ? said.Result : null;
            p.Kill(true);
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
    }
}
