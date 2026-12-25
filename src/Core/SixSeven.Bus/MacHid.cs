using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Channels;

namespace SixSeven.Bus;

/// <summary>
/// Such devices on macOS, through IOKit. A device is found by the number that the registry of the system has for it;
/// what it sends comes on a run loop of its own thread.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed unsafe partial class MacHid : IReports
{
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint Utf8 = 0x08000100;
    private const string Prefix = "IOService:";

    private static readonly nint DefaultMode = *(nint*)NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation), "kCFRunLoopDefaultMode");

    private readonly nint _device;
    private readonly byte* _buffer;
    private readonly Channel<byte[]> _in = Channel.CreateUnbounded<byte[]>(new() { SingleReader = true });
    private readonly Thread _thread;
    private GCHandle _self;
    private nint _loop;
    private int _isOver;

    public MacHid(string path)
    {
        if (!path.StartsWith(Prefix, StringComparison.Ordinal) || !ulong.TryParse(path.AsSpan(Prefix.Length), out var id)) throw new IOException($"{path} is no USB device of this system.");
        // The dictionary is taken over by the call.
        var service = IOServiceGetMatchingService(0, IORegistryEntryIDMatching(id));
        if (service == 0) throw new IOException("The device is not plugged in any more.");
        _device = IOHIDDeviceCreate(0, service);
        IOObjectRelease(service);
        if (_device == 0) throw new IOException("The device cannot be opened.");
        if (IOHIDDeviceOpen(_device, 0) is var error and not 0)
        {
            CFRelease(_device);
            throw new IOException($"The device cannot be opened (error {error:X8}): another program may use it.");
        }
        var size = Math.Max(64, Number(_device, "MaxInputReportSize"));
        _buffer = (byte*)NativeMemory.AllocZeroed((nuint)size);
        _self = GCHandle.Alloc(this);
        var context = GCHandle.ToIntPtr(_self);
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _loop = CFRunLoopGetCurrent();
            IOHIDDeviceRegisterInputReportCallback(_device, _buffer, size, &Got, context);
            IOHIDDeviceRegisterRemovalCallback(_device, &Gone, context);
            IOHIDDeviceScheduleWithRunLoop(_device, _loop, DefaultMode);
            ready.Set();
            CFRunLoopRun();
            IOHIDDeviceUnscheduleFromRunLoop(_device, _loop, DefaultMode);
        }) { IsBackground = true, Name = "USB" };
        _thread.Start();
        ready.Wait();
    }

    /// <summary>All interfaces for KNX that are plugged in.</summary>
    public static IReadOnlyList<UsbInterface> All()
    {
        var manager = IOHIDManagerCreate(0, 0);
        if (manager == 0) return [];
        try
        {
            IOHIDManagerSetDeviceMatching(manager, 0);
            var set = IOHIDManagerCopyDevices(manager);
            if (set == 0) return [];
            try
            {
                var devices = new nint[(int)CFSetGetCount(set)];
                fixed (nint* d = devices) CFSetGetValues(set, d);
                var all = new List<UsbInterface>();
                foreach (var d in devices)
                {
                    var name = $"{Text(d, "Manufacturer")} {Text(d, "Product")}".Trim();
                    // Interfaces say that they are for something of their own kind, FFA0, or tell it in their name.
                    if (Number(d, "PrimaryUsagePage") != 0xFFA0 && !name.Contains("KNX", StringComparison.OrdinalIgnoreCase) && !name.Contains("EIB", StringComparison.OrdinalIgnoreCase)) continue;
                    var service = IOHIDDeviceGetService(d);
                    if (service == 0 || IORegistryEntryGetRegistryEntryID(service, out var id) != 0) continue;
                    var (vendor, product) = ((ushort)Number(d, "VendorID"), (ushort)Number(d, "ProductID"));
                    all.Add(new($"{Prefix}{id}", name.Length > 0 ? name : $"{vendor:x4}:{product:x4}", vendor, product));
                }
                return all;
            }
            finally { CFRelease(set); }
        }
        finally { CFRelease(manager); }
    }

    public ValueTask Write(byte[] report, CancellationToken cancel)
    {
        ObjectDisposedException.ThrowIf(_isOver != 0, this);
        int error;
        // The first byte is the number of the report, and it is sent along.
        fixed (byte* p = report) error = IOHIDDeviceSetReport(_device, 1, report[0], p, report.Length);
        return error == 0 ? default : throw new IOException($"The device has not taken a report (error {error:X8}).");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Got(nint context, int result, nint sender, int type, uint id, byte* report, nint length)
    {
        if (result != 0 || length <= 0 || GCHandle.FromIntPtr(context).Target is not MacHid h) return;
        var copy = new ReadOnlySpan<byte>(report, (int)length).ToArray();
        // Some leave out the number of a numbered report.
        if (id != 0 && copy[0] != id) copy = [(byte)id, .. copy];
        h._in.Writer.TryWrite(copy);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Gone(nint context, int result, nint sender)
    {
        if (GCHandle.FromIntPtr(context).Target is MacHid h) h._in.Writer.TryComplete();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isOver, 1) != 0) return;
        _in.Writer.TryComplete();
        if (_loop != 0) CFRunLoopStop(_loop);
        _thread.Join(TimeSpan.FromSeconds(2));
        IOHIDDeviceClose(_device, 0);
        CFRelease(_device);
        NativeMemory.Free(_buffer);
        _self.Free();
    }

    // ------------------------------------------------------------ properties

    private static int Number(nint device, string key)
    {
        var k = CFStringCreateWithCString(0, key, Utf8);
        try
        {
            var v = IOHIDDeviceGetProperty(device, k);
            int n = 0;
            return v != 0 && CFGetTypeID(v) == CFNumberGetTypeID() && CFNumberGetValue(v, 3, &n) ? n : 0;
        }
        finally { CFRelease(k); }
    }

    private static string Text(nint device, string key)
    {
        var k = CFStringCreateWithCString(0, key, Utf8);
        try
        {
            var v = IOHIDDeviceGetProperty(device, k);
            if (v == 0 || CFGetTypeID(v) != CFStringGetTypeID()) return "";
            var text = stackalloc byte[256];
            return CFStringGetCString(v, text, 256, Utf8) ? (Marshal.PtrToStringUTF8((nint)text) ?? "").Trim() : "";
        }
        finally { CFRelease(k); }
    }

    [LibraryImport(CoreFoundation, StringMarshalling = StringMarshalling.Utf8)] private static partial nint CFStringCreateWithCString(nint allocator, string text, uint encoding);
    [LibraryImport(CoreFoundation)] private static partial void CFRelease(nint o);
    [LibraryImport(CoreFoundation)] private static partial nuint CFGetTypeID(nint o);
    [LibraryImport(CoreFoundation)] private static partial nuint CFNumberGetTypeID();
    [LibraryImport(CoreFoundation)] private static partial nuint CFStringGetTypeID();
    [LibraryImport(CoreFoundation)][return: MarshalAs(UnmanagedType.U1)] private static partial bool CFNumberGetValue(nint number, nint type, int* value);
    [LibraryImport(CoreFoundation)][return: MarshalAs(UnmanagedType.U1)] private static partial bool CFStringGetCString(nint text, byte* buffer, nint size, uint encoding);
    [LibraryImport(CoreFoundation)] private static partial nint CFSetGetCount(nint set);
    [LibraryImport(CoreFoundation)] private static partial void CFSetGetValues(nint set, nint* values);
    [LibraryImport(CoreFoundation)] private static partial nint CFRunLoopGetCurrent();
    [LibraryImport(CoreFoundation)] private static partial void CFRunLoopRun();
    [LibraryImport(CoreFoundation)] private static partial void CFRunLoopStop(nint loop);
    [LibraryImport(IOKit)] private static partial nint IOHIDManagerCreate(nint allocator, uint options);
    [LibraryImport(IOKit)] private static partial void IOHIDManagerSetDeviceMatching(nint manager, nint matching);
    [LibraryImport(IOKit)] private static partial nint IOHIDManagerCopyDevices(nint manager);
    [LibraryImport(IOKit)] private static partial nint IOHIDDeviceGetProperty(nint device, nint key);
    [LibraryImport(IOKit)] private static partial uint IOHIDDeviceGetService(nint device);
    [LibraryImport(IOKit)] private static partial int IORegistryEntryGetRegistryEntryID(uint entry, out ulong id);
    [LibraryImport(IOKit)] private static partial nint IORegistryEntryIDMatching(ulong id);
    [LibraryImport(IOKit)] private static partial uint IOServiceGetMatchingService(uint mainPort, nint matching);
    [LibraryImport(IOKit)] private static partial int IOObjectRelease(uint o);
    [LibraryImport(IOKit)] private static partial nint IOHIDDeviceCreate(nint allocator, uint service);
    [LibraryImport(IOKit)] private static partial int IOHIDDeviceOpen(nint device, uint options);
    [LibraryImport(IOKit)] private static partial int IOHIDDeviceClose(nint device, uint options);
    [LibraryImport(IOKit)] private static partial int IOHIDDeviceSetReport(nint device, int type, nint id, byte* report, nint length);
    [LibraryImport(IOKit)] private static partial void IOHIDDeviceRegisterInputReportCallback(nint device, byte* report, nint length, delegate* unmanaged[Cdecl]<nint, int, nint, int, uint, byte*, nint, void> callback, nint context);
    [LibraryImport(IOKit)] private static partial void IOHIDDeviceRegisterRemovalCallback(nint device, delegate* unmanaged[Cdecl]<nint, int, nint, void> callback, nint context);
    [LibraryImport(IOKit)] private static partial void IOHIDDeviceScheduleWithRunLoop(nint device, nint loop, nint mode);
    [LibraryImport(IOKit)] private static partial void IOHIDDeviceUnscheduleFromRunLoop(nint device, nint loop, nint mode);
}

// A method may not await in an unsafe context, so this part of the class is not unsafe.
internal sealed partial class MacHid
{
    public async ValueTask<int> Read(byte[] report, CancellationToken cancel)
    {
        byte[] got;
        try { got = await _in.Reader.ReadAsync(cancel); }
        catch (ChannelClosedException) { return 0; }
        var n = Math.Min(got.Length, report.Length);
        got.AsSpan(0, n).CopyTo(report);
        return n;
    }
}
