namespace SixSeven.Virtual;

/// <summary>
/// Notices when somebody waits for a programming button. Who gives a device its address asks every few seconds who is in programming
/// mode, until a button is pressed. The question does not say which device is meant, but what was said before it often does.
/// </summary>
/// <remarks>All of it is done by the clock of the line.</remarks>
public sealed class ButtonRequest
{
    // The question comes about every three seconds.
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);
    private readonly VirtualLine _line;
    private VirtualDevice? _device;
    private IDisposable? _forgets, _ends;
    private bool _isAsked;

    public ButtonRequest(VirtualLine line)
    {
        _line = line;
        line.Said += Hear;
    }

    /// <summary>Whether a button is to be pressed now.</summary>
    public bool IsOn => _isAsked && _line.Devices.All(d => !d.IsProgramming);
    /// <summary>The device whose button it is. Null when nobody knows.</summary>
    public VirtualDevice? Device => IsOn ? _device : null;

    /// <summary>Whether the button is pressed without anybody. That needs to be told which one it is.</summary>
    public bool IsAutomatic
    {
        get;
        set
        {
            field = value;
            Press();
        }
    }

    /// <summary>The request has come, is for another device, or is over. When a button was pressed, only the device tells that.</summary>
    public event Action? Changed;

    /// <summary>Somebody knows which device is going to get an address. When nobody asks for a button after that, it is forgotten.</summary>
    public void Expect(VirtualDevice device)
    {
        _device = device;
        _forgets?.Dispose();
        _forgets = _line.Clock.After(Pause, () => { if (_ends == null) _device = null; });
        if (_ends != null) Show();
    }

    private void Hear(Frame f, bool isHeard)
    {
        // Who gives an address looks first whether somebody has it already.
        if (f.Transport == Transport.Connect && !isHeard && _line.Devices.FirstOrDefault(d => d.Info.Address == f.To) is { } sought) Expect(sought);
        else if (f.Service == Service.AddressRead) Ask();
        else if (f.Service == Service.AddressResponse) End();
    }

    private void Ask()
    {
        if (_line.Devices.Any(d => d.IsProgramming)) return;
        // One question alone only looks whether somebody is in programming mode.
        var isAgain = _ends != null;
        _ends?.Dispose();
        _ends = _line.Clock.After(Pause, End);
        if (isAgain || _device != null) Show();
    }

    private void Show()
    {
        _isAsked = true;
        Press();
        Changed?.Invoke();
    }

    private void Press() { if (IsAutomatic) Device?.PressProgrammingButton(); }

    private void End()
    {
        _ends?.Dispose();
        var was = _isAsked;
        (_ends, _device, _isAsked) = (null, null, false);
        if (was) Changed?.Invoke();
    }
}
