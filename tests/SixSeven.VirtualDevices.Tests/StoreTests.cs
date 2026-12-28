using SixSeven.Virtual;

namespace VirtualDevices.Tests;

/// <summary>What is loaded into the devices is kept in files.</summary>
public sealed class StoreTests : IDisposable
{
    private static readonly Guid Project = new("5b3a0d0e-9b52-4b38-8f0e-0d8f3a1c2b11");
    private readonly string _folder = Directory.CreateTempSubdirectory("devices-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static DeviceState State(int address) => new() { Address = (ushort)address, Keys = [0x01020304], Parts = [new(LoadState.Loaded, [1, 2], [3])] };

    [Fact]
    public void A_device_is_the_same_the_next_time_and_another_product_is_another_device()
    {
        using (var store = DeviceStore.Open(_folder, Project)!)
        {
            store.Write(4, "SW2", State(0x1101));
            store.Write(4, "SW2", State(0x1102));
            // It knows it at once.
            Assert.Equal(0x1102, store.Read(4, "SW2")!.Address);
        }
        using (var store = DeviceStore.Open(_folder, Project)!)
        {
            var state = store.Read(4, "SW2")!;
            Assert.Equal((0x1102, LoadState.Loaded, "0102", "03", 0x01020304u), (state.Address, state.Parts[0].State, Convert.ToHexString(state.Parts[0].Program), Convert.ToHexString(state.Parts[0].Data), state.Keys[0]));
            Assert.Null(store.Read(4, "SW4"));
            Assert.Null(store.Read(5, "SW2"));
        }
        // Another project has other devices.
        using (var store = DeviceStore.Open(_folder, Guid.NewGuid())!) Assert.Null(store.Read(4, "SW2"));
    }

    [Fact]
    public void Only_one_has_the_devices_of_a_project()
    {
        var store = DeviceStore.Open(_folder, Project)!;
        Assert.Null(DeviceStore.Open(_folder, Project));
        using (DeviceStore.Open(_folder, Guid.NewGuid())!) { }
        store.Dispose();
        // It is free at once, however often somebody comes and goes.
        for (var i = 0; i < 20; i++) using (DeviceStore.Open(_folder, Project)!) Assert.Null(DeviceStore.Open(_folder, Project));
    }

    [Fact]
    public void A_broken_file_is_told_and_does_no_harm()
    {
        using var store = DeviceStore.Open(_folder, Project)!;
        var said = new List<string>();
        store.Failed += said.Add;
        File.WriteAllText(Path.Combine(_folder, $"{Project}", "4.json"), "{ \"Order\": ");
        Assert.Null(store.Read(4, "SW2"));
        Assert.StartsWith("The state of a device cannot be read: ", Assert.Single(said));
    }

    // ------------------------------------------------------------ a project with a password

    private readonly List<string> _said = [];
    private string Own => Path.Combine(_folder, $"{Project}");
    private string Files => string.Join(" ", Directory.EnumerateFiles(Own).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    private DeviceStore With(string? password, byte[]? copy = null)
    {
        var store = DeviceStore.Open(_folder, Project, copy)!;
        store.Failed += _said.Add;
        store.UsePassword(password);
        return store;
    }

    [Fact]
    public void The_files_of_a_project_with_a_password_can_only_be_read_with_it()
    {
        using (var store = With("secret")) store.Write(4, "SW2", State(0x1101));
        Assert.Equal("4.sealed lock", Files);
        Assert.DoesNotContain("SW2", File.ReadAllText(Path.Combine(Own, "4.sealed")));
        // The project does not have to have a copy for that. One that ETS has exported again has none.
        byte[]? copy;
        using (var store = With("secret"))
        {
            Assert.Equal(0x1101, store.Read(4, "SW2")!.Address);
            copy = store.Pack([(4, "SW2")]);
        }
        using (var store = With(null)) Assert.Null(store.Read(4, "SW2"));
        Assert.Equal(["The state of a device is encrypted, and the project has no password."], _said);
        _said.Clear();
        using (var store = With("Secret")) Assert.Null(store.Read(4, "SW2"));
        Assert.Equal(["The state of a device cannot be decrypted with the project password."], _said);
        // With a copy in the project nothing is missing.
        using (var store = With("Secret", copy)) Assert.Equal(0x1101, store.Read(4, "SW2")!.Address);
        Assert.Single(_said);
    }

    [Fact]
    public void The_files_follow_the_password_of_the_project()
    {
        using (var store = With(null)) foreach (var id in new[] { 4, 5 }) store.Write(id, "SW2", State(0x1100 + id));
        // The program was stopped while it wrote one.
        File.WriteAllText(Path.Combine(Own, "4.json.new"), "{ \"Order\": \"SW2");
        using (With("first")) { }
        Assert.Equal("4.sealed 5.sealed lock", Files);
        using (var store = With("first"))
        {
            store.UsePassword("second");
            store.Write(4, "SW2", State(0x1102));
        }
        using (var store = With("second"))
        {
            Assert.Equal((0x1102, 0x1105), (store.Read(4, "SW2")!.Address, store.Read(5, "SW2")!.Address));
            store.UsePassword(null);
        }
        Assert.Equal("4.json 5.json lock", Files);
        using (var store = With(null)) Assert.Equal((0x1102, 0x1105), (store.Read(4, "SW2")!.Address, store.Read(5, "SW2")!.Address));
        Assert.Empty(_said);
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_told_and_stays()
    {
        using (var store = With(null)) foreach (var id in new[] { 4, 5 }) store.Write(id, "SW2", State(0x1100 + id));
        using (File.Open(Path.Combine(Own, "4.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        using (var store = With("secret")) Assert.Equal(0x1105, store.Read(5, "SW2")!.Address);
        Assert.StartsWith("The state of a device cannot be read: ", Assert.Single(_said));
        Assert.Equal("4.json 5.sealed lock", Files);
        using (var store = With("secret")) Assert.Equal(0x1104, store.Read(4, "SW2")!.Address);
        Assert.Equal("4.sealed 5.sealed lock", Files);
    }

    [Fact]
    public void The_newer_file_counts_when_the_other_one_could_not_be_deleted()
    {
        using (var store = With(null)) store.Write(4, "SW2", State(0x1101));
        var plain = Path.Combine(Own, "4.json");
        var old = File.ReadAllBytes(plain);
        using (var store = With("secret")) store.Write(4, "SW2", State(0x1102));
        File.WriteAllBytes(plain, old);
        using (var store = With("secret")) Assert.Equal(0x1102, store.Read(4, "SW2")!.Address);
        Assert.Equal("4.sealed lock", Files);
    }

    [Fact]
    public void Nothing_is_written_in_plain_when_an_unfinished_file_cannot_be_deleted()
    {
        using (var store = With("secret")) store.Write(4, "SW2", State(0x1101));
        // The program was stopped while it wrote, and a backup is reading that file now.
        var left = Path.Combine(Own, "4.sealed.new");
        File.WriteAllText(left, "x");
        using (File.Open(left, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var store = With("secret"))
        {
            Assert.Equal(0x1101, store.Read(4, "SW2")!.Address);
            store.Write(5, "SW2", State(0x1102));
        }
        Assert.DoesNotContain(".json", Files);
        Assert.Contains("5.sealed", Files);
        Assert.Empty(_said);
    }

    /// <summary>The password was changed while nobody had the app open, so nobody knows the old one any more.</summary>
    [Fact]
    public void A_file_with_another_password_stays_until_there_is_something_newer()
    {
        byte[]? copy;
        using (var store = With("first"))
        {
            foreach (var id in new[] { 4, 5 }) store.Write(id, "SW2", State(0x1100 + id));
            copy = store.Pack([(4, "SW2"), (5, "SW2")]);
            // The project was not saved after that.
            store.Write(4, "SW2", State(0x1201));
            store.Write(6, "SW2", State(0x1202));
        }
        using (var store = With("second", copy))
        {
            // The project has the same of this one.
            Assert.Equal(0x1105, store.Read(5, "SW2")!.Address);
            Assert.Empty(_said);
            Assert.Equal(0x1104, store.Read(4, "SW2")!.Address);
            Assert.Equal(["The state of a device cannot be decrypted with the project password. The older one in the project is used."], _said);
            Assert.Null(store.Read(6, "SW2"));
            Assert.Equal("The state of a device cannot be decrypted with the project password.", _said[1]);
            // It only gets another name, and nobody has loaded it.
            store.Write(6, "SW2", new() { Keys = [uint.MaxValue], Parts = [new(LoadState.Unloaded, [0], [])] });
        }
        _said.Clear();
        // Somebody has set the first one again.
        using (var store = With("first", copy))
        {
            Assert.Equal((0x1201, 0x1105, 0x1202), (store.Read(4, "SW2")!.Address, store.Read(5, "SW2")!.Address, store.Read(6, "SW2")!.Address));
            Assert.Empty(_said);
        }
        // Without any it is the same.
        using (var store = With(null, copy)) Assert.Equal((0x1104, 0x1105), (store.Read(4, "SW2")!.Address, store.Read(5, "SW2")!.Address));
        Assert.Equal(["The state of a device is encrypted, and the project has no password. The older one in the project is used."], _said);
        // What is loaded now counts.
        using (var store = With("second", copy)) store.Write(4, "SW2", State(0x1301));
        using (var store = With("second", copy)) Assert.Equal(0x1301, store.Read(4, "SW2")!.Address);
    }

    // ------------------------------------------------------------ the copy in the project

    private DeviceStore Open(string computer, byte[]? copy = null) => DeviceStore.Open(Path.Combine(_folder, computer), Project, copy)!;

    [Fact]
    public void A_copy_in_the_project_counts_when_it_is_newer()
    {
        byte[] first, second;
        using (var home = Open("home"))
        {
            // Nobody has loaded anything.
            Assert.Null(home.Pack([(4, "SW2")]));
            home.Write(4, "SW2", State(0x1101));
            first = home.Pack([(4, "SW2"), (5, "SW2")])!;
        }
        using (var work = Open("work", first))
        {
            Assert.Null(work.Read(5, "SW2"));
            Assert.Equal(0x1101, work.Read(4, "SW2")!.Address);
        }
        // It stays there when the project comes without a copy.
        using (var work = Open("work"))
        {
            Assert.Equal(0x1101, work.Read(4, "SW2")!.Address);
            work.Write(4, "SW2", State(0x1102));
            second = work.Pack([(4, "SW2")])!;
        }
        // The older one brings nothing back.
        using (var work = Open("work", first)) Assert.Equal(0x1102, work.Read(4, "SW2")!.Address);
        using (var home = Open("home", second)) Assert.Equal(0x1102, home.Read(4, "SW2")!.Address);
    }

    [Fact]
    public void A_copy_has_only_what_the_project_has_and_changes_only_with_the_devices()
    {
        using var home = Open("home");
        foreach (var id in new[] { 4, 5, 6 }) home.Write(id, "SW2", State(0x1100 + id));
        var copy = home.Pack([(4, "SW2"), (5, "SW4")])!;
        // Written once more as it was.
        home.Write(4, "SW2", State(0x1104));
        Assert.Equal(copy, home.Pack([(4, "SW2"), (5, "SW4")]));
        // Another product with the number of that device is another device.
        using var work = Open("work", home.Pack([(4, "SW2"), (6, "SW2")]));
        Assert.Null(work.Read(4, "SW4"));
        Assert.Null(work.Read(5, "SW2"));
        // Those that nobody has asked for yet are in the next copy too.
        using var last = DeviceStore.InMemory(work.Pack([(6, "SW2")]));
        Assert.Equal(0x1106, last.Read(6, "SW2")!.Address);
    }

    [Fact]
    public void Without_a_folder_it_is_kept_as_long_as_the_window_is_open()
    {
        using var store = DeviceStore.InMemory();
        store.Write(4, "SW2", State(0x1101));
        Assert.Equal(0x1101, store.Read(4, "SW2")!.Address);
        // A file is where the folder has to be.
        File.WriteAllText(Path.Combine(_folder, "file"), "");
        Assert.ThrowsAny<IOException>(() => DeviceStore.Open(Path.Combine(_folder, "file"), Project));
    }
}
