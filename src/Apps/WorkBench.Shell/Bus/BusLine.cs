using System.Globalization;
using System.Windows.Media;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;

namespace SixSeven.Host;

/// <summary>What makes a telegram stand out in the monitor. One that is several of them gets the colour of the first.</summary>
internal enum LineMark { None, Invalid, Refused, NotConfirmed, Repeated, UnknownSource, UnknownDestination, Secure }

/// <summary>A telegram as a line of the monitor. Some lines are no telegram: they tell where the recording has begun or ended.</summary>
internal sealed class BusLine(Heard heard, BusNames names) : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>All that the monitor can show. Some of it is there only when it is asked for.</summary>
    internal static readonly Column[] Columns =
    [
        new("#", nameof(Number), 0.4),
        new("Time", nameof(When), 0.8) { Order = nameof(Number) },
        new("Service", nameof(Direction), 0.7),
        Column.Sign("Flags", nameof(Flags), "R: repeated, S: secure, N: not confirmed, E: error"),
        new("Prio", nameof(Priority), 0.5),
        new("Source", nameof(From), 0.6) { Order = nameof(FromNumber), Sample = "15.15.255" },
        new("Source Name", nameof(FromName), 1.2),
        new("Source Description", nameof(FromDescription), 1.2) { IsExtra = true },
        new("Destination", nameof(To), 0.6) { Order = nameof(ToNumber) },
        new("Destination Name", nameof(ToName), 1.4),
        new("Destination Description", nameof(ToDescription), 1.2) { IsExtra = true },
        new("Function", nameof(Function), 0.9),
        new("Building Part", nameof(Room), 0.9),
        Column.Sign("Hops", nameof(Hops), "Hop count"),
        new("Type", nameof(What), 0.8) { Sample = "Individual address response" },
        new("Data Type", nameof(DataType), 0.9),
        new("Info", nameof(Info), 1.2) { Look = ColumnLook.Code },
        new("Value", nameof(Value), 0.8) { IsExtra = true },
        new("Raw Data", nameof(Frame), 1.4) { IsExtra = true, Look = ColumnLook.Code },
        new("Security", nameof(Security), 0.6) { IsExtra = true },
        new("By", nameof(Who), 0.6) { IsExtra = true },
    ];
    /// <summary>The columns for one connection: both devices have their place in one of them, and an arrow tells who speaks. The longest types are not sent there.</summary>
    internal static readonly Column[] ConnectionColumns = [.. Columns.SelectMany(c => c.Property == nameof(What)
        ? new[] { new Column("Direction", nameof(Way), 0.8) { Look = ColumnLook.Code }, Column.Sign("Seq", nameof(Sequence), "Sequence number"), c with { Sample = null } }
        : [c with { IsExtra = c.Property is not (nameof(Number) or nameof(When) or nameof(Flags) or nameof(Info)), Width = c.Property == nameof(Info) ? 2 : c.Width }])];
    internal static readonly Column[] ConnectionlessColumns = [.. ConnectionColumns.Where(c => c.Property != nameof(Sequence))];
    /// <summary>For one group address. What would be the same in all rows is left out, and there are only short types.</summary>
    internal static readonly Column[] GroupColumns = [.. Columns.Select(c => c with { IsExtra = c.IsExtra || c.Property is nameof(To) or nameof(ToName) or nameof(Function) or nameof(Room) or nameof(DataType), Sample = c.Property == nameof(What) ? null : c.Sample })];
    /// <summary>The same columns for the Bus Monitor. Only there one sees what is answered on the line.</summary>
    internal static Column[] WithAck(Column[] columns) => [.. columns.SelectMany(c => c.Property == nameof(Flags) ? new[] { c, new Column("Ack", nameof(Ack), 0.5) { Tip = "Link layer acknowledgement" } } : [c])];

    public Heard Heard => heard;
    public Telegram Telegram => heard.Telegram;
    /// <summary>The recording has begun or ended here. Null for what was heard.</summary>
    public Cut? Cut { get; init; }
    private bool IsRawMonitor => heard.Monitor is { Telegram: null };
    /// <summary>It is a telegram. An acknowledgement, a broken frame and a cut are none.</summary>
    public bool HasTelegram => Cut == null && !IsRawMonitor;

    /// <summary>A device has sent it to this program.</summary>
    internal bool IsForUs { get; init; }

    // ------------------------------------------------------------ what is answered on the line

    /// <summary>The acknowledgement that came right after this frame.</summary>
    public Heard? Answer { get => Of != null ? Of.Answer : field; private set; }
    private BusmonAck? Said => Answer?.Monitor?.Ack;
    /// <summary>The line has gone on, and nobody has acknowledged it.</summary>
    private bool _isPassed { get => Of?._isPassed ?? field; set; }

    /// <summary>The same telegram in the recording that this one was taken from.</summary>
    internal BusLine? Of { get; init; }
    /// <summary>Between two devices: it goes from the second one to the first.</summary>
    internal bool IsBack { get; init; }
    public string Way => !HasTelegram ? "" : IsBack ? $"{To} ← {From}" : $"{From} → {To}";
    /// <summary>The number within a connection.</summary>
    public string Sequence => HasTelegram && Telegram.Kind is TransportKind.NumberedData or TransportKind.Ack or TransportKind.Nak ? $"{Telegram.Sequence}" : "";

    /// <summary>Takes an acknowledgement when it is for this frame.</summary>
    internal bool Takes(Heard h)
    {
        if (Cut != null || Answer != null || _isPassed || heard.Monitor is not { Ack: null } mine || h.Monitor is not { Ack: not null } theirs) return false;
        // The interface counts what it passes on. When something is missing between them, it is for another one. Some may not count.
        if (theirs.SequenceNumber != (mine.SequenceNumber + 1 & 7) && (mine.SequenceNumber, theirs.SequenceNumber) != (0, 0)) return false;
        Answer = h;
        return true;
    }

    /// <summary>Another frame has come. What was not acknowledged before that will not be any more.</summary>
    /// <returns>It was not.</returns>
    internal bool Pass() => HasTelegram && heard.Monitor != null && Answer == null && (_isPassed = true);

    public string Ack => Said is { } a ? TextOf(a) : _isPassed ? "none" : "";
    private static string TextOf(BusmonAck a) => a switch { BusmonAck.Nack => "Nack", BusmonAck.Busy => "Busy", BusmonAck.NackBusy => "Nack, busy", _ => "Ack" };
    /// <summary>Something has not gone as it should: it was said again, or nobody has taken it.</summary>
    internal bool IsBad => HasTelegram && (Telegram.IsRepeated || Telegram.IsFailed || _isPassed || Said is BusmonAck.Nack or BusmonAck.Busy or BusmonAck.NackBusy);

    /// <summary>When the first one that is shown was heard, and the one before this.</summary>
    internal DateTime First { get; init; } = heard.Time;
    internal DateTime Before { get; init; } = heard.Time;

    /// <summary>Its place in the recording.</summary>
    public long Number { get; init; } = heard.Number;
    public string Time => heard.Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
    public string When => Preferences.Current.MonitorTime switch
    {
        "Date" => $"{heard.Time.ToString("d", CultureInfo.CurrentCulture)} {Time}",
        "First" => Long(heard.Time - First),
        "Before" => Long(heard.Time - Before),
        _ => Time,
    };
    private static string Long(TimeSpan t) => $"+{(t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss\\.fff}" : t.ToString("mm\\:ss\\.fff", CultureInfo.InvariantCulture))}";

    public string Direction => Cut is { } c ? c.IsStart ? "Start" : "Stop" : IsRawMonitor ? "raw" : Telegram.IsOwn ? "to bus" : "from bus";
    public string Flags => string.Concat(Telegram.IsRepeated ? "R" : "", Telegram.IsSecure ? "S" : "", Telegram.IsFailed || _isPassed ? "N" : "", heard.Monitor?.HasError == true ? "E" : "");
    public string Priority => !HasTelegram ? "" : $"{Telegram.Priority}";
    public string Hops => !HasTelegram ? "" : $"{Telegram.Hops}";
    public string Security => Telegram.IsSecure ? "Data Secure" : "";

    public string From => !HasTelegram ? "" : KnxAddress.Individual(Telegram.Source);
    public int FromNumber => !HasTelegram ? -1 : Telegram.Source;
    public string FromName => !HasTelegram ? "" : DeviceName(Telegram.Source, Telegram.IsOwn);
    private string DeviceName(ushort address, bool isUs) => names.NameOfDevice(address) is { Length: > 0 } name ? name : isUs ? "(this connection)" : "";
    public string FromDescription => !HasTelegram ? "" : names.Device(Telegram.Source)?.Description ?? "";
    public string To => !HasTelegram ? "" : Telegram.IsBroadcast ? "all" : Telegram.IsGroup ? names.Text(Telegram.Destination) : KnxAddress.Individual(Telegram.Destination);
    // First the devices, and then the group addresses.
    public int ToNumber => !HasTelegram ? -1 : (Telegram.IsGroup ? 0x10000 : 0) + Telegram.Destination;
    public string ToName => !HasTelegram || Telegram.IsBroadcast ? "" : Telegram.IsGroup ? names.NameOfGroup(Telegram.Destination) : DeviceName(Telegram.Destination, IsForUs);
    public string ToDescription => !HasTelegram || Telegram.IsBroadcast ? "" : (Telegram.IsGroup ? Group?.Description : names.Device(Telegram.Destination)?.Description) ?? "";

    private GroupAddress? Group => !HasTelegram || !Telegram.IsGroup || Telegram.IsBroadcast ? null : names.Group(Telegram.Destination);
    private Functions.Use? Use => Group is { } g ? Functions.Of(g).FirstOrDefault() : null;
    public string Function => Use?.Function.Name ?? "";
    public string Room => Use?.Part.Name ?? "";
    public string DataType => !HasTelegram || !Telegram.IsGroupValue ? "" : names.NameOfType(names.TypeOf(Telegram.Destination));

    public string What
    {
        get
        {
            if (Cut != null) return "";
            if (heard.Monitor is { } bm)
            {
                if (bm.Ack is { } ack) return TextOf(ack);
                var note = bm.StatusNote;
                if (bm.Telegram == null) return note.Length > 0 ? $"Raw TP1 ({note})" : "Raw TP1";
                var text = Telegram.IsSecure ? $"{Telegram.Text} [secure]" : Telegram.Text;
                if (Telegram.IsRepeated) text += " (repeated)";
                return note.Length > 0 ? $"{text} ({note})" : text;
            }
            var plain = Telegram.IsSecure ? $"{Telegram.Text} [secure]" : Telegram.Text;
            return Telegram.IsFailed ? $"{plain} (not confirmed)" : Telegram.IsRepeated ? $"{plain} (repeated)" : plain;
        }
    }
    public string Value => !HasTelegram ? "" : names.Value(Telegram);
    public string Raw => Cut != null ? "" : heard.Monitor is { } bm && (bm.Telegram == null || !Telegram.IsGroupValue) ? Frame[^(2 * bm.Raw.Length)..]
        : Telegram.IsGroupValue ? Telegram.Value is { } v ? Telegram.IsShortValue ? $"{v[0]}" : Convert.ToHexString(v) : "" : Frame[^(2 * Telegram.Data.Length)..];
    /// <summary>The bytes of the value, and what they mean. With a telegram to a device it is what it is about.</summary>
    public string Info
    {
        get
        {
            if (Cut != null) return Cut.Why;
            if (HasTelegram && !Telegram.IsGroupValue) return DeviceTalk.Of(Telegram);
            var bytes = heard.Monitor is { Telegram: null } bm ? bm.Raw : Telegram.Value;
            if (bytes is not { Length: > 0 }) return "";
            var hex = $"${Convert.ToHexString(bytes)}";
            return Value is { Length: > 0 } text && text != hex ? $"{hex} | {text}" : hex;
        }
    }
    public string Frame => Cut != null ? "" : HexOf(heard);

    /// <summary>A whole frame in hexadecimal. The bytes of a key are points.</summary>
    internal static string HexOf(Heard h)
    {
        var (hex, secrets) = (BusRecord.RawOf(h), Dissector.SecretsOf(h));
        return secrets.Count == 0 ? hex : string.Concat(hex.Select((c, i) => secrets.Contains(i / 2) ? '•' : c));
    }

    public string Who => Telegram.Who ?? "";
    public bool IsOwn => HasTelegram && Telegram.IsOwn && !Telegram.IsFailed;
    public bool IsFailed => Telegram.IsFailed || _isPassed || heard.Monitor?.HasError == true || Said is BusmonAck.Nack or BusmonAck.Busy or BusmonAck.NackBusy;

    public string[] Cells => Cut != null ? [Time, "", "", "", "", Direction, Cut.Why, "", ""] : [Time, From, FromName, To, ToName, What, Value, Raw, Who];
    public bool Matches(string[] words) => words.Length == 0 || (string[])[.. Cells, Direction, Priority, Function, Room, DataType, Info, Ack] is var cells && words.All(w => cells.Any(c => c.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

    /// <summary>The project calls something else by now.</summary>
    public void Renew() => PropertyChanged?.Invoke(this, new(null));

    // ------------------------------------------------------------ what stands out

    /// <summary>What a telegram is that the user may want to see at once.</summary>
    internal IEnumerable<LineMark> Marks
    {
        get
        {
            if (heard.Monitor?.HasError == true) yield return LineMark.Invalid;
            if (!HasTelegram) yield break;
            if (Said is BusmonAck.Nack or BusmonAck.Busy or BusmonAck.NackBusy) yield return LineMark.Refused;
            if (Telegram.IsFailed || _isPassed) yield return LineMark.NotConfirmed;
            if (Telegram.IsRepeated) yield return LineMark.Repeated;
            // Without a project nothing is known. What this program sends itself is no surprise, and neither is what it is told.
            if (names.HasProject && !Telegram.IsOwn && names.Device(Telegram.Source) == null) yield return LineMark.UnknownSource;
            if (names.HasProject && !Telegram.IsBroadcast && (Telegram.IsGroup ? Group == null : !Telegram.IsOwn && !IsForUs && names.Device(Telegram.Destination) == null)) yield return LineMark.UnknownDestination;
            if (Telegram.IsSecure) yield return LineMark.Secure;
        }
    }

    internal static string TextOf(LineMark mark) => mark switch
    {
        LineMark.Invalid => "Frame error",
        LineMark.Refused => "Not accepted (Nack, Busy)",
        LineMark.NotConfirmed => "Not confirmed",
        LineMark.Repeated => "Repeated",
        LineMark.UnknownSource => "Source not in the project",
        LineMark.UnknownDestination => "Destination not in the project",
        LineMark.Secure => "Secure",
        _ => "",
    };

    private static string Usual(LineMark mark) => mark switch
    {
        LineMark.Invalid => "#F6B9AE",
        LineMark.Refused => "#FFD9A8",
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
            var all = new List<(string, string)> { ("Time", $"{heard.Time.ToString("d", CultureInfo.CurrentCulture)} {Time}"), ("Service", Direction), ("Raw data", Frame), ("Message code", Dissector.NameOfCode(heard.Frame[0])) };
            if (HasTelegram) all.AddRange(
            [
                ("Source address", From), ("Source name", FromName), ("Destination address", To), ("Destination name", ToName), ("Function", Function), ("Building part", Room), ("Type", Telegram.Text),
                ("Secure", Yes(Telegram.IsSecure)), ("Repeated", Yes(Telegram.IsRepeated)), ("Confirmed", heard.Frame[0] == Telegram.Confirmation ? Yes(!Telegram.IsFailed) : ""), ("Frame", Telegram.Content.Length <= 16 ? "Standard" : "Extended"),
                ("Hop count", Hops), ("Priority", Priority), ("About", Telegram.IsGroupValue ? "" : Info), ("Raw value", Raw), ("Data type", DataType), ("Value", Value), ("Sent by", Who),
            ]);
            else all.Add(("Type", What));
            if (heard.Monitor is { Ack: null } bm) all.AddRange([("Acknowledged", Ack), ("Frame number", $"{bm.SequenceNumber}")]);
            return [.. all.Where(d => d.Item2.Length > 0)];
        }
    }
}
