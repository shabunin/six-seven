using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// Marks the couplers whose filter table is not the loaded one any more. Whoever links a group address to a device on
/// another line changes no coupler, but the couplers between would stop its telegrams until they are loaded again.
/// </summary>
internal sealed class CouplerWatch
{
    private const string Flag = "CommunicationPartLoaded";
    private readonly KnxProject _file;
    /// <summary>What the couplers have that are loaded. Null when it has to be found out anew.</summary>
    private Dictionary<XElement, FilterTable>? _tables;
    /// <summary>What the others had when they were marked the last time, and when that was.</summary>
    private readonly Dictionary<XElement, (FilterTable Table, long When)> _before = [];
    private bool _isTouched, _hasNew, _isTurn;

    public static void Of(KnxProject file) => _ = new CouplerWatch(file);

    private CouplerWatch(KnxProject file)
    {
        _file = file;
        file.History.Beginning += Begin;
        file.History.Edited += Edited;
        file.History.Completing += () => Compare();
        // The marks come back with a step. They are right as long as nobody has loaded a coupler or changed anything since.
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

    private Dictionary<XElement, FilterTable> Look()
    {
        var couplers = _file.Data.Descendants(_file.Ns + "DeviceInstance")
            .Where(d => (string?)d.Attribute("Address") == "0" && (string?)d.Attribute(Flag) is "true" or "1").Where(d => FilterTable.IsCoupler(_file, d)).ToList();
        return couplers.Count == 0 ? [] : FilterTable.Of(_file, couplers);
    }

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        var matters = x switch
        {
            XAttribute a => a.Name.LocalName is "Links" or "GroupAddressRefId" or "Address" or "Unfiltered" or Flag,
            XElement e => e.Name.LocalName is "DeviceInstance" or "Segment" or "Line" or "Area" or "Installation" or "GroupAddress" or "GroupRange"
                or "ComObjectInstanceRefs" or "ComObjectInstanceRef" or "Connectors" or "Send" or "Receive" or "AdditionalGroupAddresses",
            _ => false,
        };
        if (!matters) return;
        if (change == XObjectChange.Add && x is XElement { Name.LocalName: "DeviceInstance" or "Segment" or "Line" or "Area" or "Installation" }) _hasNew = true;
        // Outside of a step it was loaded, or somebody has taken a step back, or it came from another who works in the project.
        if (_file.History.Current == null && !_isTurn) _tables = null; else _isTouched = true;
    }

    private void Compare()
    {
        if (!_isTouched || _tables is not { } before) return;
        _isTouched = false;
        // While no coupler is loaded there is nothing to do, and nothing to look for before one is.
        if (before.Count == 0 && !_isTurn) { if (_hasNew) _tables = null; return; }
        var (now, clock) = (Look(), _file.History.Clock);
        foreach (var (coupler, table) in now)
            if (LoadedInto(coupler) is { } old ? !old.Bits.AsSpan().SequenceEqual(table.Bits) : _isTurn) KnxProject.Changed(coupler, Flag);
        bool IsMarked(XElement coupler) => (string?)coupler.Attribute(Flag) != null;
        foreach (var (coupler, table) in before) if (!IsMarked(coupler)) _before[coupler] = (table, clock);
        (_tables, _isTouched) = (now.Where(c => IsMarked(c.Key)).ToDictionary(), false);

        // A step that marks a coupler knows why. One that is taken back only knows what was true when it was made.
        FilterTable? LoadedInto(XElement coupler) => before.TryGetValue(coupler, out var table) ? table
            : _isTurn && _before.TryGetValue(coupler, out var last) && !_file.Marks.IsNoted(coupler, Flag, last.When) ? last.Table : null;
    }
}
