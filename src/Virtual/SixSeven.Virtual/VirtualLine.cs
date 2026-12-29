namespace SixSeven.Virtual;

/// <summary>Somebody who is on a line: a device, or one who comes over the network.</summary>
public interface IOnTheLine
{
    /// <summary>Whether a telegram is for it. Then it acknowledges it.</summary>
    bool IsMeant(Frame frame);
    void Hear(Frame frame);
}

/// <summary>
/// A line that is only here. What one says all others hear, in the order in which it was said. There is one line for all devices of a
/// project: couplers would let everything through.
/// </summary>
/// <remarks>All of it is done by the clock. Who comes from outside goes through <see cref="Clock.Post"/>.</remarks>
public sealed class VirtualLine(Clock clock)
{
    private readonly List<IOnTheLine> _all = [];
    private readonly Queue<(Frame Frame, IOnTheLine From, Action<bool>? Then)> _said = new();
    private bool _isBusy;

    public Clock Clock => clock;
    public IEnumerable<VirtualDevice> Devices => _all.OfType<VirtualDevice>();

    /// <summary>
    /// How much faster than in a real house lamps go out, blinds go down and the like. What belongs to telegrams keeps its time,
    /// because on the other side of the line there may be a real one.
    /// </summary>
    public double Pace { get; set; } = 1;

    /// <summary>A telegram that was on the line, and whether somebody has acknowledged it.</summary>
    public event Action<Frame, bool>? Said;
    /// <summary>Somebody is not on the line any more.</summary>
    public event Action<IOnTheLine>? Left;

    public void Add(IOnTheLine who) => _all.Add(who);
    public void Remove(IOnTheLine who) { if (_all.Remove(who)) Left?.Invoke(who); }

    /// <summary>Says something to all others.</summary>
    /// <param name="then">Is told whether somebody has acknowledged it, before anybody answers.</param>
    public void Say(Frame frame, IOnTheLine from, Action<bool>? then = null)
    {
        _said.Enqueue((frame, from, then));
        // Only one can speak at a time. Who answers does that when the telegram is over for everybody.
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            while (_said.Count > 0)
            {
                var (f, by, told) = _said.Dequeue();
                var others = _all.Where(o => o != by).ToList();
                var isHeard = others.Any(o => o.IsMeant(f));
                told?.Invoke(isHeard);
                Said?.Invoke(f, isHeard);
                foreach (var o in others) o.Hear(f);
            }
        }
        finally { _isBusy = false; }
    }
}
