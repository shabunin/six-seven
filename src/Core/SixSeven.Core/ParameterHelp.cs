using System.IO.Compression;
using System.Text;

namespace SixSeven.Core;

/// <summary>What a manufacturer says about the parameters of a program: a packed file with a text for each name that the program gives.</summary>
public sealed class ParameterHelp
{
    private readonly Dictionary<string, string> _texts = new(StringComparer.OrdinalIgnoreCase);

    public ParameterHelp(byte[] file)
    {
        // Names are written as DOS had them, where nothing says that they are in UTF-8.
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read, false, CodePagesEncodingProvider.Instance.GetEncoding(437));
        foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) && e.Length < 1 << 20))
        {
            using var content = new MemoryStream();
            using (var s = e.Open()) s.CopyTo(content);
            _texts.TryAdd(Path.GetFileNameWithoutExtension(e.Name).Normalize(), Read(content.ToArray()));
        }
    }

    private static string Read(byte[] text)
    {
        using var r = new StreamReader(new MemoryStream(text), new UTF8Encoding(false, true), true);
        try { return r.ReadToEnd().Trim(); }
        catch (DecoderFallbackException) { return (CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1).GetString(text).Trim(); }
    }

    public int Count => _texts.Count;

    /// <summary>The text for a name, if there is one.</summary>
    public string? Find(string? name) => name is { Length: > 0 } && _texts.TryGetValue(name.Normalize(), out var t) && t.Length > 0 ? t : null;
}
