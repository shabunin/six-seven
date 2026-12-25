using System.ComponentModel;
using System.Net.Sockets;
using System.Text;

namespace SixSeven.Core.Sessions;

/// <summary>
/// The other end of the way over ssh, see <see cref="OtherComputer"/>: the program on the computer where the sessions are. It has
/// no window. It reads from its input what is wanted, and passes on all that a session and the one who has come say to each other.
/// </summary>
public static class SessionRelay
{
    /// <summary>The option of the program that makes it do that.</summary>
    public const string Option = "--relay";
    /// <summary>The name of a small script in the folder of the sessions, which starts the program.</summary>
    internal const string Word = "come";

    // It says this first. So it is known where its own words begin, whatever the shell has said before.
    internal const string Hello = "SixSeven passes sessions on, version ";
    internal const int Version = 1;

    /// <summary>Why there is no line to a session.</summary>
    internal enum Reason : byte { DoesNotRun, IsOver, Other }

    /// <summary>Does what is wanted until nobody is there any more.</summary>
    public static void Run(SessionStore store, Stream from, Stream to)
    {
        to.Write(Encoding.ASCII.GetBytes($"{Hello}{Version}\n"));
        to.Flush();
        void Answer(Say kind, Action<BinaryWriter>? write = null) => Message.Of(kind, write).Write(to);
        void Not(Reason why, string words = "") => Answer(Say.NotPassed, w => { w.Write((byte)why); w.Write(words); });
        while (Message.Read(from) is { } m)
        {
            using var r = m.Open();
            try
            {
                switch (m.Kind)
                {
                    case Say.Pass:
                        if (store.Call(r.ReadString(), (Waking)r.ReadByte()) is not { } session) { Not(Reason.DoesNotRun); break; }
                        Answer(Say.Passed);
                        Pass(session, from, to);
                        return;
                    case Say.List:
                        var name = r.ReadOptional();
                        var all = name == null ? store.All() : store.Find(name) is { } one ? [one] : [];
                        var drafts = store.Drafts(name);
                        Answer(Say.Listed, w =>
                        {
                            w.Write(all.Count);
                            foreach (var i in all) w.WriteInfo(i);
                            w.Write(drafts.Count);
                            foreach (var d in drafts) w.WriteDraft(d);
                            foreach (var i in all) w.WriteMore(i);
                        });
                        break;
                    default: return;
                }
            }
            catch (SessionOverException e) { Not(Reason.IsOver, e.Message); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException) { Not(Reason.Other, e.Message); }
        }
    }

    /// <summary>Passes on what is said, in both directions, and does not look at it.</summary>
    private static void Pass(Socket session, Stream from, Stream to)
    {
        using var stream = new NetworkStream(session, true);
        var going = Task.Run(async () =>
        {
            try { await from.CopyToAsync(stream); session.Shutdown(SocketShutdown.Send); }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { }
        });
        var isBroken = false;
        var coming = Task.Run(async () =>
        {
            var data = new byte[1 << 16];
            try
            {
                while (await stream.ReadAsync(data) is > 0 and var n)
                {
                    try { await to.WriteAsync(data.AsMemory(0, n)); await to.FlushAsync(); }
                    catch (IOException) { isBroken = true; return; }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        });
        // Who has come says when nothing more follows, and the session ends the line then. Somebody may also be gone who has just
        // closed the window, and what they have done last is still on its way.
        if (Task.WaitAny(going, coming) == 0) coming.Wait(TimeSpan.FromSeconds(10)); else if (isBroken) going.Wait(TimeSpan.FromSeconds(10));
    }

    /// <summary>Leaves word in the folder of the sessions of where the program is. Whoever comes over ssh finds it with that.</summary>
    public static void LeaveWord(SessionStore store)
    {
        var (program, first) = SessionStarter.Program;
        string[] line = [program, .. first, Option, "--in", store.Folder];
        var (file, text) = OperatingSystem.IsWindows()
            // The shell reads the lines that follow as UTF-8 then. A sign for a variable has to be there twice.
            ? (Word + ".cmd", $"@chcp 65001 >nul\r\n@{string.Join(' ', line.Select(p => $"\"{p.Replace("%", "%%", StringComparison.Ordinal)}\""))}\r\n")
            : (Word, $"#!/bin/sh\n# Written by the program each time it starts, for those who come to its sessions over ssh.\nexec {string.Join(' ', line.Select(p => $"'{p.Replace("'", "'\\''", StringComparison.Ordinal)}'"))}\n");
        var path = Path.Combine(store.Folder, file);
        if (File.Exists(path) && SharedFile.ReadText(path) == text) return;
        store.Prepare();
        var temp = path + ".new";
        File.WriteAllText(temp, text);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        SharedFile.Replace(path, temp);
    }
}
