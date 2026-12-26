using System.Globalization;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>The communication modes of the transport layer.</summary>
internal enum CommunicationMode
{
    /// <summary>Two devices in a connection, from T_Connect to T_Disconnect.</summary>
    Connection,
    /// <summary>Two devices without a connection.</summary>
    Connectionless,
    /// <summary>All telegrams to one group address.</summary>
    Group,
    Broadcast,
}

/// <summary>
/// Telegrams that belong together, taken from another recording. What comes there later comes here too, for as long as it belongs to
/// them. They stay here when the other recording is cleared.
/// </summary>
internal sealed class Conversation : Recording
{
    private readonly Recording _from;
    // The two devices. The one that has begun stands first, or this program. For a group address it is the second.
    private readonly ushort _one, _other;
    // The first telegram, and the one that has closed the connection, as they are in the other recording. The last one is that from here.
    private BusLine? _first, _end, _last;
    // Where the recording has begun that they are from.
    private BusLine? _start;
    // The other recording counts from 1 again when it was cleared, and here the numbers go on.
    private long _more;
    /// <summary>The next connection of the two has begun.</summary>
    private bool _isPast;

    /// <param name="line">One of the telegrams.</param>
    public Conversation(Recording from, BusLine line) : base(MonitorMode.Conversation, from.Names)
    {
        (_from, Communication, _one, _other) = (from, ModeOf(line.Telegram), line.Telegram.Source, line.Telegram.Destination);
        var all = new List<BusLine>();
        foreach (var l in from.Lines)
        {
            if (Begins(l))
            {
                if (_isPast = l.Number > line.Number) break;
                all.RemoveAll(o => o.Cut == null);
            }
            if (l.Cut != null || Fits(l)) all.Add(l);
        }
        if (!line.Telegram.IsGroup && (all.Find(l => l.Telegram.IsOwn) ?? all.Find(l => l.Cut == null)) is { Telegram: var first }) (_one, _other) = (first.Source, first.Destination);
        foreach (var l in all) Follow(l);
        if (_isPast) return;
        from.Added += Hear;
        from.Answered += Know;
        from.Cleared += GoOn;
    }

    /// <summary>It is not needed any more.</summary>
    public void Leave()
    {
        _from.Added -= Hear;
        _from.Answered -= Know;
        _from.Cleared -= GoOn;
    }

    public static CommunicationMode ModeOf(Telegram t) => t.IsBroadcast ? CommunicationMode.Broadcast : t.IsGroup ? CommunicationMode.Group
        : t.Kind == TransportKind.Data ? CommunicationMode.Connectionless : CommunicationMode.Connection;

    public CommunicationMode Communication { get; }
    public override bool IsWhole => _from.IsWhole;

    /// <summary>Whether a newer one would only have the same telegrams.</summary>
    public bool Covers(Conversation newer) => _from == newer._from && Communication == newer.Communication && Communication switch
    {
        // The other recording may have lost the beginning of a long one by now.
        CommunicationMode.Connection => newer._first is { } first && Lines.Any(l => l.Of == first),
        CommunicationMode.Connectionless => (_one, _other) == (newer._one, newer._other) || (_one, _other) == (newer._other, newer._one),
        CommunicationMode.Group => _other == newer._other,
        _ => true,
    };

    private bool Fits(BusLine l) => l.HasTelegram && ModeOf(l.Telegram) == Communication && l.Telegram is var t
        && (t.IsGroup ? t.Destination == _other : (t.Source, t.Destination) == (_one, _other) || (t.Destination, t.Source) == (_one, _other));

    /// <summary>A connection of the two begins with it. When it is repeated on the line it is still the same one.</summary>
    private bool Begins(BusLine l) => Communication == CommunicationMode.Connection && l.Telegram is { Kind: TransportKind.Connect, IsRepeated: false } && Fits(l);

    private void Hear(BusLine line, BusLine? gone)
    {
        if (_isPast = Begins(line)) Leave(); else if (line.Cut != null || Fits(line)) Follow(line);
    }

    private void Follow(BusLine l)
    {
        if (l.Cut != null && (_first == null || _end != null))
        {
            if (_first == null) _start = l.Cut.IsStart ? l : null;
            return;
        }
        _first ??= l;
        _last = Take(l, l.Number + _more, !l.Telegram.IsGroup && l.Telegram.Source != _one);
        if (Communication == CommunicationMode.Connection && l.Telegram.Kind == TransportKind.Disconnect && l.Cut == null) _end ??= l;
    }

    private void Know(BusLine line) { if (_last is { } last && last.Of == line) Tell(last); }
    private void GoOn() => _more = Lines.LastOrDefault()?.Number ?? 0;

    /// <summary>Nothing more comes to it, at least for now.</summary>
    public bool IsOver => _isPast || _end != null || !_from.IsRunning;

    private string Both => $"{Names.TitleOfDevice(_one)} ↔ {Names.TitleOfDevice(_other)}";
    public string Title => Communication switch
    {
        CommunicationMode.Connection => $"Connection {Both}",
        CommunicationMode.Connectionless => $"Connectionless communication {Both}",
        CommunicationMode.Group => $"Group address {Names.Title(_other)}",
        _ => "Broadcast communication",
    };

    public string State => _end is { } end ? $"Closed by {KnxAddress.Individual(end.Telegram.Source)}, duration {Long(end.Heard.Time - _first!.Heard.Time)}"
        : _isPast || _from.Mode == MonitorMode.File && Communication == CommunicationMode.Connection ? "No T_Disconnect"
        : _from.Mode == MonitorMode.File ? "" : !_from.IsRunning ? "Recording stopped" : Communication == CommunicationMode.Connection ? "Connection open" : "Recording";

    // Most of them take less than a second.
    private static string Long(TimeSpan t) => t.TotalMinutes < 1 ? $"{t.TotalSeconds.ToString("0.000", CultureInfo.CurrentCulture)} s" : BusStatistics.Long(t);

    /// <summary>A file tells too where its telegrams were recorded.</summary>
    public override IReadOnlyList<RecordEntry> ForFile(IReadOnlyList<BusLine> chosen) =>
        base.ForFile(chosen) is var all && all is [{ Cut: null }, ..] && _start is { } start ? [EntryOf(start), .. all] : all;
}
