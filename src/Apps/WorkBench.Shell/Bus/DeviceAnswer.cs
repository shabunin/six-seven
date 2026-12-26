using System.Windows;
using System.Windows.Documents;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Has a device tell what it is.</summary>
internal delegate Task<DeviceAnswer> DeviceReading(BusLink link, IProgress<string>? progress, CancellationToken cancel);

/// <summary>What a device has told of itself, as the user reads, prints and keeps it. It does not change with the project any more.</summary>
/// <param name="Name">What the project calls the device; empty when it does not have it.</param>
/// <param name="Groups">How its group addresses compare with the project; empty when they were not read.</param>
internal sealed record DeviceAnswer(ushort Address, string Name, IReadOnlyList<DeviceAnswer.Part> Parts, string Groups)
{
    /// <summary>Things that belong together, with a heading.</summary>
    internal sealed record Part(string Head, IReadOnlyList<(string Name, string Value)> Lines);

    public string Device => $"{KnxAddress.Individual(Address)} {Name}".TrimEnd();
    public string Title => $"Device info of {Device}";

    // Under a heading of its own it can be said shorter than among all the others.
    private static readonly Dictionary<string, string> Shorter = new()
    {
        ["Application"] = "Load state", ["Application state"] = "Run state", ["Application 2"] = "Load state 2", ["Application 2 state"] = "Run state 2",
    };

    /// <param name="objects">The group objects with their addresses, when these were read.</param>
    public static DeviceAnswer Of(DeviceReport report, string name, IEnumerable<(string Name, string Value)> objects, string groups)
    {
        var parts = new List<Part>();
        void Add(string head, IEnumerable<(string, string)> before, DevicePart part, IEnumerable<(string, string)> after)
        {
            List<(string, string)> lines = [.. before, .. report.Facts.Where(f => f.Part == part).Select(f => (Shorter.GetValueOrDefault(f.Name, f.Name), f.Value)), .. after];
            if (lines.Count > 0) parts.Add(new(head, lines));
        }
        Add("General", [("Individual address", KnxAddress.Individual(report.Address))], DevicePart.General, []);
        Add("Application program", [], DevicePart.Program, []);
        Add("Group communication", [], DevicePart.Groups, objects);
        return new(report.Address, name, parts, groups);
    }

    public FlowDocument Document(Size page)
    {
        var s = new Sheets(page);
        s.Head(Title, 0);
        foreach (var part in Parts)
        {
            s.Head(part.Head, 1);
            s.Table([1, 2.2], null, part.Lines.Select(l => new[] { l.Name, l.Value }));
        }
        if (Groups.Length > 0) s.Text(Groups);
        return s.Document;
    }
}
