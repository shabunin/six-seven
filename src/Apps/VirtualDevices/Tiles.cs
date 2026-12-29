using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>Something in the window that changes while it is seen.</summary>
internal abstract class Seen : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Tell(name);
        return true;
    }

    private protected void Tell(string name) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>A device in the list, with its programming button and its light.</summary>
/// <param name="place">Its place there, see <see cref="DevicePicture"/>.</param>
internal sealed class DeviceRow(int place) : Seen
{
    public int Place => place;
    public string Title { get; set => Set(ref field, value); } = "";
    public string State { get; set => Set(ref field, value); } = "";
    /// <summary>In what it is otherwise than the project; empty when it is the same.</summary>
    public string Difference { get; set => Set(ref field, value); } = "";
    public string Details { get; set => Set(ref field, value); } = "";
    /// <summary>What the programming button is called for who cannot see where it is.</summary>
    public string ButtonName { get; set => Set(ref field, value); } = "";
    public bool IsProgramming { get; set => Set(ref field, value); }
    /// <summary>It is there, with a button that can be pressed.</summary>
    public bool IsHere { get; set => Set(ref field, value); }

    /// <summary>What a screen reader says.</summary>
    public override string ToString() => string.Join(", ", new[] { Title, State, Difference }.Where(t => t != ""));
}

/// <summary>Tiles that stand together: those of a room or of a device.</summary>
/// <param name="key">What they belong to.</param>
internal sealed class TileGroup(object key) : Seen
{
    public object Key => key;
    public string Name { get; set => Set(ref field, value); } = "";
    /// <summary>What is said after the name, such as the floor of a room.</summary>
    public string Details { get; set => Set(ref field, value); } = "";
    public ObservableCollection<Tile> Tiles { get; } = [];
}

/// <summary>Which tile it is. One for a whole channel has no object.</summary>
/// <param name="Place">Where its device stands in the list.</param>
internal readonly record struct TileKey(int Place, string Channel, Look Look, int? Object = null);

/// <summary>A lamp, a blind, a button or a value.</summary>
internal abstract class Tile(TileKey key) : Seen
{
    public TileKey Key => key;
    public string Name { get; set => Set(ref field, value); } = "";
    /// <summary>What the manufacturer calls it.</summary>
    public string Caption { get; private set => Set(ref field, value); } = "";
    /// <summary>Which part of which device it is.</summary>
    public string Details { get; set => Set(ref field, value); } = "";
    /// <summary>The device works. If it does not, it is loaded anew just now, and this is what it was before.</summary>
    public bool IsRunning { get; private set => Set(ref field, value); }
    public bool IsSelected { get; set => Set(ref field, value); }
    /// <summary>It has heard a telegram just now.</summary>
    public bool IsHeard { get; set => Set(ref field, value); }
    /// <summary>What it is like now.</summary>
    public string State { get; private protected set => Set(ref field, value); } = "";
    public ThingPicture? Thing { get; private set; }

    /// <returns>Whether it has heard something since the last time.</returns>
    public bool Show(ThingPicture now, bool isRunning)
    {
        var isHeard = IsRunning && isRunning && Thing is { } before && now.Heard > before.Heard;
        (Thing, IsRunning, Caption) = (now, isRunning, now.Text);
        Show(now);
        return isHeard;
    }

    private protected abstract void Show(ThingPicture now);

    private protected static string Percent(double share) => SixSeven.Virtual.Thing.Percent(share);

    public static Tile Of(TileKey key) => key.Look switch { Look.Lamp => new LampTile(key), Look.Blind => new BlindTile(key), Look.Button => new ButtonTile(key), _ => new ValueTile(key) };
}

internal sealed class LampTile(TileKey key) : Tile(key)
{
    public double Level { get; private set => Set(ref field, value); }

    private protected override void Show(ThingPicture now)
    {
        Level = now.Level;
        State = now.Level == 0 ? "Off" : now.IsDimmable ? Percent(now.Level) : "On";
    }
}

internal sealed class BlindTile(TileKey key) : Tile(key)
{
    /// <summary>How far it is down.</summary>
    public double Level { get; private set => Set(ref field, value); }
    /// <summary>How the slats are turned. One that has none is always shut.</summary>
    public double Slats { get; private set => Set(ref field, value); } = 1;

    private protected override void Show(ThingPicture now)
    {
        (Level, Slats) = (now.Level, now.Slats ?? 1);
        State = $"{now.Direction switch { 1 => "↓ ", -1 => "↑ ", _ => "" }}{Percent(now.Level)}";
    }
}

internal sealed class ButtonTile(TileKey key) : Tile(key)
{
    /// <summary>It has two sides, which do something else.</summary>
    public bool HasSides { get; private set => Set(ref field, value); } = true;
    public string Scene { get; private set => Set(ref field, value); } = "";
    public bool HasLight { get; private set => Set(ref field, value); }
    public bool IsLit { get; private set => Set(ref field, value); }

    private protected override void Show(ThingPicture now)
    {
        (HasSides, HasLight, IsLit) = (now.HasSides, now.IsLit != null, now.IsLit == true);
        Scene = now.Scene is { } n ? $"Scene {n}" : "";
        State = now.IsLit switch { true => "On", false => "Off", null => "" };
    }
}

/// <summary>One group object of a channel of which nothing is known but its values. A person can be its sensor.</summary>
internal sealed class ValueTile(TileKey key) : Tile(key)
{
    /// <summary>What a slider goes over. Types without a usual range are typed into the table.</summary>
    private static (double Least, double Most, double Step)? RangeOf(DataType t) => (t.Main, t.Sub) switch
    {
        (5, 1) or (9, 7) => (0, 100, 1), (5, 3) => (0, 360, 5), (5, _) => (0, 255, 1), (6, _) => (-128, 127, 1),
        (9, 1) => (-10, 40, 0.5), (9, 2) => (-10, 10, 0.5), (9, 27) => (14, 104, 1),
        (9, 4) => (0, 100_000, 500), (7, 13) => (0, 10_000, 50), (9, 22) => (0, 1000, 10),
        (9, 5) => (0, 30, 0.5), (9, 28) => (0, 120, 1), (9, 6) => (95_000, 105_000, 50), (9, 8) => (400, 2000, 10), (9, 26) => (0, 50, 0.5),
        _ => null,
    };

    private DataType _type;
    private int _size;
    private double _number;

    /// <summary>The object of now.</summary>
    public ObjectPicture? Object { get; private set; }
    public ImageSource? Icon { get; private set => Set(ref field, value); }
    /// <summary>It is set with a slider.</summary>
    public bool IsSlider { get; private set => Set(ref field, value); }
    /// <summary>It is one of two values, and a button makes the other one of it.</summary>
    public bool IsSwitch { get; private set => Set(ref field, value); }
    /// <summary>What the button makes of it.</summary>
    public string Other { get; private set => Set(ref field, value); } = "";
    public double Least { get; private set => Set(ref field, value); }
    public double Most { get; private set => Set(ref field, value); } = 1;
    public double Step { get; private set => Set(ref field, value); } = 1;

    /// <summary>Somebody drags the slider. What the device says does not count until it is let go.</summary>
    public bool IsDragged { get; set; }
    /// <summary>Somebody has moved the slider.</summary>
    public event Action<ValueTile>? Moved;

    /// <summary>Where the slider is. Only the user sets it.</summary>
    public double Number
    {
        get => _number;
        set
        {
            if (!Set(ref _number, value) || Wanted is not { } bytes) return;
            State = _type.Show(bytes);
            Moved?.Invoke(this);
        }
    }

    /// <summary>The value where the slider is now.</summary>
    public byte[]? Wanted => _type.OfNumber(_number, _size);
    /// <summary>The value that the button makes.</summary>
    public byte[] Opposite => [(byte)(Object is { Value: [0], Type.Sub: not 17 } or { Type.Sub: 17 } ? 1 : 0)];

    private protected override void Show(ThingPicture now)
    {
        if (now.Objects.FirstOrDefault(o => o.Number == Key.Object) is not { } o) return;
        (Object, _type, _size) = (o, o.Type, o.Value.Length);
        var range = o.IsGiven ? RangeOf(o.Type) : null;
        (IsSlider, IsSwitch, Icon) = (range != null, o.IsGiven && o.Type.Main == 1, Signs.Of(o.Type));
        if (range is { } r) (Least, Most, Step) = r;
        Other = IsSwitch ? o.Type.Show(Opposite) : "";
        if (IsDragged) return;
        State = o.Shown;
        // A value from elsewhere can be beyond the ends of the slider.
        if (IsSlider && o.Type.ToNumber(o.Value) is { } n) Set(ref _number, Math.Clamp(n, Least, Most), nameof(Number));
    }
}

/// <summary>A row of the table with group objects.</summary>
internal sealed class ObjectRow(TileKey key) : Seen
{
    public TileKey Key => key;
    public ObjectPicture? Object { get; private set; }
    public string Address { get; private set => Set(ref field, value); } = "";
    public string Name { get; private set => Set(ref field, value); } = "";
    public string Details { get; private set => Set(ref field, value); } = "";
    /// <summary>What the user types goes to <see cref="Typed"/>.</summary>
    public string Value { get; set { if (Set(ref field, value) && !_isShowing) Typed?.Invoke(this, value); } } = "";
    private bool _isShowing;
    /// <summary>Somebody types in it. What the device says does not count until that is over.</summary>
    public bool IsBeingTyped { get; set; }
    public event Action<ObjectRow, string>? Typed;

    public void Show(ObjectPicture o, ProjectNames names)
    {
        Object = o;
        string Of(ushort a) => names.Groups.GetValueOrDefault(a)?.Address ?? SixSeven.Virtual.Address.Group(a);
        Address = o.Addresses.Count > 0 ? Of(o.Addresses[0]) : "";
        Name = o.Addresses.Count > 0 && names.Groups.GetValueOrDefault(o.Addresses[0])?.Name is { Length: > 0 } name ? name : o.Text;
        Details = string.Join('\n', new[] { $"{o.Number}: {o.Text}", $"Type {o.Type}", $"Flags {o.Flags}", o.Addresses.Count > 1 ? $"Also {string.Join(", ", o.Addresses.Skip(1).Select(Of))}" : "" }.Where(t => t is not ("" or "Type " or "Flags ")));
        Refresh();
    }

    /// <summary>Shows the value of the device again.</summary>
    public void Refresh()
    {
        if (IsBeingTyped || Object is not { } o) return;
        _isShowing = true;
        try { Value = o.Shown; } finally { _isShowing = false; }
    }
}

/// <summary>A line of the table with telegrams.</summary>
internal sealed record TelegramRow(string Time, string From, string To, string Name, string Value, string Details, bool IsHeard)
{
    public static TelegramRow Of(Telegram t, ProjectNames names, Func<ushort, DataType> typeOf, Func<ushort, string> deviceAt)
    {
        var known = names.Groups.GetValueOrDefault(t.To);
        var type = known?.Type is { Main: > 0 } told ? told : typeOf(t.To);
        // Who knows nothing of it can still see its size.
        if (type.Main == 0) type = DataType.OfSize(t.IsShort ? t.Value[0] > 1 ? 3 : 0 : t.Value.Length switch { < 5 => 6 + t.Value.Length, 14 => 14, _ => -1 });
        var value = t.Service switch { Service.GroupRead => "Read", Service.GroupResponse => $"{type.Show(t.Value)} (response)", _ => type.Show(t.Value) };
        return new(t.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture), Address.Individual(t.From), known?.Address ?? Address.Group(t.To), known?.Name ?? "", value,
            string.Join('\n', new[] { $"{t.Time:HH:mm:ss.fff}", $"{Address.Individual(t.From)} {deviceAt(t.From)}".Trim(), type.Main > 0 && t.Service != Service.GroupRead ? $"Type {type}" : "", t.IsHeard ? "" : "Not acknowledged" }.Where(l => l != "")), t.IsHeard);
    }
}
