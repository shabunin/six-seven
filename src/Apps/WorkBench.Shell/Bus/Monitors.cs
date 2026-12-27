using System.Collections.Concurrent;
using System.Windows.Threading;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>What a monitor records.</summary>
internal enum MonitorMode
{
    /// <summary>All telegrams that the interface passes on, and what the program sends itself.</summary>
    Groups,
    /// <summary>Every frame as it is on the line. The interface can do nothing else in that time.</summary>
    Bus,
    /// <summary>Only what the program does on the bus, and what it is told.</summary>
    Own,
    /// <summary>Nothing any more: these are the telegrams of a file.</summary>
    File,
    /// <summary>What belongs together in another recording, see <see cref="SixSeven.Host.Conversation"/>.</summary>
    Conversation,
}

/// <summary>The place in a recording where it has begun or ended, and why.</summary>
/// <param name="Connection">What the interface is called, when it has begun.</param>
internal sealed record Cut(bool IsStart, string Why, string? Connection = null, bool IsBusMonitor = false);

/// <summary>What one monitor has recorded. It is the same for all who look at it, and it goes on while nobody does.</summary>
internal class Recording(MonitorMode mode, BusNames names)
{
    private static readonly Telegram Nothing = new() { Content = [0] };
    private readonly Queue<BusLine> _lines = new();
    // The last telegram, for as long as nothing else has come.
    private BusLine? _last;
    private DateTime? _first, _before;
    private long _number, _saved;
    // The address of this program on the bus. Its own telegrams tell it, in a file too.
    private ushort? _own;

    public MonitorMode Mode => mode;
    public BusNames Names => names;
    /// <summary>All rows, also those that only tell where it has begun or ended.</summary>
    public IReadOnlyCollection<BusLine> Lines => _lines;
    /// <summary>How many telegrams there are.</summary>
    public int Count { get; private set; }
    /// <summary>How many of them are in no file yet.</summary>
    public int Unsaved => _lines.Count(l => l.Cut == null && l.Number > _saved);
    /// <summary>It is never cut off, however much it is. What is in a file is there already.</summary>
    public virtual bool IsWhole => mode == MonitorMode.File;
    /// <summary>What comes now is recorded.</summary>
    public bool IsRunning { get; private set; }
    /// <summary>False after the user has stopped it. Otherwise it runs whenever the connection lets it.</summary>
    public bool IsWanted { get; set; } = true;

    /// <summary>How busy the line is. Only the Bus Monitor can tell, for only that hears everything.</summary>
    public BusLoad Load { get; } = new();

    /// <summary>There is one more row. The first one has gone for it when there were too many.</summary>
    public event Action<BusLine, BusLine?>? Added;
    /// <summary>It is known now what was answered to the last frame.</summary>
    public event Action<BusLine>? Answered;
    /// <summary>All rows are gone.</summary>
    public event Action? Cleared;

    public void Add(Heard h)
    {
        if (h.Monitor is { } frame) Load.Add(h.Time, frame);
        if (_last is { } last)
        {
            // An acknowledgement stands beside the frame that it is for.
            var isAnswer = last.Takes(h);
            if (isAnswer || last.Pass()) Tell(last);
            if (isAnswer) return;
        }
        var t = h.Telegram;
        if (t.IsOwn) _own = t.Source;
        Count++;
        Put(_last = new(h, names) { Number = ++_number, IsForUs = t is { IsOwn: false, IsGroup: false } && t.Destination == _own, First = _first ??= h.Time, Before = _before ?? h.Time });
        _before = h.Time;
    }

    public void Begin(DateTime time, string connection, string why)
    {
        if (IsRunning) return;
        IsRunning = true;
        Load.Begin(time);
        Add(time, new(true, why, connection, mode == MonitorMode.Bus));
    }
    public void End(DateTime time, string why)
    {
        if (!IsRunning) return;
        IsRunning = false;
        Add(time, new(false, why));
    }

    /// <summary>A row that tells that the recording begins or ends there.</summary>
    public void Add(DateTime time, Cut cut)
    {
        _last = null;
        Put(new(new(0, time, Nothing), names) { Number = ++_number, Cut = cut, First = _first ?? time, Before = _before ?? time });
    }

    /// <summary>Takes a row of another recording. What is answered to it is known there.</summary>
    /// <param name="isBack">It goes from the second of two devices to the first.</param>
    protected BusLine Take(BusLine line, long number, bool isBack)
    {
        var time = line.Heard.Time;
        var mine = new BusLine(line.Heard, names) { Number = _number = number, Cut = line.Cut, Of = line, IsForUs = line.IsForUs, IsBack = isBack, First = _first ??= time, Before = _before ?? time };
        if (line.Cut == null) (Count, _before) = (Count + 1, time);
        Put(mine);
        return mine;
    }
    /// <summary>Something else is known of a row by now.</summary>
    protected void Tell(BusLine line) { line.Renew(); Answered?.Invoke(line); }

    private void Put(BusLine line)
    {
        _lines.Enqueue(line);
        var gone = !IsWhole && _lines.Count > BusMemory.Most ? _lines.Dequeue() : null;
        if (gone is { Cut: null }) Count--;
        Added?.Invoke(line, gone);
    }

    public void Clear()
    {
        _lines.Clear();
        (Count, _number, _saved, _first, _before, _last) = (0, 0, 0, null, null, null);
        Cleared?.Invoke();
    }

    /// <summary>These telegrams as a file has them: with their acknowledgements, and with the places where the recording has begun before them and ended after them.</summary>
    public virtual IReadOnlyList<RecordEntry> ForFile(IReadOnlyList<BusLine> chosen)
    {
        if (chosen.Count == 0) return [];
        var (from, to, among) = (chosen.Min(l => l.Number), chosen.Max(l => l.Number), chosen.ToHashSet());
        var first = _lines.LastOrDefault(l => l.Cut is { IsStart: true } && l.Number < from)?.Number ?? from;
        var last = _lines.FirstOrDefault(l => l.Cut is { IsStart: false } && l.Number > to)?.Number ?? to;
        var all = new List<RecordEntry>();
        foreach (var l in _lines.Where(l => l.Number >= first && l.Number <= last))
        {
            if (l.Cut != null) all.Add(EntryOf(l));
            else if (among.Contains(l)) all.AddRange(l.Answer is { } a ? [new(l.Heard), new(a)] : [new(l.Heard)]);
        }
        return all;
    }

    protected static RecordEntry EntryOf(BusLine line) => line.Cut is { } c ? new(null, new(line.Heard.Time, c.IsStart, c.Connection, c.IsBusMonitor)) : new(line.Heard);

    /// <summary>All up to this one are in a file now.</summary>
    public void HasSaved(BusLine last)
    {
        // Another window may have cleared it while the file was chosen. Then the numbers begin at 1 again, and what has them now is in no file.
        if (_lines.Contains(last)) _saved = Math.Max(_saved, last.Number);
    }
}

/// <summary>How much of its time the line was taken lately.</summary>
internal sealed class BusLoad
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10), Shortest = TimeSpan.FromSeconds(1);
    private readonly Queue<(DateTime Time, int Bits)> _all = new();
    private DateTime _since;

    public void Begin(DateTime time) { _all.Clear(); _since = time; }
    public void Add(DateTime time, BusmonFrame frame) { _all.Enqueue((time, frame.Bits)); Trim(time); }
    private void Trim(DateTime now) { while (_all.TryPeek(out var first) && now - first.Time > Longest) _all.Dequeue(); }

    /// <returns>From 0 to 1.</returns>
    public double At(DateTime now)
    {
        Trim(now);
        var time = now - _since;
        time = time > Longest ? Longest : time < Shortest ? Shortest : time;
        return Math.Min(1, _all.Sum(f => f.Bits) / (BusmonFrame.Speed * time.TotalSeconds));
    }
}

/// <summary>
/// The monitors of a project: there are three as in ETS, and each records for itself. All windows of the project show the same
/// recordings, so nothing stops or goes when a panel is closed.
/// </summary>
internal sealed class Monitors
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Recording[] _all;
    // What is heard and what becomes of the connection stand in one row, so it is known which was first. Each station has one of
    // its own, for the last of the former may still come when there is another already.
    private ConcurrentQueue<(DateTime Time, Heard? Heard, BusInfo? Info)> _new = new();
    private Action<Heard>? _hear;
    private Action<BusInfo>? _change;
    private readonly Dictionary<ushort, Heard> _values = [];
    private BusInfo _info = BusInfo.None;
    private int _isTaking;
    private long _known;

    public Monitors() => _all = [new(MonitorMode.Groups, Names), new(MonitorMode.Bus, Names), new(MonitorMode.Own, Names)];

    /// <summary>What the addresses are called in the project.</summary>
    public BusNames Names { get; } = new();
    public Recording this[MonitorMode mode] => _all.First(r => r.Mode == mode);
    public IBusStation? Station { get; private set; }
    public BusInfo Info => Station?.Info ?? BusInfo.None;

    // What went through this connection.
    public int Sent { get; private set; }
    public int Got { get; private set; }
    public DateTime? Last { get; private set; }

    /// <summary>Each telegram once, whether it is recorded or not.</summary>
    public event Action<Heard>? Received;
    /// <summary>Something was heard, or it is another connection. It comes once for many telegrams.</summary>
    public event Action? Changed;
    /// <summary>Something may be called something else in the project now.</summary>
    public event Action? Renamed;

    /// <summary>The last value that was heard of a group address.</summary>
    public Heard? LastOf(ushort group) => _values.GetValueOrDefault(group);

    /// <summary>The project is another one, or has changed.</summary>
    public void Renew(ProjectWorkspace? model)
    {
        if (!Names.Use(model)) return;
        foreach (var r in _all) foreach (var l in r.Lines) l.Renew();
        Renamed?.Invoke();
    }

    // ------------------------------------------------------------ the connection

    /// <summary>Takes another station from now on, or none.</summary>
    /// <param name="goesOn">It is still for the same project, so what was recorded stays.</param>
    public void Use(IBusStation? station, bool goesOn)
    {
        if (Station == station) return;
        if (Station != null) { Station.Heard -= _hear; Station.Changed -= _change; }
        Station = station;
        EndFile();
        if (!goesOn) Forget();
        var queue = _new = new();
        void Come(Heard? h, BusInfo? i)
        {
            queue.Enqueue((DateTime.Now, h, i));
            if (queue == _new && Interlocked.Exchange(ref _isTaking, 1) == 0) _dispatcher.BeginInvoke(DispatcherPriority.Background, Take);
        }
        if (station != null)
        {
            // What it has heard before the project came to it is here already.
            _known = goesOn && station.Last is [.., var last] ? last.Number : 0;
            station.Heard += _hear = h => Come(h, null);
            station.Changed += _change = i => Come(null, i);
            // What comes from now on is in the queue, or in both.
            foreach (var h in station.Last) Keep(h, isNew: false);
        }
        Follow(Info, DateTime.Now);
        Changed?.Invoke();
    }

    /// <summary>The project is closed, and what was recorded goes with it. The connection stays for the next one.</summary>
    public void EndProject()
    {
        // What has come so far belongs to it.
        TakeSome(_new.Count);
        // A monitor that was stopped records again for the next project. This adds a row Start, and Forget deletes it with all others.
        foreach (var r in _all) { r.IsWanted = true; Fit(r, DateTime.Now); }
        Forget();
        Changed?.Invoke();
    }

    /// <summary>Begins anew, for another project.</summary>
    private void Forget()
    {
        foreach (var r in _all) { r.Clear(); r.IsWanted = true; }
        _values.Clear();
    }

    /// <summary>The user starts or stops a monitor. That of the bus follows the connection instead, see <see cref="Follow"/>.</summary>
    public void Want(MonitorMode mode, bool isSo)
    {
        // What came before that belongs to it, or does not, as it was then.
        TakeSome(_new.Count);
        var r = this[mode];
        r.IsWanted = isSo;
        Fit(r, DateTime.Now);
        Changed?.Invoke();
    }

    /// <summary>The connection is another one or has gone, so some of them begin to record and others end.</summary>
    private void Follow(BusInfo info, DateTime time)
    {
        if (info.IsOn && !_info.IsOn) (Sent, Got, Last) = (0, 0, null);
        var isOther = (info.IsOn, info.IsBusMonitor) != (_info.IsOn, _info.IsBusMonitor);
        _info = info;
        foreach (var r in _all) Fit(r, time);
        // The file goes on, and tells that nothing was heard in between.
        if (isOther && _file != null) Write(new RecordEntry(null, new(time, info.IsOn, info.Way?.Name, info.IsBusMonitor)));
    }

    private void Fit(Recording r, DateTime time)
    {
        var name = _info.Way?.Name ?? "";
        if (r.IsWanted && _info.IsOn && _info.IsBusMonitor == (r.Mode == MonitorMode.Bus))
            r.Begin(time, name, _info.IsBusMonitor ? $"Connected to {name}" : $"Connected to {name} as {KnxAddress.Individual(_info.Address)}");
        else r.End(time, !r.IsWanted ? "By user" : _info switch
        {
            { State: BusState.Lost } => $"Connection lost{(_info.Error is { } e ? $": {e}" : "")}",
            { State: BusState.Off } => "Disconnected",
            { Way.IsBusMonitor: true } when r.Mode != MonitorMode.Bus => "Interface in bus monitor mode",
            { Way.IsBusMonitor: false } when r.Mode == MonitorMode.Bus => "Interface in normal mode",
            _ => "Disconnected",
        });
    }

    // ------------------------------------------------------------ telegrams

    private void Take()
    {
        // Whoever puts something in from now on sees that it has to be fetched, or it is fetched here.
        Interlocked.Exchange(ref _isTaking, 0);
        // Not too many at once, so that the keys are still heard.
        const int most = 500;
        if (TakeSome(most) == most && Interlocked.Exchange(ref _isTaking, 1) == 0) _dispatcher.BeginInvoke(DispatcherPriority.Background, Take);
    }

    /// <returns>How many there were.</returns>
    private int TakeSome(int most)
    {
        var n = 0;
        for (; n < most && _new.TryDequeue(out var one); n++) if (one.Heard is { } h) Keep(h, isNew: true); else Follow(one.Info!, one.Time);
        if (n > 0) Changed?.Invoke();
        return n;
    }

    private void Keep(Heard h, bool isNew)
    {
        if (h.Number <= _known) return;
        _known = h.Number;
        // What was heard before anybody could start or stop something is there for all.
        foreach (var r in _all) if ((r.IsRunning || !isNew) && IsFor(r, h)) r.Add(h);
        if (h is { Telegram: { IsGroupValue: true, IsOwn: false, Value: not null } t, Monitor: not { Telegram: null } }) _values[t.Destination] = h;
        if (!isNew) return;
        if (h.Telegram.IsOwn) Sent++; else if (h.Monitor is not { Ack: not null }) Got++;
        Last = h.Time;
        Received?.Invoke(h);
        Write(new RecordEntry(h));
    }

    private bool IsFor(Recording r, Heard h) => r.Mode switch
    {
        MonitorMode.Bus => h.Monitor != null,
        MonitorMode.Own => h.Monitor == null && (h.Telegram.IsOwn || !h.Telegram.IsGroup && h.Telegram.Destination == Info.Address),
        _ => h.Monitor == null,
    };

    // ------------------------------------------------------------ the file that is written while they come

    private BusRecord.Running? _file;

    /// <summary>All that comes is written into a file.</summary>
    public bool IsWritten => _file != null;

    /// <summary>Writes into the file of this connection, when the user wants one.</summary>
    private void Write(RecordEntry e)
    {
        var folder = Preferences.Current.RecordFolder;
        if (folder.Length == 0) return;
        try
        {
            if (_file == null)
            {
                Directory.CreateDirectory(folder);
                var name = $"telegrams {DateTime.Now:yyyy-MM-dd HH-mm-ss}";
                var path = Path.Combine(folder, name + ".xml");
                for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n}).xml");
                _file = new(path);
                Log.Write("Bus", "INFO", $"Recording telegrams to {path}.");
                _file.Add(new(null, new(e.Heard?.Time ?? DateTime.Now, true, _info.Way?.Name, _info.IsBusMonitor)));
            }
            _file.Add(e);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            // It would fail with the next one too.
            LeaveFile();
            Preferences.Current.RecordFolder = "";
            Log.Write("Bus", "ERROR", $"Recording telegrams to {folder} failed: {x.Message}");
        }
    }

    /// <summary>Lets go of the file when the user does not want one any more.</summary>
    public void CheckFile() { if (Preferences.Current.RecordFolder.Length == 0) EndFile(); }

    private void EndFile()
    {
        try { if (_info.IsOn) _file?.Add(new(null, new(DateTime.Now, false))); }
        catch (IOException) { }
        LeaveFile();
    }
    private void LeaveFile() { _file?.Dispose(); _file = null; }
}
