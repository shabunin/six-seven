using System.Text;
using System.Text.Json;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>What a session keeps of a project with a password can only be read with it.</summary>
public sealed class SealedTests : SeveralPeople
{
    private const string Password = "one two three", First = "Heliotrope 77", Mark = "Quicksilver";

    private static Model Project(string? password)
    {
        var model = Sample.Open();
        model.File.Password = password;
        return model;
    }

    private Someone Attach(string name, string? password) => new(Keep(SessionClient.Attach(_store, "house", name, "window", _ => { }, password)));

    /// <summary>The files in the folder of the sessions in which something can be read.</summary>
    private IEnumerable<string> Files(string text) => Directory.GetFiles(_store.Folder)
        .Where(f => !f.EndsWith(".sock", StringComparison.Ordinal) && !f.EndsWith(".lock", StringComparison.Ordinal))
        .Where(f => SharedFile.Read(f).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0)
        .Select(f => Path.GetExtension(f));

    [Theory, InlineData(null), InlineData(Password)]
    public void Nothing_can_be_read_in_the_log(string? password)
    {
        var server = Serve();
        var (a, b) = (Begin(model: Project(password)), Attach("Boris", password));
        a.Device(0).Name = Mark;
        Same(a, b);
        Assert.Equal(password == null ? [".log"] : [], Files(Mark));
        server.Dispose();
        using var next = Serve();
        a.Device(1).Name = Mark + " too";
        Same(a, b, Attach("Clara", password));
        Assert.Equal(password == null ? [".log"] : [], Files(Mark));
        if (password != null) Assert.Empty(Files(password));
    }

    /// <summary>The others hear of a step when it is on the disk. Whoever changes the password has to wait for that too.</summary>
    [Fact]
    public void The_password_can_be_changed_while_a_slow_disk_writes()
    {
        Serve();
        var (a, b) = (Begin(model: Project(Password)), Attach("Boris", Password));
        Same(a, b);
        using var begun = new ManualResetEventSlim();
        var calls = 0;
        // The first time the session takes the step, and the second time it writes it out.
        _store.Writing = () => { if (Interlocked.Increment(ref calls) == 2) { begun.Set(); Thread.Sleep(1000); } };
        b.Device(1).Name = Mark;
        Assert.True(begun.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        a.File.Password = null;
        Same(a, b);
        Assert.Equal((null, null, Mark), (a.File.Password, b.File.Password, a.Device(1).Name));
    }

    [Theory, InlineData(null, "new"), InlineData(Password, "new"), InlineData(Password, null)]
    public void Another_password_is_for_all(string? before, string? after)
    {
        var server = Serve();
        var (a, b) = (Begin(model: Project(before)), Attach("Boris", before));
        a.Device(0).Name = Mark;
        Same(a, b);
        // Both work while it is changed.
        b.Device(1).Name = Mark + " of Boris";
        a.File.Password = after;
        b.Device(1).Description = Mark + " once more";
        Same(a, b);
        Assert.Equal((after, after), (a.File.Password, b.File.Password));
        Assert.Equal((Mark + " of Boris", Mark + " once more"), (a.Device(1).Name, a.Device(1).Description));
        if (after != null)
        {
            // Nothing is left of what could be read before.
            Assert.Empty(Files(Mark));
            Assert.True(Assert.Throws<PasswordException>(() => Attach("Clara", "another")).IsWrong);
        }
        Same(a, b, Attach("Clara", after));
        // It holds after the process has gone, too.
        server.Dispose();
        using var next = Serve();
        b.File.History.Undo();
        Same(a, b, Attach("Daria", after));
        Assert.Equal("", a.Device(1).Description);
        Assert.Equal(after == null ? [".log"] : [], Files(Mark));
        // What is saved has it.
        var path = Path.Combine(_folder, "house.knxproj");
        b.Client.Save(path);
        if (after != null) Assert.Throws<PasswordException>(() => KnxProject.Open(path));
        KnxProject.Open(path, after).Dispose();
    }

    /// <summary>
    /// A project gets its first password in a session. Nothing was sealed before, so the log could only have it in a way
    /// that anybody can read. The session tells it to those who are there, and keeps it nowhere.
    /// </summary>
    [Fact]
    public void The_first_password_is_in_no_file()
    {
        var server = Serve();
        var (a, b) = (Begin(model: Project(null)), Attach("Boris", null));
        a.Device(0).Name = Mark;
        Same(a, b);
        // Both work while it is given.
        b.Device(1).Name = Mark + " of Boris";
        a.File.Password = First;
        b.Device(1).Description = Mark + " once more";
        Same(a, b);
        Assert.Equal((First, First), (a.File.Password, b.File.Password));
        Assert.Equal((Mark + " of Boris", Mark + " once more"), (a.Device(1).Name, a.Device(1).Description));
        Assert.Empty(Files(Mark));
        Assert.Empty(Files(First));
        // It holds after the process has gone, too.
        server.Dispose();
        using var next = Serve();
        a.Device(0).Description = "After it";
        Same(a, b, Attach("Clara", First));
        Assert.Empty(Files(First));
    }

    /// <summary>What a program keeps beside the project has to have the password that the file is opened with the next time.</summary>
    [Fact]
    public void All_know_which_password_the_file_has()
    {
        Serve();
        var path = At("house.knxproj");
        var (a, b) = (Begin(model: Project(Password)), Attach("Boris", Password));
        Same(a, b);
        a.Client.Save(path);
        b.Wait(() => b.Heard.Contains("Anna saved house.knxproj"));
        Assert.Equal((false, false), (a.File.IsChanged, b.File.IsChanged));
        a.File.Password = "new";
        Same(a, b);
        // Nobody has saved it yet, and that is so for both.
        Assert.Equal((Password, Password), (a.File.SavedPassword, b.File.SavedPassword));
        Assert.Equal((true, true), (a.File.IsChanged, b.File.IsChanged));
        var told = new List<string?>();
        a.File.Saved += () => told.Add(a.File.SavedPassword);
        b.File.Saved += () => told.Add(b.File.SavedPassword);
        // Anna goes on working before she hears of it.
        b.Client.Save(path);
        a.Device(0).Name = Mark;
        a.Wait(() => told.Count == 2);
        Assert.Equal(["new", "new"], told);
        Assert.True(a.File.IsChanged);
    }

    [Fact]
    public void Whoever_comes_sees_that_the_file_has_no_password_yet()
    {
        Serve();
        var path = At("house.knxproj");
        var a = Begin(model: Project(null));
        a.Client.Save(path);
        a.File.Password = Password;
        var b = Attach("Boris", Password);
        Assert.Equal((Password, null), (b.File.Password, b.File.SavedPassword));
        Same(a, b);
        a.Client.Save(path);
        b.Wait(() => b.Heard.Contains("Anna saved house.knxproj"));
        Assert.Equal((Password, Password), (b.File.SavedPassword, Attach("Clara", Password).File.SavedPassword));
    }

    /// <summary>
    /// Somebody was away when the project got its first password. The session has not kept it, so it cannot tell it to
    /// them. They hear that there is one now, and come in again with it.
    /// </summary>
    [Fact]
    public void Who_was_away_has_to_know_the_first_password()
    {
        using var server = Serve();
        var (a, b) = (Begin(model: Project(null)), Attach("Boris", null));
        Same(a, b);
        b.Client.Cut();
        b.Device(1).Name = "From Boris";
        a.File.Password = First;
        a.Device(0).Description = "After it";
        b.Wait(() => !b.Client.IsOpen);
        Assert.Equal("The project of session house is now protected by a password. Attach again and enter it.", b.Heard[^1]);
        Assert.Empty(Files(First));
        Same(a, Attach("Boris", First));
    }

    /// <summary>Somebody was away when the password was changed, and knows only the old one.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Who_was_away_hears_of_the_other_password(bool isLate)
    {
        using var server = Serve();
        var (a, b) = (Begin(model: Project(Password)), Attach("Boris", Password));
        Same(a, b);
        b.Client.Cut();
        b.Device(1).Name = "From Boris";
        if (isLate) { a.Device(0).Name = Mark; a.Client.Arrive(); }
        a.File.Password = "new";
        a.Device(0).Description = "After it";
        if (!isLate)
        {
            Same(a, b);
            Assert.Equal(("new", "From Boris", "After it"), (b.File.Password, a.Device(1).Name, b.Device(0).Description));
            return;
        }
        // What was done before it is not there any more, and nobody else shall read it.
        b.Wait(() => !b.Client.IsOpen);
        Assert.Equal("Session house no longer has the steps made in the meantime.", b.Heard[^1]);
        Same(a, Attach("Boris", "new"));
    }

    [Fact]
    public void The_password_stays_when_the_session_cannot_be_reached()
    {
        var server = Serve();
        var a = Begin(model: Project(Password));
        server.Dispose();
        a.Wait(() => a.Client.Away < DateTime.Now.AddSeconds(-2));
        Assert.Contains("is unavailable", Assert.Throws<IOException>(() => a.File.Password = "new").Message, StringComparison.Ordinal);
        Assert.Equal(Password, a.File.Password);
        using var next = Serve();
        Same(a, Attach("Boris", Password));
        a.File.Password = "new";
        Same(a, Attach("Clara", "new"));
    }

    /// <summary>Two choose another one at the same moment. The last one counts, for both.</summary>
    [Theory, InlineData(null), InlineData(Password)]
    public void Two_change_it_at_once(string? before)
    {
        using var server = Serve();
        var (a, b) = (Begin(model: Project(before)), Attach("Boris", before));
        Same(a, b);
        a.File.Password = "from Anna";
        b.File.Password = "from Boris";
        Same(a, b);
        Assert.Equal(("from Boris", "from Boris"), (a.File.Password, b.File.Password));
        // Neither of the two can be read anywhere, also when there was none before.
        Assert.Empty(Files("from Anna").Concat(Files("from Boris")));
        a.Device(0).Name = "After it";
        Same(a, b, Attach("Clara", "from Boris"));
    }

    /// <summary>A program in the session that says what the one here would never say.</summary>
    private sealed class Odd : IDisposable
    {
        private readonly Core.Sessions.Line _line;

        public Odd(SessionStore store, bool hasPassword)
        {
            _line = store.Connect("house")!;
            _line.Send(Message.Of(Say.Attach, w => { w.Write(Message.Version); w.Write("Odd"); w.Write("console"); w.Write(hasPassword); w.WriteOptional(null); }));
        }

        /// <summary>Hands in a step of some kind, as the first one of the session.</summary>
        /// <returns>Why the session wants to hear nothing more of this one. Null when it takes the step.</returns>
        public async Task<string?> Submit(EntryKind kind, byte[] data)
        {
            _line.Send(Message.Of(Say.Submit, w =>
            {
                w.Write(1);
                w.Write(0L);
                w.Write(1);
                w.Write((byte)kind);
                w.WriteData(data);
            }));
            while (true)
            {
                var m = await _line.Read().WaitAsync(TimeSpan.FromSeconds(10)) ?? throw new IOException("The line is broken.");
                if (m.Kind == Say.Done) return null;
                if (m.Kind != Say.No) continue;
                using var r = m.Open();
                return r.ReadString();
            }
        }

        public void Dispose() => _line.Dispose();
    }

    /// <summary>
    /// What a step is, the session says, and not whoever hands it in. With a password every step is sealed, and without one none
    /// is: else the others could not read it, or anybody could. Another password comes its own way, where it is looked at who may give one.
    /// </summary>
    [Theory]
    [InlineData(null, (byte)EntryKind.Sealed)] [InlineData(null, (byte)EntryKind.Lock)] [InlineData(null, (byte)9)]
    [InlineData(Password, (byte)EntryKind.Step)] [InlineData(Password, (byte)EntryKind.Lock)]
    public async Task A_step_of_another_kind_is_not_taken(string? password, byte kind)
    {
        using var server = Serve();
        var a = Begin(model: Project(password));
        using var odd = new Odd(_store, password != null);
        // As a step of its own kind it would give the project another password.
        var data = (EntryKind)kind == EntryKind.Lock ? Message.Of(Say.Lock, w => { w.WriteOptional(SessionSeal.NewSalt()); w.WriteOptional("stolen"); }).Data : new Batch(Mark, []).ToBytes();
        Assert.Contains("does not accept a step", await odd.Submit((EntryKind)kind, data) ?? "The session has taken it.");
        // Nothing of it is kept, and the others go on as before.
        a.Device(0).Name = "After it";
        Assert.True(a.Client.Arrive());
        Assert.Equal((true, password, "Anna"), (a.Client.IsOpen, a.File.Password, string.Join(" ", a.Client.Steps.Select(s => s.By))));
        Assert.Empty(Files(Mark));
        Assert.Empty(Files("stolen"));
        Same(a, Attach("Boris", password));
    }

    /// <summary>An older version of the program did not seal anything. The first who knows the password does it.</summary>
    [Fact]
    public void An_older_log_is_sealed()
    {
        var model = Project(Password);
        Directory.CreateDirectory(_store.Folder);
        string Old(string kind) => Path.Combine(_store.Folder, "house." + kind);
        using (var project = File.Create(Old("1.project"))) model.File.Archive.Save(project, System.IO.Compression.CompressionLevel.Fastest);
        using (var log = new BinaryWriter(File.Create(Old("1.log"))))
        {
            var feed = new ChangeFeed(model.File);
            feed.Changed += (batch, _) => { var data = batch.ToBytes(); log.Write("Anna"); log.Write(data.Length); log.Write(data); };
            model.Project.DefaultInstallation.AllDevices.OfType<Device>().First().Name = Mark;
            feed.Stop();
        }
        File.WriteAllText(Old("json"), JsonSerializer.Serialize(new { Project = "My house", Path = (string?)null, IsChanged = true, Started = DateTime.Now, Part = 1 }));
        Assert.Equal([".log"], Files(Mark));

        using var server = Serve();
        var later = new Queue<Action>();
        var a = new Someone(Keep(SessionClient.Attach(_store, "house", "Anna", "window", later.Enqueue, Password)));
        Assert.Equal(Mark, a.Device(0).Name);
        while (later.TryDequeue(out var next)) next();
        // The password is not what the new log begins with.
        Assert.Empty(Files(Password));
        Assert.Empty(Files(Mark));
        a.Device(1).Name = Mark;
        Same(a, Attach("Boris", Password));
        Assert.Empty(Files(Password));
        Assert.Empty(Files(Mark));
    }
}
