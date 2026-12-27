using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace SixSeven.Bus;

/// <summary>An interface that is plugged into this computer.</summary>
public sealed record UsbInterface(string Path, string Name, ushort Vendor, ushort Product)
{
    /// <summary>All that are plugged in now.</summary>
    public static IReadOnlyList<UsbInterface> All()
    {
        try { return OperatingSystem.IsWindows() ? WindowsHid.All() : OperatingSystem.IsLinux() ? LinuxHid.All() : OperatingSystem.IsMacOS() ? MacHid.All() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}

/// <summary>Reports of 64 bytes to a device and back.</summary>
internal interface IReports : IDisposable
{
    ValueTask Write(byte[] report, CancellationToken cancel);
    /// <returns>The length, 0 at the end.</returns>
    ValueTask<int> Read(byte[] report, CancellationToken cancel);
}

/// <summary>An interface at USB, as KNX 09_03 describes it: messages in reports of 64 bytes.</summary>
public sealed class UsbLink : ConfirmingLink
{
    private const byte Tunnel = 1, Access = 0x0F, Emi2 = 2, Cemi = 3;
    private const byte PropertyRead = 0xFC, PropertyReadDone = 0xFB, PropertyWrite = 0xF6, PropertyWriteDone = 0xF5, Identify = 0xA7, Identified = 0xA8, Reset = 0xF1, ResetDone = 0xF0;
    private readonly IReports _reports;
    private readonly CancellationTokenSource _over = new();
    private readonly SemaphoreSlim _writing = new(1);
    private readonly Joiner _joiner = new();
    private byte _emi = Cemi;
    private byte? _modeBefore;
    // It has no bus for a moment, and that is no news.
    private volatile bool _isStarting;
    private (Func<byte, byte, byte[], bool> Is, TaskCompletionSource<byte[]> Answer)? _asked;
    private Task _listening = Task.CompletedTask;

    internal UsbLink(IReports reports) => _reports = reports;

    /// <summary>Active EMI protocol on this USB interface ("cEMI" or "EMI2").</summary>
    public string Emi => _emi == Cemi ? "cEMI" : "EMI2";
    /// <summary>The 6-byte KNX serial number of the USB interface itself (when reported over cEMI).</summary>
    public byte[] Serial { get; private set; } = [];
    /// <summary>The KNX manufacturer ID of the USB interface itself (when reported over cEMI).</summary>
    public ushort Manufacturer { get; private set; }

    public static Task<UsbLink> Open(UsbInterface at, CancellationToken cancel = default) => Open(at, isBusMonitor: false, cancel);

    public static async Task<UsbLink> Open(UsbInterface at, bool isBusMonitor, CancellationToken cancel = default)
    {
        IReports reports;
        try { reports = OperatingSystem.IsWindows() ? new WindowsHid(at.Path) : OperatingSystem.IsLinux() ? new LinuxHid(at.Path) : OperatingSystem.IsMacOS() ? new MacHid(at.Path) : throw new BusException("Interfaces at USB do not work on this system yet.") { IsNoBus = true }; }
        catch (Exception e) when (e is IOException and not BusException or UnauthorizedAccessException)
        {
            throw new BusException(OperatingSystem.IsLinux() && e is UnauthorizedAccessException ? $"{at.Name} may not be opened: the system has to allow it ({at.Path})." : $"{at.Name} cannot be opened: {e.Message}", e) { IsNoBus = true };
        }
        var link = new UsbLink(reports) { Name = at.Name };
        try { await link.Begin(isBusMonitor, cancel); return link; }
        catch { await link.DisposeAsync(); throw; }
    }

    /// <summary>Finds out which messages it knows, and has it pass on telegrams.</summary>
    internal Task Begin(CancellationToken cancel) => Begin(isBusMonitor: false, cancel);

    internal async Task Begin(bool isBusMonitor, CancellationToken cancel)
    {
        _listening = Task.Run(Listen, CancellationToken.None);
        byte[]? known = null;
        // The first question may stay without an answer after it was opened.
        for (var i = 0; i < 3 && known == null; i++) known = await Feature(1, cancel);
        if (known is not { Length: >= 2 }) throw new BusException($"{Name} does not answer: it may be in use by another program.") { IsNoBus = true };
        _emi = (known[1] & 4) != 0 ? Cemi : (known[1] & 2) != 0 ? Emi2 : throw new BusException($"{Name} is too old: it knows EMI1 only.") { IsNoBus = true };
        await Write(Access, 3, [5, _emi], cancel);
        if (!await HasBus(cancel)) throw NoBus();
        if (_emi == Emi2)
        {
            if (isBusMonitor) throw new BusException($"{Name} has no bus monitor that this program can use: it knows EMI2 only.") { IsNoBus = true };
            await Write(Tunnel, Emi2, [0xA9, 0, 0x18, 0x34, 0x56, 0x78, 0x0A], cancel);
            if (await Ask(Tunnel, Emi2, [Identify], (p, _, b) => p == Tunnel && b is [Identified, _, _, ..], 1000, cancel) is { } own) Address = BinaryPrimitives.ReadUInt16BigEndian(own.AsSpan(1));
            return;
        }
        // Read local interface metadata (cEMI Device Object 0) before switching comm mode.
        if (await Property(0, 57, cancel) is [var line, ..] && await Property(0, 58, cancel) is [var device, ..]) Address = (ushort)(line << 8 | device);
        if (await Property(0, 56, cancel) is [var high, var low]) MaxApdu = Math.Clamp(high << 8 | low, 15, 254);
        if (await Property(0, 11, cancel) is { Length: 6 } serial) Serial = serial;
        if (await Property(0, 12, cancel) is [var mHi, var mLo]) Manufacturer = (ushort)(mHi << 8 | mLo);
        if (await Property(0, 70, cancel) is { Length: 2 or 6 } domain) DomainAddress = domain;
        // Set cEMI server communication mode (Object 8, PID 52): 0 = Data Link Layer, 1 = Busmonitor.
        var wantedMode = (byte)(isBusMonitor ? 1 : 0);
        var isSet = true;
        if (await Property(8, 52, cancel) is [var currentMode, ..] && currentMode != wantedMode)
        {
            _modeBefore = currentMode;
            isSet = await SetMode(wantedMode, cancel) != null;
            // Another program has left it so.
            if (currentMode == 1 && !await StartAgain(cancel)) throw NoBus();
        }
        else if (isBusMonitor)
        {
            _modeBefore = 0;
            isSet = await SetMode(1, cancel) != null;
        }
        // It would go on in silence, and look like a bus where nothing happens.
        if (isBusMonitor && !isSet) throw new BusException($"{Name} has no bus monitor.") { IsNoBus = true };
        IsBusMonitor = isBusMonitor;
    }

    /// <summary>Changes the local individual address of this cEMI USB interface (Object 0, PIDs 57 &amp; 58).</summary>
    public async Task SetLocalAddress(ushort address, CancellationToken cancel = default)
    {
        if (_emi != Cemi) throw new BusException($"{Name} does not support changing the local address over EMI2.");
        var sub = await WriteProperty(0, 57, [(byte)(address >> 8)], cancel);
        var dev = await WriteProperty(0, 58, [(byte)address], cancel);
        if (sub == null || dev == null) throw new BusException($"{Name} refused the new local address {KnxAddress.Individual(address)}.");
        Address = address;
    }

    private Task<byte[]?> SetMode(byte mode, CancellationToken cancel) => WriteProperty(8, 52, [mode], cancel);

    private BusException NoBus() => new($"{Name} has no connection to the bus.") { IsNoBus = true };
    private async Task<bool> HasBus(CancellationToken cancel) => await Feature(3, cancel) is not [0, ..];

    /// <summary>
    /// Has the interface start again after the bus monitor. A real one has lost the first telegram that came after it, however long that
    /// took, and that may be the answer of a device.
    /// </summary>
    /// <returns>False when it has no bus after that.</returns>
    private async Task<bool> StartAgain(CancellationToken cancel)
    {
        _isStarting = true;
        try
        {
            // One that does not know this goes on as it is.
            if (await Ask(Tunnel, Cemi, [Reset], (p, _, b) => p == Tunnel && b is [ResetDone, ..], 1000, cancel) == null) return true;
            // It takes half a second.
            for (var i = 0; i < 40; i++)
            {
                if (await HasBus(cancel)) return true;
                await Task.Delay(50, cancel);
            }
            return false;
        }
        finally { _isStarting = false; }
    }

    private async Task<byte[]?> WriteProperty(byte type, byte id, byte[] data, CancellationToken cancel) =>
        await Ask(Tunnel, Cemi, [PropertyWrite, 0, type, 1, id, 0x10, 1, .. data], (p, _, b) => p == Tunnel && b.Length >= 7 && b[0] == PropertyWriteDone && b[2] == type && b[4] == id, 1000, cancel) is { } b && b[5] >> 4 != 0 ? b[7..] : null;

    private async Task<byte[]?> Property(byte type, byte id, CancellationToken cancel) =>
        await Ask(Tunnel, Cemi, [PropertyRead, 0, type, 1, id, 0x10, 1], (p, _, b) => p == Tunnel && b.Length >= 7 && b[0] == PropertyReadDone && b[2] == type && b[4] == id, 1000, cancel) is { } b && b[5] >> 4 != 0 ? b[7..] : null;

    private async Task<byte[]?> Feature(byte id, CancellationToken cancel) =>
        await Ask(Access, 1, [id], (p, s, b) => p == Access && s == 2 && b.Length > 0 && b[0] == id, 1000, cancel) is { } b ? b[1..] : null;

    private async Task<byte[]?> Ask(byte protocol, byte service, byte[] body, Func<byte, byte, byte[], bool> isAnswer, int ms, CancellationToken cancel)
    {
        var answer = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _asked = (isAnswer, answer);
        await Write(protocol, service, body, cancel);
        try { return await answer.Task.WaitAsync(TimeSpan.FromMilliseconds(ms), cancel); }
        catch (TimeoutException) { return null; }
        finally { _asked = null; }
    }

    private async Task Write(byte protocol, byte service, byte[] body, CancellationToken cancel)
    {
        await _writing.WaitAsync(cancel);
        try { foreach (var r in Split(protocol, service, body)) await _reports.Write(r, _over.Token); }
        catch (Exception e) when (e is IOException and not BusException or ObjectDisposedException or OperationCanceledException)
        {
            Fail(e.Message);
            throw new BusException($"{Name} does not answer any more: {e.Message}", e) { IsNoBus = true };
        }
        finally { _writing.Release(); }
    }

    protected override Task Hand(Telegram t, CancellationToken cancel)
    {
        var f = t.ToFrame(Telegram.Request);
        if (_emi == Cemi) return Write(Tunnel, Cemi, f, cancel);
        if (f[8] > 15) throw new BusException($"{Name} cannot send telegrams of this length.");
        // The older form has the length in another place, and fills in the source.
        return Write(Tunnel, Emi2, [f[0], (byte)(f[2] & 0x0F), 0, 0, f[6], f[7], (byte)(f[3] & 0xF0 | f[8]), .. f[9..]], cancel);
    }

    private void Fail(string why)
    {
        if (End(new($"The connection to {Name} is lost: {why}") { IsNoBus = true })) _over.Cancel();
    }

    private async Task Listen()
    {
        var report = new byte[64];
        try
        {
            while (await _reports.Read(report, _over.Token) is > 0 and var n)
            {
                if (_joiner.Add(report.AsSpan(0, n)) is not var (protocol, service, body)) continue;
                if (_asked is { } q && q.Is(protocol, service, body)) q.Answer.TrySetResult(body);
                else if (protocol == Access && service == 4 && body is [3, 0, ..]) { if (!_isStarting) { Fail("the bus was unplugged."); return; } }
                else if (protocol == Tunnel && _emi == Cemi) Take(body);
                else if (protocol == Tunnel && body.Length >= 8 && body[0] is Telegram.Indication or Telegram.Confirmation or Telegram.Request)
                    Take([body[0], 0, body[1], (byte)(body[6] & 0xF0), body[2], body[3], body[4], body[5], (byte)(body[6] & 15), .. body[7..]]);
            }
            Fail("it was unplugged.");
        }
        catch (OperationCanceledException) { }
        // However the listening ends, the link is lost and says so. One that hears nothing more and seems to live is worse than none.
        catch (Exception e) when (e is not OutOfMemoryException) { Fail(e.Message); }
    }

    public override async ValueTask DisposeAsync()
    {
        if (!IsLost)
            try
            {
                if (_emi == Emi2) await Write(Tunnel, Emi2, [0xA9, 0x1E, 0x12, 0x34, 0x56, 0x78, 0x9A], default);
                else if (IsBusMonitor)
                {
                    await StartAgain(default);
                    await SetMode(_modeBefore is 1 or null ? (byte)0 : _modeBefore.Value, default);
                }
                else if (_modeBefore is { } mode) await SetMode(mode, default);
            }
            catch (BusException) { }
        End(null);
        _over.Cancel();
        await _listening;
        _reports.Dispose();
    }

    // ------------------------------------------------------------ reports

    internal static IEnumerable<byte[]> Split(byte protocol, byte service, byte[] body)
    {
        byte[] all = [0, 8, (byte)(body.Length >> 8), (byte)body.Length, protocol, service, 0, 0, .. body];
        const int Most = 61;
        for (var (at, n) = (0, 1); at < all.Length; at += Most, n++)
        {
            var part = all.AsSpan(at, Math.Min(Most, all.Length - at));
            var kind = (at == 0 ? 1 : 0) | (at + part.Length == all.Length ? 2 : 0);
            var r = new byte[64];
            (r[0], r[1], r[2]) = (1, (byte)(n << 4 | (kind == 3 ? 3 : kind | 4)), (byte)part.Length);
            part.CopyTo(r.AsSpan(3));
            yield return r;
        }
    }

    internal sealed class Joiner
    {
        private readonly List<byte> _all = [];
        private int _last;

        public (byte Protocol, byte Service, byte[] Body)? Add(ReadOnlySpan<byte> r)
        {
            if (r.Length < 3 || r[0] != 1 || r[2] > r.Length - 3) return null;
            var (n, kind) = (r[1] >> 4, r[1] & 15);
            if ((kind & 1) != 0) _all.Clear();
            else if (_all.Count == 0 || n != _last + 1) { _all.Clear(); return null; }
            _last = n;
            _all.AddRange(r.Slice(3, r[2]));
            if ((kind & 2) == 0) return null;
            var a = _all.ToArray();
            _all.Clear();
            if (a.Length < 8 || a[0] != 0 || a[1] < 8) return null;
            var length = a[2] << 8 | a[3];
            return a.Length < a[1] + length ? null : (a[4], a[5], a[a[1]..(a[1] + length)]);
        }
    }
}

/// <summary>Such devices on Linux, which has a file for each.</summary>
[SupportedOSPlatform("linux")]
internal sealed partial class LinuxHid : IReports
{
    private readonly SafeFileHandle _file;

    public LinuxHid(string path) => _file = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

    public static IReadOnlyList<UsbInterface> All()
    {
        const string root = "/sys/class/hidraw";
        if (!Directory.Exists(root)) return [];
        var all = new List<UsbInterface>();
        foreach (var dir in Directory.EnumerateFileSystemEntries(root).Order())
        {
            Dictionary<string, string> lines;
            byte[] about;
            try
            {
                lines = File.ReadAllLines(Path.Combine(dir, "device", "uevent")).Select(l => l.Split('=', 2)).Where(l => l.Length == 2).ToDictionary(l => l[0], l => l[1]);
                about = ReadToEnd(Path.Combine(dir, "device", "report_descriptor"));
            }
            // One device that cannot be read, or that has just gone, does not hide the others.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var name = lines.GetValueOrDefault("HID_NAME", "");
            // HID_ID is the kind of bus, the vendor and the product.
            var id = lines.GetValueOrDefault("HID_ID", "").Split(':');
            if (id.Length != 3 || !IsKnx(about, name)) continue;
            all.Add(new($"/dev/{Path.GetFileName(dir)}", name, (ushort)uint.Parse(id[1], NumberStyles.HexNumber), (ushort)uint.Parse(id[2], NumberStyles.HexNumber)));
        }
        return all;
    }

    /// <summary>
    /// A file of /sys says that it has 4096 bytes and has fewer, so File.ReadAllBytes stops with an error there:
    /// it is read until it ends.
    /// </summary>
    private static byte[] ReadToEnd(string path)
    {
        using var file = File.OpenRead(path);
        using var all = new MemoryStream();
        file.CopyTo(all);
        return all.ToArray();
    }

    /// <summary>Interfaces say that they are for something of their own kind, FFA0.</summary>
    private static bool IsKnx(ReadOnlySpan<byte> about, string name) => about.StartsWith<byte>([0x06, 0xA0, 0xFF]) || name.Contains("KNX", StringComparison.OrdinalIgnoreCase) || name.Contains("EIB", StringComparison.OrdinalIgnoreCase);

    public ValueTask Write(byte[] report, CancellationToken cancel) { RandomAccess.Write(_file, report, 0); return default; }

    public async ValueTask<int> Read(byte[] report, CancellationToken cancel)
    {
        // A read that has begun cannot be stopped, so it is begun only when there is something.
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            var ready = await Task.Run(() => { var p = new Poll { File = (int)_file.DangerousGetHandle(), Events = 1 }; return poll(ref p, 1, 200) > 0 ? p.Got : (short)0; }, cancel);
            if ((ready & 1) != 0) return RandomAccess.Read(_file, report, 0);
            if (ready != 0) return 0;
        }
    }

    public void Dispose() => _file.Dispose();

    [StructLayout(LayoutKind.Sequential)] private struct Poll { public int File; public short Events, Got; }
    [LibraryImport("libc", SetLastError = true)] private static partial int poll(ref Poll p, nuint count, int ms);
}

/// <summary>Such devices on Windows.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsHid : IReports
{
    private readonly FileStream _stream;

    public WindowsHid(string path)
    {
        var h = CreateFile(path, 0xC0000000, 3, 0, 3, 0x40000000, 0);
        if (h.IsInvalid) throw new IOException(Marshal.GetLastPInvokeErrorMessage());
        _stream = new(h, FileAccess.ReadWrite, 0, true);
    }

    public static unsafe IReadOnlyList<UsbInterface> All()
    {
        HidD_GetHidGuid(out var kind);
        var set = SetupDiGetClassDevs(kind, 0, 0, 0x12);
        if (set == -1) return [];
        var all = new List<UsbInterface>();
        try
        {
            var one = new Interface { Size = sizeof(Interface) };
            var caps = stackalloc ushort[64];
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, 0, kind, i, ref one); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, one, null, 0, out var size, 0);
                if (size == 0) continue;
                var detail = new byte[size];
                fixed (byte* d = detail)
                {
                    *(int*)d = sizeof(nint) == 8 ? 8 : 6;
                    if (!SetupDiGetDeviceInterfaceDetail(set, one, d, size, out _, 0)) continue;
                    var path = new string((char*)(d + 4));
                    // Without rights to read or write it can be asked what it is, even when someone else uses it.
                    using var h = CreateFile(path, 0, 3, 0, 3, 0, 0);
                    if (h.IsInvalid || !HidD_GetPreparsedData(h, out var about)) continue;
                    var isRead = HidP_GetCaps(about, caps) == 0x110000;
                    HidD_FreePreparsedData(about);
                    var ids = new Ids { Size = sizeof(Ids) };
                    if (!isRead || !HidD_GetAttributes(h, ref ids)) continue;
                    var name = $"{Text(h, true)} {Text(h, false)}".Trim();
                    // Usage, usage page, then the lengths of the reports (64 bytes, or 65 bytes if the driver adds a leading report ID byte).
                    if (caps[2] is not (64 or 65) || caps[3] is not (64 or 65) || caps[1] != 0xFFA0 && !name.Contains("KNX", StringComparison.OrdinalIgnoreCase) && !name.Contains("EIB", StringComparison.OrdinalIgnoreCase)) continue;
                    all.Add(new(path, name.Length > 0 ? name : $"{ids.Vendor:x4}:{ids.Product:x4}", ids.Vendor, ids.Product));
                }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return all;

        static string Text(SafeFileHandle h, bool isMaker)
        {
            var t = stackalloc char[128];
            return (isMaker ? HidD_GetManufacturerString(h, t, 256) : HidD_GetProductString(h, t, 256)) ? new string(t).Trim() : "";
        }
    }

    public async ValueTask Write(byte[] report, CancellationToken cancel) { await _stream.WriteAsync(report, cancel); await _stream.FlushAsync(cancel); }
    public ValueTask<int> Read(byte[] report, CancellationToken cancel) => _stream.ReadAsync(report, cancel);
    public void Dispose() => _stream.Dispose();

    [StructLayout(LayoutKind.Sequential)] private struct Interface { public int Size; public Guid Kind; public int Flags; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct Ids { public int Size; public ushort Vendor, Product, Version; }

    [LibraryImport("kernel32", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint how, uint flags, nint like);
    [LibraryImport("hid")] private static partial void HidD_GetHidGuid(out Guid kind);
    [LibraryImport("hid")][return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_GetPreparsedData(SafeFileHandle h, out nint about);
    [LibraryImport("hid")][return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_FreePreparsedData(nint about);
    [LibraryImport("hid")] private static unsafe partial int HidP_GetCaps(nint about, ushort* caps);
    [LibraryImport("hid")][return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_GetAttributes(SafeFileHandle h, ref Ids ids);
    [LibraryImport("hid")][return: MarshalAs(UnmanagedType.U1)] private static unsafe partial bool HidD_GetManufacturerString(SafeFileHandle h, char* text, uint size);
    [LibraryImport("hid")][return: MarshalAs(UnmanagedType.U1)] private static unsafe partial bool HidD_GetProductString(SafeFileHandle h, char* text, uint size);
    [LibraryImport("setupapi", EntryPoint = "SetupDiGetClassDevsW")] private static partial nint SetupDiGetClassDevs(in Guid kind, nint name, nint window, uint flags);
    [LibraryImport("setupapi")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiEnumDeviceInterfaces(nint set, nint device, in Guid kind, uint index, ref Interface one);
    [LibraryImport("setupapi", EntryPoint = "SetupDiGetDeviceInterfaceDetailW")][return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetupDiGetDeviceInterfaceDetail(nint set, in Interface one, byte* detail, uint size, out uint needed, nint device);
    [LibraryImport("setupapi")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiDestroyDeviceInfoList(nint set);
}
