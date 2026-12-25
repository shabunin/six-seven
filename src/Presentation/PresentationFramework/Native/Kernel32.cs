#nullable enable
using System;

// What the parts generated for WinRT ask for. It is not there, and they say so themselves then.
namespace Portable.Framework;

internal static class Kernel32
{
    public static IntPtr GetProcAddress(IntPtr module, string name) => 0;
    public static IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags) => 0;
}
