using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What an agent may read and write lies in its folder, and no name leads out of it.</summary>
public sealed class AgentFolderTests : IDisposable
{
    private readonly string _at = Directory.CreateTempSubdirectory("agent-folder-").FullName;
    private string At(params string[] parts) => Path.Combine([_at, .. parts]);

    public void Dispose() => Directory.Delete(_at, true);

    [Fact]
    public void Only_what_is_in_the_folder_is_found()
    {
        Directory.CreateDirectory(At("work", "lists"));
        Directory.CreateDirectory(At("work2"));
        var work = new AgentFolder(At("work") + Path.DirectorySeparatorChar);
        Assert.Equal(At("work"), work.Folder);
        // Also what is not there yet, and by its whole path too.
        foreach (var (name, path) in new[] { ("a.csv", At("work", "a.csv")), ("lists/b.csv", At("work", "lists", "b.csv")), ("lists/../c.csv", At("work", "c.csv")), (At("work", "d.csv"), At("work", "d.csv")), ("", At("work")), (".", At("work")) })
        {
            if (name.Length > 0) Assert.Equal(path, work.Find(name));
            Assert.True(work.Holds(path), path);
        }
        foreach (var name in new[] { "..", "../a.csv", "lists/../../a.csv", At("a.csv"), At("work2"), At("work2", "a.csv"), Path.GetTempPath() })
        {
            Assert.Null(work.Find(name));
            Assert.False(work.Holds(name), name);
        }
    }

    [Fact]
    public void A_link_does_not_lead_out_of_the_folder()
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Only administrators make links there.");
        Directory.CreateDirectory(At("work", "lists"));
        Directory.CreateDirectory(At("secret"));
        File.WriteAllText(At("secret", "a.csv"), "secret");
        File.WriteAllText(At("work", "lists", "b.csv"), "free");
        File.CreateSymbolicLink(At("work", "inside"), "lists/b.csv");
        File.CreateSymbolicLink(At("work", "outside"), At("secret", "a.csv"));
        File.CreateSymbolicLink(At("work", "later"), At("secret", "not there yet"));
        Directory.CreateSymbolicLink(At("work", "folder"), At("secret"));
        // The link itself points into the folder, and only the next one leads out of it.
        File.CreateSymbolicLink(At("work", "over"), "folder/a.csv");
        File.CreateSymbolicLink(At("work", "round"), "about");
        File.CreateSymbolicLink(At("work", "about"), "round");
        var work = new AgentFolder(At("work"));
        Assert.Equal(At("work", "inside"), work.Find("inside"));
        foreach (var name in new[] { "outside", "later", "folder", "folder/a.csv", "folder/new.csv", "over", "round" }) Assert.True(work.Find(name) == null, name);
    }
}
