using System.Diagnostics;

namespace SixSeven.Core;

/// <summary>
/// Files that several programs have to do with at the same time. While one of them reads a file or puts another one in its
/// place, Windows says no to the others, and a virus scanner has the same effect. It is over in a moment, so it is tried again.
/// </summary>
public static class SharedFile
{
    /// <summary>What takes longer is something else, such as a folder where one may not write.</summary>
    private static readonly TimeSpan Most = TimeSpan.FromSeconds(1);

    /// <summary>Opens a file to read it. Others may write to it meanwhile, or put another one in its place.</summary>
    public static FileStream Open(string path) => Try(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

    public static byte[] Read(string path)
    {
        using var f = Open(path);
        var all = new byte[f.Length];
        f.ReadExactly(all);
        return all;
    }

    public static string ReadText(string path)
    {
        using var r = new StreamReader(Open(path));
        return r.ReadToEnd();
    }

    /// <summary>Puts a file in the place of another one. Whoever reads finds the old one or the new one, and never a part.</summary>
    public static void Replace(string path, string with) => Try(() => { File.Move(with, path, true); return true; });

    public static void Delete(string path) => Try(() => { File.Delete(path); return true; });

    /// <summary>Gives a folder another name, with all that is in it. Windows does that when nobody has any of these files open.</summary>
    public static void MoveFolder(string from, string to) => Try(() => { Directory.Move(from, to); return true; });

    /// <summary>Does something with a file as soon as nobody else has it.</summary>
    public static T Try<T>(Func<T> what)
    {
        for (var time = Stopwatch.StartNew(); ; Thread.Sleep(5))
            try { return what(); }
            catch (Exception e) when (IsBusy(e) && time.Elapsed < Most) { }
    }

    /// <summary>Whether somebody else has the file just now.</summary>
    private static bool IsBusy(Exception e) => OperatingSystem.IsWindows()
        // While a file goes, Windows says that one may not. The numbers are ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION and, for folders, ERROR_ACCESS_DENIED.
        ? e is UnauthorizedAccessException || e is IOException && (e.HResult & 0xFFFF) is 32 or 33 or 5
        // EAGAIN: elsewhere only programs of .NET keep others out.
        : e is IOException && e.HResult == (OperatingSystem.IsMacOS() ? 35 : 11);
}
