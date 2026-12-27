using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SixSeven.Bus;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Api;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

/// <summary>
/// What an agent can do. Each answer is a text that says what has happened, and what can be done when it went wrong. All tools
/// are always there, for what an agent may do can change at any time. The session says that, and not this program. An agent
/// reads these descriptions again and again, so they are short, see ToolTests.
/// </summary>
internal sealed partial class AgentTools(Settings settings, Projects projects)
{
    private const string WhichProject = "Its name: \"house\" for a session, \"house+1\" for a proposal, \"house.knxproj\" for a file. Not needed when there is only one.";
    private const string OfProject = "As in describe_project.";
    /// <summary>How often variables are shown in one run.</summary>
    private const int MostStops = 30;
    /// <summary>More lines are not shown of one list.</summary>
    private const int MostShown = 100;

    private readonly Report _report = new();

    private string OutFolder => settings.Out ?? Path.Combine(projects.Folder, "script files");

    // ------------------------------------------------------------ projects

    [McpServerTool(Name = "describe_project", Title = "Describe a project", ReadOnly = true, OpenWorld = false)]
    [Description("Shows a project: its lines, devices, groups and rooms, what is unfinished, who is there, what you may do, and what the user has selected. Without project, and when there are several, it lists them.")]
    public Task<CallToolResult> DescribeProject([Description(WhichProject)] string? project = null, CancellationToken cancel = default) => Answer(async () =>
    {
        if (string.IsNullOrWhiteSpace(project) && projects.Usable.Count > 1) return List();
        var p = await projects.Get(project, cancel);
        var r = await p.Run(new(Resource("describe.js")) { Name = "describe", Limits = new() { Time = settings.Time }, Cancellation = cancel });
        if (!r.IsOk) throw new ScriptMistake($"The project cannot be described: {r.Error}");
        await p.HaveSeen();
        var b = new StringBuilder(r.Value).Append("\n\n");
        if (p.Draft is { } own) b.AddLine($"This is {own.Name}, the {(own.IsOfAgent ? "proposal" : "draft")} “{own.About}” of {own.By}. Nothing of it is in {own.Session} itself before the user accepts it.");
        else b.AddLine($"This is the session {p.Session}. {(p.FilePath == null ? "It has no file yet." : p.IsChanged ? "There are changes that are not saved." : "All is saved.")}{(p.Others.Count > 0 ? $" Also here: {string.Join(", ", p.Others)}." : "")}");
        b.AddLine($"You are {p.Me}. {p.Level}{MoreRights(p)}");
        foreach (var d in p.Drafts) b.AddLine(d.Name == p.Proposal?.Name ? $"{About(d)} of yours{(p.May.Project == Right.Draft ? $". What you do in {p.Session} goes into it." : "")}" : $"{About(d)} of {d.By}");
        foreach (var a in p.Apps) b.AddLine($"App {a.Number} is open for you: {a.What}{(a.Draft > 0 ? ", in your proposal" : "")}.");
        if (await p.Steps() is { Count: > 0 } steps) b.AddLine($"undo takes back, the newest first: {string.Join("; ", steps.Take(5))}{(steps.Count > 5 ? $"; and {steps.Count - 5} more" : "")}");
        await AddSelection(b, p);
        return b.ToString().TrimEnd() + await News(p);
    });

    /// <summary>Who can let an agent do more, for when the user asks for it.</summary>
    private static string MoreRights(OpenProject p) => p.May == AgentLevel.Full ? "" : p.Owner is { } owner ? $" Only {owner} can give you more, in the panel Session of the program." : " You have no owner. Somebody can take you over in the panel Session of the program, and give you more there.";

    private static async Task AddSelection(StringBuilder to, OpenProject p)
    {
        const int most = 20;
        if (await p.Selection() is { Count: > 0 } all) to.AddLine($"The user has selected: {string.Join("; ", all.Take(most))}{(all.Count > most ? $"; and {all.Count - most} more" : "")}");
    }

    private static string About(Draft d) => $"{d.Name}: {(d.IsOfAgent ? "proposal" : "draft")} “{d.About}”, {(d.State == DraftState.Ready ? $"waits for the user since {d.Since:g}" : $"at work since {d.Started:g}")}";

    private string List()
    {
        var b = new StringBuilder();
        var (sessions, drafts) = projects.InSessions();
        foreach (var s in sessions)
        {
            b.AddLine($"{s.Name} – session of {s.Project}{(s.IsChanged ? ", not saved" : "")}{(s.People.Count > 0 ? $", with {string.Join(", ", s.People.Select(p => p.Name))}" : "")}");
            foreach (var d in drafts.Where(d => d.Session == s.Name)) b.AddLine($"  {About(d)} of {d.By}");
        }
        foreach (var f in projects.Files(sessions)) b.AddLine(f);
        return b.ToString().TrimEnd();
    }

    [McpServerTool(Name = "undo", Title = "Undo a step", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Takes back your last step, which is all that one script has changed. Steps of others stay.")]
    public Task<CallToolResult> Undo([Description(OfProject)] string? project = null, [Description("Withdraws your whole proposal.")] bool all = false, CancellationToken cancel = default) => Answer(async () =>
    {
        var p = await projects.GetToLook(project, cancel);
        if (all)
        {
            if (p.Draft == null) p = p.Proposal is { } mine ? await projects.Get(mine.Name, cancel) : throw new ScriptMistake("You have no proposal here. Without all your steps are taken back one by one.");
            var gone = p.Draft!;
            await p.Withdraw();
            return $"Your proposal “{gone.About}” is withdrawn.";
        }
        var (what, isDone) = await p.Undo();
        if (what == null) return $"There is no step of yours to take back.{await News(p)}";
        if (isDone && p.Draft is { IsOfAgent: true } draft && !await p.Propose()) return $"Taken back: {what}. Nothing is left in your proposal “{draft.About}”, so it is withdrawn.";
        return $"{(isDone ? "Taken back" : "Not taken back")}: {what}{await News(p)}";
    });

    [McpServerTool(Name = "save_project", Title = "Save a project", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Saves the project into its file, for all who are in the session. The first time a copy of what was in the file is kept.")]
    public Task<CallToolResult> SaveProject([Description(OfProject)] string? project = null, [Description("A new file that the project belongs to from now on, as \"new house.knxproj\". A project without a file needs it.")] string? file = null, CancellationToken cancel = default) => Answer(async () =>
    {
        var p = await projects.GetItself(project, cancel);
        if (p.Forbidden is { } why) throw new ScriptMistake($"{why} The user saves the project, when they have accepted what you propose.");
        if (file != null && p.Computer != null) throw new ScriptMistake($"The session is on {p.Computer}. Only the user can choose another file there.");
        return Program.Saved(await p.Save(file == null ? null : projects.PathOf(file))) + await News(p);
    });

    [McpServerTool(Name = "changes", Title = "What is new in a project", ReadOnly = true, OpenWorld = false)]
    [Description("Tells what others have changed since you looked last, what has become of your proposals, and what the user has selected now.")]
    public Task<CallToolResult> Changes([Description(OfProject)] string? project = null, [Description("All steps from this number on, yours too.")] long? since = null, [Description("Waits so long for something new, up to 60.")] double wait_seconds = 0,
        IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancel = default) => Answer(async () =>
    {
        const int most = 40;
        var p = await projects.GetItself(project, cancel);
        if (since == null && wait_seconds > 0)
        {
            progress?.Report(new() { Progress = 0, Message = "Wait for something new" });
            await p.Wait(TimeSpan.FromSeconds(Math.Min(wait_seconds, 60)), cancel);
        }
        var news = await p.Changes(since - 1, most);
        var b = new StringBuilder();
        foreach (var s in news.Steps) b.AddLine(s);
        if (news.More > 0) b.AddLine($"… and {news.More} more. Go on with since {news.Last + 1}.");
        if (news.Steps.Count == 0) b.AddLine("No steps are new.");
        await AddSelection(b, p);
        return b.ToString().TrimEnd() + await News(p);
    });

    // ------------------------------------------------------------ scripts

    [McpServerTool(Name = "script_api", Title = "What scripts can use", ReadOnly = true, OpenWorld = false)]
    [Description("How scripts are written, and what they can use, in TypeScript. Without types: the basics, and the names of the types.")]
    public Task<CallToolResult> ScriptApi([Description("As [\"Device\", \"GroupObject\"]; [\"all\"] for everything.")] string[]? types = null) => Answer(() => Task.FromResult(types switch
    {
        null or [] => $"{Resource("Guide.md")}\n\n{TypeScript.Declare(TypeScript.Globals, true)}\n{Program.Declared("Project", true)}\nOther types: {string.Join(", ", TypeScript.Types.Select(t => t.Name).Where(n => n != "Project"))}",
        _ when types.Contains("all") => TypeScript.Declare(true),
        _ => string.Join("\n", types.Distinct().Select(t => Program.Declared(t, true))),
    }));

    [McpServerTool(Name = "run_script", Title = "Run a script", ReadOnly = false, Destructive = true, OpenWorld = true)]
    [Description("Runs JavaScript in a project, for questions and for changes. All changes of a script are one step, and when it fails none of them stays. So put what belongs together into one script. What it sends to the bus cannot be taken back.")]
    public Task<CallToolResult> RunScript([Description("The code.")] string? code = null, [Description("In place of code: the name of a saved script.")] string? script = null,
        [Description("try: shows what would change, and changes nothing (this is the default). apply: makes the changes. propose: makes them in a proposal, for the user to accept; so does apply when your level is Minimal.")] string mode = "try",
        [Description("What the changes are for, in a few words for the user.")] string? about = null, [Description(OfProject)] string? project = null,
        [Description("Values for the parameters of the script, as {\"line\": \"1.1\"}.")] Dictionary<string, JsonElement>? parameters = null,
        [Description("Numbers of lines. The variables are shown each time the script comes there.")] int[]? stops = null, IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancel = default) => Reply(async () =>
    {
        if (string.IsNullOrWhiteSpace(code) == string.IsNullOrWhiteSpace(script)) throw new ScriptMistake("Give either code, or in script the name of a saved one.");
        var (isReal, isProposal) = mode.Trim().ToLowerInvariant() switch { "try" => (false, false), "apply" => (true, false), "propose" => (true, true), _ => throw new ScriptMistake($"There is no mode \"{mode}\". It is try, apply or propose.") };
        var title = "script of the AI agent";
        ScriptPlace? place = null;
        if (string.IsNullOrWhiteSpace(code))
        {
            // It may be one that is kept in the project, or in the agent's own proposal.
            var saved = await (await projects.GetToLook(project, cancel)).Scripts(all => all.Find(script!), cancel) ?? throw new ScriptMistake($"There is no saved script \"{script}\". saved_scripts lists them.");
            (code, title, place) = (saved.Code, saved.Title, saved.Place);
        }
        else if (ScriptHeader.Read(code).Name is { } name) title = name;
        if (!string.IsNullOrWhiteSpace(about)) title = about.Trim();
        // What cannot be read makes no proposal.
        if (ScriptRunner.Check(code!) is { } mistake) return ($"FAILED: {mistake}\n{mistake.Excerpt}".TrimEnd(), false);
        var p = isReal ? await projects.Get(project, cancel) : await projects.GetToLook(project, cancel);
        return await Follow(projects.Jobs.Begin(title, p, null, [], j => Run(j, code!, title, place, isReal, isProposal, parameters, stops)), progress, cancel);
    });

    private async Task<string> Run(Job job, string code, string title, ScriptPlace? place, bool isReal, bool isProposal, Dictionary<string, JsonElement>? parameters, int[]? stops)
    {
        var p = job.Project;
        var (seen, count) = (new StringBuilder(), 0);
        ScriptDebug? debug = null;
        if (stops is { Length: > 0 } || code.Contains("debugger", StringComparison.Ordinal))
            debug = new(stop =>
            {
                if (++count <= MostStops) seen.AddLine(Seen(stop));
                return ScriptStep.Continue;
            }) { Breaks = [.. (stops ?? []).Distinct().Select(l => new ScriptBreak(l))] };
        var (since, lines) = (Stopwatch.StartNew(), 0);
        var request = new ScriptRequest(code)
        {
            Name = title, Place = place, Parameters = (parameters ?? []).ToDictionary(v => v.Key, v => Value(v.Value)), IsShort = true, Limits = new() { Time = settings.Time }, Cancellation = job.Soon, Debug = debug, Asking = new([], job.WaitForAnswer),
            Written = line =>
            {
                lines++;
                if (since.ElapsedMilliseconds < 500) return;
                since.Restart();
                job.Tell(0, Report.Line(line));
            },
        };
        // One question for all of it is better than one for each value. A trial tells what there will be.
        async Task<ScriptAsking> Ask(ScriptResult trial)
        {
            if (trial.SentCount > trial.ToBus.Count) throw new ScriptMistake($"The script would do {trial.SentCount} things on the bus. Nobody can look through so many: do no more than {trial.ToBus.Count} at once.");
            try { foreach (var g in trial.ToBus.GroupBy(w => w.Deed)) await p.Bus!.Ask(g.Key, title, [.. g.Select(w => w.Part)], null, () => job.WaitForAnswer(true), job.Soon); }
            finally { job.WaitForAnswer(false); }
            return new(trial.ToBus, job.WaitForAnswer);
        }
        var hasToAsk = p.May.Bus == BusRight.Ask && (code.Contains("bus", StringComparison.Ordinal) || code.Contains("import", StringComparison.Ordinal));
        var (at, r) = isReal ? await projects.Apply(p, request, isProposal, title, hasToAsk ? Ask : null, job.Soon) : (p, await p.Run(request));
        // What went to the bus stays there, also when the script has failed later.
        if (r.Mode == ScriptMode.Apply) foreach (var c in r.Changes.Where(c => c.Kind == ChangeKind.Send)) projects.Journal.Note("run_script", p, c.What, $"{c.Detail} ({title})");
        var written = r is { Mode: ScriptMode.Apply, IsOk: true, Files.Count: > 0 } ? Report.Write(r, OutFolder, false) : null;
        var text = _report.Of(r, written);
        if (count > 0) text += $"\n\nVariables at the lines:\n{seen.ToString().TrimEnd()}{(count > MostStops ? $"\n… and {count - MostStops} times more" : "")}";
        else if (stops is { Length: > 0 }) text += "\n\nThe script never came to the lines in stops.";
        if (!r.IsOk) throw new ScriptMistake(isReal && at.Forbidden is { } why && text.Contains(why, StringComparison.Ordinal) ? $"{text}\nWith the mode try you still see what a script would change." : text);
        return r.IsApplied ? text + InProposal(at) : text;
    }

    /// <summary>Says of a change that somebody has to accept it first, when that is so.</summary>
    private static string InProposal(OpenProject at) => at.Draft is { IsOfAgent: true } draft ? $"\nThis is in your proposal {draft.Name}, “{draft.About}”, and not in the project itself. The user is told in the window of the program, and decides there. You hear of it." : "";

    private static string Seen(ScriptPause at)
    {
        static string Short(string t) => t.Length <= 200 ? t : t[..200] + "…";
        var b = new StringBuilder($"  Line {at.Line}{(at.File == null ? "" : $" of {at.File}")}{(at.Frames.Count > 1 ? $" in {at.Frames[0].Name}" : "")}:");
        var any = false;
        foreach (var v in at.Scopes().SelectMany(s => s.Variables).DistinctBy(v => v.Name).Where(v => v.Kind != Scripting.ValueKind.Function).Take(25)) { any = true; b.Append($"\n    {v.Name} = {Short(v.Text)}"); }
        return any ? b.ToString() : b.Append(" no variables").ToString();
    }

    private static object? Value(JsonElement v) => v.ValueKind switch { JsonValueKind.Null or JsonValueKind.Undefined => null, JsonValueKind.String => v.GetString(), _ => v.GetRawText() };

    [McpServerTool(Name = "saved_scripts", Title = "Saved scripts", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("The scripts that the user and you keep. Without name: the list. With name: the code of one. With name and code: saves it. Its header tells what it does, see script_api.")]
    public Task<CallToolResult> SavedScripts([Description("A short name, as \"room-lights\". With \"project:\" before it, the script is kept in the project, for all who work on it.")] string? name = null, string? code = null,
        [Description("Writes over one of the user's. Only when they have agreed, and you may change the project without a question.")] bool replace = false, [Description(OfProject)] string? project = null, CancellationToken cancel = default) => Answer(async () =>
    {
        var (place, bare) = string.IsNullOrWhiteSpace(name) ? (null, "") : Scripting.SavedScripts.Read(name);
        // For the global ones no project has to be opened.
        var p = place == ScriptPlace.Project ? await projects.GetToLook(project, cancel) : await projects.Present(project, cancel);
        Task<T> In<T>(Func<Scripting.SavedScripts, T> what) => p != null ? p.Scripts(what, cancel) : Task.FromResult(what(new(null, projects.Library)));
        if (bare.Length == 0) return string.Join("\n", (await In(all => all.All())).Select(s => Program.Told(s, true)));
        if (string.IsNullOrWhiteSpace(code)) return (await In(all => all.Find(name!)) ?? throw new ScriptMistake($"There is no saved script \"{name}\".")).Code;
        // Whatever is wrong is said before a proposal begins for it.
        bare = ScriptLibrary.Checked(bare);
        if (ScriptRunner.Check(code) is { } error) throw new ScriptMistake($"It is not saved, as it cannot be read: {error}\n{error.Excerpt}".TrimEnd());
        var there = await In(all => all.At(place ?? ScriptPlace.Global, bare));
        if (place != ScriptPlace.Project && there != null && there.Code != code) await CheckMayWriteOver(there, p, project, cancel);
        if (!replace && there is { IsSample: false } && there.Code != code) throw new ScriptMistake($"There is a script \"{there.Key}\" already. Take another name, or set replace when the user has agreed.");
        var at = p;
        if (place != ScriptPlace.Project) there = projects.Library.Save(bare, code, replace);
        else if (there?.Code != code) (at, there) = await projects.Change(p!, $"Script {bare}", d => d.Scripts(all => all.Save(ScriptPlace.Project, bare, code, true), cancel), cancel);
        return $"Saved as \"{there!.Key}\".{(there.Header.Name == null ? " It has no @name in its header, so the user sees only this name." : "")}{(place == ScriptPlace.Project ? InProposal(at!) : "")}";
    });

    /// <summary>
    /// Says no when this agent may not put another script where one of the library is. The library is no part of a project, so
    /// no proposal can hold a change of it. Who may only propose adds scripts there, and leaves those that are there as they are.
    /// </summary>
    /// <param name="p">The project that the agent is in, when that is known already.</param>
    private async Task CheckMayWriteOver(SavedScript there, OpenProject? p, string? project, CancellationToken cancel)
    {
        var no = $"There is a script \"{there.Key}\" already. You may only write over one where you may change the project without a question";
        // What an agent may do is said in the session of a project. So it has to be in one for this, as for a change of the project.
        try { p ??= await projects.GetToLook(project, cancel); }
        catch (ScriptMistake e) { throw new ScriptMistake($"{no}. {e.Message} Or take another name."); }
        // When a session is over, nobody says there any more what may be done.
        if (p.WhyOver is { } over) throw new ScriptMistake($"{no}. {over}");
        if (p.May.Project == Right.Work) return;
        var inProject = p.May.Project == Right.Draft ? $", or keep it in the project as \"{Scripting.SavedScripts.InProject}{there.Name}\", where it is a proposal" : "";
        throw new ScriptMistake($"{no}, and your level is “{p.May.Name}”. Take another name{inProject}.{MoreRights(p)}");
    }

    // ------------------------------------------------------------ jobs

    [McpServerTool(Name = "job", Title = "Long work", ReadOnly = false, Destructive = true, OpenWorld = true)]
    [Description("What takes long goes on by itself as a job. This tells how it stands, waits for it, or stops it. Without id it lists them.")]
    public Task<CallToolResult> JobStatus(int? id = null, [Description("Up to 60.")] double wait_seconds = 0, [Description("soon: before the next device. now: at once, and a device that is just loaded has no program then until it is loaded again.")] string? stop = null,
        IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancel = default) => Reply(async () =>
    {
        if (id is not { } n) return (projects.Jobs.All is { Count: > 0 } all ? string.Join('\n', all.Select(j => $"{j.Id}: {j.Title} – {Word(j)}")) : "There were no jobs yet.", true);
        var job = projects.Jobs.Find(n);
        if (!string.IsNullOrWhiteSpace(stop))
        {
            job.Stop(stop.Trim().ToLowerInvariant() switch { "soon" => false, "now" => true, _ => throw new ScriptMistake($"\"{stop}\" is not possible for stop. It is soon or now.") });
            wait_seconds = Math.Max(wait_seconds, 10);
        }
        return await Follow(job, TimeSpan.FromSeconds(Math.Clamp(wait_seconds, 0, 60)), null, progress, cancel);
    });

    /// <summary>What comes of something that was just begun, if that is known soon. If not, it goes on as a job.</summary>
    private async Task<(string, bool)> Follow(Job job, IProgress<ProgressNotificationValue>? progress, CancellationToken cancel)
    {
        try { return await Follow(job, projects.Patience, projects.ForAnswer, progress, cancel); }
        // The user has stopped the agent. What it has begun ends too, where that leaves nothing half done.
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { job.Stop(false); throw; }
    }

    /// <param name="forAnswer">So long it is waited at most for a person who was asked. Null when the agent knows already that they are asked.</param>
    private static async Task<(string, bool)> Follow(Job job, TimeSpan most, TimeSpan? forAnswer, IProgress<ProgressNotificationValue>? progress, CancellationToken cancel)
    {
        for (var (time, told) = (Stopwatch.StartNew(), -1000L); ;)
        {
            // Taken before looking, so that no change in between is missed.
            var next = job.Next;
            if (job.IsOver || job is { WaitsForButton: not null, IsButtonTold: false }) break;
            var left = (job.WaitsForAnswer && forAnswer is { } a && a < most ? a : most) - time.Elapsed;
            if (left <= TimeSpan.Zero) break;
            if (progress != null && time.ElapsedMilliseconds - told >= 500)
            {
                told = time.ElapsedMilliseconds;
                progress.Report(new() { Progress = job.Percent, Total = 100, Message = job.WaitsForAnswer ? $"The user is asked in the window of the program: {job.Title}" : job.Step });
            }
            try { await next.WaitAsync(left, cancel); } catch (TimeoutException) { }
        }
        if (job.WaitsForButton != null) job.IsButtonTold = true;
        var b = new StringBuilder(job.IsOver ? job.Result : $"Job {job.Id}, {job.Title}, {Word(job)}.");
        if (job.WaitsForButton is { } who) b.Append($"\nSOMEBODY HAS TO PRESS A BUTTON: the programming button of the device that is to be {who}, and of no other. Tell the user at once.");
        if (job.WaitsForAnswer) b.Append($"\nThe user is asked in the window of the program {job.AskedFor ?? "whether this may be done"}. Tell them that the question is there.");
        if (!job.IsOver) b.Append("\nIt goes on by itself. Wait for it with the tool job.");
        AddParts(b, job);
        return (b + await News(job.Project), job.State is not (JobState.Failed or JobState.Stopped));
    }

    /// <summary>What has become of each device. Those with the same end are told together.</summary>
    private static void AddParts(StringBuilder to, Job job)
    {
        if (job.Parts.Count < 2) return;
        foreach (var g in job.Parts.GroupBy(p => (p.State, p.Result))) to.Append($"\n{g.Key.State}{(g.Key.Result is { Length: > 0 } r ? $", {r}" : "")}: {string.Join(", ", g.Take(MostShown).Select(p => p.Address))}{(g.Count() > MostShown ? $" and {g.Count() - MostShown} more" : "")}");
    }

    private static string Word(Job j) => j.State switch
    {
        _ when j.WaitsForAnswer => "waits for the user", JobState.Waiting => "waits for the one before it", JobState.Running => j is { Percent: 0, Step.Length: > 0 } ? $"goes on: {j.Step}" : $"is at {j.Percent} %{(j.Step.Length > 0 ? $": {j.Step}" : "")}", JobState.Done => "is done", JobState.Failed => "has failed", _ => "was stopped",
    };

    // ------------------------------------------------------------ answers

    /// <summary>What there is to know of the session, which an agent would not hear of otherwise.</summary>
    private static async Task<string> News(OpenProject p) => await p.News() is { Count: > 0 } all ? $"\n\nNews: {string.Join('\n', all.TakeLast(20))}" : "";

    private static Task<CallToolResult> Answer(Func<Task<string>> what) => Reply(async () => (await what(), true));

    private static async Task<CallToolResult> Reply(Func<Task<(string Text, bool IsOk)>> what)
    {
        string text;
        var isOk = false;
        try { (text, isOk) = await what(); }
        catch (Exception e) when (Jobs.IsExpected(e)) { text = e.Message; }
        catch (Exception e) when (e is not OperationCanceledException) { text = Jobs.Unexpected(e); }
        return new() { Content = [new TextContentBlock { Text = text }], IsError = !isOk };
    }

    private static string Resource(string name)
    {
        using var s = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
        return s.ReadToEnd().ReplaceLineEndings("\n").TrimEnd();
    }

    internal static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : what.EndsWith('s') ? "es" : "s")}";
    /// <summary>That a list goes on, and what to do to see the rest.</summary>
    private static string More(int all, int shown, string hint = "") => all <= shown ? "" : $"\n… and {all - shown} more.{(hint.Length > 0 ? $" {hint}" : "")}";
}
