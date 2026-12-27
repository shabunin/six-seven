using System.Text;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

internal static class Program
{
    public const string Name = "SixSeven.Scripts";

    public static async Task<int> Main(string[] args)
    {
        StandardStreams.UseUtf8();
        using var stop = new CancellationTokenSource();
        // The first time it ends the script in good order, and the second time the program.
        Console.CancelKeyPress += (_, e) => { if (!stop.IsCancellationRequested) { e.Cancel = true; stop.Cancel(); } };
        try
        {
            var s = Settings.Read(args);
            return s.Command switch
            {
                "run" => await Run(s, Console.Out, Console.Error, stop.Token),
                "list" => await List(s, Console.Out, stop.Token),
                "show" => await Show(s, Console.Out, stop.Token),
                "api" => Api(s, Console.Out),
                "sessions" => await Sessions(s, Console.Out),
                "mcp" => await AgentServer.Serve(s, stop.Token),
                "help" or "--help" or "-h" => Say(Settings.Usage),
                var other => throw new UsageException($"Unknown command {other}."),
            };
        }
        catch (UsageException e) { Console.Error.WriteLine($"{e.Message} See {Name} --help."); return 2; }
        catch (Exception e) when (e is ScriptMistake or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException) { Console.Error.WriteLine(e.Message); return 1; }
    }

    private static int Say(string text) { Console.WriteLine(text); return 0; }

    // ------------------------------------------------------------ run

    /// <param name="starting">Starts the process of a draft. Tests have it in their own process.</param>
    internal static async Task<int> Run(Settings s, TextWriter to, TextWriter errors, CancellationToken cancel, Action<SessionStore, string>? starting = null)
    {
        var (name, file) = (s.Names, s.Session) switch
        {
            ([var script], not null) => (script, null),
            ([var script, var path], null) => (script, path),
            (_, not null) => throw new UsageException("run with --session requires a script and no project file."),
            _ => throw new UsageException("run requires a script and a project file, or --session."),
        };
        if (s.Session != null && s.To != null) throw new UsageException("--to requires a project file.");
        if (s.IsCheck && (s.IsApplying || s.To != null)) throw new UsageException("--check cannot be combined with --apply or --to.");
        // What the script has sent until then could not be taken back.
        if (s.To != null && OpenProject.WhyNotSaveAs(s.To, s.IsReplacing) is { } not) throw new ScriptMistake(not);
        await using var projects = new Projects(s, "Script");
        if (starting != null) projects.Starting = starting;
        var given = Given(projects, name);
        var isReal = s.IsApplying || s.To != null;
        // A person has started this, so it may open the file itself. An agent cannot.
        var way = file != null && s.Interface is { } at ? Settings.WithSecrets(Settings.WayTo(at)) : null;
        await using var bus = way == null ? null : new BusStation();
        using var own = file != null ? OpenFile(projects, file, bus) : null;
        var project = own ?? (isReal ? await projects.Get(s.Session, cancel) : await projects.GetToLook(s.Session, cancel));
        // It may be one that is kept in the project.
        var (title, code, place) = given ?? await project.Scripts(all => Kept(all, name) is var k ? (k.Title, k.Code, (ScriptPlace?)k.Place) : default, cancel);
        if (bus != null) await Connect(bus, way!, cancel);
        var request = new ScriptRequest(code)
        {
            Name = title, Place = place, Mode = isReal ? ScriptMode.Apply : ScriptMode.Trial, Parameters = s.Parameters, Bus = s.Bus, Limits = new() { Time = s.Time }, Cancellation = cancel,
            // Who waits wants to see that it goes on.
            Written = s.IsJson ? null : l => (l.Kind == LineKind.Info ? to : errors).WriteLine(Report.Line(l)),
        };
        ScriptResult result;
        (project, result) = isReal && own == null ? await projects.Apply(project, request, false, title, null, cancel) : (project, await project.Run(request));
        IReadOnlyList<string> written = [];
        SavedProject? saved = null;
        if (result.IsOk)
        {
            if (!s.IsCheck) written = Report.Write(result, s.Out ?? Environment.CurrentDirectory, s.IsReplacing);
            if (s.To != null) saved = await project.Save(s.To, s.IsReplacing);
            else if (s.IsApplying && s.Session == null && result.IsApplied) saved = await project.Save(null, true);
        }
        if (result.IsApplied && project.Draft is { IsOfAgent: true } draft) (s.IsJson ? errors : to).WriteLine($"The changes are in the proposal {draft.Name}. They are applied to the project when the proposal is accepted in the window.");
        // This program is over in a moment, and what waits here would be lost.
        var missing = s.Session != null && result.IsApplied ? await project.Arrive(TimeSpan.FromSeconds(30)) : null;
        if (missing != null) errors.WriteLine($"The changes were not completely transferred to the session. {missing}");
        if (s.IsJson) to.WriteLine(Report.Json(result, written));
        else
        {
            (result.IsOk ? to : errors).WriteLine(Report.Full.Of(result, written, false, own != null));
            if (saved != null) to.WriteLine(Saved(saved));
        }
        return !result.IsOk || missing != null ? 1 : s.IsCheck && result.ChangeCount > 0 ? 3 : 0;
    }

    private static OpenProject OpenFile(Projects projects, string file, IBusStation? bus)
    {
        if (!File.Exists(file)) throw new ScriptMistake($"Project {file} does not exist.");
        try { return OpenProject.Open(Path.GetFullPath(file), Settings.ProjectPassword, projects.Library, bus, () => projects.Products); }
        catch (PasswordException e) { throw new ScriptMistake(e.IsWrong ? $"The password in KNX_PROJECT_PASSWORD is not valid for {Path.GetFileName(file)}." : $"{Path.GetFileName(file)} is protected by a password. Set it in the environment variable KNX_PROJECT_PASSWORD."); }
    }

    /// <summary>Connects a script to the bus. It has that connection for itself.</summary>
    private static async Task Connect(BusStation station, BusWay way, CancellationToken cancel)
    {
        var done = new TaskCompletionSource<BusInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        station.Changed += i => { if (i.State is not BusState.Connecting) done.TrySetResult(i); };
        station.Open(way);
        // Without a connection a script that needs none still runs, and one that does says why it cannot.
        try { if (await done.Task.WaitAsync(TimeSpan.FromSeconds(20), cancel) is { IsOn: false, Error: { } why }) Console.Error.WriteLine($"No connection to the bus: {why}"); }
        catch (TimeoutException) { Console.Error.WriteLine($"No response from {way.Name} yet."); }
    }

    /// <summary>What there is to say about a file that was saved.</summary>
    internal static string Saved(SavedProject s) => $"Saved: {s.Path}{(s.Backup == null ? "" : $"\nBackup of the previous version: {s.Backup}")}" +
        (s.HasLostSignature ? "\nThe project was signed by ETS. The saved file has no signature, and ETS may reject it on import." : "");

    /// <summary>The script from the standard input or from a file. Null when one is meant that is saved.</summary>
    private static (string Title, string Code, ScriptPlace? Place)? Given(Projects projects, string name)
    {
        if (name == "-") return ("script", Console.In.ReadToEnd(), null);
        if (!File.Exists(name) || !name.EndsWith(".js", StringComparison.OrdinalIgnoreCase) && projects.Library.Find(name) != null) return null;
        var code = File.ReadAllText(name, Encoding.UTF8);
        return (ScriptHeader.Read(code).Name ?? Path.GetFileNameWithoutExtension(name), code, null);
    }

    private static SavedScript Kept(SavedScripts all, string name) => all.Find(name) ?? throw new ScriptMistake($"Script {name} does not exist, neither as a saved script nor as a file.");

    // ------------------------------------------------------------ looking

    internal static async Task<int> List(Settings s, TextWriter to, CancellationToken cancel)
    {
        if (s.Names.Count > 1) throw new UsageException("list accepts one project file at most.");
        foreach (var script in await Look(s, s.Names.FirstOrDefault(), all => all.All(), cancel)) to.WriteLine(Told(script));
        return 0;
    }

    /// <summary>Looks at the saved scripts. Those that are kept in a project are among them when one is named.</summary>
    private static async Task<T> Look<T>(Settings s, string? file, Func<SavedScripts, T> look, CancellationToken cancel)
    {
        if (file != null && s.Session != null) throw new UsageException("A project file cannot be combined with --session.");
        if (file == null && s.Session == null) return look(new(null, new(s.Scripts)));
        await using var projects = new Projects(s, "Script");
        using var own = file != null ? OpenFile(projects, file, null) : null;
        return await (own ?? await projects.GetToLook(s.Session, cancel)).Scripts(look, cancel);
    }

    /// <summary>What a script is, and what it wants to know.</summary>
    /// <param name="isShort">In one line. Whoever wants to know more reads its header.</param>
    internal static string Told(SavedScript s, bool isShort = false)
    {
        if (isShort) return $"{s.Key}: {(s.Title == s.Name ? s.Header.Description.Split('\n')[0] : s.Title)}{(s.Header.Parameters.Count == 0 ? "" : $" ({string.Join(", ", s.Header.Parameters.Select(p => p.IsRequired ? p.Name : $"{p.Name}?"))})")}{(s.Place == ScriptPlace.Global ? " – of the user" : "")}";
        var b = new StringBuilder(s.Key);
        if (s.Title != s.Name) b.Append(" – ").Append(s.Title);
        if (s.IsSample) b.Append(" (sample)");
        foreach (var line in s.Header.Description.Split('\n', StringSplitOptions.RemoveEmptyEntries)) b.Append("\n    ").Append(line);
        foreach (var p in s.Header.Parameters) b.Append($"\n      {p.Name}: {p.Type.ToString().ToLowerInvariant()}{(p.Choices.Count > 0 ? $" ({string.Join(", ", p.Choices)})" : "")}{(p.IsRequired ? ", required" : p.Default!.Length == 0 ? ", optional" : $" = {p.Default}")}{(p.Text.Length > 0 ? $" – {p.Text}" : "")}");
        return b.ToString();
    }

    internal static async Task<int> Show(Settings s, TextWriter to, CancellationToken cancel)
    {
        if (s.Names is not ([_] or [_, _])) throw new UsageException("show requires the name of a script. A project file is optional.");
        var name = s.Names[0];
        to.WriteLine((await Look(s, s.Names.ElementAtOrDefault(1), all => all.Find(name), cancel) ?? throw new ScriptMistake($"Script {name} does not exist.")).Code);
        return 0;
    }

    private static int Api(Settings s, TextWriter to)
    {
        to.WriteLine(s.Names.Count == 0 ? TypeScript.Declare() : string.Join("\n", s.Names.Select(n => Declared(n))));
        return 0;
    }

    /// <summary>The declaration of a type.</summary>
    internal static string Declared(string name, bool isShort = false) => TypeScript.Types.Prepend(TypeScript.Globals).FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } type ? TypeScript.Declare(type, isShort)
        : throw new ScriptMistake($"Unknown type {name}. Available: {string.Join(", ", TypeScript.Types.Select(t => t.Name))}.");

    private static async Task<int> Sessions(Settings s, TextWriter to)
    {
        await using var projects = new Projects(s, "Script");
        var (all, drafts) = projects.InSessions();
        foreach (var one in all) to.WriteLine($"{one.Name}: {one.Project}{(one.IsChanged ? ", not saved" : "")}{(one.People.Count > 0 ? $", with {string.Join(", ", one.People.Select(p => p.Name))}" : "")}");
        foreach (var d in drafts) to.WriteLine($"{d.Name}: {(d.IsOfAgent ? "proposal" : "draft")} “{d.About}” of {d.By}{(d.State == DraftState.Ready ? ", ready" : "")}");
        if (all.Count == 0) to.WriteLine("No sessions. Start one in the program with the menu Session.");
        return 0;
    }
}
