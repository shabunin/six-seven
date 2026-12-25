using Knx.Ets.Sdk;
using SixSeven.Bus;
using SixSeven.Scripting.Api;

namespace SixSeven.Scripting;

/// <summary>What becomes of the changes of a run.</summary>
public enum ScriptMode
{
    /// <summary>All is taken back at the end: it only shows what would happen.</summary>
    Trial,
    /// <summary>They stay, as one step that can be undone. When the script fails, none of them stays.</summary>
    Apply,
}

/// <summary>How much a script may take.</summary>
public sealed record ScriptLimits
{
    public TimeSpan Time { get; init; } = TimeSpan.FromMinutes(1);
    /// <summary>How much more memory the process may have than before the run.</summary>
    public long Memory { get; init; } = 1L << 30;
    /// <summary>How long it may wait for the bus or in wait(). That does not count as time of its own.</summary>
    public TimeSpan Waiting { get; init; } = TimeSpan.FromMinutes(10);
    public int Lines { get; init; } = 10_000;
    /// <summary>The letters of all files together.</summary>
    public long Files { get; init; } = 100_000_000;
}

/// <summary>What may be done on the bus. Each one includes those above it, so compare them by their order.</summary>
public enum BusAccess
{
    None,
    /// <summary>It may listen and ask, and changes nothing there.</summary>
    Read,
    /// <summary>It may send values and restart devices too, but not in a trial.</summary>
    Write,
}

/// <summary>Something that a script does on the bus, and that cannot be taken back.</summary>
/// <param name="Deed">Whether it sends a value or changes a device.</param>
public sealed record BusWish(BusDeed Deed, BusPart Part)
{
    /// <summary>Whether both do the same to the same.</summary>
    internal bool Is(BusWish o) => (Deed, Part.Address, Part.IsGroup, Part.IsShort, Part.Text) == (o.Deed, o.Part.Address, o.Part.IsGroup, o.Part.IsShort, o.Part.Text) && Part.Value.AsSpan().SequenceEqual(o.Part.Value);
}

/// <summary>An agent has to ask a person before its script changes something on the bus.</summary>
/// <param name="Allowed">What they have allowed before the run, each for one time. The script asks for all else when it comes to it.</param>
/// <param name="IsWaiting">Is told when a person is asked, and when they have answered. That can take long.</param>
public sealed record ScriptAsking(IReadOnlyList<BusWish> Allowed, Action<bool>? IsWaiting = null);

/// <summary>A script to run.</summary>
public sealed record ScriptRequest(string Code)
{
    /// <summary>What the undo step and the messages call it.</summary>
    public string Name { get; init; } = "script";
    /// <summary>Where the script is kept. What it imports is looked for from there, see <see cref="SavedScripts.Find"/>. Null for code that is kept nowhere.</summary>
    public ScriptPlace? Place { get; init; }
    public ScriptMode Mode { get; init; } = ScriptMode.Trial;
    /// <summary>Values for the parameters in its header. A text is good for each type.</summary>
    public IReadOnlyDictionary<string, object?> Parameters { get; init; } = new Dictionary<string, object?>();
    /// <summary>What is selected in the program.</summary>
    public IReadOnlyList<DomObject> Selection { get; init; } = [];
    public BusAccess Bus { get; init; }
    /// <summary>Why it may not use the bus, when that is another reason than that nobody has allowed it here.</summary>
    public string? WhyNoBus { get; init; }
    /// <summary>For a script that has to ask on the bus. Null when it need not.</summary>
    public ScriptAsking? Asking { get; init; }
    /// <summary>Tables are written with as few letters as possible. An agent does not need straight columns.</summary>
    public bool IsShort { get; init; }
    public ScriptLimits Limits { get; init; } = new();
    public CancellationToken Cancellation { get; init; }
    /// <summary>Called some times each second while the script runs, on its thread: a window can stay alive in it.</summary>
    public Action? Pulse { get; init; }
    /// <summary>For somebody who wants to stop on the way and look around. The script is slower with it.</summary>
    public ScriptDebug? Debug { get; init; }
    /// <summary>Called for each line of the log when it is written.</summary>
    public Action<ScriptLine>? Written { get; init; }
    /// <summary>Called when the script empties the log.</summary>
    public Action? Cleared { get; init; }
}

public enum LineKind { Info, Warning, Error }

/// <summary>A line of the log.</summary>
public sealed record ScriptLine(LineKind Kind, string Text);

/// <summary>A file that a script has made.</summary>
public sealed record ScriptFile(string Name, string Text)
{
    /// <summary>Writes it to the disk. A table gets the mark that Excel knows UTF-8 by: without it all but English letters are lost there.</summary>
    public void SaveTo(string path) => File.WriteAllText(path, Text, new System.Text.UTF8Encoding(Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)));
}

public enum ScriptErrorKind
{
    /// <summary>It cannot be read as JavaScript.</summary>
    Syntax,
    /// <summary>Something went wrong while it ran.</summary>
    Failed,
    /// <summary>Its parameters do not fit.</summary>
    Parameters,
    /// <summary>It took more time or memory than it may.</summary>
    Limit,
    /// <summary>The user has stopped it.</summary>
    Stopped,
}

/// <summary>Why a script has failed, and where.</summary>
/// <param name="File">The key of the saved script that it happened in, when that is another one.</param>
/// <param name="Line">Counted from 1; 0 when it is not known.</param>
/// <param name="Excerpt">The line of code, with a mark below it.</param>
public sealed record ScriptError(ScriptErrorKind Kind, string Message, string? File = null, int Line = 0, int Column = 0, string Excerpt = "")
{
    public override string ToString() => $"{Message}{(Line > 0 ? $" ({(File == null ? "" : File + ", ")}line {Line})" : "")}";
}

/// <summary>What has come of a run.</summary>
public sealed record ScriptResult
{
    public required ScriptMode Mode { get; init; }
    public bool IsOk => Error == null;
    public ScriptError? Error { get; init; }
    public IReadOnlyList<ScriptLine> Lines { get; init; } = [];
    /// <summary>The changes in their order. Of very many only the first are here.</summary>
    public IReadOnlyList<ScriptChange> Changes { get; init; } = [];
    /// <summary>How many there were.</summary>
    public int ChangeCount { get; init; }
    /// <summary>How often it sent something to the bus that changes something, or would have sent it. That is not taken back when the script fails.</summary>
    public int SentCount { get; init; }
    /// <summary>What that was, one by one, or what it would have been. Of very many only the first are here.</summary>
    public IReadOnlyList<BusWish> ToBus { get; init; } = [];
    /// <summary>The project is another now.</summary>
    public bool IsApplied => Mode == ScriptMode.Apply && IsOk && ChangeCount > 0;
    public IReadOnlyList<ScriptFile> Files { get; init; } = [];
    /// <summary>The value of the last line, or what the script returns or exports as default; null when it has none.</summary>
    public string? Value { get; init; }
    /// <summary>The value of a line in a console, to be looked at more closely.</summary>
    public ScriptValue? Object { get; init; }
    /// <summary>The value as JSON.</summary>
    public string? Json { get; init; }
    public TimeSpan Elapsed { get; init; }
}
