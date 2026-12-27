using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Host;

namespace SixSeven;

public static class Program
{
    private const string Usage = """
        SixSeven [project.knxproj] [options]

          --app <file.etsapp | folder>   add an app to the menu, and open it with the project
          --shell <file.etsapp>          use this trusted shell instead of WorkBench.etsapp
          --headless                     check the runtime and optional project, then exit without loading any shell
          --data <folder>                folder for settings, scripts and app files (default: user folder)
          --ui <name>                    user interface: wpf (desktop) or console (terminal);
                                         default: wpf, or console without a desktop
          --session <name>               attach to this session, or start it with the project
          --attach [name]                attach to a session (default: the last one started)
          --sessions [computer]          list the sessions on this or another computer (ssh);
                                         session names there: name@computer or name@user@computer
          --bus <address[:port]>         connect to the bus through the interface at this address
          --as <name>                    name shown to others in a session
          --log                          also write messages to the error output
        """;

    private const string InWindows = "wpf", InTerminal = "console";

    private static string? _project, _data, _session, _person, _bus;
    private static bool _isAttaching, _headless;
    private static string? _shellPath;
    private static IEngineeringShell? _shell;
    private static readonly List<string> Apps = [];

    [STAThread]
    public static int Main(string[] args)
    {
        OldFramework.AllowResources(); // Before anything else can have looked.
        // The process of a session lets go of these streams. On Linux and macOS .NET copies one that it opens, and the copy would stay.
        if (!args.Contains(SessionStarter.Option)) StandardStreams.UseUtf8();
        string? ui = null, serve = null, folder = null, computer = null;
        var (isList, isRelay) = (false, false);
        for (var i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--help" or "-h": Console.WriteLine(Usage); return 0;
                case "--app" when i + 1 < args.Length: Apps.Add(args[++i]); break;
                case "--shell" when i + 1 < args.Length: _shellPath = Path.GetFullPath(args[++i]); break;
                case "--headless": _headless = true; break;
                case "--data" when i + 1 < args.Length: _data = Path.GetFullPath(args[++i]); break;
                case "--ui" when i + 1 < args.Length: ui = args[++i]; break;
                case "--session" when i + 1 < args.Length: _session = args[++i]; break;
                case "--attach": _isAttaching = true; if (i + 1 < args.Length && !args[i + 1].StartsWith('-')) _session = args[++i]; break;
                case "--sessions": isList = true; if (i + 1 < args.Length && !args[i + 1].StartsWith('-')) computer = args[++i]; break;
                case "--bus" when i + 1 < args.Length: _bus = args[++i]; break;
                case "--as" when i + 1 < args.Length: _person = args[++i]; break;
                case SessionStarter.Option when i + 1 < args.Length: serve = args[++i]; break;
                case SessionRelay.Option: isRelay = true; break;
                case "--in" when i + 1 < args.Length: folder = args[++i]; break;
                case "--log": Log.Written += l => Console.Error.WriteLine($"{l.Clock} {l.Source} {l.Level} {l.Text}"); break;
                case var a when a.StartsWith("--ui=", StringComparison.Ordinal): ui = a[5..]; break;
                case var a when a.StartsWith('-'): Console.Error.WriteLine($"Unknown option {a}. See --help."); return 2;
                case var a when a.EndsWith(".etsapp", StringComparison.OrdinalIgnoreCase) && _shellPath == null:
                    _shellPath = Path.GetFullPath(a); break;
                case var a when _project == null: _project = a; break;
                default: Console.Error.WriteLine("Specify one project and one shell."); return 2;
            }

        // What apps keep in the registry, where there is none, the scripts of the user, and what is loaded into virtual devices.
        if (_data != null)
        {
            AppContext.SetData("SixSeven.Registry", Path.Combine(_data, "registry.json"));
            AppContext.SetData("SixSeven.Scripts", Path.Combine(_data, "scripts"));
            AppContext.SetData("SixSeven.VirtualDevices", Path.Combine(_data, "virtual-devices"));
        }
        if (serve != null && folder != null) return SessionProcess.Serve(folder, serve);
        var sessions = new SessionStore(_data == null ? SessionStore.DefaultFolder : System.IO.Path.Combine(_data, "sessions"));
        if (isRelay) return SessionProcess.Relay(folder ?? sessions.Folder);

        try
        {
            if (isList) return List(sessions, computer);
            if (_isAttaching && _session == null && (_session = sessions.All().LastOrDefault()?.Name) == null) { Console.Error.WriteLine("No sessions."); return 1; }
            if ((_isAttaching || _session != null && _project == null) && sessions.Find(_session!) == null)
            {
                Console.Error.WriteLine($"Session {_session} does not exist. See --sessions{(SessionStore.ComputerOf(_session!) is { } there ? $" {there}" : "")}.");
                return 1;
            }
            if (_headless) return Headless();
            _shell = ShellLoader.Load(_shellPath ?? ShellLoader.DefaultPackage, _data == null ? null : Path.Combine(_data, "shell"));
            SessionProcess.LeaveWord(sessions);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(Log.Explain(e));
            return 1;
        }
        if (string.IsNullOrEmpty(ui)) ui = Environment.GetEnvironmentVariable("SIXSEVEN_UI");
        if (string.IsNullOrEmpty(ui)) ui = Desktop.IsThere ? InWindows : InTerminal;
        Doubts.Listen();
        switch (ui.ToLowerInvariant())
        {
            case InWindows: return Portable.Windows.On.AvaloniaHost.Run(Show);
            case InTerminal: return RunInTerminal();
            default:
                Console.Error.WriteLine($"Unknown user interface {ui}. Available: {InWindows}, {InTerminal}.");
                return 2;
        }
    }

    private static bool _isTerminal;

    private static int RunInTerminal()
    {
        if (Portable.Windows.On.TerminalHost.Elsewhere != null || SixSeven.Tui.Terminal.IsInteractive(out var reason))
        {
            _isTerminal = true;
            return Portable.Windows.On.TerminalHost.Run(Show);
        }
        Console.Error.WriteLine(reason);
        return 2;
    }

    private static int List(SessionStore sessions, string? computer)
    {
        var (all, those) = computer == null ? (sessions.All(), sessions.Drafts()) : sessions.On(computer);
        var drafts = those.ToList();
        if (all.Count + drafts.Count == 0) Console.WriteLine($"No sessions{(computer == null ? "" : $" on {computer}")}.");
        foreach (var s in all)
        {
            Console.WriteLine($"{s.Name}: {s.Project}, {SessionProcess.StateOf(s)}, since {s.Started:g}{(s.People.Count > 0 ? $", with {string.Join(", ", s.People.Select(p => $"{p.Name} ({p.Ui})"))}" : "")}");
            foreach (var d in drafts.Where(d => d.Session == s.Name && d.Begun == s.Started.Ticks).ToList()) { drafts.Remove(d); Tell(d, ""); }
        }
        // The process of a draft may have been away when its session was ended.
        foreach (var d in drafts) Tell(d, ", session ended");
        return 0;

        static void Tell(Draft d, string more) => Console.WriteLine($"  {d.Name}: {(d.IsOfAgent ? "proposal" : "draft")} “{d.About}” of {d.By}, {(d.State != DraftState.Ready ? $"in progress since {d.Started:g}" : $"{(d.IsOfAgent ? "pending" : "ready")} since {d.Since:g}")}{more}");
    }

    private static int Show()
    {
        using var runtime = CreateRuntime();
        return _shell!.Run(runtime, new(_project, _session, _person, _bus, Apps, _isTerminal));
    }

    private static EngineeringRuntime CreateRuntime() => _data == null ? new() :
        new(new Settings(Path.Combine(_data, "settings")), Path.Combine(_data, "apps"));

    private static int Headless()
    {
        if (_session != null || _isAttaching || _bus != null || Apps.Count > 0 || _shellPath != null)
        {
            Console.Error.WriteLine("Use --headless alone or with a project and --data.");
            return 2;
        }
        using var runtime = CreateRuntime();
        if (_project != null) runtime.Open(_project);
        Console.WriteLine(runtime.Project == null ? "Runtime ready." : $"Project open. Devices: {runtime.Project.DefaultInstallation.AllDevices.Count}");
        return 0;
    }
}
