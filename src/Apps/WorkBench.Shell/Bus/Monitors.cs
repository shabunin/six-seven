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
}

/// <summary>The place in a recording where it has begun or ended, and why.</summary>
internal sealed record Cut(bool IsStart, string Why);

/// <summary>What one monitor has recorded. It is the same for all who look at it, and it goes on while nobody does.</summary>
internal sealed class Recording(MonitorMode mode, BusNames names)
{
    private static readonly Telegram Nothing = new() { Content = [0] };
    private readonly Queue<BusLine> _lines = new();
    private DateTime? _first, _before;
    private long _number, _saved;

    public MonitorMode Mode => mode;
    public BusNames Names => names;
    /// <summary>All rows, also those that only tell where it has begun or ended.</summary>
    public IReadOnlyCollection<BusLine> Lines => _lines;
    /// <summary>How many telegrams there are.</summary>
    public int Count { get; private set; }
    /// <summary>How many of them are in no file yet.</summary>
    public int Unsaved => _lines.Count(l => l.Cut == null && l.Number > _saved);
    /// <summary>What comes now is recorded.</summary>
    public bool IsRunning { get; private set; }
    /// <summary>False after the user has stopped it. Otherwise it runs whenever the connection lets it.</summary>
    public bool IsWanted { get; set; } = true;

    /// <summary>There is one more row. The first one has gone for it when there were too many.</summary>
    public event Action<BusLine, BusLine?>? Added;
    /// <summary>All rows are gone.</summary>
    public event Action? Cleared;

    public void Add(Heard h)
    {
        Count++;
        Put(new(h, names) { Number = ++_number, First = _first ??= h.Time, Before = _before ?? h.Time });
        _before = h.Time;
    }

    public void Begin(DateTime time, string why) { if (!IsRunning) Put(time, new(IsRunning = true, why)); }
    public void End(DateTime time, string why) { if (IsRunning) Put(time, new(IsRunning = false, why)); }

    private void Put(DateTime time, Cut cut) => Put(new(new(0, time, Nothing), names) { Number = ++_number, Cut = cut, First = _first ?? time, Before = _before ?? time });

    private void Put(BusLine line)
    {
        _lines.Enqueue(line);
        var gone = _lines.Count > BusMemory.Most ? _lines.Dequeue() : null;
        if (gone is { Cut: null }) Count--;
        Added?.Invoke(line, gone);
    }

    public void Clear()
    {
        _lines.Clear();
        (Count, _number, _saved, _first, _before) = (0, 0, 0, null, null);
        Cleared?.Invoke();
    }

    /// <summary>All up to this one are in a file now.</summary>
    public void HasSaved(BusLine last) => _saved = Math.Max(_saved, last.Number);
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

    /// <summary>Begins anew, for another project.</summary>
    public void Forget()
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
        _info = info;
        foreach (var r in _all) Fit(r, time);
    }

    private void Fit(Recording r, DateTime time)
    {
        var name = _info.Way?.Name;
        if (r.IsWanted && _info.IsOn && _info.IsBusMonitor == (r.Mode == MonitorMode.Bus))
            r.Begin(time, _info.IsBusMonitor ? $"Connected to {name}" : $"Connected to {name} as {KnxAddress.Individual(_info.Address)}");
        else r.End(time, !r.IsWanted ? "By hand" : _info switch
        {
            { State: BusState.Lost } => $"The connection is lost{(_info.Error is { } e ? $": {e}" : "")}",
            { State: BusState.Off } => "Disconnected",
            { Way.IsBusMonitor: true } when r.Mode != MonitorMode.Bus => "The Bus Monitor takes the interface",
            { Way.IsBusMonitor: false } when r.Mode == MonitorMode.Bus => "The interface is used in the usual way again",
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
        if (h.Telegram.IsOwn) Sent++; else Got++;
        Last = h.Time;
        Received?.Invoke(h);
        Write(h);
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

    /// <summary>Writes a telegram into the file of this connection, when the user wants one.</summary>
    private void Write(Heard h)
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
                Log.Write("Bus", "INFO", $"Telegrams are written into {path}.");
            }
            _file.Add(h);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It would fail with the next one too.
            EndFile();
            Preferences.Current.RecordFolder = "";
            Log.Write("Bus", "ERROR", $"Telegrams cannot be written into {folder} any more: {e.Message}");
        }
    }

    /// <summary>Lets go of the file when the user does not want one any more.</summary>
    public void CheckFile() { if (Preferences.Current.RecordFolder.Length == 0) EndFile(); }

    private void EndFile() { _file?.Dispose(); _file = null; }
}
