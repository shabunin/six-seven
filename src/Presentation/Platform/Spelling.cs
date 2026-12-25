using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Portable;

/// <summary>
/// The spelling dictionaries of the system where Windows has none of its own to give: those of Hunspell, which LibreOffice, Firefox
/// and most desktops of Linux use. The library is that of the system; when it or a dictionary for the language is missing, there is
/// no spell checking, as in WPF on a Windows without a dictionary for the language.
/// </summary>
public sealed unsafe class Spelling : IDisposable
{
    private static readonly Lazy<nint> Library = new(Find);
    private static readonly ConcurrentDictionary<string, string?> Found = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly Encoding _encoding;
    private nint _handle;

    private Spelling(nint handle)
    {
        _handle = handle;
        var name = Marshal.PtrToStringUTF8(Function<nint, nint>("Hunspell_get_dic_encoding")(handle)) ?? "UTF-8";
        _encoding = EncodingOf(name);
    }

    /// <summary>The checker for a language, or null when the system has none for it.</summary>
    public static Spelling? For(CultureInfo culture)
    {
        if (Library.Value == 0 || DictionaryOf(culture) is not { } dic) return null;
        var create = Function<nint, nint, nint>("Hunspell_create");
        var aff = Marshal.StringToCoTaskMemUTF8(Path.ChangeExtension(dic, ".aff"));
        var d = Marshal.StringToCoTaskMemUTF8(dic);
        try { return create(aff, d) is var h && h != 0 ? new Spelling(h) : null; }
        finally { Marshal.FreeCoTaskMem(aff); Marshal.FreeCoTaskMem(d); }
    }

    /// <summary>Whether the system can check the spelling of a language.</summary>
    public static bool Has(CultureInfo culture) => Library.Value != 0 && DictionaryOf(culture) != null;

    /// <summary>Whether the word is spelled right. Words that the dictionary cannot even write are not called wrong.</summary>
    public bool Check(string word)
    {
        if (Bytes(word) is not { } b) return true;
        lock (_lock)
        {
            if (_handle == 0) return true;
            fixed (byte* p = b) return Function<nint, nint, int>("Hunspell_spell")(_handle, (nint)p) != 0;
        }
    }

    /// <summary>What the word may have been meant to be, best first.</summary>
    public IReadOnlyList<string> Suggest(string word)
    {
        if (Bytes(word) is not { } b) return [];
        lock (_lock)
        {
            if (_handle == 0) return [];
            nint list;
            int n;
            fixed (byte* p = b) n = Function<nint, nint, nint, int>("Hunspell_suggest")(_handle, (nint)(&list), (nint)p);
            var all = new List<string>(Math.Max(n, 0));
            for (var i = 0; i < n; i++)
            {
                var s = ((nint*)list)[i];
                var length = 0;
                while (((byte*)s)[length] != 0) length++;
                all.Add(_encoding.GetString((byte*)s, length));
            }
            if (n > 0) Function<nint, nint, int, int>("Hunspell_free_list")(_handle, (nint)(&list), n);
            return all;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_handle != 0) Function<nint, int>("Hunspell_destroy")(_handle);
            _handle = 0;
        }
    }

    private byte[]? Bytes(string word)
    {
        try
        {
            var b = _encoding.GetBytes(word);
            // A letter that the dictionary has no byte for comes out as '?': such a word is not in it, nor wrong.
            if (_encoding.CodePage != 65001 && _encoding.GetString(b) != word) return null;
            return [.. b, 0];
        }
        catch (EncoderFallbackException) { return null; }
    }

    private static Encoding EncodingOf(string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var n = name.Trim().ToUpperInvariant();
        if (n.StartsWith("ISO8859", StringComparison.Ordinal)) n = "ISO-8859" + n[7..];
        if (n.StartsWith("MICROSOFT-CP", StringComparison.Ordinal)) n = "WINDOWS-" + n[12..];
        try { return Encoding.GetEncoding(n, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback); }
        catch (ArgumentException) { return new UTF8Encoding(false, true); }
    }

    /// <summary>The .dic of the language: of the very culture, of its language in the region most written, or of any region.</summary>
    private static string? DictionaryOf(CultureInfo culture) => Found.GetOrAdd(culture.Name, _ =>
    {
        if (culture.Name.Length == 0) return null;
        var language = culture.TwoLetterISOLanguageName;
        var wanted = new List<string> { culture.Name.Replace('-', '_') };
        if (!culture.IsNeutralCulture && culture.Parent.Name.Length > 0) wanted.Add(culture.Parent.Name.Replace('-', '_'));
        try { wanted.Add(CultureInfo.CreateSpecificCulture(language).Name.Replace('-', '_')); } catch (CultureNotFoundException) { }
        wanted.Add(language);
        var folders = Folders().Where(Directory.Exists).ToList();
        foreach (var w in wanted)
            foreach (var f in folders)
                if (File.Exists(Path.Combine(f, w + ".dic")) && File.Exists(Path.Combine(f, w + ".aff"))) return Path.Combine(f, w + ".dic");
        foreach (var f in folders)
            foreach (var d in Directory.EnumerateFiles(f, language + "_*.dic").Order(StringComparer.Ordinal))
                if (File.Exists(Path.ChangeExtension(d, ".aff"))) return d;
        return null;
    });

    private static IEnumerable<string> Folders()
    {
        foreach (var d in (Environment.GetEnvironmentVariable("DICPATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) yield return d;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } x ? x : Path.Combine(home, ".local", "share");
        yield return Path.Combine(data, "hunspell");
        foreach (var d in (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dirs ? dirs : "/usr/local/share:/usr/share").Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Path.Combine(d, "hunspell");
            yield return Path.Combine(d, "myspell");
            yield return Path.Combine(d, "myspell", "dicts");
        }
        yield return Path.Combine(home, "Library", "Spelling");
        yield return "/Library/Spelling";
        yield return "/opt/homebrew/share/hunspell";
    }

    private static nint Find()
    {
        // Windows has a spell checker of its own; Hunspell is taken there only when it is asked for by name.
        string[] names = OperatingSystem.IsWindows() ? ["hunspell", "libhunspell"]
            : OperatingSystem.IsMacOS() ? ["libhunspell-1.7.0.dylib", "libhunspell-1.7.dylib", "/opt/homebrew/lib/libhunspell-1.7.dylib", "/usr/local/lib/libhunspell-1.7.dylib", "libhunspell.dylib"]
            : ["libhunspell-1.7.so.0", "libhunspell-1.7.so", "libhunspell.so", "libhunspell-1.6.so.0"];
        if (Environment.GetEnvironmentVariable("SIXSEVEN_HUNSPELL") is { Length: > 0 } own) names = [own];
        foreach (var n in names)
            if (NativeLibrary.TryLoad(n, out var h)) return h;
        return 0;
    }

    private static readonly ConcurrentDictionary<string, nint> Exports = new();
    private static nint Export(string name) => Exports.GetOrAdd(name, n => NativeLibrary.GetExport(Library.Value, n));
    private static delegate* unmanaged<T, R> Function<T, R>(string name) => (delegate* unmanaged<T, R>)Export(name);
    private static delegate* unmanaged<T1, T2, R> Function<T1, T2, R>(string name) => (delegate* unmanaged<T1, T2, R>)Export(name);
    private static delegate* unmanaged<T1, T2, T3, R> Function<T1, T2, T3, R>(string name) => (delegate* unmanaged<T1, T2, T3, R>)Export(name);
}
