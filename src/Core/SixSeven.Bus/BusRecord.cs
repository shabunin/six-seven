using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace SixSeven.Bus;

/// <summary>The place in a file with telegrams where a recording has begun or ended.</summary>
/// <param name="Connection">What the interface is called through which it was made.</param>
public sealed record RecordCut(DateTime Time, bool IsStart, string? Connection = null, bool IsBusMonitor = false);

/// <summary>What a file with telegrams has one after the other: a telegram, or the place where a recording has begun or ended.</summary>
public sealed record RecordEntry(Heard? Heard, RecordCut? Cut = null);

/// <summary>Recorded telegrams in a file, in the form in which the monitor of ETS writes and reads them.</summary>
public static class BusRecord
{
    private static readonly XNamespace Ns = "http://knx.org/xml/telegrams/01";

    public static void Save(string path, IEnumerable<Heard> all) => Save(path, all.Select(h => new RecordEntry(h)));
    public static void Save(string path, IEnumerable<RecordEntry> all)
    {
        string? connection = null;
        new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement(Ns + "CommunicationLog", all.Select(e => Of(e, ref connection)))).Save(path);
    }

    /// <param name="connection">The interface that the telegrams come from. It is known from the last start of a recording.</param>
    private static XElement Of(RecordEntry e, ref string? connection)
    {
        if (e.Cut is { IsStart: true } c)
        {
            connection = c.Connection;
            return new(Ns + "RecordStart", Time(c.Time), Name(connection), new XAttribute("Mode", c.IsBusMonitor ? "Busmonitor" : "LinkLayer"));
        }
        if (e.Cut is { } end) return new(Ns + "RecordStop", Time(end.Time));
        var h = e.Heard!;
        return new(Ns + "Telegram", Time(h.Time), Name(connection),
            new XAttribute("Service", h.Monitor != null ? "L_Busmon.ind" : h.Telegram.IsOwn ? "L_Data.con" : "L_Data.ind"),
            new XAttribute("FrameFormat", "CommonEmi"),
            new XAttribute("RawData", RawOf(h)));
    }

    private static XAttribute Time(DateTime time) => new("Timestamp", time.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
    private static XAttribute? Name(string? connection) => connection == null ? null : new("ConnectionName", connection);

    /// <summary>The whole frame as it is in a file.</summary>
    public static string RawOf(Heard h) => Convert.ToHexString(h.Monitor != null ? h.Monitor.ToCemi() : h.Telegram.ToFrame(h.Telegram.IsOwn ? Telegram.Confirmation : Telegram.Indication));

    /// <summary>A file that telegrams are written into as they come. After each of them it is whole, so nothing is lost when the program ends.</summary>
    public sealed class Running : IDisposable
    {
        private static readonly byte[] End = "</CommunicationLog>\r\n"u8.ToArray();
        private readonly FileStream _file;
        private string? _connection;

        public Running(string path)
        {
            Path = path;
            _file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            _file.Write(System.Text.Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<CommunicationLog xmlns=\"{Ns}\">\r\n"));
            _file.Write(End);
            _file.Flush();
        }

        public string Path { get; }

        public void Add(RecordEntry e)
        {
            _file.Seek(-End.Length, SeekOrigin.End);
            _file.Write(System.Text.Encoding.UTF8.GetBytes($"  {Of(e, ref _connection).ToString(SaveOptions.DisableFormatting)}\r\n"));
            _file.Write(End);
            _file.Flush();
        }

        public void Dispose() => _file.Dispose();
    }

    /// <summary>The telegrams of a file.</summary>
    public static IReadOnlyList<Heard> Load(string path) => [.. Read(path).Select(e => e.Heard).OfType<Heard>()];

    /// <summary>What is in a file, in its order. Frames in another form are left out.</summary>
    public static IReadOnlyList<RecordEntry> Read(string path)
    {
        XElement log;
        try
        {
            // It may be one that is still written into.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            log = XDocument.Load(file).Root!;
        }
        catch (XmlException e) { throw new InvalidDataException($"{Path.GetFileName(path)} has no telegrams: {e.Message}", e); }
        if (log.Name.LocalName != "CommunicationLog") throw new InvalidDataException($"{Path.GetFileName(path)} has no telegrams.");
        var all = new List<RecordEntry>();
        var count = 0;
        foreach (var t in log.Elements().Where(t => t.Name.Namespace == log.Name.Namespace))
        {
            var time = DateTime.TryParse((string?)t.Attribute("Timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToLocalTime() : default;
            switch (t.Name.LocalName)
            {
                case "RecordStart": all.Add(new(null, new(time, true, (string?)t.Attribute("ConnectionName"), (string?)t.Attribute("Mode") == "Busmonitor"))); break;
                case "RecordStop": all.Add(new(null, new(time, false))); break;
                case "Telegram":
                    byte[] frame;
                    try { frame = Convert.FromHexString((string?)t.Attribute("RawData") ?? ""); } catch (FormatException) { break; }
                    if (BusmonFrame.TryRead(frame, out var bm)) all.Add(new(Heard.FromMonitor(++count, time, bm)));
                    else if (Telegram.TryRead(frame, out var telegram)) all.Add(new(new(++count, time, telegram)));
                    break;
            }
        }
        return all;
    }
}
