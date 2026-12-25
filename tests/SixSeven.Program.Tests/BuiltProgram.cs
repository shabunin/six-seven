using System.Diagnostics;
using System.Reflection;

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

    /// <summary>Runs it to its end.</summary>
    public static async Task<(int Code, string Output, string Errors)> Run(ProcessStartInfo how)
    {
        using var p = Process.Start(how)!;
        p.StandardInput.Close();
        var (output, errors) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        using var most = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await p.WaitForExitAsync(most.Token); }
        catch (OperationCanceledException) { p.Kill(true); throw new TimeoutException($"{how.FileName} {string.Join(' ', how.ArgumentList)} does not end."); }
        return (p.ExitCode, (await output).ReplaceLineEndings("\n"), (await errors).ReplaceLineEndings("\n"));
    }
}
