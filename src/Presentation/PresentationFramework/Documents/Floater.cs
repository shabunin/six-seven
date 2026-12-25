#nullable enable
using System;
using System.Collections.Generic;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace Portable.Documents;

/// <summary>
/// A floater that the text goes around, or a control among the paragraphs: for WPF that is a floater too, one that does
/// not float.
/// </summary>
internal sealed class Floater(Engine engine) : Para(engine)
{
    private nint _number, _content;
    private FSFLOATERPROPS _floater;
    private FSRECT _rect;

    /// <summary>It is anchored in a text.</summary>
    public bool Attached;
    /// <summary>What was left of it on the page before (owned by the one who gave it).</summary>
    public nint Content;

    public override nint Number => _number == 0 ? _number = E.Keep(this) : _number;

    public override Outcome Format(in Place p)
    {
        Remember(p);
        Engine.Check(E.Floaters.pfnGetFloaterProperties(E.Client, Name, p.Direction, out _floater));
        MayWait = _floater.fDelayNoProgress != 0;
        return Attached ? Float(p) : Stand(p);
    }

    private Outcome Make(in Place p, int du, int left, bool widest, out int width, out int height)
    {
        Outcome o = default;
        if (!p.Finite)
        {
            Engine.Check(E.Floaters.pfnFormatFloaterContentBottomless(E.Client, Client, Name, p.Suppress ? 1 : 0, p.Direction, widest ? 1 : 0, du, left,
                out _, out _content, out width, out height, out _, out _, out _));
            if (_content == 0 || width > du && !widest) o.Stop = FSFMTRKSTOP.fmtrNoProgressOutOfSpace;
        }
        else
        {
            Engine.Check(E.Floaters.pfnFormatFloaterContentFinite(E.Client, Client, Content, Content != 0 ? 1 : 0, Name, 0, p.MayBeEmpty || !widest ? 1 : 0,
                p.Suppress ? 1 : 0, p.Direction, widest ? 1 : 0, du, left, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaNone,
                out var result, out _content, out var rest, out width, out height, out _, out _, out _));
            o.Stop = result.kstop;
            o.Forced = result.fForcedProgress != 0;
            if (rest != 0) o.Rest = new TextRest { Name = Name, Objects = [(Name, Kind, rest)] };
        }
        if (!o.NoProgress) return o;
        DropContent();
        o.Rest?.Destroy(E);
        o.Rest = null;
        return o;
    }

    /// <summary>Beside the text: at the height of its line or at the first one below where it fits.</summary>
    private Outcome Float(in Place p)
    {
        var v = p.Geometry.Clear(p.Direction, p.U, p.Du, p.V, _floater.fskclear);
        Outcome o = default;
        while (true)
        {
            var spaces = p.Geometry.Spaces(p.Direction, p.U, p.Du, v, 1);
            if (_floater.fskfloatalignment == FSKFLOATALIGNMENT.fskfloatalignMax) spaces.Reverse();
            else if (_floater.fskfloatalignment == FSKFLOATALIGNMENT.fskfloatalignCenter) spaces.Sort((a, b) => b.Du.CompareTo(a.Du));
            var height = 0;
            foreach (var space in spaces)
            {
                if (space.Du <= 0) continue;
                var widest = space.Du == p.Du;
                o = Make(p, space.Du, p.Finite ? Math.Max(p.Bottom - v, 0) : Engine.Endless, widest, out var du, out var dv);
                if (o.NoProgress) continue;
                var u = _floater.fskfloatalignment switch
                {
                    FSKFLOATALIGNMENT.fskfloatalignMax => space.U + space.Du - du,
                    FSKFLOATALIGNMENT.fskfloatalignCenter => space.U + (space.Du - du) / 2,
                    _ => space.U,
                };
                if (p.Geometry.Touches(p.Direction, u, du, v, dv))
                {
                    height = Math.Max(height, dv);
                    DropContent();
                    o.Rest?.Destroy(E);
                    o = Outcome.Nothing(FSFMTRKSTOP.fmtrNoProgressOutOfSpace);
                    continue;
                }
                _rect = new(u, v, du, dv);
                Box = new() { fDefined = 1, fsrc = _rect };
                Used = v + dv - p.V;
                Above = 0;
                p.Geometry.Add(_rect, p.Direction, _floater.fskwr);
                return o;
            }
            var next = p.Geometry.Next(p.Direction, p.U, p.Du, v, Math.Max(height, 1));
            if (next <= v || p.Finite && next >= p.Bottom && p.MayBeEmpty) return Outcome.Nothing(FSFMTRKSTOP.fmtrNoProgressOutOfSpace);
            v = next;
        }
    }

    /// <summary>Among the paragraphs: across the whole column.</summary>
    private Outcome Stand(in Place p)
    {
        Above = E.Above(this, p.Direction, p.Margin, p.Suppress);
        var v = p.Geometry.Clear(p.Direction, p.U, p.Du, p.V + Above, p.Clear);
        v = p.Geometry.Clear(p.Direction, p.U, p.Du, v, _floater.fskclear);
        for (int next; (next = p.Geometry.Next(p.Direction, p.U, p.Du, v, 1)) > v;) v = next;
        var o = Make(p, p.Du, p.Finite ? Math.Max(p.Bottom - v, 0) : Engine.Endless, true, out var du, out var dv);
        if (o.NoProgress) return o;
        _rect = new(p.U, v, du, dv);
        Box = new() { fDefined = 1, fsrc = _rect };
        Used = v + dv - p.V;
        ClearAfter = FSKCLEAR.fskclearNone;
        E.Drop(ref After);
        Engine.Check(E.Floaters.pfnGetMCSClientAfterFloater(E.Client, Client, Name, p.Direction, p.Margin, out After));
        if (After != 0 && After == p.Margin) After = E.Copy(After);
        return o;
    }

    public override void Change(in Place p, FSKCHANGE change)
    {
        DropContent();
        Format(p);
        if (Update.fskupd != FSKUPDATE.fskupdNew) Update = new() { fskupd = FSKUPDATE.fskupdChangeInside };
    }

    protected override void Moved(in Place p, int dv) => _rect.v += dv;

    public override void ClearUpdate()
    {
        base.ClearUpdate();
        if (_content != 0) Engine.Check(E.Floaters.pfnClearUpdateInfoInFloaterContent(_content));
    }

    private void DropContent()
    {
        var c = _content;
        _content = 0;
        if (c != 0) Engine.Check(E.Floaters.pfnDestroyFloaterContent(c));
    }

    protected override void DestroyContent()
    {
        if (_number != 0) { E.Forget(_number); _number = 0; }
        DropContent();
    }

    public FSFLOATERDETAILS Details() => new()
    {
        fskupdContent = Update.fskupd switch
        {
            FSKUPDATE.fskupdInherited => FSKUPDATE.fskupdInherited,
            FSKUPDATE.fskupdNoChange or FSKUPDATE.fskupdShifted => FSKUPDATE.fskupdNoChange,
            _ => FSKUPDATE.fskupdNew,
        },
        fsnmFloater = Name, fsrcFloater = _rect, pfsFloaterContent = _content,
    };
}

/// <summary>A figure: it stands by the page, the column or the paragraph that it names, and the text goes around it.</summary>
internal sealed class Figure(Engine engine) : Para(engine)
{
    private nint _number;
    private FSRECT _flow, _wanted;

    public required Paragraph Text;
    public int Anchor;
    public bool InLine;

    public override nint Number => _number == 0 ? _number = E.Keep(this) : _number;

    public override unsafe Outcome Format(in Place p)
    {
        Engine.Check(E.Figures.pfnGetFigureProperties(E.Client, Client, Name, InLine ? 1 : 0, p.Direction, p.Finite ? 0 : 1, out var du, out var dv,
            out var props, out _, out _, out _, out _, out _, out _));
        MayWait = props.fDelayable != 0;
        var key = (Text.Name, Anchor);
        var figures = p.Geometry.Figures;
        (FSRECT Flow, FSKWRAP Wrap)? known = null;
        if (figures != null && figures.Known.TryGetValue(key, out known) && known == null) return Outcome.Nothing(FSFMTRKSTOP.fmtrNoProgressOutOfSpace);

        FSRECT page = p.Geometry.Page, margin = Geometry.Turn(page, p.Geometry.Margin, 0, p.Direction);
        var column = Geometry.Turn(page, p.Geometry.Column, 0, p.Direction);
        FSRECT across = props.fskrefU switch { FSKREF.fskrefPage => page, FSKREF.fskrefMargin => margin, _ => column };
        FSRECT down = props.fskrefV switch
        {
            FSKREF.fskrefPage => page,
            FSKREF.fskrefMargin => margin,
            FSKREF.fskrefParagraph => new(0, Text.Top, 0, 0),
            _ => new(0, p.V, 0, 0),
        };
        if (down.dv == 0) props.fskalfV = FSKALIGNFIG.fskalfMin;
        _wanted = new(At(props.fskalfU, across.u, across.du, du), At(props.fskalfV, down.v, down.dv, dv), du, dv);
        Engine.Check(E.Figures.pfnCalcFigurePosition(E.Client, Client, Name, p.Direction, ref page, ref margin, ref column, ref _wanted,
            p.MayBeEmpty ? 0 : 1, InLine ? 1 : 0, out var push, out _flow, out var room, out Box, out var search));
        if (push != 0) return Outcome.Nothing(FSFMTRKSTOP.fmtrNoProgressOutOfSpace);
        Used = Above = 0;

        List<FSRECT> others = [];
        if (figures != null) foreach (var (_, r) in figures.Placed) others.Add(Geometry.Turn(page, r, 0, p.Direction));
        var found = Find(room, search, others, props.fskalfU, props.fskalfV);
        if (found == null && (MayWait || p.MayBeEmpty)) return Outcome.Nothing(FSFMTRKSTOP.fmtrNoProgressOutOfSpace);
        if (found is { } place)
        {
            MoveTo(new(_flow.u + place.u - room.u, _flow.v + place.v - room.v, _flow.du, _flow.dv));
            room = place;
        }
        var flow = p.Geometry.Turn(_flow, p.Direction);
        figures?.Placed.Add((key, p.Geometry.Turn(room, p.Direction)));
        if (known is { } k)
        {
            // Its own place in the page may push its paragraph away from it: that does not count, it stays. But where
            // a later one pushes the paragraph it goes along.
            if (!figures!.Settled.TryGetValue(key, out var settled)) figures.Settled[key] = flow;
            else if (!settled.Equals(flow) && !figures.Enough)
            {
                k.Flow.u += flow.u - settled.u;
                k.Flow.v += flow.v - settled.v;
                (figures.Known[key], figures.Settled[key]) = (k, flow);
                throw new Again();
            }
            MoveTo(Geometry.Turn(page, k.Flow, 0, p.Direction));
            return Outcome.Done;
        }
        if (figures is { Enough: false } && (OnText(p, flow) || p.Geometry.OnFloater(flow)))
        {
            figures.Known[key] = (flow, props.fskwrap);
            throw new Again();
        }
        p.Geometry.Add(flow, 0, props.fskwrap, false);
        return Outcome.Done;
    }

    /// <summary>
    /// Where other figures are in the way the nearest place is looked for in its area: away from the edge that it stands
    /// at, first along the row, then row by row. From the middle it goes right and then left, down and then up.
    /// </summary>
    private static FSRECT? Find(FSRECT room, FSRECT area, List<FSRECT> others, FSKALIGNFIG across, FSKALIGNFIG down)
    {
        var up = down == FSKALIGNFIG.fskalfMax;
        for (var turn = 0; turn < (down == FSKALIGNFIG.fskalfCenter ? 2 : 1); turn++, up = true)
            for (var r = room; ;)
            {
                // The next row begins where the first of those that are in the way here ends.
                int? next = null;
                var back = across == FSKALIGNFIG.fskalfMax;
                for (var side = 0; side < (across == FSKALIGNFIG.fskalfCenter ? 2 : 1); side++, back = true)
                    for (r.u = room.u; ;)
                    {
                        var isFree = true;
                        var from = r.u;
                        foreach (var o in others)
                        {
                            if (!Geometry.Crosses(r, o)) continue;
                            isFree = false;
                            var edge = up ? o.v : o.v + o.dv;
                            if (next == null || (up ? edge > next : edge < next)) next = edge;
                            from = back ? Math.Min(from, o.u - r.du) : Math.Max(from, o.u + o.du);
                        }
                        if (isFree) return r;
                        r.u = from;
                        if (back ? r.u < area.u : r.u + r.du > area.u + area.du) break;
                    }
                r.v = up ? next!.Value - r.dv : next!.Value;
                if (up ? r.v < area.v : r.v + r.dv > area.v + area.dv) break;
            }
        return null;
    }

    private static int At(FSKALIGNFIG align, int from, int size, int own) => align switch
    {
        FSKALIGNFIG.fskalfCenter => from + (size - own) / 2,
        FSKALIGNFIG.fskalfMax => from + size - own,
        _ => from,
    };

    private void MoveTo(FSRECT place)
    {
        Box.fsrc.u += place.u - _flow.u;
        Box.fsrc.v += place.v - _flow.v;
        _flow = place;
    }

    private static bool OnText(in Place p, in FSRECT flow)
    {
        foreach (var r in p.Geometry.Filled)
            if (Geometry.Crosses(r, flow)) return true;
        var column = p.Geometry.Column;
        column.dv = p.V - column.v;
        return column.dv > 0 && Geometry.Crosses(column, flow);
    }

    public override void Change(in Place p, FSKCHANGE change) => Format(p);

    protected override void Moved(in Place p, int dv) => _flow.v += dv;

    protected override void DestroyContent()
    {
        if (_number != 0) { E.Forget(_number); _number = 0; }
    }

    public FSFIGUREDETAILS Details() => new() { fsrcFlowAround = _flow, fsbbox = Box, fsptPosPreliminary = new(_wanted.u, _wanted.v) };
}
