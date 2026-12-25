using System.Buffers;
using System.Text;

namespace SixSeven.Tui;

/// <summary>
/// Cuts the bytes of a terminal into characters, escape sequences and whole pastes. What is split
/// between reads is held back until the rest of it comes.
/// </summary>
internal sealed class InputTokenizer
{
    // Bounds the memory that one paste may take. What is beyond it is dropped, never typed.
    internal const int MaxPaste = 64 << 20;

    private const int MaxSequence = 64;

    internal static ReadOnlySpan<byte> PasteStart => "\e[200~"u8;
    internal static ReadOnlySpan<byte> PasteEnd => "\e[201~"u8;

    private byte[] _pending = [];
    private ArrayBufferWriter<byte>? _paste;
    private bool _pasteOverflow;

    /// <summary>A token: the bytes of a key or of a sequence, or the text of a paste.</summary>
    public delegate void Sink(ReadOnlySpan<byte> token, bool isPaste);

    /// <summary>A sequence that has begun is held back.</summary>
    public bool Waiting => _pending.Length > 0 || _paste is not null;

    /// <summary>A paste has begun and not ended.</summary>
    public bool Pasting => _paste is not null;

    public void Feed(ReadOnlySpan<byte> chunk, Sink sink)
    {
        if (_pending.Length > 0)
        {
            chunk = (byte[])[.. _pending, .. chunk];
            _pending = [];
        }
        while (!chunk.IsEmpty)
        {
            if (_paste is not null)
            {
                chunk = FeedPaste(chunk, sink);
                continue;
            }
            int length = NextToken(chunk);
            if (length == 0)
            {
                _pending = chunk.ToArray();
                return;
            }
            var token = chunk[..length];
            chunk = chunk[length..];
            if (token.SequenceEqual(PasteStart))
            {
                _paste = new ArrayBufferWriter<byte>();
                _pasteOverflow = false;
            }
            else
            {
                sink(token, false);
            }
        }
    }

    /// <summary>Takes what belongs to the paste, and returns what follows it.</summary>
    private ReadOnlySpan<byte> FeedPaste(ReadOnlySpan<byte> chunk, Sink sink)
    {
        int end = chunk.IndexOf(PasteEnd);
        // What may be the beginning of the end is held back, for the next read to tell.
        int length = end >= 0 ? end : chunk.Length - BeginningOfEnd(chunk);
        var text = chunk[..length];
        _pasteOverflow |= _paste!.WrittenCount + text.Length > MaxPaste;
        if (!_pasteOverflow)
            _paste.Write(text);
        if (end < 0)
        {
            _pending = chunk[length..].ToArray();
            return default;
        }
        EndPaste(sink);
        return chunk[(end + PasteEnd.Length)..];
    }

    private static int BeginningOfEnd(ReadOnlySpan<byte> chunk)
    {
        for (int n = Math.Min(chunk.Length, PasteEnd.Length - 1); n > 0; n--)
        {
            if (chunk[^n..].SequenceEqual(PasteEnd[..n]))
                return n;
        }
        return 0;
    }

    private void EndPaste(Sink sink)
    {
        var paste = _paste!;
        _paste = null;
        sink(paste.WrittenSpan, true);
    }

    /// <summary>Lets go of what is held back, after a pause: the Esc key alone, or a paste whose end has not come.</summary>
    public void Flush(Sink sink)
    {
        var rest = _pending;
        _pending = [];
        if (_paste is not null)
        {
            if (!_pasteOverflow)
                _paste.Write(rest);
            EndPaste(sink);
        }
        else if (rest.Length > 0)
        {
            sink(rest, false);
        }
    }

    /// <summary>The length of the first token, or 0 if not all of it is there.</summary>
    private static int NextToken(ReadOnlySpan<byte> b)
    {
        if (b[0] != 0x1b)
            return RuneLength(b);
        if (b.Length == 1)
            return 0;
        switch (b[1])
        {
            case (byte)'[':
                if (b.Length > 2 && b[2] == '[') // the Linux console: ESC [ [ A is F1
                    return b.Length > 3 ? 4 : 0;
                for (int i = 2; i < b.Length; i++)
                {
                    if (b[i] is >= 0x40 and <= 0x7e)
                        return i + 1;
                    if (b[i] < 0x20 || i >= MaxSequence)
                        return i; // not a sequence
                }
                return 0;
            case (byte)'O':
                if (b.Length < 3)
                    return 0;
                return b[2] < 0x20 ? 2 : 3; // Alt+O and another key, or a key
            case 0x1b:
                return 1;
            default: // Alt and a key
                int length = RuneLength(b[1..]);
                return length == 0 ? 0 : 1 + length;
        }
    }

    // Bytes that are no UTF-8 are tokens of their own.
    private static int RuneLength(ReadOnlySpan<byte> b) =>
        Rune.DecodeFromUtf8(b, out _, out int length) == OperationStatus.NeedMoreData ? 0 : length;
}
