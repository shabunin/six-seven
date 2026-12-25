using System.Buffers.Binary;
using System.Text;

namespace Portable.Printing;

/// <summary>
/// The settings of a printer as Windows hands them around: DEVMODEW. The code of WPF knows them in this form, so they have it on
/// every system.
/// </summary>
public readonly struct DeviceMode(byte[] bytes)
{
    public const int Size = 220;
    [Flags] public enum Field : uint { Orientation = 1, PaperSize = 2, PaperLength = 4, PaperWidth = 8, Scale = 0x10, Nup = 0x40, Copies = 0x100, Source = 0x200, Quality = 0x400, Color = 0x800, Duplex = 0x1000, YResolution = 0x2000, Collate = 0x8000, Form = 0x10000 }

    public byte[] Bytes { get; } = bytes;

    /// <summary>A copy of those that somebody has in memory.</summary>
    public static unsafe DeviceMode At(byte* from) => new(new ReadOnlySpan<byte>(from, Size).ToArray());

    private short Read(int at) => BinaryPrimitives.ReadInt16LittleEndian(Bytes.AsSpan(at));
    private void Write(int at, int value, Field field)
    {
        BinaryPrimitives.WriteInt16LittleEndian(Bytes.AsSpan(at), (short)value);
        Fields |= field;
    }
    private void Write(int at, int most, string text)
    {
        var place = Bytes.AsSpan(at, 2 * most);
        place.Clear();
        Encoding.Unicode.GetBytes(text.AsSpan(0, Math.Min(text.Length, most - 1)), place);
    }

    public Field Fields { get => (Field)BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(72)); set => BinaryPrimitives.WriteUInt32LittleEndian(Bytes.AsSpan(72), (uint)value); }
    public bool IsLandscape { get => Read(76) == 2; set => Write(76, value ? 2 : 1, Field.Orientation); }
    public short PaperNumber { get => Read(78); set => Write(78, value, Field.PaperSize); }
    public short PaperLength { get => Read(80); set => Write(80, value, Field.PaperLength); }
    public short PaperWidth { get => Read(82); set => Write(82, value, Field.PaperWidth); }
    public short Scale { get => Read(84); set => Write(84, value, Field.Scale); }
    public short Copies { get => Read(86); set => Write(86, value, Field.Copies); }
    public short Source { get => Read(88); set => Write(88, value, Field.Source); }
    public short Quality { get => Read(90); set => Write(90, value, Field.Quality); }
    public bool HasColor { get => Read(92) == 2; set => Write(92, value ? 2 : 1, Field.Color); }
    /// <summary>Windows calls a sheet that is turned over its long edge "vertical", which is 2.</summary>
    public Sides Sides { get => Read(94) switch { 2 => Sides.LongEdge, 3 => Sides.ShortEdge, _ => Sides.One }; set => Write(94, (int)value + 1, Field.Duplex); }
    public short YResolution { get => Read(96); set => Write(96, value, Field.YResolution); }
    public bool IsCollated { get => Read(100) == 1; set => Write(100, value ? 1 : 0, Field.Collate); }
    public string Form { set { Write(102, 32, value); Fields |= Field.Form; } }

    public const Field Known = Field.Orientation | Field.PaperSize | Field.PaperLength | Field.PaperWidth | Field.Copies | Field.Color | Field.Duplex | Field.Collate | Field.Quality | Field.YResolution | Field.Form;

    public static DeviceMode Of(Printer p)
    {
        var d = new DeviceMode(new byte[Size]);
        d.Write(0, 32, p.Name);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Bytes.AsSpan(64), 0x0401);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Bytes.AsSpan(66), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Bytes.AsSpan(68), Size);
        d.IsLandscape = false;
        d.Take(p.Usual);
        (d.Copies, d.HasColor, d.Sides, d.IsCollated) = (1, p.HasColor, Sides.One, true);
        (d.Quality, d.YResolution) = ((short)p.Resolution, (short)p.Resolution);
        return d;
    }

    private void Take(Paper p)
    {
        (PaperNumber, PaperWidth, PaperLength) = (p.Number, (short)Math.Min(p.Width, short.MaxValue), (short)Math.Min(p.Height, short.MaxValue));
        Form = p.Name;
    }

    /// <summary>
    /// The paper that is meant. Whoever wants a size of their own often leaves the number of the usual paper beside it, and whoever
    /// names a paper leaves the size of the usual one.
    /// </summary>
    public Paper PaperOf(Printer p)
    {
        var (fields, number, w, h) = (Fields, PaperNumber, PaperWidth, PaperLength);
        var known = (fields & Field.PaperSize) != 0 && number > 0 ? p.Papers.FirstOrDefault(x => x.Number == number) : null;
        var hasSize = (fields & Field.PaperWidth) != 0 && (fields & Field.PaperLength) != 0 && w > 0 && h > 0;
        if (!hasSize || known != null && (Paper.Of([known], w, h) ?? Paper.Of([p.Usual], w, h)) != null) return known ?? p.Usual;
        return Paper.Of(p.Papers, w, h) ?? new(256, $"{w / 10}x{h / 10}mm", Math.Min(w, h), Math.Max(w, h));
    }

    /// <summary>Puts right what this printer cannot do.</summary>
    public void Fit(Printer p)
    {
        Take(PaperOf(p));
        if (Copies < 1) Copies = 1;
        if (Copies > p.MostCopies) Copies = (short)p.MostCopies;
        if (!p.HasColor) HasColor = false;
        if (!p.HasTwoSides) Sides = Sides.One;
    }
}
