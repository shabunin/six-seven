using System.Text.Json;
using Copy = SixSeven.Host.ProjectArchive.Copy;

namespace SixSeven.Host.Tests;

/// <summary>Which copies of a project stay, and which go.</summary>
public sealed class ProjectArchiveTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("archive").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static Copy At(DateTime time) => new($"{time:yyyy-MM-dd HH-mm-ss}", time, "", 1);
    private static IEnumerable<string> Times(IEnumerable<Copy> copies) => copies.Select(c => $"{c.Time:MM-dd HH:mm}");

    /// <summary>What is left when each new copy takes away what does not stay.</summary>
    private static List<Copy> Add(List<Copy> copies, DateTime time, int most)
    {
        copies.Add(At(time));
        var staying = ProjectArchive.Staying(copies, most);
        copies.RemoveAll(c => !staying.Contains(c));
        return copies;
    }

    [Fact]
    public void Who_saves_every_few_minutes_can_go_back_for_weeks()
    {
        List<Copy> kept = [], all = [];
        // Until a Wednesday.
        for (var day = new DateTime(2026, 10, 1); day <= new DateTime(2026, 12, 23); day = day.AddDays(1))
        {
            for (var time = day.AddHours(9); time <= day.AddHours(17); time = time.AddMinutes(10)) { all.Add(At(time)); Add(kept, time, 8); }
            // One after the other takes away the same as all at once.
            Assert.Equal(all.Where(ProjectArchive.Staying(all, 8).Contains), kept);
        }
        Assert.Equal(["11-22 17:00", "11-29 17:00", "12-06 17:00", "12-13 17:00", // the Sundays before the week in which the days begin
            "12-17 17:00", "12-18 17:00", "12-19 17:00", "12-20 17:00", "12-21 17:00", "12-22 17:00",
            "12-23 15:50", "12-23 16:00", "12-23 16:10", "12-23 16:20", "12-23 16:30", "12-23 16:40", "12-23 16:50", "12-23 17:00"], Times(kept));
    }

    [Fact]
    public void A_project_that_was_left_alone_keeps_its_old_states()
    {
        List<Copy> kept = [];
        foreach (var day in new[] { 2, 3, 20 }) foreach (var hour in new[] { 10, 15 }) Add(kept, new(2026, 3, day, hour, 0, 0), 4);
        for (var i = 0; i < 20; i++) Add(kept, new DateTime(2026, 8, 5, 9, 0, 0).AddMinutes(i), 4);
        Assert.Equal(["03-02 15:00", "03-03 15:00", "03-20 15:00", "08-05 09:16", "08-05 09:17", "08-05 09:18", "08-05 09:19"], Times(kept));
    }

    [Fact]
    public void A_clock_that_was_wrong_for_a_while_costs_nothing()
    {
        List<Copy> kept = [];
        for (var day = new DateTime(2026, 5, 1, 12, 0, 0); day < new DateTime(2026, 6, 10); day = day.AddDays(1)) Add(kept, day, 2);
        var before = Times(kept).ToList();
        Assert.Equal(["05-10 12:00", "05-17 12:00", "05-24 12:00", "05-31 12:00", "06-03 12:00", "06-04 12:00", "06-05 12:00", "06-06 12:00", "06-07 12:00", "06-08 12:00", "06-09 12:00"], before);
        // The newest one stays whatever its time is, and the old ones do too.
        foreach (var wrong in new[] { new DateTime(2001, 1, 1), new DateTime(2031, 1, 1) })
        {
            Add(kept, wrong, 2);
            Assert.Equal(wrong, kept[^1].Time);
        }
        Add(kept, new(2026, 6, 9, 13, 0, 0), 2);
        Assert.Equal(["05-10 12:00", "05-17 12:00", "05-24 12:00", "05-31 12:00"], Times(kept).Take(4));
        Assert.Equal("06-09 13:00", Times(kept).Last());
    }

    [Fact]
    public void What_was_taken_away_is_never_missed_later()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var (most, time) = (random.Next(1, 6), new DateTime(2026, 1, 1).AddHours(random.Next(9000)));
            List<Copy> kept = [], all = [];
            for (var i = 0; i < 80; i++)
            {
                // Minutes, hours, days or weeks later.
                time = time.AddMinutes(random.Next(1, 60) * (random.Next(4) switch { 0 => 1, 1 => 24, 2 => 60, _ => 600 }));
                all.Add(At(time));
                Add(kept, time, most);
                var once = ProjectArchive.Staying(all, most);
                Assert.True(all.Where(once.Contains).SequenceEqual(kept), $"Seed {seed}, copy {i}: {string.Join(", ", Times(all.Where(once.Contains)))} | {string.Join(", ", Times(kept))}");
                Assert.Equal(all.TakeLast(most), kept.TakeLast(most));
                Assert.InRange(kept.Count, 1, most + 7 + 4);
            }
        }
    }

    [Fact]
    public void Old_files_go_and_those_of_the_last_days_stay()
    {
        var (file, archive) = (Path.Combine(_folder, "House.knxproj"), new ProjectArchive(Path.Combine(_folder, "kept"), 2));
        void Keep(string text, string comment = "") { File.WriteAllText(file, text); archive.Keep(file, comment); }
        string[] Kept() => [.. archive.Find(file)!.Copies.Select(c => File.ReadAllText(archive.Find(file)!.PathOf(c)))];
        // Two copies on each of ten days, one of them with a comment, as if they were made then.
        for (var i = 0; i < 20; i++)
        {
            Keep($"{i}", i == 4 ? "Handed over" : "");
            var entry = archive.Find(file)!;
            entry.Copies[^1] = entry.Copies[^1] with { Time = DateTime.Today.AddDays(i / 2 - 10).AddHours(9 + i % 2) };
            File.WriteAllText(Path.Combine(entry.Folder, "archive.json"), JsonSerializer.Serialize(entry));
        }
        Keep("today");
        Keep("today, a little later");
        // The seven days are today and the six before it. What is older stands for its week, and that depends on the day of today.
        var all = Kept();
        Assert.Equal(["9", "11", "13", "15", "17", "19", "today", "today, a little later"], all.Where(t => t != "4" && (t.StartsWith('t') || int.Parse(t) > 8)));
        Assert.Contains("4", all);
        // The files are gone too: there is one for each that is left, and the list.
        Assert.Equal(all.Length + 1, Directory.GetFiles(archive.Find(file)!.Folder).Length);
    }
}
