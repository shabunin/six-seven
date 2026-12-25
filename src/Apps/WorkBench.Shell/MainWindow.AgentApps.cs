using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// Apps that agents work in. The session has looked whether that may be, and says what is to be done. Each app runs on a thread and a
// desktop of its own, so whatever it does there keeps nobody here waiting. A panel shows it to the user.
public sealed partial class ProjectView
{
    private const string AgentAppTopic = "agent app ";
    /// <summary>So many devices of an app are told to an agent.</summary>
    private const int MostDevicesTold = 20;
    /// <summary>So long the window waits at the end until all has arrived that such apps have done, and so long for the session after the user has stopped one.</summary>
    private static readonly TimeSpan MostEnding = TimeSpan.FromSeconds(5), MostStopping = TimeSpan.FromSeconds(2);

    /// <summary>An app that an agent works in, and its place in a window.</summary>
    internal sealed class AgentPanel(int number, AppFound what, string by, AppPackage package, StagedApp app, AgentAppView page)
    {
        internal int Number => number;
        internal AppFound What => what;
        internal string By => by;
        internal AppPackage Package => package;
        internal StagedApp App => app;
        internal AgentAppView Page => page;
        /// <summary>What the user has taken over is theirs, and does not have the name of the agent any more.</summary>
        internal string Title => $"{what.Name}{(what.Address is { } at ? $" {KnxAddress.Individual(at)}" : "")}{(IsTaken ? "" : $": {by}")}";
        internal required ProjectView View { get; set; }
        /// <summary>The proposal that it works in. Zero for the project itself.</summary>
        internal required int Draft { get; init; }
        internal WorkPanel? Panel { get; set; }
        /// <summary>By this it ends what the agent has begun there.</summary>
        internal CancellationTokenSource? Doing { get; set; }
        /// <summary>The agent has asked the user to do something. This waits until they say whether it is done.</summary>
        internal TaskCompletionSource<bool>? Asking { get; set; }
        internal bool IsTaken { get; set; }
        /// <summary>The session has told of it.</summary>
        internal bool IsKnown { get; set; }
        /// <summary>It is being closed. Done when it is gone.</summary>
        internal Task? Ending { get; set; }
        /// <summary>Where the user had the same app, or wanted to have it. It opens there again afterwards.</summary>
        internal List<(ProjectView View, AppPackage Package)> Before { get; } = [];
    }

    private List<AgentPanel> _agentApps => _together.AgentApps;

    /// <summary>Does what an agent wants of an app.</summary>
    /// <returns>What the agent gets to read.</returns>
    private async Task<string?> DoForAgent(AppOrder o)
    {
        if (_model == null) throw new ValueException("The project is being closed.");
        var its = _agentApps.Find(a => a.Number == o.Number);
        switch (o.Deed)
        {
            case AppDeed.List: return AppsForAgent();
            case AppDeed.Find: return JsonSerializer.Serialize(FindApp(o.App, o.Device));
            case AppDeed.Open: return await OpenForAgent(o);
            case AppDeed.Use when its is { Ending: null, IsTaken: false }: return await UseForAgent(its, o);
            case AppDeed.Rest: its?.Doing?.Cancel(); return null;
            // What was done there has to arrive before the session hears that it is over.
            case AppDeed.Close: if (its != null) await EndForAgent(its); return null;
            default: throw new ValueException("The app is not open in this window any more.");
        }
    }

    // ------------------------------------------------------------ which apps there are

    /// <summary>Tells an agent which apps there are, and for which devices.</summary>
    private string AppsForAgent()
    {
        var all = _runtime.Packages;
        if (all.Count == 0) return "No app is installed. The user can add one in the program, in the menu Apps.";
        var devices = _model!.Project.DevicesBelow().Select(d => (Device: d, Program: d.Hardware2Program?.ApplicationProgram?.Id)).Where(d => d.Program != null).ToList();
        var (lines, others) = (new List<string>(), 0);
        foreach (var p in all.Where(p => p.IsForDevices))
        {
            var its = devices.Where(d => p.SupportsProgram(d.Program!)).Select(d => ByName.NameOf(d.Device)).ToList();
            if (its.Count == 0) others++;
            else lines.Add($"- {p.Name}, for {string.Join("; ", its.Take(MostDevicesTold))}{(its.Count > MostDevicesTold ? $"; and {its.Count - MostDevicesTold} more" : "")}");
        }
        lines.AddRange(all.Where(p => !p.IsForDevices).Select(p => $"- {p.Name}, for no certain device"));
        if (others > 0) lines.Add($"{others} more {(others == 1 ? "app is" : "apps are")} for devices that are not in the project.");
        lines.AddRange(_agentApps.Select(a => $"Open now: {a.Number} {a.What}, {(a.IsTaken ? $"taken over from {a.By}" : a.By)}"));
        return string.Join('\n', lines);
    }

    /// <summary>Finds the app and the device that an agent means.</summary>
    /// <exception cref="ValueException">There is none, or several could be meant.</exception>
    private AppFound FindApp(string name, string where)
    {
        var (model, all) = (_model!, _runtime.Packages);
        name = name.Trim();
        var device = where.Trim().Length > 0 ? ByName.Device(model, where) : null;
        static string Names(IEnumerable<AppPackage> apps) => string.Join(", ", apps.Select(p => p.Name));
        static bool Is(AppPackage p, string name) => p.AppId == name || PanelThing.IsSame(p.Name, name);
        AppPackage Named(IReadOnlyList<AppPackage> from)
        {
            var same = from.Where(p => Is(p, name)).ToList();
            if (same.Count == 0) same = [.. from.Where(p => p.Name.Contains(name, StringComparison.CurrentCultureIgnoreCase))];
            if (same.Count == 1) return same[0];
            throw new ValueException(same.Count > 1 ? $"Several apps are called like that: {Names(same)}. Say the whole name."
                : $"No app \"{name}\" is installed{(device != null ? $" for {ByName.NameOf(device)}" : "")}.{(from.Count > 0 ? $" There is {Names(from)}." : "")}");
        }
        AppPackage app;
        if (device != null)
        {
            var its = _runtime.ForDevice(device).ToList();
            if (name.Length > 0) app = all.FirstOrDefault(p => !p.IsForDevices && Is(p, name)) ?? Named(its);
            else if (its.Count == 1) app = its[0];
            else throw new ValueException(its.Count == 0 ? $"No app that is installed is for {ByName.NameOf(device)}. Its parameters can be set without one." : $"There are several apps for {ByName.NameOf(device)}: {Names(its)}. Say which one.");
            if (!app.IsForDevices) throw new ValueException($"The app {app.Name} is for no certain device. Open it without one, and then choose there what it is to work with: select {(device.IndividualAddress is { } a ? KnxAddress.Individual((ushort)a) : where.Trim())}.");
        }
        else
        {
            if (name.Length == 0) throw new ValueException("Say which app is meant, or for which device.");
            app = Named(all);
            if (app.IsForDevices)
            {
                var fits = model.Project.DevicesBelow().Where(d => d.Hardware2Program?.ApplicationProgram is { } program && app.SupportsProgram(program.Id)).ToList();
                if (fits.Count != 1) throw new ValueException(fits.Count == 0 ? $"The app {app.Name} is for devices that are not in the project."
                    : $"The app {app.Name} is for one device. Say for which one: {string.Join("; ", fits.Take(MostDevicesTold).Select(ByName.NameOf))}{(fits.Count > MostDevicesTold ? $"; and {fits.Count - MostDevicesTold} more" : "")}.");
                device = fits[0];
            }
        }
        return new(app.AppId, app.Name)
        {
            Device = device?.Id ?? "", DeviceName = device == null ? "" : ProjectTree.NameOf(device), Address = device?.IndividualAddress is { } at ? (ushort)at : null,
            IsSingle = app is { IsSingleInstance: true, IsForDevices: false },
        };
    }

    // ------------------------------------------------------------ opening

    private async Task<string?> OpenForAgent(AppOrder o)
    {
        var (s, model, windows) = (_session!, _model!, Frame.Desk.Windows);
        var package = _runtime.Packages.FirstOrDefault(p => p.AppId == o.App) ?? throw new ValueException("The app is not installed any more.");
        var what = FindApp(o.App, o.Device);
        var app = new StagedApp(o.By, $"{what}", 900, 600);
        // In the window that the user has used last.
        var a = new AgentPanel(o.Number, what, o.By, package, app, new(new(app.Stage))) { View = _together.Views.MinBy(v => windows.IndexOf(v.Frame))!, Draft = o.Draft, Doing = new() };
        a.Page.TakenOver += () => TakeOver(a);
        a.Page.Stopped += () => StopAgent(a);
        a.Page.Answered += isDone => a.Asking?.TrySetResult(isDone);
        app.Ended += _ => Dispatcher.BeginInvoke(() => EndForAgent(a));
        WorkPanel? place;
        try { place = MakeRoom(a); }
        catch { _ = app.End(); throw; }
        _agentApps.Add(a);
        a.Page.Show(AppOf(a) ?? new(o.Number, o.By, what) { Draft = o.Draft, State = AgentAppState.Opening });
        a.View.PutForAgent(a, place);
        Log.Write("Session", "INFO", $"{o.By} opens the app {what}{(o.Draft > 0 ? " in a proposal" : "")}.");
        if (!a.Panel!.Body.IsVisible)
            Notices.Tell(new($"{o.By} works in the app {what} now.", new NoticeAction("Show", () => GoToAgent(a)) { Details = "Goes to the panel with the app" }) { Topic = $"{AgentAppTopic}{a.Number}", Time = TimeSpan.FromSeconds(12) });
        // What an agent does in a proposal changes nothing of the user's, and that goes for the settings of the app too.
        var trash = o.Draft > 0 ? Path.Combine(Path.GetTempPath(), $"app-of-agent-{Guid.NewGuid():N}") : null;
        try
        {
            var text = await app.Open(new(package.Folder, o.Device, Sessions, o.Draft > 0 ? SessionStore.NameOfDraft(s.Name, o.Draft) : s.Name, o.By, o.Pass!)
            {
                Password = model.File.Password, Settings = trash != null ? _runtime.Settings.Copy(package.AppId, trash) : _runtime.Settings, Trash = trash, Language = model.Language,
                // The folder of an agent on another computer is not here.
                Files = o.Folder.Length > 0 && o.Computer == Environment.MachineName ? new AgentFolder(o.Folder) : null, Shell = new ForStage(_together, Dispatcher),
            }, o.GoesOn, a.Doing.Token);
            return new AppAnswer(text) { Sent = app.TakeSent() }.ToText();
        }
        catch (Exception e)
        {
            await EndForAgent(a);
            if (e is OperationCanceledException) throw new ValueException("It was stopped before the app was open.");
            Log.Write(package.Name, "ERROR", $"It could not be opened for {o.By}: {e.Message}");
            throw;
        }
        finally { a.Doing = null; }
    }

    /// <summary>
    /// The user may have the same app open for the same device, or it can be open only once. Then that of the user is closed, and opens
    /// again when the agent is done. In a proposal the agent has another copy of the project and is in nobody's way.
    /// </summary>
    /// <returns>A panel of the user whose place it takes. The app in it has ended already.</returns>
    private WorkPanel? MakeRoom(AgentPanel a)
    {
        WorkPanel? place = null;
        var all = _together.Views.SelectMany(v => v._open.Values.Where(p => p.Package.AppId == a.Package.AppId && (a.What.IsSingle || a.Draft == 0 && p.Devices.Any(d => d.Id == a.What.Device))).Select(p => (View: v, Page: p))).ToList();
        if (all.Count == 0) return null;
        var isBusy = ComponentDispatcher.IsThreadModal || _model!.File.History.Current != null;
        foreach (var (v, page) in all)
        {
            if (isBusy || !v._runtime.Close(page.Package))
            {
                foreach (var (view, package) in a.Before) view.CloseApp(package);
                BringBack(a);
                throw new ValueException($"{Person} has the app open too, and it cannot be closed now. Try it again later.");
            }
            a.Before.Add((v, page.Package));
        }
        foreach (var (v, page) in all)
            if (place == null && page.Panel is { IsOpen: true } panel) (place, a.View) = (panel, v);
            else v.CloseApp(page.Package);
        return place;
    }

    /// <summary>The agent that works in an app which the user wants to open for what is selected.</summary>
    private AgentPanel? AgentIn(AppPackage p) => _agentApps.Find(a => a.Package.AppId == p.AppId && (a.What.IsSingle || a.Draft == 0 && a.What.Device.Length > 0 && Selection.OfType<Device>().Any(d => d.Id == a.What.Device)));

    /// <summary>Tells the user why an app does not open here now. It does when the agent is done.</summary>
    private void TellInTheWay(AgentPanel a, AppPackage p)
    {
        if (!a.Before.Contains((this, p))) a.Before.Add((this, p));
        Notices.Tell(new(a.IsTaken ? $"The app {a.What} is open already: you have taken it over from {a.By}." : $"{a.By} works in the app {a.What}, and only one can do that at a time.",
            new NoticeAction("Show", () => GoToAgent(a)) { Details = "Goes to the panel with the app" }) { Topic = $"{AgentAppTopic}{a.Number}", Time = TimeSpan.FromSeconds(8) });
    }

    private void BringBack(AgentPanel a)
    {
        foreach (var (v, p) in a.Before.ToList())
        {
            if (v._model == null || v._open.ContainsKey(p) || !v._runtime.Packages.Contains(p) || v.AgentIn(p) != null) continue;
            if (!p.IsForDevices) v.Start(p, a.View == v && a.Panel is { IsOpen: true } place ? place : null, true);
            // One for devices follows what is selected, and that may be something else by now.
            else if (v.Selection is [Device { Hardware2Program.ApplicationProgram: { } program }] && p.SupportsProgram(program.Id)) v.Start(p, null, true);
        }
        a.Before.Clear();
    }

    // ------------------------------------------------------------ working in it

    private async Task<string?> UseForAgent(AgentPanel a, AppOrder o)
    {
        var (s, app) = (_session!, a.App);
        using var doing = a.Doing = new CancellationTokenSource();
        var stop = doing.Token;
        try
        {
            string Answer(string text, bool hasFailed = false, bool isOver = false) => new AppAnswer(text) { HasFailed = hasFailed, IsOver = isOver, Sent = app.TakeSent() }.ToText();
            // Nobody begins with something that ends with a mistake in writing.
            var actions = o.Actions.Select(PanelAction.Of).ToList();
            // One that hangs, or is just to be closed, need not be looked at.
            if (actions is not [{ Verb: PanelVerb.Leave }] && await app.Renew(stop))
                return Answer($"Something that was done in this app was taken back meanwhile, so the app was opened anew.{(actions.Count > 0 ? " Nothing was done now, for all numbers are new." : "")}\n{await app.Tell("", stop)}", actions.Count > 0);
            var (done, why, isSilent) = (0, "", false);
            try
            {
                foreach (var action in actions)
                {
                    if (action.Verb == PanelVerb.Leave)
                    {
                        try { if (!await app.Leave(stop)) throw new ValueException("The app does not want to be closed yet, or asks something first."); }
                        catch (NoAnswerException) { return Answer("The app did not answer, so it was closed without asking it.", isOver: true); }
                        return Answer(await app.TellNews(), isOver: true);
                    }
                    if (action.Verb == PanelVerb.Ask) await AskUser(a, action.Value, stop);
                    else
                    {
                        await s.Next(a.Number, await app.WordsFor(action, stop));
                        if (await app.Act(action, stop)) return Answer(await app.TellNews(), isOver: true);
                    }
                    done++;
                }
            }
            catch (OperationCanceledException) { why = "It was stopped."; }
            catch (ValueException e) when (e is not NotOpenException) { (why, isSilent) = (e.Message, e is NoAnswerException); }
            if (why.Length > 0 && actions.Count > 1) why = $"{(done == 0 ? "Nothing" : $"{done} of {actions.Count}")} {(done > 1 ? "were" : "was")} done. {actions[done].Text}: {why}";
            // What has come of it is told also when it was stopped on the way.
            return isSilent ? Answer(why, true) : why.Length == 0 ? Answer(await app.Tell(o.Read, stop)) : Answer($"{why}\n{await app.Tell(o.Read, CancellationToken.None)}", true);
        }
        // It had asked something before its panel was there, and has none after the answer.
        catch (NotOpenException e)
        {
            Log.Write(a.Package.Name, "ERROR", $"It could not be opened for {a.By}: {e.Message}");
            return new AppAnswer($"It could not be opened: {e.Message}") { HasFailed = true, IsOver = true, Sent = app.TakeSent() }.ToText();
        }
        finally { a.Doing = null; }
    }

    /// <summary>The agent asks the user to do a part, such as typing in a password.</summary>
    private async Task AskUser(AgentPanel a, string what, CancellationToken stop)
    {
        var (s, topic) = (_session!, $"{AgentAppTopic}{a.Number}");
        a.Asking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        a.App.IsWithUser = true;
        s.Note(a.Number, AgentAppState.Lent, what);
        Log.Write("Session", "INFO", $"{a.By} asks {Person} in the app {a.What}: {what}");
        Notices.Tell(new($"{a.By} asks you to do something in the app {a.What}: {what}", new NoticeAction("Show", () => GoToAgent(a)) { Stays = true, Details = "Goes to the panel with the app. There you say when it is done." })
            { Kind = NoticeKind.Warning, Topic = topic, CanClose = false, IsPinned = true });
        bool isDone;
        try { isDone = await a.Asking.Task.WaitAsync(stop); }
        finally
        {
            a.Asking = null;
            Notices.Close(topic);
        }
        a.App.IsWithUser = false;
        // With that the agent has the app again.
        await s.Next(a.Number, "goes on");
        if (!isDone) throw new ValueException($"{Person} does not want to do that.");
    }

    private AgentApp? AppOf(AgentPanel a) => _session?.Apps.FirstOrDefault(x => x.Number == a.Number);

    /// <summary>It stands otherwise with an app of an agent.</summary>
    private void ShowAgentApps()
    {
        if (!IsFirst || _session is not { IsConnected: true } s) return;
        foreach (var a in _agentApps.Where(a => a.Ending == null).ToList())
        {
            if (AppOf(a) is not { } now)
            {
                // The line to the session was broken, and the agent has heard that it is over.
                if (a.IsKnown) _ = EndForAgent(a);
                continue;
            }
            (a.IsKnown, a.App.IsAsked) = (true, now.IsAsked);
            // The window knows sooner that the user has it, and the session may not have heard of it.
            if (!a.IsTaken || now.State == AgentAppState.Taken) ShowState(a, now);
            else s.Note(a.Number, AgentAppState.Taken);
        }
    }

    private static void ShowState(AgentPanel a, AgentApp now)
    {
        a.Page.Show(now);
        // Whoever goes to the panel goes on in the app.
        if (a.Panel != null) a.Panel.LastFocus = now.IsWithAgent ? null : a.Page.Stage;
    }

    // ------------------------------------------------------------ the panel

    /// <param name="place">A panel that it takes the place of.</param>
    private void PutForAgent(AgentPanel a, WorkPanel? place = null)
    {
        var body = new Sheet { Focusable = true };
        (a.View, a.Panel) = (this, new WorkPanel(AppKind, body) { Agent = a });
        Furnish(a.Panel, body, a.Page);
        if (place == null) { PutQuietly(a.Panel); return; }
        TakeTurn(a.Panel, place);
        Replace(place, a.Panel, false);
    }

    private static void GoToAgent(AgentPanel a)
    {
        if (a.Panel is not { } panel || a.View is not { _model: not null } view || view._work.FindIndex(w => w.Panels.Contains(panel)) is not (>= 0 and var page)) return;
        view.Come();
        view.SwitchWorkTab(page);
        view.FocusPanel(panel);
    }

    /// <summary>The user goes on by themselves.</summary>
    private void TakeOver(AgentPanel a)
    {
        if (_session is not { } s || a.IsTaken || a.Ending != null) return;
        a.IsTaken = a.App.IsWithUser = true;
        s.Note(a.Number, AgentAppState.Taken);
        a.Asking?.TrySetCanceled();
        a.Doing?.Cancel();
        ShowState(a, (AppOf(a) ?? new(a.Number, a.By, a.What) { Draft = a.Draft }) with { State = AgentAppState.Taken });
        a.View.TellTitle(a.Panel!);
        Log.Write("Session", "INFO", $"{Person} has taken over the app {a.What} from {a.By}.");
        a.Page.Stage.Focus();
    }

    /// <summary>The user does not want the agent to go on there.</summary>
    private async void StopAgent(AgentPanel a)
    {
        a.Asking?.TrySetCanceled();
        a.Doing?.Cancel();
        if (_session is { IsConnected: true } s && AppOf(a) is { } app)
        {
            // The session tells the agent who has done that, and then has it closed here.
            s.Close(app);
            await Task.Delay(MostStopping);
        }
        await EndForAgent(a);
    }

    /// <summary>The user closes the panel. When the app is theirs by now it is asked, as every other one.</summary>
    private async void ClosePanel(AgentPanel a)
    {
        if (!a.IsTaken) { StopAgent(a); return; }
        try { if (!await a.App.LeaveByUser()) return; }
        // It hangs, or it is over already.
        catch (Exception e) when (e is ValueException or OperationCanceledException) { }
        await EndForAgent(a);
    }

    /// <summary>Ends an app and takes its panel away. What the user had there before comes back.</summary>
    private Task EndForAgent(AgentPanel a)
    {
        if (a.Ending != null) return a.Ending;
        var (all, over) = (_together, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        a.Ending = over.Task;
        _ = End();
        return a.Ending;
        async Task End()
        {
            try
            {
                a.Asking?.TrySetCanceled();
                a.Doing?.Cancel();
                Notices.Close($"{AgentAppTopic}{a.Number}");
                ShowState(a, (AppOf(a) ?? new(a.Number, a.By, a.What)) with { State = AgentAppState.Closing });
                // An app of the user comes back where this one is now. Without one there is nothing to wait for.
                if (!a.Before.Exists(b => !b.Package.IsForDevices && b.View == a.View)) a.View.Discard(a.Panel!);
                await a.App.End();
                all.AgentApps.Remove(a);
                if (all.Session != null) BringBack(a);
            }
            finally
            {
                all.AgentApps.Remove(a);
                a.View.Discard(a.Panel!);
                over.SetResult();
            }
        }
    }

    /// <summary>The project is closed here, or its session is left. No app of an agent can go on without them.</summary>
    private void EndAgentApps()
    {
        var all = _agentApps.ToList();
        if (all.Count == 0) return;
        _agentApps.Clear();
        foreach (var a in all)
        {
            a.Before.Clear();
            a.Ending ??= Task.CompletedTask;
            a.Asking?.TrySetCanceled();
            a.Doing?.Cancel();
            Notices.Close($"{AgentAppTopic}{a.Number}");
            a.View.Discard(a.Panel!);
        }
        Mouse.OverrideCursor = Cursors.Wait;
        // What they have done just now should be in the session before it is left. They must not need this thread for that.
        try { Task.WaitAll([.. all.Select(a => Task.Run(a.App.End))], MostEnding); }
        finally { Mouse.OverrideCursor = null; }
    }

    /// <summary>Before the project is closed, the apps are asked that the user has taken over from agents.</summary>
    /// <returns>False when one wants to stay. It is shown then.</returns>
    private bool MayEndAgentApps()
    {
        foreach (var a in _agentApps.Where(a => a is { IsTaken: true, Ending: null }).ToList())
        {
            try { if (Patiently($"Closing the app {a.What}…", stop => a.App.Leave(stop).GetAwaiter().GetResult())) continue; }
            catch (ValueException) { continue; } // It hangs, or it is over already.
            catch (OperationCanceledException) { }
            GoToAgent(a);
            return false;
        }
        return true;
    }

    /// <summary>The project is not shown here any more. The apps of agents go on in another window with it.</summary>
    private void GiveAgentAppsTo(ProjectView other)
    {
        foreach (var a in _agentApps)
        {
            a.Before.RemoveAll(b => b.View == this);
            if (a.View != this || a.Ending != null) continue;
            Discard(a.Panel!);
            ((Panel)a.Page.Parent).Children.Remove(a.Page);
            other.PutForAgent(a);
        }
    }

    // ------------------------------------------------------------ what such an app wants of the program

    /// <summary>
    /// The program for an app on another thread, when the user has the app. The things that the app names belong to its own copy of the
    /// project, so they are looked for here by what they are known by.
    /// </summary>
    private sealed class ForStage(Together all, Dispatcher here) : IShellCallbacks
    {
        private void Later(Action<ProjectView> work) => here.BeginInvoke(() => { if (all.Views is [{ _model: not null } view, ..]) work(view); });

        public IReadOnlyList<CatalogEntry> Library => all.Views[0]._library.Entries;
        public IEnumerable<ProjectWorkspace> Others => [];
        public IBusStation? Bus => null;
        // Such an app opens them by itself, for they belong to one thread.
        public ProjectWorkspace Products(string file) => throw new NotSupportedException();
        public bool AddProducts(IReadOnlyList<string> files) => here.Invoke(() => ((IShellCallbacks)all.Views[0]).AddProducts(files));
        public bool Navigate(DomObject target)
        {
            var id = target.Id;
            Later(view => { if (view._model!.Find(id) is { } there) view.GoTo(there); });
            return true;
        }
        public void CancelOperations() => Later(view => ((IShellCallbacks)view).CancelOperations());
        public void ShowTelegrams(string path, bool isReused, bool isReplaced) => Later(view => ((IShellCallbacks)view).ShowTelegrams(path, isReused, isReplaced));
        public void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent)
        {
            var id = device.Id;
            Later(view =>
            {
                if (view._model!.Find(id) is Device own) ((IShellCallbacks)view).Operate(own, type, isWithGroups, task, from, state, percent);
                else state(OnlineOperationState.Failed, "The device is not in the project any more.");
            });
        }
    }
}
