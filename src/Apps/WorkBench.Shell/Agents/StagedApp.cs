using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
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
using Portable;
using Reach = Portable.Windows.Reach;
using Stage = Portable.Windows.Stage;

namespace SixSeven.Host;

/// <summary>What is needed to open an app for an agent.</summary>
/// <param name="Folder">The files of the app, as they were unpacked for the user.</param>
/// <param name="Device">The identifier of the device that it is for. Empty for an app that is for none.</param>
/// <param name="Store">Where the sessions are.</param>
/// <param name="Session">The session that it works in, or the draft of it.</param>
/// <param name="By">The name of the agent.</param>
/// <param name="Pass">With that the app comes into the session.</param>
internal sealed record StagedStart(string Folder, string Device, SessionStore Store, string Session, string By, string Pass)
{
    /// <summary>That of the project, when it has one. The agent does not get to see it.</summary>
    public string? Password { get; init; }
    public required Settings Settings { get; init; }
    /// <summary>A folder with a copy of the settings, which goes when the app is closed. Null when it works with those of the user.</summary>
    public string? Trash { get; init; }
    public required CultureInfo Language { get; init; }
    /// <summary>The files that the agent may choose. Null for none.</summary>
    public AgentFolder? Files { get; init; }
    /// <summary>The window: what the app wants of the program goes there when the user has it. It may be called on any thread.</summary>
    public required IShellCallbacks Shell { get; init; }
}

/// <summary>The app is busy or hangs. Whatever else is wanted of it now would only wait as well.</summary>
internal sealed class NoAnswerException(string message) : ValueException(message);

/// <summary>There is no panel, and none will come: the app has begun, and could not go on.</summary>
internal sealed class NotOpenException(string message) : ValueException(message);

/// <summary>
/// An app that an agent works in. It has a thread, a desktop and a copy of the project of its own, and it comes into the session by
/// itself. The window of the user shows it and tells it what to do, and does not wait when it hangs.
/// </summary>
internal sealed partial class StagedApp : IShellCallbacks
{
    /// <summary>An app has come to rest when nothing has changed there for so long.</summary>
    internal static TimeSpan Calm { get; set; } = TimeSpan.FromMilliseconds(400);
    /// <summary>The same after it has sent something: a device needs its time to answer.</summary>
    internal static TimeSpan CalmOnBus { get; set; } = TimeSpan.FromSeconds(1.5);
    /// <summary>One that does not answer for so long hangs, or does something in the thread of its window that takes very long.</summary>
    internal static TimeSpan MostSilence { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>So long it is waited for something to use in an app that has just been opened.</summary>
    private static readonly TimeSpan MostOpening = TimeSpan.FromSeconds(40);
    /// <summary>So long one may be silent while it is opened: it gets a copy of the project, and many begin with much work.</summary>
    private static readonly TimeSpan MostBeginning = TimeSpan.FromSeconds(60);
    /// <summary>So long it is waited when only words change, when telegrams go on and on, and while the app says that it is at work.</summary>
    private static readonly TimeSpan MostWords = TimeSpan.FromSeconds(8), MostSending = TimeSpan.FromSeconds(15), MostWork = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MostClosing = TimeSpan.FromSeconds(8);
    /// <summary>So much is told of what has happened besides.</summary>
    private const int MostNews = 5, MostWordsOfNews = 300;

    private readonly StageThread _thread;
    private readonly string _title;
    private readonly PanelIds _ids = new();
    private readonly PanelTelling _telling;
    private readonly PanelHand _hand;
    private readonly ConcurrentQueue<string> _news = new();
    /// <summary>What was done here and is not told yet, and all steps that were.</summary>
    private readonly List<string> _done = [];
    private readonly HashSet<HistoryStep> _known = [];
    private readonly Dictionary<string, ProjectWorkspace> _products = new(StringComparer.Ordinal);
    private volatile bool _isEnding, _isAsked, _isWithUser;

    // All of these belong to the thread of the app.
    private StagedStart _start = null!;
    private System.Windows.Window _window = null!;
    private SessionClient _client = null!;
    private LoneApp? _app;
    private AppPage? _page;
    private IReadOnlyList<DomObject> _selected = [];
    private HashSet<long> _back = [];
    private int _steps, _sent;
    private bool _hasOthers, _isCalm = true;
    private string _status = "", _statusTold = "";
    private Task<bool>? _leaving;
    /// <summary>The app makes its panel. Some ask something before that, and go on after the answer.</summary>
    private Task _beginning = Task.CompletedTask;

    /// <param name="name">Who works there. The log names it.</param>
    /// <param name="title">What the app is called, with the device that it is for.</param>
    /// <param name="width">The size of the view, in points of the screen.</param>
    /// <param name="height">The same.</param>
    public StagedApp(string name, string title, int width, int height)
    {
        _title = title;
        _thread = new(name, width, height);
        _telling = new(_ids);
        _hand = new(Stage, _ids, Look);
        _thread.Failed += e => Log.Write(title, "ERROR", $"{e}");
        Stage.KeptBack += what => Note($"The app wanted to {what}. That was kept back: only the user can do it.");
        Log.Written += Hear;
        Looks.Changed += Recolour;
    }

    public Stage Stage => _thread.Stage;
    /// <summary>The thread of the app, on which all of its windows are.</summary>
    public Dispatcher Dispatcher => _thread.Dispatcher;
    /// <summary>A person is asked something about it, and it waits for the answer.</summary>
    public bool IsAsked { get => _isAsked; set => _isAsked = value; }
    /// <summary>The user has it now, and works there as in every other window.</summary>
    public bool IsWithUser { get => _isWithUser; set => _isWithUser = value; }
    /// <summary>Told on any thread when its place in the session is gone: why.</summary>
    public event Action<string>? Ended;

    // ------------------------------------------------------------ for the window

    /// <summary>Opens the app.</summary>
    /// <param name="isToldLater">The agent goes on at once, and gets to know after that what is to be seen there.</param>
    /// <returns>What has happened with that, and all that is to be seen there.</returns>
    /// <exception cref="ValueException">It cannot be opened, and why.</exception>
    public Task<string> Open(StagedStart start, bool isToldLater, CancellationToken cancel) => Do(async stop =>
    {
        _start = start;
        Theme.TakeHere();
        Stage.Files = start.Files is { } files ? new Reach(files.Folder, files.Holds) : null;
        _window = new()
        {
            Title = _title, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Content = new TextBlock { Text = $"Opening {_title}…", Margin = new(12), TextWrapping = TextWrapping.Wrap },
        };
        // Some apps close the window that they are in, and mean one of their own.
        _window.Closing += (_, e) => e.Cancel = !_isEnding;
        _window.Show();
        await PanelHand.Idle();
        var here = Dispatcher.CurrentDispatcher;
        try { _client = SessionClient.Attach(start.Store, start.Session, start.By, "agent", work => here.BeginInvoke(DispatcherPriority.Normal, work), start.Password, start.Pass); }
        catch (Exception e) when (e is IOException or InvalidDataException or SessionOverException) { throw new ValueException($"The app cannot come into the session: {e.Message}"); }
        _client.Ended += why => Ended?.Invoke(why);
        _client.Refused += why => Note($"The session has not taken what the app did: {why}");
        _client.Met += news => Note(news.Text);
        _client.Changed += _ => _hasOthers = true;
        _client.File.History.Changed += () => _steps++;
        _client.File.History.Closed += () => { if (_client.File.History.Undoable is [.., var last] && _known.Add(last)) _done.Add(last.Description); };
        _app = new(start.Folder, _client.File, start.Settings, this, () => _window);
        _app.Workspace.Language = start.Language;
        await Start(stop);
        return isToldLater ? News() : Join(News(), _telling.All(Look()));
    }, cancel, MostBeginning);

    /// <summary>Lets the app make its panel, and waits until that is there or the app asks something first.</summary>
    /// <exception cref="NotOpenException">There is no panel, and why.</exception>
    private async Task Start(CancellationToken stop)
    {
        // Not at once: whatever the app asks meanwhile is answered from here.
        _beginning = Dispatcher.InvokeAsync(Begin).Task;
        _isCalm = await Rest(true, stop);
        await HasBegun();
    }

    private async Task HasBegun()
    {
        if (!_beginning.IsFaulted) return;
        try { await _beginning; }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new NotOpenException(e is ValueException ? e.Message : Log.Explain(e)); }
    }

    /// <summary>
    /// What the app had done may have been taken back meanwhile. Most apps go on to show it. So the app is opened anew then, and what the
    /// agent knew of it is not there any more.
    /// </summary>
    /// <returns>Whether that was so.</returns>
    public Task<bool> Renew(CancellationToken cancel) => Do(async stop =>
    {
        if (!_hasOthers) return false;
        _hasOthers = false;
        var back = _client.Steps.Where(s => s.Person == _client.Number && s.TakenBackBy != null).Select(s => s.Number).ToHashSet();
        if (back.SetEquals(_back)) return false;
        _back = back;
        CloseWindows();
        // What it has asked has no answer then, and it ends with that first.
        await Task.WhenAny(_beginning, Task.Delay(MostClosing, stop));
        Finish();
        await Start(stop);
        return true;
    }, cancel, MostBeginning);

    /// <summary>Says for the user what an action is, with the names of what is there.</summary>
    public Task<string> WordsFor(PanelAction a, CancellationToken cancel) => Do(_ => Task.FromResult(_hand.WordsFor(a)), cancel);

    /// <summary>Does one thing there, and waits until the app has come to rest.</summary>
    /// <returns>Whether the app may be closed now: it had asked something before that, and this was the answer.</returns>
    /// <exception cref="NotOpenException">The app had asked something before its panel was there, and after this answer none comes.</exception>
    /// <exception cref="ValueException">It was not done, and why.</exception>
    public Task<bool> Act(PanelAction a, CancellationToken cancel) => Do(async stop =>
    {
        // It goes on here, so what the app has said about closing it does not count any more.
        if (_leaving is { IsCompleted: true }) _leaving = null;
        var isNew = !_beginning.IsCompleted;
        switch (a.Verb)
        {
            case PanelVerb.Wait: await Task.Delay(a.Time, stop); break;
            case PanelVerb.WaitFor: await WaitFor(a.Value, true, a.Time, stop); break;
            case PanelVerb.WaitUntilGone: await WaitFor(a.Value, false, a.Time, stop); break;
            case PanelVerb.Select: Select(a.Value); break;
            default: await _hand.Do(a, stop); break;
        }
        _isCalm = await Rest(isNew, stop);
        await HasBegun();
        if (_leaving is not { IsCompleted: true }) return false;
        var may = await _leaving;
        if (!may) _leaving = null;
        return may;
    }, cancel);

    /// <summary>Tells what is to be seen there.</summary>
    /// <param name="read">What is wanted: null for what has changed, nothing for all, "after 87", "30", or "30 from 26".</param>
    public Task<string> Tell(string? read, CancellationToken cancel) => Do(_ =>
    {
        var news = News();
        if (!_isCalm) news = Join(news, "The app is still at work.");
        var text = read == null ? _telling.Changes(Look()) : Reading().Match(read.Trim()) is { Success: true } m ? Part(m) : throw new ValueException($"\"{read}\" cannot be read. Possible is \"all\", \"after 87\", \"30\" for one thing, or \"30 from 26\" for the rows of a list.");
        return Task.FromResult(Join(news, text.Length > 0 ? text : read != null ? "There is nothing more." : news.Length > 0 ? "Nothing else has changed." : "Nothing has changed."));
    }, cancel);

    /// <summary>Tells only what has happened besides, for an agent that does not want to see the app any more.</summary>
    public Task<string> TellNews() => Do(_ => Task.FromResult(News()), CancellationToken.None);

    /// <summary>How many telegrams the app has sent since this was asked for last.</summary>
    public int TakeSent()
    {
        var all = _client?.Bus.Sent ?? 0;
        return all - Interlocked.Exchange(ref _sentTold, all);
    }
    private int _sentTold;

    /// <summary>Asks the app whether it may be closed. It may want to know something first.</summary>
    /// <returns>False when it does not want that yet. What it shows then tells why, and after an answer it is asked again.</returns>
    /// <exception cref="ValueException">It waits for an answer, perhaps to that question.</exception>
    public Task<bool> Leave(CancellationToken cancel) => Do(async stop =>
    {
        if (Look() is [{ } first, ..] pages && !pages.Any(p => p.IsPanel)) throw new ValueException($"{first} has to be answered first.");
        _leaving ??= _thread.Dispatcher.InvokeAsync(() => _app?.App?.MayClose != false).Task;
        _isCalm = await Rest(false, stop);
        if (!_leaving.IsCompleted) return false;
        var may = await _leaving;
        if (!may) _leaving = null;
        return may;
    }, cancel);

    /// <summary>The same for the user, who has it now. When the app asks something first, this waits for their answer.</summary>
    public Task<bool> LeaveByUser() => Do(async _ =>
    {
        var leaving = _leaving ??= _thread.Dispatcher.InvokeAsync(() => _app?.App?.MayClose != false).Task;
        var may = await leaving;
        if (_leaving == leaving) _leaving = null;
        return may;
    }, CancellationToken.None);

    /// <summary>Ends the app and its thread. What was done there arrives in the session before that, unless the app hangs.</summary>
    public async Task End()
    {
        if (_isEnding) { await Task.WhenAny(_thread.Over, Task.Delay(MostClosing)); return; }
        _isEnding = true;
        Log.Written -= Hear;
        Looks.Changed -= Recolour;
        var closing = _thread.Dispatcher.InvokeAsync(Close, DispatcherPriority.Send).Task;
        await Task.WhenAny(closing, _thread.Over, Task.Delay(MostClosing));
        _thread.End();
        await Task.WhenAny(_thread.Over, Task.Delay(MostClosing));
    }

    /// <summary>Does something on the thread of the app and waits for it, but not when the app hangs.</summary>
    /// <param name="most">So long it may be silent, when that is not the usual time.</param>
    private async Task<T> Do<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancel, TimeSpan? most = null)
    {
        var patience = most > MostSilence ? most.Value : MostSilence;
        // What has not begun when nobody waits any more is not done later.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var its = stop.Token;
        var done = _thread.Dispatcher.InvokeAsync(() => work(its), DispatcherPriority.Normal, its).Task.Unwrap();
        var answered = Stopwatch.StartNew();
        while (await Task.WhenAny(done, _thread.Over, Task.Delay(MostSilence / 40)) != done)
        {
            if (_thread.Over.IsCompleted) throw new ValueException("The app was closed.");
            // It may wait for the answer of the person with all that it has.
            if (_thread.Silence == TimeSpan.Zero || IsAsked) { answered.Restart(); continue; }
            if (answered.Elapsed < patience) continue;
            stop.Cancel();
            _ = done.ContinueWith(static t => t.Exception, TaskScheduler.Default);
            throw new NoAnswerException($"The app does not answer since {patience.TotalSeconds:0} seconds. It is busy, or it hangs. Look again later, or give it back.");
        }
        return await done;
    }

    // ------------------------------------------------------------ the app

    private void Begin()
    {
        var app = _app!;
        var page = _page = new(app.Package, true);
        _window.Content = page.Content;
        // Some apps ask how large the window of the program is, and what is in it, before their own panel is there.
        _window.UpdateLayout();
        page.Start(subscribe => app.Start(running =>
        {
            subscribe(running);
            running.StatusChanged += text => _status = PanelReader.Clean(text);
        }));
        if (page.App == null) throw new ValueException(PanelReader.TextOf(page.Content) is { Length: > 0 } why ? why : "The app does not work here yet.");
        if (_start.Device.Length > 0) page.ShowUI(() => page.App.GetUI([app.Workspace.Find(_start.Device) as Device ?? throw new ValueException("The device is not in the project any more.")]));
        else page.App.Select(_selected = [.. _selected.Where(o => o.IsInProject())]);
        if (page.HasFailed) { _window.UpdateLayout(); throw new ValueException(PanelReader.TextOf(page.Content)); }
    }

    private void Finish()
    {
        // As in the window of the user: first the app hears of it, then its panel goes.
        Try(() => _app?.End());
        Try(() => _page?.Dispose());
        _page = null;
        _leaving = null;
    }

    private void Close()
    {
        Finish();
        Try(() => _app?.Dispose());
        CloseWindows();
        Try(_window.Close);
        lock (_products) foreach (var p in _products.Values) Try(p.File.Dispose);
        // This waits until all has arrived.
        Try(() => _client?.Dispose());
        if (_start?.Trash is { } trash) Try(() => Directory.Delete(trash, true));
    }

    /// <summary>Closes all that the app has opened besides its panel, also on other threads.</summary>
    private void CloseWindows()
    {
        foreach (var w in _thread.Application.Windows.Cast<System.Windows.Window>().Where(w => w != _window).ToList()) Try(w.Close);
        foreach (var w in Stage.Windows)
            if (HwndSource.FromHwnd(w.Handle) is { RootVisual: System.Windows.Window other } source && !source.CheckAccess()) source.Dispatcher.BeginInvoke(() => Try(other.Close));
    }

    private void Try(Action work)
    {
        try { work(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Write(_title, "ERROR", $"Closing it: {Log.Explain(e)}\n{e}"); }
    }

    // ------------------------------------------------------------ what is to be seen

    /// <summary>The windows that can be used now, the uppermost first. Those that wait for another one are left out.</summary>
    private List<PanelPage> Look()
    {
        var pages = new List<PanelPage>();
        foreach (var w in Stage.Windows)
            if (w.IsEnabled && HwndSource.FromHwnd(w.Handle) is { } source && ItsThread.On(source, () => PanelReader.Read(source, _ids, _window)) is { } page) pages.Add(page);
        return pages;
    }

    /// <summary>Waits until the app has come to rest: nothing changes any more, nothing is sent, and it does not say that it is at work.</summary>
    /// <param name="isNew">It was opened just now, and may still make its panel.</param>
    /// <returns>False when it goes on all the same.</returns>
    private async Task<bool> Rest(bool isNew, CancellationToken stop)
    {
        var (clock, calm) = (Stopwatch.StartNew(), isNew ? 2 * Calm : Calm);
        var (changed, worked, steps, before, bars) = (TimeSpan.Zero, TimeSpan.Zero, _steps, "", "");
        while (true)
        {
            await PanelHand.Idle();
            stop.ThrowIfCancellationRequested();
            var pages = Look();
            var now = string.Join('\n', pages.SelectMany(p => p.Lines.Select(l => l.Same).Prepend($"{p}")));
            if (now != before || steps != _steps) (changed, before, steps) = (clock.Elapsed, now, _steps);
            var progress = string.Join('\n', pages.SelectMany(p => p.Things).Where(t => t.Kind == "progress").Select(t => t.Value));
            // One that asks something now waits for the answer, also when it forgot to say that it is not at work any more.
            var asks = pages.Count > 0 && !pages.Exists(p => p.IsPanel || p.IsPopup);
            var isWorking = !asks && (Mouse.OverrideCursor == Cursors.Wait || Mouse.OverrideCursor == Cursors.AppStarting || progress.Contains("busy", StringComparison.Ordinal)) || bars.Length > 0 && progress != bars && progress.Length > 0;
            bars = progress;
            // Whoever reads the project next should find there what was done here.
            var isSending = _client.Bus.IsSending || _client.Bus.Silence < CalmOnBus || _client is { IsConnected: true, Waiting: > 0 };
            var isBeginning = !_beginning.IsCompleted;
            var isEmpty = isNew && !pages.Any(p => !(isBeginning && p.IsPanel) && p.Things.Any(t => t is { IsText: false, IsEnabled: true }));
            // Many apps switch all of their panel off until they have read their data.
            var usable = isNew ? pages.Where(p => p.IsPanel).SelectMany(p => p.Things).Where(t => !t.IsText && !_page!.IsInBar(t.Element)).ToList() : [];
            var isOff = usable.Count > 0 && !usable.Exists(t => t.IsEnabled);
            if (_beginning.IsFaulted) return true;
            if (isWorking || IsAsked) worked = clock.Elapsed;
            else if (!isSending && !isEmpty && !isOff && clock.Elapsed - changed >= calm) return true;
            if (!IsAsked && (isWorking ? clock.Elapsed > MostWork : clock.Elapsed - worked > (isEmpty ? MostOpening : isSending ? MostSending : MostWords))) return false;
            await Task.Delay(Calm / 4, stop);
        }
    }

    private async Task WaitFor(string text, bool isWanted, TimeSpan time, CancellationToken stop)
    {
        bool Has(string? words) => words?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true;
        var (clock, first) = (Stopwatch.StartNew(), Look().Where(p => !p.IsPopup).Select(p => p.Source).ToHashSet());
        while (true)
        {
            var pages = Look();
            if (pages.Any(p => Has(p.Title) || p.Things.Any(t => Has(t.Value) || Has(t.Name))) == isWanted) return;
            var what = $"\"{text}\" {(isWanted ? "has not come" : "is still there")}";
            // An answer that the app wants now is more important than what was waited for.
            if (pages.Find(p => !p.IsPopup && !first.Contains(p.Source)) is { } other) throw new ValueException($"{what}, and another window has come up.");
            if (clock.Elapsed > time) throw new ValueException($"{what} after {time.TotalSeconds:0} seconds.");
            await Task.Delay(Calm / 4, stop);
        }
    }

    /// <summary>For an app that is for no device: what is selected in the project.</summary>
    private void Select(string what)
    {
        if (_start.Device.Length > 0) throw new ValueException("This app is for one device, and does not follow a selection. Open it once more for another device.");
        if (!_beginning.IsCompleted) throw new ValueException("The app asks something before it can be used.");
        _selected = what.Length == 0 ? [] : [.. what.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(name => ByName.Find(_app!.Workspace, name))];
        _page!.App.Select(_selected);
    }

    [GeneratedRegex(@"^(all|(?<after>after\s+)?(?<id>\d+)(\s+from\s+(?<from>\d+))?)?$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex Reading();

    private string Part(Match read)
    {
        var pages = Look();
        if (!int.TryParse(read.Groups["id"].Value, out var id)) return _telling.All(pages);
        if (read.Groups["after"].Success) return _telling.All(pages, id);
        var thing = _hand.Find(new(id, "", ""));
        return ItsThread.On(thing.Element, () => Whole(thing, read)) ?? throw new ValueException($"The window with {id} does not answer.");
    }

    private string Whole(PanelThing thing, Match read)
    {
        if (thing.Element is ComboBox box) return $"{thing.Line}\n{Choices(box)}";
        if (thing is { Kind: "list", Element: ItemsControl list }) return Lines(PanelReader.Rows(list, int.TryParse(read.Groups["from"].Value, out var from) ? Math.Max(from, 1) : 1, _ids));
        return Lines(PanelReader.Whole(thing.Element, _ids));
        static string Lines(IReadOnlyList<PanelThing> all) => string.Join('\n', all.Where(t => t is { Row: null, IsLabel: false } || t.IsLine).Select(t => t.Line));
    }

    private static string Choices(ComboBox box)
    {
        var words = box.Items.Cast<object>().Select(i => PanelReader.WordsOrSign(Readable.WordsOf(box, i))).ToList();
        return words.TrueForAll(w => w.Length == 0) || !PanelReader.SaysWhatIsSeen(box) ? "Its choices can be read when it is open." : string.Join('\n', words.Select(w => $"- {w}"));
    }

    // ------------------------------------------------------------ what else has happened

    private void Note(string text) => _news.Enqueue(text.Length > MostWordsOfNews ? $"{text[..MostWordsOfNews]}…" : text);

    private void Hear(LogLine line)
    {
        if (line.Stage != Stage) return;
        // A mistake of an app is mostly shown nowhere else. The functions of Windows that a library could call are only for the log.
        if (line.Level == "ERROR") Note($"The app has made a mistake: {line.Short}");
        else if (line.Level == "GAP" && line.Source.StartsWith("SDK", StringComparison.Ordinal)) Note($"The app needs something that is not there: {line.Short}");
    }

    private string News()
    {
        var all = new List<string>();
        if (_done.Count > 0)
        {
            var kinds = _done.GroupBy(d => d).Select(g => $"“{g.Key}”{(g.Count() > 1 ? $" ({g.Count()} times)" : "")}").ToList();
            all.Add($"Changed in the {(_client.Draft != null ? "proposal" : "project")}: {string.Join(", ", kinds.Take(MostNews))}{(kinds.Count > MostNews ? $" and {kinds.Count - MostNews} more" : "")}");
            _done.Clear();
        }
        if (_client.Bus.Sent - _sent is > 0 and var sent) all.Add(sent == 1 ? "1 telegram was sent." : $"{sent} telegrams were sent.");
        _sent = _client.Bus.Sent;
        if (_status != _statusTold && _status.Length > 0) all.Add($"Status: {_status}");
        _statusTold = _status;
        var news = new List<string>();
        while (_news.TryDequeue(out var one)) if (!news.Contains(one)) news.Add(one);
        all.AddRange(news.Take(MostNews));
        if (news.Count > MostNews) all.Add($"There were {news.Count - MostNews} more messages like that. The user sees them in the panel Messages.");
        return string.Join('\n', all);
    }

    private static string Join(params string[] texts) => string.Join('\n', texts.Where(t => t.Length > 0));

    private void Recolour(bool isResized) => _thread.Dispatcher.BeginInvoke(Theme.TakeHere);

    // ------------------------------------------------------------ what the app wants of the program

    // It is asked each time: what the agent may do can change at any moment. In a draft there is no bus.
    IBusStation? IShellCallbacks.Bus => _client is { Draft: null } c && c.May.Bus != BusRight.None ? c.Bus : null;
    IEnumerable<ProjectWorkspace> IShellCallbacks.Others => [];
    IReadOnlyList<CatalogEntry> IShellCallbacks.Library => _start.Shell.Library;

    /// <summary>The user has it, and it is open in the project that the window shows.</summary>
    private bool IsAsInWindow => _isWithUser && _client.Draft == null;

    ProjectWorkspace IShellCallbacks.Products(string file)
    {
        // What is read from a file belongs to the thread that uses it.
        lock (_products)
        {
            if (!_products.TryGetValue(file, out var known)) _products[file] = known = new(KnxProject.Around(KnxArchive.Open(file))) { Language = _start.Language };
            return known;
        }
    }

    bool IShellCallbacks.Navigate(DomObject target)
    {
        if (IsAsInWindow) return _start.Shell.Navigate(target);
        Note($"The app points to {ByName.NameOf(target)} in the project.");
        return true;
    }

    bool IShellCallbacks.AddProducts(IReadOnlyList<string> files)
    {
        if (_isWithUser) return _start.Shell.AddProducts(files);
        Note("The app wanted to add products to the catalog. Only the user can do that.");
        return false;
    }

    void IShellCallbacks.Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent)
    {
        if (IsAsInWindow)
        {
            // The app hears of it on its own thread.
            _start.Shell.Operate(device, type, isWithGroups, task, from, (now, words) => _thread.Dispatcher.BeginInvoke(() => state(now, words)), done => _thread.Dispatcher.BeginInvoke(() => percent(done)));
            return;
        }
        var why = _isWithUser ? "This is a draft, and devices are loaded from the project itself." : "An app that an agent works in does not load, reset or read out devices. The agent can do that itself.";
        Note($"The app wanted to do something with {ByName.NameOf(device)}. {why}");
        _thread.Dispatcher.BeginInvoke(() => state(OnlineOperationState.Failed, why));
    }

    void IShellCallbacks.CancelOperations() { if (IsAsInWindow) _start.Shell.CancelOperations(); }

    void IShellCallbacks.ShowTelegrams(string path, bool isReused, bool isReplaced)
    {
        if (_isWithUser) _start.Shell.ShowTelegrams(path, isReused, isReplaced);
        else Note($"The app wanted to show the telegrams in {Path.GetFileName(path)}. Only the user sees that.");
    }
}
