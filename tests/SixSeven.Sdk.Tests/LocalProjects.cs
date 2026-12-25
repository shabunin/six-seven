using System.Diagnostics;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>
/// The same questions for real projects, which are not part of this repository: the environment variable SIXSEVEN_PROJECTS
/// names a folder or several files with ; between them.
/// </summary>
public class LocalProjects(ITestOutputHelper output)
{
    public static TheoryData<string> Files()
    {
        var all = (Environment.GetEnvironmentVariable("SIXSEVEN_PROJECTS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.knxproj") : [p]).ToList();
        return new(all.Count > 0 ? all : [""]);
    }

    [Theory, MemberData(nameof(Files))]
    public void Everything_can_be_asked(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        var time = Stopwatch.StartNew();
        using var file = KnxProject.Open(path);
        var model = new Model(file);
        output.WriteLine($"opened in {time.ElapsedMilliseconds} ms, schema {file.SchemaVersion}");
        time.Restart();
        var w = new Walker { Most = 3000 }.Walk(model.Root);
        output.WriteLine($"{w.Asked} questions in {time.ElapsedMilliseconds} ms");
        output.WriteLine("gaps: " + string.Join(", ", w.Gaps));
        output.WriteLine("objects: " + string.Join(", ", w.Kinds.OrderByDescending(k => k.Value).Select(k => $"{k.Key.Name} {k.Value}")));
        Assert.True(w.Errors.Count == 0, w.Report);
    }

    /// <summary>ETS writes into the file which group objects are there. What we work out from the parameters has to be the same.</summary>
    [Theory, MemberData(nameof(Files))]
    public void The_group_objects_are_those_that_ETS_saw(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        using var file = KnxProject.Open(path);
        var model = new Model(file);
        var (same, wrong) = (0, new List<string>());
        foreach (var d in model.Project.DefaultInstallation.AllDevices.Of<Device>())
        {
            if (d.Program is not { } p) continue;
            var noted = d.Xml.Descendants().Where(e => e.Name.LocalName == "GroupObjectTree").SelectMany(e => e.DescendantsAndSelf()).SelectMany(e => ((string?)e.Attribute("GroupObjectInstances") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).Select(d.FullId).ToHashSet();
            // Before ETS 5.7 each object says it itself.
            if (noted.Count == 0) noted = d.Xml.Descendants().Where(e => e.Name.LocalName == "ComObjectInstanceRef" && (string?)e.Attribute("IsActive") is "true" or "1").Select(e => (string)e.Attribute("RefId")!).Select(i => i.StartsWith("M-", StringComparison.Ordinal) ? i : $"{p.Id}_{i}").ToHashSet();
            if (noted.Count == 0) continue;
            var found = new DynamicPart(p.Xml).Evaluate(d.StoredValues).ObjectSet;
            if (noted.SetEquals(found)) same++;
            else wrong.Add($"{d.IndividualAddressString} {p.Id}: ETS only {string.Join(' ', noted.Except(found).Take(8))} | we only {string.Join(' ', found.Except(noted).Take(8))}");
        }
        output.WriteLine($"{same} devices the same, {wrong.Count} not");
        // One device of 1028 is known where a hidden parameter decides otherwise.
        Assert.True(wrong.Count <= 1, string.Join('\n', wrong.Take(30)));
    }

    /// <summary>Whatever is done can be taken back to the last letter, and what is saved is what was there.</summary>
    [Theory, MemberData(nameof(Files))]
    public void Everything_can_be_taken_back(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        using var file = KnxProject.Open(path);
        var (model, whims, history) = (new Model(file), new Whims(3), file.History);
        var before = Whims.Contents(file, false);
        var done = new Dictionary<string, int>();
        for (var n = 0; n < 200; n++) { var what = whims.Do(model); done[what] = done.GetValueOrDefault(what) + 1; }
        output.WriteLine(string.Join(", ", done.Select(d => $"{d.Key} {d.Value}x")));
        var (after, steps) = (Whims.Contents(file, false), history.Undoable.Count);
        while (history.Undoable.Count > 0) history.Undo();
        Assert.Equal(before, Whims.Contents(file, false));
        for (; steps > 0; steps--) history.Redo();
        Assert.Equal(after, Whims.Contents(file, false));
        var saved = Path.GetTempFileName();
        try
        {
            file.Save(saved);
            using var again = KnxProject.Open(saved);
            Assert.Equal(Whims.Contents(file, false), Whims.Contents(again, false));
        }
        finally { File.Delete(saved); }
    }
}
