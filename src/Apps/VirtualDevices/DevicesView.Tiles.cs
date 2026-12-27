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
    private readonly Dictionary<int, DevicePicture> _pictures = [];
    private readonly Dictionary<TileKey, Tile> _tiles = [];
    /// <summary>The types of the group objects, for telegrams to group addresses that have no type.</summary>
    private readonly Dictionary<ushort, DataType> _types = [];
    /// <summary>Null until the project is known.</summary>
    private bool? _isByRoom;
    private bool _hasOthers;

    /// <summary>Whether two pictures have the same tiles.</summary>
    private static bool IsAlike(DevicePicture a, DevicePicture b) => a.IsRunning == b.IsRunning && a.Things.Count == b.Things.Count && a.Things.Zip(b.Things).All(t =>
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
            foreach (var t in p.Things)
            {
                foreach (var o in t.Objects.Where(o => o.Type.Main > 0)) foreach (var a in o.Addresses) _types.TryAdd(a, o.Type);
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
                    tile.Details = $"{devices[n].Address} {devices[n].Name}\n{t.Text}".Trim();
                    Show(tile, t, p.IsRunning);
                    all.Add(new(tile, room, n, of.Count > 0 ? of[0].Addresses[0] : int.MaxValue, key.Look switch { Look.Button => 0, Look.Values => 2, _ => 1 }));
                }
                if (t.Look != Look.Values) Add(new(p.Id, t.Channel, t.Look), places.NameOf(t), linked);
                // Of values without a common name each one is something of its own.
                else foreach (var o in linked.Count > 0 ? linked : t.Objects) Add(new(p.Id, t.Channel, t.Look, o.Number), linked.Count == 1 ? places.NameOf(t) : places.NameOf(o), linked.Count > 0 ? [o] : []);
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
        else foreach (var g in all.GroupBy(p => p.Device)) Group((devices[g.Key].Id, "device"), Titled(devices[g.Key]), "", g);
        Take(_groups, groups);

        (ByRoom.IsOn, ByDevice.IsOn) = (_isByRoom == true, _isByRoom == false);
        (Others.Content, Others.IsOn) = ($"Not linked: {others}", _hasOthers);
        Others.Visibility = others > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = devices.Count == 0 ? "No devices in the project." : all.Count == 0 && devices.All(d => !d.IsWaiting) ? "No linked group objects." : "";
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
        if (!_pictures.ContainsKey(p.Id)) return;
        foreach (var t in p.Things)
            if (t.Look != Look.Values) { if (_tiles.TryGetValue(new(p.Id, t.Channel, t.Look), out var tile)) Show(tile, t, p.IsRunning); }
            else foreach (var o in t.Objects) if (_tiles.TryGetValue(new(p.Id, t.Channel, t.Look, o.Number), out var one)) Show(one, t, p.IsRunning);
        if (_rows.FirstOrDefault(r => r.Id == p.Id) is { } row && _watch!.Devices.FirstOrDefault(d => d.Id == p.Id) is { } device) Fill(row, device);
    }

    // ------------------------------------------------------------ a tile hears something

    private static readonly TimeSpan Glow = TimeSpan.FromSeconds(0.5);
    private readonly DispatcherTimer _heard = new() { Interval = TimeSpan.FromSeconds(0.1) };
    private readonly Dictionary<Tile, DateTime> _glowing = [];

    private void Show(Tile tile, ThingPicture t, bool isLoaded)
    {
        if (!tile.Show(t, isLoaded)) return;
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

    private static string Titled(ProjectDevice d) => $"{(d.Address == "" ? "–" : d.Address)} {d.Name}";

    private void ShowRows()
    {
        var known = _rows.ToDictionary(r => r.Id);
        Take(_rows, [.. _watch!.Devices.Select(d =>
        {
            if (!known.TryGetValue(d.Id, out var row)) row = new(d.Id);
            Fill(row, d);
            return row;
        })]);
    }

    private void Fill(DeviceRow row, ProjectDevice d)
    {
        var p = _pictures.GetValueOrDefault(d.Id);
        row.Title = Titled(d);
        row.ButtonName = $"Programming button of {Titled(d)}";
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
                { IsRunning: true } => "Running",
                { Address: VirtualDevice.NoAddress } => "No address",
                _ => "Not loaded",
            },
        };
        var differs = p?.Differences ?? Difference.None;
        row.Difference = differs == Difference.None ? "" : "Differs from project: " + string.Join(", ",
            new[] { (Difference.Address, "address"), (Difference.Program, "application program"), (Difference.Groups, "group addresses"), (Difference.Parameters, "parameters") }.Where(x => differs.HasFlag(x.Item1)).Select(x => x.Item2));
        row.Details = string.Join('\n', new[] { Titled(d), d.Order, d.Error ?? "", p != null && p.Address != VirtualDevice.NoAddress && differs.HasFlag(Difference.Address) ? $"Address in the device: {Address.Individual(p.Address)}" : "" }.Where(t => t != ""));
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
        if (_groups.FirstOrDefault(g => g.Tiles.Any(t => t.Key.Device == row.Id)) is { } group && Groups.ItemContainerGenerator.ContainerFromItem(group) is FrameworkElement at) at.BringIntoView();
    }

    /// <summary>Shows the group objects of the tile, or of the whole device, that is selected.</summary>
    private void ShowObjects()
    {
        var id = _tile?.Key.Device ?? (Devices.SelectedItem as DeviceRow)?.Id;
        var device = _watch?.Devices.FirstOrDefault(d => d.Id == id);
        var things = id == null || !_pictures.TryGetValue(id.Value, out var p) ? [] : _tile is { } t ? p.Things.Where(x => x.Channel == t.Key.Channel).ToList() : p.Things;
        var isAny = things.Any(x => x.Objects.Any(o => o.Addresses.Count > 0));
        var all = things.SelectMany(x => x.Objects.Where(o => o.Addresses.Count > 0 || _tile != null && !isAny).Select(o => (x.Channel, Object: o))).ToList();
        var known = _objects.ToDictionary(o => o.Key);
        Take(_objects, [.. all.Select(x =>
        {
            var key = new TileKey(id!.Value, x.Channel, Look.Values, x.Object.Number);
            if (!known.TryGetValue(key, out var row))
            {
                row = new(key);
                row.Typed += Type;
            }
            row.Show(x.Object, _watch!.Names);
            return row;
        })]);
        Whose.Text = device == null ? "" : Titled(device);
    }

    /// <summary>Only what comes from a sensor can be typed. All else comes from the bus.</summary>
    private void MayType(object? sender, DataGridBeginningEditEventArgs e)
    {
        e.Cancel = e.Row.Item is not ObjectRow { Object.IsGiven: true } row || !_pictures.TryGetValue(row.Key.Device, out var p) || !p.IsRunning;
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
            _line?.Set(row.Key.Device, row.Key.Channel, o.Number, value);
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
