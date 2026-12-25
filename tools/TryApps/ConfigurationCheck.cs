using System.Globalization;
using System.Text;
using System.Text.Json;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.TryApps;

/// <summary>Exercise the project's editor on a disposable device. No add-in or bus is started.</summary>
internal static class ConfigurationCheck
{
    internal sealed record Edit(string Reference, string Before, string After);
    internal sealed record Result(string App, ProductFixture Fixture, Edit? Parameter, int Addresses, string? Error);
    private const string Store = "TryApps configuration test";

    private static IEnumerable<string> Alternatives(ValueFormat format, string current)
    {
        switch (format.Kind)
        {
            case ValueKind.Choice:
                foreach (var choice in format.Choices) yield return choice.Value;
                break;
            case ValueKind.Number or ValueKind.Float or ValueKind.Time:
                if (double.TryParse(current, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                    foreach (var step in new[] { 1, -1 })
                        yield return (n + step).ToString("R", CultureInfo.InvariantCulture);
                yield return "1";
                yield return "0";
                break;
            case ValueKind.Text:
                yield return "Test";
                yield return "A";
                break;
        }
    }

    private static Edit? Change(DeviceConfiguration config, ProgramPart program)
    {
        var before = config.Values();
        foreach (var id in config.Shown().Parameters.Distinct())
        {
            if (program.Access(id) != "ReadWrite" || !program.Dynamic.Knows(id)) continue;
            var old = program.Dynamic.Value(id, before);
            foreach (var value in Alternatives(program.Format(id), old))
            {
                if (program.IsSame(id, old, value)) continue;
                try { config.Set([new(id, value)]); }
                catch (ValueException) { continue; }
                var after = program.Dynamic.Value(id, config.Values());
                if (!program.IsSame(id, old, after)) return new(id, old, after);
            }
        }
        return null;
    }

    private static string[] Links(Installation installation) => installation.AllGroupAddresses.Of<GroupAddress>()
        .SelectMany(g => g.Connectors.Of<Connector>().Select(c => $"{g.Address}/{c.Parent.Id}/{c.Send}"))
        .Order(StringComparer.Ordinal).ToArray();

    internal static Result Check(string app, ProductFixture fixture, string folder, bool keepFiles = false)
    {
        var path = Path.Combine(folder, $"check-{Guid.NewGuid():N}.knxproj");
        Edit? edit = null;
        int addresses = 0;
        try
        {
            string id;
            Dictionary<string, string> expected;
            string[] links;
            byte[] binary;
            ProjectSnapshot snapshot;
            var project = (fixture with { LinkGroups = false }).CreateModel();
            using (var file = project.File)
            {
                var installation = project.Project.DefaultInstallation;
                var device = installation.AllDevices.Of<Device>().Single();
                id = device.Id;
                var program = file.ProgramOf(device.Xml) ?? throw new InvalidDataException("Missing program.");
                var config = file.Configuration(device.Xml)!;
                edit = Change(config, program);
                if (fixture.LinkGroups) ProductFixture.LinkActiveObjects(device, installation);
                expected = config.Values();
                addresses = installation.AllGroupAddresses.Count;
                links = Links(installation);
                if (links.Length != addresses) throw new InvalidDataException("A test address has no unique connector.");
                binary = Encoding.UTF8.GetBytes(fixture.Program + "\0" + edit?.After);
                var entry = device.BinaryDatas.Add(Store);
                if (entry.Data != null) throw new InvalidDataException("A new binary entry already contains data.");
                entry.Data = binary;
                snapshot = ProjectSnapshot.Take(project);
                file.Save(path);
            }

            using var reopened = KnxProject.Open(path);
            var fresh = new Model(reopened);
            var restored = fresh.Project.DefaultInstallation;
            var again = restored.AllDevices.Of<Device>().Single();
            if (again.Id != id || again.Hardware2Program?.ApplicationProgram?.Id != fixture.Program)
                throw new InvalidDataException("The device or program changed after reopening.");
            var values = reopened.Configuration(again.Xml)!.Values();
            if (values.Count != expected.Count || expected.Any(v => !values.TryGetValue(v.Key, out var x) || x != v.Value))
                throw new InvalidDataException("The stored parameters changed after reopening.");
            if (edit != null && reopened.ProgramOf(again.Xml)!.Dynamic.Value(edit.Reference, values) != edit.After)
                throw new InvalidDataException("The edited parameter value changed after reopening.");
            if (!binary.SequenceEqual(again.BinaryDatas[Store].Data))
                throw new InvalidDataException("The device data changed after reopening.");
            if (addresses != restored.AllGroupAddresses.Count || !links.SequenceEqual(Links(restored)))
                throw new InvalidDataException("The group links changed after reopening.");
            var differences = snapshot.Differences(ProjectSnapshot.Take(fresh));
            if (differences.Length > 0) throw new InvalidDataException($"Changed archive entries or settings: {string.Join(", ", differences.Take(10))}");
        }
        catch (Exception e)
        {
            if (File.Exists(path)) Console.WriteLine($"{app}: kept {path}");
            return new(app, fixture, edit, addresses, e.ToString());
        }

        if (keepFiles) Console.WriteLine($"{app}: kept {path}");
        else
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Could not clean {path}: {e.Message}");
            }
        }
        return new(app, fixture, edit, addresses, null);
    }

    internal static int Run(ProductPlan plan, string folder, int jobs, bool keepFiles = false)
    {
        var cases = plan.Devices.SelectMany(d => d.Fixtures.Select(f => (App: Path.GetFileName(d.App), Fixture: f))).ToArray();
        var results = new Result[cases.Length];
        Parallel.For(0, cases.Length, new ParallelOptions { MaxDegreeOfParallelism = jobs }, i =>
        {
            var r = results[i] = Check(cases[i].App, cases[i].Fixture, folder, keepFiles);
            var status = r.Error != null ? "failed" : r.Parameter != null ? "edited" : "data only";
            Console.WriteLine($"case-{i + 1:D4} {r.App} {status}");
        });
        File.WriteAllText(Path.Combine(folder, "configuration.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        int failures = results.Count(r => r.Error != null);
        int edited = results.Count(r => r.Error == null && r.Parameter != null);
        var summary = $"{edited} edited parameters, {results.Length - failures - edited} data only, {failures} failures in {results.Length} cases.";
        var report = new StringBuilder("# Device configuration checks").AppendLine().AppendLine().AppendLine(summary);
        report.AppendLine().AppendLine("Data only means that no alternative parameter was found. All successful checks verify binary data and any group links after closing and reopening the project. These checks do not start an app.").AppendLine();
        report.AppendLine("| Case | App | Program | Parameter | Before | After | Addresses | Result |").AppendLine("|---|---|---|---|---|---|---:|---|");
        static string Cell(string? s) => s?.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ") ?? "";
        foreach (var (i, r) in results.Index())
        {
            var state = r.Error?.Split('\n')[0] ?? (r.Parameter == null ? "Data only" : "Passed");
            report.AppendLine($"| {i + 1} | {Cell(r.App)} | {Cell(r.Fixture.Program)} | {Cell(r.Parameter?.Reference)} | {Cell(r.Parameter?.Before)} | {Cell(r.Parameter?.After)} | {r.Addresses} | {Cell(state)} |");
        }
        File.WriteAllText(Path.Combine(folder, "report.md"), report.ToString());
        Console.WriteLine(summary);
        return cases.Length == 0 || failures > 0 || plan.Errors.Count > 0 ? 1 : 0;
    }
}
