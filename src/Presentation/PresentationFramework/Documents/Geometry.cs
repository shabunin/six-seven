#nullable enable
using System;
using System.Collections.Generic;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace Portable.Documents;

/// <summary>A free place beside the floaters at some height.</summary>
internal readonly record struct Space(int U, int Du, bool ClearLeft, bool ClearRight);

/// <summary>The floaters and figures of one page, and what they leave free for the text.</summary>
internal sealed class Geometry(FSRECT page, FSRECT margin)
{
    private readonly List<(FSRECT Rect, FSKWRAP Wrap, bool Floater)> _obstacles = [];

    public FSRECT Page { get; } = page;
    public FSRECT Margin { get; } = margin;
    /// <summary>The columns that are full, and the one that is being filled.</summary>
    public List<FSRECT> Filled { get; } = [];
    public FSRECT Column;
    /// <summary>What the attempts before this one found out; null where there is only one attempt.</summary>
    public Figures? Figures { get; init; }
    /// <summary>A page of its own, not a small one inside of another.</summary>
    public bool Whole { get; init; }

    public int Count => _obstacles.Count;

    /// <summary>What there is now, to come back to it.</summary>
    public Mark Mark => new(_obstacles.Count, Figures?.Placed.Count ?? 0);

    public void Cut(Mark to)
    {
        _obstacles.RemoveRange(to.Obstacles, _obstacles.Count - to.Obstacles);
        Figures?.Placed.RemoveRange(to.Figures, Figures.Placed.Count - to.Figures);
    }

    public void Add(FSRECT rect, uint direction, FSKWRAP wrap, bool floater = true) => _obstacles.Add((Turn(rect, direction), wrap, floater));

    public static bool Crosses(in FSRECT a, in FSRECT b) => a.u < b.u + b.du && b.u < a.u + a.du && a.v < b.v + b.dv && b.v < a.v + a.dv;

    /// <summary>A floater stands in this place. It is the one that has to yield to a figure.</summary>
    public bool OnFloater(in FSRECT place)
    {
        foreach (var (r, _, floater) in _obstacles)
            if (floater && Crosses(r, place)) return true;
        return false;
    }

    /// <summary>From one writing direction into the other: right-to-left counts from the right edge.</summary>
    public static FSRECT Turn(FSRECT page, FSRECT r, uint from, uint to)
    {
        if (from != to) r.u = 2 * page.u + page.du - r.u - r.du;
        return r;
    }

    public FSRECT Turn(FSRECT r, uint direction) => Turn(Page, r, direction, 0);

    private static bool Crosses(in FSRECT r, int v, int dv) => r.v < (long)v + Math.Max(dv, 1) && (long)r.v + r.dv > v;

    public bool Touches(uint direction, int u, int du, int v, int dv)
    {
        var t = Turn(new FSRECT(u, v, du, 0), direction);
        foreach (var (r, _, _) in _obstacles)
            if (Crosses(r, v, dv) && r.u < t.u + t.du && r.u + r.du > t.u)
                return true;
        return false;
    }

    /// <summary>The free places of a strip, from its start to its end.</summary>
    public List<Space> Spaces(uint direction, int u, int du, int v, int dv)
    {
        if (_obstacles.Count == 0) return [new(u, du, true, true)];
        var track = Turn(new FSRECT(u, v, du, 0), direction);
        int from = track.u, to = track.u + track.du;
        List<(int From, int To)> free = [(from, to)];
        foreach (var (r, wrap, _) in _obstacles)
        {
            if (!Crosses(r, v, dv) || r.u >= to || r.u + r.du <= from) continue;
            int left = r.u, right = r.u + r.du;
            switch (wrap)
            {
                case FSKWRAP.fskwrNone: left = from; right = to; break;
                case FSKWRAP.fskwrLeft: right = to; break;
                case FSKWRAP.fskwrRight: left = from; break;
                case FSKWRAP.fskwrLargest when left - from >= to - right: right = to; break;
                case FSKWRAP.fskwrLargest: left = from; break;
            }
            List<(int, int)> rest = [];
            foreach (var (a, b) in free)
            {
                if (b <= left || a >= right) rest.Add((a, b));
                else
                {
                    if (a < left) rest.Add((a, left));
                    if (b > right) rest.Add((right, b));
                }
            }
            free = rest;
        }
        List<Space> spaces = [];
        foreach (var (a, b) in free)
        {
            bool l = a == from, e = b == to;
            if (direction == 0) spaces.Add(new(a, b - a, l, e));
            else spaces.Insert(0, new(2 * Page.u + Page.du - b, b - a, e, l));
        }
        return spaces;
    }

    /// <summary>The next height at which something under <paramref name="v"/> ends, or -1.</summary>
    public int Next(uint direction, int u, int du, int v, int dv)
    {
        var t = Turn(new FSRECT(u, v, du, 0), direction);
        var next = -1;
        foreach (var (r, _, _) in _obstacles)
            if (Crosses(r, v, dv) && r.u < t.u + t.du && r.u + r.du > t.u && (next < 0 || r.v + r.dv < next))
                next = r.v + r.dv;
        return next;
    }

    /// <summary>The height under the floaters that stand at the given side.</summary>
    public int Clear(uint direction, int u, int du, int v, FSKCLEAR clear)
    {
        if (clear == FSKCLEAR.fskclearNone || _obstacles.Count == 0) return v;
        var t = Turn(new FSRECT(u, v, du, 0), direction);
        int middle = t.u + t.du / 2;
        foreach (var (r, _, _) in _obstacles)
        {
            if (r.v + r.dv <= v || r.u >= t.u + t.du || r.u + r.du <= t.u) continue;
            bool first = r.u + r.du / 2 < middle;
            if (direction != 0) first = !first;
            if (clear == FSKCLEAR.fskclearBoth || clear == (first ? FSKCLEAR.fskclearLeft : FSKCLEAR.fskclearRight))
                v = Math.Max(v, r.v + r.dv);
        }
        return v;
    }
}

/// <summary>
/// The figures of a page. One may land on text that was laid out before its anchor was reached; the page starts again
/// then, and the text goes around the place where the figure will be.
/// </summary>
internal sealed class Figures
{
    /// <summary>Where a figure goes, in the direction of the page, or nothing when it has to go to the next page.</summary>
    public Dictionary<(nint Text, int At), (FSRECT Flow, FSKWRAP Wrap)?> Known { get; } = [];
    /// <summary>Where each of them would stand by its paragraph, with itself in the page.</summary>
    public Dictionary<(nint Text, int At), FSRECT> Settled { get; } = [];

    /// <summary>A figure goes to the next page: the others are placed anew, as if there had been none.</summary>
    public void PutOff((nint Text, int At) key)
    {
        foreach (var k in new List<(nint, int)>(Known.Keys))
            if (Known[k] != null) Known.Remove(k);
        Settled.Clear();
        Known[key] = null;
    }

    /// <summary>The figures met so far in this attempt and the room that each keeps free of others.</summary>
    public List<((nint Text, int At) Key, FSRECT Room)> Placed { get; } = [];
    /// <summary>It does not come to rest: from now on the figures stay where they fall.</summary>
    public bool Enough { get; set; }
}

internal readonly record struct Mark(int Obstacles, int Figures);

/// <summary>The page has to start again.</summary>
internal sealed class Again : Exception;
