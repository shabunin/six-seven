using System.Diagnostics;

namespace SixSeven.Sdk.Tests;

/// <summary>The folder where a test keeps its files.</summary>
internal static class TestFolder
{
    /// <summary>
    /// Deletes it. Windows does not delete a file that is open. Those of a session are closed a moment after its end, so this is
    /// tried for a while. The libraries and pictures of an app stay open until the tests end, and are left behind.
    /// </summary>
    public static void Delete(string folder)
    {
        for (var time = Stopwatch.StartNew(); Directory.Exists(folder); Thread.Sleep(20))
            try { Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // All that could be deleted is gone now.
                var left = Directory.GetFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true });
                if (left.Length > 0 && left.All(f => Path.GetExtension(f) is ".dll" or ".png")) return;
                if (time.Elapsed > TimeSpan.FromSeconds(5)) throw;
            }
    }
}
