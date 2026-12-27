using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// Marks the devices that were loaded with something about the others which is not so any more. Whoever links a group address
/// to a device on another line changes no coupler, but the couplers between would stop its telegrams until they are loaded
/// again. With KNX Data Secure a device takes a telegram only from the senders that it was told of, so it would not hear
/// one that was linked later.
/// </summary>
internal sealed class TableWatch
{
    private const string Flag = "CommunicationPartLoaded";
    private readonly KnxProject _file;
    /// <summary>What the devices have that are loaded. Null when it has to be found out anew.</summary>
    private Dictionary<XElement, Table>? _tables;
    /// <summary>What the others had when they were marked or taken out the last time, and when that was.</summary>
    private readonly Dictionary<XElement, (Table Table, long When)> _before = [];
    private bool _isTouched, _hasNew, _isTurn;

    /// <param name="Filter">What a coupler lets through, null for another device.</param>
    /// <param name="Security">The keys and the senders of a secured device, null for one that is not.</param>
    private readonly record struct Table(FilterTable? Filter, SecurityPlan? Security)
    {
        public bool IsLike(Table other) => (Filter == null || other.Filter == null || Filter.Bits.AsSpan().SequenceEqual(other.Filter.Bits))
            && (Security == null || other.Security == null || Security.IsLike(other.Security));
    }

    public static void Of(KnxProject file) => _ = new TableWatch(file);

    private TableWatch(KnxProject file)
    {
        _file = file;
        file.History.Beginning += Begin;
        file.History.Edited += Edited;
        file.History.Completing += () => Compare();
        // The marks come back with a step. They are right as long as nobody has loaded such a device or changed anything since.
        file.History.Turning += () =>
        {
            if (!(_isTurn = file.History.Clock > file.History.Since || file.History.IsTakingBack)) return;
            if (_isTouched) _tables = null;
            Begin();
        };
        file.History.Turned += () => { if (_isTurn) Compare(); _isTurn = false; };
        // A step that was given up has left everything as it was. It is simpler to look once more.
        file.History.Closed += () => { if (_isTouched) (_tables, _isTouched) = (null, false); };
    }

    private void Begin() => (_tables, _isTouched, _hasNew) = (_tables ?? Look(), false, false);

    private Dictionary<XElement, Table> Look()
    {
        var loaded = _file.Data.Descendants(_file.Ns + "DeviceInstance").Where(d => (string?)d.Attribute(Flag) is "true" or "1").ToList();
        var couplers = loaded.Where(d => (string?)d.Attribute("Address") == "0" && FilterTable.IsCoupler(_file, d)).ToList();
        var secured = loaded.Where(d => SecurityPlan.IsSecured(_file, d)).ToList();
        var filters = couplers.Count == 0 ? [] : FilterTable.Of(_file, couplers);
        var plans = secured.Count == 0 ? [] : SecurityPlan.Of(_file, secured);
        return couplers.Union(secured).ToDictionary(d => d, d => new Table(filters.GetValueOrDefault(d), plans.GetValueOrDefault(d)));
    }

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        var matters = x switch
        {
            XAttribute a => a.Name.LocalName is "Links" or "GroupAddressRefId" or "Address" or "Unfiltered" or "Key" or "ToolKey" or Flag,
            XElement e => e.Name.LocalName is "DeviceInstance" or "Segment" or "Line" or "Area" or "Installation" or "GroupAddress" or "GroupRange"
                or "ComObjectInstanceRefs" or "ComObjectInstanceRef" or "Connectors" or "Send" or "Receive" or "AdditionalGroupAddresses" or "Security",
            _ => false,
        };
        if (!matters) return;
        // A device is new here also when its mark or its key comes with a step, as by a merge.
        if (change != XObjectChange.Remove && x is XElement { Name.LocalName: "DeviceInstance" or "Segment" or "Line" or "Area" or "Installation" or "Security" } or XAttribute { Name.LocalName: "ToolKey" or Flag }) _hasNew = true;
        // Outside of a step it was loaded, or somebody has taken a step back, or it came from another who works in the project.
        if (_file.History.Current == null && !_isTurn) _tables = null; else _isTouched = true;
    }

    private void Compare()
    {
        if (!_isTouched || _tables is not { } before) return;
        _isTouched = false;
        // While no such device is loaded there is nothing to do, and nothing to look for before one is.
        if (before.Count == 0 && !_isTurn) { if (_hasNew) _tables = null; return; }
        var (now, clock) = (Look(), _file.History.Clock);
        foreach (var (device, table) in now)
            if (LoadedInto(device) is { } old ? !old.IsLike(table) : _isTurn) KnxProject.Changed(device, Flag);
        bool IsMarked(XElement device) => (string?)device.Attribute(Flag) != null;
        // One that is taken out of the project keeps its mark, and comes back with it.
        foreach (var (device, table) in before) if (!IsMarked(device) || !now.ContainsKey(device)) _before[device] = (table, clock);
        (_tables, _isTouched) = (now.Where(d => IsMarked(d.Key)).ToDictionary(), false);

        // A step that marks a device knows why. One that is taken back only knows what was true when it was made.
        Table? LoadedInto(XElement device) => before.TryGetValue(device, out var table) ? table
            : _isTurn && _before.TryGetValue(device, out var last) && !_file.Marks.IsNoted(device, Flag, last.When) ? last.Table : null;
    }
}
