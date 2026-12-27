using System.Windows;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Host;

namespace WorkBench;

/// <summary>Entry point in the local package. It owns the lifetime and layout of the workspace.</summary>
public sealed class Shell : IEngineeringShell
{
    public Window CreateWindow(EngineeringRuntime runtime) => new MainWindow(runtime);

    /// <summary>Opens what was asked for: a project, a session, or a project in a new session.</summary>
    private static bool Begin(ProjectView window, ShellOptions options)
    {
        try
        {
            // One that is somewhere else tells by itself when it is not there, and nobody waits twice for it.
            if (options.Session != null && (options.Project == null && SessionStore.ComputerOf(options.Session) != null || window.HasSession(options.Session))) return window.Attach(options.Session);
            if (options.Project != null && !window.Open(options.Project)) return false;
            if (options.Session != null) window.BeginSession(options.Session);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception e) when (e is IOException or ValueException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(window.Frame, e.Message, "Session", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    public int Run(EngineeringRuntime runtime, ShellOptions options)
    {
        // A window that an app has left open must not keep the program: it ends with its own.
        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        application.DispatcherUnhandledException += (_, e) =>
        {
            // Mostly an app that went wrong: that is no reason to lose the project.
            e.Handled = true;
            Log.Write("Program", "ERROR", e.Exception.ToString());
            MessageBox.Show(Log.Explain(e.Exception), "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        BuiltInProjects.Put(runtime.Settings.Folder);
        var frame = (MainWindow)CreateWindow(runtime);
        var window = frame.Current;
        if (options.Person != null) window.Person = options.Person;
        if (options.Terminal) window.Ui = "terminal";
        // Not before the window has its size: an app counts on being opened by hand.
        frame.Loaded += (_, _) => window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            // The apps of others are made for a desktop. In a terminal one names those that are to be tried there.
            if (options.Apps.Count == 0) frame.LoadApps(!options.Terminal);
            if (options.Project == null && options.Session == null && options.Bus == null && options.Apps.Count == 0 && !options.Terminal)
            {
                frame.RestorePrevious();
                frame.OfferUnsaved();
                return;
            }
            if (!Begin(window, options)) return;
            if (options.Bus != null) window.Connect(options.Bus);
            foreach (var a in options.Apps) if (window.Add(a) is { } package && window.Model != null) window.Start(package);
            if (options.Session == null) frame.OfferUnsaved();
        });
        var result = application.Run(frame);
        if (options.Terminal && window.LeftSession != null) Console.WriteLine($"Session {window.LeftSession} is still running. To attach: SixSeven --attach {window.LeftSession}");
        return result;
    }
}
