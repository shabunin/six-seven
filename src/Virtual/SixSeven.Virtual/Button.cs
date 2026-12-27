namespace SixSeven.Virtual;

/// <summary>
/// A rocker of a push button: one side is for on, brighter and up, the other one for off, darker and down. What a short and a long press
/// do depends on the group objects that the channel has.
/// </summary>
public sealed class Button : Thing
{
    private readonly GroupObject? _switch, _other, _dim, _move, _step, _scene, _learn, _light;
    private bool? _held;
    private bool _isLong;
    private IDisposable? _waits;

    internal Button(Channel c) : base(c)
    {
        (_switch, _other, _dim) = (c.Out(IsPress), c.Out(IsPress, 1), c.Out(IsDim));
        (_move, _step) = (c.Out(IsMove), c.Out(IsStep));
        (_scene, _learn) = (c.Out(IsScene), c.Out(IsScene, 1));
        _light = c.In(IsState) ?? c.In(IsLevel) ?? (IsToggle(_switch) ? _switch : null);
        foreach (var o in c.Objects) o.Changed += _ => Show();
    }

    /// <summary>One that takes values too changes what it has. Otherwise each side has its own value.</summary>
    private static bool IsToggle(GroupObject? o) => o?.IsWritable == true;

    /// <summary>After this time a press is a long one.</summary>
    public TimeSpan LongPress { get; set; } = TimeSpan.FromSeconds(0.5);
    /// <summary>How far a long press dims with one telegram: 1 is all the way, and each next one half of it.</summary>
    public int DimStep { get; set; } = 1;
    /// <summary>The scene that it calls, counted from 1.</summary>
    public int Scene { get; set; } = 1;
    /// <summary>A short press calls a scene, and a long one makes a scene of what the lamps are like now.</summary>
    public bool IsForScenes => _move == null && _scene != null;
    /// <summary>Whether its two sides do something else. They do the same when it calls a scene, or only changes over.</summary>
    public bool HasSides => _move != null || _dim != null || _scene == null && (_other != null || !IsToggle(_switch));

    /// <summary>Which side is pressed now: true for on and up, false for off and down.</summary>
    public bool? Held => _held;
    /// <summary>What its light shows: whether the lamp is on that it belongs to. Null when it has not heard of it.</summary>
    public bool? IsLit => _light == null ? null : _light.Value[0] != 0;
    public override string State => $"{(_held == null ? "" : "Pressed, ")}{(_light == null ? "–" : _light.Shown)}";

    private bool HasLongPress => _dim != null || _move != null || _scene != null;

    public void Press(bool isUp)
    {
        if (_held != null) return;
        (_held, _isLong) = (isUp, false);
        // Without anything for a long press there is nothing to wait for.
        if (HasLongPress) _waits = Later(LongPress, () => { _isLong = true; Hold(isUp); });
        else Tap(isUp);
        Show();
    }

    public void Release()
    {
        if (_held is not { } side) return;
        _held = null;
        _waits?.Dispose();
        // Zero tells the lamp to stop.
        if (_isLong) { if (_move == null) _dim?.Send(0); }
        else if (HasLongPress) Tap(side);
        Show();
    }

    private void Tap(bool isUp)
    {
        // For blinds 0 is up. When they move, this stops them.
        if (_move != null) _step?.Send((byte)(isUp ? 0 : 1));
        else if (_scene != null) _scene.Send((byte)(Scene - 1));
        else if (_switch != null)
        {
            var o = isUp && _other != null ? _other : _switch;
            o.Send((byte)(IsToggle(o) ? (_light ?? o).Value[0] != 0 ? 0 : 1 : isUp ? 1 : 0));
        }
    }

    private void Hold(bool isUp)
    {
        if (_move != null) _move.Send((byte)(isUp ? 0 : 1));
        // The scene is to be what the lamps are like now.
        else if (_scene != null) (_learn ?? _scene).Send((byte)(0x80 | Scene - 1));
        else _dim?.Send((byte)((isUp ? 8 : 0) | DimStep));
    }
}
