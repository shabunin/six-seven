#nullable enable
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Portable.Html;

/// <summary>A page with its pictures in one file, as mail is written: what Word and Internet Explorer save as .mht.</summary>
internal sealed class Parcel
{
    private readonly Dictionary<string, byte[]> _parts = new(StringComparer.OrdinalIgnoreCase);

    public byte[] Page { get; private set; } = [];
    public string? Charset { get; private set; }
    /// <summary>Where the page was before.</summary>
    public Uri? At { get; private set; }

    private sealed record Part(string Type, string? Charset, string? Place, string? Id, byte[] Content);

    /// <summary>Null when it is something else.</summary>
    public static Parcel? Read(byte[] file)
    {
        var head = Encoding.Latin1.GetString(file, 0, Math.Min(file.Length, 4096));
        if (!Regex.IsMatch(head, @"^\s*([\w-]+:[^\n]*\n([ \t][^\n]*\n)*)+", RegexOptions.None) || !head.Contains("MIME-Version", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = new List<Part>();
        Open(Encoding.Latin1.GetString(file), parts);
        if (parts.Find(p => p.Type == "text/html") is not { } page) return null;
        var parcel = new Parcel { Page = page.Content, Charset = page.Charset, At = Uri.TryCreate(page.Place, UriKind.Absolute, out var at) ? at : null };
        foreach (var p in parts)
        {
            if (p.Place != null) parcel._parts.TryAdd(parcel.At != null && Uri.TryCreate(parcel.At, p.Place, out var full) ? full.AbsoluteUri : p.Place, p.Content);
            if (p.Id != null) parcel._parts.TryAdd("cid:" + p.Id, p.Content);
        }
        return parcel;
    }

    public byte[]? Find(Uri place) => _parts.GetValueOrDefault(place.IsAbsoluteUri ? place.AbsoluteUri : place.OriginalString) ?? _parts.GetValueOrDefault(place.OriginalString);
    public byte[]? Find(string place) => _parts.GetValueOrDefault(place);

    /// <summary>Headers, an empty line, and then the content, which may be parts of the same kind with a line between them.</summary>
    private static void Open(string text, List<Part> parts, int depth = 0)
    {
        var end = Regex.Match(text, @"\r?\n\r?\n");
        if (!end.Success || depth > 8) return;
        var heads = Regex.Replace(text[..end.Index], @"\r?\n[ \t]+", " ");
        var body = text[(end.Index + end.Length)..];
        string? Of(string name) => Regex.Match(heads, $@"^{name}\s*:\s*(.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;
        string? More(string of, string name) => Regex.Match(of, $@"\b{name}\s*=\s*(?:""([^""]*)""|([^;\s]+))", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value + m.Groups[2].Value : null;
        var type = Of("Content-Type") ?? "text/plain";
        if (type.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) && More(type, "boundary") is { Length: > 0 } line)
        {
            // What stands before the first line and after the last is for nobody.
            foreach (var p in Regex.Split(body, $@"(?:^|\r?\n)--{Regex.Escape(line)}[ \t]*(?:\r?\n|(?=--))").Skip(1)) if (!p.StartsWith("--", StringComparison.Ordinal)) Open(p, parts, depth + 1);
            return;
        }
        var content = Of("Content-Transfer-Encoding")?.ToLowerInvariant() switch
        {
            "base64" => Base64(body),
            "quoted-printable" => Printable(body),
            _ => Encoding.Latin1.GetBytes(body),
        };
        parts.Add(new(type.Split(';')[0].Trim().ToLowerInvariant(), More(type, "charset"), Of("Content-Location"), Of("Content-ID")?.Trim('<', '>'), content));
    }

    private static byte[] Base64(string text)
    {
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return []; }
    }

    private static byte[] Printable(string text)
    {
        var all = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '=') { all.Add((byte)text[i]); continue; }
            // At the end of a line it says that the line goes on.
            if (i + 1 < text.Length && text[i + 1] == '\n') i++;
            else if (i + 2 < text.Length && text[i + 1] == '\r' && text[i + 2] == '\n') i += 2;
            else if (i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 1]) && char.IsAsciiHexDigit(text[i + 2])) { all.Add(Convert.ToByte(text.Substring(i + 1, 2), 16)); i += 2; }
            else all.Add((byte)'=');
        }
        return [.. all];
    }
}
