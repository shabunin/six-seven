using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Virtual;
using VirtualDevices;

namespace SixSeven.TryDevices;

/// <summary>Puts the devices of a project on a virtual line, and shows what happens there.</summary>
internal static class Program
{
    private const string Usage = """
        TryDevices <project.knxproj> [--port 3671] [--open]

        --open   lets other computers in the network come too

        list                    the devices with their numbers, and what can be seen of them
        prog 2                  presses the programming button of device 2
        press 2 1 up|down [2.5] presses a button of the device: which one, on which side, and for how many seconds
        set 2 7 01              gives a group object of the device a value, as if it was measured
        pace 10                 makes lamps and blinds so many times faster
        quit
        """;

    private static int Main(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        if (args.Length == 0 || args[0].StartsWith('-')) { Console.WriteLine(Usage); return 1; }
        using var clock = new LiveClock();
        clock.Failed += e => Console.WriteLine($"! {e}");
        var line = new VirtualLine(clock);
        var model = new Model(KnxProject.Open(args[0]));
        var project = new ProjectDevices();
        foreach (var d in model.Project.Installations.Cast<Installation>().SelectMany(i => i.AllDevices.Cast<Device>()))
            if (project.Read(d) is { } info) Show(new VirtualDevice(line, info));
            else Console.WriteLine($"{d.IndividualAddressString} {d.Name} is of a kind that cannot be here.");
        line.Said += (f, isHeard) => Console.WriteLine($"{clock.Now:mm\\:ss\\.fff} {f}{(isHeard || !f.IsGroup ? "" : "  (nobody)")}");
        // Those who come over the network get the last addresses of the line that the first device is on.
        var used = line.Devices.Select(d => d.Info.Address).ToHashSet();
        var where = line.Devices.Select(d => d.Info.Address & 0xFF00).FirstOrDefault(0x1100);
        using var door = new IpInterface(line, [.. Enumerable.Range(0, 256).Select(i => (ushort)(where | 255 - i)).Where(a => !used.Contains(a)).Take(4)],
            args.Contains("--open"), int.Parse(Option("--port") ?? $"{IpInterface.UsualPort}")) { Name = "Virtual devices" };
        Console.WriteLine($"{line.Devices.Count()} devices. The way to them is KNXnet/IP, 127.0.0.1:{door.Port}{(door.IsFound ? "" : ". Programs do not find it by searching, because that is not the usual port: type it")}.");
        while (Console.ReadLine() is { } said && said.Trim() != "quit")
            if (said.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } words) clock.Post(() => Do(line, words));
        return 0;
    }

    private static void Show(VirtualDevice d)
    {
        var known = new HashSet<Thing>();
        d.Changed += _ =>
        {
            Console.WriteLine($"  {d}: {(d.IsProgramming ? "in programming mode" : d.IsRunning ? $"runs with {d.Objects.Count()} group objects" : "is not loaded")}");
            foreach (var t in d.Things.Where(known.Add)) t.Changed += _ => Console.WriteLine($"  {d}: {t}");
        };
    }

    private static void Do(VirtualLine line, string[] words)
    {
        // The number of a device stays the same, and all else can become another one.
        VirtualDevice Device() => line.Devices.ElementAtOrDefault(words.Length > 1 ? int.Parse(words[1]) - 1 : -1) ?? throw new ArgumentException("There is no such device.");
        try
        {
            switch (words[0])
            {
                case "list":
                    foreach (var (d, i) in line.Devices.Select((d, i) => (d, i)))
                    {
                        Console.WriteLine($"{i + 1}: {(d.Address == VirtualDevice.NoAddress ? "no address" : Address.Individual(d.Address))}, {d.Info.Name}{(d.IsProgramming ? ", in programming mode" : "")}{(d.IsRunning ? "" : ", not loaded")}");
                        foreach (var t in d.Things) Console.WriteLine($"    {t.GetType().Name} {t}");
                    }
                    break;
                case "prog": Device().PressProgrammingButton(); break;
                case "press" when words.Length > 3:
                    var button = Device().Things.OfType<Button>().ElementAt(int.Parse(words[2]) - 1);
                    button.Press(words[3] == "up");
                    line.Clock.After(TimeSpan.FromSeconds(words.Length > 4 ? double.Parse(words[4], System.Globalization.CultureInfo.InvariantCulture) : 0.1), button.Release);
                    break;
                case "set" when words.Length > 3: Device().Objects.First(o => o.Number == int.Parse(words[2])).Send(Convert.FromHexString(words[3])); break;
                case "pace" when words.Length > 1: line.Pace = double.Parse(words[1], System.Globalization.CultureInfo.InvariantCulture); break;
                default: Console.WriteLine(Usage); break;
            }
        }
        catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException) { Console.WriteLine($"! {e.Message}"); }
    }
}
