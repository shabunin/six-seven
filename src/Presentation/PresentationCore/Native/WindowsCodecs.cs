#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;
using MS.Internal;
using Portable.Imaging;
using Portable.Windows;
using Decoder = Portable.Imaging.Decoder;
using Encoder = Portable.Imaging.Encoder;

namespace Portable.Native;

/// <summary>Bytes the code above hands over under a number.</summary>
internal abstract unsafe class ByteStream
{
    public abstract int Read(Span<byte> to);
    public abstract void Write(byte[] data, int count);
    public abstract void Seek(long to);

    public byte[] ReadAll()
    {
        Seek(0);
        using var all = new MemoryStream();
        var part = new byte[81920];
        while (Read(part) is var n and > 0) all.Write(part, 0, n);
        return all.ToArray();
    }
    /// <summary>The same as a stream, for writing only.</summary>
    public Stream ForWriting() => new Writer(this);
    private sealed class Writer(ByteStream to) : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing) to.Write(GetBuffer(), (int)Length);
            base.Dispose(disposing);
        }
    }
}

internal sealed unsafe class GivenStream(StreamDescriptor given) : ByteStream, IDisposable
{
    private StreamDescriptor _given = given;
    private StreamAsIStream S => StreamAsIStream.FromSD(ref _given);
    public override int Read(Span<byte> to)
    {
        MS.Internal.HRESULT.Check(S.Read(to, out var n));
        return (int)n;
    }
    public override void Write(byte[] data, int count) => MS.Internal.HRESULT.Check(S.Write(data, (uint)count, out _));
    public override void Seek(long to) => MS.Internal.HRESULT.Check(S.Seek(to, 0, null));
    public void Dispose() => _given.pfnDispose(ref _given);
}

internal sealed unsafe class MemoryBytes : ByteStream
{
    public byte* Bits;
    public int Length;
    private int _at;
    public override int Read(Span<byte> to)
    {
        var n = Math.Min(to.Length, Length - _at);
        new ReadOnlySpan<byte>(Bits + _at, n).CopyTo(to);
        _at += n;
        return n;
    }
    public override void Write(byte[] data, int count)
    {
        data.AsSpan(0, Math.Min(count, Length - _at)).CopyTo(new(Bits + _at, Length - _at));
        _at += Math.Min(count, Length - _at);
    }
    public override void Seek(long to) => _at = (int)Math.Min(to, Length);
}

/// <summary>A picture that is only told later what it shows.</summary>
internal sealed unsafe class Later : Picture
{
    public Picture? Inner;
    private Picture P => Inner ?? throw new InvalidOperationException();
    public override int Width => P.Width;
    public override int Height => P.Height;
    public override PixelLayout Layout => P.Layout;
    public override double DpiX => P.DpiX;
    public override double DpiY => P.DpiY;
    public override Palette? Palette => P.Palette;
    public override void Copy(Area part, int stride, byte* to) => P.Copy(part, stride, to);
    public override void Read(int x, int y, int count, uint* to) => P.Read(x, y, count, to);
}

/// <summary>A picture that a class of the program makes up.</summary>
internal sealed unsafe class FromSource(BitmapSource source) : Picture
{
    // It is the source that keeps this one, not the other way round.
    private readonly WeakReference<BitmapSource> _source = new(source);
    private BitmapSource? S => _source.TryGetTarget(out var s) ? s : null;

    public override int Width => S?.PixelWidth ?? 0;
    public override int Height => S?.PixelHeight ?? 0;
    public override PixelLayout Layout => S is { } s ? PixelLayouts.Of(s.Format.Guid) : PixelLayout.Pbgra32;
    public override double DpiX => S?.DpiX ?? 96;
    public override double DpiY => S?.DpiY ?? 96;
    public override Palette? Palette => S?.Palette?.InternalPalette is { IsInvalid: false } p ? Handles.Find<Palette>(p.DangerousGetHandle()) : null;

    public override void Copy(Area part, int stride, byte* to)
    {
        if (S is not { } s || part.Width <= 0 || part.Height <= 0) return;
        // Told to an array: that is what such classes care for.
        var row = Layout.Stride(part.Width);
        var all = new byte[row * part.Height];
        s.CopyPixels(new Int32Rect(part.X, part.Y, part.Width, part.Height), all, row, 0);
        for (var y = 0; y < part.Height; y++) all.AsSpan(y * row, row).CopyTo(new(to + (long)y * stride, row));
    }

    public static nint Make(BitmapSource source) => Handles.Add(new FromSource(source));
}

/// <summary>The imaging functions of Windows.</summary>
internal static unsafe class WindowsCodecs
{
    private const int Ok = 0, Unsupported = unchecked((int)0x88982F81), NoThumbnail = unchecked((int)0x88982F44), NoPalette = unchecked((int)0x88982F45), NoComponent = unchecked((int)0x88982F50), NoProperty = unchecked((int)0x88982F40), TooSmall = unchecked((int)0x88982F8C), BadImage = unchecked((int)0x88982F60), Failed = unchecked((int)0x80004005);

    private sealed class Factory;
    private sealed record Codec(FileKind Kind, Guid Id, string Name);
    private sealed class Writer(FileKind kind) { public readonly FileKind Kind = kind; public ByteStream? To; public readonly List<Picture> Frames = []; public int Quality = 75; public Palette? Colors; }
    private sealed class FrameWriter(Writer owner) { public readonly Writer Owner = owner; public (double, double)? Resolution; public Picture? Picture; }
    private sealed class Options(Writer owner) { public readonly Writer Owner = owner; }
    private sealed record Locked(Bitmap Bitmap, Area Area);
    private sealed class Colors { public byte[] Profile = []; }

    private static T Get<T>(SafeHandle h) where T : class => Handles.Get<T>(h.DangerousGetHandle());
    private static nint Add(object o) => Handles.Add(o);
    private static Palette? PaletteOf(SafeHandle h) => h is { IsInvalid: false } ? Handles.Find<Palette>(h.DangerousGetHandle()) : null;

    private static int Tell(string text, uint room, StringBuilder? to, out uint length)
    {
        length = (uint)text.Length + 1;
        if (to == null || room == 0) return Ok;
        if (room < length) return TooSmall;
        to.Clear().Append(text);
        return Ok;
    }

    public static int WICCreateImagingFactory_Proxy(uint version, out IntPtr factory) { factory = Add(new Factory()); return Ok; }

    // Streams.

    public static int IWICImagingFactory_CreateStream_Proxy(IntPtr factory, out IntPtr stream) { stream = Add(new MemoryBytes()); return Ok; }
    public static int IWICStream_InitializeFromMemory_Proxy(IntPtr stream, IntPtr bits, uint size) { var s = Handles.Get<MemoryBytes>(stream); s.Bits = (byte*)bits; s.Length = (int)size; return Ok; }
    public static int IWICStream_InitializeFromIStream_Proxy(IntPtr stream, IntPtr from)
    {
        // It only stands between, so what is read is the whole of it.
        var all = Handles.Get<ByteStream>(from).ReadAll();
        var s = Handles.Get<MemoryBytes>(stream);
        s.Bits = (byte*)NativeMemory.Alloc((nuint)Math.Max(all.Length, 1));
        all.CopyTo(new Span<byte>(s.Bits, s.Length = all.Length));
        return Ok;
    }

    // Reading files.

    private static int Open(byte[] file, out IntPtr decoder)
    {
        decoder = 0;
        Decoder? d;
        try { d = Decoder.Open(file); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException) { return BadImage; }
        if (d == null) return NoComponent;
        decoder = Add(d);
        return Ok;
    }
    public static int IWICImagingFactory_CreateDecoderFromStream_Proxy(IntPtr factory, IntPtr stream, ref Guid vendor, uint flags, out IntPtr decoder) => Open(Handles.Get<ByteStream>(stream).ReadAll(), out decoder);
    public static int IWICImagingFactory_CreateDecoderFromFileHandle_Proxy(IntPtr factory, SafeFileHandle file, ref Guid vendor, uint flags, out IntPtr decoder)
    {
        var all = new byte[RandomAccess.GetLength(file)];
        for (var at = 0; at < all.Length;)
        {
            var n = RandomAccess.Read(file, all.AsSpan(at), at);
            if (n == 0) break;
            at += n;
        }
        return Open(all, out decoder);
    }
    public static int IWICBitmapDecoder_GetDecoderInfo_Proxy(SafeMILHandle h, out SafeMILHandle info)
    {
        var k = Get<Decoder>(h).Kind;
        info = new(Add(new Codec(k, k.Decoder, k.Name + " Decoder")));
        return Ok;
    }
    public static int IWICBitmapDecoder_GetFrameCount_Proxy(SafeMILHandle h, out uint count) { count = (uint)Get<Decoder>(h).Frames.Count; return Ok; }
    public static int IWICBitmapDecoder_GetFrame_Proxy(SafeMILHandle h, uint index, out IntPtr frame)
    {
        var all = Get<Decoder>(h).Frames;
        frame = 0;
        if (index >= all.Count) return unchecked((int)0x88982F62);
        frame = Add(all[(int)index]);
        return Ok;
    }
    public static int IWICBitmapDecoder_CopyPalette_Proxy(SafeMILHandle h, SafeMILHandle palette) => Get<Decoder>(h).Frames is { Count: > 0 } all ? Copy(all[0], palette) : NoPalette;
    public static int IWICBitmapDecoder_GetColorContexts_Proxy(SafeMILHandle h, uint count, IntPtr[] to, out uint actual) { actual = 0; return Ok; }
    public static int IWICBitmapDecoder_GetMetadataQueryReader_Proxy(SafeMILHandle h, out IntPtr reader) { reader = 0; return Unsupported; }
    public static int IWICBitmapDecoder_GetPreview_Proxy(SafeMILHandle h, out IntPtr picture) { picture = 0; return Unsupported; }
    public static int IWICBitmapDecoder_GetThumbnail_Proxy(SafeMILHandle h, out IntPtr picture) { picture = 0; return NoThumbnail; }
    public static int IWICBitmapFrameDecode_GetColorContexts_Proxy(SafeMILHandle h, uint count, IntPtr[] to, out uint actual) { actual = 0; return Ok; }
    public static int IWICBitmapFrameDecode_GetMetadataQueryReader_Proxy(SafeMILHandle h, out IntPtr reader) { reader = 0; return Unsupported; }
    public static int IWICBitmapFrameDecode_GetThumbnail_Proxy(SafeMILHandle h, out IntPtr picture) { picture = 0; return NoThumbnail; }

    // What is known about a kind of file.

    public static int IWICComponentInfo_GetCLSID_Proxy(SafeMILHandle h, out Guid id) { id = Get<Codec>(h).Id; return Ok; }
    public static int IWICComponentInfo_GetFriendlyName_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell(Get<Codec>(h).Name, room, to, out length);
    public static int IWICComponentInfo_GetAuthor_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell("", room, to, out length);
    public static int IWICComponentInfo_GetVersion_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell("1.0.0.0", room, to, out length);
    public static int IWICComponentInfo_GetSpecVersion_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell("1.0.0.0", room, to, out length);
    public static int IWICBitmapCodecInfo_GetContainerFormat_Proxy(SafeMILHandle h, out Guid id) { id = Get<Codec>(h).Kind.Container; return Ok; }
    public static int IWICBitmapCodecInfo_GetDeviceManufacturer_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell("", room, to, out length);
    public static int IWICBitmapCodecInfo_GetDeviceModels_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell("", room, to, out length);
    public static int IWICBitmapCodecInfo_GetFileExtensions_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell(Get<Codec>(h).Kind.Extensions, room, to, out length);
    public static int IWICBitmapCodecInfo_GetMimeTypes_Proxy(SafeMILHandle h, uint room, StringBuilder to, out uint length) => Tell(Get<Codec>(h).Kind.MimeTypes, room, to, out length);
    public static int IWICBitmapCodecInfo_DoesSupportAnimation_Proxy(SafeMILHandle h, out bool yes) { yes = Get<Codec>(h).Kind == FileKind.Gif; return Ok; }
    public static int IWICBitmapCodecInfo_DoesSupportLossless_Proxy(SafeMILHandle h, out bool yes) { yes = Get<Codec>(h).Kind.Lossless; return Ok; }
    public static int IWICBitmapCodecInfo_DoesSupportMultiframe_Proxy(SafeMILHandle h, out bool yes) { yes = Get<Codec>(h).Kind.Frames; return Ok; }

    private sealed record Layouted(PixelLayout Layout);
    public static int IWICImagingFactory_CreateComponentInfo_Proxy(IntPtr factory, ref Guid id, out IntPtr info)
    {
        foreach (var k in FileKind.All)
            if (id == k.Decoder || id == k.Encoder) { info = Add(new Codec(k, id, k.Name)); return Ok; }
        info = Add(new Layouted(PixelLayouts.Of(id)));
        return Ok;
    }
    public static int IWICPixelFormatInfo_GetBitsPerPixel_Proxy(IntPtr h, out uint bits) { bits = (uint)Handles.Get<Layouted>(h).Layout.Bits(); return Ok; }
    public static int IWICPixelFormatInfo_GetChannelCount_Proxy(IntPtr h, out uint count) { count = (uint)Handles.Get<Layouted>(h).Layout.Channels(); return Ok; }
    public static int IWICPixelFormatInfo_GetChannelMask_Proxy(IntPtr h, uint index, uint room, byte* to, out uint size)
    {
        var l = Handles.Get<Layouted>(h).Layout;
        var bytes = (l.Bits() + 7) / 8;
        size = (uint)bytes;
        if (to == null || room == 0) return Ok;
        if (room < bytes) return TooSmall;
        new Span<byte>(to, bytes).Clear();
        var mask = l switch { PixelLayout.Bgr555 => 0x1Fu << (int)(5 * index), PixelLayout.Bgr565 => index == 0 ? 0x1Fu : index == 1 ? 0x7E0u : 0xF800u, PixelLayout.Bgr101010 => 0x3FFu << (int)(10 * index), _ => 0u };
        if (mask != 0) for (var i = 0; i < bytes; i++) to[i] = (byte)(mask >> 8 * i);
        else if (l.Channels() == 1) new Span<byte>(to, bytes).Fill(l.Bits() < 8 ? (byte)((1 << l.Bits()) - 1) : (byte)255);
        else
        {
            var one = l == PixelLayout.Bgr32 ? 1 : bytes / l.Channels();
            new Span<byte>(to + index * one, one).Fill(255);
        }
        return Ok;
    }

    // Pictures.

    public static int IWICBitmapSource_GetSize_Proxy(SafeMILHandle h, out uint width, out uint height) { var p = Get<Picture>(h); (width, height) = ((uint)p.Width, (uint)p.Height); return Ok; }
    public static int IWICBitmapSource_GetPixelFormat_Proxy(SafeMILHandle h, out Guid format) { format = Get<Picture>(h).Layout.Id(); return Ok; }
    public static int IWICBitmapSource_GetResolution_Proxy(SafeMILHandle h, out double x, out double y) { var p = Get<Picture>(h); (x, y) = (p.DpiX, p.DpiY); return Ok; }
    public static int IWICBitmapSource_CopyPalette_Proxy(SafeMILHandle h, SafeMILHandle palette) => Copy(Get<Picture>(h), palette);
    private static int Copy(Picture from, SafeHandle to)
    {
        if (from.Palette is not { } p) return NoPalette;
        var t = Get<Palette>(to);
        (t.Colors, t.Kind) = (p.Colors, p.Kind);
        return Ok;
    }
    public static int IWICBitmapSource_CopyPixels_Proxy(SafeMILHandle h, ref Int32Rect r, uint stride, uint size, IntPtr to)
    {
        var p = Get<Picture>(h);
        var part = r.Width == 0 && r.Height == 0 ? new Area(0, 0, p.Width, p.Height) : new(r.X, r.Y, r.Width, r.Height);
        if (part.X < 0 || part.Y < 0 || part.Width < 0 || part.Height < 0 || part.X + part.Width > p.Width || part.Y + part.Height > p.Height) return unchecked((int)0x80070057);
        if (part.Width == 0 || part.Height == 0) return Ok;
        if ((long)stride * (part.Height - 1) + p.Layout.Stride(part.Width) > size) return TooSmall;
        try { p.Copy(part, (int)stride, (byte*)to); }
        catch (InvalidDataException) { return BadImage; }
        return Ok;
    }

    public static int IWICImagingFactory_CreateBitmap_Proxy(IntPtr factory, uint width, uint height, ref Guid format, WICBitmapCreateCacheOptions options, out BitmapSourceSafeMILHandle picture)
    {
        picture = new(Add(new Bitmap((int)width, (int)height, PixelLayouts.Of(format))));
        return Ok;
    }
    public static int IWICImagingFactory_CreateBitmapFromMemory_Proxy(IntPtr factory, uint width, uint height, ref Guid format, uint stride, uint size, IntPtr points, out BitmapSourceSafeMILHandle picture)
    {
        var b = new Bitmap((int)width, (int)height, PixelLayouts.Of(format));
        new Bitmap((int)width, (int)height, b.Layout, (int)stride, (byte*)points).Copy(new(0, 0, b.Width, b.Height), b.Stride, b.Bits);
        picture = new(Add(b));
        return Ok;
    }
    public static int IWICImagingFactory_CreateBitmapFromSource_Proxy(IntPtr factory, SafeMILHandle from, WICBitmapCreateCacheOptions options, out BitmapSourceSafeMILHandle picture)
    {
        picture = new();
        try { picture = new(Add(Bitmap.Of(Get<Picture>(from)))); }
        catch (InvalidDataException) { return BadImage; }
        return Ok;
    }
    public static int IWICImagingFactory_CreateBitmapFromHBITMAP_Proxy(IntPtr factory, IntPtr h, IntPtr palette, WICBitmapAlphaChannelOption options, out BitmapSourceSafeMILHandle picture)
    {
        picture = new();
        if (Portable.Windows.OldPictures.OfBitmap(h, (int)options) is not { } b) return Failed;
        picture = new(Add(b));
        return Ok;
    }
    public static int IWICImagingFactory_CreateBitmapFromHICON_Proxy(IntPtr factory, IntPtr h, out BitmapSourceSafeMILHandle picture)
    {
        picture = new();
        if (Handles.Find<Portable.Windows.Cursor>(h) is { } c) picture = new(Add(Cursors.Points(c)));
        else if (Portable.Windows.OldPictures.OfIcon(h) is { } b) picture = new(Add(b));
        else return Failed;
        return Ok;
    }

    private static int Make(out BitmapSourceSafeMILHandle h) { h = new(Add(new Later())); return Ok; }
    public static int IWICImagingFactory_CreateBitmapClipper_Proxy(IntPtr factory, out BitmapSourceSafeMILHandle h) => Make(out h);
    public static int IWICImagingFactory_CreateBitmapScaler_Proxy(IntPtr factory, out BitmapSourceSafeMILHandle h) => Make(out h);
    public static int IWICImagingFactory_CreateBitmapFlipRotator_Proxy(IntPtr factory, out BitmapSourceSafeMILHandle h) => Make(out h);
    public static int IWICImagingFactory_CreateFormatConverter_Proxy(IntPtr factory, out BitmapSourceSafeMILHandle h) => Make(out h);
    public static int WICCreateColorTransform_Proxy(out BitmapSourceSafeMILHandle h) => Make(out h);

    public static int IWICBitmapClipper_Initialize_Proxy(SafeMILHandle h, SafeMILHandle from, ref Int32Rect r) { Get<Later>(h).Inner = new Clipped(Get<Picture>(from), new(r.X, r.Y, r.Width, r.Height)); return Ok; }
    public static int IWICBitmapScaler_Initialize_Proxy(SafeMILHandle h, SafeMILHandle from, uint width, uint height, WICInterpolationMode how) { Get<Later>(h).Inner = new Scaled(Get<Picture>(from), (int)width, (int)height, (int)how); return Ok; }
    public static int IWICBitmapFlipRotator_Initialize_Proxy(SafeMILHandle h, SafeMILHandle from, WICBitmapTransformOptions how) { Get<Later>(h).Inner = new Turned(Get<Picture>(from), (int)how & 3, ((int)how & 8) != 0, ((int)how & 16) != 0); return Ok; }
    public static int IWICFormatConverter_Initialize_Proxy(SafeMILHandle h, SafeMILHandle from, ref Guid format, DitherType dither, SafeMILHandle palette, double threshold, WICPaletteType translate)
    {
        var (p, l) = (Get<Picture>(from), PixelLayouts.Of(format));
        var colors = PaletteOf(palette);
        if (l.IsIndexed() && colors is not { Colors.Length: > 0 }) colors = translate > WICPaletteType.WICPaletteTypeOptimal ? Palette.Made((int)translate, false) : Palette.From(p, 1 << l.Bits(), p.Layout.HasAlpha());
        Get<Later>(h).Inner = new Converted(p, l, colors);
        return Ok;
    }
    public static int WICConvertBitmapSource(ref Guid format, SafeMILHandle from, out BitmapSourceSafeMILHandle picture)
    {
        picture = new(Add(new Converted(Get<Picture>(from), PixelLayouts.Of(format), null)));
        return Ok;
    }
    public static int IWICColorTransform_Initialize_Proxy(SafeMILHandle h, SafeMILHandle from, SafeMILHandle fromColors, SafeMILHandle toColors, ref Guid format) { Get<Later>(h).Inner = new Converted(Get<Picture>(from), PixelLayouts.Of(format), null); return Ok; }

    public static int IWICBitmap_SetPalette_Proxy(SafeMILHandle h, SafeMILHandle palette) { Get<Bitmap>(h).Colors = PaletteOf(palette); return Ok; }
    public static int IWICBitmap_SetResolution_Proxy(SafeMILHandle h, double x, double y) { Get<Bitmap>(h).Resolution = (x, y); return Ok; }
    public static int IWICBitmap_Lock_Proxy(SafeMILHandle h, ref Int32Rect r, LockFlags flags, out SafeMILHandle locked) { locked = new(Add(new Locked(Get<Bitmap>(h), new(r.X, r.Y, r.Width, r.Height)))); return Ok; }
    public static int IWICBitmapLock_GetStride_Proxy(SafeMILHandle h, ref uint stride) { stride = (uint)Get<Locked>(h).Bitmap.Stride; return Ok; }
    public static int IWICBitmapLock_GetDataPointer_STA_Proxy(SafeMILHandle h, ref uint size, ref IntPtr data)
    {
        var (b, a) = Get<Locked>(h);
        data = (nint)(b.Bits + (long)a.Y * b.Stride + a.X * b.Layout.Bits() / 8);
        size = (uint)((long)Math.Max(a.Height - 1, 0) * b.Stride + b.Layout.Stride(a.Width));
        return Ok;
    }

    // Palettes.

    public static int IWICImagingFactory_CreatePalette_Proxy(IntPtr factory, out SafeMILHandle palette) { palette = new(Add(new Palette())); return Ok; }
    public static int IWICPalette_InitializePredefined_Proxy(SafeMILHandle h, WICPaletteType kind, bool transparent) { var (p, m) = (Get<Palette>(h), Palette.Made((int)kind, transparent)); (p.Colors, p.Kind) = (m.Colors, m.Kind); return Ok; }
    public static int IWICPalette_InitializeCustom_Proxy(SafeMILHandle h, IntPtr colors, int count) { var p = Get<Palette>(h); (p.Colors, p.Kind) = (new ReadOnlySpan<uint>((void*)colors, count).ToArray(), 0); return Ok; }
    public static int IWICPalette_InitializeFromBitmap_Proxy(SafeMILHandle h, SafeMILHandle from, int count, bool transparent) { var (p, m) = (Get<Palette>(h), Palette.From(Get<Picture>(from), count, transparent)); (p.Colors, p.Kind) = (m.Colors, m.Kind); return Ok; }
    public static int IWICPalette_InitializeFromPalette_Proxy(IntPtr h, SafeMILHandle from) { var (p, m) = (Handles.Get<Palette>(h), Get<Palette>(from)); (p.Colors, p.Kind) = (m.Colors, m.Kind); return Ok; }
    public static int IWICPalette_GetColorCount_Proxy(SafeMILHandle h, out int count) { count = Get<Palette>(h).Colors.Length; return Ok; }
    public static int IWICPalette_GetType_Proxy(SafeMILHandle h, out WICPaletteType kind) { kind = (WICPaletteType)Get<Palette>(h).Kind; return Ok; }
    public static int IWICPalette_HasAlpha_Proxy(SafeMILHandle h, out bool yes) { yes = Get<Palette>(h).HasAlpha; return Ok; }
    public static int IWICPalette_GetColors_Proxy(SafeMILHandle h, int count, IntPtr to, out int actual)
    {
        var all = Get<Palette>(h).Colors;
        actual = Math.Min(count, all.Length);
        all.AsSpan(0, actual).CopyTo(new((void*)to, actual));
        return Ok;
    }

    // Writing files.

    public static int IWICImagingFactory_CreateEncoder_Proxy(IntPtr factory, ref Guid format, ref Guid vendor, out SafeMILHandle encoder)
    {
        encoder = new();
        foreach (var k in FileKind.All)
            if (k.Container == format && k.Encoder != default && k != FileKind.Wmp) { encoder = new(Add(new Writer(k))); return Ok; }
        return NoComponent;
    }
    public static int IWICBitmapEncoder_GetEncoderInfo_Proxy(SafeMILHandle h, out SafeMILHandle info) { var k = Get<Writer>(h).Kind; info = new(Add(new Codec(k, k.Encoder, k.Name + " Encoder"))); return Ok; }
    public static int IWICBitmapEncoder_Initialize_Proxy(SafeMILHandle h, IntPtr stream, WICBitmapEncodeCacheOption option) { Get<Writer>(h).To = Handles.Get<ByteStream>(stream); return Ok; }
    public static int IWICBitmapEncoder_SetPalette_Proxy(SafeMILHandle h, SafeMILHandle palette) { Get<Writer>(h).Colors = PaletteOf(palette); return Ok; }
    public static int IWICBitmapEncoder_SetThumbnail_Proxy(SafeMILHandle h, SafeMILHandle picture) => Unsupported;
    public static int IWICBitmapEncoder_GetMetadataQueryWriter_Proxy(SafeMILHandle h, out SafeMILHandle writer) { writer = new(); return Unsupported; }
    public static int IWICBitmapEncoder_CreateNewFrame_Proxy(SafeMILHandle h, out SafeMILHandle frame, out SafeMILHandle options)
    {
        var w = Get<Writer>(h);
        (frame, options) = (new(Add(new FrameWriter(w))), new(Add(new Options(w))));
        return Ok;
    }
    public static int IWICBitmapEncoder_Commit_Proxy(SafeMILHandle h)
    {
        var w = Get<Writer>(h);
        if (w.To == null || w.Frames.Count == 0) return Failed;
        using var to = w.To.ForWriting();
        Encoder.Write(w.Kind, w.Frames, to, w.Quality);
        return Ok;
    }
    public static int IPropertyBag2_Write_Proxy(SafeMILHandle h, uint count, ref PROPBAG2 what, ref PROPVARIANT value)
    {
        if (Marshal.PtrToStringUni(what.pstrName) == "ImageQuality") Get<Options>(h).Owner.Quality = (int)Math.Round(value.fltVal * 100);
        return Ok;
    }
    public static int IWICBitmapFrameEncode_Initialize_Proxy(SafeMILHandle h, SafeMILHandle options) => Ok;
    public static int IWICBitmapFrameEncode_SetSize_Proxy(SafeMILHandle h, int width, int height) => Ok;
    public static int IWICBitmapFrameEncode_SetResolution_Proxy(SafeMILHandle h, double x, double y) { Get<FrameWriter>(h).Resolution = (x, y); return Ok; }
    public static int IWICBitmapFrameEncode_SetThumbnail_Proxy(SafeMILHandle h, SafeMILHandle picture) => Unsupported;
    public static int IWICBitmapFrameEncode_SetColorContexts_Proxy(SafeMILHandle h, uint count, IntPtr[] from) => Ok;
    public static int IWICBitmapFrameEncode_GetMetadataQueryWriter_Proxy(SafeMILHandle h, out SafeMILHandle writer) { writer = new(); return Unsupported; }
    public static int IWICBitmapFrameEncode_WriteSource_Proxy(SafeMILHandle h, SafeMILHandle from, ref Int32Rect r)
    {
        var f = Get<FrameWriter>(h);
        var p = Get<Picture>(from);
        var b = Bitmap.Of(r.Width > 0 && r.Height > 0 && (r.Width < p.Width || r.Height < p.Height) ? new Clipped(p, new(r.X, r.Y, r.Width, r.Height)) : p);
        if (f.Resolution is { } dpi) b.Resolution = dpi;
        f.Picture = b;
        return Ok;
    }
    public static int IWICBitmapFrameEncode_Commit_Proxy(SafeMILHandle h)
    {
        var f = Get<FrameWriter>(h);
        if (f.Picture == null) return Failed;
        f.Owner.Frames.Add(f.Picture);
        return Ok;
    }
    public static int WICSetEncoderFormat_Proxy(SafeMILHandle from, SafeMILHandle palette, SafeMILHandle frame, out SafeMILHandle to)
    {
        // The encoder turns every layout into one it can write.
        Handles.AddRef(from.DangerousGetHandle());
        to = new(from.DangerousGetHandle());
        return Ok;
    }

    // Notes in picture files. There are none.

    public static int IWICMetadataQueryReader_GetMetadataByName_Proxy(SafeMILHandle h, string name, ref PROPVARIANT to) => NoProperty;
    public static int IWICMetadataQueryReader_GetMetadataByName_Proxy(SafeMILHandle h, string name, IntPtr to) => NoProperty;

    // Profiles of colours.

    public static int WICCreateColorContext_Proxy(IntPtr factory, out SafeMILHandle h) { h = new(Add(new Colors())); return Ok; }
    public static int IWICColorContext_InitializeFromMemory_Proxy(SafeMILHandle h, byte[] profile, uint size) { Get<Colors>(h).Profile = profile[..(int)size]; return Ok; }
}
