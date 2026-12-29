using System.Text.RegularExpressions;

namespace SixSeven.Virtual;

/// <summary>A part of a device that works for itself, such as one of its outputs, with its group objects and parameters.</summary>
public sealed class Channel
{
    private readonly DeviceProgram _program;

    internal Channel(VirtualDevice device, DeviceProgram program, string id, IReadOnlyList<GroupObject> objects) => (Device, _program, Id, Objects) = (device, program, id, objects);

    public VirtualDevice Device { get; }
    public string Id { get; }
    /// <summary>What somebody has called it in the project; empty when nobody has.</summary>
    public string OwnName => Device.NameOf(Id, _program)?.Name ?? "";
    /// <summary>What its manufacturer calls it. When the device has no parts, it is the name of the device.</summary>
    public string Text => Device.NameOf(Id, _program)?.Text is { Length: > 0 } text ? text : Id != "" ? Id : Device.Info.Name;
    public string Name => OwnName is { Length: > 0 } own ? own : Text;
    public IReadOnlyList<GroupObject> Objects { get; }

    /// <summary>An object that only takes values from the bus.</summary>
    internal GroupObject? In(Func<DataType, bool> isIt, int skip = 0) => Objects.Where(o => o.IsWritable && !o.Transmits && isIt(o.Type)).Skip(skip).FirstOrDefault();
    /// <summary>An object that sends values. It may take some too, as that of a button does that has to know whether the light is on.</summary>
    internal GroupObject? Out(Func<DataType, bool> isIt, int skip = 0) => Objects.Where(o => o.Transmits && isIt(o.Type)).Skip(skip).FirstOrDefault();

    /// <summary>A time that is chosen by a parameter with this word in its name, as in "3 seconds". Null when there is none, or when it is off.</summary>
    internal TimeSpan? Time(string word)
    {
        foreach (var (p, value) in _program.Parameters(Id).Where(p => IsAbout(p.Info.Name, word)))
            if (p.Choices != null && p.Choices.TryGetValue(value, out var text) && Regex.Match(text, @"(\d+)\s*([smh])", RegexOptions.IgnoreCase) is { Success: true } m)
                return TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value) * m.Groups[2].Value.ToLowerInvariant() switch { "s" => 1, "m" => 60, _ => 3600 });
        return null;
    }

    internal static bool IsAbout(string name, string word) => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
}

/// <summary>
/// What people see of a channel: a lamp, a blind, a button. Which one it is, the types and flags of the group objects tell. So it works
/// for the devices of every manufacturer, and nobody has to describe them one by one.
/// </summary>
public abstract class Thing(Channel channel)
{
    // As often as a film has pictures: what moves is seen to move.
    private static readonly TimeSpan Picture = TimeSpan.FromMilliseconds(40);
    // A device thinks for a moment before it tells what has become of an order.
    private static readonly TimeSpan Thought = TimeSpan.FromMilliseconds(60);
    private bool _isOver;
    private IDisposable? _movement, _word;

    public Channel Channel => channel;
    public string Name => channel.Name;
    /// <summary>What it is like now, in a few words.</summary>
    public abstract string State { get; }
    /// <summary>A level or a place as a telegram has it, in one of 255 parts. So people see the same number as on the bus.</summary>
    public static string Percent(double share) => $"{100 * Math.Round(255 * share) / 255:0} %";
    /// <summary>It looks different now.</summary>
    public event Action<Thing>? Changed;
    private protected void Show() => Changed?.Invoke(this);

    /// <summary>The light of a staircase goes out by itself. A parameter with this word in its name tells when.</summary>
    private protected const string Staircase = "stair";
    /// <summary>Whether anything here asks for a parameter with such a name.</summary>
    public static bool Uses(string parameter) => Channel.IsAbout(parameter, Staircase);

    internal static Thing Of(Channel c)
    {
        // An output is told what to do, and a button tells others. The first order is what it is all about, the others tell about the state.
        var orders = c.Objects.Where(o => (o.IsWritable || o.Transmits) && IsOrder(o.Type)).ToList();
        if (orders.Count == 0) return new Values(c);
        if (orders[0].Transmits) return IsButton(c) ? new Button(c) : new Values(c);
        // What is told a scene and gives orders itself is a module for scenes, and not a lamp.
        if (orders.Find(o => !IsScene(o.Type))?.Transmits != false) return new Values(c);
        if (c.In(IsMove) != null) return new Blind(c);
        return c.In(IsSwitch) != null || c.In(IsDim) != null ? new Lamp(c) : new Values(c);
    }

    /// <summary>What can be asked and takes nothing itself does not give orders. It tells how something is.</summary>
    private static bool IsButton(Channel c) => c.Out(IsMove) != null || c.Out(IsDim) != null || (c.Out(IsPress) ?? c.Out(IsScene)) is { } o && (o.IsWritable || !o.IsReadable);

    // What the types of values are used for. One without its second part may be any of its kind, and then it is what most are.
    private static bool IsOrder(DataType t) => IsSwitch(t) || IsMove(t) || IsStep(t) || IsDim(t) || IsLevel(t) || IsScene(t);
    internal static bool IsSwitch(DataType t) => t is (1, 0 or 1 or 2);
    /// <summary>What a button sends. A detector or a contact says that something is true, and it is no button.</summary>
    internal static bool IsPress(DataType t) => t is (1, 0 or 1);
    /// <summary>Whether something is on.</summary>
    internal static bool IsState(DataType t) => t is (1, 0 or 1 or 2 or 11);
    internal static bool IsMove(DataType t) => t is (1, 8);
    internal static bool IsStep(DataType t) => t is (1, 7 or 10 or 17);
    internal static bool IsDim(DataType t) => t is (3, 0 or 7);
    internal static bool IsLevel(DataType t) => t is (5, 0 or 1);
    internal static bool IsAngle(DataType t) => t is (5, 3) or (8, 11);
    internal static bool IsScene(DataType t) => t.Main is 17 or 18;

    private protected static void Hear(GroupObject? o, Action<byte[]> work) { if (o != null) o.Heard += work; }

    // ------------------------------------------------------------ time

    /// <summary>Does something after a time of the house, which can be a faster one.</summary>
    private protected IDisposable After(TimeSpan time, Action work) => Later(TimeSpan.FromSeconds(time.TotalSeconds / channel.Device.Line.Pace), work);
    /// <summary>Does something after a time that has to do with people or with telegrams.</summary>
    private protected IDisposable Later(TimeSpan time, Action work) => channel.Device.Line.Clock.After(time, () => { if (!_isOver) work(); });

    /// <summary>Goes on with something until it says that it is over. Another movement ends the one before.</summary>
    /// <param name="goOn">Gets the seconds that have gone by since the last time.</param>
    private protected void Go(Func<double, bool> goOn)
    {
        var clock = channel.Device.Line.Clock;
        var last = clock.Now;
        void Next()
        {
            var now = clock.Now;
            var seconds = (now - last).TotalSeconds * channel.Device.Line.Pace;
            last = now;
            _movement = null;
            if (_isOver) return;
            // It may begin another movement itself.
            if (goOn(seconds) && _movement == null) _movement = clock.After(Picture, Next);
            Show();
        }
        Stand();
        _movement = clock.After(Picture, Next);
    }

    private protected bool IsGoing => _movement != null;
    private protected void Stand() { _movement?.Dispose(); _movement = null; }

    /// <summary>Tells the bus what it is like now, a moment later. When it changes again until then, only the last state counts.</summary>
    private protected void Tell(Action work)
    {
        _word?.Dispose();
        _word = Later(Thought, work);
    }

    internal void Stop() { _isOver = true; Stand(); }

    public override string ToString() => $"{Name}: {State}";
}

/// <summary>A channel of which nothing is known but its values. They can be looked at and set by hand, as a sensor would do it.</summary>
public sealed class Values : Thing
{
    internal Values(Channel c) : base(c) { foreach (var o in c.Objects) o.Changed += _ => Show(); }

    public override string State => string.Join(", ", Channel.Objects.Select(o => $"{o.Text} {o.Shown}"));
    /// <summary>Gives an object a value, as if it was measured. It is sent when the object does that.</summary>
    public void Set(GroupObject o, params byte[] value) => o.Send(value);
}
