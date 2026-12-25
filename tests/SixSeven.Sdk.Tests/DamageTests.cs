using Knx.Ets.Sdk;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>The files of a session lie on a disk, and what lies there may be damaged. Whoever comes then has to hear what is missing.</summary>
public sealed class DamageTests : SeveralPeople
{
    private SessionStore Store(long most = 32 << 20) => new(At("disk")) { MostKept = most };

    private Someone Come(SessionStore store, string name) => new(Keep(SessionClient.Attach(store, "house", name, "console", _ => { })));

    /// <summary>Anna works alone in a session, and it does not run any more afterwards.</summary>
    /// <param name="saved">After how many steps she saves.</param>
    private void Work(SessionStore store, int steps, int saved = 0)
    {
        using var server = new SessionServer(store, "house");
        var model = Sample.Open();
        using var client = SessionClient.Begin(store, "house", model.File, "Anna", "window", _ => { });
        for (var n = 1; n <= steps; n++)
        {
            new Someone(client, model).Device(0).Name = $"Name {n}";
            client.Arrive(TimeSpan.FromSeconds(10));
            if (n == saved) client.Save(At("house.knxproj"));
        }
        client.Leave(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void What_a_damaged_log_has_lost_is_told()
    {
        var store = Store();
        Work(store, 5);
        var before = SessionDisk.Damage(store, 3);
        using (new SessionServer(store, "house"))
        {
            var b = Come(store, "Boris");
            b.Wait(() => b.Client.Missing != null);
            Assert.Equal("Name 3", b.Device(0).Name);
            Assert.StartsWith("What was done in the session house after ", b.Client.Missing);
            Assert.EndsWith(" is missing, because its log is damaged. The damaged log is kept as " + At("disk/house.damaged".Replace('/', Path.DirectorySeparatorChar)) + ".", b.Client.Missing);
            Assert.Equal(before, File.ReadAllBytes(At("disk/house.damaged")));
            b.Device(1).Name = "From Boris";
            var c = Come(store, "Clara");
            c.Wait(() => c.Client.Missing != null);
            Same(b, c);
            foreach (var s in new[] { b, c }) s.Client.Dispose();
        }
        // It was told, and the log is whole again.
        using (new SessionServer(store, "house"))
        {
            var d = Come(store, "Dora");
            Same(d);
            Assert.Null(d.Client.Missing);
            Assert.Equal(("Name 3", "From Boris"), (d.Device(0).Name, d.Device(1).Name));
            d.Client.End();
        }
        Assert.Empty(Directory.GetFiles(store.Folder));
    }

    /// <summary>The steps before the copy of the project are only kept for those who come back. When they are damaged, the copy still counts.</summary>
    [Fact]
    public void Work_goes_on_rightly_when_older_steps_are_damaged()
    {
        // The steps are too many for a new one to do them again, but not too many to be kept.
        var store = Store(6000);
        Work(store, 30, saved: 25);
        Assert.EndsWith(".1.log", SessionDisk.Log(store));
        Assert.Single(Directory.GetFiles(store.Folder, "*.2.project"));
        SessionDisk.Damage(store, 4);
        using (new SessionServer(store, "house"))
        {
            var b = Come(store, "Boris");
            b.Wait(() => b.Client.Missing != null);
            Assert.Equal("Name 25", b.Device(0).Name);
            // The file has the same.
            Assert.Equal(At("house.knxproj"), b.Client.FilePath);
            Assert.False(b.File.IsChanged);
            b.Device(1).Name = "From Boris";
            Same(b, Come(store, "Clara"));
        }
        using (new SessionServer(store, "house"))
        {
            var d = Come(store, "Dora");
            Same(d);
            Assert.Equal(("Name 25", "From Boris"), (d.Device(0).Name, d.Device(1).Name));
            Assert.True(d.File.IsChanged);
        }
    }

    [Fact]
    public void A_file_that_has_more_than_the_session_is_not_written_over()
    {
        var store = Store();
        Work(store, 5, saved: 4);
        SessionDisk.Damage(store, 1);
        using var server = new SessionServer(store, "house");
        var b = Come(store, "Boris");
        b.Wait(() => b.Client.Missing != null);
        Assert.EndsWith($" The project was saved after that, so {At("house.knxproj")} has more than the session.", b.Client.Missing);
        Assert.Equal("Name 1", b.Device(0).Name);
        Assert.Null(b.Client.FilePath);
        Assert.True(b.File.IsChanged);
        using var saved = KnxProject.Open(At("house.knxproj"));
        Assert.Equal("Name 4", new Someone(b.Client, new Model(saved)).Device(0).Name);
    }

    /// <summary>Who still has it keeps it.</summary>
    [Fact]
    public void Whoever_has_more_than_the_session_keeps_it()
    {
        var store = Store();
        var server = new SessionServer(store, "house");
        var model = Sample.Open();
        var a = new Someone(Keep(SessionClient.Begin(store, "house", model.File, "Anna", "window", _ => { })), model);
        for (var n = 1; n <= 5; n++) { a.Device(0).Name = $"Name {n}"; Same(a); }
        server.Dispose();
        SessionDisk.Damage(store, 2);
        using var next = new SessionServer(store, "house");
        a.Wait(() => !a.Client.IsOpen);
        Assert.Equal("The log of the session house was damaged, and the project here has more than the session now.", a.Heard[^1]);
        Assert.Equal("Name 5", a.Device(0).Name);
        Assert.True(a.File.IsChanged);
    }

    /// <summary>The computer may have been switched off in the middle of it. Nobody was told that the step had arrived, so nobody needs to hear that it has not.</summary>
    [Theory, InlineData(3), InlineData(60)]
    public void A_step_that_was_not_written_to_its_end_does_not_count(int missing)
    {
        var store = Store();
        Work(store, 3);
        var all = File.ReadAllBytes(SessionDisk.Log(store));
        var last = SessionDisk.PlaceOf(all, 2);
        File.WriteAllBytes(SessionDisk.Log(store), all[..Math.Max(all.Length - missing, last + 4)]);
        using var server = new SessionServer(store, "house");
        var b = Come(store, "Boris");
        Same(b);
        Assert.Equal("Name 2", b.Device(0).Name);
        Assert.Null(b.Client.Missing);
        Assert.Equal(last, new FileInfo(SessionDisk.Log(store)).Length);
        Assert.False(File.Exists(At("disk/house.damaged")));
    }
}
