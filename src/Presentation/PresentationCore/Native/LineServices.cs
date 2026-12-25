#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MS.Internal.Text.TextInterface;
using MS.Internal.TextFormatting;

namespace Portable.Text;

/// <summary>What one context remembers between the lines it makes.</summary>
internal sealed class LineMaker(LineServicesCallbacks calls)
{
    public readonly LineServicesCallbacks Calls = calls;
    public int TabStep;
    public LsTbd[] Tabs = [];
}

/// <summary>A stretch of a line that is drawn at once.</summary>
internal sealed class Piece
{
    public enum Kind { Text, Glyphs, Tab, Object, Hidden, Open, Close, End }

    public Kind What;
    public int First, Length;
    public Plsrun Run;
    public LsChp.Flags Flags;
    public char[] Text = [];
    /// <summary>The widths of the characters or, where they are shaped, of the glyphs.</summary>
    public int[] Widths = [];
    public int[] Plain = [];
    public ushort[] Map = [], TextProperties = [], Glyphs = [];
    public uint[] GlyphProperties = [];
    public GlyphOffset[] Offsets = [];
    public LsHeights Heights;
    public int Width;
    public char Leader;
    public int Hyphen = -1;
    public bool IsMain = true;
    /// <summary>Its glyphs were found together with those of the text before it.</summary>
    public bool IsJoined;

    // Where it is: the way it runs, seen from the line, and its leading edge.
    public bool IsBack;
    public int At;
    public int Level, Parent = -1;

    public int Until => First + Length;
    /// <summary>Nothing but spaces and what is not seen.</summary>
    public bool IsBlank => What is Kind.Text or Kind.Glyphs && Text.AsSpan().TrimStart([' ', '\u00AD']).IsEmpty;
    public bool IsVisible => What is Kind.Text or Kind.Glyphs or Kind.Tab or Kind.Object;
    public bool IsSpace(int i) => What is Kind.Text or Kind.Glyphs && Text[i] is ' ' or '\u3000';

    public void Measure()
    {
        if (What is not (Kind.Text or Kind.Glyphs)) return;
        Width = 0;
        foreach (var w in Widths) Width += w;
    }

    /// <summary>The first character and the one after the last of what cannot be parted around the given one.</summary>
    public (int From, int To) Cluster(int i)
    {
        if (What == Kind.Glyphs)
        {
            var (a, b) = (i, i + 1);
            while (a > 0 && Map[a - 1] == Map[i]) a--;
            while (b < Length && Map[b] == Map[i]) b++;
            return (a, b);
        }
        return What == Kind.Text ? (i, i + 1) : (0, Length);
    }

    /// <summary>The glyphs of a cluster.</summary>
    public (int From, int To) GlyphsOf(int from, int to) => (Map[from], to < Length ? Map[to] : Glyphs.Length);

    public int WidthOf(int from, int to)
    {
        if (What is not (Kind.Text or Kind.Glyphs)) return to > from ? Width : 0;
        if (What == Kind.Glyphs) (from, to) = (from < Length ? Map[from] : Glyphs.Length, to < Length ? Map[to] : Glyphs.Length);
        var all = 0;
        for (var i = from; i < to; i++) all += Widths[i];
        return all;
    }

    /// <summary>Leaves the first characters here and gives away the rest.</summary>
    public Piece Cut(int at)
    {
        var rest = new Piece { What = What, First = First + at, Length = Length - at, Run = Run, Flags = Flags, Heights = Heights, IsMain = IsMain };
        if (What is Kind.Text or Kind.Glyphs)
        {
            (rest.Text, Text) = (Text[at..], Text[..at]);
            if (What == Kind.Text) (rest.Widths, Widths) = (Widths[at..], Widths[..at]);
            else
            {
                var g = at < Map.Length ? Map[at] : Glyphs.Length;
                (rest.Map, Map) = (Map[at..], Map[..at]);
                for (var i = 0; i < rest.Map.Length; i++) rest.Map[i] -= (ushort)g;
                (rest.TextProperties, TextProperties) = (TextProperties[at..], TextProperties[..at]);
                (rest.Glyphs, Glyphs) = (Glyphs[g..], Glyphs[..g]);
                (rest.GlyphProperties, GlyphProperties) = (GlyphProperties[g..], GlyphProperties[..g]);
                (rest.Widths, Widths) = (Widths[g..], Widths[..g]);
                (rest.Offsets, Offsets) = (Offsets[g..], Offsets[..g]);
            }
        }
        Length = at;
        Measure();
        rest.Measure();
        return rest;
    }
}

internal sealed unsafe class Line(LineMaker maker)
{
    public readonly LineMaker Maker = maker;
    private LineServicesCallbacks Calls => Maker.Calls;
    private readonly List<Piece> _pieces = [], _marker = [];
    private bool _isLeft;
    private int _first, _start, _trailing, _end, _until;
    public LsLInfo Info;
    public LsLineWidths Widths;
    public int Depth = 1;

    private sealed class Failed(LsErr error) : Exception { public readonly LsErr Error = error; }
    private static void Check(LsErr e) { if (e != LsErr.None) throw new Failed(e); }

    // Taking in the text.

    /// <summary>Adds the run at a place, and tells where the next one is. Where a tab stands a run falls apart.</summary>
    private int Fetch(List<Piece> to, int at, LsTFlow flow, int room)
    {
        var size = 128;
        while (true)
        {
            var buffer = new char[size];
            fixed (char* b = buffer)
            {
                char* text;
                int length = 0, isUsed = 0, isHidden = 0;
                var chp = new LsChp();
                nint run = 0;
                Check(Calls.FetchRunRedefined(0, at, 0, 0, b, size, ref isUsed, out text, ref length, ref isHidden, ref chp, ref run));
                if (text == null)
                {
                    if (isUsed == 0) { size = length; continue; }
                    text = b;
                }
                Add(to, at, length, (Plsrun)(uint)run, chp, isHidden != 0, text, flow, room);
                return at + length;
            }
        }
    }

    private void Add(List<Piece> to, int at, int length, Plsrun run, LsChp chp, bool isHidden, char* text, LsTFlow flow, int room)
    {
        var isMain = to == _pieces;
        Piece New(Piece.Kind k) => new() { What = k, First = at, Length = length, Run = run, Flags = chp.flags, IsMain = isMain };
        if (isHidden) { to.Add(New(Piece.Kind.Hidden)); return; }
        if (chp.idObj == (ushort)TextStore.ObjectId.Reverse) { Turn(Piece.Kind.Open); return; }
        if (chp.idObj == (ushort)TextStore.ObjectId.InlineObject) { to.Add(New(Piece.Kind.Object)); return; }
        var kind = TextStore.ToIndex(run);
        if (kind == Plsrun.CloseAnchor) { Turn(Piece.Kind.Close); return; }
        if (text[0] is TextStore.CharLineSeparator or TextStore.CharParaSeparator)
        {
            var end = New(Piece.Kind.End);
            end.Text = [text[0]];
            to.Add(end);
            return;
        }

        var metrics = new LsTxM();
        Check(Calls.GetRunTextMetrics(0, run, LsDevice.Reference, flow, ref metrics));
        var heights = new LsHeights { dvAscent = metrics.dvAscent, dvDescent = metrics.dvDescent, dvMultiLineHeight = metrics.dvMultiLineHeight };
        if ((run & Plsrun.IsSymbol) != 0) { Stretch(0, length); return; }
        for (var from = 0; from < length;)
        {
            var n = from;
            while (n < length && text[n] != '\t') n++;
            if (n > from) Stretch(from, n);
            if (n < length) to.Add(new() { What = Piece.Kind.Tab, First = at + n, Length = 1, Run = run, Flags = chp.flags, Text = ['\t'], Heights = heights, IsMain = isMain });
            from = n + 1;
        }

        // Where several parts begin or end at once they come together.
        void Turn(Piece.Kind k)
        {
            for (var i = 0; i < length; i++) to.Add(new() { What = k, First = at + i, Length = 1, Run = run, Flags = chp.flags, IsMain = isMain });
        }

        void Stretch(int from, int until)
        {
            var p = new Piece { First = at + from, Length = until - from, Run = run, Flags = chp.flags, Text = new Span<char>(text + from, until - from).ToArray(), Heights = heights, IsMain = isMain };
            if ((chp.flags & LsChp.Flags.fGlyphBased) != 0) Shape(to, p, flow);
            else
            {
                p.What = Piece.Kind.Text;
                p.Widths = new int[p.Length];
                int all = 0, done = 0;
                fixed (char* t = p.Text)
                fixed (int* w = p.Widths) Check(Calls.GetRunCharWidths(0, run, LsDevice.Reference, t, p.Length, room, flow, w, ref all, ref done));
                // A place to part a word at is seen only where the word is parted.
                for (var i = 0; i < p.Length; i++) if (p.Text[i] == '\u00AD') p.Widths[i] = 0;
            }
            p.Measure();
            to.Add(p);
        }
    }

    /// <summary>Finds the glyphs of a text that has just come, together with what it belongs to before it.</summary>
    private void Shape(List<Piece> before, Piece p, LsTFlow flow)
    {
        p.What = Piece.Kind.Glyphs;
        var group = new List<Piece> { p };
        for (var i = before.Count - 1; i >= 0; i--)
        {
            var q = before[i];
            if (q.What == Piece.Kind.Hidden) continue;
            if (q.What != Piece.Kind.Glyphs || group.Count == 1 && !Belong(q, p)) break;
            group.Add(q);
            p.IsJoined = true;
            if (!q.IsJoined) break;
        }
        if (group.Count > 1)
        {
            group.Reverse();
            var old = group.ConvertAll(q => q.Width);
            if (Shape(group, flow))
            {
                for (var i = 0; i < group.Count - 1; i++)
                {
                    group[i].Measure();
                    _isReshaped |= group[i].Width != old[i];
                }
                return;
            }
            p.IsJoined = false;
        }
        Shape([p], flow);

        bool Belong(Piece a, Piece b)
        {
            var isApart = 1;
            Check(Calls.FInterruptShaping(0, flow, a.Run, b.Run, ref isApart));
            return isApart == 0;
        }
    }
    private bool _isReshaped;

    /// <summary>Finds the glyphs of texts that belong together. Says no if one glyph would stand for characters of two of them.</summary>
    private bool Shape(List<Piece> group, LsTFlow flow)
    {
        var runs = group.ConvertAll(p => (nint)(uint)p.Run).ToArray();
        var lengths = group.ConvertAll(p => p.Length).ToArray();
        var text = group.Count == 1 ? group[0].Text : group.SelectMany(p => p.Text).ToArray();
        var length = text.Length;
        ushort[] map = new ushort[length], textProperties = new ushort[length], glyphs;
        uint[] glyphProperties;
        var alone = new int[length];
        var room = length * 3 / 2 + 16;
        int count;
        fixed (nint* r = runs)
        fixed (int* l = lengths, a = alone)
        fixed (char* t = text)
        fixed (ushort* m = map, c = textProperties)
        {
            while (true)
            {
                glyphs = new ushort[room];
                glyphProperties = new uint[room];
                var isEnough = 0;
                count = 0;
                fixed (ushort* g = glyphs)
                fixed (uint* q = glyphProperties) Check(Calls.GetGlyphsRedefined(0, r, l, runs.Length, t, length, flow, g, q, room, ref isEnough, m, c, a, ref count));
                if (isEnough != 0) break;
                room = Math.Max(count, room * 2);
            }
            for (int i = 0, at = 0; i < group.Count - 1; i++)
            {
                at += lengths[i];
                if (map[at] == map[at - 1]) return false;
            }
            var widths = new int[count];
            var offsets = new GlyphOffset[count];
            if (count > 0)
                fixed (ushort* g = glyphs)
                fixed (uint* q = glyphProperties)
                fixed (int* w = widths)
                fixed (GlyphOffset* o = offsets) Check(Calls.GetGlyphPositions(0, r, l, runs.Length, LsDevice.Reference, t, m, c, length, g, q, count, flow, w, o));
            for (int i = 0, at = 0; i < group.Count; i++)
            {
                var (p, until) = (group[i], at + lengths[i]);
                int from = map[at], to = until < length ? map[until] : count;
                p.Map = map[at..until];
                for (var n = 0; n < p.Map.Length; n++) p.Map[n] -= (ushort)from;
                p.TextProperties = textProperties[at..until];
                p.Glyphs = glyphs[from..to];
                p.GlyphProperties = glyphProperties[from..to];
                p.Widths = widths[from..to];
                p.Offsets = offsets[from..to];
                at = until;
            }
        }
        return true;
    }

    /// <summary>How wide the hyphen is that shows up where a word is parted at a place meant for it.</summary>
    private int HyphenOf(Piece p)
    {
        if (p.Hyphen >= 0) return p.Hyphen;
        var sign = '\u00AD';
        int all = 0, done = 0, width = 0;
        Check(Calls.GetRunCharWidths(0, p.Run, LsDevice.Reference, &sign, 1, int.MaxValue, _isLeft ? LsTFlow.lstflowWS : LsTFlow.lstflowES, &width, ref all, ref done));
        return p.Hyphen = width;
    }

    /// <summary>Shows the hyphen if the line ends with a place to part a word at and has room for it.</summary>
    private void ShowHyphen(int start, int margin, bool mayOverflow)
    {
        var last = _pieces.Count - 1;
        while (last >= 0 && !_pieces[last].IsVisible)
            if (_pieces[last--].What == Piece.Kind.End) return;
        if (last < 0 || _pieces[last] is var p && (p.Text.Length == 0 || p.Text[^1] != '\u00AD')) return;
        foreach (var q in _pieces) start += q.Width;
        if (start + HyphenOf(p) > margin && !(mayOverflow && start > margin)) return;
        var sign = p;
        if (p.Length > 1) _pieces.Insert(last + 1, sign = p.Cut(p.Length - 1));
        sign.What = Piece.Kind.Text;
        sign.Widths = [p.Hyphen];
        sign.Measure();
    }

    private void Format(Piece p, int at, int margin)
    {
        var size = new ObjDim();
        Check(Calls.InlineFormat(0, p.Run, p.First, at, margin, ref size, out _, out _, out var before, out var after));
        (p.Width, p.Heights) = (size.dur, size.heightsRef);
        (_before[p], _after[p]) = (before, after);
    }
    private readonly Dictionary<Piece, LsBrkCond> _before = [], _after = [];

    // Making the line.

    public LsErr Make(int at, int limit, int column, LineFlags flags)
    {
        try { Create(at, limit, column, flags); return LsErr.None; }
        catch (Failed f) { return f.Error; }
    }

    private void Create(int at, int limit, int column, LineFlags flags)
    {
        _first = at;
        var pap = new LsPap();
        Check(Calls.FetchPap(0, at, ref pap));
        var props = new LsLineProps();
        Check(Calls.FetchLineProps(0, at, at == pap.cpFirst ? 1 : 0, ref props));
        _isLeft = pap.lstflow == LsTFlow.lstflowWS;
        var margin = column - props.durRightBreak;
        var start = props.durLeft;
        var marker = (From: 0, To: 0);
        if ((pap.grpf & LsPap.Flags.fFmiAnm) != 0)
        {
            LsKAlign align = 0;
            LsChp chp = new(), chpAdded = new();
            nint run = 0, runAdded = 0;
            ushort added = 0;
            int isOld = 0, offset = 0, width = 0;
            Check(Calls.GetAutoNumberInfo(0, ref align, ref chp, ref run, ref added, ref chpAdded, ref runAdded, ref isOld, ref offset, ref width));
            var next = TextStore.LscpFirstMarker;
            do next = Fetch(_marker, next, pap.lstflow, int.MaxValue); while (_marker[^1].What != Piece.Kind.End);
            _marker.RemoveAt(_marker.Count - 1);
            var all = 0;
            foreach (var p in _marker)
            {
                if (p.What == Piece.Kind.Object) Format(p, start, margin);
                all += p.Width;
            }
            var from = align switch { LsKAlign.lskalRight => start - all, LsKAlign.lskalCentered => start - all / 2, _ => start };
            marker = (from, from + all);
            Place(_marker, from);
            if (added == '\t')
            {
                var stop = NextTab(marker.To);
                start = stop.ur;
            }
            else start = Math.Max(start, marker.To);
        }
        _start = start;

        var isWrapped = (pap.grpf & LsPap.Flags.fFmiApplyBreakingRules) != 0;
        Take(at, limit, start, margin, pap, isWrapped, flags);

        if (isWrapped) ShowHyphen(start, margin, (pap.grpf & LsPap.Flags.fFmiForceBreakAsNext) != 0);

        // Tabs, and then what the widths come to.
        var spaces = SpacesAtEnd();
        var open = OpenAt(spaces.Piece);
        var isAlone = open >= 0 && !DoSpacesCount(spaces.Piece);
        var ink = 0;
        for (var i = 0; i < _pieces.Count && i <= spaces.Piece; i++) ink += i < spaces.Piece ? _pieces[i].Width : _pieces[i].WidthOf(0, spaces.Char);
        var mayStickOut = open >= 0 && !isAlone && isWrapped && start + ink <= margin;
        if (open >= 0 && !isAlone) spaces = (_pieces.Count, 0);
        Tabs(start, margin, isWrapped, spaces);
        int total = start, tail = 0;
        for (var i = 0; i < _pieces.Count; i++)
        {
            total += _pieces[i].Width;
            if (i > spaces.Piece) tail += _pieces[i].Width;
            else if (i == spaces.Piece) tail += _pieces[i].WidthOf(spaces.Char, _pieces[i].Length);
        }
        (_trailing, _end) = (total - tail, isAlone ? total - tail : total);

        var last = _pieces.Count > 0 ? _pieces[^1] : null;
        var isEnd = last?.What == Piece.Kind.End;
        if (pap.fJustify != 0 && isWrapped && !isEnd) Justify(column - props.durRightJustify - _trailing, spaces);
        if (mayStickOut && _end > margin) Squeeze(_end - margin);

        Place(_pieces, start, spaces);
        Measure(spaces);
        Widths = new() { upStartMarker = marker.From, upLimMarker = marker.To, upStartMainText = start, upStartTrailing = _trailing, upLimLine = _end };
        (Widths.upMinStartTrailing, Widths.upMinLimLine) = (flags & LineFlags.MinMax) != 0 ? Narrowest(isWrapped) : (_trailing, _end);
        Info.cpLimToContinue = Info.cpLimToStay = _until;
        Info.cpFirstVis = at;
        Info.endr = !isEnd ? LsEndRes.endrNormal : last!.Text[0] == TextStore.CharParaSeparator ? LsEndRes.endrEndPara : LsEndRes.endrSoftCR;
        Info.fFirstLineInPara = at == pap.cpFirstContent ? 1 : 0;
        _before.Clear();
        _after.Clear();
    }

    /// <summary>Fetches as much as fits and finds the end of the line.</summary>
    private void Take(int at, int limit, int start, int margin, LsPap pap, bool isWrapped, LineFlags flags)
    {
        // All that was fetched, character by character, with the place where each one is.
        var text = new List<char>();
        var where = new List<(int Piece, int Char)>();
        int pen = start, next = at, full = -1, over = -1;
        var mayOverflow = (pap.grpf & LsPap.Flags.fFmiForceBreakAsNext) != 0;
        bool[] may = [];
        while (true)
        {
            var known = _pieces.Count;
            next = Fetch(_pieces, next, pap.lstflow, isWrapped && limit == 0 ? Math.Max(margin - pen, 0) : int.MaxValue);
            if (_isReshaped)
            {
                // What has come has changed what was there.
                _isReshaped = false;
                text.Clear();
                where.Clear();
                (pen, full, over, known) = (start, -1, -1, 0);
            }
            for (; known < _pieces.Count; known++)
            {
                var p = _pieces[known];
                switch (p.What)
                {
                    case Piece.Kind.Object when !_before.ContainsKey(p): Format(p, pen, margin); break;
                    case Piece.Kind.Tab: p.Width = Math.Max(NextTab(pen) is var stop && stop.lskt == LsKTab.lsktLeft ? stop.ur - pen : 0, 0); break;
                }
                if (!p.IsVisible) continue;
                if (p.What is Piece.Kind.Text or Piece.Kind.Glyphs)
                {
                    // Spaces in a part that runs the other way take room like all else, though the line may be squeezed a bit.
                    var (isTurned, counts) = (OpenAt(known) >= 0, DoSpacesCount(known));
                    for (var i = 0; i < p.Length;)
                    {
                        var (from, to) = p.Cluster(i);
                        var isFull = counts && pen > margin;
                        pen += p.WidthOf(from, to);
                        isFull |= isTurned && !counts && pen > margin && text.Count > 0 && text[^1] == ' ';
                        for (; i < to; i++)
                        {
                            text.Add(p.Text[i]);
                            where.Add((known, i));
                            if (pen <= margin) continue;
                            if (over < 0) over = text.Count - 1;
                            if (full < 0 && (!p.IsSpace(i) || isFull)) full = text.Count - 1;
                        }
                    }
                }
                else
                {
                    pen += p.Width;
                    text.Add(p.What == Piece.Kind.Tab ? '\t' : LineBreaks.Object);
                    where.Add((known, 0));
                    if (pen <= margin) continue;
                    if (over < 0) over = text.Count - 1;
                    if (full < 0) full = text.Count - 1;
                }
            }
            var isOver = _pieces[^1].What == Piece.Kind.End;
            if (limit > 0)
            {
                if (next < at + limit && !isOver) continue;
                if (next > at + limit) CutAt(at + limit);
                _until = _pieces.Count > 0 ? _pieces[^1].Until : next;
                return;
            }
            if (isWrapped && full >= 0)
            {
                may = Breaks(text, where);
                // Where a word may stick out the line goes on to its end, which need not be here yet.
                var isThere = !mayOverflow || (flags & LineFlags.BreakAlways) != 0;
                for (var i = 1; i < text.Count && !isThere; i++) isThere = may[i] && (i > full || text[i - 1] != '\u00AD');
                if (isThere || isOver) break;
            }
            if (isOver) break;
        }
        if (!isWrapped || full < 0) { _until = next; return; }

        var end = 0;
        if ((flags & LineFlags.BreakAlways) == 0)
        {
            for (var i = full; i > 0 && end == 0; i--)
                if (may[i] && (text[i - 1] != '\u00AD' || PenAt(i) + HyphenOf(_pieces[where[i - 1].Piece]) <= margin)) end = i;
            if (end == 0 && mayOverflow)
            {
                for (var i = full + 1; i < text.Count && end == 0; i++) if (may[i]) end = i;
                if (end == 0) { _until = next; return; }
            }
        }
        if (end == 0)
        {
            // Not even one word fits, so the word is parted; but one character at least there must be. A space that is too
            // much does not stay either.
            end = over;
            while (end > 0 && where[end].Piece == where[end - 1].Piece && _pieces[where[end].Piece].Cluster(where[end].Char).From < where[end].Char) end--;
            if (end == 0)
            {
                var (p, _) = where[0];
                end = _pieces[p].What is Piece.Kind.Text or Piece.Kind.Glyphs ? _pieces[p].Cluster(0).To : 1;
                if (end < text.Count && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end])) end++;
            }
            else if (char.IsLowSurrogate(text[end]) && end > 1 && char.IsHighSurrogate(text[end - 1])) end--;
            Info.fForcedBreak = 1;
        }
        if (end >= text.Count)
        {
            _until = next;
            // The end of the paragraph does not stand alone on a line.
            var count = _pieces.Count;
            do next = Fetch(_pieces, next, pap.lstflow, 0);
            while (_pieces[^1].What == Piece.Kind.Hidden);
            if (_pieces[^1].What == Piece.Kind.End) _until = next;
            else _pieces.RemoveRange(count, _pieces.Count - count);
            return;
        }
        var (piece, at2) = where[end];
        // What is hidden right before that place begins the next line.
        if (at2 == 0) while (piece > 0 && _pieces[piece - 1].What is Piece.Kind.Hidden or Piece.Kind.Open) piece--;
        _until = _pieces[piece].First + at2;
        // Up to here the text was looked at to find the end.
        Info.dcpDepend = Math.Max(_pieces[where[full].Piece].First + where[full].Char + 1 - _until, 0);
        CutAt(_until);

        int PenAt(int i)
        {
            var all = start + _pieces[where[i].Piece].WidthOf(0, where[i].Char);
            for (var n = 0; n < where[i].Piece; n++) all += _pieces[n].Width;
            return all;
        }
    }

    /// <summary>Lets everything from a place on go.</summary>
    private void CutAt(int at)
    {
        for (var i = 0; i < _pieces.Count; i++)
        {
            if (_pieces[i].Until <= at) continue;
            if (_pieces[i].First < at)
            {
                if (_pieces[i].What is Piece.Kind.Text or Piece.Kind.Glyphs) _pieces[i].Cut(at - _pieces[i].First);
                i++;
            }
            _pieces.RemoveRange(i, _pieces.Count - i);
            return;
        }
    }

    /// <summary>
    /// Where a line may begin. Things in the text say for themselves what they think of a break next to them, and a part
    /// that runs the other way is such a thing too; what is inside of it has its own breaks.
    /// </summary>
    private bool[] Breaks(List<char> text, List<(int Piece, int Char)> where)
    {
        var may = new bool[text.Count];
        var all = CollectionsMarshal.AsSpan(text);
        bool IsThing(int i) => _pieces[where[i].Piece].What == Piece.Kind.Object;
        for (int from = 0, until; from < all.Length; from = until)
        {
            var (first, last) = (Piece.Kind.Hidden, Piece.Kind.Hidden);
            for (until = from + 1; until < all.Length; until++)
            {
                for (var p = where[until - 1].Piece + 1; p < where[until].Piece; p++)
                    if (_pieces[p].What is Piece.Kind.Open or Piece.Kind.Close) (first, last) = (first == Piece.Kind.Hidden ? _pieces[p].What : first, _pieces[p].What);
                if (first != Piece.Kind.Hidden || IsThing(until) || IsThing(until - 1)) break;
            }
            if (!IsThing(from)) LineBreaks.Find(all[from..until], may.AsSpan(from..until));
            if (until == all.Length) break;

            // Where a thing meets a part that runs the other way it is as if the part were not one.
            LsBrkCond? before = IsThing(until - 1) ? _after.GetValueOrDefault(_pieces[where[until - 1].Piece], LsBrkCond.Can) : first == Piece.Kind.Close && !IsThing(until) ? LsBrkCond.Please : null;
            LsBrkCond? after = IsThing(until) ? _before.GetValueOrDefault(_pieces[where[until].Piece], LsBrkCond.Can) : last == Piece.Kind.Open && !IsThing(until - 1) ? LsBrkCond.Please : null;
            // A part with nothing in it.
            if (before == null && after == null) before = LsBrkCond.Please;
            if (before == LsBrkCond.Must || after == LsBrkCond.Must) may[until] = true;
            else if (after == null)
            {
                _wishes[until] = before.Value;
            }
            else if (before == null) may[until] = LineBreaks.BeforeObject(all[from..until], after == LsBrkCond.Please, after == LsBrkCond.Never);
            else may[until] = before != LsBrkCond.Never && after != LsBrkCond.Never && (before == LsBrkCond.Please || after == LsBrkCond.Please);
        }
        // Spaces after a thing go with it, so it is what follows them that counts.
        foreach (var (at, wish) in _wishes)
        {
            var next = at;
            while (next < all.Length && all[next] == ' ' && !IsThing(next)) next++;
            if (next == all.Length || IsThing(next) || next > at && may[next]) continue;
            may[next] = (next > at || wish != LsBrkCond.Never) && LineBreaks.AfterObject(all, next, next > at);
        }
        _wishes.Clear();
        for (var i = 1; i < all.Length; i++)
            if (all[i - 1] == ' ' && all[i] == ' ' && where[i].Piece is var p && (where[i - 1].Piece == p || OpenAt(p) == OpenAt(where[i - 1].Piece)) && OpenAt(p) >= 0) may[i] = true;
        // A word may be parted at any place meant for it.
        for (var i = 1; i < all.Length; i++) if (all[i - 1] == '\u00AD' && all[i] != ' ') may[i] = true;
        return may;
    }

    private readonly Dictionary<int, LsBrkCond> _wishes = [];

    /// <summary>Text that is not to be wrapped is parted only at spaces, and next to things that ask for it.</summary>
    private bool[] BreaksAtSpaces(List<char> text, List<(int Piece, int Char)> where)
    {
        var may = new bool[text.Count];
        LsBrkCond? before = null;
        for (var n = 0; n < may.Length; n++)
        {
            var p = _pieces[where[n].Piece];
            var isSpace = text[n] == ' ';
            LsBrkCond? after = p.What == Piece.Kind.Object ? _before.GetValueOrDefault(p, LsBrkCond.Can) : null;
            if (!isSpace)
            {
                may[n] = n > 0 && (text[n - 1] is ' ' or '\u00AD' || before == LsBrkCond.Must || after == LsBrkCond.Must
                    || before != LsBrkCond.Never && after != LsBrkCond.Never && (before == LsBrkCond.Please || after == LsBrkCond.Please));
                before = after == null ? null : _after.GetValueOrDefault(p, LsBrkCond.Can);
            }
        }
        return may;
    }

    /// <summary>Where the spaces at the end begin. They may stick out and are not looked at when the line is moved.</summary>
    private (int Piece, int Char) SpacesAtEnd()
    {
        var at = (_pieces.Count, 0);
        for (var i = _pieces.Count - 1; i >= 0; i--)
        {
            var p = _pieces[i];
            if (p.What == Piece.Kind.Close) return (i + 1, 0);
            if (!p.IsVisible) { if (p.What is Piece.Kind.Hidden or Piece.Kind.End) at = (i, 0); continue; }
            if (p.What is not (Piece.Kind.Text or Piece.Kind.Glyphs)) break;
            var n = p.Length;
            while (n > 0 && p.IsSpace(n - 1)) n--;
            if (n == p.Length) break;
            at = (i, n);
            if (n > 0) break;
        }
        return at;
    }

    /// <summary>The part running the other way that a piece is in: where it opens, or -1.</summary>
    private int OpenAt(int piece)
    {
        var closed = 0;
        for (var i = Math.Min(piece, _pieces.Count) - 1; i >= 0; i--)
            if (_pieces[i].What == Piece.Kind.Close) closed++;
            else if (_pieces[i].What == Piece.Kind.Open && closed-- == 0) return i;
        return -1;
    }

    /// <summary>
    /// In a part that runs the other way the spaces at the end stick out only if there is nothing else on the line; or else
    /// they are like all other signs.
    /// </summary>
    private bool DoSpacesCount(int piece) => OpenAt(piece) is >= 0 and var open && (OpenAt(open) >= 0 || _pieces.GetRange(0, open).Exists(p => p.IsVisible));

    // Tabs.

    private LsTbd NextTab(int from)
    {
        foreach (var t in Maker.Tabs) if (t.ur > from) return t;
        var step = Math.Max(Maker.TabStep, 1);
        return new() { lskt = LsKTab.lsktLeft, ur = Maker.TabStep <= 0 ? from : (from / step + 1) * step };
    }

    private void Tabs(int start, int margin, bool isWrapped, (int Piece, int Char) spaces)
    {
        var pen = start;
        for (var i = 0; i < _pieces.Count; i++)
        {
            var p = _pieces[i];
            if (p.What == Piece.Kind.Tab)
            {
                var stop = NextTab(pen);
                p.Leader = stop.wchTabLeader;
                // What follows up to the next tab has its say where the stop is not a left one.
                int after = 0, before = -1;
                for (var n = i + 1; n < _pieces.Count && _pieces[n].What is not (Piece.Kind.Tab or Piece.Kind.End); n++)
                {
                    var f = _pieces[n];
                    var mark = stop.lskt == LsKTab.lsktDecimal ? '.' : stop.wchCharTab;
                    if (before < 0 && stop.lskt is LsKTab.lsktDecimal or LsKTab.lsktChar && f.What is Piece.Kind.Text or Piece.Kind.Glyphs && Array.IndexOf(f.Text, mark) is var m and >= 0) before = after + f.WidthOf(0, m);
                    after += n == spaces.Piece ? f.WidthOf(0, spaces.Char) : n > spaces.Piece ? 0 : f.Width;
                }
                var width = stop.ur - pen - stop.lskt switch { LsKTab.lsktRight => after, LsKTab.lsktCenter => after / 2, LsKTab.lsktDecimal or LsKTab.lsktChar => before >= 0 ? before : after, _ => 0 };
                if (isWrapped) width = Math.Min(width, margin - pen - (stop.lskt == LsKTab.lsktLeft ? 0 : after));
                p.Width = Math.Max(width, 0);
            }
            pen += p.Width;
        }
    }

    // The room that is left goes to the spaces between the words.

    private void Justify(int room, (int Piece, int Char) until)
    {
        if (room <= 0) return;
        var places = SpacesBetween(until);
        if (places.Count == 0) return;
        for (var i = 0; i < places.Count; i++) Widen(places[i], room / places.Count + (i < room % places.Count ? 1 : 0));
        _trailing += room;
        _end += room;
    }

    private static void Widen((Piece Piece, int Char) place, int by)
    {
        var (p, c) = place;
        if (p.Plain.Length == 0) p.Plain = (int[])p.Widths.Clone();
        p.Widths[p.What == Piece.Kind.Glyphs ? p.Map[c] : c] += by;
        p.Width += by;
    }

    /// <summary>Makes the spaces narrower, but not by more than a quarter; what is still too much goes off the last one.</summary>
    private void Squeeze(int much)
    {
        var places = SpacesBetween((_pieces.Count, 0));
        (_trailing, _end) = (_trailing - much, _end - much);
        // All of them lose a quarter, and what that is too much they get back in equal parts.
        var less = places.ConvertAll(p => p.Piece.WidthOf(p.Char, p.Char + 1) / 4);
        var rest = less.Sum() - much;
        for (var i = 0; i < places.Count; i++)
        {
            var more = (rest + places.Count - i - 1) / (places.Count - i);
            Widen(places[i], more - less[i]);
            rest -= more;
        }
    }

    /// <summary>The spaces that share what is left or missing.</summary>
    private List<(Piece Piece, int Char)> SpacesBetween((int Piece, int Char) until)
    {
        var from = 0;
        for (var i = 0; i < _pieces.Count && i < until.Piece; i++) if (_pieces[i].What == Piece.Kind.Tab) from = i + 1;
        var places = new List<(Piece Piece, int Char)>();
        // The spaces at the beginning stay as they are, and so do those that do not part.
        var isBegun = from > 0;
        for (var i = from; i < _pieces.Count && i <= until.Piece; i++)
        {
            var p = _pieces[i];
            if (p.What is not (Piece.Kind.Text or Piece.Kind.Glyphs)) { isBegun |= p.IsVisible; continue; }
            var n = i == until.Piece ? until.Char : p.Length;
            for (var c = 0; c < n; c++)
                if (p.Text[c] != ' ') isBegun = true;
                else if (isBegun) places.Add((p, c));
        }
        return places;
    }

    private void Measure((int Piece, int Char) spaces)
    {
        int up = 0, down = 0, all = 0;
        var isEmpty = true;
        // Spaces do not count. Where there is nothing else the line is as high as the paragraph wants it.
        for (var i = 0; i < _pieces.Count; i++)
        {
            var p = _pieces[i];
            if (!p.IsVisible || p.What != Piece.Kind.Object && (i > spaces.Piece || i == spaces.Piece && spaces.Char == 0 || p.IsBlank)) continue;
            isEmpty = false;
            up = Math.Max(up, p.Heights.dvAscent);
            down = Math.Max(down, p.Heights.dvDescent);
            all = Math.Max(all, p.Heights.dvMultiLineHeight);
        }
        (Info.dvpAscent, Info.dvrAscent) = (up, up);
        (Info.dvpDescent, Info.dvrDescent) = (down, down);
        Info.dvpMultiLineHeight = Info.dvrMultiLineHeight = isEmpty ? int.MaxValue : all;
    }

    /// <summary>How narrow the line could be: the width of what cannot be parted.</summary>
    private (int Trailing, int End) Narrowest(bool isWrapped)
    {
        var text = new List<char>();
        var where = new List<(int, int)>();
        for (var i = 0; i < _pieces.Count; i++)
        {
            var p = _pieces[i];
            if (!p.IsVisible) continue;
            if (p.What is Piece.Kind.Text or Piece.Kind.Glyphs) for (var c = 0; c < p.Length; c++) { text.Add(p.Text[c]); where.Add((i, c)); }
            else { text.Add(p.What == Piece.Kind.Tab ? '\t' : LineBreaks.Object); where.Add((i, 0)); }
        }
        var may = isWrapped ? Breaks(text, where) : BreaksAtSpaces(text, where);
        // In the depths of parts that run the other way spaces at the end count too.
        var counts = new bool[_pieces.Count];
        for (var (i, depth) = (0, 0); i < counts.Length; i++)
        {
            depth += _pieces[i].What switch { Piece.Kind.Open => 1, Piece.Kind.Close => -1, _ => 0 };
            counts[i] = depth > 1;
        }
        int widest = 0, pen = 0, inked = 0;
        for (var n = 0; n < text.Count; n++)
        {
            if (n > 0 && text[n - 1] == '\u00AD') widest = Math.Max(widest, pen + HyphenOf(_pieces[where[n - 1].Item1]));
            if (may[n]) pen = inked = 0;
            var (i, c) = where[n];
            var p = _pieces[i];
            var (from, to) = p.Cluster(c);
            if (c == from) pen += p.WidthOf(from, to);
            if (!p.IsSpace(c) || counts[i] || c == p.Length - 1 && i + 1 < _pieces.Count && _pieces[i + 1].What == Piece.Kind.Close) inked = pen;
            widest = Math.Max(widest, inked);
        }
        return (_start + widest, _start + widest);
    }

    // Placing what runs the other way inside of what runs along.

    private void Place(List<Piece> all, int start, (int Piece, int Char)? spaces = null)
    {
        var i = 0;
        Level(false, start, 1, -1);

        int Level(bool isBack, int at, int level, int parent)
        {
            Depth = Math.Max(Depth, level);
            var from = at;
            while (i < all.Count)
            {
                var p = all[i];
                (p.IsBack, p.At, p.Level, p.Parent) = (isBack, at, level, parent);
                var index = i++;
                if (p.What == Piece.Kind.Close && parent >= 0) return Math.Abs(at - from);
                if (p.What == Piece.Kind.Open)
                {
                    var width = WidthInside(all, i, spaces ?? (all.Count, 0));
                    p.Width = width;
                    Level(!isBack, isBack ? at - width : at + width, level + 1, index);
                }
                at += isBack ? -p.Width : p.Width;
            }
            return Math.Abs(at - from);
        }
    }

    /// <summary>
    /// The width up to where the part that begins here closes. The spaces at the end of the line take no place in it:
    /// the text stands at the edge as if they were not there.
    /// </summary>
    private static int WidthInside(List<Piece> all, int from, (int Piece, int Char) spaces)
    {
        int width = 0, open = 1;
        for (; from < all.Count; from++)
        {
            if (all[from].What == Piece.Kind.Open) { open++; continue; }
            if (all[from].What == Piece.Kind.Close && --open == 0) break;
            width += from < spaces.Piece ? all[from].Width : from == spaces.Piece ? all[from].WidthOf(0, spaces.Char) : 0;
        }
        return width;
    }

    // Drawing.

    private LsTFlow Flow(bool isBack) => isBack != _isLeft ? LsTFlow.lstflowWS : LsTFlow.lstflowES;

    public LsErr Draw(LSPOINT at, uint mode, LSRECT clip)
    {
        try
        {
            foreach (var p in _marker) Draw(p, at, mode, clip);
            foreach (var p in _pieces) Draw(p, at, mode, clip);
            return LsErr.None;
        }
        catch (Failed f) { return f.Error; }
    }

    private void Draw(Piece p, LSPOINT at, uint mode, LSRECT clip)
    {
        if (!p.IsVisible) return;
        var flow = Flow(p.IsBack);
        LSPOINT origin = new(at.x + (_isLeft ? -p.At : p.At), at.y);
        var heights = p.Heights;
        switch (p.What)
        {
            case Piece.Kind.Object:
                Check(Calls.InlineDraw(0, p.Run, ref origin, flow, p.Width));
                break;
            case Piece.Kind.Glyphs when p.Glyphs.Length > 0:
                var kinds = new LsExpType[p.Glyphs.Length];
                var plain = p.Plain.Length > 0 ? p.Plain : p.Widths;
                fixed (char* t = p.Text)
                fixed (ushort* g = p.Glyphs, m = p.Map, c = p.TextProperties)
                fixed (uint* q = p.GlyphProperties)
                fixed (int* w = p.Widths, n = plain)
                fixed (GlyphOffset* o = p.Offsets)
                fixed (LsExpType* k = kinds) Check(Calls.DrawGlyphs(0, p.Run, t, m, c, p.Length, g, w, n, o, q, k, p.Glyphs.Length, flow, mode, ref origin, ref heights, p.Width, ref clip));
                break;
            case Piece.Kind.Text:
                fixed (char* t = p.Text)
                fixed (int* w = p.Widths) Check(Calls.DrawTextRun(0, p.Run, ref origin, t, w, p.Length, flow, mode, ref origin, ref heights, p.Width, ref clip));
                break;
            case Piece.Kind.Tab when p.Leader != 0:
                DrawLeader(p, origin, flow, mode, clip);
                break;
        }
        if ((p.Flags & (LsChp.Flags.fUnderline | LsChp.Flags.fStrike)) == 0) return;

        // The spaces at the end have no line under them.
        var length = p.IsMain ? Math.Min(p.Width, Math.Max(_trailing - Math.Min(p.At, p.IsBack ? p.At - p.Width : p.At), 0)) : p.Width;
        if (length <= 0) return;
        if ((p.Flags & LsChp.Flags.fUnderline) != 0)
        {
            var u = new LsULInfo();
            Check(Calls.GetRunUnderlineInfo(0, p.Run, ref heights, flow, ref u));
            LSPOINT from = new(origin.x, origin.y + u.dvpFirstUnderlineOffset);
            Check(Calls.DrawUnderline(0, p.Run, u.kulBase, ref from, length, u.dvpFirstUnderlineSize, flow, mode, ref clip));
        }
        if ((p.Flags & LsChp.Flags.fStrike) != 0)
        {
            var s = new LsStInfo();
            Check(Calls.GetRunStrikethroughInfo(0, p.Run, ref heights, flow, ref s));
            LSPOINT from = new(origin.x, origin.y - s.dvpLowerStrikethroughOffset);
            Check(Calls.DrawStrikethrough(0, p.Run, s.kstBase, ref from, length, s.dvpLowerStrikethroughSize, flow, mode, ref clip));
        }
    }

    private void DrawLeader(Piece p, LSPOINT origin, LsTFlow flow, uint mode, LSRECT clip)
    {
        var c = p.Leader;
        int width = 0, all = 0, done = 0;
        Check(Calls.GetRunCharWidths(0, p.Run, LsDevice.Reference, &c, 1, int.MaxValue, flow, &width, ref all, ref done));
        if (width <= 0) return;
        // They stand at the same places in every line, so that they make columns.
        var first = (p.At + width - 1) / width * width;
        var count = (p.At + p.Width - first) / width;
        if (count <= 0) return;
        var text = new char[count];
        var widths = new int[count];
        Array.Fill(text, c);
        Array.Fill(widths, width);
        var heights = p.Heights;
        origin.x += (_isLeft ? -1 : 1) * (first - p.At);
        fixed (char* t = text)
        fixed (int* w = widths) Check(Calls.DrawTextRun(0, p.Run, ref origin, t, w, count, flow, mode, ref origin, ref heights, count * width, ref clip));
    }

    public LsErr Tell(bool isReverse, bool withPlaces, LSPOINT at)
    {
        try
        {
            var all = new List<Piece>(_marker);
            all.AddRange(_pieces);
            if (isReverse) all.Reverse();
            foreach (var p in all)
            {
                LSPOINT from = new(at.x + p.At, at.y);
                var heights = p.Heights;
                var flow = Flow(p.IsBack);
                fixed (char* t = p.Text)
                {
                    if (p.What == Piece.Kind.Tab) Check(Calls.EnumTab(0, p.Run, p.First, t, p.Leader, flow, isReverse ? 1 : 0, withPlaces ? 1 : 0, ref from, ref heights, p.Width));
                    if (p.What is not (Piece.Kind.Text or Piece.Kind.Glyphs)) continue;
                    var isShaped = p.What == Piece.Kind.Glyphs;
                    fixed (ushort* g = p.Glyphs, m = p.Map, c = p.TextProperties)
                    fixed (uint* q = p.GlyphProperties)
                    fixed (int* w = p.Widths)
                    fixed (GlyphOffset* o = p.Offsets)
                        Check(Calls.EnumText(0, p.Run, p.First, p.Length, t, p.Length, flow, isReverse ? 1 : 0, withPlaces ? 1 : 0, ref from, ref heights, p.Width, isShaped ? 1 : 0, isShaped ? null : w, m, c, g, isShaped ? w : null, o, q, p.Glyphs.Length));
                }
            }
            return LsErr.None;
        }
        catch (Failed f) { return f.Error; }
    }

    // Asking where what is.

    public void At(int cp, LsQSubInfo* to, int room, out int depth, out LsTextCell cell)
    {
        bool Counts(int i) => _pieces[i].IsVisible || _pieces[i].What == Piece.Kind.End;
        var at = _pieces.FindIndex(p => cp < p.Until);
        if (at < 0) at = _pieces.Count - 1;
        var found = at;
        if (at >= 0 && !Counts(at))
        {
            // What cannot be seen answers with what stands before it. Where a part that runs the other way has just
            // begun, and at the beginning of the line, it is what comes after.
            while (found >= 0 && !Counts(found)) found = _pieces[found].What == Piece.Kind.Open ? -1 : found - 1;
            if (found < 0) for (found = at; found < _pieces.Count && !Counts(found);) found++;
            if (found == _pieces.Count) while (--found >= 0 && !Counts(found)) ;
        }
        Answer(found, cp, to, room, out depth, out cell);
    }

    public void At(LSPOINT at, LsQSubInfo* to, int room, out int depth, out LsTextCell cell)
    {
        int found = -1, away = int.MaxValue;
        // What has no width cannot be hit, unless there is nothing else.
        var hasWidth = _pieces.Exists(p => p.IsVisible && p.Width > 0);
        for (var i = 0; i < _pieces.Count; i++)
        {
            var p = _pieces[i];
            if (!p.IsVisible || hasWidth && p.Width <= 0) continue;
            var from = p.IsBack ? p.At - p.Width : p.At;
            var d = at.x < from ? from - at.x : at.x >= from + p.Width ? at.x - from - p.Width + 1 : 0;
            if (d >= away) continue;
            (found, away) = (i, d);
            if (d == 0) break;
        }
        if (found < 0) { depth = 0; cell = default; return; }
        var hit = _pieces[found];
        var along = Math.Max(hit.IsBack ? hit.At - 1 - at.x : at.x - hit.At, 0);
        var c = 0;
        if (hit.What is Piece.Kind.Text or Piece.Kind.Glyphs)
            for (int pen = 0, next = 0; next < hit.Length && (next == 0 || along >= pen);)
            {
                var (from, until) = hit.Cluster(next);
                var width = hit.WidthOf(from, until);
                if (width > 0 || next == 0) c = from;
                pen += width;
                next = until;
            }
        Answer(found, hit.First + c, to, room, out depth, out cell);
    }

    private void Answer(int index, int cp, LsQSubInfo* to, int room, out int depth, out LsTextCell cell)
    {
        (depth, cell) = (0, default);
        if (index < 0) return;
        var p = _pieces[index];
        depth = Math.Min(p.Level, room);
        for (var (i, level) = (index, p.Level); level > 0; i = _pieces[i].Parent, level--)
        {
            if (level > room) continue;
            var r = _pieces[i];
            ref var s = ref to[level - 1];
            s = default;
            s.lstflowSubLine = Flow(r.IsBack);
            var (first, until, at, width) = Around(i);
            (s.lscpFirstSubLine, s.lsdcpSubLine, s.dupSubLine) = (first, until - first, width);
            s.pointUvStartSubLine = new(r.IsBack ? at - 1 : at, 0);
            s.idobj = r.What == Piece.Kind.Open ? (uint)TextStore.ObjectId.Reverse : r.What == Piece.Kind.Object ? (uint)TextStore.ObjectId.InlineObject : (uint)TextStore.ObjectId.Text_chp;
            s.plsrun = (nint)(uint)r.Run;
            (s.lscpFirstRun, s.lsdcpRun, s.dupRun) = (r.First, (r.What == Piece.Kind.Open ? EndOf(i) : r.Until) - r.First, r.Width);
            s.pointUvStartRun = s.pointUvStartObj = new(r.IsBack ? r.At - 1 : r.At, 0);
            s.lsHeightsPresRun = s.lsHeightsPresObj = r.Heights;
            s.dupObj = r.Width;
        }
        var c = Math.Clamp(cp - p.First, 0, p.Length - 1);
        var (a, b) = p.Cluster(c);
        var before = a == 0 ? 0 : p.WidthOf(0, a);
        cell.lscpStartCell = p.First + a;
        cell.lscpEndCell = p.First + b - 1;
        cell.pointUvStartCell = new(p.IsBack ? p.At - 1 - before : p.At + before, 0);
        cell.dupCell = p.WidthOf(a, b);
        cell.cCharsInCell = b - a;
        if (p.What == Piece.Kind.Glyphs) cell.cGlyphsInCell = p.GlyphsOf(a, b) is var g ? g.To - g.From : 0;
    }

    /// <summary>The last character of a part that runs the other way, and one on.</summary>
    private int EndOf(int open)
    {
        for (var i = open + 1; i < _pieces.Count; i++) if (_pieces[i].What == Piece.Kind.Close && _pieces[i].Parent == open) return _pieces[i].Until;
        return _until;
    }

    private (int First, int Until, int At, int Width) Around(int index)
    {
        var parent = _pieces[index].Parent;
        if (parent < 0) return (_first, _until, _start, _end - _start);
        var o = _pieces[parent];
        var until = _until;
        for (var i = parent + 1; i < _pieces.Count; i++) if (_pieces[i].What == Piece.Kind.Close && _pieces[i].Parent == parent) { until = _pieces[i].First; break; }
        return (o.Until, until, o.IsBack ? o.At - o.Width : o.At + o.Width, o.Width);
    }
}

/// <summary>The functions that make lines. Microsoft's are in a library that is not open.</summary>
internal static unsafe partial class PresentationNative
{
    private static nint Text(string s) => Marshal.StringToHGlobalUni(s);
    public static void LoGetEscString(ref EscStringInfo to) => to = new()
    {
        szParaSeparator = Text("\u2029"), szLineSeparator = Text("\u2028"), szHidden = Text("\u200B"), szNbsp = Text("\u00A0"), szObjectTerminator = Text("\uFFFB"), szObjectReplacement = Text("\uFFFC")
    };

    private static LineMaker M(nint h) => Handles.Get<LineMaker>(h);
    private static Line L(nint h) => Handles.Get<Line>(h);

    public static LsErr LoCreateContext(ref LsContextInfo info, ref LscbkRedefined more, out IntPtr h)
    {
        h = Handles.Add(new LineMaker((LineServicesCallbacks)info.pfnFetchPap.Target!));
        return LsErr.None;
    }
    public static LsErr LoDestroyContext(IntPtr h) { Handles.Release(h); return LsErr.None; }
    // What weighs the breaks of a whole paragraph against each other. The documents ask for it beforehand; the lines here
    // are broken one by one.
    public static LsErr LoAcquirePenaltyModule(IntPtr h, out IntPtr module) { module = h; return LsErr.None; }
    public static LsErr LoGetPenaltyModuleInternalHandle(IntPtr module, out IntPtr inside) { inside = module; return LsErr.None; }
    public static LsErr LoDisposePenaltyModule(IntPtr module) => LsErr.None;
    public static LsErr LoSetBreaking(IntPtr h, int strategy) => LsErr.None;
    public static LsErr LoSetDoc(IntPtr h, int isDisplay, int isSame, ref LsDevRes device) => LsErr.None;
    public static LsErr LoSetTabs(IntPtr h, int step, int count, LsTbd* tabs)
    {
        var m = M(h);
        m.TabStep = step;
        m.Tabs = count == 0 ? [] : new Span<LsTbd>(tabs, count).ToArray();
        return LsErr.None;
    }

    public static LsErr LoCreateLine(IntPtr h, int cp, int limit, int column, uint flags, IntPtr from, out LsLInfo info, out IntPtr line, out int depth, out LsLineWidths widths)
    {
        var l = new Line(M(h));
        var e = l.Make(cp, limit, column, (LineFlags)flags);
        (info, depth, widths, line) = (l.Info, l.Depth, l.Widths, e == LsErr.None ? Handles.Add(l) : 0);
        return e;
    }
    public static LsErr LoDisposeLine(IntPtr line, bool isFinal) { Handles.Release(line); return LsErr.None; }
    public static LsErr LoDisplayLine(IntPtr line, ref LSPOINT at, uint mode, ref LSRECT clip) => L(line).Draw(at, mode, clip);
    public static LsErr LoEnumLine(IntPtr line, bool isReverse, bool withPlaces, ref LSPOINT at) => L(line).Tell(isReverse, withPlaces, at);
    public static LsErr LoQueryLineCpPpoint(IntPtr line, int cp, int room, IntPtr to, out int depth, out LsTextCell cell) { L(line).At(cp, (LsQSubInfo*)to, room, out depth, out cell); return LsErr.None; }
    public static LsErr LoQueryLinePointPcp(IntPtr line, ref LSPOINT at, int room, IntPtr to, out int depth, out LsTextCell cell) { L(line).At(at, (LsQSubInfo*)to, room, out depth, out cell); return LsErr.None; }

    // Lines carry nothing over to the next one that the text does not say again.
    public static LsErr LoAcquireBreakRecord(IntPtr line, out IntPtr record) { record = 0; return LsErr.None; }
    public static LsErr LoDisposeBreakRecord(IntPtr record, bool isFinal) => LsErr.None;
    public static LsErr LoCloneBreakRecord(IntPtr record, out IntPtr copy) { copy = 0; return LsErr.None; }
    public static LsErr LoRelievePenaltyResource(IntPtr line) => LsErr.None;
}
