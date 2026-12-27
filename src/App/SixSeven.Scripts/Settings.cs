using System.Globalization;
using SixSeven.Bus;

namespace SixSeven.Scripts;

/// <summary>Something in the command line is not right.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>What was asked for on the command line.</summary>
internal sealed record Settings
{
    public const string Usage = """
        Runs scripts in KNX projects, without a window.

        SixSeven.Scripts run <script> <project.knxproj> [options]
        SixSeven.Scripts run <script> --session <name> [options]
            <script>: name of a saved script, a file with the extension .js, or - for the standard input.
            project:<name> is a script of the project, global:<name> a global script.
            Without --apply or --to the project is not changed, and nothing is written to the bus.
            The result lists the planned changes.
              --apply                     apply the changes to the file (with a backup copy) or to the session
                                          (as a proposal, unless the invitation allows direct changes)
              --to <file>                 apply the changes and save the project to another file;
                                          an existing file requires --replace
              --param <name>=<value>      value of a script parameter; can be repeated
              --out <folder>              folder for the files of the script (default: current folder)
              --replace                   overwrite existing files (default: a number is added to the name)
              --check                     change nothing and write no files;
                                          exit code 3 if the script would change the project
              --json                      print the result as JSON
            For a project file:
              --bus read|write            bus access of the script (default: none)
                                          read   receive telegrams, read values and devices
                                          write  also send values and restart devices
              --interface <address>       connection to the bus: 192.168.1.10, 192.168.1.10:3671, tcp:192.168.1.10,
                                          routing or usb

        SixSeven.Scripts list [project.knxproj]             list the saved scripts, and those of the project
        SixSeven.Scripts show <script> [project.knxproj]    print the code of a script
            list and show also accept --session <name> instead of a project file.
        SixSeven.Scripts api [type]                         print the script API as TypeScript
        SixSeven.Scripts sessions                           list the projects that are open in sessions

        SixSeven.Scripts mcp [options]
            Server for AI agents (Model Context Protocol, standard input and output). An agent works in the sessions
            of the program, and its access is set there.
              --folder <folder>           project folder, to open and save projects (default: current folder)
              --out <folder>              folder for the files of scripts (default: "script files" in the project folder)
              --catalog <folder>          folder of the product catalog (default: catalog of the program)
              --journal <folder>          folder for the journal of bus operations

        For run and mcp:
              --session <name>            use only the project of this session, or a draft of it, for example house+1;
                                          on another computer (ssh): house@computer
              --invitation <code>         invitation of an agent or a script from the window; sets its owner and access
                                          (default: no owner, changes are proposals)
              --as <name>                 name shown in the session (default for an agent: name of its program)
              --time <seconds>            maximum computing time of a script (default: 60)
              --scripts <folder>          folder of the saved scripts

        Secrets are read from environment variables. They are not visible in the process list or to agents:
              KNX_PROJECT_PASSWORD        password of the project
              KNX_BUS_USER, KNX_BUS_PASSWORD, KNX_BUS_CODE    for a secure interface; only for run
              KNX_BUS_BACKBONE_KEY        for secure routing (Base64); only for run

        Exit codes: 0 success, 1 error, 2 invalid command line, 3 the script would change the project (--check).
        """;

    public string Command { get; init; } = "";
    public IReadOnlyList<string> Names { get; init; } = [];
    public string? Session { get; init; }
    /// <summary>What the window has given for this agent. The session knows by it whose agent it is, and what it may do.</summary>
    public string? Invitation { get; init; }
    /// <summary>The name in sessions.</summary>
    public string? Person { get; init; }
    public string? To { get; init; }
    public string? Out { get; init; }
    public string Folder { get; init; } = Environment.CurrentDirectory;
    public string? Scripts { get; init; }
    public string? Catalog { get; init; }
    public string? Journal { get; init; }
    /// <summary>Where the sessions are; for tests.</summary>
    public string? Sessions { get; init; }
    public bool IsApplying { get; init; }
    public bool IsReplacing { get; init; }
    public bool IsCheck { get; init; }
    public bool IsJson { get; init; }
    public Dictionary<string, object?> Parameters { get; } = [];
    public BusAccess Bus { get; init; }
    /// <summary>The way to the bus, as it was written.</summary>
    public string? Interface { get; init; }
    /// <summary>Something was said of the bus.</summary>
    public bool HasBus { get; init; }
    public TimeSpan Time { get; init; } = TimeSpan.FromMinutes(1);

    public static string? ProjectPassword => Environment.GetEnvironmentVariable("KNX_PROJECT_PASSWORD");

    public static Settings Read(string[] args)
    {
        if (args.Length == 0) return new() { Command = "help" };
        var (s, names) = (new Settings { Command = args[0] }, new List<string>());
        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            string Next() => ++i < args.Length ? args[i] : throw new UsageException($"{option} requires a value.");
            switch (option)
            {
                case "--session": s = s with { Session = Next() }; break;
                case "--invitation": s = s with { Invitation = Next() }; break;
                case "--as": s = s with { Person = Next() is { } name && !string.IsNullOrWhiteSpace(name) ? name.Trim() : throw new UsageException("--as requires a name.") }; break;
                case "--apply": s = s with { IsApplying = true }; break;
                case "--to": s = s with { To = Path.GetFullPath(Next()) }; break;
                case "--out": s = s with { Out = Path.GetFullPath(Next()) }; break;
                case "--folder": s = s with { Folder = Path.GetFullPath(Next()) }; break;
                case "--scripts": s = s with { Scripts = Path.GetFullPath(Next()) }; break;
                case "--catalog": s = s with { Catalog = Path.GetFullPath(Next()) }; break;
                case "--journal": s = s with { Journal = Path.GetFullPath(Next()) }; break;
                case "--sessions-in": s = s with { Sessions = Path.GetFullPath(Next()) }; break;
                case "--replace": s = s with { IsReplacing = true }; break;
                case "--check": s = s with { IsCheck = true }; break;
                case "--json": s = s with { IsJson = true }; break;
                case "--param":
                    var pair = Next().Split('=', 2);
                    if (pair.Length < 2 || pair[0].Length == 0) throw new UsageException("--param requires a name and a value, for example line=1.1.");
                    s.Parameters[pair[0]] = pair[1];
                    break;
                case "--bus":
                    var bus = Next();
                    s = s with { HasBus = true };
                    // An agent has nothing of it, so that is no mistake in the settings of its client.
                    if (s.Command != "mcp") s = s with { Bus = bus switch { "read" => BusAccess.Read, "write" => BusAccess.Write, "none" => BusAccess.None, _ => throw new UsageException($"--bus must be read or write, not {bus}.") } };
                    break;
                case "--interface": s = s with { Interface = Next(), HasBus = true }; break;
                case "--time":
                    if (!double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds is not (> 0 and <= 86_400)) throw new UsageException("--time must be a number of seconds greater than 0, maximum 86400.");
                    s = s with { Time = TimeSpan.FromSeconds(seconds) };
                    break;
                case { Length: > 1 } when option[0] == '-': throw new UsageException($"Unknown option {option}.");
                default: names.Add(option); break;
            }
        }
        if (s is { HasBus: true, Session: not null, Command: "run" }) throw new UsageException("--bus and --interface require a project file. In a session the connection and the bus access are set in the program.");
        if (s is { Bus: not BusAccess.None, Interface: null }) throw new UsageException("--bus requires --interface.");
        // What is wrong is said before anything is done.
        if (s is { Command: "run", Interface: { } way and not "usb" }) WayTo(way);
        if (s is { Invitation: not null, Session: null, Command: "run" }) throw new UsageException("--invitation requires --session.");
        return s with { Names = names };
    }

    /// <summary>The way to the bus that is meant with a short text.</summary>
    internal static BusWay WayTo(string text)
    {
        if (text == "routing") return new(BusKind.Routing, "Routing") { Host = "224.0.23.12" };
        if (text == "usb") return UsbInterface.All().Select(BusWay.To).FirstOrDefault() ?? throw new UsageException("No KNX USB interface found.");
        var isTcp = text.StartsWith("tcp:", StringComparison.Ordinal);
        var parts = (isTcp ? text[4..] : text).Split(':');
        var port = 3671;
        if (parts.Length > 2 || parts[0].Length == 0 || parts.Length == 2 && !(int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is > 0 and < 65536)) throw new UsageException($"{text} is not a valid interface address.");
        return new(BusKind.Tunnel, parts[0]) { Host = parts[0], Port = port, IsTcp = isTcp };
    }

    private static string? Secret(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    /// <summary>The same way with what the user has put into the environment for it. That is for scripts that they start themselves.</summary>
    internal static BusWay WithSecrets(BusWay way) => way.Kind switch
    {
        BusKind.Tunnel => way with
        {
            Password = Secret("KNX_BUS_PASSWORD"), Code = Secret("KNX_BUS_CODE"),
            User = Secret("KNX_BUS_USER") is { } user ? byte.TryParse(user, NumberStyles.None, CultureInfo.InvariantCulture, out var u) ? u : throw new UsageException("KNX_BUS_USER must be a number between 1 and 127, for example 2.") : (byte)2,
        },
        BusKind.Routing => way with { BackboneKey = Secret("KNX_BUS_BACKBONE_KEY") },
        _ => way,
    };
}
