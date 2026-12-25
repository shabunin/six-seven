using System.Windows;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// An app that runs by itself, with a copy of a project of its own, on the thread that makes it. An agent works in such a one: what the
/// app does there is done by a member of the session, and the windows of the user go on without it.
/// </summary>
/// <remarks>The app is not told that a project is opened or closed. That was done long ago, and the project goes on.</remarks>
public sealed class LoneApp : IDisposable
{
    private readonly Settings _settings;
    private readonly Func<Window?> _owner;
    private HostedApp? _app;

    /// <param name="folder">The files of the app, as they were unpacked for the user.</param>
    /// <param name="file">The copy of the project.</param>
    /// <param name="shell">What the app wants from the program goes there.</param>
    public LoneApp(string folder, KnxProject file, Settings settings, IShellCallbacks shell, Func<Window?> owner)
    {
        // An object of its own: so it has its libraries for itself, with all that they keep in memory.
        Package = AppPackage.Open(folder);
        (_settings, _owner) = (settings, owner);
        Workspace = new(file);
        // Nobody else does anything here.
        Workspace.Model.CurrentApp = Package.AppId;
        Workspace.Root.Host = new ShellCallbacks(shell);
    }

    public AppPackage Package { get; }
    public ProjectWorkspace Workspace { get; }
    /// <summary>Null until it was started.</summary>
    public IRunningApp? App => _app;

    /// <param name="subscribe">Does something with the app before it begins.</param>
    public IRunningApp Start(Action<IRunningApp> subscribe)
    {
        if (_app != null) throw new InvalidOperationException("The app was started already.");
        var app = new HostedApp(Package, Workspace.Model, _settings, _owner);
        try { subscribe(app); app.Start(); }
        catch { app.Dispose(); throw; }
        return _app = app;
    }

    /// <summary>Ends the app. It can be started once more then.</summary>
    public void End()
    {
        var app = _app;
        _app = null;
        app?.Dispose();
    }

    /// <summary>Ends the app for good. The project stays with whoever has given it.</summary>
    public void Dispose()
    {
        try { End(); }
        finally { Workspace.Root.Host = null; }
    }
}
