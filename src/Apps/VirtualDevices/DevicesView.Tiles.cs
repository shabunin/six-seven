using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SixSeven.Virtual;

namespace VirtualDevices;

// Which devices and tiles are seen, in which order, and which of them is selected.
public partial class DevicesView
{
    /// <summary>The devices by their places in the list.</summary>
    private readonly Dictionary<int, DevicePicture> _pictures = [];
    private readonly Dictionary<TileKey, Tile> _tiles = [];
    /// <summary>The types of the group objects, for telegrams to group addresses that have no type.</summary>
    private readonly Dictionary<ushort, DataType> _types = [];
    /// <summary>Null until the project is known.</summary>
    private bool? _isByRoom;
    private bool _hasOthers;

    /// <summary>Whether two pictures have the same tiles with the same names.</summary>
    private static bool IsAlike(DevicePicture a, DevicePicture b) => (a.Id, a.Address, a.IsSeen) == (b.Id, b.Address, b.IsSeen) && a.Things.Count == b.Things.Count && a.Things.Zip(b.Things).All(t =>
        (t.First.Channel, t.First.Look, t.First.OwnName, t.First.Text, t.First.Objects.Count) == (t.Second.Channel, t.Second.Look, t.Second.OwnName, t.Second.Text, t.Second.Objects.Count)
        && t.First.Objects.Zip(t.Second.Objects).All(o => (o.First.Number, o.First.Text, o.First.Type) == (o.Second.Number, o.Second.Text, o.Second.Type) && o.First.Addresses.SequenceEqual(o.Second.Addresses)));

    /// <summary>A tile with its place.</summary>
    /// <param name="First">The group address that it is sorted by. Tiles with the same one belong together, such as a lamp and its button.</param>
    private sealed record Placed(Tile Tile, Room? Room, int Device, int First, int Kind);

    /// <summary>A large project is read one device after the other, and each of them has new tiles. So many of them are taken together.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(0.3);
    private DispatcherOperation? _arranging;
    private DateTime _wantedSince;

    /// <summary>Arranges all of it when nothing else is to be done, or when it has waited for long enough.</summary>
    private void ArrangeSoon()
    {
        if (_arranging == null)
        {
            _wantedSince = DateTime.UtcNow;
            _arranging = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => { if (_watch != null) Arrange(); });
        }
        else if (DateTime.UtcNow - _wantedSince > Longest) _arranging.Priority = DispatcherPriority.Normal;
    }

    /// <summary>Makes the rows and the tiles anew. Those that stay keep what they are, so nothing blinks and the keyboard stays where it is.</summary>
    private void Arrange()
    {
        // What was wanted is done now.
        _arranging?.Abort();
        _arranging = null;
        var (names, devices) = (_watch!.Names, _watch.Devices);
        var places = new Places(names, _pictures.Values);
        var (all, others) = (new List<Placed>(), 0);
        _types.Clear();
        for (var n = 0; n < devices.Count; n++)
        {
            if (!_pictures.TryGetValue(devices[n].Id, out var p)) continue;
            var title = Titled(p);
            foreach (var t in p.Things)
            {
                foreach (var o in t.Objects.Where(o => o.Type.Main > 0)) foreach (var a in o.Addresses) _types.TryAdd(a, o.Type);
                if (!p.IsSeen) continue;
                var linked = t.Objects.Where(o => o.Addresses.Count > 0).ToList();
                if (linked.Count == 0 && ++others > 0 && !_hasOthers) continue;
                var room = places.RoomOf(p.Id, t);
                void Add(TileKey key, string name, IReadOnlyList<ObjectPicture> of)
                {
                    if (!_tiles.TryGetValue(key, out var tile))
                    {
                        tile = _tiles[key] = Tile.Of(key);
                        if (tile is ValueTile v) v.Moved += Moved;
                    }
                    tile.Name = name;
                    tile.Details = $"{title}\n{t.Text}".Trim();
                    Show(tile, t, p.IsRunning);
                    all.Add(new(tile, room, n, of.Count > 0 ? of[0].Addresses[0] : int.MaxValue, key.Look switch { Look.Button => 0, Look.Values => 2, _ => 1 }));
                }
                if (t.Look != Look.Values) Add(new(p.Place, t.Channel, t.Look), places.NameOf(t), linked);
                // Of values without a common name each one is something of its own.
                else foreach (var o in linked.Count > 0 ? linked : t.Objects) Add(new(p.Place, t.Channel, t.Look, o.Number), linked.Count == 1 ? places.NameOf(t) : places.NameOf(o), linked.Count > 0 ? [o] : []);
            }
        }
        var seen = all.Select(p => p.Tile.Key).ToHashSet();
        foreach (var gone in _tiles.Keys.Where(k => !seen.Contains(k)).ToList()) _tiles.Remove(gone);

        var groups = new List<TileGroup>();
        void Group(object key, string name, string details, IEnumerable<Placed> tiles)
        {
            var g = _groups.FirstOrDefault(g => g.Key.Equals(key)) ?? new(key);
            (g.Name, g.Details) = (name, details);
            Take(g.Tiles, [.. tiles.Select(p => p.Tile)]);
            groups.Add(g);
        }
        if (_isByRoom == true)
        {
            var isDouble = names.Rooms.GroupBy(r => r.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            var byRoom = all.OrderBy(p => p.First).ThenBy(p => p.Kind).ThenBy(p => p.Device).ToLookup(p => p.Room);
            foreach (var r in names.Rooms.Where(byRoom.Contains)) Group(r.Id, r.Name, isDouble.Contains(r.Name) && r.Around.Count > 0 ? $"  {r.Around[^1]}" : "", byRoom[r]);
            if (byRoom.Contains(null)) Group("", "No room", "", byRoom[null]);
        }
        else foreach (var g in all.GroupBy(p => p.Device)) Group((devices[g.Key].Id, "device"), Titled(_pictures[devices[g.Key].Id]), "", g);
        Take(_groups, groups);

        (ByRoom.IsOn, ByDevice.IsOn) = (_isByRoom == true, _isByRoom == false);
        (Others.Content, Others.IsOn) = ($"Not linked: {others}", _hasOthers);
        Others.Visibility = others > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = devices.Count == 0 ? "No devices in the project"
            // It is not known yet what will be here.
            : all.Count > 0 || devices.Any(d => d.IsWaiting || d.IsPossible && !_pictures.ContainsKey(d.Id)) ? ""
            : _pictures.Count == 0 ? $"No devices with mask {VirtualDevice.Mask:X4}"
            : _pictures.Values.Any(p => p.IsSeen) ? "No linked group objects" : "No devices loaded";
        Empty.Visibility = Empty.Text != "" ? Visibility.Visible : Visibility.Collapsed;
        ShowRows();
        if (_tile != null && !_tiles.ContainsValue(_tile)) _tile = null;
        ShowObjects();
    }

    /// <summary>Makes a list the same as another one, and leaves in it what stays.</summary>
    private static void Take<T>(ObservableCollection<T> list, IReadOnlyList<T> wanted) where T : class
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < list.Count && list[i] == wanted[i]) continue;
            var at = list.IndexOf(wanted[i]);
            if (at >= 0) list.Move(at, i); else list.Insert(i, wanted[i]);
        }
        while (list.Count > wanted.Count) list.RemoveAt(list.Count - 1);
    }

    /// <summary>The device is another one than before, and its tiles are the same.</summary>
    private void Refresh(DevicePicture p)
    {
        if (!_pictures.ContainsKey(p.Place)) return;
        if (p.IsSeen)
            foreach (var t in p.Things)
                if (t.Look != Look.Values) { if (_tiles.TryGetValue(new(p.Place, t.Channel, t.Look), out var tile)) Show(tile, t, p.IsRunning); }
                else foreach (var o in t.Objects) if (_tiles.TryGetValue(new(p.Place, t.Channel, t.Look, o.Number), out var one)) Show(one, t, p.IsRunning);
        if (_rows.FirstOrDefault(r => r.Place == p.Place) is { } row && _watch!.Devices.FirstOrDefault(d => d.Id == p.Place) is { } device) Fill(row, device);
    }

    // ------------------------------------------------------------ a tile hears something

    private static readonly TimeSpan Glow = TimeSpan.FromSeconds(0.5);
    private readonly DispatcherTimer _heard = new() { Interval = TimeSpan.FromSeconds(0.1) };
    private readonly Dictionary<Tile, DateTime> _glowing = [];

    private void Show(Tile tile, ThingPicture t, bool isRunning)
    {
        if (!tile.Show(t, isRunning)) return;
        tile.IsHeard = true;
        _glowing[tile] = DateTime.UtcNow + Glow;
        _heard.Start();
    }

    private void FadeOut()
    {
        foreach (var (tile, until) in _glowing.ToList())
        {
            if (until > DateTime.UtcNow) continue;
            tile.IsHeard = false;
            _glowing.Remove(tile);
        }
        if (_glowing.Count == 0) _heard.Stop();
    }

    // ------------------------------------------------------------ the list of devices

    /// <summary>What the project has for the device that this one is now.</summary>
    private ProjectDevice? Of(DevicePicture p) => _watch!.Devices.FirstOrDefault(d => d.Id == p.Id);

    private static string AddressOf(DevicePicture p) => p.Address == VirtualDevice.NoAddress ? "" : Address.Individual(p.Address);

    /// <summary>
    /// On a new device only its product can be read. It has the name that the project gives it when it works as that device, or when it has the
    /// address for it.
    /// </summary>
    private string NameOf(DevicePicture p) => Of(p) is not { } d ? "" : p.IsSeen || d.Address != "" && d.Address == AddressOf(p) ? d.Name : d.Product;

    private string Titled(DevicePicture p) => $"{AddressOf(p)} {NameOf(p)}".Trim();

    private static string Number(byte[] serial) => $"{Convert.ToHexString(serial, 0, 2)}:{Convert.ToHexString(serial, 2, 4)}";

    private void ShowRows()
    {
        var known = _rows.ToDictionary(r => r.Place);
        Take(_rows, [.. _watch!.Devices.Select(d =>
        {
            if (!known.TryGetValue(d.Id, out var row)) row = new(d.Id);
            Fill(row, d);
            return row;
        })]);
    }

    private void Fill(DeviceRow row, ProjectDevice d)
    {
        var p = d.IsPossible ? _pictures.GetValueOrDefault(d.Id) : null;
        // Where there is no such device on the line, all that is known is what the project says.
        row.Title = p != null ? Titled(p) : d is { IsPossible: true } ? d.Product : $"{(d.Address == "" ? "–" : d.Address)} {d.Name}";
        // New devices of one product are all called the same, and only their numbers are different.
        row.ButtonName = p == null ? "" : $"Programming button of {row.Title}{(p.Address == VirtualDevice.NoAddress ? $", {Number(p.Serial)}" : "")}";
        (row.IsHere, row.IsProgramming) = (p != null, p?.IsProgramming == true);
        row.State = d switch
        {
            { Error: not null } => "Cannot be read",
            { Mask: "" } => "No application program",
            { Mask: { } mask } => $"Mask {mask}: not simulated",
            _ => p switch
            {
                null => "Reading…",
                { IsProgramming: true } => "Programming mode",
                { Percent: { } percent } => $"Loading {percent} %",
                { IsRefused: true } => "Load state: Error",
                { IsRunning: true } => "Running",
                { Address: VirtualDevice.NoAddress } => "No address",
                _ => "Not loaded",
            },
        };
        // In the middle of a download nothing is as it will be.
        var differs = p is { Percent: null } ? p.Differences : Difference.None;
        row.Difference = differs == Difference.None ? "" : "Differs from project: " + string.Join(", ",
            new[] { (Difference.Address, "address"), (Difference.Program, "application program"), (Difference.Groups, "group addresses"), (Difference.Parameters, "parameters") }.Where(x => differs.HasFlag(x.Item1)).Select(x => x.Item2));
        var of = p != null ? Of(p) ?? d : d;
        row.Details = string.Join('\n', new[]
        {
            row.Title, of.Product, of.Order, of.Program, p == null ? "" : $"Serial number {Number(p.Serial)}", d.Error ?? "",
            differs.HasFlag(Difference.Address) ? $"Address in the project: {(of.Address == "" ? "None" : of.Address)}" : "",
        }.Where(t => t != "").Distinct());
    }

    // ------------------------------------------------------------ what is selected

    /// <summary>Null when a whole device is selected, or nothing.</summary>
    private Tile? _tile;

    private void SelectTile(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is Tile t) Select(t); }

    private void Select(Tile? tile)
    {
        if (_tile != null) _tile.IsSelected = false;
        _tile = tile;
        if (tile != null)
        {
            tile.IsSelected = true;
            Devices.SelectedItem = null;
        }
        ShowObjects();
    }

    private void SelectDevice(object sender, SelectionChangedEventArgs e)
    {
        if (Devices.SelectedItem is not DeviceRow row) return;
        Select(null);
        // Its first tile comes into sight.
        if (_groups.FirstOrDefault(g => g.Tiles.Any(t => t.Key.Place == row.Place)) is { } group && Groups.ItemContainerGenerator.ContainerFromItem(group) is FrameworkElement at) at.BringIntoView();
    }

    /// <summary>Shows the group objects of the tile, or of the whole device, that is selected.</summary>
    private void ShowObjects()
    {
        var row = Devices.SelectedItem as DeviceRow;
        var p = (_tile?.Key.Place ?? row?.Place) is { } place ? _pictures.GetValueOrDefault(place) : null;
        var things = p is not { IsSeen: true } ? [] : _tile is { } t ? p.Things.Where(x => x.Channel == t.Key.Channel).ToList() : p.Things;
        var isAny = things.Any(x => x.Objects.Any(o => o.Addresses.Count > 0));
        var all = things.SelectMany(x => x.Objects.Where(o => o.Addresses.Count > 0 || !isAny).Select(o => (x.Channel, Object: o))).ToList();
        var known = _objects.ToDictionary(o => o.Key);
        Take(_objects, [.. all.Select(x =>
        {
            var key = new TileKey(p!.Place, x.Channel, Look.Values, x.Object.Number);
            if (!known.TryGetValue(key, out var one))
            {
                one = new(key);
                one.Typed += Type;
            }
            one.Show(x.Object, _watch!.Names);
            return one;
        })]);
        Whose.Text = p != null ? Titled(p) : row?.Title ?? "";
        NoObjects.Visibility = all.Count == 0 && (p != null || row != null) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Only what comes from a sensor can be typed. All else comes from the bus.</summary>
    private void MayType(object? sender, DataGridBeginningEditEventArgs e)
    {
        e.Cancel = e.Row.Item is not ObjectRow { Object.IsGiven: true } row || !_pictures.TryGetValue(row.Key.Place, out var p) || !p.IsRunning;
        if (!e.Cancel) ((ObjectRow)e.Row.Item).IsBeingTyped = true;
    }

    private void EndTyping(object? sender, DataGridCellEditEndingEventArgs e) { if (e.Row.Item is ObjectRow row) ShowAgain(row); }

    /// <summary>Shows what the device has, after the table has done what it does with the text.</summary>
    private void ShowAgain(ObjectRow row) => Dispatcher.BeginInvoke(() => { row.IsBeingTyped = false; row.Refresh(); });

    private void Type(ObjectRow row, string text)
    {
        if (row.Object is not { } o) return;
        if (o.Type.Read(text, o.Value.Length) is { } value)
        {
            _notices.Close("type");
            _line?.Set(row.Key.Place, row.Key.Channel, o.Number, value);
        }
        else
        {
            Warn($"\"{text}\" is not a value of {(o.Type.Main > 0 ? $"type {o.Type}" : row.Name)}.", "type");
            ShowAgain(row);
        }
    }

    // ------------------------------------------------------------ views

    private void SetView(object sender, RoutedEventArgs e)
    {
        _isByRoom = sender == ByRoom;
        Set(_settings with { IsByRoom = sender == ByRoom });
        if (_watch != null) Arrange();
    }

    private void SwitchOthers(object sender, RoutedEventArgs e)
    {
        Set(_settings with { HasOthers = _hasOthers = !_hasOthers });
        if (_watch != null) Arrange();
    }
}
