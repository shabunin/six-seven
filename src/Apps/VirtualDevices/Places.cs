namespace VirtualDevices;

/// <summary>Finds a name and a room for what the devices have. An app cannot ask anybody for that, so it looks how the project is linked.</summary>
internal sealed class Places
{
    private readonly ProjectNames _names;
    private readonly ILookup<ushort, RoomFunction> _functions;
    private readonly ILookup<ushort, Room> _buttons;

    public Places(ProjectNames names, IEnumerable<DevicePicture> devices)
    {
        _names = names;
        _functions = names.Functions.SelectMany(f => f.Addresses.Distinct().Select(a => (Address: a, Of: f))).ToLookup(x => x.Address, x => x.Of);
        _buttons = devices.SelectMany(d => d.Things.Where(t => t.Look == Look.Button).SelectMany(t => RoomOf(d.Id, t) is { } room
                ? t.Objects.Where(o => o.Sends && o.Addresses.Count > 0).Select(o => (Address: o.Addresses[0], Room: room)) : []))
            .ToLookup(x => x.Address, x => x.Room);
    }

    /// <summary>
    /// A button is where its device is. A lamp or a blind is somewhere else than its device most of the time. It is where a room has a
    /// function for it, or else where the button is that switches it.
    /// </summary>
    public Room? RoomOf(int device, ThingPicture t)
    {
        var own = _names.Places.GetValueOrDefault(device);
        Room? ByFunction() => Best(t, _functions, f => f.Room.Around.Count)?.Room;
        // Many wires of usual buttons end in a cabinet, too.
        return t.Look is Look.Button or Look.Values ? own is { IsCabinet: false } ? own : ByFunction() ?? own
            : ByFunction() ?? Best(t, _buttons, r => r.Around.Count) ?? own;
    }

    public string NameOf(ThingPicture t) => t.OwnName is { Length: > 0 } own ? own
        : Best(t, _functions, f => f.Room.Around.Count)?.Name is { Length: > 0 } function ? function
        : Beginning([.. t.Objects.Where(o => o.Addresses.Count > 0).Select(o => NameOf(o.Addresses[0])).Where(n => n != "").Distinct()]) ?? t.Text;

    /// <summary>The name of one value of several, such as the temperature of a weather station.</summary>
    public string NameOf(ObjectPicture o) => o.Addresses.Count > 0 && NameOf(o.Addresses[0]) is { Length: > 0 } name ? name : o.Text;

    private string NameOf(ushort address) => _names.Groups.GetValueOrDefault(address)?.Name ?? "";

    /// <summary>What most of the group addresses belong to. The first address of an object counts more, for the others are often those of a whole house. A room within another one is the better one.</summary>
    private static T? Best<T>(ThingPicture t, ILookup<ushort, T> at, Func<T, int> depth) where T : class =>
        t.Objects.SelectMany(o => o.Addresses.SelectMany((a, i) => at[a].Distinct().Select(x => (What: x, Weight: i == 0 ? 2 : 1))))
            .GroupBy(x => x.What).OrderByDescending(g => g.Sum(x => x.Weight)).ThenByDescending(g => depth(g.Key)).FirstOrDefault()?.Key;

    /// <summary>The words that all names begin with, as in "Ceiling, on/off" and "Ceiling, status". When there are none, it is the first name.</summary>
    internal static string? Beginning(IReadOnlyList<string> names)
    {
        if (names.Count == 0) return null;
        var alike = 0;
        while (names.All(n => alike < n.Length && n[alike] == names[0][alike])) alike++;
        // Half a word is none.
        if (names.Any(n => alike < n.Length && char.IsLetterOrDigit(n[alike]))) while (alike > 0 && char.IsLetterOrDigit(names[0][alike - 1])) alike--;
        return names[0][..alike].TrimEnd(' ', ',', ';', ':', '.', '-', '–', '/', '|', '_', '(') is { Length: > 2 } words ? words : names[0];
    }
}
