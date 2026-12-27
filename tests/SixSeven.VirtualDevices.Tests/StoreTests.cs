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

    [Fact]
    public void Of_a_project_with_a_password_nothing_is_written_beside_it()
    {
        // It was used before it had one.
        using (var store = DeviceStore.Open(_folder, Project)!) store.Write(4, "SW2", State(0x1101));
        byte[]? saved;
        using (var store = DeviceStore.Open(_folder, Project, isSecret: true)!)
        {
            store.Write(6, "SW2", State(0x1102));
            Assert.Equal((0x1101, 0x1102), (store.Read(4, "SW2")!.Address, store.Read(6, "SW2")!.Address));
            Assert.Null(DeviceStore.Open(_folder, Project, isSecret: true));
            saved = store.Pack([(4, "SW2"), (6, "SW2")]);
        }
        Assert.Equal("lock", string.Join(" ", Directory.EnumerateFiles(Path.Combine(_folder, $"{Project}")).Select(Path.GetFileName)));
        // Only the project has them now.
        using var next = DeviceStore.Open(_folder, Project, saved, isSecret: true)!;
        Assert.Equal((0x1101, 0x1102), (next.Read(4, "SW2")!.Address, next.Read(6, "SW2")!.Address));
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
