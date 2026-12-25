#nullable enable
using System;
using System.Collections.Generic;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace Portable.Documents;

/// <summary>A page, or a small page inside one (a cell, a floater): columns side by side.</summary>
internal sealed class Page(Engine engine)
{
    private readonly Engine E = engine;
    private nint _number, _section;

    public nint Number => _number == 0 ? _number = E.Keep(this) : _number;
    public nint SectionNumber => _section == 0 ? _section = E.Keep(new PageSection(this)) : _section;
    public FSUPDATEINFO Update = new() { fskupd = FSKUPDATE.fskupdNew };
    public uint Direction;
    public nint Name, Segment;
    public FSRECT Rect, Margin;
    public (int Before, int Width)[] Columns = [];
    public List<Track> Tracks = [];

    /// <summary>One column over the whole of it.</summary>
    public bool Simple => Columns.Length == 1;
    /// <summary>A page of its own, not a small one inside of another.</summary>
    public bool Whole;

    /// <summary>What the document says of the size of the page and its columns.</summary>
    public unsafe void ReadSection(nint section)
    {
        Name = section;
        Margin = new();
        Engine.Check(E.General.pfnGetPageDimensions(E.Client, section, out Direction, out _, out var du, out var dv, ref Margin));
        Rect = new(0, 0, du, dv);
        Engine.Check(E.General.pfnGetSectionProperties(E.Client, section, out _, out _, out _, out var count, out _, out _));
        Engine.Check(E.General.pfnGetMainTextSegment(E.Client, section, out Segment));
        if (count <= 1) { Columns = [(0, Margin.du)]; return; }
        var info = new FSCOLUMNINFO[count];
        int actual;
        fixed (FSCOLUMNINFO* columns = info)
            Engine.Check(E.General.pfnGetSectionColumnInfo(E.Client, section, Direction, count, columns, out actual));
        SetColumns(info.AsSpan(0, actual));
    }

    public void SetColumns(ReadOnlySpan<FSCOLUMNINFO> info)
    {
        Columns = new (int, int)[info.Length];
        for (var i = 0; i < info.Length; i++) Columns[i] = (info[i].durBefore, info[i].durWidth);
        if (Columns.Length == 0) Columns = [(0, Margin.du)];
    }

    public Outcome Format(bool finite, TrackRest? from, bool fromPage, bool suppress, bool mayBeEmpty, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA hardBreak)
    {
        var figures = new Figures();
        for (var attempt = 0; ; attempt++)
        {
            figures.Enough = attempt > 30;
            figures.Placed.Clear();
            try
            {
                var o = Fill(finite, from, fromPage, suppress, mayBeEmpty, hardBreak, figures);
                (nint, int)? missing = null;
                foreach (var (key, place) in figures.Known)
                    if (!figures.Enough && place != null && !figures.Placed.Exists(f => f.Key == key)) missing = key;
                if (missing == null) return o;
                // With its place taken the text no longer reaches the figure: so it does not go on this page.
                figures.PutOff(missing.Value);
                o.Rest?.Destroy(E);
            }
            catch (Again) { }
            catch (Fault) when (E.Again) { E.Again = false; }
            catch { DestroyTracks(); throw; }
            DestroyTracks();
        }
    }

    private Outcome Fill(bool finite, TrackRest? from, bool fromPage, bool suppress, bool mayBeEmpty, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA hardBreak, Figures figures)
    {
        var geometry = new Geometry(Rect, Margin) { Figures = figures, Whole = Whole };
        foreach (var known in figures.Known.Values)
            if (known is { } k) geometry.Add(k.Flow, 0, k.Wrap, false);
        var number = E.Keep(geometry);
        var rest = from;
        var forced = false;
        var u = Margin.u;
        Outcome o = default;
        try
        {
            for (var i = 0; i < Columns.Length; i++)
            {
                u += Columns[i].Before;
                var column = new FSRECT(u, Margin.v, Columns[i].Width, finite ? Margin.dv : Engine.Endless / 2);
                geometry.Column = geometry.Turn(column, Direction);
                var track = new Track(E, Segment);
                o = track.Format(new Place
                {
                    Geometry = geometry, GeometryNumber = number, Direction = Direction, U = u, Du = Columns[i].Width, V = Margin.v,
                    Bottom = finite ? Margin.v + Margin.dv : Engine.Endless, Finite = finite, MayBeEmpty = mayBeEmpty, Suppress = suppress || i != 0,
                    HardBreak = i == 0 ? hardBreak : FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaColumn,
                    From = rest, FromPage = fromPage && i == 0,
                });
                if (i != 0 && rest != from) rest?.Destroy(E);
                rest = null;
                if (o.NoProgress)
                {
                    track.Destroy();
                    if (i == 0) return o;
                    o = new() { Stop = FSFMTRKSTOP.fmtrBrokenOutOfSpace };
                    break;
                }
                Tracks.Add(track);
                forced |= o.Forced;
                u += Columns[i].Width;
                geometry.Filled.Add(geometry.Column);
                rest = o.Rest as TrackRest;
                if (o.Stop is FSFMTRKSTOP.fmtrGoalReached or FSFMTRKSTOP.fmtrBrokenPageBreak or FSFMTRKSTOP.fmtrBrokenPageBreakBeforePara) break;
            }
        }
        finally { E.Forget(number); }
        o.Forced = forced;
        o.Rest = rest;
        return o;
    }

    /// <summary>The same endless page after a change in the document.</summary>
    public void Change(bool suppress)
    {
        var geometry = new Geometry(Rect, Margin);
        var number = E.Keep(geometry);
        Update = new() { fskupd = FSKUPDATE.fskupdChangeInside };
        try
        {
            var column = new FSRECT(Margin.u, Margin.v, Columns[0].Width, Engine.Endless / 2);
            geometry.Column = geometry.Turn(column, Direction);
            Tracks[0].Change(new Place
            {
                Geometry = geometry, GeometryNumber = number, Direction = Direction, U = Margin.u, Du = Columns[0].Width, V = Margin.v,
                Bottom = Engine.Endless, Suppress = suppress,
            });
        }
        finally { E.Forget(number); }
    }

    public int Used
    {
        get
        {
            var used = 0;
            foreach (var t in Tracks) used = Math.Max(used, t.Used);
            return used;
        }
    }

    public FSBBOX Box
    {
        get
        {
            FSBBOX box = default;
            foreach (var t in Tracks) Para.Join(ref box, t.Box);
            return box;
        }
    }

    public void ClearUpdate()
    {
        Update = new() { fskupd = FSKUPDATE.fskupdNoChange };
        foreach (var t in Tracks) t.ClearUpdate();
    }

    public void DestroyTracks()
    {
        foreach (var t in Tracks) t.Destroy();
        Tracks.Clear();
    }

    public void Destroy()
    {
        if (_number != 0) E.Forget(_number);
        if (_section != 0) E.Forget(_section);
        _number = _section = 0;
        DestroyTracks();
    }

    private FSRECT Body => Tracks.Count != 0 ? new(Margin.u, Margin.v, Margin.du, Math.Max(Margin.dv, Used)) : Margin;

    // ---- answers

    public FSPAGEDETAILS PageDetails()
    {
        var d = new FSPAGEDETAILS { fskupd = Update.fskupd, fSimple = Simple ? 1 : 0 };
        if (Simple)
        {
            if (Tracks.Count != 0) d.u.simple.trackdescr = Tracks[0].Describe();
            return d;
        }
        d.u.complex = new()
        {
            fswdirPageProper = Direction, fsupdinfPageBody = Update, fsrcPageBody = Body, fsrcPageMarginActual = Margin, fsbboxPageBody = Box, cSections = 1,
        };
        return d;
    }

    public FSSECTIONDESCRIPTION Section() => new() { fsupdinf = Update, nms = Name, fsrc = Body, fsbbox = Box, pfssection = SectionNumber };

    public FSSECTIONDETAILS SectionDetails()
    {
        var d = new FSSECTIONDETAILS { fFootnotesAsPagenotes = 1 };
        d.u.withpagenotes = new() { fswdir = Direction, fsrcSectionBody = Body, fsbboxSectionBody = Box, cBasicColumns = Tracks.Count };
        return d;
    }

    public FSSUBPAGEDETAILS SubpageDetails()
    {
        var d = new FSSUBPAGEDETAILS { fSimple = Simple ? 1 : 0 };
        if (Simple) d.u.simple = new() { fswdir = Direction, trackdescr = Tracks.Count != 0 ? Tracks[0].Describe() : default };
        else d.u.complex = new() { nms = Segment, fswdir = Direction, fsrc = Body, fsbbox = Box, cBasicColumns = Tracks.Count };
        return d;
    }
}

/// <summary>The one section of a page, as it is asked for by number.</summary>
internal sealed class PageSection(Page page)
{
    public Page Page => page;
}
