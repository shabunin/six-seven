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
            <script> is the name of a saved script, a file that ends with .js, or - for the standard input.
            project:<name> is a script that is kept in the project, and global:<name> one that is not.
            Without --apply or --to it is only a try, and shows what would change.
              --apply                     makes the changes: in the file, of which a copy is kept, or in the session. There they are
                                          a proposal, unless the script was invited to change the project itself
              --to <file>                 makes the changes and saves the project as another file; one that is there needs --replace
              --param <name>=<value>      a value for a parameter of the script; can be given more than once
              --out <folder>              where the files of the script go (this folder, if it is not given)
              --replace                   lets them write over files that are there; without it the new ones get a number
              --check                     only a try, and the exit code is 3 when something would change
              --json                      prints the result as JSON
            For a project from a file:
              --bus read|write            what the script may do on the bus (nothing, if it is not given):
                                          read   listen, and ask devices
                                          write  send values and restart devices too
              --interface <address>       the way to the bus: 192.168.1.10, 192.168.1.10:3671, tcp:192.168.1.10, routing or usb

        SixSeven.Scripts list [project.knxproj]             the saved scripts, and those that are kept in the project
        SixSeven.Scripts show <script> [project.knxproj]    the code of one. For both, --session can be in place of the file
        SixSeven.Scripts api [type]                         what scripts can use, as TypeScript
        SixSeven.Scripts sessions                           the projects that are open in sessions

        SixSeven.Scripts mcp [options]     a server for AI agents (Model Context Protocol, standard input and output).
                                          The agent works in sessions of the program, and the user says there what it may do
              --folder <folder>           where the agent finds projects and may save them (this folder, if it is not given)
              --out <folder>              where the files of scripts go ("script files" in the folder, if it is not given)
              --catalog <folder>          where the catalog of products is kept (that of the program, if it is not given)
              --journal <folder>          where it is written down what was done on the bus

        For run and mcp:
              --session <name>            only the project that is open in this session of the program, or a draft of it, as house+1.
                                          One on another computer that ssh can reach is house@computer
              --invitation <code>         what the window gives for an agent or a script that somebody invites. It belongs to them then,
                                          and may do what they have said. Without it, it has no owner, and its changes are proposals
              --as <name>                 what it is called in the session. An agent has the name of its program, if it is not given
              --time <seconds>            how long a script may compute (60)
              --scripts <folder>          where the saved scripts are

        Secrets are read from the environment, so that they are in no list of processes and no agent sees them:
              KNX_PROJECT_PASSWORD        the password of the project
              KNX_BUS_USER, KNX_BUS_PASSWORD, KNX_BUS_CODE    for a secure interface; only for run
              KNX_BUS_BACKBONE_KEY        for secure routing (Base64); only for run

        The exit code is 0 when all is well, 1 when the script or the project has failed, 2 for a wrong command line.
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
            string Next() => ++i < args.Length ? args[i] : throw new UsageException($"{option} needs a value.");
            switch (option)
            {
                case "--session": s = s with { Session = Next() }; break;
                case "--invitation": s = s with { Invitation = Next() }; break;
                case "--as": s = s with { Person = Next() is { } name && !string.IsNullOrWhiteSpace(name) ? name.Trim() : throw new UsageException("--as needs a name.") }; break;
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
                    if (pair.Length < 2 || pair[0].Length == 0) throw new UsageException("--param needs a name and a value, as line=1.1.");
                    s.Parameters[pair[0]] = pair[1];
                    break;
                case "--bus":
                    var bus = Next();
                    s = s with { HasBus = true };
                    // An agent has nothing of it, so that is no mistake in the settings of its client.
                    if (s.Command != "mcp") s = s with { Bus = bus switch { "read" => BusAccess.Read, "write" => BusAccess.Write, "none" => BusAccess.None, _ => throw new UsageException($"--bus is read or write, and not {bus}.") } };
                    break;
                case "--interface": s = s with { Interface = Next(), HasBus = true }; break;
                case "--time":
                    if (!double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds is not (> 0 and <= 86_400)) throw new UsageException("--time is a number of seconds.");
                    s = s with { Time = TimeSpan.FromSeconds(seconds) };
                    break;
                case { Length: > 1 } when option[0] == '-': throw new UsageException($"There is no option {option}.");
                default: names.Add(option); break;
            }
        }
        if (s is { HasBus: true, Session: not null, Command: "run" }) throw new UsageException("--bus and --interface are for a project from a file. In a session the user says what a script may do on the bus, and the session has the connection.");
        if (s is { Bus: not BusAccess.None, Interface: null }) throw new UsageException("--bus needs --interface, which says how the bus is reached.");
        // What is wrong is said before anything is done.
        if (s is { Command: "run", Interface: { } way and not "usb" }) WayTo(way);
        if (s is { Invitation: not null, Session: null, Command: "run" }) throw new UsageException("--invitation needs --session.");
        return s with { Names = names };
    }

    /// <summary>The way to the bus that is meant with a short text.</summary>
    internal static BusWay WayTo(string text)
    {
        if (text == "routing") return new(BusKind.Routing, "Routing") { Host = "224.0.23.12" };
        if (text == "usb") return UsbInterface.All().Select(BusWay.To).FirstOrDefault() ?? throw new UsageException("There is no KNX interface at a USB port.");
        var isTcp = text.StartsWith("tcp:", StringComparison.Ordinal);
        var parts = (isTcp ? text[4..] : text).Split(':');
        var port = 3671;
        if (parts.Length > 2 || parts[0].Length == 0 || parts.Length == 2 && !(int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is > 0 and < 65536)) throw new UsageException($"{text} is not the address of an interface.");
        return new(BusKind.Tunnel, parts[0]) { Host = parts[0], Port = port, IsTcp = isTcp };
    }

    private static string? Secret(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    /// <summary>The same way with what the user has put into the environment for it. That is for scripts that they start themselves.</summary>
    internal static BusWay WithSecrets(BusWay way) => way.Kind switch
    {
        BusKind.Tunnel => way with
        {
            Password = Secret("KNX_BUS_PASSWORD"), Code = Secret("KNX_BUS_CODE"),
            User = Secret("KNX_BUS_USER") is { } user ? byte.TryParse(user, NumberStyles.None, CultureInfo.InvariantCulture, out var u) ? u : throw new UsageException("KNX_BUS_USER is a number, as 2.") : (byte)2,
        },
        BusKind.Routing => way with { BackboneKey = Secret("KNX_BUS_BACKBONE_KEY") },
        _ => way,
    };
}
