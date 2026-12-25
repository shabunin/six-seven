#nullable enable
extern alias real;

using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security;
using Real = real::System.Diagnostics.Process;

namespace System.Diagnostics;

/// <summary>A process, but one that opens links, folders and documents too when an app only says their name, as it was with .NET Framework.</summary>
public class Process : Real
{
    public new bool Start()
    {
        Fit(StartInfo);
        // While an agent works with the app, nothing is opened on the screen of the user.
        if (StartInfo.UseShellExecute && Portable.Windows.Desktop.Apart is { } stage)
        {
            stage.Open(StartInfo.FileName);
            return false;
        }
        return base.Start();
    }

    public static new Process? Start(ProcessStartInfo startInfo)
    {
        var p = new Process { StartInfo = startInfo ?? throw new ArgumentNullException(nameof(startInfo)) };
        return p.Start() ? p : null;
    }

    public static new Process? Start(string fileName) => Start(new ProcessStartInfo(fileName));
    public static new Process? Start(string fileName, string arguments) => Start(new ProcessStartInfo(fileName, arguments));
    public static new Process? Start(string fileName, string userName, SecureString password, string domain) => Start(fileName, "", userName, password, domain);
    public static new Process? Start(string fileName, string arguments, string userName, SecureString password, string domain) =>
        Start(new ProcessStartInfo(fileName, arguments) { UserName = userName, Password = password, Domain = domain });

    public static new Process GetCurrentProcess() => Of(Real.GetCurrentProcess());
    public static new Process GetProcessById(int processId) => Of(Real.GetProcessById(processId));
    public static new Process GetProcessById(int processId, string machineName) => Of(Real.GetProcessById(processId, machineName));
    public static new Process[] GetProcesses() => [.. Real.GetProcesses().Select(Of)];
    public static new Process[] GetProcesses(string machineName) => [.. Real.GetProcesses(machineName).Select(Of)];
    public static new Process[] GetProcessesByName(string? processName) => [.. Real.GetProcessesByName(processName).Select(Of)];
    public static new Process[] GetProcessesByName(string? processName, string machineName) => [.. Real.GetProcessesByName(processName, machineName).Select(Of)];

    private static readonly ConstructorInfo? Known = typeof(Real).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
        .FirstOrDefault(c => c.GetParameters() is [{ ParameterType: var a }, { ParameterType: var b }, { ParameterType: var i }, _] && a == typeof(string) && b == typeof(bool) && i == typeof(int));

    /// <summary>The same process as an object of this class. The way to one that runs already is not public.</summary>
    private static Process Of(Real p)
    {
        if (Known == null) throw new PlatformNotSupportedException("This .NET has another Process than the one that apps were tried with.");
        using (p)
        {
            var own = (Process)RuntimeHelpers.GetUninitializedObject(typeof(Process));
            Known.Invoke(own, [p.MachineName, p.MachineName != ".", p.Id, null]);
            return own;
        }
    }

    /// <summary>Leaves to the system what is no program. An app that wants to read what a program writes means a program.</summary>
    private static void Fit(ProcessStartInfo i)
    {
        if (i.UseShellExecute || i.RedirectStandardError || i.RedirectStandardInput || i.RedirectStandardOutput || !string.IsNullOrEmpty(i.UserName)) return;
        var f = i.FileName;
        var isLink = Uri.TryCreate(f, UriKind.Absolute, out var uri) && !uri.IsFile;
        if (isLink || Directory.Exists(f) || File.Exists(f) && !IsProgram(f)) i.UseShellExecute = true;
    }

    private static bool IsProgram(string file) => OperatingSystem.IsWindows()
        ? Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".com" or ".bat" or ".cmd"
        : (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
}
