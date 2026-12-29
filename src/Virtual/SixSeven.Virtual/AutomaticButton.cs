namespace SixSeven.Virtual;

/// <summary>
/// Presses programming buttons when nobody wants to do it. Who gives a device its address asks every few seconds who is in programming
/// mode, until a button is pressed. The question does not say which device is meant, but what was said before it often does.
/// </summary>
/// <remarks>
/// When ETS takes the address out of a device, it says nothing before it asks. So nothing is pressed then, and that is for a person to do.
/// All of it is done by the clock of the line.
/// </remarks>
public sealed class AutomaticButton
{
    // Who gives an address asks at once after it has looked for the device, and then again after three seconds each time.
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(1), Early = TimeSpan.FromSeconds(2.5), Pause = TimeSpan.FromSeconds(4);
    // So much is between the last question and the restart that follows the address, and somewhat more.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10);

    private readonly VirtualLine _line;
    /// <summary>The device whose button it is. Null when nobody knows.</summary>
    private VirtualDevice? _device;
    /// <summary>Who has looked for which address just now, and whether somebody has it. One that is there counts only while the two are connected.</summary>
    private readonly List<(TimeSpan At, ushort By, ushort For, bool IsThere)> _sought = [];
    /// <summary>Who has switched on the light of the device at which address just now, over the line. Nobody has to press the button of that one.</summary>
    private readonly List<(TimeSpan At, ushort By, ushort For)> _switched = [];
    /// <summary>Whether somebody waits for a button, whether a device has answered since the last question, and whether an address was given just now, so that the next question only looks whether it has arrived.</summary>
    private bool _isAsked, _isAnswered, _isGiven;
    /// <summary>Who waits, and when it has asked last. Null when it has only said which device it waits for, and has not asked yet.</summary>
    private ushort? _asker;
    private TimeSpan _asked;
    /// <summary>The program has said which device it waits for, and nobody had to find that out.</summary>
    private bool _isTold;
    /// <summary>The device whose light was switched on here, and not by a person.</summary>
    private VirtualDevice? _lit;
    private IDisposable? _forgets, _darkens;

    public AutomaticButton(VirtualLine line)
    {
        _line = line;
        line.Said += Hear;
        line.Left += Leave;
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
    /// <param name="device">Null for one that is not here. It may be of a kind that cannot be.</param>
    public void Expect(VirtualDevice? device)
    {
        // The question can be the first one of the two, for this comes from another thread.
        if (!_isAsked) _asker = null;
        (_device, _isTold, _isAsked, _isAnswered, _isGiven) = (device, true, true, false, false);
        _sought.Clear();
        Wait();
        if (device == null) Darken();
        Press();
    }

    /// <summary>Who has hung up waits for nothing any more. ETS connects anew for each thing that it does, and gets the same address on the line each time.</summary>
    private void Leave(IOnTheLine who)
    {
        bool IsIt(ushort address) => who.IsMeant(new(0, address, false, Frame.Control(Transport.Connect)));
        _sought.RemoveAll(s => IsIt(s.By));
        _switched.RemoveAll(s => IsIt(s.By));
        // Somebody else can have asked before a program has said what it waits for, and that one stays.
        if (_isTold || _asker is not { } asker || !IsIt(asker)) return;
        (_isAsked, _isGiven) = (false, false);
        Darken();
    }

    private void Hear(Frame f, bool isHeard)
    {
        switch (f)
        {
            // Who gives an address looks first whether somebody has it already.
            case { Transport: Transport.Connect }:
                _sought.RemoveAll(s => _line.Clock.Now - s.At > Soon);
                _sought.Add((_line.Clock.Now, f.From, f.To, isHeard));
                if (!isHeard) _isGiven = false;
                break;
            // ETS wants the button also of the one that has the address, and asks before it hangs up. Who has hung up, or does more than ask
            // what kind of device it is, has come for something else.
            case { Transport: Transport.Disconnect } or { Transport: Transport.Numbered, Service: not Service.DescriptorRead }:
                _sought.RemoveAll(s => s.IsThere && s.By == f.From && s.For == f.To);
                // One that has its address gets no other one, and is loaded at once.
                if (_isAsked && _isAnswered && f.Transport == Transport.Numbered && f.From == _asker && f.To == _device?.Address) Forget();
                break;
            case { Service: Service.AddressRead }:
                if (_lit != null) DarkenLater();
                if (_isGiven) { _isGiven = false; break; }
                Ask(f.From);
                Wait();
                // The devices hear the question after this, so the first one gets its answer already.
                Press();
                break;
            case { Service: Service.AddressResponse }:
                // Whoever waits gives this one its address now, or has to give it up. But when two have answered, it goes on waiting.
                _isAnswered = true;
                _sought.Clear();
                break;
            case { Service: Service.SerialWrite }: Forget(); break;
            case { Service: Service.AddressWrite }:
                Forget();
                _isGiven = true;
                Wait();
                break;
        }
        // The property 54 of the device object is the light.
        if (f is not { Service: Service.PropertyWrite, Data: { Length: > 4 } data } || data[0] != 0 || data[1] != 54) return;
        _switched.RemoveAll(s => s.By == f.From && s.For == f.To);
        if ((data[4] & 1) != 0) _switched.Add((_line.Clock.Now, f.From, f.To));
    }

    private void Ask(ushort by)
    {
        var now = _line.Clock.Now;
        ushort[] Sought(bool areThere) => [.. _sought.Where(s => s.By == by && s.IsThere == areThere && now - s.At <= Soon).Select(s => s.For).Distinct()];
        // Of two, the one that nobody has is the one that is to be given.
        var sought = Sought(false) is { Length: > 0 } some ? some : Sought(true);
        // Who waits can look for an address meanwhile, and that means nothing. When a device has answered, when it asks sooner than it would,
        // or when another one asks, it has given up, and this is about the next device.
        if (!_isAsked || sought.Length > 0 && (_isAnswered || now - _asked < Early || _asker is { } last && last != by))
        {
            (_asker, _isTold) = (by, false);
            // Who has switched on a light means that device, whatever the project has at the address. ETS overwrites an address so.
            VirtualDevice[] lit = [.. _line.Devices.Where(d => d.IsProgramming && _switched.Exists(s => s.By == by && s.For == d.Address && now - s.At <= Pause))];
            // When there are several, it is not known which one is meant.
            _device = (sought.Length, lit.Length) switch
            {
                (> 0, 1) => lit[0],
                (1, 0) => _line.Devices.FirstOrDefault(d => d.Info.Address == sought[0]),
                _ => null,
            };
            if (sought.Length > 0 && lit.Length == 0 && _device == null) Darken();
        }
        (_isAsked, _isAnswered, _asker, _asked) = (true, false, _asker ?? by, now);
    }

    private void Wait()
    {
        _forgets?.Dispose();
        _forgets = _line.Clock.After(Pause, () => (_isAsked, _isGiven) = (false, false));
    }

    /// <summary>Whoever has waited goes on. What comes now is for the next device.</summary>
    private void Forget()
    {
        (_isAsked, _isGiven) = (false, false);
        _sought.Clear();
        _switched.Clear();
    }

    private void Press()
    {
        if (!IsOn || !_isAsked || _device == null) return;
        // One that somebody has pressed before would take the address, too.
        foreach (var d in _line.Devices.Where(d => d.IsProgramming && d != _device).ToList()) d.PressProgrammingButton();
        if (_device.IsProgramming) return;
        _device.PressProgrammingButton();
        _lit = _device;
        _lit.Changed += Follow;
        DarkenLater();
    }

    /// <summary>The light goes off after a restart, or when a person presses the button. When it goes on again, a person has done that.</summary>
    private void Follow(VirtualDevice d)
    {
        if (d.IsProgramming) return;
        d.Changed -= Follow;
        _lit = null;
    }

    private void Darken() { if (_lit is { } d && _line.Devices.Contains(d)) d.PressProgrammingButton(); }

    /// <summary>Whoever has asked can give up. Then nobody else would switch the light off, and the next address would go to this device, too.</summary>
    private void DarkenLater()
    {
        _darkens?.Dispose();
        _darkens = _line.Clock.After(Longest, Darken);
    }
}
