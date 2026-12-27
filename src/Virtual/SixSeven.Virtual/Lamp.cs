namespace SixSeven.Virtual;

/// <summary>A lamp on an output. When the channel has something for it, it can be dimmed.</summary>
public sealed class Lamp : Thing
{
    // A lamp that is dimmed down does not go out.
    private const double Least = 0.01;
    private readonly GroupObject? _state, _brightness;
    private IDisposable? _out;

    internal Lamp(Channel c) : base(c)
    {
        (_state, _brightness) = (c.Out(IsSwitch), c.Out(IsLevel));
        IsDimmable = c.In(IsDim) != null || c.In(IsLevel) != null;
        OffAfter = c.Time(Staircase);
        Hear(c.In(IsSwitch), v => Turn(v[0] != 0));
        Hear(c.In(IsLevel), v => Set(v[0] / 255.0));
        Hear(c.In(IsDim), v => Dim((v[0] & 8) != 0, v[0] & 7));
    }

    public bool IsDimmable { get; }
    public bool IsOn => Level > 0;
    /// <summary>How bright it is, from 0 to 1.</summary>
    public double Level { get; private set; }
    /// <summary>In a staircase the light goes out by itself after this time. Null for one that stays on.</summary>
    public TimeSpan? OffAfter { get; set; }
    /// <summary>How long it takes from dark to bright.</summary>
    public TimeSpan DimTime { get; set; } = TimeSpan.FromSeconds(4);
    /// <summary>
    /// Whether it goes on until somebody tells it to stop. By the standard a telegram for dimming has a step, such as 6 %, and a
    /// button that is held repeats it. There are buttons that say it only once, though, and then nobody would understand why the lamp
    /// stops after such a step.
    /// </summary>
    public bool GoesOn { get; set; } = true;

    public override string State => !IsOn ? "Off" : IsDimmable ? $"{100 * Level:0} %" : "On";

    public void Turn(bool isOn) => Set(isOn ? 1 : 0);

    public void Set(double level)
    {
        Stand();
        Level = IsDimmable ? Math.Max(0, Math.Min(1, level)) : level > 0 ? 1 : 0;
        Settle();
        Show();
    }

    /// <summary>Makes it brighter or darker.</summary>
    /// <param name="step">1 is all the way, each next one half of it, and 0 is to stop.</param>
    public void Dim(bool isBrighter, int step)
    {
        // What stands need not be stopped, and one that is off does not get darker.
        if (step == 0 ? !IsGoing : !isBrighter && !IsOn) return;
        if (step == 0) { Stand(); Settle(); return; }
        var end = GoesOn ? isBrighter ? 1 : Least : Level + (isBrighter ? 1 : -1) / (double)(1 << step - 1);
        end = Math.Max(Least, Math.Min(1, end));
        Go(seconds =>
        {
            var by = seconds / DimTime.TotalSeconds;
            Level = isBrighter ? Math.Min(end, Level + by) : Math.Max(end, Level - by);
            if (Level != end) return true;
            Settle();
            return false;
        });
    }

    private void Settle()
    {
        _out?.Dispose();
        if (IsOn && OffAfter is { } time) _out = After(time, () => Turn(false));
        // It is told after every order, even when nothing has changed.
        Tell(() => { _state?.Send((byte)(IsOn ? 1 : 0)); _brightness?.Send((byte)Math.Round(255 * Level)); });
    }
}
