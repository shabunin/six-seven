using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace SixSeven.Bus;

/// <summary>Recorded telegrams in a file, in the form in which the monitor of ETS writes and reads them.</summary>
public static class BusRecord
{
    private static readonly XNamespace Ns = "http://knx.org/xml/telegrams/01";

    public static void Save(string path, IEnumerable<Heard> all)
    {
        new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement(Ns + "CommunicationLog", all.Select(Of))).Save(path);
    }

    private static XElement Of(Heard h) => new(Ns + "Telegram",
        new XAttribute("Timestamp", h.Time.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)),
        new XAttribute("Service", h.Monitor != null ? "L_Busmon.ind" : h.Telegram.IsOwn ? "L_Data.con" : "L_Data.ind"),
        new XAttribute("FrameFormat", "CommonEmi"),
        new XAttribute("RawData", RawOf(h)));

    /// <summary>The whole frame as it is in a file.</summary>
    public static string RawOf(Heard h) => Convert.ToHexString(h.Monitor != null ? h.Monitor.ToCemi() : h.Telegram.ToFrame(h.Telegram.IsOwn ? Telegram.Confirmation : Telegram.Indication));

    /// <summary>A file that telegrams are written into as they come. After each of them it is whole, so nothing is lost when the program ends.</summary>
    public sealed class Running : IDisposable
    {
        private static readonly byte[] End = "</CommunicationLog>\r\n"u8.ToArray();
        private readonly FileStream _file;

        public Running(string path)
        {
            Path = path;
            _file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            _file.Write(System.Text.Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<CommunicationLog xmlns=\"{Ns}\">\r\n"));
            _file.Write(End);
            _file.Flush();
        }

        public string Path { get; }

        public void Add(Heard h)
        {
            _file.Seek(-End.Length, SeekOrigin.End);
            _file.Write(System.Text.Encoding.UTF8.GetBytes($"  {Of(h).ToString(SaveOptions.DisableFormatting)}\r\n"));
            _file.Write(End);
            _file.Flush();
        }

        public void Dispose() => _file.Dispose();
    }

    /// <summary>What is in a file; that of other forms of frames is left out.</summary>
    public static IReadOnlyList<Heard> Load(string path)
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
        var all = new List<Heard>();
        foreach (var t in log.Elements(log.Name.Namespace + "Telegram"))
        {
            byte[] frame;
            try { frame = Convert.FromHexString((string?)t.Attribute("RawData") ?? ""); } catch (FormatException) { continue; }
            var time = DateTime.TryParse((string?)t.Attribute("Timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToLocalTime() : default;
            if (frame is [BusmonFrame.Code, ..] && BusmonFrame.TryRead(frame, out var bm))
            {
                all.Add(Heard.FromMonitor(all.Count + 1, time, bm));
                continue;
            }
            if (!Telegram.TryRead(frame, out var telegram)) continue;
            all.Add(new(all.Count + 1, time, telegram));
        }
        return all;
    }
}
