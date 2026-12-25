using System.Buffers.Binary;

namespace MS.Internal;

public static class TrueTypeSubsetter
{
    /// <summary>The font by itself for a document in which it is embedded. All glyphs stay in it, so the document is larger than with Windows but shows the same.</summary>
    internal static unsafe byte[] ComputeSubset(void* fontData, int fileSize, Uri sourceUri, int directoryOffset, ushort[] glyphArray)
    {
        ReadOnlySpan<byte> all = new(fontData, fileSize);
        if (directoryOffset == 0) return all.ToArray();
        // One font of a collection: its tables are put behind a directory of their own.
        int count = BinaryPrimitives.ReadUInt16BigEndian(all[(directoryOffset + 4)..]);
        var directory = all.Slice(directoryOffset, 12 + 16 * count).ToArray();
        using var result = new MemoryStream();
        result.Write(directory);
        for (var i = 0; i < count; i++)
        {
            var record = directory.AsSpan(12 + 16 * i, 16);
            var table = all.Slice(BinaryPrimitives.ReadInt32BigEndian(record[8..]), BinaryPrimitives.ReadInt32BigEndian(record[12..]));
            BinaryPrimitives.WriteInt32BigEndian(record[8..], (int)result.Position);
            result.Write(table);
            result.Write(stackalloc byte[(4 - table.Length % 4) % 4]);
        }
        result.Position = 0;
        result.Write(directory);
        return result.ToArray();
    }
}
