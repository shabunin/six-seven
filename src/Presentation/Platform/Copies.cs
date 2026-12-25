using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Portable;

/// <summary>The libraries of one running copy of an app. A second copy has all of them once more, with types and static data of its own.</summary>
public abstract class LibrariesOfApp : AssemblyLoadContext
{
    private static ImmutableArray<LibrariesOfApp> _apps = [];
    internal static ImmutableArray<LibrariesOfApp> Apps => _apps;

    protected LibrariesOfApp(string name) : base(name) => ImmutableInterlocked.Update(ref _apps, all => all.Add(this));

    /// <summary>The desktop that it is on, if that is another than the one of the program.</summary>
    public Windows.Desktop? Desktop { get; set; }

    /// <summary>Whether it has a library of this name for itself, loaded or not.</summary>
    public abstract bool Has(string name);

    internal ConcurrentDictionary<string, Assembly> ByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal ConcurrentDictionary<object, object> Things { get; } = new(ReferenceEqualityComparer.Instance);
}

/// <summary>
/// WPF knows a library by its name alone and takes the one that was loaded last. But an app may run twice at the same time, and two
/// apps, or an app and the program, may each have a library of the same name. Then it has to be the one of whoever asks.
/// </summary>
public static class Copies
{
    // What all share: the libraries of the program and of .NET.
    private static readonly ConcurrentDictionary<string, Assembly> Common = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConditionalWeakTable<object, LibrariesOfApp> Makers = [];

    // For whom WPF is at work now, where that is known, and for whom something was started that goes on later.
    [ThreadStatic] private static LibrariesOfApp? _for;
    private static readonly AsyncLocal<LibrariesOfApp?> Starter = new();

    static Copies()
    {
        AppDomain.CurrentDomain.AssemblyLoad += static (_, e) => Note(e.LoadedAssembly);
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) Note(a);
    }

    private static void Note(Assembly a)
    {
        // Texts in another language have the name of their library, once for each language.
        if (a.IsDynamic || a.GetName() is not { Name: { } name, CultureName: null or "" }) return;
        if (Of(a) is { } app) app.ByName.TryAdd(name, a);
        else if (AssemblyLoadContext.GetLoadContext(a) == AssemblyLoadContext.Default) Common.TryAdd(name, a);
    }

    /// <summary>Whether no app has been started, so that there is nothing to tell apart.</summary>
    public static bool AreNone => LibrariesOfApp.Apps.IsEmpty;

    /// <summary>The app that a library belongs to, or nothing.</summary>
    public static LibrariesOfApp? Of(Assembly? library) => AreNone || library == null ? null : AssemblyLoadContext.GetLoadContext(library) as LibrariesOfApp;

    /// <summary>
    /// The app that wants something from WPF now: the one whose code or page is the nearest on the way here. Nothing for the program
    /// itself, and where it cannot be told.
    /// </summary>
    public static LibrariesOfApp? Asking()
    {
        if (AreNone) return null;
        foreach (var f in new StackTrace().GetFrames())
        {
            if (f.GetMethod() is not { DeclaringType: { } type } method) continue;
            if (type == typeof(Copies) && method.Name == nameof(For)) return _for;
            // An app that shows a dialog waits there, and everybody else goes on.
            if (type is { Name: "Dispatcher", Namespace: "System.Windows.Threading" } && method.Name == "PushFrameImpl") break;
            if (Of(type.Assembly) is { } app) return app;
        }
        return Starter.Value;
    }

    /// <summary>Does something for an app, or for the program: it is they who ask, whoever is on the way here.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static T For<T>(LibrariesOfApp? app, Func<T> work)
    {
        var before = _for;
        _for = app;
        // The frame of this method is looked for, so it has to stay until the work is done.
        try { return work(); }
        finally { _for = before; }
    }

    /// <summary>Starts something that goes on later, when nobody can be seen any more who has wanted it.</summary>
    public static T Later<T>(LibrariesOfApp? app, Func<T> start)
    {
        if (AreNone) return start();
        var before = Starter.Value;
        Starter.Value = app ?? Asking();
        try { return start(); }
        finally { Starter.Value = before; }
    }

    /// <summary>Whether a library belongs to another app than this one. For the program itself none does.</summary>
    public static bool IsOfAnother(LibrariesOfApp? app, Assembly library) => app != null && Of(library) is { } its && its != app;

    /// <summary>The library of this name that an app has for itself. It may be the first time that it needs it.</summary>
    public static Assembly? Own(LibrariesOfApp? app, string? name)
    {
        if (app == null || name == null) return null;
        if (app.ByName.TryGetValue(name, out var own)) return own;
        if (!app.Has(name)) return null;
        try { return app.LoadFromAssemblyName(new AssemblyName(name)) is { } now && Of(now) == app ? now : null; }
        catch (Exception e) when (e is IOException or BadImageFormatException) { return null; }
    }

    /// <summary>For a library that was found by its name: the one of that name for whoever asks.</summary>
    public static Assembly? Mine(Assembly? found) =>
        found?.GetName().Name is not { } name || IsOnly(name) ? found : Own(Asking(), name) ?? Common.GetValueOrDefault(name) ?? found;

    /// <summary>One thing for each app, where WPF has one for all that remembers types by their names.</summary>
    public static T Each<T>(LibrariesOfApp? app, T common, Func<T> make) where T : class => app == null ? common : (T)app.Things.GetOrAdd(common, _ =>
    {
        var its = For(app, make);
        Makers.AddOrUpdate(its, app);
        return its;
    });

    /// <summary>The app that such a thing was made for.</summary>
    public static LibrariesOfApp? MadeFor(object thing) => Makers.TryGetValue(thing, out var app) ? app : null;

    /// <summary>What a picture is remembered by. One and the same address is in another file for each app that has a library of this name.</summary>
    public static object Key(Uri address)
    {
        // pack://application:,,,/Name;v1.0.0.0;component/lamp.png
        if (AreNone || !address.IsAbsoluteUri || address.Scheme != "pack" || address.AbsolutePath.TrimStart('/') is not { } path) return address;
        var end = path.IndexOf(';');
        return end <= 0 || IsOnly(Uri.UnescapeDataString(path[..end])) ? address : (address, Asking());
    }

    /// <summary>Whether there is only one library of this name, at most.</summary>
    private static bool IsOnly(string name)
    {
        var count = Common.ContainsKey(name) ? 1 : 0;
        foreach (var app in LibrariesOfApp.Apps) if ((app.ByName.ContainsKey(name) || app.Has(name)) && ++count > 1) return false;
        return true;
    }
}
