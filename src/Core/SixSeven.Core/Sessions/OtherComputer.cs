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
        if (!IsName(computer)) throw new IOException($"“{computer}” is not a valid computer name.");
        foreach (var command in Known.TryRemove(computer, out var known) ? new[] { known, Usual, InPowerShell }.Distinct() : [Usual, InPowerShell])
            if (Start(computer, command, cancel) is { } line) { Known[computer] = command; return line; }
        throw new IOException($"The program was not found on {computer}. Start it there once, in this version or a newer one, or add its folder to PATH.");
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
        catch (Win32Exception) { throw new IOException($"ssh is not installed on this computer.{(OperatingSystem.IsWindows() ? " Install the optional feature “OpenSSH Client” of Windows." : "")}"); }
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
            if (!version.Wait(Patience, cancel)) throw new IOException($"{computer} does not respond.");
            if (version.Result == SessionRelay.Version) return Over(ssh);
            if (version.Result != null) throw new IOException($"The program on {computer} has an incompatible version.");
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
        if (Says("IDENTIFICATION HAS CHANGED")) return $"The host key of {computer} has changed. The computer was set up again, or it is a different computer. Run {hand} in a terminal for details.";
        if (Says("Host key verification failed")) return $"The host key of {computer} is unknown. Run {hand} in a terminal once and verify the key.";
        if (Says("Permission denied") || Says("Too many authentication failures"))
            return $"{computer} did not accept the sign-in. A password cannot be entered here. Set up sign-in with a key: {(OperatingSystem.IsWindows() ? "create one with “ssh-keygen” and add its public part to .ssh/authorized_keys there" : $"create one with “ssh-keygen” and copy it with “ssh-copy-id {computer}”")}. Add a key with a passphrase to ssh-agent with “ssh-add”. {hand} must connect in a terminal without a prompt.";
        if (Says("Could not resolve hostname")) return $"{computer} was not found in the network. Check the name and whether the computer is switched on.";
        // On macOS and Windows nothing listens for ssh until one wants it.
        const string Server = "“Remote Login” in the settings of macOS, the optional feature “OpenSSH Server” on Windows, sshd on Linux";
        if (Says("Connection refused")) return $"{computer} refuses ssh connections. An ssh server is required there: {Server}.";
        if (Says("timed out")) return $"{computer} does not respond. It is switched off, or no ssh server is running there: {Server}.";
        var last = words.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return $"{computer} cannot be reached{(last == null ? "" : $": {last.TrimEnd('.')}")}.";
    }
}
