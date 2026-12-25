using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using SixSeven.Bus;

namespace SixSeven.Host;

/// <summary>What telegrams tell when they are counted: who sends most, how often a value comes, what is never heard.</summary>
internal sealed class BusStatistics
{
    internal sealed record Amount(string Address, string Name, int Count);
    /// <summary>A group address and what was heard of it. The times are between one telegram and the next, null when there was only one.</summary>
    internal sealed record Talk(string Address, string Name, int Reads, int Writes, int Responses, TimeSpan? Shortest, TimeSpan? Longest, TimeSpan? Mean)
    {
        public int Count => Reads + Writes + Responses;
    }

    private const int Most = 10;
    private readonly BusNames _names;

    public BusStatistics(IReadOnlyList<BusLine> lines, BusNames names, IReadOnlyList<(DateTime Time, string Text)>? changes = null)
    {
        _names = names;
        Changes = changes ?? [];
        Total = lines.Count;
        if (Total == 0) return;
        (From, To) = (lines.Min(l => l.Heard.Time), lines.Max(l => l.Heard.Time));
        var all = lines.Where(l => !l.IsRawMonitor).Select(l => (l.Heard.Time, l.Telegram)).OrderBy(l => l.Time).ToList();
        static bool IsBad(Telegram t) => t.IsRepeated || t.IsFailed;
        var bad = all.Where(l => IsBad(l.Telegram)).ToList();
        Bad = bad.Count;
        Senders = Count(all.Select(l => l.Telegram.Source), Device);
        Receivers = Count(all.Where(l => !l.Telegram.IsGroup).Select(l => l.Telegram.Destination), Device);
        Groups = Count(all.Where(l => l.Telegram.IsGroup && !l.Telegram.IsBroadcast).Select(l => l.Telegram.Destination), Group);
        BadSenders = Count(bad.Select(l => l.Telegram.Source), Device);
        BadReceivers = Count(bad.Where(l => l.Telegram.IsGroup && !l.Telegram.IsBroadcast).Select(l => l.Telegram.Destination), Group);
        Talks = [.. all.Where(l => l.Telegram.IsGroupValue).GroupBy(l => l.Telegram.Destination).OrderBy(g => g.Key).Select(g =>
        {
            int Of(Service s) => g.Count(l => l.Telegram.Service == s);
            var times = g.Select(l => l.Time).ToList();
            var gaps = times.Zip(times.Skip(1), (a, b) => b - a).ToList();
            var (address, name) = Group(g.Key);
            return new Talk(address, name, Of(Service.GroupValueRead), Of(Service.GroupValueWrite), Of(Service.GroupValueResponse),
                gaps.Count == 0 ? null : gaps.Min(), gaps.Count == 0 ? null : gaps.Max(), gaps.Count == 0 ? null : TimeSpan.FromTicks((long)gaps.Average(t => t.Ticks)));
        })];
        if (!names.HasProject) return;
        var seen = all.Where(l => l.Telegram.IsGroupValue).GroupBy(l => l.Telegram.Destination).ToDictionary(g => g.Key, g => (HasRead: g.Any(l => l.Telegram.Service == Service.GroupValueRead), HasValue: g.Any(l => l.Telegram.Service != Service.GroupValueRead)));
        Silent = List(names.Groups.Where(g => !seen.ContainsKey(g)), Group);
        NeverRead = List(names.Groups.Where(g => seen.TryGetValue(g, out var s) && !s.HasRead), Group);
        NeverSent = List(names.Groups.Where(g => seen.TryGetValue(g, out var s) && !s.HasValue), Group);
        var heard = all.Select(l => l.Telegram.Source).Concat(all.Where(l => !l.Telegram.IsGroup).Select(l => l.Telegram.Destination)).ToHashSet();
        SilentDevices = List(names.Devices.Where(d => !heard.Contains(d)), Device);
    }

    public DateTime From { get; }
    public DateTime To { get; }
    public int Total { get; }
    /// <summary>Those that were sent again, or that nobody has confirmed.</summary>
    public int Bad { get; }
    public IReadOnlyList<Amount> Senders { get; } = [];
    public IReadOnlyList<Amount> Receivers { get; } = [];
    public IReadOnlyList<Amount> Groups { get; } = [];
    public IReadOnlyList<Amount> BadSenders { get; } = [];
    public IReadOnlyList<Amount> BadReceivers { get; } = [];
    public IReadOnlyList<Talk> Talks { get; } = [];
    /// <summary>What the project has, and nobody has heard of.</summary>
    public IReadOnlyList<Amount> Silent { get; } = [];
    public IReadOnlyList<Amount> NeverRead { get; } = [];
    public IReadOnlyList<Amount> NeverSent { get; } = [];
    public IReadOnlyList<Amount> SilentDevices { get; } = [];
    public IReadOnlyList<(DateTime Time, string Text)> Changes { get; }

    private (string, string) Device(ushort a) => (KnxAddress.Individual(a), _names.NameOfDevice(a));
    private (string, string) Group(ushort a) => (_names.Text(a), _names.NameOfGroup(a));
    private static IReadOnlyList<Amount> Count(IEnumerable<ushort> all, Func<ushort, (string Address, string Name)> of) =>
        [.. all.GroupBy(a => a).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(Most).Select(g => new Amount(of(g.Key).Address, of(g.Key).Name, g.Count()))];
    private static IReadOnlyList<Amount> List(IEnumerable<ushort> all, Func<ushort, (string Address, string Name)> of) => [.. all.Order().Select(a => new Amount(of(a).Address, of(a).Name, 0))];

    // ------------------------------------------------------------ on paper

    internal static string Long(TimeSpan? time) => time is not { } t ? "–" : t.TotalSeconds < 60 ? $"{t.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture)} s" : t.TotalHours < 1 ? t.ToString("m\\:ss", CultureInfo.InvariantCulture) + " min" : $"{(int)t.TotalHours}:{t:mm\\:ss} h";

    public FlowDocument Document(Size page)
    {
        var s = new Sheets(page);
        s.Head("Statistics of the telegrams", 0);
        if (Total == 0) { s.Text("There are no telegrams."); return s.Document; }
        var time = To - From;
        s.Table([1, 3], null,
        [
            ["First telegram", From.ToString("G", CultureInfo.CurrentCulture)], ["Last telegram", To.ToString("G", CultureInfo.CurrentCulture)], ["Time between them", Long(time)],
            ["Telegrams", time.TotalMinutes >= 1 ? $"{Total}, {(Total / time.TotalMinutes).ToString("0.#", CultureInfo.CurrentCulture)} in a minute" : $"{Total}"], ["Repeated or not confirmed", $"{Bad}"],
        ]);
        void Top(string title, string what, IReadOnlyList<Amount> all)
        {
            if (all.Count == 0) return;
            s.Head(title, 2);
            s.Table([.8, 3, .8, .8], ["Address", what, "Telegrams", "Part"], all.Select(a => new[] { a.Address, a.Name, $"{a.Count}", $"{(100.0 * a.Count / Total).ToString("0.#", CultureInfo.CurrentCulture)} %" }));
        }
        Top("Devices that send most", "Device", Senders);
        Top("Devices that are spoken to most", "Device", Receivers);
        Top("Group addresses with most telegrams", "Group address", Groups);
        Top("Senders of repeated or unconfirmed telegrams", "Device", BadSenders);
        Top("Group addresses of repeated or unconfirmed telegrams", "Group address", BadReceivers);
        if (Talks.Count > 0)
        {
            s.Head("Group addresses", 1);
            s.Text("The times are between one telegram to an address and the next.");
            s.Table([.8, 2.6, .6, .6, .8, .8, .8, .8], ["Address", "Name", "Read", "Write", "Response", "Shortest", "Longest", "Mean"],
                Talks.Select(t => new[] { t.Address, t.Name, $"{t.Reads}", $"{t.Writes}", $"{t.Responses}", Long(t.Shortest), Long(t.Longest), Long(t.Mean) }));
        }
        if (_names.HasProject)
        {
            s.Head("Compared with the project", 1);
            void Those(string title, string what, IReadOnlyList<Amount> all)
            {
                s.Head($"{title} ({all.Count})", 2);
                if (all.Count == 0) s.Text("There are none."); else s.Table([.8, 4], ["Address", what], all.Select(a => new[] { a.Address, a.Name }));
            }
            Those("Group addresses without any telegram", "Group address", Silent);
            Those("Group addresses that were never read", "Group address", NeverRead);
            Those("Group addresses that were read and gave no value", "Group address", NeverSent);
            Those("Devices without any telegram", "Device", SilentDevices);
        }
        if (Changes.Count > 0)
        {
            s.Head("The connection", 1);
            s.Table([1, 4], ["Time", ""], Changes.Select(c => new[] { c.Time.ToString("G", CultureInfo.CurrentCulture), c.Text }));
        }
        return s.Document;
    }
}
