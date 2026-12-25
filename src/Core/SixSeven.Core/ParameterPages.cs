using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>A page of the parameters of a device: a channel or a block, with further pages below it.</summary>
public sealed record ParameterPage(string Id, string Title, bool IsChannel)
{
    /// <summary>The name of the text that the manufacturer has for it, see <see cref="ParameterHelp"/>.</summary>
    public string? Help { get; init; }
    public List<ParameterPage> Pages { get; } = [];
    public List<PageItem> Items { get; } = [];
    public IEnumerable<ParameterPage> All => Pages.SelectMany(p => p.All).Prepend(this);
}

/// <summary>Something on a page.</summary>
/// <param name="Row">Its place in a table, from 1 on.</param>
public abstract record PageItem(int Indent, int Row, int Column)
{
    /// <summary>The name of the text that the manufacturer has for it.</summary>
    public string? Help { get; init; }
}
/// <summary>A parameter with its value as the file has it.</summary>
public sealed record ParameterItem(string Reference, string Label, string Unit, ValueFormat Format, string Value, bool IsReadOnly, bool IsDefault, int Indent, int Row, int Column) : PageItem(Indent, Row, Column);
public enum TextKind { Plain, Headline, Information, Error, Ruler }
public sealed record TextItem(string Text, TextKind Kind, int Indent, int Row, int Column) : PageItem(Indent, Row, Column);
public sealed record ButtonItem(string Text, ViewNode Node, int Indent, int Row, int Column) : PageItem(Indent, Row, Column);
/// <param name="File">The file of the archive with the picture.</param>
public sealed record PictureItem(string File, int Indent, int Row, int Column) : PageItem(Indent, Row, Column);
public sealed record TableItem(IReadOnlyList<string> Columns, IReadOnlyList<string> Rows, IReadOnlyList<PageItem> Items, int Indent, int Row, int Column) : PageItem(Indent, Row, Column)
{
    /// <summary>The parts of the width that the columns have, in percent. Zero where the program does not say it.</summary>
    public IReadOnlyList<double> Widths { get; init; } = [];
}

/// <summary>Makes the pages that the user sees from what the dynamic part shows.</summary>
public sealed partial class ParameterPages(KnxProject file, XElement device, ProgramPart program, DeviceValues values)
{
    private readonly Dictionary<string, XElement> _modules = (device.Element(file.Ns + "ModuleInstances")?.Elements() ?? []).GroupBy(e => program.Full((string?)e.Attribute("Id") ?? "")).ToDictionary(g => g.Key, g => g.First());

    public IReadOnlyList<ParameterPage> Build(Shown shown)
    {
        var top = new ParameterPage("", "", false);
        if (shown.Root is { } root) Fill(top, root, 0);
        // Parameters that are in no block at all.
        if (top.Items.Count > 0)
        {
            var general = new ParameterPage("", "General", false);
            general.Items.AddRange(top.Items);
            top.Pages.Insert(0, general);
        }
        return top.Pages;
    }

    private string TitleOf(ViewNode n)
    {
        var text = file.Text(n.Renamed, "Text") ?? program.Texts.Read(n.Element, "Text");
        if (string.IsNullOrEmpty(text) && In(n, "ParamRefId") is { } p) text = Label(p);
        text = Expand(text ?? "", n.Scope, In(n, "TextParameterRefId"));
        return text.Length > 0 ? text : n.Read("Name") ?? "";
    }

    private static string? In(ViewNode n, string attribute) => n.Read(attribute) is { Length: > 0 } id ? n.Scope?.In(id) ?? id : null;
    private string Label(string reference) => program.Texts.Read(program.Dynamic.Reference(reference), "Text") ?? program.Texts.Read(program.Dynamic.Parameter(reference), "Text") ?? "";

    /// <summary>Fills the gaps of a text: {{0:Channel A}} with the value of a parameter, {{Number}} with an argument of the module.</summary>
    public string Expand(string text, ModuleScope? scope, string? parameter) => !text.Contains("{{", StringComparison.Ordinal) ? text : Gaps().Replace(text, m =>
    {
        var (name, otherwise) = (m.Groups[1].Value, m.Groups[2].Value.Trim());
        if (parameter != null && name == "0")
            return program.Dynamic.Knows(parameter) && program.Format(parameter).Show(program.Dynamic.Value(parameter, values)) is { Length: > 0 } v ? v : otherwise;
        for (var s = scope; s != null; s = s.Outer) if (Argument(s.Name, name) is { } a) return a;
        return otherwise;
    });

    internal static string WithoutGaps(string text) => text.Contains("{{", StringComparison.Ordinal) ? Gaps().Replace(text, m => m.Groups[2].Value.Trim()) : text;

    [GeneratedRegex(@"\{\{\s*(\w+)\s*(?::([^}]*))?\}\}")] private static partial Regex Gaps();

    /// <summary>The value of an argument of an instance of a module, by its name.</summary>
    public string? Argument(string module, string name)
    {
        if (!_modules.TryGetValue(module, out var instance)) return null;
        foreach (var a in instance.Descendants().Where(e => e.Name.LocalName == "Argument"))
            if (file.FindProduct(program.Full((string?)a.Attribute("RefId") ?? "")) is { } made && (string?)made.Attribute("Name") == name) return (string?)a.Attribute("Value");
        return null;
    }

    private void Fill(ParameterPage page, ViewNode at, int indent)
    {
        foreach (var n in at.Children)
        {
            if (n.Read("Access") == "None") continue;
            if (n.Kind == "Channel" || n.Kind == "ParameterBlock" && !n.Is("Inline"))
            {
                var below = new ParameterPage(n.Id, TitleOf(n), n.Kind == "Channel") { Help = HelpOf(n) };
                Fill(below, n, 0);
                // A page without anything on it is not offered.
                if (below.Pages.Count > 0 || below.Items.Count > 0) page.Pages.Add(below);
            }
            // What has no text and shows nothing itself, like the block of channels that are independent.
            else if (n.Kind is "ChannelIndependentBlock" or "Dynamic" or "Repeat" or "Module" or "SubModule") Fill(page, n, indent);
            else if (Item(page, n, indent) is { } item) page.Items.Add(item with { Help = HelpOf(n) });
        }
    }

    private static string? HelpOf(ViewNode n) => n.Read("HelpContext") is { Length: > 0 } h ? h : null;

    private PageItem? Item(ParameterPage page, ViewNode n, int outer)
    {
        var indent = outer + (int.TryParse(n.Read("IndentLevel"), CultureInfo.InvariantCulture, out var i) ? i : 0);
        var (row, column) = n.Read("Cell")?.Split(',') is [var r, var c] && int.TryParse(r, out var x) && int.TryParse(c, out var y) ? (x, y) : (0, 0);
        switch (n.Kind)
        {
            case "ParameterRefRef":
                var access = program.Access(n.Id);
                if (access == "None" || !program.Dynamic.Knows(n.Id)) return null;
                var reference = program.Dynamic.Reference(n.Id);
                var format = program.Format(n.Id);
                if (format.Kind == ValueKind.Picture) return Picture(format.Picture) is { } f ? new PictureItem(f, indent, row, column) : null;
                var label = Expand(Label(n.Id), n.Scope, (string?)reference?.Attribute("TextParameterRefId") is { } t ? n.Scope?.In(t) ?? t : null);
                if (format.Kind is ValueKind.None) return label.Length == 0 ? null : new TextItem(label, TextKind.Plain, indent, row, column);
                var value = program.Dynamic.Value(n.Id, values);
                return new ParameterItem(n.Id, label, program.SuffixOf(n.Id), format, value,
                    access == "Read" || format.Kind == ValueKind.Unknown, program.IsSame(n.Id, value, program.Dynamic.Default(n.Id, values)), indent, row, column);
            case "ParameterSeparator":
                var text = TitleOf(n);
                var kind = n.Read("UIHint") switch { "Headline" => TextKind.Headline, "Information" => TextKind.Information, "Error" => TextKind.Error, "HorizontalRuler" => TextKind.Ruler, _ => text.Trim('-', '_', '=', ' ').Length == 0 && text.Length > 0 ? TextKind.Ruler : TextKind.Plain };
                return new TextItem(kind == TextKind.Ruler ? "" : text, kind, indent, row, column);
            case "Button": return new ButtonItem(TitleOf(n), n, indent, row, column);
            case "ParameterBlock":
                var inner = new ParameterPage(n.Id, "", false);
                Fill(inner, n, 0);
                page.Pages.AddRange(inner.Pages);
                if (inner.Items.Count == 0) return null;
                if (n.Read("Layout") is not ("Table" or "Grid"))
                {
                    foreach (var e in inner.Items) page.Items.Add(e with { Indent = e.Indent + indent });
                    return null;
                }
                List<string> Heads(string name) => [.. n.Element.Elements().Where(e => e.Name.LocalName == name).Elements().Select(e => Expand(program.Texts.Read(e, "Text") ?? "", n.Scope, null))];
                return new TableItem(Heads("Columns"), Heads("Rows"), inner.Items, indent, row, column)
                {
                    Widths = [.. n.Element.Elements().Where(e => e.Name.LocalName == "Columns").Elements().Select(e => double.TryParse(((string?)e.Attribute("Width"))?.TrimEnd('%', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && w > 0 ? w : 0)],
                };
            default: return null;
        }
    }

    private string? Picture(string? id) => file.FileOfBaggage(id);
}
