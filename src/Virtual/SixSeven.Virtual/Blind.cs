namespace SixSeven.Virtual;

/// <summary>
/// A blind with its motor. The motor knows two directions and nothing else. When it begins to run it turns the slats first, and then the
/// blind goes up or down. So a short step only turns the slats, as in a real one.
/// </summary>
public sealed class Blind : Thing
{
    private readonly GroupObject? _position, _angle;

    internal Blind(Channel c) : base(c)
    {
        var step = c.In(IsStep);
        HasSlats = step != null;
        Hear(c.In(IsMove), v => Move(v[0] != 0));
        Hear(step, v => Step(v[0] != 0));
        // The first one is for the blind and the second one for the slats, unless its type tells that.
        var (position, angle) = (c.In(IsLevel), c.In(IsAngle) ?? c.In(IsLevel, 1));
        Hear(position, v => GoTo(v[0] / 255.0));
        Hear(angle, v => Turn(ToShare(angle!.Type, v)));
        (_position, _angle) = (c.Out(IsLevel), c.Out(IsAngle) ?? c.Out(IsLevel, 1));
    }

    /// <summary>0 is open, 1 is at the ground.</summary>
    public double Position { get; private set; }
    public bool HasSlats { get; set; }
    /// <summary>How the slats are turned: 0 lets the light through, and 1 is shut.</summary>
    public double Slats { get; private set; }
    /// <summary>1 while it goes down, -1 while it goes up, and 0 when it stands.</summary>
    public int Direction { get; private set; }

    /// <summary>How long it goes from the top to the ground.</summary>
    public TimeSpan WayTime { get; set; } = TimeSpan.FromSeconds(16);
    /// <summary>How long the motor needs to turn the slats from one end to the other.</summary>
    public TimeSpan TurnTime { get; set; } = TimeSpan.FromSeconds(1.5);
    /// <summary>How long the motor runs for a step.</summary>
    public TimeSpan StepTime { get; set; } = TimeSpan.FromSeconds(0.3);

    public override string State => $"{(Direction switch { 1 => "goes down, ", -1 => "goes up, ", _ => "" })}{100 * Position:0} %{(HasSlats ? $", slats {100 * Slats:0} %" : "")}";

    public void Move(bool isDown) => Run(isDown, WayTime + TurnTime);
    /// <summary>Stops it, or turns the slats a little when it stands.</summary>
    public void Step(bool isDown) { if (Direction != 0) Halt(); else if (HasSlats) Run(isDown, StepTime); }
    public void GoTo(double position)
    {
        var isDown = position > Position;
        // The slats turn on the way, and that takes its time.
        var slats = !HasSlats || position == Position ? 0 : isDown ? 1 - Slats : Slats;
        Run(isDown, Share(WayTime, Math.Abs(position - Position)) + Share(TurnTime, slats));
    }
    public void Turn(double slats) { if (HasSlats) Run(slats > Slats, Share(TurnTime, Math.Abs(slats - Slats))); }

    private static TimeSpan Share(TimeSpan whole, double share) => TimeSpan.FromSeconds(whole.TotalSeconds * share);

    private void Run(bool isDown, TimeSpan time)
    {
        Direction = isDown ? 1 : -1;
        var left = time.TotalSeconds;
        Go(seconds =>
        {
            seconds = Math.Min(seconds, left);
            left -= seconds;
            var turning = HasSlats ? Math.Min(seconds, TurnTime.TotalSeconds * (isDown ? 1 - Slats : Slats)) : 0;
            Slats = Within(Slats + Direction * turning / TurnTime.TotalSeconds);
            Position = Within(Position + Direction * (seconds - turning) / WayTime.TotalSeconds);
            // At its end the motor stops by itself. The slats may still have to turn there.
            var end = isDown ? 1 : 0;
            if (left > 1e-6 && (Position != end || HasSlats && Slats != end)) return true;
            Halt();
            return false;
        });
        Show();
    }

    private static double Within(double share) => share < 1e-6 ? 0 : share > 1 - 1e-6 ? 1 : share;

    private void Halt()
    {
        Stand();
        Direction = 0;
        Show();
        Tell(() => { _position?.Send((byte)Math.Round(255 * Position)); if (_angle != null) _angle.Send(OfShare(_angle.Type, Slats)); });
    }

    // Slats turn by a quarter of a circle. The type of two bytes has hundredths of a percent.
    private static double ToShare(DataType t, byte[] v) => t.Main == 8 ? (short)(v[0] << 8 | v[1]) / 10_000.0 : v[0] / (t.Sub == 3 ? 63.75 : 255);
    private static byte[] OfShare(DataType t, double share)
    {
        var n = (int)Math.Round(share * (t.Main == 8 ? 10_000 : t.Sub == 3 ? 63.75 : 255));
        return t.Main == 8 ? [(byte)(n >> 8), (byte)n] : [(byte)n];
    }
}
