using System.Runtime.InteropServices;
using Portable;

namespace SixSeven.Host.Tests;

public sealed class NativeFontTests
{
    [Fact]
    public unsafe void An_app_can_read_the_selected_font_and_one_table_through_the_native_exports()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Windows library adapter is tested on Linux.");
        Portable.Drawing.NativeFonts.Register();
        var library = WindowsLibraries.Find("gdi32.dll", []);
        Assert.NotEqual(0, library);
        var create = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(library, "CreateCompatibleDC");
        var font = (delegate* unmanaged<Portable.Drawing.Flat.LogFont*, nint>)NativeLibrary.GetExport(library, "CreateFontIndirectW");
        var select = (delegate* unmanaged<nint, nint, nint>)NativeLibrary.GetExport(library, "SelectObject");
        var read = (delegate* unmanaged<nint, uint, uint, byte*, uint, uint>)NativeLibrary.GetExport(library, "GetFontData");
        var remove = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "DeleteObject");
        var close = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "DeleteDC");
        var dc = create(0);
        var log = new Portable.Drawing.Flat.LogFont();
        var handle = font(&log);
        var old = select(dc, handle);
        try
        {
            Assert.NotEqual(0, old);
            Assert.InRange(read(dc, 0, 0, null, 0), 1024u, uint.MaxValue - 1);
            const uint head = 0x64616568;
            var size = read(dc, head, 0, null, 0);
            Assert.InRange(size, 54u, 1024u);
            var buffer = stackalloc byte[5];
            buffer[4] = 123;
            Assert.Equal(4u, read(dc, head, 12, buffer, 4));
            Assert.Equal(0x5F0F3CF5u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(new ReadOnlySpan<byte>(buffer, 4)));
            Assert.Equal(123, buffer[4]);
            Assert.Equal(uint.MaxValue, read(dc, head, size, buffer, 1));
            Assert.Equal(uint.MaxValue, read(dc, 1, 0, null, 0));
        }
        finally { select(dc, old); remove(handle); close(dc); }
        Assert.Equal(uint.MaxValue, read(dc, 0, 0, null, 0));
    }

    [Fact]
    public unsafe void Runtime_imports_resolve_only_implemented_windows_exports()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Windows library adapter is tested on Linux.");
        var kernel = WindowsLibraries.Find("kernel32", []);
        var load = (delegate* unmanaged<char*, nint>)NativeLibrary.GetExport(kernel, "LoadLibraryW");
        var lookup = (delegate* unmanaged<nint, byte*, nint>)NativeLibrary.GetExport(kernel, "GetProcAddress");
        var free = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(kernel, "FreeLibrary");
        fixed (char* name = "KERNEL32.dll")
        fixed (byte* good = "GetCurrentProcessId\0"u8, bad = "UnknownExport\0"u8)
        {
            var handle = load(name);
            Assert.NotEqual(0, handle);
            var id = (delegate* unmanaged<int>)lookup(handle, good);
            Assert.True(id != null);
            Assert.Equal(Environment.ProcessId, id());
            Assert.Equal(0, lookup(handle, bad));
            Assert.Equal(1, free(handle));
            Assert.Equal(0, lookup(handle, good));
        }
    }
}
