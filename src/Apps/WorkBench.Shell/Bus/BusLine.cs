using System.Globalization;
using System.Windows.Media;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;

namespace SixSeven.Host;

/// <summary>What makes a telegram stand out in the monitor. One that is several of them gets the colour of the first.</summary>
internal enum LineMark { None, Invalid, NotConfirmed, Repeated, UnknownSource, UnknownDestination, Secure }

/// <summary>A telegram as a line of the monitor.</summary>
internal sealed class BusLine(Heard heard, BusNames names) : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>All that the monitor can show. Some of it is there only when it is asked for.</summary>
    internal static readonly Column[] Columns =
    [
        new("#", nameof(Number), 0.4),
        new("Time", nameof(When), 0.8) { Order = nameof(Number) },
        new("Service", nameof(Direction), 0.6),
        Column.Sign("Flags", nameof(Flags), "R: repeated, S: secure, N: not confirmed, E: with an error"),
        new("Prio", nameof(Priority), 0.5),
        new("Source", nameof(From), 0.6) { Order = nameof(FromNumber) },
        new("Source Name", nameof(FromName), 1.2),
        new("Source Description", nameof(FromDescription), 1.2) { IsExtra = true },
        new("Destination", nameof(To), 0.6) { Order = nameof(ToNumber) },
        new("Destination Name", nameof(ToName), 1.4),
        new("Destination Description", nameof(ToDescription), 1.2) { IsExtra = true },
        new("Function", nameof(Function), 0.9),
        new("Building Part", nameof(Room), 0.9),
        Column.Sign("Hops", nameof(Hops), "How many couplers it may still go through"),
        new("Type", nameof(What), 0.8),
        new("Data Type", nameof(DataType), 0.9),
        new("Info", nameof(Info), 1.2) { Look = ColumnLook.Code },
        new("Value", nameof(Value), 0.8) { IsExtra = true },
        new("Raw Data", nameof(Frame), 1.4) { IsExtra = true, Look = ColumnLook.Code },
        new("Security", nameof(Security), 0.6) { IsExtra = true },
        new("By", nameof(Who), 0.6) { IsExtra = true },
    ];

    public Heard Heard => heard;
    public Telegram Telegram => heard.Telegram;
    public bool IsRawMonitor => heard.Monitor is { Telegram: null };

    /// <summary>When the first one that is shown was heard, and the one before this.</summary>
    internal DateTime First { get; init; } = heard.Time;
    internal DateTime Before { get; init; } = heard.Time;

    public long Number => heard.Number;
    public string Time => heard.Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
    public string When => Preferences.Current.MonitorTime switch
    {
        "Date" => $"{heard.Time.ToString("d", CultureInfo.CurrentCulture)} {Time}",
        "First" => Long(heard.Time - First),
        "Before" => Long(heard.Time - Before),
        _ => Time,
    };
    private static string Long(TimeSpan t) => $"+{(t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss\\.fff}" : t.ToString("mm\\:ss\\.fff", CultureInfo.InvariantCulture))}";

    public string Direction => IsRawMonitor ? "raw" : Telegram.IsOwn ? "to bus" : "from bus";
    public string Flags => string.Concat(Telegram.IsRepeated ? "R" : "", Telegram.IsSecure ? "S" : "", Telegram.IsFailed ? "N" : "", heard.Monitor?.HasError == true ? "E" : "");
    public string Priority => IsRawMonitor ? "" : $"{Telegram.Priority}";
    public string Hops => IsRawMonitor ? "" : $"{Telegram.Hops}";
    public string Security => Telegram.IsSecure ? "Data Secure" : "";

    public string From => IsRawMonitor ? "" : KnxAddress.Individual(Telegram.Source);
    public int FromNumber => IsRawMonitor ? -1 : Telegram.Source;
    public string FromName => IsRawMonitor ? "" : names.NameOfDevice(Telegram.Source) is { Length: > 0 } name ? name : Telegram.IsOwn ? "(this connection)" : "";
    public string FromDescription => IsRawMonitor ? "" : names.Device(Telegram.Source)?.Description ?? "";
    public string To => IsRawMonitor ? "" : Telegram.IsBroadcast ? "all" : Telegram.IsGroup ? names.Text(Telegram.Destination) : KnxAddress.Individual(Telegram.Destination);
    // First the devices, and then the group addresses.
    public int ToNumber => IsRawMonitor ? -1 : (Telegram.IsGroup ? 0x10000 : 0) + Telegram.Destination;
    public string ToName => IsRawMonitor || Telegram.IsBroadcast ? "" : Telegram.IsGroup ? names.NameOfGroup(Telegram.Destination) : names.NameOfDevice(Telegram.Destination);
    public string ToDescription => IsRawMonitor || Telegram.IsBroadcast ? "" : (Telegram.IsGroup ? Group?.Description : names.Device(Telegram.Destination)?.Description) ?? "";

    private GroupAddress? Group => IsRawMonitor || !Telegram.IsGroup || Telegram.IsBroadcast ? null : names.Group(Telegram.Destination);
    private Functions.Use? Use => Group is { } g ? Functions.Of(g).FirstOrDefault() : null;
    public string Function => Use?.Function.Name ?? "";
    public string Room => Use?.Part.Name ?? "";
    public string DataType => IsRawMonitor || !Telegram.IsGroupValue ? "" : names.NameOfType(names.TypeOf(Telegram.Destination));

    public string What
    {
        get
        {
            if (heard.Monitor is { } bm)
            {
                if (bm.Ack is { } ack) return $"{ack} [#{bm.SequenceNumber}]";
                var note = bm.StatusNote;
                if (bm.Telegram == null) return note.Length > 0 ? $"Raw TP1 ({note})" : "Raw TP1";
                var text = Telegram.IsSecure ? $"{Telegram.Text} [secure]" : Telegram.Text;
                if (Telegram.IsRepeated) text += " (repeated)";
                return note.Length > 0 ? $"{text} ({note})" : text;
            }
            var plain = Telegram.IsSecure ? $"{Telegram.Text} [secure]" : Telegram.Text;
            return Telegram.IsFailed ? $"{plain} (nobody has confirmed it)" : Telegram.IsRepeated ? $"{plain} (repeated)" : plain;
        }
    }
    public string Value => IsRawMonitor ? "" : names.Value(Telegram);
    public string Raw => heard.Monitor is { } bm && (bm.Telegram == null || !Telegram.IsGroupValue) ? Convert.ToHexString(bm.Raw)
        : Telegram.IsGroupValue ? Telegram.Value is { } v ? Telegram.IsShortValue ? $"{v[0]}" : Convert.ToHexString(v) : "" : Convert.ToHexString(Telegram.Data);
    /// <summary>The bytes of the value, and what they mean.</summary>
    public string Info
    {
        get
        {
            var bytes = !IsRawMonitor && Telegram.IsGroupValue ? Telegram.Value : heard.Monitor is { Telegram: null } bm ? bm.Raw : Telegram.Data.ToArray();
            if (bytes is not { Length: > 0 }) return "";
            var hex = $"${Convert.ToHexString(bytes)}";
            return Value is { Length: > 0 } text && text != hex ? $"{hex} | {text}" : hex;
        }
    }
    public string Frame => BusRecord.RawOf(heard);
    public string Who => Telegram.Who ?? "";
    public bool IsOwn => !IsRawMonitor && Telegram.IsOwn && !Telegram.IsFailed;
    public bool IsFailed => Telegram.IsFailed || (heard.Monitor?.HasError ?? false);

    public string[] Cells => [Time, From, FromName, To, ToName, What, Value, Raw, Who];
    public bool Matches(string[] words) => words.Length == 0 || (string[])[.. Cells, Direction, Priority, Function, Room, DataType, Info] is var cells && words.All(w => cells.Any(c => c.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

    /// <summary>The project calls something else by now.</summary>
    public void Renew() => PropertyChanged?.Invoke(this, new(null));

    // ------------------------------------------------------------ what stands out

    /// <summary>What a telegram is that the user may want to see at once.</summary>
    internal IEnumerable<LineMark> Marks
    {
        get
        {
            if (heard.Monitor?.HasError == true) yield return LineMark.Invalid;
            if (IsRawMonitor) yield break;
            if (Telegram.IsFailed) yield return LineMark.NotConfirmed;
            if (Telegram.IsRepeated) yield return LineMark.Repeated;
            // Without a project nothing is known, and what this program sends itself is no surprise.
            if (names.HasProject && !Telegram.IsOwn && names.Device(Telegram.Source) == null) yield return LineMark.UnknownSource;
            if (names.HasProject && !Telegram.IsBroadcast && (Telegram.IsGroup ? Group == null : !Telegram.IsOwn && names.Device(Telegram.Destination) == null)) yield return LineMark.UnknownDestination;
            if (Telegram.IsSecure) yield return LineMark.Secure;
        }
    }

    internal static string TextOf(LineMark mark) => mark switch
    {
        LineMark.Invalid => "With an error",
        LineMark.NotConfirmed => "Not confirmed",
        LineMark.Repeated => "Repeated",
        LineMark.UnknownSource => "Source is not in the project",
        LineMark.UnknownDestination => "Destination is not in the project",
        LineMark.Secure => "Secure",
        _ => "",
    };

    private static string Usual(LineMark mark) => mark switch
    {
        LineMark.Invalid => "#F6B9AE",
        LineMark.NotConfirmed => "#FAD7CD",
        LineMark.Repeated => "#FFF0A8",
        LineMark.UnknownSource or LineMark.UnknownDestination => "#E2E2E2",
        _ => "",
    };

    /// <summary>The colour that is set for a kind, empty for none.</summary>
    internal static string ColourOf(LineMark mark) => Preferences.Current.MonitorColours.GetValueOrDefault($"{mark}") ?? Usual(mark);

    private static readonly Dictionary<string, Brush?> Brushes = [];
    private static Dictionary<string, Color>? _seenWith;

    /// <summary>What the line stands on, null for nothing special.</summary>
    internal Brush? Colour => Marks.Select(m => BrushOf(ColourOf(m))).FirstOrDefault(b => b != null);

    /// <summary>The colour as the user chose it, or as much nearer to the page as is needed to read the text on it.</summary>
    internal static Brush? BrushOf(string colour)
    {
        if (colour.Length == 0) return null;
        if (_seenWith != Theme.Colours) { Brushes.Clear(); _seenWith = Theme.Colours; }
        if (Brushes.TryGetValue(colour, out var known)) return known;
        Brush? brush = null;
        try { brush = new SolidColorBrush(Skin.Under((Color)ColorConverter.ConvertFromString(colour), Theme.Colours)); brush.Freeze(); }
        catch (FormatException) { }
        return Brushes[colour] = brush;
    }

    // ------------------------------------------------------------ all of it

    /// <summary>Everything about the telegram, name by name, as the properties show it.</summary>
    internal IReadOnlyList<(string Name, string Value)> Details
    {
        get
        {
            static string Yes(bool isSo) => isSo ? "Yes" : "No";
            var all = new List<(string, string)> { ("Time", $"{heard.Time.ToString("d", CultureInfo.CurrentCulture)} {Time}"), ("Service", Direction), ("Raw data", Frame), ("Message code", heard.Monitor != null ? "L_Busmon.ind" : Telegram.IsOwn ? "L_Data.con" : "L_Data.ind") };
            if (!IsRawMonitor) all.AddRange(
            [
                ("Source address", From), ("Source name", FromName), ("Destination address", To), ("Destination name", ToName), ("Function", Function), ("Building part", Room), ("Type", Telegram.Text),
                ("Secure", Yes(Telegram.IsSecure)), ("Repeated", Yes(Telegram.IsRepeated)), ("Confirmed", Telegram.IsOwn ? Yes(!Telegram.IsFailed) : ""), ("Frame", Telegram.Content.Length <= 16 ? "Standard" : "Extended"),
                ("Hop count", Hops), ("Priority", Priority), ("Raw value", Raw), ("Data type", DataType), ("Value", Value), ("Sent by", Who),
            ]);
            else all.Add(("Type", What));
            return [.. all.Where(d => d.Item2.Length > 0)];
        }
    }
}
