using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>
/// Gives the keys of a project to the connections that it is used with, and changes them there when the project changes. A device
/// that gets another address is asked with its key there, and a copy of a device with its own. What somebody has loaded from a keyring stays.
/// </summary>
public sealed class ProjectKeys
{
    private readonly KnxProject _file;
    private readonly List<SecurityRing> _rings = [];
    /// <summary>What the connections have got from the project.</summary>
    private Keyring _given = new();
    private bool _isTouched;
    private int _holds;

    internal ProjectKeys(KnxProject file)
    {
        _file = file;
        file.History.Edited += Edited;
        file.History.Changed += Update;
        // A step that was given up or only tried has put everything back.
        file.History.Closed += Update;
    }

    /// <summary>Gives the keys to a connection, now and whenever they change.</summary>
    public void Supply(SecurityRing ring)
    {
        if (_rings.Count == 0) (_given, _isTouched) = (SecurityKeys.FromProject(_file), false);
        ring.Add(_given);
        if (!_rings.Contains(ring)) _rings.Add(ring);
    }

    /// <summary>The connection keeps the keys that it has, and hears of no others.</summary>
    public void Leave(SecurityRing ring) => _rings.Remove(ring);

    /// <summary>Tells the connections what has changed. When a step is over they hear of it without this; it is for those who use the bus in the middle of one.</summary>
    public void Update()
    {
        if (!_isTouched || _holds > 0) return;
        var before = _given;
        (_given, _isTouched) = (SecurityKeys.FromProject(_file), false);
        foreach (var ring in _rings) ring.Change(before, _given);
    }

    /// <summary>
    /// The connections hear of nothing until this is disposed. When steps are taken back and done again at once, a key must not be
    /// missing in between: something could be sent without it.
    /// </summary>
    internal IDisposable Hold()
    {
        _holds++;
        return new Held(this);
    }

    private sealed class Held(ProjectKeys keys) : IDisposable
    {
        public void Dispose()
        {
            keys._holds--;
            keys.Update();
        }
    }

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        if (_rings.Count == 0) return;
        _isTouched |= x switch
        {
            XAttribute a => IsKey(a) || a.Name.LocalName is "Address" or "IPRoutingMulticastAddress" or "IPRoutingLatencyTolerance",
            XElement e => e.DescendantsAndSelf().Attributes().Any(IsKey),
            _ => false,
        };
        // Nobody tells when a change is over that belongs to no step.
        if (_file.History is { IsQuiet: true, Current: null }) Update();
    }

    /// <summary>A key, or the serial number by which the certificate of a device is found.</summary>
    private static bool IsKey(XAttribute a) => a.Name.LocalName is "ToolKey" or "Key" or "FDSK" or "SerialNumber" or "IPRoutingBackboneKey";
}
