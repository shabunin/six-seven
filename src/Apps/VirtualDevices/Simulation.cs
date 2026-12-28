using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>
/// The virtual line of a project with its devices. All of it is done by the clock of the line, which has a thread of its own. The window
/// says what a person does, and gets pictures of what has come of it.
/// </summary>
internal sealed class Simulation : IDisposable
{
    // More pictures than that nobody sees.
    private static readonly TimeSpan Picture = TimeSpan.FromMilliseconds(40);
    // Whatever is loaded into a device comes in many parts. It is saved when nothing more has come for a while.
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(2);
    /// <summary>So many telegrams are kept until the window takes them.</summary>
    public const int MostTelegrams = 500;

    private sealed class Entry(int id, VirtualDevice device)
    {
        public int Id => id;
        public VirtualDevice Device => device;
        public IReadOnlyList<Thing> Things { get; set; } = [];
        /// <summary>How many telegrams each of its things has heard.</summary>
        public int[] Heard { get; set; } = [];
        /// <summary>It is written down after this. Null when nothing is new since the last time.</summary>
        public IDisposable? Saving { get; set; }
    }

    private readonly Clock _clock;
    private readonly DeviceStore _store;
    private readonly Action<News> _show;
    private readonly VirtualLine _line;
    private readonly ButtonRequest _request;
    private readonly Dictionary<int, Entry> _all = [];
    private IpInterface? _interface;

    /// <param name="show">Gets what is new, on the thread of the clock. The next time comes only after <see cref="Next"/>.</param>
    public Simulation(Clock clock, DeviceStore store, Action<News> show)
    {
        (_clock, _store, _show, _line) = (clock, store, show, new(clock));
        _request = new(_line);
        _request.Changed += Tell;
        _line.Said += (f, isHeard) =>
        {
            if (!f.IsGroup || f.To == 0 || f.Service is not { } service) return;
            if (_telegrams.Count == MostTelegrams) _telegrams.RemoveAt(0);
            _telegrams.Add(new(DateTime.Now, f.From, f.To, service, f.Value, f.Content.Length == 2, isHeard));
            Tell();
        };
        clock.Failed += e => Failed?.Invoke(e.Message);
        store.Failed += e => Failed?.Invoke(e);
    }

    /// <summary>Where tests say something. Only the clock may use it.</summary>
    internal VirtualLine Line => _line;

    /// <summary>Something has gone wrong, and the line goes on. It is told on any thread.</summary>
    public event Action<string>? Failed;

    // ------------------------------------------------------------ what is there

    /// <summary>Lets others come over the network, such as ETS.</summary>
    /// <param name="addresses">What they are called on the line.</param>
    public void Open(IReadOnlyList<ushort> addresses, int port = IpInterface.UsualPort) => _clock.Post(() =>
    {
        _interface = new(_line, addresses, port: port) { Name = "Virtual devices" };
        _interface.Changed += Tell;
        Tell();
    });

    /// <summary>The project tells something of a device. One that is new here gets what it had the last time.</summary>
    public void Put(int id, DeviceInfo info) => _clock.Post(() =>
    {
        if (_all.TryGetValue(id, out var known))
        {
            if (known.Device.Info.Order == info.Order) { known.Device.Learn(info); return; }
            // Somebody has taken another product in its place.
            Take(known);
        }
        var device = Make(id, info);
        var made = _all[id] = new(id, device);
        device.Changed += _ =>
        {
            made.Saving?.Dispose();
            made.Saving = _clock.After(Rest, () => Save(made));
            Differ(made);
        };
        Differ(made);
    });

    private VirtualDevice Make(int id, DeviceInfo info)
    {
        var state = _store.Read(id, info.Order);
        var device = new VirtualDevice(_line, info, state?.Serial);
        if (state == null) return device;
        try { device.Restore(state); }
        // A project can come from anywhere, and with it what it says of its devices.
        catch (Exception e)
        {
            Failed?.Invoke($"The state of a device cannot be read: {e.Message}");
            device.Remove();
            device = new(_line, info);
        }
        return device;
    }

    /// <summary>It is not in the project any more. When it comes back, it is what it was.</summary>
    public void Remove(int id) => _clock.Post(() => { if (_all.TryGetValue(id, out var e)) Take(e); });

    private void Take(Entry e)
    {
        if (e.Saving != null) Save(e);
        e.Device.Remove();
        _all.Remove(e.Id);
        _changed.Remove(e);
        Tell();
    }

    /// <summary>What is loaded into some devices, to be kept in the project, see <see cref="DeviceStore.Pack"/>. It waits for the clock.</summary>
    /// <returns>False when the clock has no time for it.</returns>
    public bool TryPack(IReadOnlyList<(int Id, string Order)> devices, out byte[]? all)
    {
        byte[]? packed = null;
        var isDone = Now(() =>
        {
            SaveNew();
            packed = _store.Pack(devices);
        });
        all = isDone ? packed : null;
        return isDone;
    }

    /// <summary>The project is in its file with this password, or without one, see <see cref="DeviceStore.UsePassword"/>.</summary>
    public void UsePassword(string? password) => _clock.Post(() =>
    {
        foreach (var id in _store.UsePassword(password))
        {
            if (!_all.TryGetValue(id, out var e)) continue;
            // It had nothing, or something older. What it has in its file is not to be written over with that.
            e.Saving?.Dispose();
            e.Saving = null;
            Take(e);
            Put(id, e.Device.Info);
        }
    });

    private void SaveNew() { foreach (var e in _all.Values.Where(e => e.Saving != null)) Save(e); }

    /// <summary>Has the clock do something, and waits until it is done.</summary>
    private bool Now(Action work)
    {
        var isOver = new ManualResetEventSlim();
        _clock.Post(() => { work(); isOver.Set(); });
        if (_clock is HandClock hand) hand.Go();
        return isOver.Wait(1000);
    }

    private void Save(Entry e)
    {
        e.Saving?.Dispose();
        e.Saving = null;
        _store.Write(e.Id, e.Device.Info.Order, e.Device.Save());
    }

    // ------------------------------------------------------------ what a person does

    private void Do(int id, Action<VirtualDevice> work) => _clock.Post(() => { if (_all.TryGetValue(id, out var e)) work(e.Device); });
    private void Do<T>(int id, string channel, Action<T> work) where T : Thing => Do(id, d => { if (d.Things.OfType<T>().FirstOrDefault(t => t.Channel.Id == channel) is { } thing) work(thing); });

    public void PressProgrammingButton(int id) => Do(id, d => d.PressProgrammingButton());
    /// <summary>The program has said that this device is the next one to get an address.</summary>
    public void Expect(int id) => Do(id, _request.Expect);
    public void Press(int id, string channel, bool isUp) => Do<Button>(id, channel, b => b.Press(isUp));
    public void Release(int id, string channel) => Do<Button>(id, channel, b => b.Release());
    /// <summary>Gives a group object a value, as a sensor would do it.</summary>
    public void Set(int id, string channel, int number, byte[] value) =>
        Do<Values>(id, channel, v => { if (v.Channel.Objects.FirstOrDefault(o => o.Number == number) is { } o) v.Set(o, value); });

    public void SetPace(double pace) => _clock.Post(() => { _line.Pace = pace; Tell(); });
    /// <summary>Whether programming buttons are pressed without anybody, when somebody waits for one.</summary>
    public void SetAutomatic(bool isOn) => _clock.Post(() => { _request.IsAutomatic = isOn; Tell(); });

    // ------------------------------------------------------------ pictures

    private readonly HashSet<Entry> _changed = [];
    private readonly List<Telegram> _telegrams = [];
    private TimeSpan _last = -Picture;
    private bool _isNew, _isDue, _isBusy;

    private void Differ(Entry e)
    {
        var things = e.Device.IsRunning ? e.Device.Things : e.Device.Planned;
        if (things != e.Things)
        {
            var heard = new int[things.Count];
            (e.Things, e.Heard) = (things, heard);
            for (var i = 0; i < things.Count; i++)
            {
                var n = i;
                things[i].Changed += _ => Mark(e);
                foreach (var o in things[i].Channel.Objects)
                {
                    o.Changed += _ => Mark(e);
                    o.Heard += _ => { heard[n]++; Mark(e); };
                }
            }
        }
        Mark(e);
    }

    private void Mark(Entry e)
    {
        // What it had before it was loaded anew, or before it was deleted, does not count any more.
        if (_all.GetValueOrDefault(e.Id) == e) { _changed.Add(e); Tell(); }
    }

    private void Tell()
    {
        _isNew = true;
        if (_isDue || _isBusy) return;
        _isDue = true;
        var wait = _last + Picture - _clock.Now;
        _clock.After(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, () =>
        {
            (_isDue, _isBusy, _isNew, _last) = (false, true, false, _clock.Now);
            var news = new News([.. _changed.Select(PictureOf)], [.. _telegrams],
                new(_interface?.Port, _interface?.IsFound == true, _interface?.Clients ?? 0, _request.IsOn, _all.Values.FirstOrDefault(e => e.Device == _request.Device)?.Id, _request.IsAutomatic, _line.Pace));
            _changed.Clear();
            _telegrams.Clear();
            _show(news);
        });
    }

    /// <summary>The window has shown what it got, and is ready for more.</summary>
    public void Next() => _clock.Post(() => { _isBusy = false; if (_isNew) Tell(); });

    private static DevicePicture PictureOf(Entry e) => new(e.Id, e.Device.Address, e.Device.IsProgramming, e.Device.IsRunning, e.Device.Percent, e.Device.Differences, [.. e.Things.Select((t, i) => PictureOf(t, e.Heard[i]))]);

    private static ThingPicture PictureOf(Thing t, int heard)
    {
        var values = t is Values;
        var c = t.Channel;
        var picture = new ThingPicture(c.Id, c.OwnName, c.Text, t switch { Lamp => Look.Lamp, Blind => Look.Blind, Button => Look.Button, _ => Look.Values }, [.. c.Objects.Select(o => PictureOf(o, values))]) { Heard = heard };
        return t switch
        {
            Lamp l => picture with { Level = l.Level, IsDimmable = l.IsDimmable },
            Blind b => picture with { Level = b.Position, Slats = b.HasSlats ? b.Slats : null, Direction = b.Direction },
            Button b => picture with { IsLit = b.IsLit, HasSides = b.HasSides, Scene = b.IsForScenes ? b.Scene : null },
            _ => picture,
        };
    }

    private static ObjectPicture PictureOf(GroupObject o, bool isInValues) => new(o.Number, o.Text, o.Type, [.. o.Addresses],
        string.Concat(new[] { (o.Talks, "C"), (o.IsReadable, "R"), (o.IsWritable, "W"), (o.Transmits, "T"), (o.Updates, "U"), (o.AsksAtStart, "I") }.Select(f => f.Item1 ? f.Item2 : "")),
        o.Value, o.Transmits, isInValues && (o.Transmits || o.IsReadable));

    /// <summary>Says goodbye to all who are connected, and writes down what is new.</summary>
    public void Dispose()
    {
        Now(() =>
        {
            SaveNew();
            _interface?.Dispose();
        });
        // It has said goodbye when the clock gets to this, and then the clock may stop.
        Now(() => { });
        (_clock as IDisposable)?.Dispose();
        _store.Dispose();
    }
}
