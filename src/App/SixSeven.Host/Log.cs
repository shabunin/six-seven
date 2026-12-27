using System.Collections.ObjectModel;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;

namespace SixSeven.Host;

public sealed record LogLine(DateTime Time, string Source, string Level, string Text)
{
    /// <summary>The desktop that it comes from, when that is not the one of the user: an agent works in an app there.</summary>
    public Portable.Windows.Stage? Stage { get; init; }
    /// <summary>The first line: a list of them stays a list, also when some tell where they come from.</summary>
    public string Short => HasMore ? Text.TrimStart().Split('\n')[0].TrimEnd() + " …" : Text.Trim();
    public bool HasMore => Text.Trim().Contains('\n', StringComparison.Ordinal);
    public string Clock => Time.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>What apps write into the log of ETS, what of the SDK they miss here, and what goes wrong in them.</summary>
public static class Log
{
    private static readonly Lock Gate = new();
    private static readonly List<LogLine> All = [];

    static Log()
    {
        Logger.Written += (name, level, text, e) => Write(name, level, e == null ? text : $"{text}\n{e}");
        Portable.WindowsLibraries.Silent += (library, functions) => Write("Windows", "GAP", $"{library}: {string.Join(", ", functions)} not supported on this system.");
        SdkGap.Missed += member => Write("SDK", "GAP", $"{member} is not supported yet.");
    }

    public static event Action<LogLine>? Written;
    public static IReadOnlyList<LogLine> Lines { get { lock (Gate) return [.. All]; } }

    public static void Write(string source, string level, string text)
    {
        var stage = Portable.Windows.Desktop.IsAlone ? null : Portable.Windows.Desktop.Asking.Host as Portable.Windows.Stage;
        // The same app may be open for the user as well.
        var line = new LogLine(DateTime.Now, stage is { Name.Length: > 0 } ? $"{source}, {stage.Name}" : source, level, text) { Stage = stage };
        lock (Gate) All.Add(line);
        Written?.Invoke(line);
    }

    /// <summary>What went wrong, without the wrapping that reflection and data binding put around it.</summary>
    public static string Explain(Exception e)
    {
        while (e is System.Reflection.TargetInvocationException or TypeInitializationException or System.Windows.Markup.XamlParseException && e.InnerException is { } inner) e = inner;
        return e switch
        {
            FileNotFoundException { FileName: { } f } when f.Contains("Culture=", StringComparison.Ordinal) => $"The app requires the library {f.Split(',')[0]}, which is missing.",
            TypeLoadException t => $"The app requires the type {t.TypeName}, which is missing.",
            MissingMemberException m => $"The app requires a member that is missing. {m.Message}",
            // A call of the window system that failed without a reason: its text on Linux is "Success".
            System.ComponentModel.Win32Exception { NativeErrorCode: 0 } => "A call of the window system failed. See the panel Messages for details.",
            _ => e.Message,
        };
    }
}
