using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace Portable;

/// <summary>
/// Who may read, write and run pieces of memory, as Windows says it, on every system; and where the image of a loaded library begins, as
/// .NET Framework on Windows gave it.
/// </summary>
public static unsafe partial class Memory
{
    private const int Read = 1, Write = 2, Run = 4;
    /// <summary>What was set last for a page: Windows says it when it is set anew.</summary>
    private static readonly ConcurrentDictionary<nint, int> Set = new();

    /// <summary>As VirtualProtect of Windows: protection is a PAGE_ constant, and the old one is that of the first page.</summary>
    public static bool Protect(nint address, nint size, int protection, int* old)
    {
        if (OperatingSystem.IsWindows())
        {
            var done = VirtualProtect(address, size, (uint)protection, out var was);
            if (old != null) *old = (int)was;
            return done;
        }
        var page = (nint)Environment.SystemPageSize;
        var from = address & ~(page - 1);
        var to = (address + Math.Max(size, 1) + page - 1) & ~(page - 1);
        // Code that was loaded as a library may be read and run.
        if (old != null) *old = Set.TryGetValue(from, out var was) ? was : 0x20;
        var how = (protection & 0xFF) switch
        {
            0x02 => Read,
            0x04 or 0x08 => Read | Write,
            0x10 or 0x20 => Read | Run,
            0x40 or 0x80 => Read | Write | Run,
            _ => 0,
        };
        // A system may not let memory be written and run at once. The code of .NET libraries is not run as it is, so writing comes first.
        if (!Allow(from, to - from, how) && ((how & Run) == 0 || !Allow(from, to - from, how & ~Run)))
        {
            Marshal.SetLastSystemError(87);
            return false;
        }
        for (var p = from; p < to; p += page) Set[p] = protection;
        return true;
    }

    /// <summary>
    /// Sets who may do what with pages. A file that the system maps as it is, without a copy, may not be written at all: its pages become memory of
    /// this program, with the same bytes, the way Windows copies the pages of a library on writing.
    /// </summary>
    private static bool Allow(nint from, nint length, int how)
    {
        if (mprotect(from, length, how) == 0) return true;
        if ((how & Write) == 0 || Marshal.GetLastSystemError() != 13) return false;
        var bytes = new byte[length];
        Marshal.Copy(from, bytes, 0, bytes.Length);
        if (mmap(from, length, Read | Write, 0x02 | 0x10 | (OperatingSystem.IsMacOS() ? 0x1000 : 0x20), -1, 0) != from) return false;
        Marshal.Copy(bytes, 0, from, bytes.Length);
        return mprotect(from, length, how) == 0;
    }

    /// <summary>
    /// Where the image of a library begins in memory, its headers first and each section where it asks to be. -1 if there is none. Elsewhere than
    /// on Windows .NET does not say it: the metadata is in the image, and the file says where. Most libraries are laid out as the file is, and
    /// then there is no such image.
    /// </summary>
    public static nint ImageOf(Module module)
    {
        if (OperatingSystem.IsWindows()) return Marshal.GetHINSTANCE(module);
        if (!module.Assembly.TryGetRawMetadata(out var blob, out _) || module.Assembly.Location is not { Length: > 0 } file || !File.Exists(file)) return -1;
        using var pe = new PEReader(File.OpenRead(file));
        var at = (nint)blob - pe.PEHeaders.CorHeader!.MetadataDirectory.RelativeVirtualAddress;
        return (at & (Environment.SystemPageSize - 1)) == 0 && msync(at, Environment.SystemPageSize, 1) == 0 && *(ushort*)at == 0x5A4D ? at : -1;
    }

    /// <summary>Whether memory is there: it says so only of memory that is.</summary>
    [LibraryImport("libc", SetLastError = true)] private static partial int msync(nint address, nint length, int flags);

    [LibraryImport("libc", SetLastError = true)] private static partial int mprotect(nint address, nint length, int protection);
    [LibraryImport("libc", SetLastError = true)] private static partial nint mmap(nint address, nint length, int protection, int flags, int file, nint offset);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool VirtualProtect(nint address, nint size, uint protection, out uint old);
}
