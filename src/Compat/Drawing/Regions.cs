using SkiaSharp;

namespace Portable.Drawing;

/// <summary>A part of the plane, or all of it.</summary>
internal sealed class GpRegion
{
    public const int Replace = 0, Intersect = 1, Union = 2, Xor = 3, Exclude = 4, Complement = 5;

    /// <summary>What GDI+ calls the whole plane.</summary>
    public static readonly RectF All = new(-4194304, -4194304, 8388608, 8388608);

    /// <summary>Null is everything.</summary>
    public SKPath? Shape { get; private set; }
    public bool IsAll => Shape == null;
    public bool IsEmpty => Shape is { } s && (s.IsEmpty || s.TightBounds is { Width: <= 0 } or { Height: <= 0 });

    public GpRegion(SKPath? shape = null) => Shape = shape;
    public GpRegion(SKRect r) => Shape = Box(r);
    public GpRegion Clone() => new(Shape == null ? null : new SKPath(Shape));
    private static SKPath Box(SKRect r) { var p = new SKPath(); if (r is { Width: > 0, Height: > 0 }) p.AddRect(r); return p; }

    /// <summary>A path that is cut with, also where this one has no end.</summary>
    private static SKPath Solid(SKPath? s) => s ?? Box(All);

    public void Combine(GpRegion with, int how)
    {
        Shape = how switch
        {
            Replace => with.Clone().Shape,
            Intersect when IsAll => with.Clone().Shape,
            Intersect when with.IsAll => Shape,
            Union when IsAll || with.IsAll => null,
            Exclude when with.IsAll => new(),
            Complement when IsAll => new(),
            Xor when IsAll && with.IsAll => new(),
            Complement when with.IsAll && Shape!.IsEmpty => null,
            Xor or Exclude when with.Shape is { IsEmpty: true } => Shape,
            Xor when Shape is { IsEmpty: true } => with.Clone().Shape,
            _ => Cut(Solid(Shape), Solid(with.Shape), how),
        };
    }
    private static SKPath Cut(SKPath a, SKPath b, int how)
    {
        if (how == Intersect && a.IsRect && b.IsRect) return Box(SKRect.Intersect(a.Bounds, b.Bounds));
        if (how == Complement) (a, b, how) = (b, a, Exclude);
        return a.Op(b, how switch { Intersect => SKPathOp.Intersect, Union => SKPathOp.Union, Xor => SKPathOp.Xor, _ => SKPathOp.Difference }) ?? new();
    }

    public void Transform(SKMatrix m) { if (Shape != null) { var p = new SKPath(); Shape.Transform(m, p); Shape = p; } }

    public RectF Bounds => Shape == null ? All : IsEmpty ? default : Shape.TightBounds;

    /// <summary>The right and the lower edge do not belong to it.</summary>
    public bool Contains(float x, float y) => Shape == null || Shape.Contains(x + 1 / 256f, y + 1 / 256f);
    public bool Touches(RectF r)
    {
        if (r.Width <= 0 || r.Height <= 0) return false;
        if (Shape == null) return true;
        using var cut = Cut(Shape, Box(r), Intersect);
        return !cut.IsEmpty && cut.TightBounds is { Width: > 0, Height: > 0 };
    }
    public bool Is(GpRegion other)
    {
        if (IsAll || other.IsAll) return IsAll == other.IsAll;
        var d = Clone();
        d.Combine(other, Xor);
        return d.IsEmpty;
    }

    /// <summary>The same made of rectangles with whole numbers.</summary>
    public RectF[] Pieces(SKMatrix by)
    {
        if (Shape == null) return [All];
        using var s = new SKPath();
        Shape.Transform(by, s);
        using var r = new SKRegion();
        var b = s.TightBounds;
        if (!(b.Width > 0 && b.Height > 0)) return [];
        using var whole = new SKRegion(SKRectI.Ceiling(b, true));
        r.SetPath(s, whole);
        var to = new List<RectF>();
        using var all = r.CreateRectIterator();
        while (all.Next(out var one)) to.Add((SKRect)one);
        return [.. to];
    }

    // As bytes. The form is that of the metafiles, which is described in public; what was put together of parts is one part here.

    private const uint Magic = 0xDBC01002, RectNode = 0x10000000, PathNode = 0x10000001, EmptyNode = 0x10000002, AllNode = 0x10000003;

    public byte[] Save()
    {
        using var s = new MemoryStream();
        using var w = new BinaryWriter(s);
        w.Write(0); w.Write(0); w.Write(Magic); w.Write(0);
        if (Shape == null) w.Write(AllNode);
        else if (IsEmpty) w.Write(EmptyNode);
        else if (Shape.IsRect) { var r = Shape.Bounds; w.Write(RectNode); w.Write(r.Left); w.Write(r.Top); w.Write(r.Width); w.Write(r.Height); }
        else
        {
            var p = GpPath.Of(Shape);
            w.Write(PathNode);
            w.Write(12 + 8 * p.Points.Count + (p.Types.Count + 3 & ~3));
            w.Write(Magic); w.Write(p.Points.Count); w.Write(p.FillMode == 0 ? 0 : 0x2000);
            foreach (var q in p.Points) { w.Write(q.X); w.Write(q.Y); }
            foreach (var t in p.Types) w.Write(t);
            while (s.Length % 4 != 0) w.Write((byte)0);
        }
        s.Position = 0;
        w.Write((int)s.Length - 8);
        return s.ToArray();
    }
    public static GpRegion Load(byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        if (data.Length < 20) throw Maths.Wrong();
        r.ReadInt32(); r.ReadInt32();
        if ((r.ReadUInt32() & 0xFFFFF000) != 0xDBC01000) throw Maths.Wrong();
        r.ReadInt32();
        return Node(r);
    }
    private static GpRegion Node(BinaryReader r)
    {
        var type = r.ReadUInt32();
        switch (type)
        {
            case AllNode: return new();
            case EmptyNode: return new(new SKPath());
            case RectNode: return new((SKRect)new RectF(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            case PathNode:
                var end = r.ReadInt32() + r.BaseStream.Position;
                r.ReadUInt32();
                var (count, flags) = (r.ReadInt32(), r.ReadInt32());
                var points = new SKPoint[count];
                // Small whole numbers may be kept shorter.
                for (var i = 0; i < count; i++) points[i] = (flags & 0x4000) != 0 ? new(r.ReadInt16(), r.ReadInt16()) : new(r.ReadSingle(), r.ReadSingle());
                var types = r.ReadBytes(count);
                r.BaseStream.Position = end;
                return new(new GpPath(points, types, (flags & 0x2000) != 0 ? 1 : 0).ToSkia());
            case >= Intersect and <= Complement:
                var first = Node(r);
                first.Combine(Node(r), (int)type);
                return first;
            default: throw Maths.Wrong();
        }
    }
}

public static unsafe partial class Flat
{
    private static GpRegion Region(nint r) => Of<GpRegion>(r);

    public static void GdipCreateRegion(nint* to) => Put(to, new GpRegion());
    public static void GdipCreateRegionRect(RectF* r, nint* to) => Put(to, new GpRegion(Upright(*r)));
    public static void GdipCreateRegionPath(nint p, nint* to) => Put(to, new GpRegion(Path(p).ToSkia()));
    public static void GdipCreateRegionRgnData(byte* data, int size, nint* to) => Put(to, GpRegion.Load(new ReadOnlySpan<byte>(data, size).ToArray()));
    public static void GdipCreateRegionHrgn(nint h, nint* to) => Put(to, new GpRegion(new SKPath(Of<Portable.Windows.Region>(h).Shape)));
    private static SKRect Upright(RectF r) => new(Math.Min(r.X, r.X + r.Width), Math.Min(r.Y, r.Y + r.Height), Math.Max(r.X, r.X + r.Width), Math.Max(r.Y, r.Y + r.Height));
    public static void GdipCloneRegion(nint r, nint* to) => Put(to, Region(r).Clone());
    public static void GdipDeleteRegion(nint r) => Handles.Release(r);
    public static void GdipSetInfinite(nint r) => Region(r).Combine(new(), GpRegion.Replace);
    public static void GdipSetEmpty(nint r) => Region(r).Combine(new(new SKPath()), GpRegion.Replace);
    public static void GdipCombineRegionRect(nint r, RectF* with, int how) => Region(r).Combine(new(Upright(*with)), how);
    public static void GdipCombineRegionPath(nint r, nint with, int how) => Region(r).Combine(new(Path(with).ToSkia()), how);
    public static void GdipCombineRegionRegion(nint r, nint with, int how) => Region(r).Combine(Region(with), how);
    public static void GdipTranslateRegion(nint r, float x, float y) => Region(r).Transform(SKMatrix.CreateTranslation(x, y));
    public static void GdipTransformRegion(nint r, nint m) => Region(r).Transform(Mat(m));
    public static void GdipGetRegionBounds(nint r, nint g, RectF* to) => *to = Region(r).Bounds;
    public static void GdipGetRegionHRgn(nint r, nint g, nint* to) => *to = Region(r).Shape is { } s ? New(new Portable.Windows.Region(new SKPath(s))) : 0;
    public static void GdipIsEmptyRegion(nint r, nint g, int* yes) => *yes = Told(Region(r).IsEmpty);
    public static void GdipIsInfiniteRegion(nint r, nint g, int* yes) => *yes = Told(Region(r).IsAll);
    public static void GdipIsEqualRegion(nint r, nint other, nint g, int* yes) => *yes = Told(Region(r).Is(Region(other)));
    public static void GdipIsVisibleRegionPoint(nint r, float x, float y, nint g, int* yes) => *yes = Told(Region(r).Contains(x, y));
    public static void GdipIsVisibleRegionRect(nint r, float x, float y, float w, float h, nint g, int* yes) => *yes = Told(Region(r).Touches(new(x, y, w, h)));
    public static void GdipGetRegionDataSize(nint r, int* to) => *to = Region(r).Save().Length;
    public static void GdipGetRegionData(nint r, byte* to, int size, int* done)
    {
        var d = Region(r).Save();
        d.AsSpan(0, Math.Min(size, d.Length)).CopyTo(new(to, size));
        if (done != null) *done = d.Length;
    }
    public static void GdipGetRegionScansCount(nint r, int* to, nint m) => *to = Region(r).Pieces(Mat(m)).Length;
    public static void GdipGetRegionScans(nint r, RectF* to, int* count, nint m)
    {
        var all = Region(r).Pieces(Mat(m));
        if (to != null) Fill(to, all, all.Length);
        *count = all.Length;
    }
}
