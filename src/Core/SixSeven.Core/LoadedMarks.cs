using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// Keeps the marks of what is loaded true when something is taken back or done again. A step brings the marks along that were
/// there before it, and they tell what was in a device at that time. When something was written into it since then, or
/// others have changed it in the project, nobody knows whether it still has that. Then the marks go off for all that
/// the step has to do with. A mark that is off too often costs a download, and a wrong one is never found.
/// </summary>
internal sealed class LoadedMarks
{
    private const string Address = "IndividualAddressLoaded", Parameters = "ParametersLoaded", Groups = "CommunicationPartLoaded", Settings = "MediumConfigLoaded", Serial = "SerialNumber";
    /// <summary>In the last two ETS keeps what it has loaded, to write only what is different from that the next time.</summary>
    private static readonly string[] All = [Address, "ApplicationProgramLoaded", Parameters, Groups, Settings, "LoadedImage", "CheckSums"];

    private readonly KnxProject _file;
    private readonly History _history;

    // When something came from elsewhere the last time, by the clock of the history: when something was written into a device,
    // when others have changed what a mark of it tells of, or the number of a group address, or anything that all devices in
    // an IP network get, or anything at all.
    private readonly Dictionary<string, long> _written = [], _numbers = [];
    private readonly Dictionary<(string Device, string Mark), long> _changed = [];
    private long _network, _others;
    /// <summary>When a step was taken back or done again that has to do with a mark of a device.</summary>
    private readonly Dictionary<(string Device, string Mark), long> _moved = [];
    /// <summary>For which device something was written the last time to an address, or to the device with a serial number.</summary>
    private readonly Dictionary<string, (long When, string Device)> _places = [];
    /// <summary>The address that each device had then. In the project it may have another one since, when its line has got another number.</summary>
    private readonly Dictionary<string, string> _addresses = [];

    /// <param name="When">When a device was taken out of the project.</param>
    /// <param name="Address">Which address it had.</param>
    /// <param name="Turned">What had been taken back or done again of it just before, and nobody has looked at yet.</param>
    /// <param name="By">The number of what has taken it out.</param>
    private readonly record struct Gone(long When, string? Address, IReadOnlyList<(string Mark, long Since)> Turned, int By);
    /// <summary>All the times that a device was taken out. When one of them is as if it had not been, those before it still count.</summary>
    private readonly Dictionary<string, Stack<Gone>> _gone = [];

    // What the steps have to do with that are taken back or done again now, and when they began.
    private bool _isTurn;
    private long _first;
    private readonly Dictionary<(XElement Device, string Mark), long> _turned = [];
    private readonly Dictionary<string, long> _groups = [];
    private readonly Dictionary<XElement, long> _settings = [];
    private readonly Dictionary<XElement, Gone> _back = [];
    private List<(XElement Installation, bool IsSecured)> _secured = [];
    /// <summary>What was written into devices and is noted once more now. The steps before it have begun anew, so it has to count as later than these.</summary>
    private readonly List<(string Device, string Places)> _again = [];

    public LoadedMarks(KnxProject file)
    {
        (_file, _history) = (file, file.History);
        _history.Edited += Edited;
        _history.Turning += () =>
        {
            Clear();
            _isTurn = _history.Clock > (_first = _history.Since) || _history.IsTakingBack;
            _secured = _isTurn ? IpSettings.Secured(file) : [];
        };
        _history.Turned += Check;
        _history.Remade += (before, now, _) => Remade(before.Edits, now.Edits);
        _history.AsksWhatIsOff = Off;
    }

    private static string Id(XElement e) => (string?)e.Attribute("Id") ?? "";

    /// <param name="around">Where it was before it was taken out, by itself or with its line.</param>
    private static string? AddressOf(XElement device, XElement? around = null)
    {
        string? Of(string name) => (string?)device.Ancestors().Concat(around?.AncestorsAndSelf() ?? []).FirstOrDefault(e => e.Name.LocalName == name)?.Attribute("Address");
        return (Of("Area"), Of("Line"), (string?)device.Attribute("Address")) is ({ } a, { } l, { } d) ? $"{a}.{l}.{d}" : null;
    }

    /// <summary>Newer files leave the first part of an identifier out in a link. The address itself may be gone.</summary>
    private static string Short(string id) => id[(id.LastIndexOf('_') + 1)..];
    private IEnumerable<string> GroupsOf(XElement device) => device.Elements(_file.Ns + "ComObjectInstanceRefs").Elements().SelectMany(DeviceImage.Links).Select(Short).Distinct();

    // ------------------------------------------------------------ what comes from elsewhere

    /// <summary>Raised when something was written into a device, with its identifier and where that was. Others have to know it, also when no mark was changed.</summary>
    public event Action<string, string>? Written;

    /// <summary>Remembers that something was written into a device, or that somebody has looked what is in it. The device may have left the project since.</summary>
    /// <param name="places">The addresses that it had, and its serial number, as far as they are known. Without any it is the address in the project.</param>
    public void Note(XElement device, params ReadOnlySpan<string?> places)
    {
        var (id, at) = (Id(device), string.Join(' ', places.Length > 0 ? places.ToArray().OfType<string>() : [AddressOf(device) ?? ""]));
        Note(id, at);
        ClearOthers(device, at);
        var wasGone = false;
        _history.Add("", () => { }, () =>
        {
            // Others were quicker. Nobody can tell whether they have written into it before or after that.
            if (_isTurn && device.Document != null) foreach (var mark in All) Add(_turned, (device, mark));
            // Somebody had deleted it, and nothing was left of the marks that this had changed. It has come back with those from before.
            if (device.Document == null) wasGone = true;
            else if (wasGone) foreach (var mark in All) device.SetAttributeValue(mark, null);
            _again.Add((id, at));
            ClearOthers(device, at);
            Written?.Invoke(id, at);
        });
        Written?.Invoke(id, at);
    }

    /// <summary>
    /// When another device of the project has the same address or the same serial number, nothing is left of what it was loaded
    /// with. The number belongs to this one from now on. With the same number, a download of the other one would find this one
    /// on the bus and take it away.
    /// </summary>
    private void ClearOthers(XElement device, string places)
    {
        var all = places.Split(' ');
        foreach (var d in _file.Data.Descendants(_file.Ns + "DeviceInstance"))
        {
            if (d == device) continue;
            var isMoved = all.Contains((string?)d.Attribute(Serial));
            if (!isMoved && !all.Contains(AddressOf(d))) continue;
            foreach (var name in All) d.SetAttributeValue(name, null);
            if (isMoved) d.SetAttributeValue(Serial, null);
        }
    }

    /// <summary>The same for what somebody else has written.</summary>
    public void Note(string id, string places)
    {
        var now = _written[id] = ++_history.Clock;
        var all = places.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in all) _places[p] = (now, id);
        if (all.Length > 0) _addresses[id] = all[0];
    }

    /// <summary>Whether something was written into a device since then.</summary>
    public bool IsWritten(XElement device, long since) => _written.GetValueOrDefault(Id(device)) > since;

    /// <summary>The same, or others have changed what a mark of it tells of.</summary>
    public bool IsNoted(XElement device, string mark, long since) => IsWritten(device, since) || IsChanged(device, mark, since);

    private bool IsChanged(XElement device, string mark, long since) => _changed.GetValueOrDefault((Id(device), mark)) > since
        || mark == Settings && _network > since && IpSettings.IsFor(_file, device) || mark == Groups && _numbers.Count > 0 && GroupsOf(device).Any(g => _numbers.GetValueOrDefault(g) > since);

    // ------------------------------------------------------------ what is under way

    /// <summary>For something that is taken from the project now, to be loaded into a device or compared with it.</summary>
    /// <returns>What to ask with in the end whether it is still so.</returns>
    public long Take() => _history.Clock++;

    /// <summary>
    /// Whether others have changed what a mark of a device tells of since then, or something was taken back or done again that
    /// has to do with it. When a group address comes back, nothing is changed in the devices that are still linked with it.
    /// </summary>
    public bool IsOther(XElement device, string mark, long since) => _moved.GetValueOrDefault((Id(device), mark)) > since || IsChanged(device, mark, since);

    // ------------------------------------------------------------ what is changed

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        if (around == null) return;
        var isMark = x is XAttribute { Name.LocalName: var name } && around.Name.LocalName == "DeviceInstance" && (name == "LastModified" || All.Contains(name));
        if (isMark && _history.IsQuietAgain) _again.Add((Id(around), ""));
        foreach (var d in Devices(x).ToList())
        {
            if (change == XObjectChange.Remove)
            {
                if (_history.IsSilent) continue;
                if (!_gone.TryGetValue(Id(d), out var all)) _gone[Id(d)] = all = [];
                all.Push(new(_back.TryGetValue(d, out var before) ? before.When : _history.Clock, AddressOf(d, around), _isTurn ? [.. TurnedOf(d)] : [], _history.Number));
                continue;
            }
            if (_isTurn && LastGone(d) is { } gone)
            {
                // It has the marks that it went with.
                _back[d] = gone;
                if (AddressOf(d) != gone.Address) Add(_turned, (d, Address));
            }
            // What others were quicker than is as if it had not been, and is done once more.
            if (_history.IsSilent && _gone.GetValueOrDefault(Id(d)) is { Count: > 0 } times) times.Pop();
        }
        if (_isTurn) Turned(x, around);
        else if (_history.Author != null)
        {
            Other(x, around);
            if (change != XObjectChange.Add) return;
            foreach (var d in Devices(x))
            {
                // While it was not there, no mark of it went off, whatever was done here.
                if (LastGone(d) is not { } gone || gone.By != _history.Number) foreach (var mark in All) _changed[(Id(d), mark)] = _others;
                // In another line it has another address, even if its own number is the same.
                else if (gone.Address != AddressOf(d)) _changed[(Id(d), Address)] = _others;
            }
        }
        else if (isMark && _history.IsQuiet) _written[Id(around)] = ++_history.Clock;
    }

    /// <summary>When a device was taken out the last time.</summary>
    private Gone? LastGone(XElement device) => _gone.TryGetValue(Id(device), out var all) && all.TryPeek(out var gone) ? gone : null;

    /// <summary>Others have changed something, or it is another now because of them.</summary>
    private void Other(XObject x, XElement around)
    {
        _others = ++_history.Clock;
        foreach (var (device, mark) in Of(x, around)) _changed[(Id(device), mark)] = _others;
        foreach (var g in Numbers(x, around)) _numbers[g] = _others;
        // One more device, or one secured more, may change how all of them talk.
        if (IpSettings.Place(x, around) is { } place && place.AncestorsAndSelf(_file.Ns + "DeviceInstance").FirstOrDefault() is { } one) _changed[(Id(one), Settings)] = _others;
        else if (x is XElement { Name.LocalName: "DeviceInstance" or "Segment" or "Line" or "Area" or "Security" } || around.Name.LocalName is "Security" or "Line" or "Installation") _network = _others;
    }

    private IEnumerable<XElement> Devices(XObject x) => x is XElement { Name.LocalName: "DeviceInstance" or "Segment" or "Line" or "Area" } part ? part.DescendantsAndSelf(_file.Ns + "DeviceInstance") : [];

    /// <summary>
    /// The marks that are off after a step, of those that it has to do with. When the step is done once more, they have to be
    /// off again. The step may not have taken them off itself, for they were off already after the one before. That one may
    /// come to nothing the next time.
    /// </summary>
    private HashSet<(string Device, string Mark)> Off(IReadOnlyList<HistoryEdit> edits)
    {
        var (off, groups, places) = (new HashSet<(string, string)>(), new HashSet<string>(), new HashSet<XElement>());
        void Look(XElement device, string mark) { if (device.Attribute(mark) == null) off.Add((Id(device), mark)); }
        foreach (var edit in edits)
        {
            (XObject What, XElement Around)? one = edit switch
            {
                ValueEdit v when !IsMark(v) => (new XAttribute(v.Name, ""), v.Of),
                PartEdit p => (p.Part, p.Around),
                _ => null,
            };
            if (one is not var (x, around)) continue;
            foreach (var (device, mark) in Of(x, around)) Look(device, mark);
            foreach (var d in Devices(x)) Look(d, Address);
            groups.UnionWith(Numbers(x, around));
            if (IpSettings.Place(x, around) is { } place) places.Add(place);
        }
        if (groups.Count > 0) foreach (var d in _file.Data.Descendants(_file.Ns + "DeviceInstance")) if (d.Attribute(Groups) == null && GroupsOf(d).Any(groups.Contains)) Look(d, Groups);
        foreach (var place in places) foreach (var d in IpSettings.Marked(_file, place)) Look(d, Settings);
        return off;
    }

    private static bool IsMark(HistoryEdit e) => e is ValueEdit { Of.Name.LocalName: "DeviceInstance", Name.LocalName: var name } && (name == "LastModified" || All.Contains(name));

    /// <summary>
    /// A step was done once more, since others were faster. A device that was loaded after it has what the step had come to
    /// the first time. When it has come to something else now, that is as if others had changed it. So it is when a mark is on
    /// now that was off then: what was done after the step had no mark to take off.
    /// </summary>
    private void Remade(IReadOnlyList<HistoryEdit> before, IReadOnlyList<HistoryEdit> now)
    {
        static object Key(HistoryEdit e) => e switch { ValueEdit v => (v.Of, v.Name, v.To), PartEdit p => (p.Part, p.Around, p.HasCome), _ => e };
        static bool IsNothing(HistoryEdit e) => e is ValueEdit { From: var from, To: var to } && from == to;
        var rest = before.Where(e => !IsMark(e)).ToLookup(Key);
        var same = new HashSet<HistoryEdit>();
        foreach (var e in now)
            if (rest[Key(e)].FirstOrDefault(o => e is not PartEdit p || XNode.DeepEquals(p.Copy, ((PartEdit)o).Copy)) is { } old) { same.Add(e); same.Add(old); }
        foreach (var e in before.Concat(now))
        {
            if (IsMark(e) || IsNothing(e) || same.Contains(e)) continue;
            if (e is ValueEdit v) Other(new XAttribute(v.Name, ""), v.Of);
            else if (e is PartEdit p)
            {
                Other(p.Part, p.Around);
                foreach (var d in Devices(p.Part)) foreach (var mark in All) _changed[(Id(d), mark)] = _others;
            }
        }
        var marks = before.Where(IsMark).Cast<ValueEdit>().ToLookup(v => (v.Of, v.Name));
        foreach (var mark in now.Where(IsMark).Cast<ValueEdit>().GroupBy(v => (v.Of, v.Name)))
            if (mark.Last().To != null && marks[mark.Key].LastOrDefault()?.To == null) _changed[(Id(mark.Key.Of), mark.Key.Name.LocalName)] = ++_history.Clock;
    }

    private void Turned(XObject x, XElement around)
    {
        foreach (var one in Of(x, around)) Add(_turned, one);
        foreach (var g in Numbers(x, around)) Add(_groups, g);
        if (IpSettings.Place(x, around) is { } place) Add(_settings, place);
    }

    private void Add<T>(Dictionary<T, long> to, T what) where T : notnull => to[what] = Math.Min(to.GetValueOrDefault(what, long.MaxValue), _history.Since);

    /// <summary>The group addresses that come or go, or change in what the devices have of them. Somebody else may have linked one just now, so it is not enough to look at the devices.</summary>
    private static IEnumerable<string> Numbers(XObject x, XElement around) => x switch
    {
        XAttribute { Name.LocalName: "Address" or "Key" or "Security" } when around.Name.LocalName == "GroupAddress" => [Short(Id(around))],
        XElement { Name.LocalName: "GroupAddress" or "GroupRange" } e => e.DescendantsAndSelf().Where(g => g.Name.LocalName == "GroupAddress").Select(g => Short(Id(g))),
        _ => [],
    };

    /// <summary>Which marks tell of something that is changed in the project.</summary>
    private IEnumerable<(XElement Device, string Mark)> Of(XObject x, XElement around)
    {
        var attribute = (x as XAttribute)?.Name.LocalName ?? "";
        if (around.Name.LocalName is "Line" or "Area") return attribute == "Address" ? around.Descendants(_file.Ns + "DeviceInstance").Select(d => (d, Address)) : [];
        // The part of the device that it lies in.
        var part = x as XElement;
        for (var e = around; e != null; (part, e) = (e, e.Parent))
        {
            if (e.Name.LocalName != "DeviceInstance") continue;
            string[] marks = part?.Name.LocalName switch
            {
                null => attribute switch
                {
                    "Address" => [Address],
                    // With another program the rest means something else.
                    "ProductRefId" or "Hardware2ProgramRefId" or "IsSecureMode" => All,
                    _ => All.Contains(attribute) ? [attribute] : [],
                },
                "ParameterInstanceRefs" or "ModuleInstances" or "ChannelInstances" or "BinaryData" => [Parameters],
                "ComObjectInstanceRefs" => attribute is "Text" or "FunctionText" or "Description" or "Context" ? [] : [Groups],
                // The parameters have brought other group objects.
                ProjectParts.Tree => [Groups],
                "Security" => All,
                _ => [],
            };
            return marks.Select(m => (e, m));
        }
        return [];
    }

    /// <summary>What has been turned of a device until now. When it goes, nobody can look at it any more until it comes back.</summary>
    private IEnumerable<(string Mark, long Since)> TurnedOf(XElement device)
    {
        foreach (var ((d, mark), since) in _turned) if (d == device) yield return (mark, since);
        if (_groups.Count > 0) foreach (var g in GroupsOf(device)) if (_groups.TryGetValue(g, out var since)) yield return (Groups, since);
        if (_settings.Count + _secured.Count > 0) yield return (Settings, _first);
        if (_back.TryGetValue(device, out var gone)) foreach (var t in gone.Turned) yield return t;
    }

    // ------------------------------------------------------------ afterwards

    private void Clear()
    {
        _isTurn = false;
        _turned.Clear();
        _groups.Clear();
        _settings.Clear();
        _back.Clear();
    }

    private void Check()
    {
        if (_isTurn) CheckTurned();
        foreach (var (device, places) in _again) Note(device, places);
        _again.Clear();
    }

    private void CheckTurned()
    {
        void Mark(XElement device, string mark, long since) => _turned[(device, mark)] = Math.Min(_turned.GetValueOrDefault((device, mark), long.MaxValue), since);
        // What belongs to a group address or to a network belongs to all devices there.
        if (_groups.Count > 0) foreach (var d in _file.Data.Descendants(_file.Ns + "DeviceInstance")) foreach (var g in GroupsOf(d)) if (_groups.TryGetValue(g, out var since)) Mark(d, Groups, since);
        foreach (var (i, was) in _secured) if (i.Document != null && IpSettings.IsRoutingSecured(_file, i) != was) Add(_settings, i);
        foreach (var (place, since) in _settings) foreach (var d in IpSettings.Marked(_file, place)) Mark(d, Settings, since);
        foreach (var (d, gone) in _back)
        {
            foreach (var mark in All) Mark(d, mark, gone.When);
            foreach (var (mark, since) in gone.Turned) Mark(d, mark, since);
        }
        var (turned, back) = (_turned.ToList(), _back.ToList());
        Clear();
        foreach (var ((d, mark), since) in turned)
        {
            if (d.Document == null)
            {
                if (_gone.TryGetValue(Id(d), out var all) && all.TryPop(out var gone)) all.Push(gone with { Turned = [.. gone.Turned, (mark, since)] });
                continue;
            }
            _moved[(Id(d), mark)] = _history.Clock;
            // What was loaded for another device of the project into the same one has left nothing of what was in it.
            bool IsOther(string? place) => place != null && _places.TryGetValue(place, out var at) && at.When > since && at.Device != Id(d);
            var isMoved = IsOther((string?)d.Attribute(Serial));
            if (isMoved) d.SetAttributeValue(Serial, null);
            if (isMoved || IsOther(AddressOf(d))) foreach (var name in All) d.SetAttributeValue(name, null);
            else if (_history.IsTakingBack || _history.WasOff?.Contains((Id(d), mark)) == true || IsNoted(d, mark, since) || mark == Address && _addresses.TryGetValue(Id(d), out var last) && last != AddressOf(d)) d.SetAttributeValue(mark, null);
        }
        // Its group addresses, its network and its line may have been changed by others while it was not there.
        foreach (var (d, gone) in back)
            if (d.Document != null && _others > gone.When)
                foreach (var name in AddressOf(d) == gone.Address ? new[] { Groups, Settings } : [Groups, Settings, Address]) d.SetAttributeValue(name, null);
    }
}
