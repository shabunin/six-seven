using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A group address in a file. What the file does not tell is null.</summary>
internal sealed record FileGroup(int Address, string Name, string? Description = null, string? Type = null, bool? Central = null, bool? Unfiltered = null, SecurityMode? Security = null);

/// <summary>A main or middle group in a file, or a free range.</summary>
internal sealed record FileRange(int Start, int End, string Name, string? Description = null);

/// <summary>Files with group addresses: XML as KNX tools exchange it, and tables (CSV) with one or three columns for names and addresses.</summary>
internal sealed partial class GroupFile
{
    private static readonly XNamespace Ns = "http://knx.org/xml/ga-export/01";

    public List<FileGroup> Groups { get; } = [];
    public List<FileRange> Ranges { get; } = [];
    /// <summary>What could not be read, with the place in the file.</summary>
    public List<string> Problems { get; } = [];

    // ------------------------------------------------------------ writing

    public static GroupFile Of(Installation i)
    {
        var file = new GroupFile();
        foreach (var r in i.AllGroupRanges.Of<GroupRange>()) file.Ranges.Add(new(r.RangeStart, r.RangeEnd, r.Name, r.Description));
        foreach (var g in i.AllGroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address))
            file.Groups.Add(new(g.Address, g.Name, g.Description, g.DatapointTypeObject?.Id, g.Central, g.Unfiltered, g.SecurityMode));
        return file;
    }

    public void Save(string path, GroupAddressStyle style)
    {
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) SaveTable(path, style);
        else SaveXml(path, style);
    }

    private void SaveXml(string path, GroupAddressStyle style)
    {
        var root = new XElement(Ns + "GroupAddress-Export");
        var open = new Stack<(FileRange Range, XElement Element)>();
        static XAttribute? Some(string name, string? value) => string.IsNullOrEmpty(value) ? null : new(name, value);
        XElement Inside(int start, int end)
        {
            while (open.Count > 0 && (open.Peek().Range.Start > start || open.Peek().Range.End < end)) open.Pop();
            return open.Count > 0 ? open.Peek().Element : root;
        }
        // The outer range comes before the inner one, and both before what is in them.
        foreach (var item in Ranges.Select(r => (r.Start, r.End, Item: (object)r)).Concat(Groups.Select(g => (Start: g.Address, End: g.Address, Item: (object)g))).OrderBy(x => x.Start).ThenByDescending(x => x.End).ThenBy(x => x.Item is FileGroup))
        {
            var into = Inside(item.Start, item.End);
            if (item.Item is FileRange r)
            {
                var e = new XElement(Ns + "GroupRange", new XAttribute("Name", r.Name), new XAttribute("RangeStart", r.Start), new XAttribute("RangeEnd", r.End), Some("Description", r.Description));
                into.Add(e);
                open.Push((r, e));
            }
            else if (item.Item is FileGroup g)
                into.Add(new XElement(Ns + "GroupAddress", new XAttribute("Name", g.Name), new XAttribute("Address", Workbench.Style(style, g.Address)), Some("Description", g.Description),
                    g.Central == true ? new XAttribute("Central", "true") : null, g.Unfiltered == true ? new XAttribute("Unfiltered", "true") : null, Some("DPTs", g.Type),
                    g.Security is { } s and not SecurityMode.Auto ? new XAttribute("Security", s) : null));
        }
        using var w = XmlWriter.Create(path, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
        root.Save(w);
    }

    private void SaveTable(string path, GroupAddressStyle style)
    {
        var text = new StringBuilder();
        void Row(params string?[] cells) => text.AppendJoin(';', cells.Select(c => $"\"{(c ?? "").Replace("\"", "\"\"", StringComparison.Ordinal)}\"")).Append("\r\n");
        Row("Group name", "Address", "Central", "Unfiltered", "Description", "DatapointType", "Security");
        // Free ranges have no form of address that a table could hold.
        var rows = Ranges.Where(_ => style != GroupAddressStyle.Free).Select(r => (r.Start, r.End, Item: (object)r)).Concat(Groups.Select(g => (Start: g.Address, End: g.Address, Item: (object)g)));
        foreach (var (start, end, item) in rows.OrderBy(x => x.Start).ThenByDescending(x => x.End).ThenBy(x => x.Item is FileGroup))
            if (item is FileRange r) Row(r.Name, style == GroupAddressStyle.TwoLevel ? $"{start >> 11}/-" : end - start > 255 ? $"{start >> 11}/-/-" : $"{start >> 11}/{start >> 8 & 7}/-", "", "", r.Description, "", "Auto");
            else if (item is FileGroup g) Row(g.Name, Workbench.Style(style, g.Address), g.Central == true ? "true" : "", g.Unfiltered == true ? "true" : "", g.Description, g.Type, $"{g.Security ?? SecurityMode.Auto}");
        // Older programs read tables in the letters of Windows only. Others are written when these do not do.
        byte[] bytes;
        try { bytes = Western(true).GetBytes(text.ToString()); }
        catch (EncoderFallbackException) { bytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())]; }
        File.WriteAllBytes(path, bytes);
    }

    private static Encoding Western(bool strict) => CodePagesEncodingProvider.Instance.GetEncoding(1252, strict ? EncoderFallback.ExceptionFallback : EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback)!;

    // ------------------------------------------------------------ reading

    /// <exception cref="InvalidDataException">There are no group addresses in the file.</exception>
    public static GroupFile Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var file = new GroupFile();
        if (path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) file.ReadXml(bytes);
        else file.ReadTable(TextOf(bytes));
        if (file.Groups.Count + file.Ranges.Count == 0) throw new InvalidDataException(file.Problems.Count > 0 ? $"No group address could be read. {file.Problems[0]}" : "There are no group addresses in this file.");
        return file;
    }

    private static string TextOf(byte[] bytes)
    {
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Western(false).GetString(bytes); }
    }

    private void ReadXml(byte[] bytes)
    {
        XDocument all;
        try
        {
            using var r = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            all = XDocument.Load(r, LoadOptions.SetLineInfo);
        }
        catch (XmlException e) { throw new InvalidDataException($"The file is no valid XML: {e.Message}", e); }
        if (all.Root?.Name.LocalName != "GroupAddress-Export") throw new InvalidDataException("This XML file is no export of group addresses.");
        foreach (var e in all.Root.Descendants())
        {
            var place = $"Line {((IXmlLineInfo)e).LineNumber}";
            string? Of(string name) => (string?)e.Attribute(name);
            if (e.Name.LocalName == "GroupAddress") Take(place, Of("Address") ?? "", Of("Name") ?? "", Of("Description"), Of("DPTs"), Of("Central"), Of("Unfiltered"), Of("Security"));
            else if (e.Name.LocalName == "GroupRange")
            {
                if (Number(Of("RangeStart")) is { } start && Number(Of("RangeEnd")) is { } end && start <= end) Ranges.Add(new(start, end, Of("Name") ?? "", Of("Description")));
                else Problems.Add($"{place}: a group range without its numbers.");
            }
        }
        static int? Number(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n < 65536 ? n : null;
    }

    [GeneratedRegex(@"^\s*\d{1,5}(\s*/\s*(\d{1,4}|-))?(\s*/\s*(\d{1,3}|-))?\s*$")]
    private static partial Regex AddressLike();
    [GeneratedRegex(@"^\s*DPS?T-\d+")]
    private static partial Regex TypeLike();

    private void ReadTable(string text)
    {
        var rows = Rows(text);
        if (rows.Count == 0) return;
        var head = rows[0].Cells.Select(c => c.Trim().ToLowerInvariant()).ToArray();
        int At(string name) => Array.IndexOf(head, name);
        var (main, middle, sub) = (Array.LastIndexOf(head, "main"), Array.LastIndexOf(head, "middle"), Array.LastIndexOf(head, "sub"));
        var address = At("address");
        // Three columns for the parts of the address, after one or three for the name.
        var isSplit = address < 0 && main > 0 && sub > main;
        // With words of another language the address is found by how it looks.
        if (address < 0 && !isSplit)
            address = Enumerable.Range(0, rows.Max(r => r.Cells.Count)).Where(c => rows.Any(r => c < r.Cells.Count && r.Cells[c].Contains('/') && AddressLike().IsMatch(r.Cells[c])))
                .OrderByDescending(c => rows.Count(r => c < r.Cells.Count && r.Cells[c].Contains('/') && AddressLike().IsMatch(r.Cells[c]))).Append(-1).First();
        if (address < 0 && !isSplit) throw new InvalidDataException("The table has no column with group addresses.");
        var names = isSplit ? main : address;
        foreach (var (line, cells) in rows)
        {
            string Of(int c) => c >= 0 && c < cells.Count ? cells[c].Trim() : "";
            var isHead = line == rows[0].Line && !(isSplit ? int.TryParse(Of(main), out _) : AddressLike().IsMatch(Of(address)));
            if (isHead) continue;
            var number = isSplit ? string.Join('/', new[] { Of(main), middle > main ? Of(middle) : null, Of(sub) }.OfType<string>().Select(p => p.Length == 0 ? "-" : p)) : Of(address);
            // The name stands in the column of its level. In the first forms the columns before are empty or say the names above again.
            var name = Enumerable.Range(0, names).Select(Of).LastOrDefault(c => c.Length > 0) ?? "";
            var parts = number.Split('/').Select(p => p.Trim()).ToArray();
            string Extra(string column) => At(column) is >= 0 and var c && c != address ? Of(c) : "";
            if (parts.Length > 1 && parts[^1] == "-")
            {
                if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var m) || m > 31) { Problems.Add($"Line {line}: “{number}” is no group."); continue; }
                if (parts[1] == "-") Ranges.Add(new(Math.Max(1, m << 11), (m << 11) + 2047, name, Extra("description")));
                else if (int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var k) && k < 8) Ranges.Add(new(Math.Max(1, m << 11 | k << 8), (m << 11 | k << 8) + 255, name, Extra("description")));
                else Problems.Add($"Line {line}: “{number}” is no group.");
                continue;
            }
            var type = At("datapointtype") >= 0 ? Extra("datapointtype") : cells.Skip(names + 1).FirstOrDefault(c => TypeLike().IsMatch(c));
            Take($"Line {line}", number, name, Extra("description"), type, Extra("central"), Extra("unfiltered"), Extra("security"));
        }
    }

    private void Take(string place, string address, string name, string? description, string? type, string? central, string? unfiltered, string? security)
    {
        int number;
        try { number = Workbench.ReadGroupAddress(address); }
        catch (ValueException e) { Problems.Add($"{place}: {e.Message}"); return; }
        static string? Some(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
        static bool? Is(string? s) => s?.Trim().ToLowerInvariant() switch { "true" or "1" or "yes" or "x" => true, "false" or "0" or "no" => false, _ => null };
        Groups.Add(new(number, name.Trim(), Some(description), Some(type?.Trim()), Is(central), Is(unfiltered), Enum.TryParse<SecurityMode>(security?.Trim(), true, out var s) && Enum.IsDefined(s) ? s : null));
    }

    /// <summary>The cells of a table. Text in quotes may hold the separator and new lines.</summary>
    private static List<(int Line, List<string> Cells)> Rows(string text)
    {
        // The separator is the one that comes most often in the first line, outside of quotes.
        var (counts, isQuoted) = (new Dictionary<char, int> { ['\t'] = 0, [';'] = 0, [','] = 0 }, false);
        foreach (var c in text)
        {
            if (c == '"') isQuoted = !isQuoted;
            else if (c == '\n' && !isQuoted) { if (counts.Values.Any(n => n > 0)) break; }
            else if (!isQuoted && counts.TryGetValue(c, out var n)) counts[c] = n + 1;
        }
        var by = counts.MaxBy(c => c.Value).Key;
        var rows = new List<(int, List<string>)>();
        var (cells, cell, line, first) = (new List<string>(), new StringBuilder(), 1, 1);
        isQuoted = false;
        void EndRow()
        {
            cells.Add(cell.ToString());
            cell.Clear();
            if (cells.Any(c => !string.IsNullOrWhiteSpace(c))) rows.Add((first, cells));
            cells = [];
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n') line++;
            if (isQuoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else isQuoted = false;
            }
            else if (c == '"' && cell.Length == 0) isQuoted = true;
            else if (c == by) { cells.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { EndRow(); first = line; }
            else if (c != '\r') cell.Append(c);
        }
        if (isQuoted) throw new InvalidDataException($"The table ends inside of a text in quotes, which begins near line {first}.");
        EndRow();
        return rows;
    }
}

/// <summary>What the import of an address would do.</summary>
internal enum GroupChange { New, Changed, Same, Refused }

/// <param name="What">For the user: what changes, or why it is refused.</param>
internal sealed record PlannedGroup(FileGroup Of, string Address, GroupChange Change, string What, DomObject? Type)
{
    public string Name => Of.Name;
    public string State => Change switch { GroupChange.New => "New", GroupChange.Changed => "Change", GroupChange.Same => "No change", _ => "Left out" };
}

/// <summary>Compares a file with a project, and brings it in as one step of the history. Nothing is ever deleted.</summary>
internal sealed class GroupImport
{
    private readonly GroupFile _file;
    private readonly Installation _into;
    private readonly ProjectWorkspace _model;

    public GroupImport(GroupFile file, Installation into)
    {
        (_file, _into, _model) = (file, into, into.Workspace());
        var (seen, have, style) = (new HashSet<int>(), into.GroupAddressesByNumber(), into.Parent.GroupAddressStyle);
        foreach (var f in file.Groups)
        {
            PlannedGroup Is(GroupChange change, string what, DomObject? type = null) => new(f, Workbench.Style(style, f.Address), change, what, type);
            if (!seen.Add(f.Address)) { Groups.Add(Is(GroupChange.Refused, "The address is in the file more than once. The first one counts.")); continue; }
            var type = f.Type == null ? null : TypeOf(f.Type);
            var note = f.Type != null && type == null ? $"The data type {f.Type} is not known" : null;
            if (!have.TryGetValue((ushort)f.Address, out var g)) { Groups.Add(Is(GroupChange.New, note ?? "", type)); continue; }
            var changes = new List<string>();
            if (f.Name.Length > 0 && f.Name != g.Name) changes.Add($"Name, now “{g.Name}”");
            if (f.Description != null && f.Description != g.Description) changes.Add("Description");
            if (type != null && type != g.DatapointTypeObject)
            {
                // The group objects set the size.
                if (g.IsConnected && SizeOf(type) != g.Connectors.Of<Connector>().First().Parent.ObjectSize) (type, note) = (null, $"The data type {f.Type} does not fit the linked objects");
                else changes.Add("Data type");
            }
            else type = null;
            if (f.Central is { } c && c != g.Central) changes.Add("Central");
            if (f.Unfiltered is { } u && u != g.Unfiltered) changes.Add("Passes couplers");
            if (f.Security is { } s && s != g.SecurityMode) changes.Add("Security");
            Groups.Add(Is(changes.Count > 0 ? GroupChange.Changed : note != null ? GroupChange.Refused : GroupChange.Same, string.Join(", ", note == null ? changes : [.. changes, note]), type));
        }
        foreach (var r in file.Ranges)
        {
            if (Find(r) is not { } there) HasNewRanges |= style == GroupAddressStyle.Free || IsWhole(r, 2048) || style == GroupAddressStyle.ThreeLevel && IsWhole(r, 256);
            else HasOldRanges |= r.Name.Length > 0 && r.Name != there.Name || !string.IsNullOrEmpty(r.Description) && r.Description != there.Description;
        }
    }

    public List<PlannedGroup> Groups { get; } = [];
    public IReadOnlyList<string> Problems => _file.Problems;
    /// <summary>The file has groups that the project does not have yet, or that have another name there.</summary>
    public bool HasNewRanges { get; }
    public bool HasOldRanges { get; }
    public int Count(GroupChange of) => Groups.Count(g => g.Change == of);

    private static ObjectSize? SizeOf(DomObject type) => type switch { DatapointType t => t.ObjectSize, DatapointSubtype s => s.Parent.ObjectSize, _ => null };

    /// <summary>The first type of a list that the project knows: DPST-1-1, DPT-1, 1.001.</summary>
    private DomObject? TypeOf(string text)
    {
        foreach (var one in text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = one.Split('.');
            var id = parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var m) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? $"DPST-{m}-{s}" : one;
            if (_model.Find(id) is DomObject found and (DatapointType or DatapointSubtype)) return found;
        }
        return null;
    }

    /// <param name="changes">Also changes what is there already: addresses, and the names of groups.</param>
    /// <returns>What was made or changed.</returns>
    public IReadOnlyList<DomObject> Do(bool changes) => _model.Edit("Import group addresses", () =>
    {
        foreach (var r in _file.Ranges.OrderBy(r => r.Start).ThenByDescending(r => r.End)) Put(r, changes);
        var done = new List<DomObject>();
        // To look through the whole project again for each of them would take the longer the more there are.
        var have = new Dictionary<ushort, GroupAddress>(_into.GroupAddressesByNumber());
        GroupRange? last = null;
        GroupRange RangeFor(ushort address)
        {
            if (last != null && last.RangeStart <= address && address <= last.RangeEnd) return last;
            var range = Workbench.RangeOf(_into, address);
            // When it has others in it, the next address may belong into one of them.
            last = range.GroupRanges.Count == 0 ? range : null;
            return range;
        }
        foreach (var p in Groups.Where(p => p.Change == GroupChange.New || changes && p.Change == GroupChange.Changed))
        {
            var (f, address) = (p.Of, (ushort)p.Of.Address);
            // In a session somebody else may have made or deleted it since the file was read.
            if (!have.TryGetValue(address, out var g)) have.Add(address, g = RangeFor(address).AddAt(f.Name, address));
            if (f.Name.Length > 0 && g.Name != f.Name) g.Name = f.Name;
            if (f.Description != null) g.Description = f.Description;
            if (p.Type != null) g.DatapointTypeObject = p.Type;
            if (f.Central is { } c) g.Central = c;
            if (f.Unfiltered is { } u) g.Unfiltered = u;
            if (f.Security is { } s) g.SecurityMode = s;
            done.Add(g);
        }
        return (IReadOnlyList<DomObject>)done;
    });

    /// <summary>A whole main group with 2048 addresses, or a middle group with 256. The very first begins with 1, not with 0.</summary>
    private static bool IsWhole(FileRange r, int width) => r.Start / width * width == (r.Start == 1 ? 0 : r.Start) && r.End == r.Start / width * width + width - 1;

    private GroupRange? Find(FileRange r) => _into.AllGroupRanges.Of<GroupRange>().FirstOrDefault(o => Math.Max(1, (int)o.RangeStart) == Math.Max(1, r.Start) && o.RangeEnd == r.End);

    private void Put(FileRange r, bool changes)
    {
        var style = _into.Parent.GroupAddressStyle;
        GroupRange? found;
        var isNew = false;
        if (style == GroupAddressStyle.Free)
        {
            found = Find(r);
            if (found == null)
            {
                var within = _into.AllGroupRanges.Of<GroupRange>().Where(o => o.RangeStart <= r.Start && r.End <= o.RangeEnd).MinBy(o => o.RangeEnd - o.RangeStart);
                var beside = within?.GroupRanges ?? _into.GroupRanges;
                // A range that lies across others cannot be made. Its addresses find another place.
                if (beside.Of<GroupRange>().Any(o => o.RangeStart <= r.End && r.Start <= o.RangeEnd)) return;
                (found, isNew) = (beside.Add(r.Name, 1, AddressAllocations.StartWith, (ushort)Math.Max(1, r.Start), (ushort)(r.End - Math.Max(1, r.Start) + 1)).First(), true);
            }
        }
        else
        {
            // Only whole main and middle groups have a place here.
            var (isMain, isMiddle) = (IsWhole(r, 2048), IsWhole(r, 256) && style == GroupAddressStyle.ThreeLevel);
            if (!isMain && !isMiddle) return;
            GroupRange Below(GroupRangeCollection all, int number)
            {
                if (all.Of<GroupRange>().FirstOrDefault(o => o.Address == number) is { } there) return there;
                isNew = true;
                return all.Add("", 1, AddressAllocations.StartWith, (ushort)number).First();
            }
            found = Below(_into.GroupRanges, r.Start >> 11);
            if (isMiddle) { isNew = false; found = Below(found.GroupRanges, r.Start >> 8 & 7); }
        }
        if (!isNew && !changes) return;
        if (r.Name.Length > 0 && found.Name != r.Name) found.Name = r.Name;
        if (!string.IsNullOrEmpty(r.Description) && found.Description != r.Description) found.Description = r.Description;
    }
}
