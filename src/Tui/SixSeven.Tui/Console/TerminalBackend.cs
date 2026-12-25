namespace SixSeven.Tui;

internal enum ReadResult
{
    Data,

    /// <summary>Nothing has come in the time that was given.</summary>
    Timeout,

    /// <summary>The size may be another.</summary>
    Resized,

    /// <summary><see cref="TerminalBackend.Wake"/> was called.</summary>
    Woken,

    /// <summary>The terminal is gone.</summary>
    Closed,
}

/// <summary>What a <see cref="Terminal"/> needs of the system.</summary>
internal abstract class TerminalBackend : IDisposable
{
    /// <summary>The size that is taken where the terminal does not tell its own.</summary>
    protected static readonly (int, int) DefaultSize = (80, 24);

    public static TerminalBackend Create() => OperatingSystem.IsWindows() ? new WindowsBackend() : new UnixBackend();

    /// <summary>Why there is no terminal to use, or null.</summary>
    public abstract string? WhyNotInteractive();

    public abstract (int Cols, int Rows) GetSize();

    /// <summary>Has keys come as they are typed, with none taken by the system, and escape sequences be understood.</summary>
    public abstract void EnterRawMode();

    /// <summary>Gives back the mode from before <see cref="EnterRawMode"/>, and drops what was typed and not read.</summary>
    public abstract void RestoreMode();

    /// <param name="timeoutMs">How long to wait, or -1.</param>
    public abstract ReadResult Read(Span<byte> buffer, int timeoutMs, out int count);

    /// <summary>Has a <see cref="Read"/> that waits, or the next one, return at once.</summary>
    public abstract void Wake();

    /// <exception cref="IOException">The terminal is gone.</exception>
    public abstract void Write(ReadOnlySpan<char> text);

    public abstract void Dispose();
}
