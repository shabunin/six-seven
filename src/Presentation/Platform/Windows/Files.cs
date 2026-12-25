using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Portable.Windows;

/// <summary>What kernel32 says about open files, where the handle of a file is a descriptor of the system.</summary>
internal static unsafe partial class Files
{
    /// <summary>
    /// Fills BY_HANDLE_FILE_INFORMATION: attributes, three FILETIMEs, the volume, the size, the number of names and the index, each
    /// four bytes. False with ERROR_INVALID_HANDLE when the handle is no open file.
    /// </summary>
    public static bool Information(nint file, int* to)
    {
        if (to == null || file is 0 or -1) return Fail();
        using var h = new SafeFileHandle(file, false);
        try
        {
            var attributes = File.GetAttributes(h);
            var size = (attributes & FileAttributes.Directory) != 0 ? 0 : RandomAccess.GetLength(h);
            var (volume, index, links) = Identity(file);
            to[0] = (int)attributes;
            *(long*)(to + 1) = File.GetCreationTimeUtc(h).ToFileTimeUtc();
            *(long*)(to + 3) = File.GetLastAccessTimeUtc(h).ToFileTimeUtc();
            *(long*)(to + 5) = File.GetLastWriteTimeUtc(h).ToFileTimeUtc();
            to[7] = (int)volume;
            to[8] = (int)(size >> 32);
            to[9] = (int)size;
            to[10] = (int)links;
            to[11] = (int)(index >> 32);
            to[12] = (int)index;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return Fail(); }
    }

    private static bool Fail()
    {
        Marshal.SetLastSystemError(6);
        return false;
    }

    /// <summary>The device, the inode and the number of names, from statx on Linux and fstat on macOS.</summary>
    private static (ulong Volume, ulong Index, uint Links) Identity(nint file)
    {
        var b = stackalloc byte[256];
        if (OperatingSystem.IsLinux())
        {
            // AT_EMPTY_PATH: the descriptor itself. The layout of statx is the same on every processor.
            if (statx((int)file, "", 0x1000, 0xFFF, b) != 0) throw new IOException("statx");
            var device = (ulong)*(uint*)(b + 136) << 32 | *(uint*)(b + 140);
            return (device ^ device >> 32, *(ulong*)(b + 32), *(uint*)(b + 16));
        }
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            // struct stat with 64-bit inodes, the only one there is on Apple processors.
            if (fstat((int)file, b) != 0) throw new IOException("fstat");
            return ((uint)*(int*)b, *(ulong*)(b + 8), *(ushort*)(b + 6));
        }
        return (0, 0, 1);
    }

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int statx(int directory, string path, int flags, uint mask, byte* to);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int fstat(int file, byte* to);
}
