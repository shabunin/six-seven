using System.Text;

namespace SixSeven.TryApps;

internal static class Report
{
    private static readonly (string Kind, string Title)[] Kinds =
    [
        ("missing", "A name or a library is not there"), ("sdk", "Not there yet in the SDK"), ("platform", ".NET does not do that any more"),
        ("error", "Errors that nobody has caught"), ("caught", "Errors that the app has caught itself"),
    ];

    public static string CountOf(Result r)
    {
        var n = r.All().CountBy(p => p.Problem.Kind).ToDictionary();
        return string.Join(", ", Kinds.Where(k => n.ContainsKey(k.Kind)).Select(k => $"{n[k.Kind]} {k.Kind}")) + (r.End != null ? (n.Count > 0 ? "; " : "") + r.End.Split(':')[0] : "");
    }

    private static string Cell(string s) => s.Replace("|", "\\|", StringComparison.Ordinal);

    public static string Of(IReadOnlyList<Result> all, bool pressed, ProductPlan? plan = null)
    {
        var b = new StringBuilder();
        b.AppendLine("# How the apps do").AppendLine();
        bool benchmark = all.Any(r => r.Check != null);
        b.AppendLine($"Written by `tools/TryApps` on {DateTime.Now:yyyy-MM-dd HH:mm}, on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}.").AppendLine();
        if (!benchmark) b.AppendLine(pressed ? "The runner opened the panels and tried their buttons." : "The runner opened the panels and looked at their tabs.").AppendLine();
        if (plan != null)
        {
            b.AppendLine($"Scanned {plan.FilesScanned} catalogs. {plan.Devices.Count(d => d.Fixtures.Count > 0)} of {plan.Devices.Count} DCAs matched. Skipped {plan.OtherApps.Count} ordinary apps. See [the full matching plan](matches.json).").AppendLine();
            foreach (var error in plan.Errors) b.AppendLine($"- Scan error â€” {error}");
            b.AppendLine();
        }
        if (benchmark)
        {
            b.AppendLine("## Vendor panel benchmark").AppendLine().AppendLine(PanelCheck.Summary(all)).AppendLine();
            b.AppendLine("Open requires an attached panel. Render requires visible content. Edit requires an accepted control change and changed device data. Save and integrity are checked even without a supported edit. Verified requires both a same-process reload and a fresh reader with a separate profile. Both must show the edited value. Other errors may still occur.").AppendLine();
            b.AppendLine("| Case | App | Open | Render | Input | Edit | Save | Integrity | Reopened | Same-process edit | Fresh archive | Fresh panel | Fresh value | Second value | Restored value | Cycle verified | Result | Field and observations |")
                .AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            static string Y(bool value) => value ? "yes" : "â€“";
            foreach (var (index, r) in all.Index())
            {
                var c = r.Check ?? new();
                b.AppendLine($"| {index + 1} | {Cell(r.File)} | {Y(c.Open)} | {Y(c.Render)} | {Y(c.Input)} | {Y(c.Edit)} | {Y(c.Save)} | {Y(c.Integrity)} | {Y(c.Reopened)} | {Y(c.SameProcess)} | {Y(c.Fresh?.Integrity == true)} | {Y(c.Fresh?.Render == true)} | {Cell(c.Fresh?.Value ?? "")} | {Cell(c.Cycle?.Next?.Value ?? "")} | {Cell(c.Cycle?.Restored?.Value ?? "")} | {Y(c.CycleComplete)} | {Cell(r.End ?? c.Status)} | {Cell(c.Field ?? "")} {Cell(string.Join(" ", c.Notes))} |");
            }
            b.AppendLine().AppendLine("## Diagnostics").AppendLine();
            b.AppendLine("The startup check below uses the original panel visibility test. A panel can attach and still fail that check.").AppendLine();
        }
        b.AppendLine("| App | Open | How far it came | Texts | " + string.Join(" | ", Kinds.Select(k => k.Kind)) + " |");
        b.AppendLine("|---|---|---|---|" + string.Concat(Kinds.Select(_ => "---|")));
        foreach (var r in all)
        {
            var n = r.All().CountBy(p => p.Problem.Kind).ToDictionary();
            var label = r.Fixture == null ? r.File : $"{r.File} ({r.Fixture.Program})";
            b.AppendLine($"| {Cell(label)} | {(r.IsOpen ? "yes" : "**no**")} | {Cell(r.Stage + (r.End != null ? ", " + r.End.Split(':')[0] : ""))} | {r.Texts} | {string.Join(" | ", Kinds.Select(k => n.TryGetValue(k.Kind, out var c) ? c.ToString() : ""))} |");
        }

        b.AppendLine().AppendLine("## What more than one app stumbles over").AppendLine();
        foreach (var (what, apps) in all.SelectMany(r => r.All().Where(p => p.Problem.Kind != "caught").Select(p => (p.Problem.What, r.File)).Distinct()).GroupBy(x => x.What).Select(g => (g.Key, g.Select(x => Path.GetFileNameWithoutExtension(x.File)).ToList())).Where(x => x.Item2.Count > 1).OrderByDescending(x => x.Item2.Count))
            b.AppendLine($"- {what} ({apps.Count}: {string.Join(", ", apps)})");

        foreach (var r in all)
        {
            b.AppendLine().AppendLine($"## {r.File}").AppendLine();
            if (r.Fixture is { } f) b.AppendLine($"Product `{Path.GetFileName(f.File)}`, item `{f.Item}`, program `{f.Program}`.").AppendLine();
            if (r.LinkedGroups is { } count) b.AppendLine($"Linked {count} test group addresses before startup.").AppendLine();
            if (r.Fixture?.Parameters is { Count: > 0 } parameters)
                b.AppendLine($"Requested device settings â€” {string.Join(", ", parameters.Select(p => $"`{p.Key}={p.Value}`"))}").AppendLine();
            b.AppendLine($"{r.Title}. {(r.IsOpen ? "Open" : "Not open")}: {r.Stage}.{(r.End != null ? " " + r.End : "")}");
            foreach (var (kind, title) in Kinds)
            {
                var these = r.All().Where(p => p.Problem.Kind == kind).OrderByDescending(p => p.Times).ToList();
                if (these.Count == 0) continue;
                b.AppendLine().AppendLine($"{title}:").AppendLine();
                foreach (var (p, times) in these.Take(40)) b.AppendLine($"- {p.What}{(p.Where.Length > 0 ? $" in `{p.Where}`" : "")}{(times > 1 ? $" Ã—{times}" : "")}{(r.AfterWhat(p) is { } a ? $", after {a}" : "")}");
                if (these.Count > 40) b.AppendLine($"- â€¦ and {these.Count - 40} more, see the .json file");
            }
            if (r.Acts > 0) b.AppendLine().AppendLine($"Pressed: {r.Acts}.{(r.End != null ? $" The last was {r.Now}." : "")}{(r.Hidden.Count > 0 ? $" The mouse did not get at {r.Hidden.Count}: {string.Join(", ", r.Hidden.Distinct().Take(30))}." : "")}");
            if (r.Windows.Count > 0)
            {
                b.AppendLine().AppendLine("Windows that it opened, its messages, and files it asked for:").AppendLine();
                foreach (var w in r.Windows) b.AppendLine($"- {(w.Length > 400 ? w[..400] + "â€¦" : w)}");
            }
            if (r.Pictures.Count > 0) b.AppendLine().AppendLine("Pictures: " + string.Join(", ", r.Pictures.Select(p => $"[{Path.GetFileNameWithoutExtension(p)}](<{p}>)")));
        }
        if (plan != null && plan.Devices.Any(d => d.Fixtures.Count == 0))
        {
            b.AppendLine().AppendLine("## DCAs without a matching product").AppendLine()
                .AppendLine("See [the exact program IDs](missing-products.md), sorted by how many apps need them.").AppendLine();
            foreach (var d in plan.Devices.Where(d => d.Fixtures.Count == 0))
                b.AppendLine($"- {Path.GetFileName(d.App)} ({d.Programs.Length} requested programs)");
        }
        return b.ToString();
    }
}
