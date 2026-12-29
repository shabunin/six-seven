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
    // Who gives an address asks at once after it has looked for the device, and then again after three seconds each time, or somewhat more.
    private static readonly TimeSpan AtOnce = TimeSpan.FromSeconds(.1), Directly = TimeSpan.FromSeconds(.3), Soon = TimeSpan.FromSeconds(1), Early = TimeSpan.FromSeconds(2.5), Late = TimeSpan.FromSeconds(3.5), Pause = TimeSpan.FromSeconds(4);
    // The address is given before that, also when it is looked once more whether it is free.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10);

    /// <summary>Somebody has looked whether a device with this address is there.</summary>
    private sealed record Look(TimeSpan At, ushort By, ushort For, bool IsThere)
    {
        /// <summary>They have hung up again.</summary>
        public bool IsOver { get; set; }
    }

    private readonly VirtualLine _line;
    /// <summary>Tells the device whose button it is from all others. When nobody knows, it is none of them.</summary>
    private Func<VirtualDevice, bool> _isIt = static _ => false;
    /// <summary>The device whose button it is, if it is here. A large project is read for some seconds, and its devices come on the line one after the other.</summary>
    private VirtualDevice? Wanted => _line.Devices.FirstOrDefault(_isIt);
    /// <summary>Who has looked for which address just now, and has not asked anything since then.</summary>
    private readonly List<Look> _looks = [];
    /// <summary>Who has switched on the light of the device at which address just now, over the line. Nobody has to press the button of that one.</summary>
    private readonly List<(TimeSpan At, ushort By, ushort For)> _switched = [];
    /// <summary>Who has worked with the device at which address, and when. That is more than to ask what kind of device it is.</summary>
    private readonly Dictionary<(ushort By, ushort For), TimeSpan> _worked = [];
    /// <summary>Whether somebody waits for a button.</summary>
    private bool _isAsked;
    /// <summary>Who has given an address just now. The next question of that one only looks whether it has arrived.</summary>
    private ushort? _giver;
    /// <summary>How many devices have answered since the last question.</summary>
    private int _answers;
    /// <summary>Who waits, and when it has asked last. Null when it has only said which device it waits for, and has not asked yet.</summary>
    private ushort? _asker;
    private TimeSpan _asked;
    /// <summary>The program has said which device it waits for, and nobody had to find that out. It says also when that is over.</summary>
    private bool _isTold;
    /// <summary>The one that was pressed for whoever waits now. That is done once, and after it a person can do what they like.</summary>
    private VirtualDevice? _pressed;
    /// <summary>The device whose light was switched on here, and not by a person.</summary>
    private VirtualDevice? _lit;
    /// <summary>When it was looked once more whether the address for that device is free. It gets it next.</summary>
    private TimeSpan? _again;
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
            _pressed = null;
            Press();
        }
    }

    /// <summary>A program waits for the button of a device now, and has said so. It says also when it waits no more.</summary>
    /// <param name="id">The number of the device in the project. It may be of a kind that cannot be here. Null when the program waits no more.</param>
    public void Expect(int? id)
    {
        if (id == null)
        {
            // Another one can have begun to wait since then.
            if (!_isTold) return;
            Forget();
            _looks.Clear();
            Darken();
            return;
        }
        // The question can be the first one of the two, for this comes from another thread.
        if (!_isAsked) _asker = null;
        (_isIt, _pressed, _isTold, _isAsked) = (d => d.Info.Id == id, null, true, true);
        _looks.Clear();
        Wait();
        // The light was for something else.
        Darken();
        Press();
    }

    /// <summary>Who has hung up waits for nothing any more. ETS does so when nothing is left in its queue, and gets the same address on the line the next time.</summary>
    private void Leave(IOnTheLine who)
    {
        bool IsIt(ushort address) => who.IsMeant(new(0, address, false, Frame.Control(Transport.Connect)));
        _looks.RemoveAll(l => IsIt(l.By));
        _switched.RemoveAll(s => IsIt(s.By));
        foreach (var w in _worked.Keys.Where(w => IsIt(w.By)).ToList()) _worked.Remove(w);
        // Somebody else can have asked before a program has said what it waits for, and that one stays. It says itself when that is over.
        if (_isTold || _asker is not { } asker || !IsIt(asker)) return;
        Forget();
        Darken();
    }

    private void Hear(Frame f, bool isHeard)
    {
        var now = _line.Clock.Now;
        bool IsSame(ushort by, ushort address) => by == f.From && address == f.To;
        switch (f)
        {
            // Who gives an address looks first whether somebody has it already.
            case { Transport: Transport.Connect }:
                _looks.RemoveAll(l => now - l.At > Soon);
                _looks.Add(new(now, f.From, f.To, isHeard));
                if (!isHeard && f.From == _giver) _giver = null;
                if (f.From == _asker && f.To == _lit?.Info.Address) _again = now;
                break;
            // ETS wants the button also of the one that has the address. It asks while it looks who is there, and now and then only after it has hung up.
            case { Transport: Transport.Disconnect }:
                // Who has worked with it only looks whether it is back after a restart.
                var isBack = _worked.TryGetValue((f.From, f.To), out var at) && now - at <= Longest;
                _looks.RemoveAll(l => isBack && l.IsThere && IsSame(l.By, l.For));
                foreach (var l in _looks.Where(l => IsSame(l.By, l.For))) l.IsOver = true;
                break;
            // Who does more than ask what kind of device it is has come for something else.
            case { Transport: Transport.Numbered, Service: not Service.DescriptorRead }:
                _looks.RemoveAll(l => IsSame(l.By, l.For));
                _worked[(f.From, f.To)] = now;
                // One that has its address gets no other one, and is loaded at once.
                if (_isAsked && _answers == 1 && f.From == _asker && f.To == Wanted?.Address) Forget();
                break;
            // Others can ask before the one who has given an address does, and until then nobody waits for a button.
            case { Service: Service.AddressRead } when _giver != null: if (f.From == _giver) _giver = null; break;
            case { Service: Service.AddressRead }: Ask(f.From); break;
            case { Service: Service.AddressResponse }: _answers++; break;
            case { Service: Service.SerialWrite }: Forget(); break;
            case { Service: Service.AddressWrite }:
                Forget();
                _giver = f.From;
                Wait();
                break;
        }
        // The property 54 of the device object is the light.
        if (f is not { Service: Service.PropertyWrite, Data: { Length: > 4 } data } || data[0] != 0 || data[1] != 54) return;
        _switched.RemoveAll(s => IsSame(s.By, s.For));
        if ((data[4] & 1) != 0) _switched.Add((now, f.From, f.To));
    }

    private void Ask(ushort by)
    {
        var now = _line.Clock.Now;
        Look[] looks = [.. _looks.Where(l => l.By == by)];
        // The next question is for something else.
        _looks.RemoveAll(l => l.By == by);
        // After more time than that this one has nothing to do with the looks either. SixSeven leaves more on purpose, for its page with the buttons only watches.
        if (!looks.Any(l => now - l.At < Directly)) looks = [];
        static ushort[] For(IEnumerable<Look> looks) => [.. looks.Select(l => l.For).Distinct()];
        // Who looks for one device and asks at once wants its button. Many are looked for when somebody scans the line, for example.
        var isAtOnce = For(looks).Length == 1 && looks.Any(l => now - l.At < AtOnce);
        // Of two, the one that nobody has is the one that is to be given.
        var sought = For(looks.Where(l => !l.IsThere));
        if (sought.Length == 0) sought = For(isAtOnce ? looks : looks.Where(l => !l.IsOver));
        // Who waits can look for an address meanwhile, and that means nothing. When a device has answered, when it asks sooner than it would, or
        // when it asks at once after the look, it has given up, and this is about the next device. A program that has said what it waits for
        // says that for the next one, too. It is also about another device when another one asks, but not when that one has looked for several.
        var isOther = _asker is { } last && last != by;
        var isNext = sought.Length > 0 && (isOther ? For(looks).Length == 1 : !_isTold && (_answers > 0 || now - _asked < Early || isAtOnce));
        // When one device has answered, it gets its address or is loaded. Nothing has come of that: the address is in use, for example.
        var isOver = _answers == 1 && now - _asked > Late && !isOther && !_isTold;
        _answers = 0;
        if (!_isAsked || isNext || isOver)
        {
            (_asker, _isTold, _pressed) = (by, false, null);
            // Who has switched on a light means that device, whatever the project has at the address. ETS overwrites an address so.
            VirtualDevice[] lit = [.. _line.Devices.Where(d => d.IsProgramming && _switched.Exists(s => s.By == by && s.For == d.Address && now - s.At <= Pause))];
            _isIt = (sought.Length, lit.Length) switch
            {
                (> 0, 1) => d => d == lit[0],
                (1, 0) => d => d.Info.Address == sought[0],
                // New ones all have the same address, and all of them have heard that. All would take the new one.
                (1, > 1) => d => lit.Contains(d) && d.Info.Address == sought[0],
                // When several were looked for, it is not known which one is meant.
                _ => _ => false,
            };
            if (sought.Length > 0) _switched.RemoveAll(s => s.By == by);
            // The light was for something else, and would answer for this one. It stays while its device is just about to get the address.
            if (Wanted == null && (sought.Length > 0 || !(now - _again <= Pause))) Darken();
        }
        // Who only watches the buttons waits for none of them.
        else if (isOther && !_isTold) return;
        (_isAsked, _asker, _asked) = (true, _asker ?? by, now);
        Wait();
        // The devices hear the question after this, so the first one gets its answer already.
        Press();
        if (_lit != null && _lit == Wanted) DarkenLater();
    }

    private void Wait()
    {
        _forgets?.Dispose();
        _forgets = _line.Clock.After(_isTold ? Longest : Pause, Forget);
    }

    /// <summary>Nobody waits any more. What comes now is for the next device.</summary>
    private void Forget() => (_isAsked, _giver) = (false, null);

    private void Press()
    {
        if (!IsOn || !_isAsked || Wanted is not { } device || device == _pressed && !device.IsProgramming) return;
        _pressed = device;
        // One that somebody has pressed before would take the address, too.
        foreach (var d in _line.Devices.Where(d => d.IsProgramming && d != device).ToList()) d.PressProgrammingButton();
        if (device.IsProgramming) return;
        device.PressProgrammingButton();
        (_lit, _again) = (device, null);
        device.Changed += Follow;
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
