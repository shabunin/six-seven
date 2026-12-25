#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Media.Imaging;
using MS.Internal;
using MS.Internal.Interop;
using Portable.Composition;
using Portable.Fonts;
using Portable.Imaging;
using SkiaSharp;
using TileBrush = Portable.Composition.TileBrush;

namespace Portable.Native;

/// <summary>The functions of the renderer, carried out by the one in Composition.</summary>
internal static unsafe class MilCore
{
    private const int Ok = 0, NoInterface = unchecked((int)0x80004002), BadNumber = unchecked((int)0x8898000A);

    private static T Get<T>(SafeHandle h) where T : class => Handles.Get<T>(h.DangerousGetHandle());

    // Things with a count of their users.

    public static uint MILAddRef(SafeMILHandle h) => (uint)Handles.AddRef(h.DangerousGetHandle());
    public static uint MILAddRef(SafeReversePInvokeWrapper h) => (uint)Handles.AddRef(h.DangerousGetHandle());
    public static int MILRelease(IntPtr h) => Handles.Release(h);
    public static int MILQueryInterface(SafeMILHandle h, ref Guid id, out IntPtr to) => MILQueryInterface(h.DangerousGetHandle(), ref id, out to);
    public static int MILQueryInterface(IntPtr h, ref Guid id, out IntPtr to)
    {
        to = 0;
        var o = Handles.Find<object>(h);
        // Only for pictures the code above asks to learn what it has. All else it knows already.
        if (o is null || o is Picture and not Bitmap && id == MILGuidData.IID_IWICBitmap || o is Picture and not Frame && id == MILGuidData.IID_IWICBitmapFrameDecode) return NoInterface;
        if (id == MILGuidData.IID_IMILRenderTargetBitmap && o is not Bitmap) return NoInterface;
        Handles.AddRef(h);
        to = h;
        return Ok;
    }

    public static int MilVersionCheck(uint version) => Ok;
    public static long GetNextPerfElementId() => Interlocked.Increment(ref _lastId);
    private static long _lastId;
    public static int MILUpdateSystemParametersInfo() => Ok;
    public static void WpfGfx_SetDisableBoundsCheckProtection(bool value) { }
    private static bool _isSoftware;
    public static void RenderOptions_ForceSoftwareRenderingModeForProcess(bool force) => _isSoftware = force;
    public static bool RenderOptions_IsSoftwareRenderingForcedForProcess() => _isSoftware;
    public static void RenderOptions_EnableHardwareAccelerationInRdp(bool value) { }
    public static bool WgxConnection_ShouldForceSoftwareForGraphicsStreamClient() => false;

    public static int MilCreateReversePInvokeWrapper(IntPtr function, out IntPtr wrapper) { wrapper = Handles.Add(new object()); return Ok; }
    public static void MilReleasePInvokePtrBlocking(IntPtr wrapper) { }

    // The channels.

    public static int MilCompositionEngine_InitializePartitionManager(int priority) => Ok;
    public static int MilCompositionEngine_DeinitializePartitionManager() => Ok;
    public static void MilCompositionEngine_EnterCompositionEngineLock() => Monitor.Enter(Engine.Lock);
    public static void MilCompositionEngine_ExitCompositionEngineLock() => Monitor.Exit(Engine.Lock);
    private static readonly object MediaLock = new();
    public static void MilCompositionEngine_EnterMediaSystemLock() => Monitor.Enter(MediaLock);
    public static void MilCompositionEngine_ExitMediaSystemLock() => Monitor.Exit(MediaLock);

    public static int WgxConnection_Create(bool synchronous, out IntPtr connection) { connection = Handles.Add(new Connection(synchronous)); return Ok; }
    public static int WgxConnection_Disconnect(IntPtr connection) { Handles.Release(connection); return Ok; }
    public static int WgxConnection_SameThreadPresent(IntPtr connection) { Engine.Present(); return Ok; }

    public static int MilConnection_CreateChannel(IntPtr connection, IntPtr like, out IntPtr channel)
    {
        var c = new Channel(Handles.Get<Connection>(connection));
        lock (Engine.Lock) c.Connection.Channels.Add(c);
        channel = Handles.Add(c);
        return Ok;
    }
    public static int MilConnection_DestroyChannel(IntPtr channel)
    {
        C(channel).Close();
        Handles.Release(channel);
        return Ok;
    }
    private static Channel C(nint h) => Handles.Get<Channel>(h);

    public static int MilChannel_CloseBatch(IntPtr channel) { C(channel).CloseBatch(); return Ok; }
    public static int MilChannel_CommitChannel(IntPtr channel) { C(channel).Commit(); return Ok; }
    public static int MilChannel_GetMarshalType(IntPtr channel, out ChannelMarshalType type)
    {
        type = C(channel).Connection.IsSynchronous ? ChannelMarshalType.ChannelMarshalTypeSameThread : ChannelMarshalType.ChannelMarshalTypeCrossThread;
        return Ok;
    }
    public static int MilChannel_BeginCommand(IntPtr channel, byte* command, uint size, uint more) { C(channel).Begin(command, (int)size, (int)more); return Ok; }
    public static int MilChannel_AppendCommandData(IntPtr channel, byte* data, uint size) { C(channel).Append(data, (int)size); return Ok; }
    public static int MilChannel_EndCommand(IntPtr channel) { C(channel).End(); return Ok; }
    public static int MilChannel_SetNotificationWindow(IntPtr channel, IntPtr window, WindowMessage message) { C(channel).TellWindow(window, (int)message); return Ok; }

    public static int MilComposition_PeekNextMessage(IntPtr channel, out DUCE.MilMessage.Message message, IntPtr size, out int found)
    {
        found = C(channel).Next(out message) ? 1 : 0;
        return Ok;
    }
    public static int MilComposition_SyncFlush(IntPtr channel)
    {
        var c = C(channel);
        c.CloseBatch();
        c.Commit();
        return Ok;
    }
    public static int MilComposition_WaitForNextMessage(IntPtr channel, int count, IntPtr[] handles, int all, uint timeout, out int answer) { answer = 0; return Ok; }

    public static int MilResource_CreateOrAddRefOnChannel(IntPtr channel, DUCE.ResourceType type, ref DUCE.ResourceHandle h)
    {
        var n = (uint)h;
        C(channel).CreateOrAddRef(type, ref n);
        h = new(n);
        return Ok;
    }
    public static int MilResource_DuplicateHandle(IntPtr from, DUCE.ResourceHandle h, IntPtr to, ref DUCE.ResourceHandle copy)
    {
        copy = new(C(from).Duplicate((uint)h, C(to)));
        return Ok;
    }
    public static int MilResource_ReleaseOnChannel(IntPtr channel, DUCE.ResourceHandle h, out int deleted) { deleted = C(channel).Release((uint)h) ? 1 : 0; return Ok; }
    public static int MilResource_GetRefCountOnChannel(IntPtr channel, DUCE.ResourceHandle h, out uint count) { count = (uint)C(channel).CountOf((uint)h); return Ok; }

    public static int MilResource_SendCommand(byte* data, uint size, bool apart, IntPtr channel)
    {
        var c = C(channel);
        c.Send(data, (int)size);
        if (apart) c.CloseBatch();
        return Ok;
    }

    private struct Plain { public MILCMD Type; public uint Handle; }
    public static int MilResource_SendCommandBitmapSource(DUCE.ResourceHandle h, BitmapSourceSafeMILHandle picture, IntPtr channel)
    {
        var p = new Plain { Type = MILCMD.MilCmdBitmapSource, Handle = (uint)h };
        C(channel).Send((byte*)&p, sizeof(Plain), Get<Picture>(picture));
        return Ok;
    }
    public static int MilResource_SendCommandMedia(DUCE.ResourceHandle h, SafeMediaHandle media, IntPtr channel, bool direct) => Ok;

    public static int MilContent_AttachToHwnd(IntPtr h) => Ok;
    public static int MilContent_DetachFromHwnd(IntPtr h) => Ok;
    public static int MilVisualTarget_AttachToHwnd(IntPtr h) => Ok;
    public static int MilVisualTarget_DetachFromHwnd(IntPtr h) => Ok;

    // Pictures to draw into.

    private sealed class Factory;
    public static int MILCreateFactory(out IntPtr factory, uint version) { factory = Handles.Add(new Factory()); return Ok; }

    public static int MILFactoryCreateBitmapRenderTarget(IntPtr factory, uint width, uint height, PixelFormatEnum format, float dpiX, float dpiY, MILRTInitializationFlags flags, out SafeMILHandle target)
    {
        target = new(Handles.Add(new Bitmap((int)width, (int)height, PixelLayout.Pbgra32) { Resolution = (dpiX, dpiY) }));
        return Ok;
    }
    public static int MILFactoryCreateSWRenderTargetForBitmap(IntPtr factory, BitmapSourceSafeMILHandle picture, out SafeMILHandle target)
    {
        Handles.AddRef(picture.DangerousGetHandle());
        target = new(picture.DangerousGetHandle());
        return Ok;
    }
    public static int MILRenderTargetBitmapGetBitmap(SafeMILHandle target, out BitmapSourceSafeMILHandle picture)
    {
        Handles.AddRef(target.DangerousGetHandle());
        picture = new(target.DangerousGetHandle());
        return Ok;
    }
    public static int MILRenderTargetBitmapClear(SafeMILHandle target)
    {
        var b = Get<Bitmap>(target);
        lock (Engine.Lock) NativeMemory.Clear(b.Bits, (nuint)b.Size);
        GC.KeepAlive(b);
        return Ok;
    }
    public static int MilResource_CreateCWICWrapperBitmap(BitmapSourceSafeMILHandle picture, out BitmapSourceSafeMILHandle same)
    {
        Handles.AddRef(picture.DangerousGetHandle());
        same = new(picture.DangerousGetHandle());
        return Ok;
    }

    public static int MILSwDoubleBufferedBitmapCreate(uint width, uint height, double dpiX, double dpiY, ref Guid format, SafeMILHandle palette, out SafeMILHandle made)
    {
        var colors = palette is { IsInvalid: false } ? Handles.Find<Palette>(palette.DangerousGetHandle()) : null;
        made = new(Handles.Add(new DoubleBuffered(new Bitmap((int)width, (int)height, PixelLayouts.Of(format)) { Resolution = (dpiX, dpiY), Colors = colors })));
        return Ok;
    }
    public static void MILSwDoubleBufferedBitmapGetBackBuffer(SafeMILHandle h, out BitmapSourceSafeMILHandle back, out uint size)
    {
        var d = Get<DoubleBuffered>(h);
        back = new(Handles.Add(d.Back));
        size = (uint)d.Back.Size;
    }
    public static void MILSwDoubleBufferedBitmapAddDirtyRect(SafeMILHandle h, ref Int32Rect r) => Get<DoubleBuffered>(h).Add(new(r.X, r.Y, r.Width, r.Height));
    public static int MILSwDoubleBufferedBitmapProtectBackBuffer(SafeMILHandle h) => Ok;

    // Streams.

    public static int MILCreateStreamFromStreamDescriptor(ref StreamDescriptor d, out IntPtr stream) { stream = Handles.Add(new GivenStream(d)); return Ok; }
    public static int MILIStreamWrite(IntPtr stream, byte[] data, uint count, out uint written)
    {
        Handles.Get<ByteStream>(stream).Write(data, (int)count);
        written = count;
        return Ok;
    }

    // Films. They are not played.

    private sealed class Media;
    public static int MILCreateEventProxy(ref EventProxyDescriptor d, out SafeMILHandle proxy) { proxy = new(Handles.Add(new object())); return Ok; }
    public static int MILFactoryCreateMediaPlayer(IntPtr factory, SafeMILHandle proxy, bool any, out SafeMediaHandle media) { media = new(Handles.Add(new Media())); return Ok; }
    public static int MILMediaOpen(SafeMediaHandle h, string from) => Ok;
    public static int MILMediaStop(SafeMediaHandle h) => Ok;
    public static int MILMediaClose(SafeMediaHandle h) => Ok;
    public static int MILMediaShutdown(IntPtr h) => Ok;
    public static int MILMediaProcessExitHandler(SafeMediaHandle h) => Ok;
    public static int MILMediaNeedUIFrameUpdate(SafeMediaHandle h) => Ok;
    public static int MILMediaCanPause(SafeMediaHandle h, ref bool to) { to = false; return Ok; }
    public static int MILMediaIsBuffering(SafeMediaHandle h, ref bool to) { to = false; return Ok; }
    public static int MILMediaHasVideo(SafeMediaHandle h, ref bool to) { to = false; return Ok; }
    public static int MILMediaHasAudio(SafeMediaHandle h, ref bool to) { to = false; return Ok; }
    public static int MILMediaGetBufferingProgress(SafeMediaHandle h, ref double to) { to = 0; return Ok; }
    public static int MILMediaGetDownloadProgress(SafeMediaHandle h, ref double to) { to = 0; return Ok; }
    public static int MILMediaGetMediaLength(SafeMediaHandle h, ref long to) { to = 0; return Ok; }
    public static int MILMediaGetNaturalHeight(SafeMediaHandle h, ref uint to) { to = 0; return Ok; }
    public static int MILMediaGetNaturalWidth(SafeMediaHandle h, ref uint to) { to = 0; return Ok; }
    public static int MILMediaGetPosition(SafeMediaHandle h, ref long to) { to = 0; return Ok; }
    public static int MILMediaSetPosition(SafeMediaHandle h, long to) => Ok;
    public static int MILMediaSetRate(SafeMediaHandle h, double to) => Ok;
    public static int MILMediaSetVolume(SafeMediaHandle h, double to) => Ok;
    public static int MILMediaSetBalance(SafeMediaHandle h, double to) => Ok;
    public static int MILMediaSetIsScrubbingEnabled(SafeMediaHandle h, bool to) => Ok;

    // Shapes.

    private static Matrix M(MilMatrix3x2D* m) => m == null ? Matrix.Identity : Portable.Composition.Transform.Of(*m);
    private static Outline O(byte* data, uint size, FillRule rule, MilMatrix3x2D* m) => Outline.Of(data, size, rule).With(M(m));

    public static void MilUtility_ArcToBezier(Point from, Size radius, double rotation, bool large, SweepDirection sweep, Point to, MilMatrix3x2D* m, Point* points, out int pieces)
    {
        Span<Point> p = stackalloc Point[12];
        pieces = Outline.Arc(from, radius, rotation, large, sweep == SweepDirection.Clockwise, to, p);
        var t = M(m);
        // One point and no pieces stand for a straight line.
        if (pieces == 0) points[0] = t.Transform(to);
        for (var i = 0; i < 3 * pieces; i++) points[i] = t.Transform(p[i]);
    }

    private static Rect BoundsOf(Outline o, MIL_PEN_DATA* pen, double* dashes, Matrix world, bool skipHollow)
    {
        var all = Rect.Empty;
        if (pen != null)
        {
            var nib = Nib.Of(pen, dashes);
            if (nib.Thickness != 0)
            {
                using var along = o.Stroke();
                using var wide = nib.Widen(along, 4);
                if (!wide.IsEmpty) all = Outline.Of(wide).With(world).Bounds();
            }
        }
        if (skipHollow) o.Figures.RemoveAll(static f => !f.IsFilled);
        if (pen == null || !skipHollow) all.Union(o.With(world).Bounds());
        return all;
    }

    public static int MilUtility_PathGeometryBounds(MIL_PEN_DATA* pen, double* dashes, MilMatrix3x2D* world, FillRule rule, byte* data, uint size, MilMatrix3x2D* m, double tolerance, bool relative, bool skipHollow, MilRectD* bounds)
    {
        var r = BoundsOf(O(data, size, rule, m), pen, dashes, M(world), skipHollow);
        if (double.IsNaN(r.X + r.Y + r.Width + r.Height)) return BadNumber;
        *bounds = r.IsEmpty ? new(1, 1, 0, 0) : new(r.Left, r.Top, r.Right, r.Bottom);
        return Ok;
    }
    public static int MilUtility_PolygonBounds(MilMatrix3x2D* world, MIL_PEN_DATA* pen, double* dashes, Point* points, byte* types, uint pointCount, uint pieceCount, MilMatrix3x2D* m, double tolerance, bool relative, bool skipHollow, Rect* bounds)
    {
        var r = BoundsOf(Outline.Of(points, types, pointCount, pieceCount).With(M(m)), pen, dashes, M(world), skipHollow);
        if (double.IsNaN(r.X + r.Y + r.Width + r.Height)) return BadNumber;
        *bounds = r;
        return Ok;
    }

    private static bool Has(Outline o, MIL_PEN_DATA* pen, double* dashes, Point at)
    {
        if (pen == null)
        {
            using var fill = o.Fill();
            return fill.Contains((float)at.X, (float)at.Y);
        }
        using var along = o.Stroke();
        using var wide = Nib.Of(pen, dashes).Widen(along, 4);
        return wide.Contains((float)at.X, (float)at.Y);
    }
    public static int MilUtility_PathGeometryHitTest(MilMatrix3x2D* m, MIL_PEN_DATA* pen, double* dashes, FillRule rule, byte* data, uint size, double tolerance, bool relative, Point* at, out bool has)
    {
        has = Has(O(data, size, rule, m), pen, dashes, *at);
        return Ok;
    }
    public static int MilUtility_PolygonHitTest(MilMatrix3x2D* m, MIL_PEN_DATA* pen, double* dashes, Point* points, byte* types, uint pointCount, uint pieceCount, double tolerance, bool relative, Point* at, out bool has)
    {
        has = Has(Outline.Of(points, types, pointCount, pieceCount).With(M(m)), pen, dashes, *at);
        return Ok;
    }

    public static int MilUtility_PathGeometryHitTestPathGeometry(MilMatrix3x2D* m1, FillRule rule1, byte* data1, uint size1, MilMatrix3x2D* m2, FillRule rule2, byte* data2, uint size2, double tolerance, bool relative, IntersectionDetail* detail)
    {
        using var a = O(data1, size1, rule1, m1).Fill();
        using var b = O(data2, size2, rule2, m2).Fill();
        bool Nothing(SKPath x, SKPath y, SKPathOp how)
        {
            using var left = x.Op(y, how);
            if (left == null || left.IsEmpty) return true;
            // What is left by rounding alone does not count.
            var r = left.TightBounds;
            return r.Width < 1e-3 || r.Height < 1e-3;
        }
        *detail = Nothing(a, b, SKPathOp.Intersect) ? IntersectionDetail.Empty :
            Nothing(a, b, SKPathOp.Difference) ? IntersectionDetail.FullyInside :
            Nothing(b, a, SKPathOp.Difference) ? IntersectionDetail.FullyContains : IntersectionDetail.Intersects;
        return Ok;
    }

    public static int MilUtility_GeometryGetArea(FillRule rule, byte* data, uint size, MilMatrix3x2D* m, double tolerance, bool relative, double* area)
    {
        using var fill = O(data, size, rule, m).Fill();
        // Parts that lie on each other count once.
        using var simple = fill.Simplify() ?? new SKPath();
        *area = Outline.Of(simple).Area(tolerance);
        return Ok;
    }
    public static int MilUtility_GetPointAtLengthFraction(MilMatrix3x2D* m, FillRule rule, byte* data, uint size, double fraction, out Point at, out Point along)
    {
        var (p, v) = O(data, size, rule, m).AtLength(fraction);
        (at, along) = (p, (Point)v);
        return Ok;
    }

    private static void Tell(Outline o, PathGeometry.AddFigureToListDelegate tell)
    {
        foreach (var f in o.Figures)
        {
            var points = new List<MilPoint2F> { P(f.Start) };
            var types = new List<byte>();
            static MilPoint2F P(Point p) => new() { X = (float)p.X, Y = (float)p.Y };
            foreach (var p in f.Pieces)
            {
                var flags = (p.IsGap ? MILCoreSegFlags.SegIsAGap : 0) | (p.IsSmooth ? MILCoreSegFlags.SegSmoothJoin : 0);
                points.Add(P(p.P1));
                if (p.IsCurve) { points.Add(P(p.P2)); points.Add(P(p.P3)); }
                types.Add((byte)((p.IsCurve ? MILCoreSegFlags.SegTypeBezier : MILCoreSegFlags.SegTypeLine) | flags));
            }
            if (types.Count == 0) continue;
            fixed (MilPoint2F* p = CollectionsMarshal.AsSpan(points))
            fixed (byte* t = CollectionsMarshal.AsSpan(types)) tell(f.IsFilled, f.IsClosed, p, (uint)points.Count, t, (uint)types.Count);
        }
    }

    public static int MilUtility_PathGeometryCombine(MilMatrix3x2D* m, MilMatrix3x2D* m1, FillRule rule1, byte* data1, uint size1, MilMatrix3x2D* m2, FillRule rule2, byte* data2, uint size2, double tolerance, bool relative, PathGeometry.AddFigureToListDelegate tell, GeometryCombineMode how, out FillRule rule)
    {
        using var a = O(data1, size1, rule1, m1).Fill();
        using var b = O(data2, size2, rule2, m2).Fill();
        using var all = Portable.Composition.Geometry.Combine(a, b, how);
        var o = Outline.Of(all).With(M(m));
        rule = o.Rule;
        Tell(o, tell);
        return Ok;
    }
    public static int MilUtility_PathGeometryWiden(MIL_PEN_DATA* pen, double* dashes, MilMatrix3x2D* m, FillRule rule, byte* data, uint size, double tolerance, bool relative, PathGeometry.AddFigureToListDelegate tell, out FillRule made)
    {
        using var along = O(data, size, rule, m).Stroke();
        using var wide = Nib.Of(pen, dashes).Widen(along, 4);
        using var simple = wide.Simplify() ?? new SKPath(wide);
        var o = Outline.Of(simple);
        made = o.Rule;
        Tell(o, tell);
        return Ok;
    }
    public static int MilUtility_PathGeometryOutline(MilMatrix3x2D* m, FillRule rule, byte* data, uint size, double tolerance, bool relative, PathGeometry.AddFigureToListDelegate tell, out FillRule made)
    {
        using var fill = O(data, size, rule, m).Fill();
        using var simple = fill.Simplify() ?? new SKPath(fill);
        var o = Outline.Of(simple);
        made = o.Rule;
        Tell(o, tell);
        return Ok;
    }
    public static int MilUtility_PathGeometryFlatten(MilMatrix3x2D* m, FillRule rule, byte* data, uint size, double tolerance, bool relative, PathGeometry.AddFigureToListDelegate tell, out FillRule made)
    {
        var o = O(data, size, rule, m);
        if (relative)
        {
            var b = o.Bounds();
            if (!b.IsEmpty) tolerance *= Math.Max(b.Width, b.Height);
        }
        made = rule;
        Tell(o.Flat(Math.Max(tolerance, 1e-6)), tell);
        return Ok;
    }

    public static void MilUtility_GetTileBrushMapping(D3DMATRIX* transform, D3DMATRIX* relative, Stretch stretch, AlignmentX x, AlignmentY y, BrushMappingMode portUnits, BrushMappingMode boxUnits, Rect* shape, Rect* content, ref Rect port, ref Rect box, out D3DMATRIX mapping, out int isEmpty)
    {
        mapping = default;
        if (portUnits == BrushMappingMode.RelativeToBoundingBox) port = TileBrush.Within(port, *shape);
        if (boxUnits == BrushMappingMode.RelativeToBoundingBox) box = TileBrush.Within(box, *content);
        isEmpty = port.IsEmpty || box.IsEmpty || !(port.Width > 0) || !(port.Height > 0) || !(box.Width > 0) || !(box.Height > 0) ? 1 : 0;
        if (isEmpty != 0) return;
        static Matrix Flat(D3DMATRIX* m) => m == null ? Matrix.Identity : new(m->_11, m->_12, m->_21, m->_22, m->_41, m->_42);
        var all = TileBrush.Fit(port, box, stretch, x, y);
        var r = Flat(relative);
        if (!r.IsIdentity && shape->Width > 0 && shape->Height > 0)
        {
            all.Translate(-shape->X, -shape->Y);
            all.Scale(1 / shape->Width, 1 / shape->Height);
            all.Append(r);
            all.Scale(shape->Width, shape->Height);
            all.Translate(shape->X, shape->Y);
        }
        all.Append(Flat(transform));
        (mapping._11, mapping._12, mapping._21, mapping._22, mapping._41, mapping._42, mapping._33, mapping._44) = ((float)all.M11, (float)all.M12, (float)all.M21, (float)all.M22, (float)all.OffsetX, (float)all.OffsetY, 1, 1);
    }

    public static int MIL3DCalcProjected2DBounds(ref D3DMATRIX m, ref MILUtilities.MILRect3D box, out MILUtilities.MilRectF bounds)
    {
        float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
        for (var i = 0; i < 8; i++)
        {
            var (x, y, z) = (box.X + (i & 1) * box.LengthX, box.Y + (i >> 1 & 1) * box.LengthY, box.Z + (i >> 2) * box.LengthZ);
            var w = x * m._14 + y * m._24 + z * m._34 + m._44;
            if (w <= 0)
            {
                // It reaches behind the eye, and nothing can be said of where it ends.
                bounds = new() { Left = float.MinValue, Top = float.MinValue, Right = float.MaxValue, Bottom = float.MaxValue };
                return Ok;
            }
            var (px, py) = ((x * m._11 + y * m._21 + z * m._31 + m._41) / w, (x * m._12 + y * m._22 + z * m._32 + m._42) / w);
            (left, top, right, bottom) = (Math.Min(left, px), Math.Min(top, py), Math.Max(right, px), Math.Max(bottom, py));
        }
        bounds = new() { Left = left, Top = top, Right = right, Bottom = bottom };
        return Ok;
    }

    public static void MilUtility_CopyPixelBuffer(byte* to, uint toSize, uint toStride, uint toBit, byte* from, uint fromSize, uint fromStride, uint fromBit, uint height, uint bits)
    {
        for (uint y = 0; y < height; y++, to += toStride, from += fromStride)
        {
            if (toBit % 8 == 0 && fromBit % 8 == 0 && bits % 8 == 0)
            {
                Buffer.MemoryCopy(from + fromBit / 8, to + toBit / 8, bits / 8, bits / 8);
                continue;
            }
            for (uint i = 0; i < bits; i++)
            {
                var (f, t) = (fromBit + i, toBit + i);
                var on = from[f / 8] >> (int)(7 - f % 8) & 1;
                var mask = (byte)(0x80 >> (int)(t % 8));
                to[t / 8] = on != 0 ? (byte)(to[t / 8] | mask) : (byte)(to[t / 8] & ~mask);
            }
        }
    }

    // Letters as shapes.

    public static int MilGlyphRun_GetGlyphOutline(IntPtr face, ushort glyph, bool sideways, double size, out byte* data, out uint length, out FillRule rule)
    {
        var cut = Cut.Find(face);
        var path = new SKPath();
        if (cut != null)
        {
            // Drawn large and made small again, which keeps the rounding out.
            const float Large = 2048;
            using var font = new SKFont(cut.Face.Typeface, Large) { Hinting = SKFontHinting.None, Subpixel = true, LinearMetrics = true, Embolden = cut.Bold, SkewX = cut.Oblique ? -1f / 3 : 0 };
            if (font.GetGlyphPath(glyph) is { } p) path = p;
        }
        var m = Matrix.Identity;
        m.Scale(size / 2048, size / 2048);
        if (sideways) m.Rotate(90);
        var o = Outline.Of(path).With(m);
        rule = o.Rule = FillRule.Nonzero;
        path.Dispose();
        var all = o.Write();
        data = (byte*)NativeMemory.Alloc((nuint)all.Length);
        length = (uint)all.Length;
        all.CopyTo(new Span<byte>(data, all.Length));
        return Ok;
    }
    public static int MilGlyphRun_ReleasePathGeometryData(byte* data) { NativeMemory.Free(data); return Ok; }
}
