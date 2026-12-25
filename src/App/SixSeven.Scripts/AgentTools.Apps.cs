using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SixSeven.Bus;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

/// <summary>
/// Apps in the window of the user, that an agent works in as a person does. The session says which ones it may open, and the window
/// does there what the agent writes. Here is only the way to them, and the proposal for an agent that makes nothing but proposals.
/// </summary>
internal sealed partial class AgentTools
{
    /// <summary>What can be done in an app was told already.</summary>
    private bool _knowsApps;

    [McpServerTool(Name = "use_app", Title = "Use an app", ReadOnly = false, Destructive = true, OpenWorld = true)]
    [Description("Works in the panel of an app (etsapp, DCA) in the window of the user, as a person does. With nothing given: which apps there are, for which devices, and what can be done in them.")]
    public Task<CallToolResult> UseApp([Description("Its name, or its number when it is open.")] string? app = null, [Description("Opens it for this device, as 1.1.20.")] string? device = null,
        [Description("One after the other, until one fails, as: press 12, set 13 = Hall, leave.")] string[]? actions = null,
        [Description("all: the whole panel. after 87: goes on with a long one. 30: all of one thing. Without it only what has changed is told.")] string? read = null,
        [Description(OfProject)] string? project = null, IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancel = default) => Reply(async () =>
    {
        var at = await projects.GetToLook(project, cancel);
        // Apps are known to the session itself, also those that work in a proposal.
        var p = at.Draft == null ? at : await projects.GetItself(project, cancel);
        var wish = new AppWish((app ?? "").Trim(), (device ?? "").Trim(), [.. (actions ?? []).Where(a => !string.IsNullOrWhiteSpace(a))], string.IsNullOrWhiteSpace(read) ? null : read.Trim());
        if (wish is { App: "", Device: "", Actions: [], Read: null })
        {
            var all = await p.ForApp(new(AppDeed.List));
            return ($"{all}\n\n{HowTo(true)}{await News(p)}", true);
        }
        var its = Meant(p, wish);
        var title = its?.Name ?? string.Join(" for ", new[] { wish.App, wish.Device }.Where(t => t.Length > 0));
        return await Follow(projects.Jobs.Begin(title, p, null, [], j => Use(j, at, wish, its)), progress, cancel);
    });

    /// <summary>What an agent wants of an app.</summary>
    /// <param name="App">Its name, or the number of an open one.</param>
    private sealed record AppWish(string App, string Device, IReadOnlyList<string> Actions, string? Read);

    /// <summary>One that is open for the agent.</summary>
    /// <param name="Draft">The proposal that it works in. 0 for the project itself.</param>
    /// <param name="IsNamed">The agent has said its name or its device, as if it were to be opened.</param>
    private sealed record OpenOne(int Number, int Draft, string Name, bool IsNamed);

    /// <summary>What can be done in an app. An agent gets it once.</summary>
    private string HowTo(bool isWanted = false)
    {
        if (_knowsApps && !isWanted) return "";
        _knowsApps = true;
        return Resource("Apps.md");
    }

    /// <summary>The open one that is meant. Null when one is to be opened.</summary>
    /// <exception cref="ScriptMistake">Several could be meant, or there is none.</exception>
    private static OpenOne? Meant(OpenProject p, AppWish w)
    {
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);
        static string Told(IEnumerable<AgentApp> apps) => string.Join("; ", apps.Select(a => $"{a.Number} {a.What}{(a.Draft > 0 ? " in your proposal" : "")}"));
        bool IsForIt(AgentApp a) => w.Device.Length == 0 || Same(a.What.DeviceText, w.Device) || Same(a.What.DeviceName, w.Device) || a.What.Device == w.Device || a.What.Address is { } at && KnxAddress.Individual(at) == w.Device;
        var all = p.Apps;
        if (int.TryParse(w.App, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            // Of one that is not open any more the session says why.
            if (all.FirstOrDefault(a => a.Number == number) is not { } known) return new(number, 0, $"App {number}", false);
            return IsForIt(known) ? Ready(known, false) : throw new ScriptMistake($"{number} is {known.What}. To open one for {w.Device}, say its name in app and not a number, or leave app out.");
        }
        var its = all.Where(IsForIt).Where(a => w.App.Length == 0 || Same(a.What.Name, w.App) || a.What.App == w.App).ToList();
        if (its.Count == 0 && w.App.Length > 0) its = [.. all.Where(IsForIt).Where(a => a.What.Name.Contains(w.App, StringComparison.CurrentCultureIgnoreCase))];
        if (its.Count > 1) throw new ScriptMistake($"Several apps are open that could be meant: {Told(its)}. Say its number in app.");
        if (its.Count == 1) return Ready(its[0], w.App.Length + w.Device.Length > 0);
        if (w.App.Length + w.Device.Length > 0) return null;
        // Somebody may have taken it over or closed it, and the agent does not know that yet.
        return p.LastApp is > 0 and var last ? new(last, 0, $"App {last}", false)
            : throw new ScriptMistake("You have no app open. Say in app or device which one is to be opened. Without anything this tool tells which apps there are.");
        static OpenOne Ready(AgentApp a, bool isNamed) => a.State is not (AgentAppState.Asked or AgentAppState.Opening) ? new(a.Number, a.Draft, $"{a.What}", isNamed)
            : throw new ScriptMistake($"{a.What} is not open yet: {(a.State == AgentAppState.Asked ? "the user is asked whether you may use it" : "it is being opened")}. Wait for it with the tool job.");
    }

    /// <summary>Opens an app when it is not open yet, and does there what the agent wants.</summary>
    /// <param name="at">Where a new one works: the project itself, or a proposal.</param>
    private async Task<string> Use(Job job, OpenProject at, AppWish w, OpenOne? its)
    {
        var (p, text, sent) = (job.Project, new StringBuilder(), 0);
        var isNew = false;
        if (its == null)
        {
            var goesOn = w.Actions.Count > 0 || w.Read != null;
            var order = new AppOrder(AppDeed.Open) { App = w.App, Device = w.Device, Draft = at.Draft?.Number ?? 0, Folder = projects.Folder, Computer = Environment.MachineName, GoesOn = goesOn, Mark = Guid.NewGuid().ToString("N") };
            var opened = await ForApp(job, order);
            if (opened.Number == 0)
            {
                // At this level nothing is changed in the project itself, and there is no proposal yet.
                var draft = p.Proposal ?? await p.BeginDraft(opened.Name);
                at = await projects.Get(draft.Name, job.Soon);
                try { opened = await ForApp(job, order with { Draft = draft.Number }); }
                // This withdraws one in which there is nothing.
                catch { await at.Propose(); throw; }
            }
            (its, isNew, sent) = (new(opened.Number, at.Draft?.Number ?? 0, opened.Name, true), !opened.WasOpen, opened.Sent);
            p.LastApp = its.Number;
            text.AddLine(!isNew ? $"App {its.Number}, {its.Name}:" : $"App {its.Number}, {its.Name}, is open{(at.Draft is { } d ? $" in {d.Name}. The project itself stays as it is, and the app has no bus there." : ".")}");
            if (opened.Text.Length > 0) text.AddLine(opened.Text);
            if (!goesOn) { await Settle(p, at, its, sent); return $"{text.ToString().TrimEnd()}{(HowTo() is { Length: > 0 } how ? $"\n\n{how}" : "")}"; }
        }
        else if (its.Draft != (at.Draft?.Number ?? 0)) at = its.Draft == 0 ? p : await projects.Get(SessionStore.NameOfDraft(p.Session!, its.Draft), job.Soon);

        // Whoever has just opened it, or only names it, wants to see all of it.
        var read = w.Read ?? (isNew || its.IsNamed && w.Actions.Count == 0 ? "all" : null);
        AppAnswer done;
        p.LastApp = its.Number;
        try { done = await ForApp(job, new(AppDeed.Use) { Number = its.Number, Actions = w.Actions, Read = read }); }
        catch (Exception e) when (Jobs.IsExpected(e))
        {
            await Settle(p, at, its, sent);
            throw new ScriptMistake($"{text}{e.Message}");
        }
        if (done.IsOver) { p.LastApp = 0; text.AddLine($"The app {its.Name} is closed."); }
        if (done.Text.Length > 0) text.AddLine(done.Text);
        await Settle(p, at, its, sent + done.Sent);
        if (done.IsOver && at.Draft is { IsOfAgent: true } own) text.Append(await at.Propose() ? InProposal(at).TrimStart('\n') : $"Nothing was changed there, so your proposal “{own.About}” is withdrawn.");
        if (isNew && !done.IsOver && HowTo() is { Length: > 0 } guide) text.Append('\n').Append(guide);
        return done.HasFailed ? throw new ScriptMistake(text.ToString().TrimEnd()) : text.ToString().TrimEnd();
    }

    /// <summary>What was done in an app is here when the agent goes on with something else, and what went to the bus is written down.</summary>
    private async Task Settle(OpenProject p, OpenProject at, OpenOne its, int sent)
    {
        if (sent > 0) projects.Journal.Note("use_app", p, its.Name, Count(sent, "telegram"));
        await p.CatchUp();
        if (at != p) await at.CatchUp();
    }

    /// <summary>Wants something of an app, and says meanwhile in the job how it stands. When the job is to end, this ends first.</summary>
    private static async Task<AppAnswer> ForApp(Job job, AppOrder order)
    {
        var (p, hasStopped) = (job.Project, 0);
        AgentApp? Its() => p.Apps.FirstOrDefault(a => order.Number > 0 ? a.Number == order.Number : a.Mark == order.Mark);
        void Stop()
        {
            if (Its() is { } now && Interlocked.Exchange(ref hasStopped, 1) == 0) _ = p.ForApp(new(AppDeed.Rest) { Number = now.Number });
        }
        void Look()
        {
            if (Its() is not { } now) return;
            if (now.State == AgentAppState.Lent) job.AskFor($"to do this in the app: {now.Words}");
            else if (now.IsAsked != job.WaitsForAnswer || job.AskedFor != null) job.WaitForAnswer(now.IsAsked);
            if (now.State == AgentAppState.Opening) job.Tell(0, "opens the app"); else if (now.State == AgentAppState.Working && now.Words.Length > 0) job.Tell(0, now.Words);
            // It may have been stopped before anybody knew which one it is.
            if (job.Soon.IsCancellationRequested) Stop();
        }
        p.AppsChanged += Look;
        using var stopping = job.Soon.Register(Stop);
        try { return AppAnswer.Of(await p.ForApp(order) ?? throw new ScriptMistake("The window has not said what has come of it.")); }
        // Nothing has come of it, and the agent knows why.
        catch (NotAllowedException) when (order.Deed == AppDeed.Open && hasStopped != 0) { throw new OperationCanceledException(job.Soon); }
        finally
        {
            p.AppsChanged -= Look;
            job.WaitForAnswer(false);
        }
    }
}
