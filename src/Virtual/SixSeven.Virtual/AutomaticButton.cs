namespace SixSeven.Virtual;

/// <summary>
/// Presses programming buttons when nobody wants to do it. Who gives a device its address asks every few seconds who is in programming
/// mode, until a button is pressed. The question does not say which device is meant, but what was said before it often does.
/// </summary>
/// <remarks>All of it is done by the clock of the line.</remarks>
public sealed class AutomaticButton
{
    // The question comes about every three seconds.
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);
    private readonly VirtualLine _line;
    /// <summary>The device whose button it is. Null when nobody knows.</summary>
    private VirtualDevice? _device;
    private bool _isAsked;
    private IDisposable? _forgets;

    public AutomaticButton(VirtualLine line)
    {
        _line = line;
        line.Said += Hear;
    }

    /// <summary>When it is switched on while somebody waits for a button, it is pressed at once.</summary>
    public bool IsOn
    {
        get;
        set
        {
            field = value;
            Press();
        }
    }

    /// <summary>A program waits for the button of this device now, and has said so.</summary>
    public void Expect(VirtualDevice device)
    {
        (_device, _isAsked) = (device, true);
        Wait();
        Press();
    }

    private void Hear(Frame f, bool isHeard)
    {
        // Who gives an address looks first whether somebody has it already.
        if (f.Transport == Transport.Connect && !isHeard && _line.Devices.FirstOrDefault(d => d.Info.Address == f.To) is { } sought)
        {
            _device = sought;
            Wait();
        }
        else if (f.Service == Service.AddressRead)
        {
            _isAsked = true;
            Wait();
            // The devices hear the question after this, so the first one gets its answer already.
            Press();
        }
        else if (f.Service == Service.AddressResponse) Forget();
    }

    private void Wait()
    {
        _forgets?.Dispose();
        _forgets = _line.Clock.After(Pause, Forget);
    }

    private void Forget() => (_device, _isAsked) = (null, false);

    private void Press()
    {
        if (!IsOn || !_isAsked || _device == null) return;
        // One that somebody has pressed before would take the address, too.
        foreach (var d in _line.Devices.Where(d => d.IsProgramming != (d == _device)).ToList()) d.PressProgrammingButton();
    }
}
