using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace Portable.Fonts;

/// <summary>The bytes of a font file. A file on the disk is mapped, so that only what is read of it takes memory.</summary>
public sealed unsafe class FontBytes
{
    private readonly MemoryMappedFile? _map;
    private readonly MemoryMappedViewAccessor? _view;

    /// <summary>Where the file is, as the app knows it.</summary>
    public string Source { get; }
    /// <summary>The path on the disk; null where the font came out of the resources of an app.</summary>
    public string? Path { get; }
    public byte* Data { get; }
    public int Length { get; }

    public FontBytes(string path, string? source = null)
    {
        (Path, Source) = (path, source ?? path);
        Length = checked((int)new FileInfo(path).Length);
        if (Length == 0) throw new InvalidDataException($"{path} is empty.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        _map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, true);
        _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        byte* data = null;
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref data);
        Data = data + _view.PointerOffset;
    }

    /// <summary>Fonts stay for as long as the app runs, and so do these bytes.</summary>
    public FontBytes(Stream stream, string source)
    {
        Source = source;
        Length = checked((int)stream.Length);
        Data = (byte*)NativeMemory.Alloc((nuint)Length);
        stream.ReadExactly(new Span<byte>(Data, Length));
    }

    /// <summary>A font without a file.</summary>
    internal FontBytes(string source, bool hasNone) => Source = source;

    public ReadOnlySpan<byte> Span => new(Data, Length);

    private uint At(int offset) => offset + 4 <= Length ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(Span[offset..]) : 0;

    public bool IsCollection => At(0) == 0x74746366;
    /// <summary>How many fonts there are in the file; none where it is not a font at all.</summary>
    public int Count => IsCollection ? (int)At(8) : At(0) is 0x00010000 or 0x4F54544F or 0x74727565 ? 1 : 0;
    internal int Directory(int index) => IsCollection ? (int)At(12 + 4 * index) : 0;
}
