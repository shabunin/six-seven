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
