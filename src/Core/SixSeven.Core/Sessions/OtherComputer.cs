using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SixSeven.Core.Sessions;

/// <summary>
/// The way to the sessions on another computer. The program there is started over ssh, and passes on what is said, see
/// <see cref="SessionRelay"/>. So nothing listens in the network for that, and ssh says who may come: whoever can sign in there
/// as the user whose sessions they are.
/// </summary>
internal static class OtherComputer
{
    /// <summary>A computer may be slow, and may have to start the process of a session first.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(40);

    // A command begins in the home folder of the user. The program has left word there of where it is: at one place on Linux, at
    // another one on macOS, and at a third one on Windows. The shells of all three go on to the next part when one is not found.
    private static readonly string Usual = string.Join(" || ", new[] { ".config", "Library/Application Support", "AppData/Roaming" }
        .Select(f => $"\"{f}/SixSeven/sessions/{SessionRelay.Word}\"").Append($"SixSeven {SessionRelay.Option}"));
    // PowerShell does not, but whoever has it as the shell for ssh has Windows.
    private const string InPowerShell = $"$w = \"$env:APPDATA/SixSeven/sessions/{SessionRelay.Word}.cmd\"; if (Test-Path $w) {{ & $w }} else {{ SixSeven {SessionRelay.Option} }}";

    /// <summary>What has started the program on a computer the last time.</summary>
    private static readonly ConcurrentDictionary<string, string> Known = new();

    /// <summary>Whether that can be the name of a computer: as ssh takes it, with a user before it or without.</summary>
    public static bool IsName(string computer) => computer.Length is > 0 and <= 255 && computer[0] != '-' && computer.All(c => char.IsLetterOrDigit(c) || ".-_@:%[]/".Contains(c, StringComparison.Ordinal));

    /// <summary>The line to the program on another computer. What it is to do has to be said there first.</summary>
    /// <exception cref="IOException">The computer cannot be reached, does not let one in, or does not have the program.</exception>
    public static Line Call(string computer, CancellationToken cancel = default)
    {
        if (!IsName(computer)) throw new IOException($"“{computer}” cannot be the name of a computer.");
        foreach (var command in Known.TryRemove(computer, out var known) ? new[] { known, Usual, InPowerShell }.Distinct() : [Usual, InPowerShell])
            if (Start(computer, command, cancel) is { } line) { Known[computer] = command; return line; }
        throw new IOException($"The program was not found on {computer}. Start it there once, in this version or a newer one: then it leaves word of where it is. Or put its folder into the PATH there.");
    }

    /// <summary>
    /// The server of OpenSSH for Windows leaves a note under this name for the program that it starts, about its pipes. Everything
    /// that is started below gets the note too. An ssh among them takes it for its own, and waits for ever.
    /// </summary>
    internal const string NoteOfServer = "c28fc6f98a2c44abbbd89d6a3037d0d9_POSIX_FD_STATE";

    internal static ProcessStartInfo Ssh(string computer, string command)
    {
        // It must not ask anything: there may be no terminal, or our own windows are in it.
        var how = new ProcessStartInfo("ssh", ["-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=3", "-o", "ClearAllForwardings=yes", "--", computer, command])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        // It is there when somebody has come to this computer over ssh and has started this program then.
        how.Environment.Remove(NoteOfServer);
        return how;
    }

    /// <returns>Null when one could sign in there, but the command did not find the program.</returns>
    private static Line? Start(string computer, string command, CancellationToken cancel)
    {
        Process ssh;
        try { ssh = Process.Start(Ssh(computer, command))!; }
        catch (Win32Exception) { throw new IOException($"There is no program ssh on this computer, and others are reached with it.{(OperatingSystem.IsWindows() ? " It is one of the optional features of Windows: OpenSSH Client." : "")}"); }
        var said = new StringBuilder();
        var hasSaidAll = new TaskCompletionSource();
        ssh.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) hasSaidAll.TrySetResult();
            else lock (said) if (said.Length < 10_000) said.Append(e.Data).Append('\n');
        };
        ssh.BeginErrorReadLine();
        var version = Task.Run(() => Greeting(ssh.StandardOutput.BaseStream), CancellationToken.None);
        try
        {
            if (!version.Wait(Patience, cancel)) throw new IOException($"{computer} does not answer.");
            if (version.Result == SessionRelay.Version) return Over(ssh);
            if (version.Result != null) throw new IOException($"The program on {computer} is of another version, and cannot pass sessions on to this one.");
            if (!ssh.WaitForExit(5000)) return null;
        }
        catch { Stop(ssh); throw; }
        // The last lines of what it has said may still be on their way. When ssh leaves a line open for the next time, the end never comes.
        hasSaidAll.Task.Wait(TimeSpan.FromSeconds(1), CancellationToken.None);
        var code = ssh.ExitCode;
        ssh.Dispose();
        string words;
        lock (said) words = said.ToString();
        // With another number it was the shell there that has ended.
        return code == 255 ? throw new IOException(Explained(computer, words)) : null;
    }

    /// <summary>Reads what comes until the program there says that it is ready. The shell may say something before that.</summary>
    /// <returns>Its version; null when it does not say that.</returns>
    internal static int? Greeting(Stream from)
    {
        var line = new List<byte>();
        try
        {
            for (var left = 1 << 20; left > 0 && from.ReadByte() is >= 0 and var b; left--)
            {
                if (b != '\n') { line.Add((byte)b); continue; }
                var text = Encoding.ASCII.GetString([.. line]);
                if (text.LastIndexOf(SessionRelay.Hello, StringComparison.Ordinal) is >= 0 and var at) return int.TryParse(text.AsSpan(at + SessionRelay.Hello.Length), NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var version) ? version : null;
                line.Clear();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        return null;
    }

    private static Line Over(Process ssh)
    {
        var isFinished = false;
        var isOver = 0;
        var to = ssh.StandardInput.BaseStream;
        return new(ssh.StandardOutput.BaseStream, to, () => { isFinished = true; to.Dispose(); }, () =>
        {
            if (Interlocked.Exchange(ref isOver, 1) != 0) return;
            if (!isFinished) { Stop(ssh); return; }
            // What was said last is still on its way. It ends by itself when the other end has got it.
            _ = Task.Run(async () =>
            {
                try { await ssh.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); } catch (TimeoutException) { }
                Stop(ssh);
            });
        });
    }

    private static void Stop(Process ssh)
    {
        try { ssh.Kill(true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { }
        ssh.Dispose();
    }

    /// <summary>What ssh has said, and what one can do.</summary>
    internal static string Explained(string computer, string words)
    {
        bool Says(string what) => words.Contains(what, StringComparison.OrdinalIgnoreCase);
        var hand = $"“ssh {computer}”";
        if (Says("IDENTIFICATION HAS CHANGED")) return $"{computer} has shown another key than the last time. It may have been set up anew, or it is not the computer that you mean. Type {hand} in a terminal to see more.";
        if (Says("Host key verification failed")) return $"ssh does not know {computer} yet. Type {hand} in a terminal once, and look there whether it is the right computer.";
        if (Says("Permission denied") || Says("Too many authentication failures"))
            return $"{computer} does not let you in without a password, and ssh cannot ask for one here. It needs a key: {(OperatingSystem.IsWindows() ? "ssh-keygen makes one, and its public part goes into .ssh/authorized_keys there" : $"ssh-keygen makes one, and “ssh-copy-id {computer}” takes it there")}. When the key has a passphrase, “ssh-add” tells it to ssh. As soon as {hand} asks for nothing in a terminal, it works here too.";
        if (Says("Could not resolve hostname")) return $"{computer} was not found in the network. The name may be wrong, or the computer is switched off.";
        // On macOS and Windows nothing listens for ssh until one wants it.
        const string Server = "“Remote Login” in the settings of macOS, the optional feature “OpenSSH Server” on Windows, sshd on Linux";
        if (Says("Connection refused")) return $"{computer} does not take connections over ssh. The server for that has to run there: {Server}.";
        if (Says("timed out")) return $"{computer} does not answer. It may be switched off, or the server for ssh does not run there: {Server}.";
        var last = words.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return $"{computer} cannot be reached{(last == null ? "" : $": {last.TrimEnd('.')}")}.";
    }
}
