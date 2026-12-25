using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;

namespace SixSeven.Host;

/// <summary>
/// The assemblies of one app. What the program has itself, and that are also the assemblies of WPF and of the
/// SDK, is the same for all apps, whatever version they ask for; everything else comes out of the app's folder,
/// so that two apps may bring different versions of the same library. An app that was made for .NET Framework asks
/// for its assemblies: where .NET has dropped parts of one, ours in the folder "compat" takes its place.
/// </summary>
internal sealed class AppLoadContext(AppPackage package, string? settingsFolder = null) : Portable.LibrariesOfApp(package.AppId)
{
    internal string? SettingsFolder { get; } = settingsFolder;
    private static readonly HashSet<string> Ours =
        [.. ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator).Select(Path.GetFileNameWithoutExtension).OfType<string>()];

    // Libraries that the program has for itself. An app that brings the same gets its own, for it knows no other version.
    private static readonly string[] Private = ["Acornima", "Autofac", "Avalonia", "HarfBuzzSharp", "Jint", "MicroCom.", "Microsoft.CodeAnalysis", "Microsoft.Extensions.", "Mono.Cecil", "SkiaSharp", "Tmds."];

    private static readonly string StandIns = Path.Combine(AppContext.BaseDirectory, "compat");
    // One for all apps: they share the types in it as they share those of .NET.
    private static readonly AssemblyLoadContext Compat = new StandInContext();

    /// <summary>One may need another: mscorlib passes the registry on.</summary>
    private sealed class StandInContext() : AssemblyLoadContext("compat")
    {
        protected override Assembly? Load(AssemblyName name) => StandIn(name) is { } file ? LoadFromAssemblyPath(file) : null;
    }

    private static string? StandIn(AssemblyName name)
    {
        // Windows has a registry of its own.
        if (name.CultureName is { Length: > 0 } || name.Name == "Microsoft.Win32.Registry" && OperatingSystem.IsWindows()) return null;
        var file = Path.Combine(StandIns, name.Name + ".dll");
        return System.IO.File.Exists(file) ? file : null;
    }

    static AppLoadContext()
    {
        Default.Resolving += ForSomeApp;
        if (!OperatingSystem.IsWindows()) Portable.Drawing.NativeFonts.Register();
    }

    /// <summary>.NET looks for a type by its name, as when it reads objects from a file, and does not know that it does so for an app.</summary>
    private static Assembly? ForSomeApp(AssemblyLoadContext asking, AssemblyName name)
    {
        if (name.CultureName is { Length: > 0 } || Portable.Copies.Asking() is not AppLoadContext app) return null;
        return app.Assemblies.FirstOrDefault(x => x.GetName().Name == name.Name) ?? app.Load(new AssemblyName(name.Name!));
    }

    // The files do not change while it runs, and this is asked often.
    private readonly ConcurrentDictionary<string, bool> _has = new(StringComparer.OrdinalIgnoreCase);

    public override bool Has(string name) => _has.GetOrAdd(name, n => StandIn(new AssemblyName { Name = n }) == null
        && FileOf(n) != null && (!Ours.Contains(n) || IsPrivate(n)));

    private string? FileOf(string name) => package.File(name + ".dll") ?? package.File(name + ".exe");
    private static bool IsPrivate(string name) => Private.Any(p => name.StartsWith(p, StringComparison.Ordinal));

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is not { } n) return null;
        // It makes types out of those of the app, and would mix up two apps that have one of the same name.
        if (name.CultureName is not { Length: > 0 } && n.StartsWith("System.ServiceModel", StringComparison.Ordinal)
            && (StandIn(name) ?? Path.Combine(AppContext.BaseDirectory, n + ".dll")) is var own && System.IO.File.Exists(own)) return LoadFromAssemblyPath(own);
        if (StandIn(name) is { } standIn) return Compat.LoadFromAssemblyPath(standIn);
        var file = name.CultureName is { Length: > 0 } c ? package.File($"{c}/{n}.dll") : FileOf(n);
        // The native browser adapter implements only the DCA interface for this SDK release.
        // Keep other apps on their own pair of browser assemblies.
        if (file != null && (n is "Microsoft.Web.WebView2.Core" or "Microsoft.Web.WebView2.Wpf") &&
            (!package.IsForDevices || name.Version != new Version(1, 0, 2903, 40) ||
             OperatingSystem.IsLinux() && Portable.Windows.Desktop.Main.Host is not Portable.Windows.HiddenHost)) return LoadFromAssemblyPath(file);
        if (Ours.Contains(n) && !(file != null && IsPrivate(n)))
        {
            // Without the version: an app may be made for a later one than ours.
            try { return Default.LoadFromAssemblyName(new AssemblyName(n)); }
            catch (FileNotFoundException) { }
        }
        return file != null ? LoadFromAssemblyPath(file) : null;
    }

    // WPF can look up an attached property while loading a template, with no app
    // frame on the stack. Load the packaged behaviors before WPF needs the type.
    internal void LoadPanelDependencies()
    {
        if (package.File("System.Windows.Interactivity.dll") is { } file) From(file);
    }

    /// <summary>What an app loads by the name of a file. A library that it has already, or that all share, is not loaded a second time.</summary>
    internal Assembly From(string file)
    {
        var name = AssemblyName.GetAssemblyName(file).Name!;
        return Assemblies.FirstOrDefault(a => a.GetName().Name == name) ?? Load(new AssemblyName(name)) ?? LoadFromAssemblyPath(file);
    }

    protected override nint LoadUnmanagedDll(string name)
    {
        var plain = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        string[] names = OperatingSystem.IsWindows() ? [name, name + ".dll"] : OperatingSystem.IsMacOS() ? [$"lib{plain}.dylib", plain + ".dylib"] : [$"lib{plain}.so", plain + ".so"];
        if (names.Select(package.File).OfType<string>().FirstOrDefault() is { } file) return LoadUnmanagedDllFromPath(file);
        if (Portable.WindowsLibraries.Find(name, Assemblies) is not 0 and var library) return library;
        // The database that many bring along for Windows alone is on every other system.
        if (!OperatingSystem.IsWindows() && plain == "e_sqlite3")
            foreach (var n in new[] { "libsqlite3.so.0", "libsqlite3.dylib" })
                if (System.Runtime.InteropServices.NativeLibrary.TryLoad(n, out var sqlite)) return sqlite;
        return 0;
    }
}
