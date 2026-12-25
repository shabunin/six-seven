using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SixSeven.Tui;

/// <summary>
/// Where the fields of the C struct termios are and what its flags are, which no two systems agree
/// on. The struct is kept as bytes: more of them than any system fills.
/// </summary>
/// <param name="FlagSize">The size of tcflag_t. The four words of flags, for input, output, control and local modes, are the first fields.</param>
/// <param name="ControlChars">The offset of c_cc.</param>
internal sealed record Termios(
    int FlagSize, int ControlChars, int VMin, int VTime,
    ulong InputOff, ulong OutputOff, ulong ControlOff, ulong ControlOn, ulong LocalOff)
{
    /// <summary>More than sizeof(struct termios): 60 on Linux and 72 on macOS.</summary>
    public const int BufferSize = 256;

    /// <summary>
    /// Linux, on x64 and arm64, with glibc and with musl:
    /// tcflag_t is 32 bits, and c_line, a byte, is before c_cc.
    /// </summary>
    public static Termios Linux { get; } = new(
        FlagSize: 4, ControlChars: 17, VMin: 6, VTime: 5,
        InputOff: 0x1 | 0x2 | 0x8 | 0x20 | 0x40 | 0x80 | 0x100 | 0x400, // IGNBRK BRKINT PARMRK ISTRIP INLCR IGNCR ICRNL IXON
        OutputOff: 0x1, // OPOST
        ControlOff: 0x30 | 0x100, // CSIZE PARENB
        ControlOn: 0x30, // CS8
        LocalOff: 0x8 | 0x40 | 0x2 | 0x1 | 0x8000); // ECHO ECHONL ICANON ISIG IEXTEN

    /// <summary>macOS, on x64 and arm64: tcflag_t is an unsigned long, 64 bits, and there is no c_line.</summary>
    public static Termios MacOS { get; } = new(
        FlagSize: 8, ControlChars: 32, VMin: 16, VTime: 17,
        InputOff: 0x1 | 0x2 | 0x8 | 0x20 | 0x40 | 0x80 | 0x100 | 0x200, // the same flags; IXON is another bit
        OutputOff: 0x1,
        ControlOff: 0x300 | 0x1000,
        ControlOn: 0x300,
        LocalOff: 0x8 | 0x10 | 0x100 | 0x80 | 0x400);

    /// <summary>That of this system, or null if it is not known.</summary>
    public static Termios? Current { get; } =
        RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64) ? null
        : OperatingSystem.IsLinux() ? Linux
        : OperatingSystem.IsMacOS() ? MacOS
        : null;

    /// <summary>
    /// Has keys come at once and as they are, with no echo: the system makes no lines of them, no
    /// signals and no other characters, and leaves what is written as it is.
    /// </summary>
    public void MakeRaw(Span<byte> termios)
    {
        Change(termios, 0, InputOff, 0);
        Change(termios, 1, OutputOff, 0);
        Change(termios, 2, ControlOff, ControlOn);
        Change(termios, 3, LocalOff, 0);
        termios[ControlChars + VMin] = 1;
        termios[ControlChars + VTime] = 0;
    }

    private void Change(Span<byte> termios, int word, ulong off, ulong on)
    {
        var field = termios.Slice(word * FlagSize, FlagSize);
        // Both systems are little-endian on the processors that they are supported on here.
        if (FlagSize == 8)
            BinaryPrimitives.WriteUInt64LittleEndian(field, BinaryPrimitives.ReadUInt64LittleEndian(field) & ~off | on);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(field, BinaryPrimitives.ReadUInt32LittleEndian(field) & ~(uint)off | (uint)on);
    }
}
