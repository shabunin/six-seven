using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace SixSeven.Program.Tests;

/// <summary>The program as it was built. Each time it is started it is a process of its own.</summary>
internal static class BuiltProgram
{
    public const string Window = "SixSeven", Scripts = "SixSeven.Scripts";

    /// <summary>The build has written down where it is. On another computer the variable says it.</summary>
    public static string Folder { get; } = Environment.GetEnvironmentVariable("SIXSEVEN_PROGRAM") ?? typeof(BuiltProgram).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "Program").Value!;

    /// <summary>The small script by which it is found over ssh.</summary>
    public static string Word => OperatingSystem.IsWindows() ? "come.cmd" : "come";

    public static ProcessStartInfo How(string program, params string[] arguments) =>
        new(Path.Combine(Folder, OperatingSystem.IsWindows() ? program + ".exe" : program), arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };

    /// <summary>Starts it, and does not wait for its end. What it says is not looked at.</summary>
    public static Process Start(ProcessStartInfo how)
    {
        var p = Process.Start(how)!;
        p.StandardInput.Close();
        p.OutputDataReceived += (_, _) => { };
        p.ErrorDataReceived += (_, _) => { };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    /// <summary>What is no UTF-8 is an error, and a BOM stays in the text. Process itself would take it out without a word.</summary>
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Runs it to its end. What it reads and writes is UTF-8 on every system.</summary>
    /// <param name="input">What it gets from the standard input.</param>
    public static async Task<(int Code, string Output, string Errors)> Run(ProcessStartInfo how, string input = "")
    {
        how.StandardInputEncoding = Utf8;
        using var p = Process.Start(how)!;
        var (output, errors) = (Read(p.StandardOutput), Read(p.StandardError));
        await p.StandardInput.WriteAsync(input);
        p.StandardInput.Close();
        using var most = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await p.WaitForExitAsync(most.Token); }
        catch (OperationCanceledException) { p.Kill(true); throw new TimeoutException($"{how.FileName} {string.Join(' ', how.ArgumentList)} does not end."); }
        return (p.ExitCode, await output, await errors);

        static async Task<string> Read(StreamReader from)
        {
            var all = new MemoryStream();
            await from.BaseStream.CopyToAsync(all);
            return Utf8.GetString(all.ToArray()).ReplaceLineEndings("\n");
        }
    }
}
