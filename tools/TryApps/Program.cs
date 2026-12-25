using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SixSeven.TryApps;

/// <summary>
/// Opens apps of ETS, each in a process of its own, and writes a report. This runs the apps, unlike AppCheck:
/// only for apps that one trusts. They get a copy of the project, and their windows are drawn in memory.
/// </summary>
public static class Program
{
    private const string Usage = """
        TryApps [options] <app.etsapp | folder>...

          --project=file    a project for the apps; a small one that is made up if none is given
          --products=path   test DCAs with matching program versions in a .knxprod file or tree. May be repeated
          --set=ref=value   set an editable parameter on each fresh device, in order. Requires --products
          --link-groups     link active group objects after --set. Requires --products
          --check-config    edit, save and reopen product fixtures without starting the apps
          --benchmark       edit a vendor panel and reopen in the same and a fresh process. Fresh product fixtures only
          --cycles          with --benchmark, edit again and verify the second edit and backup in a third process
          --jobs=n          run up to n product cases in parallel, from 1 to 8. Default 1
          --list-matches    write matches.json and missing-products.md without running apps. Requires --products
          --out=folder      where the report and the pictures go: artifacts/try
          --keep-files      keep working files even for successful cases
          --press           presses each button that an app has in the toolbar, too
          --tour            presses all that can be pressed, in the app and in the windows it opens.
                            Best where an app can do no harm: without a network, with a home folder of its own
          --bus             with a connection to a bus that is only in this process, and has the devices of the project
          --seconds=n       how long an app may take: 90
        """;

    internal static Host.IEngineeringShell Shell { get; private set; } = null!;

    [STAThread]
    public static int Main(string[] args)
    {
        string? Option(string name) => args.FirstOrDefault(a => a.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];
        var folder = Path.GetFullPath(Option("out") ?? Path.Combine("artifacts", "try"));
        var press = args.Contains("--tour") ? Depth.All : args.Contains("--press") ? Depth.Toolbar : Depth.Pages;
        if (Option("one") is { } one)
        {
            Host.Doubts.Listen();
            var work = Option("work") ?? folder;
            Shell = Host.ShellLoader.Load(Host.ShellLoader.DefaultPackage, Path.Combine(work, "shell"));
            var fixture = Option("fixture") is { } json ? JsonSerializer.Deserialize<ProductFixture>(json) : null;
            var read = Option("read-back") is { } request ? JsonSerializer.Deserialize<ReadRequest>(request) : null;
            return OneApp.Run(one, Option("project"), folder, work, press, args.Contains("--bus"), fixture, args.Contains("--benchmark"), read);
        }

        var apps = args.Where(a => !a.StartsWith('-')).SelectMany(a => Directory.Exists(a) && !File.Exists(Path.Combine(a, "AddInManifest.xml")) ? Directory.GetFiles(a, "*.etsapp") : [a]).Select(Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (apps.Count == 0) { Console.Error.WriteLine(Usage); return 2; }
        Directory.CreateDirectory(folder);
        var seconds = int.TryParse(Option("seconds"), out var s) ? s : 90;
        var products = args.Where(a => a.StartsWith("--products=", StringComparison.Ordinal)).Select(a => a[11..]).ToArray();
        bool benchmark = args.Contains("--benchmark");
        bool cycles = args.Contains("--cycles");
        bool keepFiles = args.Contains("--keep-files");
        if (cycles && !benchmark) { Console.Error.WriteLine("Use --cycles with --benchmark."); return 2; }
        if (benchmark && (products.Length == 0 || press != Depth.Pages || args.Contains("--bus") || args.Contains("--check-config") || args.Contains("--list-matches") || Option("project") != null))
        {
            Console.Error.WriteLine("Use --benchmark alone with --products, trusted apps and a fresh output folder.");
            return 2;
        }
        if (benchmark && Directory.EnumerateDirectories(folder, "case-*").Any())
        {
            Console.Error.WriteLine("Use a fresh benchmark folder. Existing profiles could hide a failed save.");
            return 2;
        }
        if (!int.TryParse(Option("jobs") ?? "1", out var jobs) || jobs is < 1 or > 8 || jobs > 1 && products.Length == 0)
        {
            Console.Error.WriteLine("Use --jobs=1 through --jobs=8 with --products.");
            return 2;
        }
        if (products.Any(p => !Directory.Exists(p) && !(File.Exists(p) && p.EndsWith(".knxprod", StringComparison.OrdinalIgnoreCase)))
            || products.Length > 0 && Option("project") != null || products.Length == 0 && (args.Contains("--list-matches") || args.Contains("--link-groups") || args.Contains("--check-config")))
        {
            Console.Error.WriteLine("Use --products with an existing folder or .knxprod file and without --project.");
            return 2;
        }
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in args.Where(a => a.StartsWith("--set=", StringComparison.Ordinal)))
        {
            if (products.Length == 0 || option[6..].Split('=', 2) is not [var id, var value] || string.IsNullOrWhiteSpace(id) || !settings.TryAdd(id, value))
            {
                Console.Error.WriteLine("Use --set=ref=value with --products, once per parameter reference.");
                return 2;
            }
        }
        ProductPlan? plan = null;
        if (products.Length > 0)
        {
            plan = ProductPlan.Scan(apps, products, settings, args.Contains("--link-groups"));
            File.WriteAllText(Path.Combine(folder, "missing-products.md"), plan.MissingProducts());
            File.WriteAllText(Path.Combine(folder, "matches.json"), JsonSerializer.Serialize(plan, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"{plan.FilesScanned} catalogs, {plan.Devices.Count(d => d.Fixtures.Count > 0)} of {plan.Devices.Count} DCAs matched, {plan.OtherApps.Count} other apps skipped, {plan.Errors.Count} scan errors.");
            if (args.Contains("--list-matches")) return plan.Errors.Count == 0 ? 0 : 1;
            if (args.Contains("--check-config")) return ConfigurationCheck.Run(plan, folder, jobs, keepFiles);
        }
        var cases = (plan?.Devices.SelectMany(d => d.Fixtures.Select(f => (App: d.App, Fixture: (ProductFixture?)f)))
            ?? apps.Select(a => (App: a, Fixture: (ProductFixture?)null))).ToArray();
        var results = new Result[cases.Length];
        // Keep versions of the same app serial. They may share settings outside the project.
        var batches = Enumerable.Range(0, cases.Length).GroupBy(i => cases[i].App).OrderByDescending(b => benchmark ? b.Count() : 0);
        Parallel.ForEach(batches, new ParallelOptions { MaxDegreeOfParallelism = jobs }, batch =>
        {
            foreach (var i in batch)
            {
                var (app, fixture) = cases[i];
                var sub = fixture == null ? "" : $"case-{i + 1:D4}";
                var dir = Directory.CreateDirectory(Path.Combine(folder, sub)).FullName;
                // Only a benchmark has a fresh, exclusive case folder. Other runs can share --out.
                var work = benchmark ? dir : Path.Combine(dir, $"work-{i + 1:D4}-{Path.GetRandomFileName()}");
                var r = Try(app, Option("project"), dir, press, args.Contains("--bus"), seconds, fixture, benchmark, work: work);
                if (benchmark && r.End == null && r.Check is { Save: true } check)
                    VerifyInNewProcess(app, dir, seconds, fixture!, r, check, cycles);
                bool verified = !benchmark || (cycles ? r.Check?.CycleComplete : r.Check?.Complete) == true;
                if (!keepFiles && verified && r.Stage == Stages.Done && r.End == null && !r.HasError)
                    Clean(work, benchmark, cycles, app);
                else if (!benchmark)
                {
                    Console.WriteLine($"{Path.GetFileName(app)}: kept {work}");
                    r.Say($"Working files kept in {Path.GetFileName(work)}");
                    r.Write(Path.Combine(dir, Path.GetFileNameWithoutExtension(app) + ".json"));
                }
                if (fixture != null) r.Pictures = r.Pictures.Select(p => $"{sub}/{p}").ToList();
                results[i] = r;
                Console.WriteLine($"{sub} {Path.GetFileNameWithoutExtension(app),-50} {(r.IsOpen ? "open" : "NOT OPEN"),-9} {r.Check?.Status} {Report.CountOf(r)}");
            }
        });
        var report = Path.Combine(folder, "report.md");
        File.WriteAllText(report, Report.Of(results, press != Depth.Pages, plan));
        if (benchmark)
        {
            File.WriteAllText(Path.Combine(folder, "benchmark.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(PanelCheck.Summary(results));
            if (results.Length == 0 || plan!.Errors.Count > 0 || results.Any(r => r.Check?.Complete != true || r.End != null || cycles && !r.Check.CycleComplete)) return 1;
        }
        Console.WriteLine($"\n{results.Count(r => r.IsOpen)} of {results.Length} open. The report: {report}");
        return plan != null && (results.Length == 0 || plan.Errors.Count > 0 || results.Any(r => !r.IsOpen || r.End != null)) ? 1 : 0;
    }

    private static void VerifyInNewProcess(string app, string dir, int seconds, ProductFixture fixture, Result r, PanelCheck check, bool cycles)
    {
        try
        {
            // Try has waited for the writer to exit. Give the reader only the project
            // and the location of the control, never the expected field value.
            var fresh = Directory.CreateDirectory(Path.Combine(dir, "fresh")).FullName;
            File.Copy(Path.Combine(dir, "device.knxproj"), Path.Combine(fresh, "device.knxproj"));
            var step = cycles && check.SameProcess ? ReaderStep.EditAgain : ReaderStep.Read;
            var read = Try(app, null, fresh, Depth.Pages, false, seconds, fixture, true, new(check.Field, check.Page, step));
            var c = read.Check;
            check.Fresh = new(c?.ProcessId ?? 0, c?.Fingerprint != null && c.Fingerprint == check.Fingerprint,
                c?.Render == true, c?.ReadBack, read.End);
            Merge(r, read, "fresh");
            if (cycles && check.Complete) VerifyCycle(app, dir, seconds, fixture, r, check, c?.Revision);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (check.Fresh == null) check.Fresh = new(0, false, false, null, e.Message);
            else check.Cycle = new(0, false, null, null, null, e.Message);
        }
        if (check.Fresh.Failure != null || !check.Fresh.Integrity) check.Notes.Add(check.Fresh.Failure ?? "Project did not match in fresh process.");
        if (check.Edit && check.Fresh.Value != check.After) check.Notes.Add("The fresh panel did not show the edited value.");
        if (cycles && check.Complete && !check.CycleComplete)
            check.Notes.Add(check.Cycle?.Failure ?? "The second edit or restoration failed.");
        r.Write(Path.Combine(dir, Path.GetFileNameWithoutExtension(app) + ".json"));
    }

    private static void VerifyCycle(string app, string dir, int seconds, ProductFixture fixture, Result result,
        PanelCheck check, PanelCheck? revision)
    {
        if (revision is not { Edit: true, Save: true, Integrity: true, Fingerprint: not null } ||
            revision.Before != check.After || revision.After == check.After || revision.After == null ||
            revision.Field != check.Field || revision.Page != check.Page)
        {
            check.Cycle = new(0, false, revision?.After, null, null, "No verified second edit of the same field.");
            return;
        }
        var folder = Directory.CreateDirectory(Path.Combine(dir, "restore")).FullName;
        File.Copy(Path.Combine(dir, "fresh", "revision.knxproj"), Path.Combine(folder, "device.knxproj"));
        File.Copy(Path.Combine(dir, "device.knxproj"), Path.Combine(folder, "backup.knxproj"));
        var last = Try(app, null, folder, Depth.Pages, false, seconds, fixture, true,
            new(check.Field, check.Page, ReaderStep.VerifyAndRestore));
        Merge(result, last, "restore");
        var c = last.Check;
        var next = new FreshCheck(c?.ProcessId ?? 0, c?.Fingerprint == revision.Fingerprint,
            c?.Render == true, c?.ReadBack, last.End);
        var restored = new FreshCheck(c?.Backup?.ProcessId ?? 0, c?.Backup?.Fingerprint != null &&
            c.Backup.Fingerprint == check.Fingerprint, c?.Backup?.Render == true, c?.Backup?.ReadBack, last.End);
        string? failure = last.End ?? (!next.Integrity ? "The second project did not match." :
            !next.Render || next.Value != revision.After ? "The third process did not show the second edit." :
            !restored.Integrity ? "The restored project did not match the first archive." :
            !restored.Render || restored.Value != check.After ? "The restored panel did not show the first edit." : null);
        check.Cycle = new(c?.ProcessId ?? 0, true, revision.After, next, restored, failure);
    }

    private static void Merge(Result result, Result child, string folder)
    {
        result.Pictures.AddRange(child.Pictures.Select(p => $"{folder}/{p}"));
        foreach (var (eventName, count) in child.Problems)
            result.Problems[eventName] = result.Problems.GetValueOrDefault(eventName) + count;
        foreach (var note in child.Windows) result.Say(folder + " process: " + note);
    }

    private static void Clean(string work, bool benchmark, bool cycles, string app)
    {
        try
        {
            if ((File.GetAttributes(work) & FileAttributes.ReparsePoint) != 0) return;
            if (!benchmark)
            {
                Directory.Delete(work, recursive: true);
                return;
            }

            // Each process writes its own JSON and pictures beside its temporary files.
            string report = Path.GetFileNameWithoutExtension(app) + ".json";
            CleanStage(work);
            CleanStage(Path.Combine(work, "fresh"));
            if (cycles) CleanStage(Path.Combine(work, "restore"));
            void CleanStage(string stage)
            {
                if ((File.GetAttributes(stage) & FileAttributes.ReparsePoint) != 0) return;
                foreach (var name in new[] { "files", "profile", "shell", "exchange", "import" })
                {
                    var path = Path.Combine(stage, name);
                    if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                }
                foreach (var name in new[] { "device.knxproj", "revision.knxproj", "backup.knxproj", "edited.xml", "sample.bmp", "sample.json" })
                    if (!name.Equals(report, StringComparison.OrdinalIgnoreCase))
                        File.Delete(Path.Combine(stage, name));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not clean {work}: {e.Message}");
        }
    }

    private static Result Try(string app, string? project, string folder, Depth press, bool hasBus, int seconds, ProductFixture? fixture, bool benchmark, ReadRequest? read = null, string? work = null)
    {
        work ??= folder;
        var name = Path.GetFileNameWithoutExtension(app);
        var file = Path.Combine(folder, name + ".json");
        // A crash must not reuse an old result. Other apps can share a screenshot prefix.
        File.Delete(file);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        // "dotnet TryApps.dll" has another program as its process.
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add($"--one={app}");
        start.ArgumentList.Add($"--out={folder}");
        start.ArgumentList.Add($"--work={work}");
        if (benchmark)
        {
            start.ArgumentList.Add("--benchmark");
            if (read != null) start.ArgumentList.Add($"--read-back={JsonSerializer.Serialize(read)}");
            start.Environment["WEBVIEW2_USER_DATA_FOLDER"] = Path.Combine(folder, "profile", "Edge");
            var home = Directory.CreateDirectory(Path.Combine(folder, "profile")).FullName;
            start.Environment["HOME"] = home;
            start.Environment["XDG_CONFIG_HOME"] = Path.Combine(home, "config");
            start.Environment["XDG_DATA_HOME"] = Path.Combine(home, "data");
            start.Environment["XDG_CACHE_HOME"] = Path.Combine(home, "cache");
        }
        if (fixture != null) start.ArgumentList.Add($"--fixture={JsonSerializer.Serialize(fixture)}");
        if (press != Depth.Pages) start.ArgumentList.Add(press == Depth.All ? "--tour" : "--press");
        if (hasBus) start.ArgumentList.Add("--bus");
        if (project != null)
        {
            var copy = Path.Combine(Directory.CreateDirectory(Path.Combine(work, "files", name)).FullName, Path.GetFileName(project));
            File.Copy(project, copy, true);
            start.ArgumentList.Add($"--project={copy}");
        }
        using var p = Process.Start(start)!;
        var errors = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { lock (errors) if (e.Data != null && errors.Length < 4000) errors.AppendLine(e.Data); };
        p.OutputDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        string? end = null;
        if (!p.WaitForExit(seconds * 1000))
        {
            p.Kill(true);
            p.WaitForExit();
            end = $"stopped after {seconds} seconds";
        }
        else if (p.ExitCode != 0) end = $"ended with {p.ExitCode}";
        var r = Result.Read(file) ?? new Result { File = Path.GetFileName(app), Fixture = fixture };
        lock (errors) if (end != null) r.End = errors.Length > 0 ? $"{end}: {string.Join(" / ", errors.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(6))}" : end;
        r.Write(file);
        return r;
    }
}
