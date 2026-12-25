#nullable enable
using System;
using System.Collections.Concurrent;
using System.Threading;
using Portable.Documents;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

// What WPF asks its native library for: the layout of documents (see Documents), and the parts for natural languages,
// which are not there.
namespace Portable.Framework;

internal static unsafe class PresentationNative
{
    private static readonly ConcurrentDictionary<nint, object> s_objects = [];
    private static long s_next = 0x10000;

    private static nint Keep(object what)
    {
        var number = (nint)Interlocked.Increment(ref s_next);
        s_objects[number] = what;
        return number;
    }

    private static Engine At(nint context) => s_objects.TryGetValue(context, out var e) ? (Engine)e : throw new Fault(tserrInvalidParameter);

    // Errors of the document's side go back to it as codes; what is wrong on this side it gets as it is.
    private static int Do<T>(T arguments, Action<T> what)
    {
        try { what(arguments); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    // ---- the context

    public static int CreateInstalledObjectsInfo(ref FSIMETHODS containers, ref FSIMETHODS subpages, out nint objects, out int count)
    {
        objects = Keep(new Installed(containers, subpages));
        count = 4;
        return fserrNone;
    }

    public static int DestroyInstalledObjectsInfo(nint objects)
    {
        s_objects.TryRemove(objects, out _);
        return fserrNone;
    }

    public static int CreateDocContext(ref FSCONTEXTINFO info, out nint context)
    {
        context = 0;
        if (!s_objects.TryGetValue(info.pInstalledObjects, out var installed)) return tserrInvalidParameter;
        var e = new Engine(info, (Installed)installed);
        var number = Keep(e);
        try
        {
            // It answers with the two functions below.
            Engine.Check(e.Margins.pfnGetObjectHandlerInfo(e.Client, Engine.FloaterKind, number));
            Engine.Check(e.Margins.pfnGetObjectHandlerInfo(e.Client, Engine.TableKind, number));
            Engine.Check(e.Containers.pfnCreateContext(e.Client, number, 0, info.fsffi, Engine.ContainerKind, out e.ContainerContext));
            Engine.Check(e.Subpages.pfnCreateContext(e.Client, number, 0, info.fsffi, Engine.SubpageKind, out e.SubpageContext));
        }
        catch (Fault f)
        {
            s_objects.TryRemove(number, out _);
            return f.Code;
        }
        context = number;
        return fserrNone;
    }

    public static int DestroyDocContext(nint context)
    {
        if (!s_objects.TryRemove(context, out var o)) return fserrNone;
        var e = (Engine)o;
        try
        {
            Engine.Check(e.Containers.pfnDestroyContext(e.ContainerContext));
            Engine.Check(e.Subpages.pfnDestroyContext(e.SubpageContext));
            return fserrNone;
        }
        catch (Fault f) { return f.Code; }
    }

    public static int GetFloaterHandlerInfo(ref FSFLOATERINIT floater, nint context)
    {
        At(context).Floaters = floater.fsfloatercbk;
        return fserrNone;
    }

    public static int GetTableObjHandlerInfo(ref FSTABLEOBJINIT table, nint context)
    {
        At(context).Tables = table;
        return fserrNone;
    }

    // ---- pages

    private const FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA FirstOnPage = FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaPageAndColumn;

    public static int FsCreatePageBottomless(nint context, nint section, out FSFMTRBL result, out nint page)
    {
        result = FSFMTRBL.fmtrblGoalReached;
        page = 0;
        try
        {
            var p = new Page(At(context));
            p.ReadSection(section);
            p.Format(false, null, false, true, true, FirstOnPage);
            page = p.Number;
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsUpdateBottomlessPage(nint context, nint page, nint section, out FSFMTRBL result)
    {
        result = FSFMTRBL.fmtrblGoalReached;
        try
        {
            var e = At(context);
            var p = e.Get<Page>(page);
            p.ReadSection(section);
            p.Change(true);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    /// <summary>The next page begins here.</summary>
    private sealed class PageRest : Rest
    {
        public required TrackRest Column;
        public override void Destroy(Engine e) => Column.Destroy(e);
        public override Rest Copy(Engine e) => new PageRest { Name = Name, Column = (TrackRest)Column.Copy(e) };
    }

    private static Outcome Fill(Engine e, Page p, nint record, nint section, out nint rest)
    {
        var from = record != 0 ? e.Get<PageRest>(record) : null;
        p.ReadSection(from?.Name ?? section);
        p.Whole = true;
        var o = p.Format(true, from?.Column, from != null, true, false, FirstOnPage);
        rest = o.Rest is TrackRest t ? e.Keep(new PageRest { Name = p.Name, Column = t }) : 0;
        return o;
    }

    public static int FsCreatePageFinite(nint context, nint record, nint section, out FSFMTR result, out nint page, out nint rest)
    {
        result = default;
        page = rest = 0;
        try
        {
            var e = At(context);
            var p = new Page(e);
            result = Fill(e, p, record, section, out rest).Report;
            page = p.Number;
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsUpdateFinitePage(nint context, nint page, nint record, nint section, out FSFMTR result, out nint rest)
    {
        result = default;
        rest = 0;
        try
        {
            var e = At(context);
            var p = e.Get<Page>(page);
            Engine.Check(e.General.pfnUpdGetSegmentChange(e.Client, p.Segment, out _));
            p.DestroyTracks();
            p.Update = new() { fskupd = FSKUPDATE.fskupdNew };
            result = Fill(e, p, record, section, out rest).Report;
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsDestroyPage(nint context, nint page) => DestroyPage(context, page);
    public static int FsDestroySubpage(nint context, nint page) => DestroyPage(context, page);

    private static int DestroyPage(nint context, nint page)
    {
        try { At(context).Find<Page>(page)?.Destroy(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsClearUpdateInfoInPage(nint context, nint page) => Do((context, page), a => At(a.context).Get<Page>(a.page).ClearUpdate());
    public static int FsClearUpdateInfoInSubpage(nint context, nint page) => Do((context, page), a => At(a.context).Find<Page>(a.page)?.ClearUpdate());

    // ---- what is left for the next page

    private static int DestroyRest(nint context, nint record)
    {
        try
        {
            var e = At(context);
            if (e.Find<Rest>(record) is not { } rest) return fserrNone;
            e.Forget(record);
            rest.Destroy(e);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    private static int CopyRest(nint context, nint record, out nint copy)
    {
        copy = 0;
        try
        {
            var e = At(context);
            if (record != 0) copy = e.Keep(e.Get<Rest>(record).Copy(e));
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsDestroyPageBreakRecord(nint context, nint record) => DestroyRest(context, record);
    public static int FsDestroySubpageBreakRecord(nint context, nint record) => DestroyRest(context, record);
    public static int FsDestroySubtrackBreakRecord(nint context, nint record) => DestroyRest(context, record);
    public static int FsDuplicateSubpageBreakRecord(nint context, nint record, out nint copy) => CopyRest(context, record, out copy);
    public static int FsDuplicateSubtrackBreakRecord(nint context, nint record, out nint copy) => CopyRest(context, record, out copy);

    // ---- pages inside a page

    private static nint MarginAfter(Page p) => p.Tracks.Count != 0 ? p.Tracks[^1].MarginAfter(0) : 0;

    public static int FsCreateSubpageBottomless(nint context, nint segment, int suppress, uint direction, int width, int u, int du, int v,
        int count, FSCOLUMNINFO* columns, int cSegmentAreas, nint* segments, int* spans, int cHeightAreas, int* heights, int* heightSpans, int interruptible,
        out FSFMTRBL result, out nint page, out int used, out FSBBOX box, out nint margin, out int above, out int uninterruptible)
    {
        result = FSFMTRBL.fmtrblGoalReached;
        page = margin = 0;
        used = above = uninterruptible = 0;
        box = default;
        try
        {
            var p = new Page(At(context)) { Direction = direction, Segment = segment, Rect = new(0, 0, width, Engine.Endless / 2), Margin = new(u, v, du, 0) };
            p.SetColumns(new(columns, count));
            p.Format(false, null, false, suppress != 0, true, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaNone);
            (page, used, box, margin, above) = (p.Number, p.Used, p.Box, MarginAfter(p), p.Tracks[0].Above);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsUpdateBottomlessSubpage(nint context, nint page, nint segment, int suppress, uint direction, int width, int u, int du, int v,
        int count, FSCOLUMNINFO* columns, int cSegmentAreas, nint* segments, int* spans, int cHeightAreas, int* heights, int* heightSpans, int interruptible,
        out FSFMTRBL result, out int used, out FSBBOX box, out nint margin, out int above, out int uninterruptible)
    {
        result = FSFMTRBL.fmtrblGoalReached;
        margin = 0;
        used = above = uninterruptible = 0;
        box = default;
        try
        {
            var p = At(context).Get<Page>(page);
            (p.Direction, p.Segment, p.Rect, p.Margin) = (direction, segment, new(0, 0, width, Engine.Endless / 2), new(u, v, du, 0));
            p.SetColumns(new(columns, count));
            p.Change(suppress != 0);
            (used, box, margin, above) = (p.Used, p.Box, MarginAfter(p), p.Tracks[0].Above);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsCreateSubpageFinite(nint context, nint record, int fromPage, nint segment, nint rejector, int mayBeEmpty, int suppress, uint direction,
        int width, int height, ref FSRECT marginRect, int count, FSCOLUMNINFO* columns, int balance, int cSegmentAreas, nint* segments, int* spans,
        int cHeightAreas, int* heights, int* heightSpans, int overhang, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA hardBreak,
        out FSFMTR result, out nint page, out nint rest, out int used, out FSBBOX box, out nint margin, out int above)
    {
        result = default;
        page = rest = margin = 0;
        used = above = 0;
        box = default;
        try
        {
            var e = At(context);
            var p = new Page(e) { Direction = direction, Segment = segment, Rect = new(0, 0, width, height), Margin = marginRect };
            p.SetColumns(new(columns, count));
            var o = p.Format(true, record != 0 ? e.Get<TrackRest>(record) : null, fromPage != 0, suppress != 0, mayBeEmpty != 0, hardBreak);
            result = o.Report;
            if (o.NoProgress) { p.Destroy(); return fserrNone; }
            (page, used, box, above) = (p.Number, p.Used, p.Box, p.Tracks[0].Above);
            if (o.Rest is TrackRest t) rest = e.Keep(t);
            else margin = MarginAfter(p);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    // ---- paragraphs inside a paragraph

    public static int FsFormatSubtrackBottomless(nint context, nint segment, int area, nint geometry, int suppress, uint direction, int u, int du, int v,
        nint marginIn, FSKCLEAR clearIn, int interruptible, out FSFMTRBL result, out nint track, out int used, out FSBBOX box, out nint marginOut,
        out FSKCLEAR clearOut, out int above, out int interruptibleOut)
    {
        result = FSFMTRBL.fmtrblGoalReached;
        track = marginOut = 0;
        used = above = interruptibleOut = 0;
        box = default;
        clearOut = FSKCLEAR.fskclearNone;
        try
        {
            var e = At(context);
            var t = new Track(e, segment);
            t.Format(new Place
            {
                Geometry = e.Get<Geometry>(geometry), GeometryNumber = geometry, Direction = direction, U = u, Du = du, V = v, Bottom = Engine.Endless,
                Margin = marginIn, Clear = clearIn, Suppress = suppress != 0, MayBeEmpty = true,
            });
            (track, used, box, marginOut, clearOut, above) = (t.Number, t.Used, t.Box, t.MarginAfter(marginIn), t.ClearAfter, t.Above);
            return fserrNone;
        }
        catch (Again) { At(context).Again = true; return tserrInvalidFormatterResult; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsUpdateBottomlessSubtrack(nint context, nint track, nint segment, int area, nint geometry, int suppress, uint direction, int u, int du, int v,
        nint marginIn, FSKCLEAR clearIn, int interruptible, out FSFMTRBL result, out int used, out FSBBOX box, out nint marginOut,
        out FSKCLEAR clearOut, out int above, out int interruptibleOut)
    {
        result = FSFMTRBL.fmtrblGoalReached;
        marginOut = 0;
        used = above = interruptibleOut = 0;
        box = default;
        clearOut = FSKCLEAR.fskclearNone;
        try
        {
            var e = At(context);
            var t = e.Get<Track>(track);
            t.Change(new Place
            {
                Geometry = e.Get<Geometry>(geometry), GeometryNumber = geometry, Direction = direction, U = u, Du = du, V = v, Bottom = Engine.Endless,
                Margin = marginIn, Clear = clearIn, Suppress = suppress != 0, MayBeEmpty = true,
            });
            (used, box, marginOut, clearOut, above) = (t.Used, t.Box, t.MarginAfter(marginIn), t.ClearAfter, t.Above);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsSynchronizeBottomlessSubtrack(nint context, nint track, nint geometry, uint direction, int dv) => Do((context, track, geometry, direction, dv), a =>
    {
        var e = At(a.context);
        e.Get<Track>(a.track).Shift(new Place { Geometry = e.Get<Geometry>(a.geometry), GeometryNumber = a.geometry, Direction = a.direction }, a.dv);
    });

    public static int FsFormatSubtrackFinite(nint context, nint record, int fromPage, nint segment, int area, nint rejector, nint geometry, int mayBeEmpty,
        int suppress, uint direction, ref FSRECT rect, nint marginIn, FSKCLEAR clearIn, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA hardBreak,
        out FSFMTR result, out nint track, out nint rest, out int used, out FSBBOX box, out nint marginOut, out FSKCLEAR clearOut, out int above)
    {
        result = default;
        track = rest = marginOut = 0;
        used = above = 0;
        box = default;
        clearOut = FSKCLEAR.fskclearNone;
        try
        {
            var e = At(context);
            var t = new Track(e, segment);
            var o = t.Format(new Place
            {
                Geometry = e.Get<Geometry>(geometry), GeometryNumber = geometry, Direction = direction, U = rect.u, Du = rect.du, V = rect.v,
                Bottom = rect.v + rect.dv, Finite = true, Margin = marginIn, Clear = clearIn, Suppress = suppress != 0, MayBeEmpty = mayBeEmpty != 0,
                HardBreak = hardBreak, From = record != 0 ? e.Get<TrackRest>(record) : null, FromPage = fromPage != 0,
            });
            result = o.Report;
            if (o.NoProgress) { t.Destroy(); return fserrNone; }
            (track, used, box, clearOut, above) = (t.Number, t.Used, t.Box, t.ClearAfter, t.Above);
            if (o.Rest is TrackRest r) rest = e.Keep(r);
            else marginOut = t.MarginAfter(marginIn);
            return fserrNone;
        }
        catch (Again) { At(context).Again = true; return tserrInvalidFormatterResult; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsDestroySubtrack(nint context, nint track) => Do((context, track), a => At(a.context).Find<Track>(a.track)?.Destroy());
    public static int FsClearUpdateInfoInSubtrack(nint context, nint track) => Do((context, track), a => At(a.context).Find<Track>(a.track)?.ClearUpdate());

    // ---- questions

    public static int FsQueryPageDetails(nint context, nint page, out FSPAGEDETAILS details)
    {
        details = default;
        try { details = At(context).Get<Page>(page).PageDetails(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryPageSectionList(nint context, nint page, int size, FSSECTIONDESCRIPTION* sections, out int count)
    {
        count = 0;
        try
        {
            var p = At(context).Get<Page>(page);
            if (size > 0) sections[count++] = p.Section();
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQuerySectionDetails(nint context, nint section, out FSSECTIONDETAILS details)
    {
        details = default;
        try { details = At(context).Get<PageSection>(section).Page.SectionDetails(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    private static int Columns(Page p, int size, FSTRACKDESCRIPTION* columns)
    {
        var n = Math.Min(size, p.Tracks.Count);
        for (var i = 0; i < n; i++) columns[i] = p.Tracks[i].Describe();
        return n;
    }

    public static int FsQuerySectionBasicColumnList(nint context, nint section, int size, FSTRACKDESCRIPTION* columns, out int count)
    {
        count = 0;
        try { count = Columns(At(context).Get<PageSection>(section).Page, size, columns); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQuerySubpageBasicColumnList(nint context, nint page, int size, FSTRACKDESCRIPTION* columns, out int count)
    {
        count = 0;
        try { count = Columns(At(context).Get<Page>(page), size, columns); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQuerySubpageDetails(nint context, nint page, out FSSUBPAGEDETAILS details)
    {
        details = default;
        try { details = At(context).Get<Page>(page).SubpageDetails(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTrackDetails(nint context, nint track, out FSTRACKDETAILS details)
    {
        details = default;
        try { details.cParas = track != 0 ? At(context).Get<Track>(track).Paras.Count : 0; return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQuerySubtrackDetails(nint context, nint track, out FSSUBTRACKDETAILS details)
    {
        details = default;
        try
        {
            var t = At(context).Get<Track>(track);
            details = new() { fsupdinf = t.Update, nms = t.Segment, fsrc = t.Rect, cParas = t.Paras.Count };
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTrackParaList(nint context, nint track, int size, FSPARADESCRIPTION* paras, out int count) => Paras(context, track, size, paras, out count);
    public static int FsQuerySubtrackParaList(nint context, nint track, int size, FSPARADESCRIPTION* paras, out int count) => Paras(context, track, size, paras, out count);

    private static int Paras(nint context, nint track, int size, FSPARADESCRIPTION* paras, out int count)
    {
        count = 0;
        try
        {
            var t = At(context).Get<Track>(track);
            for (; count < size && count < t.Paras.Count; count++) paras[count] = t.Paras[count].Describe();
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTextDetails(nint context, nint para, out FSTEXTDETAILS details)
    {
        details = default;
        try
        {
            details.fsktd = FSKTEXTDETAILS.fsktdFull;
            details.u.full = At(context).Get<Paragraph>(para).Details();
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryLineListSingle(nint context, nint para, int size, FSLINEDESCRIPTIONSINGLE* lines, out int count)
    {
        count = 0;
        try
        {
            var t = At(context).Get<Paragraph>(para);
            for (; count < size && count < t.Lines.Count; count++) lines[count] = Paragraph.Single(t.Lines[count]);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryLineListComposite(nint context, nint para, int size, FSLINEDESCRIPTIONCOMPOSITE* lines, out int count)
    {
        count = 0;
        try
        {
            var t = At(context).Get<Paragraph>(para);
            for (; count < size && count < t.Lines.Count; count++) lines[count] = t.Several(t.Lines[count]);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryLineCompositeElementList(nint context, nint line, int size, FSLINEELEMENT* pieces, out int count)
    {
        count = 0;
        try
        {
            var l = At(context).Get<Line>(line);
            for (; count < size && count < l.Pieces.Count; count++) pieces[count] = Paragraph.Element(l.Pieces[count]);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryAttachedObjectList(nint context, nint para, int size, FSATTACHEDOBJECTDESCRIPTION* objects, out int count)
    {
        count = 0;
        try
        {
            var t = At(context).Get<Paragraph>(para);
            for (; count < size && count < t.Objects.Count; count++) objects[count] = Paragraph.Attached(t.Objects[count]);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryFigureObjectDetails(nint context, nint para, out FSFIGUREDETAILS details)
    {
        details = default;
        try { details = At(context).Get<Figure>(para).Details(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryFloaterDetails(nint context, nint para, out FSFLOATERDETAILS details)
    {
        details = default;
        try { details = At(context).Get<Floater>(para).Details(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTableObjDetails(nint context, nint para, out FSTABLEOBJDETAILS details)
    {
        details = default;
        try { details = At(context).Get<Table>(para).Details(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTableObjTableProperDetails(nint context, nint table, out FSTABLEDETAILS details)
    {
        details = default;
        try { details = At(context).Get<Table>(table).Proper(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTableObjRowList(nint context, nint table, int size, FSTABLEROWDESCRIPTION* rows, out int count)
    {
        count = 0;
        try
        {
            var t = At(context).Get<Table>(table);
            for (; count < size && count < t.Rows.Count; count++) rows[count] = t.Describe(t.Rows[count]);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTableObjRowDetails(nint context, nint row, out FSTABLEROWDETAILS details)
    {
        details = default;
        try { details = At(context).Get<Row>(row).Details(); return fserrNone; }
        catch (Fault e) { return e.Code; }
    }

    public static int FsQueryTableObjCellList(nint context, nint row, int size, FSKUPDATE* updates, nint* cells, FSTABLEKCELLMERGE* merge, out int count)
    {
        count = 0;
        try
        {
            var r = At(context).Get<Row>(row);
            for (; count < size && count < r.Cells.Length; count++)
                (updates[count], cells[count], merge[count]) = (FSKUPDATE.fskupdNew, r.Cells[count], r.Merge[count]);
            return fserrNone;
        }
        catch (Fault e) { return e.Code; }
    }

    // ---- what is not needed here: nothing is ever compared, balanced between columns or put into footnotes

    public static int FsCompareSubpages(nint context, nint before, nint after, out FSCOMPRESULT result)
    {
        result = FSCOMPRESULT.fscmprChangeInside;
        return fserrNone;
    }

    public static int FsCompareSubtrack(nint context, nint before, nint after, uint direction, out FSCOMPRESULT result, out int dv)
    {
        result = FSCOMPRESULT.fscmprChangeInside;
        dv = 0;
        return fserrNone;
    }

    public static int FsTransferDisplayInfoSubpage(nint context, nint before, nint after) => fserrNone;
    public static int FsTransferDisplayInfoSubtrack(nint context, nint before, nint after) => fserrNone;

    public static int FsGetNumberSubpageFootnotes(nint context, nint page, out int count)
    {
        count = 0;
        return fserrNone;
    }

    public static int FsGetNumberSubtrackFootnotes(nint context, nint track, out int count)
    {
        count = 0;
        return fserrNone;
    }

    public static int FsGetSubpageFootnoteInfo(nint context, nint page, int size, int first, out uint direction, FSFTNINFO* notes, out int last)
    {
        direction = 0;
        last = 0;
        return fserrNone;
    }

    public static int FsGetSubpageColumnBalancingInfo(nint context, nint page, out uint direction, out int lines, out int height, out int smallest)
    {
        direction = 0;
        lines = height = smallest = 0;
        return fserrNone;
    }

    public static int FsGetSubtrackColumnBalancingInfo(nint context, nint track, uint direction, out int lines, out int height, out int smallest)
    {
        lines = height = smallest = 0;
        return fserrNone;
    }

    // ---- writing directions

    public static int FsTransformRectangle(uint from, ref FSRECT page, ref FSRECT rect, uint to, out FSRECT result)
    {
        result = Geometry.Turn(page, rect, from, to);
        return fserrNone;
    }

    public static int FsTransformBbox(uint from, ref FSRECT page, ref FSBBOX box, uint to, out FSBBOX result)
    {
        result = box;
        result.fsrc = Geometry.Turn(page, box.fsrc, from, to);
        return fserrNone;
    }

    // ---- natural languages

    // Nothing is hyphenated then.
    public static nint NlCreateHyphenator() => 0;
    public static void NlDestroyHyphenator(ref nint hyphenator) => hyphenator = 0;
    public static void NlHyphenate(nint hyphenator, char[] text, int length, int locale, byte[] breaks, int count) => Array.Clear(breaks);

    // WPF does without a speller when there is no library for it.
    public static void NlLoad() => throw new DllNotFoundException("There is no speller here.");
    public static void NlUnload() { }
    public static void NlGetClassObject(ref Guid type, ref Guid face, out object found) => throw new DllNotFoundException("There is no speller here.");
}
