#nullable enable
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MS.Win32;
using Portable.Windows;
using N = MS.Win32.NativeMethods;

namespace Portable.Native;

internal static unsafe class Kernel32
{
    public static bool QueryPerformanceCounter(out long n) { n = Stopwatch.GetTimestamp(); return true; }
    public static bool QueryPerformanceFrequency(out long n) { n = Stopwatch.Frequency; return true; }
    public static int GetTickCount() => Environment.TickCount;
    public static int GetCurrentThreadId() => Environment.CurrentManagedThreadId;
    public static IntPtr GetCurrentProcess() => -1;
    public static IntPtr OpenProcess(int access, bool inherit, int id) => -1;
    public static bool ProcessIdToSessionId(int id, out int session) { session = 1; return true; }
    public static bool IsDebuggerPresent() => Debugger.IsAttached;
    public static bool CloseHandle(HandleRef h) => true;
    public static IntPtr LocalFree(IntPtr p) { Marshal.FreeHGlobal(p); return 0; }

    public static IntPtr GetModuleHandle(string name) => 0x400000;
    public static bool GetModuleHandleEx(UnsafeNativeMethods.GetModuleHandleFlags flags, string name, out IntPtr module) { module = 0; return false; }
    public static int GetModuleFileName(HandleRef h, StringBuilder to, int most)
    {
        to.Append(Environment.ProcessPath);
        return to.Length;
    }
    public static IntPtr GetProcAddress(HandleRef h, string name) => name is "DefWindowProcW" or "DefWindowProc" ? Procedures.DefaultNumber : 0;
    public static IntPtr LoadLibrary(string name) => 0;
    public static IntPtr LoadLibraryEx(string name, IntPtr file, UnsafeNativeMethods.LoadLibraryFlags flags) => 0;
    public static bool FreeLibrary(IntPtr h) => true;

    public static bool DuplicateHandle(IntPtr fromProcess, SafeWaitHandle h, IntPtr toProcess, out IntPtr copy, uint access, bool inherit, uint options)
    {
        copy = Waits.Share(h);
        return true;
    }
    public static int SetEvent(SafeWaitHandle h) { Waits.Set(h); return 1; }
    public static int WaitForMultipleObjectsEx(int count, IntPtr[] handles, bool all, int milliseconds, bool alertable) => Waits.For(count == handles.Length ? handles : handles[..count], all, milliseconds);

    public static bool GetSystemPowerStatus(ref N.SYSTEM_POWER_STATUS s)
    {
        (s.ACLineStatus, s.BatteryFlag, s.BatteryLifePercent, s.BatteryLifeTime, s.BatteryFullLifeTime) = (1, 128, 255, -1, -1);
        return true;
    }

    public static uint GetTempFileName(string folder, string prefix, uint id, StringBuilder name)
    {
        for (var i = id == 0 ? (uint)Random.Shared.Next(1, 0xFFFF) : id; ; i++)
        {
            var path = Path.Combine(folder, (prefix.Length > 3 ? prefix[..3] : prefix) + (i & 0xFFFF).ToString("X", CultureInfo.InvariantCulture) + ".tmp");
            if (id == 0)
                try { new FileStream(path, FileMode.CreateNew).Dispose(); }
                catch (IOException) when (File.Exists(path)) { continue; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
            name.Append(path);
            return i & 0xFFFF;
        }
    }
    public static bool GetFileSizeEx(SafeFileHandle h, ref UnsafeNativeMethods.LARGE_INTEGER size)
    {
        fixed (void* to = &size) *(long*)to = RandomAccess.GetLength(h);
        return true;
    }

    // Text.

    public static int GetOEMCP() => CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
    public static int GetLocaleInfoW(int locale, int type, string data, int size) => 0;

    public static int MultiByteToWideChar(int page, int flags, byte* from, int count, char* to, int most)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var e = Encoding.GetEncoding(page switch { 0 => CultureInfo.CurrentCulture.TextInfo.ANSICodePage, 1 => CultureInfo.CurrentCulture.TextInfo.OEMCodePage, _ => page });
        if (count < 0) for (count = 1; from[count - 1] != 0; count++) ;
        return most == 0 ? e.GetCharCount(from, count) : e.GetChars(from, count, to, most);
    }

    public static bool GetStringTypeEx(uint locale, uint type, char* text, int count, ushort* to)
    {
        for (var i = 0; i < count; i++) to[i] = (ushort)(type == 4 ? Third(text[i]) : type == 2 ? 0 : First(text[i]));
        return true;
    }

    /// <summary>1 upper, 2 lower, 4 digit, 8 space, 0x10 mark, 0x20 control, 0x40 blank, 0x80 of sixteen, 0x100 letter.</summary>
    private static int First(char c)
    {
        var t = 0x200;
        if (char.IsUpper(c)) t |= 1;
        if (char.IsLower(c)) t |= 2;
        if (char.IsDigit(c)) t |= 4;
        if (c is ' ' or (>= '\t' and <= '\r') or '\x85' or '\xA0' || char.IsSeparator(c)) t |= 8;
        if (char.IsPunctuation(c) || char.IsSymbol(c)) t |= 0x10;
        if (char.IsControl(c)) t |= 0x20;
        if (c is ' ' or '\t' or '\xA0') t |= 0x40;
        if (char.IsAsciiHexDigit(c)) t |= 0x80;
        if (char.IsLetter(c)) t |= 0x100;
        return t;
    }

    /// <summary>1 goes on top of another, 2 accent, 8 sign, 0x10 katakana, 0x20 hiragana, 0x40 half and 0x80 full width, 0x100 ideograph, 0x8000 letter.</summary>
    private static int Third(char c)
    {
        var t = char.GetUnicodeCategory(c) switch
        {
            UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark => 3,
            UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol => 8,
            UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation => 8,
            _ => 0,
        };
        if (c is >= '゠' and <= 'ヿ' or >= 'ｦ' and <= 'ﾟ') t |= 0x10;
        if (c is >= '぀' and <= 'ゟ') t |= 0x20;
        if (c is >= '｡' and <= 'ￜ') t |= 0x40;
        if (c is >= '！' and <= '｠' or >= '\u3000' and <= '〿') t |= 0x80;
        if (c is >= '一' and <= '鿿' or >= '㐀' and <= '䶿' or >= '豈' and <= '﫿') t |= 0x100;
        if (char.IsLetter(c)) t |= 0x8000;
        return t;
    }

    public static int FindNLSString(int locale, uint flags, string source, int sourceLength, string what, int whatLength, out int found)
    {
        var options = CompareOptions.None;
        if ((flags & 1) != 0) options |= CompareOptions.IgnoreCase;
        if ((flags & 2) != 0) options |= CompareOptions.IgnoreNonSpace;
        if ((flags & 4) != 0) options |= CompareOptions.IgnoreSymbols;
        if ((flags & 0x10000) != 0) options |= CompareOptions.IgnoreKanaType;
        if ((flags & 0x20000) != 0) options |= CompareOptions.IgnoreWidth;
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo(locale); }
        catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
        var s = source.AsSpan(0, Math.Min(sourceLength, source.Length));
        var w = what.AsSpan(0, Math.Min(whatLength, what.Length));
        return (flags & 0x800000) != 0 ? culture.CompareInfo.LastIndexOf(s, w, options, out found) : culture.CompareInfo.IndexOf(s, w, options, out found);
    }
}
