using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>The catalog, which several programs may use at the same time.</summary>
public sealed class ProductLibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-library-").FullName;
    private string Notes => Path.Combine(_folder, "notes");
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>A product database of a manufacturer of its own, so that all products are different ones.</summary>
    private string Make(int n, string folder = "files")
    {
        Directory.CreateDirectory(Path.Combine(_folder, folder));
        var path = Path.Combine(_folder, folder, $"some{n}.knxprod");
        File.WriteAllBytes(path, Sample.Zip(maker: $"M-{n:X4}").ToArray());
        return path;
    }

    [Fact]
    public async Task Several_programs_add_files_at_once()
    {
        const int programs = 4, each = 6;
        var files = Enumerable.Range(0, programs * each).Select(n => Make(n + 1, $"files{n % programs}")).ToList();
        var warned = new System.Collections.Concurrent.ConcurrentBag<string>();
        var all = Enumerable.Range(0, programs).Select(_ => new ProductLibrary(Notes)).ToList();
        foreach (var l in all) l.Warned += warned.Add;
        await Task.WhenAll(all.Select((library, i) => Task.Run(async () =>
        {
            foreach (var f in files.Where((_, n) => n % programs == i))
            {
                Assert.Empty((await library.AddOnly([f], TestContext.Current.CancellationToken)).Failed);
                library.NoteUse(Path.GetFileName(f));
            }
        })));
        Assert.True(warned.IsEmpty, string.Join('\n', warned));
        // Whoever comes later finds all of it, and so does each of them.
        var later = new ProductLibrary(Notes);
        Assert.Equal(files.Order(), later.Places.Order());
        Assert.Equal(files.Order(), later.Entries.Select(e => e.File).Distinct().Order());
        Assert.Equal(files.Count, later.Used.Count);
        foreach (var l in all) { l.Look(); Assert.Equal(later.Entries.Count, l.Entries.Count); }
        Assert.NotNull(later.Master);
        // Nothing half written stays behind.
        Assert.Equal(["knx_master.xml", "products.json", "products.lock"], Directory.GetFiles(Notes).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Shows_what_another_program_has_added_meanwhile()
    {
        var (one, other) = (new ProductLibrary(Notes), new ProductLibrary(Notes));
        await one.AddOnly([Make(1)], TestContext.Current.CancellationToken);
        await other.AddOnly([Make(2)], TestContext.Current.CancellationToken);
        // Writing this down, it takes in what the other one has written.
        one.NoteUse("some1");
        one.Look();
        Assert.Equal(other.Entries.Select(e => e.File).Distinct().Order(), one.Entries.Select(e => e.File).Distinct().Order());
    }

    [Fact]
    public async Task Waits_for_another_program_that_writes_the_master_data()
    {
        var library = new ProductLibrary(Notes);
        var warned = new System.Collections.Concurrent.ConcurrentBag<string>();
        library.Warned += warned.Add;
        await library.AddOnly([Make(1)], TestContext.Current.CancellationToken);
        var master = Path.Combine(Notes, "knx_master.xml");
        // It looks like another one now, so its version is read again.
        File.SetLastWriteTimeUtc(master, DateTime.UtcNow.AddMinutes(-1));
        Task<LibraryNews> adding;
        // Nobody else may touch the file for a moment, as while Windows puts another one in its place.
        using (new FileStream(master, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            adding = library.AddOnly([Make(2)], TestContext.Current.CancellationToken);
            // Not with a task: when many tests run it may go on much later, and then the file would be held for longer than anybody waits.
            Thread.Sleep(300);
        }
        Assert.Empty((await adding).Failed);
        Assert.True(warned.IsEmpty, string.Join('\n', warned));
        Assert.NotNull(library.Master);
        Assert.Equal(2, library.Entries.Select(e => e.File).Distinct().Count());
    }

    [Fact]
    public async Task Says_what_cannot_be_read_also_the_second_time()
    {
        var good = Make(1);
        var broken = Path.Combine(_folder, "files", "broken.knxprod");
        File.WriteAllText(broken, "nothing");
        var library = new ProductLibrary(Notes);
        for (var i = 0; i < 2; i++)
        {
            var news = await library.AddOnly([Path.GetDirectoryName(good)!], TestContext.Current.CancellationToken);
            Assert.Equal((2, 1), (news.Files, news.Products));
            var (file, why) = Assert.Single(news.Failed);
            Assert.Equal(broken, file);
            Assert.NotEmpty(why);
        }
    }

    [Fact]
    public async Task Forgetting_and_reading_again_do_not_take_what_another_program_has_added()
    {
        var (one, two) = (new ProductLibrary(Notes), new ProductLibrary(Notes));
        await one.AddOnly([Make(1, "a")], TestContext.Current.CancellationToken);
        await two.AddOnly([Make(2, "b")], TestContext.Current.CancellationToken);
        await one.Refresh();
        Assert.Equal(2, one.Entries.Count);
        File.Delete(Path.Combine(_folder, "a", "some1.knxprod"));
        await two.Refresh();
        one.Look();
        Assert.Single(one.Entries);
        await one.Forget();
        two.Look();
        Assert.Empty(two.Places);
        Assert.Empty(two.Entries);
    }
}
