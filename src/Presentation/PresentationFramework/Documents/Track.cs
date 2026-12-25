#nullable enable
using System;
using System.Collections.Generic;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace Portable.Documents;

/// <summary>Where a paragraph has to go and what came before it.</summary>
internal struct Place
{
    public Geometry Geometry;
    public nint GeometryNumber;
    public uint Direction;
    public int U, Du, V;
    /// <summary>The lower edge of the page, or <see cref="Engine.Endless"/>.</summary>
    public int Bottom;
    /// <summary>The margin state after the paragraph before (borrowed).</summary>
    public nint Margin;
    public FSKCLEAR Clear;
    public bool Finite, MayBeEmpty, Suppress, FromPage;
    public FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA HardBreak;
    public Rest? From;

    public readonly int Left => Finite ? Math.Max(Bottom - V, 0) : Engine.Endless;
}

/// <summary>What is left of a paragraph for the next page or column.</summary>
internal abstract class Rest
{
    /// <summary>The paragraph to go on with.</summary>
    public nint Name;
    public abstract void Destroy(Engine e);
    public abstract Rest Copy(Engine e);
}

/// <summary>
/// The paragraph starts anew on the next page. Nothing of it is on this one, so until then another may have taken its
/// place; the last one that is on this page tells which it is.
/// </summary>
internal sealed class FromStart : Rest
{
    public nint After;
    public override void Destroy(Engine e) { }
    public override Rest Copy(Engine e) => new FromStart { Name = Name, After = After };
}

/// <summary>Why a paragraph or a column ended.</summary>
internal struct Outcome
{
    public FSFMTRKSTOP Stop;
    public bool Forced;
    public Rest? Rest;

    public static Outcome Done => default;
    public static Outcome Nothing(FSFMTRKSTOP why) => new() { Stop = why };
    public readonly bool NoProgress => Stop >= FSFMTRKSTOP.fmtrNoProgressOutOfSpace;
    public readonly FSFMTR Report => new() { kstop = Stop, fForcedProgress = Forced ? 1 : 0 };
}

/// <summary>A paragraph in its place.</summary>
internal abstract class Para(Engine engine)
{
    protected readonly Engine E = engine;
    public nint Name, Client;
    public int Kind;
    public FSPAP Properties;
    public FSUPDATEINFO Update = new() { fskupd = FSKUPDATE.fskupdNew };
    /// <summary>The height with the space above.</summary>
    public int Used;
    public int Above;
    public FSBBOX Box;
    /// <summary>The margin state after it (owned).</summary>
    public nint After;
    public FSKCLEAR ClearAfter;
    /// <summary>Beside a text: where it does not fit it may come on the next page, and the text does not wait for it.</summary>
    public bool MayWait;
    /// <summary>What stood on the page before it.</summary>
    public Mark Mark;
    // For the question whether it may stay when the document changes.
    protected nint MarginBefore;
    protected int PlacedU, PlacedDu, PlacedV;
    protected bool PlacedSuppress, BesideFloaters;
    /// <summary>There are floaters in it, however deep: these have to be put into the page again when it is laid out anew.</summary>
    public bool LeavesFloaters;

    /// <summary>The number the document's side queries it by.</summary>
    public abstract nint Number { get; }

    public abstract Outcome Format(in Place place);

    /// <summary>Lays out the changed paragraph again, keeping what the program already shows of it.</summary>
    public abstract void Change(in Place place, FSKCHANGE change);

    protected virtual void Moved(in Place place, int dv) { }
    /// <summary>The changes are shown. From now on it is as new or as old as what it stands in.</summary>
    public virtual void ClearUpdate() => Update = new() { fskupd = FSKUPDATE.fskupdInherited };
    protected abstract void DestroyContent();

    protected void Remember(in Place p)
    {
        if (MarginBefore != 0) E.Drop(ref MarginBefore);
        MarginBefore = E.Copy(p.Margin);
        (PlacedU, PlacedDu, PlacedV, PlacedSuppress) = (p.U, p.Du, p.V, p.Suppress);
        BesideFloaters = p.Geometry.Count != 0;
    }

    /// <summary>Nothing of what it was laid out from is different here, except perhaps the height.</summary>
    protected virtual bool Fits(in Place p) => !BesideFloaters && p.Geometry.Count == 0 && p.U == PlacedU && p.Du == PlacedDu
        && p.Suppress == PlacedSuppress && E.Same(p.Margin, MarginBefore);

    /// <summary>The unchanged paragraph of a changed document: it stays, moves, or is laid out again for its new place.</summary>
    public void Stay(in Place p)
    {
        if (Update.fskupd == FSKUPDATE.fskupdInherited) Update.fskupd = FSKUPDATE.fskupdNoChange;
        if (LeavesFloaters || !Fits(p)) { Change(p, FSKCHANGE.fskchNone); return; }
        var dv = p.V - PlacedV;
        if (dv != 0) Shift(p, dv);
    }

    public void Shift(in Place p, int dv)
    {
        PlacedV += dv;
        if (Box.fDefined != 0) Box.fsrc.v += dv;
        Moved(p, dv);
        if (Update.fskupd is FSKUPDATE.fskupdInherited or FSKUPDATE.fskupdNoChange or FSKUPDATE.fskupdShifted)
            Update = new() { fskupd = FSKUPDATE.fskupdShifted, dvrShifted = Update.dvrShifted + dv };
    }

    public void Destroy()
    {
        DestroyContent();
        E.Drop(ref After);
        E.Drop(ref MarginBefore);
        var client = Client;
        Client = 0;
        if (client != 0) Engine.Check(E.General.pfnDestroyParaclient(E.Client, client));
    }

    public FSPARADESCRIPTION Describe() => new()
    {
        fsupdinf = Update, pfspara = Number, pfsparaclient = Client, nmp = Name, idobj = Kind,
        dvrUsed = Used, fsbbox = Box, dvrTopSpace = Above,
    };

    public static void Join(ref FSBBOX all, in FSBBOX one)
    {
        if (one.fDefined == 0) return;
        if (all.fDefined == 0) { all = one; return; }
        int u = Math.Min(all.fsrc.u, one.fsrc.u), v = Math.Min(all.fsrc.v, one.fsrc.v);
        int r = Math.Max(all.fsrc.u + all.fsrc.du, one.fsrc.u + one.fsrc.du), b = Math.Max(all.fsrc.v + all.fsrc.dv, one.fsrc.v + one.fsrc.dv);
        all.fsrc = new(u, v, r - u, b - v);
    }
}

/// <summary>A column, or the content of a section, a list, a cell: paragraphs one under another.</summary>
internal sealed class Track(Engine engine, nint segment)
{
    private readonly Engine E = engine;
    private nint _number;

    public nint Segment { get; } = segment;
    public nint Number => _number == 0 ? _number = E.Keep(this) : _number;
    public List<Para> Paras = [];
    public FSUPDATEINFO Update = new() { fskupd = FSKUPDATE.fskupdNew };
    public uint Direction;
    public FSRECT Rect;
    public FSBBOX Box;
    /// <summary>The space above the first paragraph.</summary>
    public int Above;
    public int Used;
    public FSKCLEAR ClearAfter;

    private nint First()
    {
        Engine.Check(E.General.pfnGetFirstPara(E.Client, Segment, out var found, out var name));
        return found != 0 ? name : 0;
    }

    private nint Next(nint name)
    {
        Engine.Check(E.General.pfnGetNextPara(E.Client, Segment, name, out var found, out var next));
        return found != 0 ? next : 0;
    }

    private FSPAP PropertiesOf(nint name)
    {
        var p = new FSPAP();
        Engine.Check(E.General.pfnGetParaProperties(E.Client, name, ref p));
        return p;
    }

    private Para Make(nint name, in FSPAP properties)
    {
        Para p = properties.idobj switch
        {
            fsidobjText => new Paragraph(E),
            Engine.ContainerKind => new Nested(E, E.Containers, E.ContainerContext),
            Engine.SubpageKind => new Nested(E, E.Subpages, E.SubpageContext),
            Engine.FloaterKind => new Floater(E),
            Engine.TableKind => new Table(E),
            _ => throw new Fault(tserrNotImplemented),
        };
        p.Name = name;
        p.Kind = properties.idobj;
        p.Properties = properties;
        Engine.Check(E.General.pfnCreateParaclient(E.Client, name, out p.Client));
        return p;
    }

    // ---- laying out

    private struct Flow
    {
        public int V;
        public Para? Last;
    }

    private static Place At(in Place start, in Flow flow) => start with
    {
        V = flow.V,
        Margin = flow.Last != null ? flow.Last.After : start.Margin,
        Clear = flow.Last != null ? flow.Last.ClearAfter : start.Clear,
        Suppress = start.Suppress && flow.V == start.V,
        MayBeEmpty = start.MayBeEmpty || flow.Last != null,
        HardBreak = flow.Last == null ? start.HardBreak : FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaNone,
        From = null,
    };

    private void Finish(in Place start, in Flow flow, int top)
    {
        Direction = start.Direction;
        Above = start.V - top + (Paras.Count != 0 ? Paras[0].Above : 0);
        Used = flow.V - top;
        ClearAfter = flow.Last?.ClearAfter ?? start.Clear;
        Box = default;
        foreach (var p in Paras) Para.Join(ref Box, p.Box);
        Rect = new(start.U, top, start.Du, start.Finite ? Math.Max(start.Bottom - top, Used) : Used);
    }

    /// <summary>The margin state after the last paragraph, for whoever goes on from here.</summary>
    public nint MarginAfter(nint before) => E.Copy(Paras.Count != 0 ? Paras[^1].After : before);

    public Outcome Format(Place start)
    {
        var top = start.V;
        start.V = start.Geometry.Clear(start.Direction, start.U, start.Du, start.V, start.Clear);
        var flow = new Flow { V = start.V };
        try
        {
            var result = start.Finite ? Fill(start, ref flow) : Pour(start, ref flow);
            Finish(start, flow, top);
            return result;
        }
        catch
        {
            DestroyParas();
            throw;
        }
    }

    /// <summary>All of it, however long.</summary>
    private Outcome Pour(in Place start, ref Flow flow)
    {
        for (var name = First(); name != 0; name = Next(name))
        {
            var p = Make(name, PropertiesOf(name));
            Paras.Add(p);
            var floaters = start.Geometry.Count;
            p.Format(At(start, flow));
            p.LeavesFloaters = start.Geometry.Count > floaters;
            flow.V += p.Used;
            flow.Last = p;
        }
        return Outcome.Done;
    }

    /// <summary>As much as goes into the page.</summary>
    private Outcome Fill(in Place start, ref Flow flow)
    {
        var from = start.From as TrackRest;
        var rest = from?.Rest;
        var forced = false;
        // The floaters that did not go into the page before come first, and those that do not go into this one wait again.
        List<(int Para, Rest Left)> waiting = [];
        TrackRest Left(Rest? next)
        {
            var left = new TrackRest { Rest = next };
            foreach (var (_, r) in waiting) left.Waiting.Add(r);
            return left;
        }
        if (from != null)
            foreach (var r in from.Waiting)
            {
                var p = Make(r.Name, PropertiesOf(r.Name));
                Paras.Add(p);
                p.Mark = start.Geometry.Mark;
                var o = p.Format(At(start, flow) with { From = r });
                forced |= o.Forced;
                flow.V += p.Used;
                flow.Last = p;
                if (o.Rest == null) continue;
                o.Rest.Name = r.Name;
                waiting.Add((Paras.Count - 1, o.Rest));
            }
        var stay = Paras.Count;
        var after = (rest as FromStart)?.After ?? 0;
        for (var name = from == null ? First() : after != 0 ? Next(after) : rest?.Name ?? 0; name != 0; name = Next(name))
        {
            var properties = PropertiesOf(name);
            var place = At(start, flow);
            if (rest is not null and not FromStart) place.From = rest;
            var why = place.From == null ? BreakBefore(properties, place) : 0;
            Para? p = null;
            Outcome o;
            if (why != 0) o = Outcome.Nothing(why);
            else
            {
                p = Make(name, properties);
                Paras.Add(p);
                p.Mark = start.Geometry.Mark;
                o = p.Format(place);
            }
            rest = null;
            if (o.NoProgress)
            {
                if (p != null) { start.Geometry.Cut(p.Mark); Paras.RemoveAt(Paras.Count - 1); p.Destroy(); }
                if (Paras.Count == 0) return o;
                var before = name;
                // What is left of it since the page before stays as it is.
                var left = place.From?.Copy(E);
                if (o.Stop is FSFMTRKSTOP.fmtrNoProgressOutOfSpace)
                {
                    TakeWhatKeepsWith(ref before, ref flow, start, stay);
                    for (var i = waiting.Count - 1; i >= 0 && waiting[i].Para >= Paras.Count; i--)
                    {
                        waiting[i].Left.Destroy(E);
                        waiting.RemoveAt(i);
                    }
                }
                return new() { Stop = Broken(o.Stop), Forced = forced, Rest = Left(left ?? new FromStart { Name = before, After = Paras.Count > stay ? Paras[^1].Name : after }) };
            }
            flow.V += p!.Used;
            flow.Last = p;
            forced |= o.Forced;
            if (o.Rest == null) continue;
            o.Rest.Name = name;
            if (o.Stop != FSFMTRKSTOP.fmtrBrokenDelayable) return new() { Stop = o.Stop, Forced = forced, Rest = Left(o.Rest) };
            // Only a floater is left of it, the text goes on here.
            waiting.Add((Paras.Count - 1, o.Rest));
        }
        if (waiting.Count != 0) return new() { Stop = FSFMTRKSTOP.fmtrBrokenDelayable, Forced = forced, Rest = Left(null) };
        return new() { Forced = forced };
    }

    private static FSFMTRKSTOP BreakBefore(in FSPAP p, in Place place)
    {
        if (p.fBreakPageBefore != 0 && place.HardBreak != FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaPageAndColumn)
            return FSFMTRKSTOP.fmtrNoProgressPageBreakBeforePara;
        if (p.fBreakColumnBefore != 0 && place.HardBreak == FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaNone)
            return FSFMTRKSTOP.fmtrNoProgressColumnBreakBeforePara;
        return 0;
    }

    private static FSFMTRKSTOP Broken(FSFMTRKSTOP nothing) => nothing switch
    {
        FSFMTRKSTOP.fmtrNoProgressPageBreak => FSFMTRKSTOP.fmtrBrokenPageBreak,
        FSFMTRKSTOP.fmtrNoProgressPageBreakBeforePara => FSFMTRKSTOP.fmtrBrokenPageBreakBeforePara,
        FSFMTRKSTOP.fmtrNoProgressColumnBreakBeforePara => FSFMTRKSTOP.fmtrBrokenColumnBreakBeforePara,
        _ => FSFMTRKSTOP.fmtrBrokenOutOfSpace,
    };

    /// <summary>A paragraph goes to the next page, and those that must stay with it go too.</summary>
    private void TakeWhatKeepsWith(ref nint name, ref Flow flow, in Place start, int stay)
    {
        var first = Paras.Count;
        while (first > stay && Paras[first - 1].Properties.fKeepWithNext != 0) first--;
        if (first == 0 && !start.MayBeEmpty || first == Paras.Count) return;
        if (first == 0) return;
        name = Paras[first].Name;
        start.Geometry.Cut(Paras[first].Mark);
        for (var i = Paras.Count - 1; i >= first; i--)
        {
            flow.V -= Paras[i].Used;
            Paras[i].Destroy();
            Paras.RemoveAt(i);
        }
        flow.Last = Paras[^1];
    }

    // ---- changes

    /// <summary>The same content after the document or its place has changed; what did not change stays.</summary>
    public void Change(Place start)
    {
        Engine.Check(E.General.pfnUpdGetFirstChangeInSegment(E.Client, Segment, out var found, out var fromFirst, out var before));
        var old = Paras;
        var i = 0;
        Paras = [];
        var top = start.V;
        start.V = start.Geometry.Clear(start.Direction, start.U, start.Du, start.V, start.Clear);
        var flow = new Flow { V = start.V };
        Update = new() { fskupd = FSKUPDATE.fskupdChangeInside };
        try
        {
            void Put(Para p, FSKCHANGE change, ref Flow f)
            {
                Paras.Add(p);
                var place = At(start, f);
                var floaters = start.Geometry.Count;
                if (change == FSKCHANGE.fskchNew) p.Format(place);
                else if (change == FSKCHANGE.fskchNone) p.Stay(place);
                else p.Change(place, change);
                p.LeavesFloaters = start.Geometry.Count > floaters;
                f.V += p.Used;
                f.Last = p;
            }
            var asked = found != 0;
            while (i < old.Count && !(asked && fromFirst != 0))
            {
                var p = old[i++];
                Put(p, FSKCHANGE.fskchNone, ref flow);
                if (asked && p.Name == before) break;
            }
            if (asked)
            {
                for (var name = fromFirst != 0 ? First() : Next(before); name != 0; name = Next(name))
                {
                    Engine.Check(E.General.pfnUpdGetParaChange(E.Client, name, out var change, out var last));
                    var at = change == FSKCHANGE.fskchNew ? -1 : old.FindIndex(i, o => o.Name == name);
                    var properties = PropertiesOf(name);
                    if (at < 0 || old[at].Kind != properties.idobj || old[at] is Table && change != FSKCHANGE.fskchNone)
                        Put(Make(name, properties), FSKCHANGE.fskchNew, ref flow);
                    else
                    {
                        for (; i < at; i++) old[i].Destroy();
                        i = at + 1;
                        old[at].Properties = properties;
                        Put(old[at], change, ref flow);
                        if (change == FSKCHANGE.fskchNone && last != 0)
                        {
                            while (i < old.Count) Put(old[i++], FSKCHANGE.fskchNone, ref flow);
                            break;
                        }
                    }
                }
            }
        }
        finally
        {
            for (; i < old.Count; i++) old[i].Destroy();
        }
        Finish(start, flow, top);
    }

    public void Shift(in Place place, int dv)
    {
        if (dv == 0) return;
        Rect.v += dv;
        if (Box.fDefined != 0) Box.fsrc.v += dv;
        foreach (var p in Paras) p.Shift(place, dv);
        if (Update.fskupd is FSKUPDATE.fskupdInherited or FSKUPDATE.fskupdNoChange) Update.fskupd = FSKUPDATE.fskupdShifted;
        Update.dvrShifted += dv;
    }

    public void ClearUpdate()
    {
        Update = new() { fskupd = FSKUPDATE.fskupdInherited };
        foreach (var p in Paras) p.ClearUpdate();
    }

    private void DestroyParas()
    {
        foreach (var p in Paras) p.Destroy();
        Paras.Clear();
    }

    public void Destroy()
    {
        if (_number != 0) { E.Forget(_number); _number = 0; }
        DestroyParas();
    }

    public FSTRACKDESCRIPTION Describe() => new() { fsupdinf = Update, nms = Segment, fsrc = Rect, fsbbox = Box, pfstrack = Number };
}

/// <summary>The rest of a column.</summary>
internal sealed class TrackRest : Rest
{
    /// <summary>The paragraph to go on with, if there is one.</summary>
    public Rest? Rest;
    /// <summary>Paragraphs before that one, complete but for their floaters.</summary>
    public List<Rest> Waiting = [];

    public override void Destroy(Engine e)
    {
        Rest?.Destroy(e);
        foreach (var r in Waiting) r.Destroy(e);
    }

    public override Rest Copy(Engine e)
    {
        var copy = new TrackRest { Name = Name, Rest = Rest?.Copy(e) };
        foreach (var r in Waiting) copy.Waiting.Add(r.Copy(e));
        return copy;
    }
}

/// <summary>
/// A section, a list, an item: the document's side subtracts its borders and paddings and asks for the track inside
/// through the same functions by which the program asks for a page.
/// </summary>
internal sealed class Nested(Engine engine, FSIMETHODS methods, nint context) : Para(engine)
{
    private nint _content;

    public override nint Number => _content;

    private sealed class ObjectRest(FSIMETHODS methods, nint context) : Rest
    {
        public nint Record;
        public override void Destroy(Engine e)
        {
            if (Record != 0) Engine.Check(methods.pfnDestroyBreakRecord(context, Record));
            Record = 0;
        }
        public override Rest Copy(Engine e)
        {
            Engine.Check(methods.pfnDuplicateBreakRecord(context, Record, out var copy));
            return new ObjectRest(methods, context) { Name = Name, Record = copy };
        }
    }

    public override Outcome Format(in Place p)
    {
        Remember(p);
        if (!p.Finite)
        {
            Engine.Check(methods.pfnFormatParaBottomless(context, Client, Name, 0, p.GeometryNumber, p.Suppress ? 1 : 0, p.Direction, p.U, p.Du, p.V,
                p.Margin, p.Clear, 0, out _, out _content, out Used, out Box, out After, out ClearAfter, out Above, out _));
            Go();
            return Outcome.Done;
        }
        var rect = new FSRECT(p.U, p.V, p.Du, p.Left);
        Engine.Check(methods.pfnFormatParaFinite(context, Client, (p.From as ObjectRest)?.Record ?? 0, p.FromPage ? 1 : 0, Name, 0, 0, p.GeometryNumber,
            p.MayBeEmpty ? 1 : 0, p.Suppress ? 1 : 0, p.Direction, ref rect, p.Margin, p.Clear, p.HardBreak, 1, out var result, out _content, out var rest,
            out Used, out Box, out After, out ClearAfter, out Above, out _));
        Go();
        return new() { Stop = result.kstop, Forced = result.fForcedProgress != 0, Rest = rest != 0 ? new ObjectRest(methods, context) { Name = Name, Record = rest } : null };
    }

    // The document's side does not always pass an error on.
    private void Go()
    {
        if (E.Again) throw new Fault(tserrInvalidFormatterResult);
    }

    public override void Change(in Place p, FSKCHANGE change)
    {
        Remember(p);
        E.Drop(ref After);
        Engine.Check(methods.pfnUpdateBottomlessPara(_content, Client, Name, 0, p.GeometryNumber, p.Suppress ? 1 : 0, p.Direction, p.U, p.Du, p.V,
            p.Margin, p.Clear, 0, out _, out Used, out Box, out After, out ClearAfter, out Above, out _));
        if (Update.fskupd != FSKUPDATE.fskupdNew) Update = new() { fskupd = FSKUPDATE.fskupdChangeInside };
    }

    protected override void Moved(in Place p, int dv)
    {
        if (_content != 0) Engine.Check(methods.pfnSynchronizeBottomlessPara(_content, Client, p.GeometryNumber, p.Direction, dv));
    }

    public override void ClearUpdate()
    {
        base.ClearUpdate();
        if (_content != 0) Engine.Check(methods.pfnClearUpdateInfoInPara(_content));
    }

    protected override void DestroyContent()
    {
        var c = _content;
        _content = 0;
        if (c != 0) Engine.Check(methods.pfnDestroyPara(c));
    }
}
