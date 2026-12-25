using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Portable.Windows;

namespace Portable;

/// <summary>
/// The libraries of Windows for an app that calls them itself, where there are none. A few functions work with our windows; what else an
/// app may ask for is there and returns 0, which with most of them says "no".
/// </summary>
public static class WindowsLibraries
{
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "user32", "gdi32", "kernel32", "shell32", "shlwapi", "uxtheme", "dwmapi", "ole32", "oleaut32", "oleacc", "advapi32", "comctl32", "comdlg32", "winmm", "hid", "setupapi", "cfgmgr32",
        "imm32", "version", "psapi", "ntdll", "wininet", "winhttp", "winspool.drv", "secur32", "crypt32", "netapi32", "iphlpapi", "dnsapi", "wtsapi32", "userenv", "powrprof", "msimg32",
        "gdiplus", "mpr", "propsys", "shcore", "dbghelp", "rstrtmgr", "wintrust", "credui", "hhctrl.ocx",
    };

    /// <summary>What was loaded: the library and the names it has.</summary>
    private static readonly ConcurrentDictionary<string, (nint Library, HashSet<string> Names)> Loaded = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock One = new();

    /// <summary>Somebody calls functions that are not there. For the messages.</summary>
    public static event Action<string, IReadOnlyList<string>>? Silent;

    internal static void MissingExport(string library, string symbol)
    {
        try { Silent?.Invoke(library, [symbol]); }
        catch (Exception) { /* A logging failure cannot escape into a native caller. */ }
    }

    /// <summary>Use the same device contexts for direct GDI calls and System.Drawing.</summary>
    public static void RegisterDrawing(Type user32, Type gdi32)
    {
        lock (One)
        {
            Functions.Drawing = (user32, gdi32);
            Loaded.TryRemove("user32", out _);
            Loaded.TryRemove("gdi32", out _);
        }
    }

#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Start()
    {
        if (!OperatingSystem.IsWindows()) AssemblyLoadContext.Default.ResolvingUnmanagedDll += static (asking, name) => Find(name, [asking]);
    }
#pragma warning restore CA2255

    /// <summary>A library of Windows with everything in it that these assemblies want of it, or 0.</summary>
    public static nint Find(string name, IEnumerable<Assembly> asking)
    {
        if (OperatingSystem.IsWindows() || !SharedObject.IsPossible) return 0;
        var n = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        if (!Known.Contains(n)) return 0;
        var wanted = asking.SelectMany(a => NamesIn(a, n)).ToHashSet();
        lock (One)
        {
            if (Loaded.TryGetValue(n, out var there) && wanted.IsSubsetOf(there.Names)) return there.Library;
            if (there.Names != null) wanted.UnionWith(there.Names);
            var ours = Functions.Of(n);
            var silent = wanted.Where(w => !ours.ContainsKey(w)).Order(StringComparer.Ordinal).ToArray();
            var library = SharedObject.Load([.. ours.Select(static f => (f.Key, f.Value))], silent);
            if (library == 0) return 0;
            wanted.UnionWith(ours.Keys);
            Loaded[n] = (library, wanted);
            if (silent.Length > 0) Silent?.Invoke(n, silent);
            return library;
        }
    }

    /// <summary>The functions that the code of an assembly may call of a library.</summary>
    private static unsafe IEnumerable<string> NamesIn(Assembly a, string library)
    {
        if (!a.TryGetRawMetadata(out var blob, out var length)) return [];
        var r = new MetadataReader(blob, length);
        var names = new List<string>();
        foreach (var h in r.MethodDefinitions)
        {
            var m = r.GetMethodDefinition(h);
            if ((m.Attributes & MethodAttributes.PinvokeImpl) == 0 || m.GetImport() is var i && i.Module.IsNil) continue;
            var l = r.GetString(r.GetModuleReference(i.Module).Name);
            if (l.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) l = l[..^4];
            if (l.Equals(library, StringComparison.OrdinalIgnoreCase)) names.Add(r.GetString(i.Name.IsNil ? m.Name : i.Name));
        }
        return names;
    }
}
