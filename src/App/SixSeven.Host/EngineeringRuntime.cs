using System.Runtime.Loader;
using System.Windows;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>Options supplied by the launcher before a project or a window exists.</summary>
public sealed record ShellOptions(string? Project, string? Session, string? Person, string? Bus,
    IReadOnlyList<string> Apps, bool Terminal);

/// <summary>Only the explicitly selected shell receives the runtime. Add-ins get the ETS SDK context.</summary>
public interface IEngineeringShell
{
    Window CreateWindow(EngineeringRuntime runtime);
    int Run(EngineeringRuntime runtime, ShellOptions options);
}

/// <summary>A trusted shell is selected once at startup. Regular ETS add-ins never enter this path.</summary>
public static class ShellLoader
{
    public static string DefaultPackage => Path.Combine(AppContext.BaseDirectory, "WorkBench.etsapp");

    public static IEngineeringShell Load(string path, string? cache = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"Shell package not found: {path}. Use --shell <file.etsapp>.");
        var package = AppPackage.Load(path, cache, true);
        if (package.IsForDevices || package.File("Shell.xml") is not { } descriptor)
            throw new InvalidDataException($"{path} has no shell entry point. Use --app for ordinary ETS apps.");
        var root = XElement.Load(descriptor);
        if (root.Name != "Shell" || (string?)root.Attribute("Version") != "1" ||
            (string?)root.Attribute("Assembly") is not { Length: > 0 } file ||
            !file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || file.IndexOfAny(['/', '\\', ':']) >= 0 ||
            package.File(file) is not { } dll || (string?)root.Attribute("Type") is not { Length: > 0 } name)
            throw new InvalidDataException($"Invalid version 1 shell descriptor in {path}.");
        // The default context lets WPF resolve the shell's component resource URIs.
        var type = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll).GetType(name, throwOnError: true)!;
        if (!typeof(IEngineeringShell).IsAssignableFrom(type) || !type.IsPublic || type.IsAbstract)
            throw new InvalidDataException($"{name} does not implement IEngineeringShell.");
        return (IEngineeringShell)Activator.CreateInstance(type)!;
    }
}

/// <summary>One open project, a set of installed packages and the apps belonging to that project.</summary>
public sealed class EngineeringRuntime : IShellServices
{
    private readonly List<AppPackage> _packages = [];
    private readonly Dictionary<AppPackage, HostedApp> _running = [];
    private readonly string? _cache;
    private Together _together;
    private bool _disposed;
    internal Model? Model { get; private set; }

    /// <summary>What the windows have in common that show the same project.</summary>
    private sealed class Together
    {
        public BusStation Bus { get; } = new();
        /// <summary>All that are not disposed, with a project or without.</summary>
        public List<EngineeringRuntime> All { get; } = [];
    }
    public ProjectWorkspace? Workspace => Model == null ? null : ProjectWorkspace.Of(Model);
    public void Attach(ProjectWorkspace workspace) => Attach(workspace.Model);
    public void SetCallbacks(IShellCallbacks? callbacks)
    {
        if (Model != null) throw new InvalidOperationException("Set callbacks before opening a project.");
        _callbacks = callbacks;
    }
    private IShellCallbacks? _callbacks;
    public Func<Window?> Owner { get; set; } = () => null;
    /// <summary>The pictures and brushes that apps on this thread have.</summary>
    public static Knx.Ets.Common.Resources.IEtsResources Resources => EtsResources.Here;
    /// <summary>Gives the pictures and brushes that apps on this thread have the colours of a theme.</summary>
    public static void Recolour(Dictionary<string, System.Windows.Media.Color> theme, bool isDark) => EtsResources.Here.Recolour(theme, isDark);
    /// <summary>The app that something was made by, or nothing for what is the program's own.</summary>
    public static string? AppOf(object? something) => something != null && System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(something.GetType().Assembly) is AppLoadContext app ? app.Name : null;
    public void Activate(AppPackage? package)
    {
        if (package != null && !_running.ContainsKey(package))
            throw new ArgumentException("Start the app first.", nameof(package));
        Current.CurrentApp = package?.AppId ?? "";
    }
    public Settings Settings { get; }
    public SessionStore Sessions { get; }
    public BusStation Bus => _together.Bus;
    public Project? Project => Model?.Project;
    public IReadOnlyList<AppPackage> Packages => _packages.AsReadOnly();
    public IReadOnlyList<DomObject> Selection { get; private set; } = [];
    public event Action<AppPackage>? Registered;
    public event Action? ProjectOpened;
    public event Action? ProjectClosed;
    public event Action? SelectionChanged;

    public EngineeringRuntime(Settings? settings = null, string? cache = null) : this(settings, cache, new()) { }

    private EngineeringRuntime(Settings? settings, string? cache, Together together)
    {
        Settings = settings ?? new Settings();
        _cache = cache;
        _together = together;
        together.All.Add(this);
        Sessions = new(Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Settings.Folder))!, "sessions"));
        // The process of a session may end by itself, and whoever works in it starts it again.
        Sessions.Starter = name => SessionStarter.Start(Sessions, name);
    }

    public IShellServices Beside()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var other = new EngineeringRuntime(Settings, _cache, _together);
        foreach (var p in _packages) other.Load(p.Folder);
        return other;
    }

    /// <summary>Another one that has the same project.</summary>
    private EngineeringRuntime? Other => Model == null ? null : _together.All.Find(r => r != this && r.Model == Model);
    public bool IsShared => Other != null;

    public void ComeToFront()
    {
        if (Model != null && _callbacks != null) Model.Project.Root.Host = new ShellCallbacks(_callbacks);
    }

    public AppPackage Load(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var package = AppPackage.Open(path, _cache);
        if (_packages.Find(p => p.Folder == package.Folder) is { } known) return known;
        _packages.Add(package);
        Registered?.Invoke(package);
        return package;
    }

    public void Open(string file, string? password = null)
    {
        EnsureEmpty();
        var project = KnxProject.Open(file, password);
        try { Attach(new Model(project)); }
        catch { if (Model == null) project.Dispose(); throw; }
    }

    private void EnsureEmpty()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Model != null) throw new InvalidOperationException("Close the current project first.");
    }

    internal void Attach(Model model)
    {
        EnsureEmpty();
        Model = model;
        ComeToFront();
        ProjectOpened?.Invoke();
        // The apps have heard of it when it was opened.
        if (IsShared) return;
        foreach (var p in _packages.Where(p => p.WantsProjectOpened).ToArray())
            Notify(p, a => a.App.OnProjectOpened(model.Project));
    }

    public void Save(string file) => Current.File.Save(file);
    private Model Current => Model ?? throw new InvalidOperationException("Open a project first.");

    private void Notify(AppPackage package, Action<HostedApp> work)
    {
        try
        {
            using var app = new HostedApp(package, Current, Settings, Owner);
            app.Try("Project event", () => work(app));
        }
        catch (Exception e) { Log.Write(package.Name, "ERROR", e.ToString()); }
    }

    public IEnumerable<AppPackage> ForDevice(Device device) =>
        _packages.Where(p => p.IsForDevices && device.Hardware2Program?.ApplicationProgram is { } program && p.SupportsProgram(program.Id));

    public void Select(IEnumerable<DomObject> objects)
    {
        var next = objects.ToList().AsReadOnly();
        if (Selection.SequenceEqual(next)) return;
        if (next.Any(o => o.Model != Current)) throw new ArgumentException("Selection belongs to another project.", nameof(objects));
        Selection = next;
        foreach (var app in _running.Values.ToArray())
            if (!app.Package.IsForDevices) app.Select(next);
        SelectionChanged?.Invoke();
    }

    public IRunningApp Start(AppPackage package) => Start(package, _ => { });

    /// <summary>Subscribe to startup events before the SDK initializes a new add-in.</summary>
    public IRunningApp Start(AppPackage package, Action<IRunningApp> subscribe)
    {
        if (_running.TryGetValue(package, out var app)) return app;
        if (!_packages.Contains(package)) throw new ArgumentException("Load the package first.", nameof(package));
        var model = Current;
        if (package.IsForDevices && !Selection.OfType<Device>().Any())
            throw new InvalidOperationException("Select a device first.");
        app = new HostedApp(package, model, Settings, Owner);
        _running.Add(package, app);
        try { subscribe(app); app.Start(); return app; }
        catch { Release(package); throw; }
    }

    public bool Close(AppPackage package)
    {
        if (_running.TryGetValue(package, out var app) && !app.MayClose) return false;
        Release(package);
        return true;
    }

    internal void Release(AppPackage package)
    {
        if (!_running.Remove(package, out var app)) return;
        try { app.Dispose(); }
        finally { if (Model?.CurrentApp == package.AppId) Model.CurrentApp = ""; }
    }

    public bool CanCloseProject() => _running.Values.ToArray().All(a => a.MayClose);
    public bool CloseProject() => CloseProject(() => true);
    public bool CloseProject(Func<bool> confirm)
    {
        if (!CanCloseProject() || !confirm()) return false;
        FinishProject();
        return true;
    }

    internal void FinishProject()
    {
        if (Model is not { } model) return;
        if (Other is { } other)
        {
            // It goes on in another window.
            foreach (var p in _running.Keys.ToArray()) Release(p);
            Selection = [];
            Model = null;
            // The bus belongs to the project. Whatever is opened here next has its own.
            _together.All.Remove(this);
            _together = new() { All = { this } };
            other.ComeToFront();
            ProjectClosed?.Invoke();
            return;
        }
        foreach (var p in _packages.Where(p => p.WantsProjectClosing).ToArray())
            Notify(p, a => a.App.OnProjectClosing(model.Project, model.File.History.Undoable.Count > 0));
        foreach (var p in _running.Keys.ToArray()) Release(p);
        model.Project.Root.Host = null;
        Selection = [];
        Model = null;
        model.File.Dispose();
        ProjectClosed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { FinishProject(); }
        finally
        {
            _together.All.Remove(this);
            if (_together.All.Count == 0) Task.Run(async () => await Bus.DisposeAsync()).GetAwaiter().GetResult();
        }
    }
}

/// <summary>The shell supplies the visual container for a running ETS app.</summary>
public interface IRunningApp
{
    AppPackage Package { get; }
    bool MayClose { get; }
    Knx.Ets.Sdk.AddIns.AddInViews.IEts4AddIn App { get; }
    void Configure();
    void ShowAppHelp();
    ToolbarItem Item(string id);
    Action<string, string, Window?>? HelpRequested { get; set; }
    event Action<double>? WidthSuggested;
    FrameworkElement? GetUI();
    FrameworkElement? GetUI(IReadOnlyList<Device> devices);
    bool IsFor(Device device);
    void Select(IReadOnlyList<DomObject> selected);
    void Click(string id);
    event Action<string>? StatusChanged;
    event Action<FrameworkElement?>? SidebarChanged;
    event Action<IReadOnlyList<object>>? SelectionReported;
}
