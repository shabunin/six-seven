namespace SixSeven.Virtual.Tests;

/// <summary>A group object of a device in a test.</summary>
/// <param name="Flags">The letters of its flags: R, W, T, U, and I for one that is asked for at the start. C comes by itself with a group address.</param>
internal sealed record Obj(int Number, string Flags, DataType Type, params ushort[] Groups)
{
    public string Channel { get; init; } = "A";
    /// <summary>What the project calls it.</summary>
    public string Text { get; init; } = $"Object {Number}";

    /// <summary>What a table has for it.</summary>
    public int Word =>
        (Type.Main switch { 1 => 0, 3 => 3, 9 => 8, _ => 7 }) | (int)Priority.Low << 8 | (Groups.Length > 0 ? 1 << 10 : 0)
        | Flag('R', 11) | Flag('W', 12) | Flag('I', 13) | Flag('T', 14) | Flag('U', 15);
    private int Flag(char letter, int bit) => Flags.Contains(letter) ? 1 << bit : 0;
}

/// <summary>A line with a clock that is turned by hand, and somebody on it who loads devices and talks with them as a program does.</summary>
internal sealed class Bench : IOnTheLine
{
    public const ushort Me = 0x11FE, Device = 0x1102;
    /// <summary>1/1/1 and the next ones.</summary>
    public const ushort G1 = 0x0901, G2 = 0x0902, G3 = 0x0903, G4 = 0x0904;
    public static readonly DataType Switch = new(1, 1), Step = new(1, 7), UpDown = new(1, 8), Dim = new(3, 7), Percent = new(5, 1), Temperature = new(9, 1), Scene = new(18, 1);

    private readonly List<Frame> _heard = [];
    private int _number;

    public Bench() : this(new HandClock()) { }
    private Bench(HandClock clock) : this(clock, new(clock)) { }

    /// <summary>Somebody on the line of others.</summary>
    public Bench(HandClock clock, VirtualLine line)
    {
        (Clock, Line) = (clock, line);
        Line.Add(this);
        Line.Said += (f, _) =>
        {
            if (f.IsGroup && f.To != 0) Said.Add(FormattableString.Invariant($"{Clock.Now.TotalSeconds:0.00} {Address.Group(f.To)} {f.Service switch { Service.GroupRead => "?", Service.GroupResponse => "= ", _ => "" }}{(f.Service == Service.GroupRead ? "" : Convert.ToHexString(f.Value))}"));
        };
        // Nothing goes wrong there without being seen.
        Clock.Failed += e => throw new InvalidOperationException("Something that the clock has done went wrong.", e);
    }

    public HandClock Clock { get; }
    public VirtualLine Line { get; }
    /// <summary>The group telegrams: when, where to, and what. A question has a mark for that, and an answer has another one.</summary>
    public List<string> Said { get; } = [];
    /// <summary>Whether it says that it has got something.</summary>
    public bool Acknowledges { get; set; } = true;

    bool IOnTheLine.IsMeant(Frame f) => !f.IsGroup && f.To == Me;
    void IOnTheLine.Hear(Frame f)
    {
        _heard.Add(f);
        if (Acknowledges && !f.IsGroup && f.To == Me && f.Transport == Transport.Numbered) Line.Say(new(Me, f.From, false, Frame.Control(Transport.Ack, f.Number)), this);
    }

    /// <summary>What was heard until now. After that it is forgotten.</summary>
    public IReadOnlyList<Frame> Heard()
    {
        Frame[] all = [.. _heard];
        _heard.Clear();
        return all;
    }

    // ------------------------------------------------------------ to groups

    /// <summary>A value of up to six bits.</summary>
    public void Write(ushort group, int value) => Line.Say(new(Me, group, true, Frame.Pack(Service.GroupWrite, value)), this);
    public void WriteBytes(ushort group, params byte[] value) => Line.Say(new(Me, group, true, Frame.Pack(Service.GroupWrite, 0, value)), this);
    public void AnswerBytes(ushort group, params byte[] value) => Line.Say(new(Me, group, true, Frame.Pack(Service.GroupResponse, 0, value)), this);
    public void Read(ushort group) => Line.Say(new(Me, group, true, Frame.Pack(Service.GroupRead, 0)), this);

    // ------------------------------------------------------------ to a device

    /// <summary>Says something to everybody, and tells what the answers are.</summary>
    public IReadOnlyList<Frame> SayToAll(Service s, params byte[] data)
    {
        Heard();
        Line.Say(new(Me, 0, true, Frame.Pack(s, 0, data)), this);
        return Heard();
    }

    /// <summary>Says something to a device, and tells what it says to that.</summary>
    public IReadOnlyList<Frame> Say(byte[] content, ushort to = Device)
    {
        Heard();
        Line.Say(new(Me, to, false, content), this);
        return Heard();
    }

    public void Connect(ushort to = Device)
    {
        Say(Frame.Control(Transport.Connect), to);
        _number = 0;
    }

    /// <summary>Asks something within the connection.</summary>
    /// <returns>Null when there is no answer. One that comes from another address is none.</returns>
    public byte[]? Ask(Service s, int small, byte[] data, ushort to = Device) =>
        Say(Frame.Numbered(Frame.Pack(s, small, data), _number++), to).FirstOrDefault(f => f.Transport == Transport.Numbered && f.From == to)?.Data;

    /// <summary>What a project tells of a device with these objects.</summary>
    /// <param name="memory">What its parameters are to be.</param>
    public static DeviceInfo Info(Obj[] objects, byte[]? memory = null, ParameterInfo[]? parameters = null, ushort address = Device)
    {
        ushort[] groups = [.. objects.SelectMany(o => o.Groups).Distinct().Order()];
        var links = objects.SelectMany(o => o.Groups.Select(g => (Place: Array.IndexOf(groups, g) + 1, o.Number))).ToArray();
        var words = Enumerable.Range(1, objects.Max(o => o.Number)).Select(n => objects.FirstOrDefault(o => o.Number == n)?.Word ?? 0).ToArray();
        return new()
        {
            Id = (byte)address,
            Name = "Test",
            Address = address,
            Program = [0, 0xFA, 0, 1, 0x10],
            Order = "T1",
            Objects = [.. objects.Select(o => new ObjectInfo(o.Number, o.Channel, o.Text, o.Type))],
            Parameters = parameters ?? [],
            Channels = objects.GroupBy(o => o.Channel).ToDictionary(g => g.Key, g => new ChannelInfo("", $"Channel {g.Key}")),
            Parts = new Dictionary<int, PartInfo>
            {
                [1] = new([.. Two(groups.Length), .. groups.SelectMany(g => Two(g))]),
                [2] = new([.. Two(links.Length), .. links.SelectMany(l => (byte[])[.. Two(l.Place), .. Two(l.Number)])]),
                [3] = new([.. Two(words.Length), .. words.SelectMany(Two)]),
                [4] = new(memory ?? [0]),
            },
        };
    }

    /// <summary>Puts a new device on the line, and gives it its address and its program.</summary>
    public VirtualDevice Load(Obj[] objects, byte[]? memory = null, ParameterInfo[]? parameters = null, ushort address = Device)
    {
        var d = new VirtualDevice(Line, Info(objects, memory, parameters, address));
        Load(d);
        return d;
    }

    /// <summary>Loads what the project has for a device, with telegrams as real ones get them. One without an address in the project keeps its own.</summary>
    public void Load(VirtualDevice d)
    {
        var to = d.Info.Address == VirtualDevice.NoAddress ? d.Address : d.Info.Address;
        if (d.Address != to)
        {
            d.PressProgrammingButton();
            SayToAll(Service.AddressWrite, Two(to));
        }
        Connect(to);
        for (byte p = 1; p <= 4; p++)
        {
            // A product without parameters has nothing for them in the project.
            var data = d.Info.Parts.TryGetValue(p, out var part) ? part.Data : [0];
            Load(p, [1], to);
            Load(p, [3, 0x0B, 0, 0, .. Two(data.Length), 1, 0], to);
            var place = Place(p, to);
            foreach (var (piece, i) in data.Chunk(63).Select((c, i) => (c, i))) Assert.Equal(piece, Ask(Service.MemoryWrite, piece.Length, [.. Two(place + 63 * i), .. piece], to)?.Skip(2));
            if (p == 4) Ask(Service.PropertyWrite, 0, [p, 13, 0x10, 1, .. d.Info.Program], to);
            Assert.Equal(LoadState.Loaded, Load(p, [2], to));
        }
        Ask(Service.Restart, 0, [], to);
        Assert.True(d.IsRunning);
    }

    /// <summary>Loads a device with one channel, and shows what people see of it.</summary>
    public T See<T>(params Obj[] objects) where T : Thing => Assert.IsType<T>(Assert.Single(Load(objects).Things));

    /// <summary>Tells a part of the device what is going to be done with it.</summary>
    public LoadState Load(byte part, byte[] what, ushort to = Device) => (LoadState)Ask(Service.PropertyWrite, 0, [part, 5, 0x10, 1, .. what.Concat(new byte[10]).Take(10)], to)![4];
    /// <summary>Where a part of its memory lies.</summary>
    public int Place(byte part, ushort of = Device) => Ask(Service.PropertyRead, 0, [part, 7, 0x10, 1], of) is { } a ? a[6] << 8 | a[7] : 0;

    public static byte[] Two(int n) => [(byte)(n >> 8), (byte)n];
}
