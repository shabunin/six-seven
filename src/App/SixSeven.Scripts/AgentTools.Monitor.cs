using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SixSeven.Bus;
using SixSeven.Scripting.Api;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

/// <summary>What was heard on the bus.</summary>
internal sealed partial class AgentTools
{
    [McpServerTool(Name = "telegrams", Title = "What was heard on the bus", ReadOnly = true, OpenWorld = true)]
    [Description("Shows the last telegrams that were heard on the bus, with their values. The session keeps 10000. With summary it counts them for each sender and each group address: that shows who sends too much, and what the project does not know.")]
    public Task<CallToolResult> Telegrams([Description("Goes on after this number, the oldest first.")] long after = 0, [Description("Only up to this number.")] long? to = null, [Description("Only to this group address.")] string? address = null,
        [Description("Only from or to this device.")] string? device = null, [Description("Only write, read, answer or other.")] string? kind = null, [Description("Only of the last seconds.")] double? seconds = null, int limit = 50, bool summary = false,
        [Description(OfProject)] string? project = null, CancellationToken cancel = default) => Answer(async () =>
    {
        limit = Math.Clamp(limit, 1, 1000);
        var (group, who) = (string.IsNullOrWhiteSpace(address) ? (ushort?)null : Scope.AddressOf(address) ?? throw new ScriptMistake($"\"{address}\" is no group address. Write it as \"1/0/5\"."), string.IsNullOrWhiteSpace(device) ? (ushort?)null : BusQuestions.Device(device));
        TelegramKind? only = string.IsNullOrWhiteSpace(kind) ? null : Enum.TryParse<TelegramKind>(kind.Trim(), true, out var k) && !int.TryParse(kind, out _) ? k : throw new ScriptMistake($"There is no kind \"{kind}\". It is write, read, answer or other.");
        var p = await projects.GetItself(project, cancel);
        May(p, BusDeed.Look);
        var all = p.Bus!.Last;
        var since = seconds is { } s ? DateTime.Now.AddSeconds(-s) : DateTime.MinValue;
        var newest = all.Count > 0 ? all[^1].Number : 0;
        // The numbers begin again with a new process of the session, and then all is new.
        var (isAnew, isGap) = (after > newest, after > 0 && all.Count > 0 && all[0].Number > after + 1);
        var fit = all.Where(h => (isAnew || h.Number > after) && (to == null || h.Number <= to) && h.Time >= since && (group == null || h.Telegram.IsGroup && h.Telegram.Destination == group)
            && (who == null || h.Telegram.Source == who || !h.Telegram.IsGroup && h.Telegram.Destination == who) && (only == null || TelegramApi.KindOf(h.Telegram) == only)).ToList();
        if (fit.Count == 0) return $"{(all.Count == 0 && !p.Bus.Info.IsOn ? "Nothing was heard, as there is no connection to the bus. See connection." : after > 0 && !isAnew ? "Nothing new was heard." : "Nothing that fits was heard.")} Last number: {newest}";
        if (summary) return await p.Use((dom, _) => Summary(new(new(dom)), fit, limit, p.Bus.Info.Address), cancel);

        var goesOn = after > 0 && !isAnew;
        var shown = goesOn ? fit.Take(limit).ToList() : [.. fit.TakeLast(limit)];
        var left = fit.Count - shown.Count;
        // With some left out at the end, the next call has to begin with them.
        var last = goesOn && left > 0 ? shown[^1].Number : newest;
        var b = new StringBuilder();
        if (isAnew) b.AddLine($"The numbers have begun again, as the session was started anew: {after} is not known any more.");
        if (isGap) b.AddLine($"Some were lost: only the last {BusMemory.Most} are kept, and the ones after {after} up to {all[0].Number - 1} are gone.");
        if (!goesOn && left > 0) b.AddLine($"… {left} older ones fit too.");
        await p.Use((dom, _) => { Add(b, new(new(dom)), shown); return true; }, cancel);
        if (goesOn && left > 0) b.AddLine($"… and {left} more. Go on with after {last}.");
        return b.Append($"Last number: {last}").ToString();
    });

    /// <summary>One line for each. The minute stands above them, and a name only where its address comes for the first time.</summary>
    private static void Add(StringBuilder to, ValueReader values, IReadOnlyList<Heard> all)
    {
        var (minute, named) = ("", new HashSet<(bool, ushort)>());
        string First(bool isGroup, ushort address, string? name) => name is { Length: > 0 } && named.Add((isGroup, address)) ? $" {name}" : "";
        foreach (var h in all)
        {
            var (t, m) = (h.Telegram, h.Monitor);
            if (h.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) is var now && now != minute) to.AddLine($"{minute = now}, from number {h.Number}, by seconds:");
            to.Append(h.Time.ToString("ss.fff", CultureInfo.InvariantCulture)).Append(' ');
            // The bus monitor hears acknowledgements and broken frames too.
            if (m is { Telegram: null }) { to.AddLine($"{(m.Ack is { } a ? $"{a}" : "broken frame")} {Convert.ToHexString(m.Raw)}"); continue; }
            var target = t.IsBroadcast ? "all" : t.IsGroup ? values.Scope.Text(t.Destination) + First(true, t.Destination, values.GroupAt(t.Destination)?.Name) : KnxAddress.Individual(t.Destination) + First(false, t.Destination, NameAt(values, t.Destination));
            var text = t.IsGroupValue ? values.ValueOf(t).Text : t.Text;
            var notes = string.Join(", ", new[] { t.IsRepeated ? "repeated" : "", t.IsFailed ? "not acknowledged" : "", t.IsOwn ? $"sent by {t.Who ?? "the session"}" : "" }.Where(n => n.Length > 0));
            to.AddLine($"{KnxAddress.Individual(t.Source)}{First(false, t.Source, NameAt(values, t.Source))} → {target} {TelegramApi.KindOf(t).ToString().ToLowerInvariant()} {text}".TrimEnd() + (notes.Length > 0 ? $" [{notes}]" : ""));
        }
    }

    private static string? NameAt(ValueReader values, ushort device) => values.DeviceAt(device) is { } d ? Loading.NameOf(d.Dom) : null;

    private static string Summary(ValueReader values, IReadOnlyList<Heard> all, int limit, ushort own)
    {
        var heard = all.Where(h => h.Monitor is not { Telegram: null }).Select(h => h.Telegram).ToList();
        var time = all[^1].Time - all[0].Time;
        var b = new StringBuilder($"{Count(heard.Count, "telegram")} in {(time.TotalMinutes >= 2 ? $"{time.TotalMinutes:0} minutes" : $"{time.TotalSeconds:0} seconds")}{(time.TotalSeconds >= 1 ? string.Create(CultureInfo.InvariantCulture, $", {heard.Count / time.TotalSeconds:0.0} in a second") : "")}; {heard.Count(t => t.IsRepeated)} repeated, {heard.Count(t => t.IsFailed)} not acknowledged. Numbers {all[0].Number} to {all[^1].Number}.");
        var strangers = new List<string>();
        void List(string title, IEnumerable<IGrouping<ushort, Telegram>> by, Func<ushort, string> address, Func<ushort, string?> name, Func<IGrouping<ushort, Telegram>, bool> isKnown)
        {
            var those = by.OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
            if (those.Count == 0) return;
            b.Append($"\n{title}: ").Append(string.Join("; ", those.Take(limit).Select(g => $"{address(g.Key)}{(name(g.Key) is { Length: > 0 } n ? $" {n}" : "")} {g.Count()}{(g.Count(t => t.IsRepeated) is > 0 and var again ? $" ({again} repeated)" : "")}")));
            if (those.Count > limit) b.Append($"; and {those.Count - limit} more");
            strangers.AddRange(those.Where(g => !isKnown(g)).Select(g => address(g.Key)));
        }
        List("By sender", heard.GroupBy(t => t.Source), KnxAddress.Individual, a => NameAt(values, a), g => values.DeviceAt(g.Key) != null || g.Key == own || g.All(t => t.IsOwn));
        List("By group address", heard.Where(t => t is { IsGroup: true, IsBroadcast: false }).GroupBy(t => t.Destination), a => values.Scope.Text(a), a => values.GroupAt(a)?.Name, g => values.GroupAt(g.Key) != null);
        return b.Append(strangers.Count == 0 ? "\nThe project knows all of them." : $"\nNot in the project: {string.Join(", ", strangers.Take(200))}{(strangers.Count > 200 ? $" and {strangers.Count - 200} more" : "")}").ToString();
    }
}
