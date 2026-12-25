using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>Does to the files of a session what a bad disk does.</summary>
internal static class SessionDisk
{
    public static string Log(SessionStore store) => Directory.GetFiles(store.Folder, "*.log").Single();

    /// <summary>Where a step begins in the log. The first one has the number 0.</summary>
    public static int PlaceOf(byte[] log, int step)
    {
        var at = 0;
        for (var i = 0; i < step; i++) at += 8 + BitConverter.ToInt32(log, at);
        return at;
    }

    /// <summary>One bit in a step is another one afterwards.</summary>
    /// <returns>The whole log as it is then.</returns>
    public static byte[] Damage(SessionStore store, int step)
    {
        var all = File.ReadAllBytes(Log(store));
        all[PlaceOf(all, step) + 20] ^= 1;
        File.WriteAllBytes(Log(store), all);
        return all;
    }
}
