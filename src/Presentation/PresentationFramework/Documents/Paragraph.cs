#nullable enable
using System;
using System.Collections.Generic;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace Portable.Documents;

/// <summary>One line, or the part of it on one side of a floater.</summary>
internal sealed class Piece
{
    /// <summary>The state of the formatter that this line starts from (owned), 0 where there is none.</summary>
    public nint Record;
    public int Dcp, Length, Depends;
    public Space Space;
    public int InkU, InkDu, Ascent, Descent;
    public bool Broken;
    public FSFLRES Result;
    /// <summary>The state that the next line starts from; it belongs to that line as soon as there is one.</summary>
    public nint Next;
    public int End => Dcp + Length;
}

/// <summary>How many floaters a paragraph has at some point, on its page and left over for the next.</summary>
internal readonly record struct State(int Objects, int Later, Mark Page);

internal sealed class Line
{
    public int V, Ascent, Descent;
    public bool First;
    public List<Piece> Pieces = [];
    public nint Number;
    public State After;
    /// <summary>How much of it may stick out of a page: the empty space under the letters. In a cell or a floater nothing may.</summary>
    public int Spare;
    public int Height => Ascent + Descent;
    public int Start => Pieces[0].Dcp;
    public int End => Pieces[^1].End;
    public FSFLRES Result => Pieces[^1].Result;
}

/// <summary>The text goes on from here on the next page.</summary>
internal sealed class TextRest : Rest
{
    public int Dcp;
    public nint Record;
    public bool Ended;
    /// <summary>Its floaters stand on the page before already, though not a line of it does.</summary>
    public bool Placed;
    /// <summary>No line of the text has been laid out yet.</summary>
    public bool First;
    /// <summary>What is left of the floaters; those without a content have not begun.</summary>
    public List<(nint Name, int Kind, nint Content)> Objects = [];

    public override void Destroy(Engine e)
    {
        Drop(e, ref Record);
        Drop(e, Objects);
    }

    public override Rest Copy(Engine e)
    {
        var copy = new TextRest { Name = Name, Dcp = Dcp, Record = Copy(e, Record), Ended = Ended, Placed = Placed, First = First };
        foreach (var (name, kind, content) in Objects)
        {
            nint c = 0;
            if (content != 0) Engine.Check(e.Floaters.pfnDuplicateFloaterContentBreakRecord(e.Client, content, out c));
            copy.Objects.Add((name, kind, c));
        }
        return copy;
    }

    public static void Drop(Engine e, List<(nint Name, int Kind, nint Content)> objects, int from = 0)
    {
        for (var i = from; i < objects.Count; i++)
            if (objects[i].Content != 0) Engine.Check(e.Floaters.pfnDestroyFloaterContentBreakRecord(e.Client, objects[i].Content));
        objects.RemoveRange(from, objects.Count - from);
    }

    public static nint Copy(Engine e, nint record)
    {
        if (record == 0) return 0;
        Engine.Check(e.Text.pfnDuplicateLineBreakRecord(e.Client, record, out var copy));
        return copy;
    }

    public static void Drop(Engine e, ref nint record)
    {
        var r = record;
        record = 0;
        if (r != 0) Engine.Check(e.Text.pfnDestroyLineBreakRecord(e.Client, r));
    }
}

/// <summary>The lines of a paragraph, and the floaters anchored in them.</summary>
internal sealed class Paragraph(Engine engine) : Para(engine)
{
    private nint _number;
    private FSTXTPROPS _text;
    public List<Line> Lines = [];
    public List<Para> Objects = [];
    /// <summary>The upper edge of the text, without the space above it.</summary>
    public int Top;
    private readonly List<(nint Name, int Kind, nint Content)> _later = [];     // what is left of the floaters for the next page
    private int _first;                 // where the text of this page starts
    private uint _direction;
    // What the program already shows of the lines: those that only moved need not be drawn again.
    private bool _linesKept;
    private int _before, _shift, _changed, _more, _shiftAfter;

    public override nint Number => _number == 0 ? _number = E.Keep(this) : _number;

    public bool Composite
    {
        get
        {
            foreach (var l in Lines)
                if (l.Pieces.Count != 1) return true;
            return false;
        }
    }

    public override Outcome Format(in Place p)
    {
        Remember(p);
        return LayOut(p, []);
    }

    private Outcome LayOut(in Place p, List<Line> old)
    {
        E.Drop(ref After);
        _direction = p.Direction;
        Engine.Check(E.Text.pfnGetTextProperties(E.Client, Name, 0, ref _text));
        var from = p.From as TextRest;
        Above = from == null ? E.Above(this, p.Direction, p.Margin, p.Suppress) : 0;
        var v = p.Geometry.Clear(p.Direction, p.U, p.Du, p.V + Above, p.Clear);
        Top = v;
        Above = v - p.V;
        var dcp = _first = from?.Dcp ?? _text.dcpStartContent;
        var record = from != null ? TextRest.Copy(E, from.Record) : 0;
        var result = Outcome.Done;
        ClearAfter = FSKCLEAR.fskclearNone;
        try
        {
            if (from != null)
                foreach (var (name, kind, content) in from.Objects) Continue(p, ref v, name, kind, content);
            var last = from?.Ended ?? false;
            var isFirst = from?.First ?? true;
            var start = Now(p);
            for (var i = 0; !last; i++)
            {
                var state = Now(p);
                int top = v;
                var placed = i == 0 && from is { Placed: true };
                Line? line = null;
                if (placed || PlaceObjectsBefore(p, ref v, dcp))
                {
                    // These stay, whatever becomes of the line after them.
                    placed |= Objects.Count > state.Objects;
                    state = Now(p);
                    if (i == 0) start = state;
                    line = NextLine(p, ref v, dcp, record, i == 0 && isFirst);
                }
                else placed = false;
                if (line == null)
                {
                    TakeBack(p, state);
                    v = top;
                    result = Stop(p, dcp, record, FSFMTRKSTOP.fmtrBrokenOutOfSpace, start, isFirst, placed);
                    record = 0;
                    break;
                }
                if (p.Finite && line.V + line.Height - line.Spare > p.Bottom) result.Forced = true;
                Lines.Add(line);
                line.After = Now(p);
                v = line.V + line.Height;
                dcp = line.End;
                record = line.Pieces[^1].Next;
                line.Pieces[^1].Next = 0;
                var clear = ClearOf(line.Result);
                if (Ends(line.Result))
                {
                    ClearAfter = clear;
                    last = true;
                }
                else if (clear != FSKCLEAR.fskclearNone) v = p.Geometry.Clear(p.Direction, p.U, p.Du, v, clear);
                if (p.Finite && line.Result is FSFLRES.fsflrPageBreak or FSFLRES.fsflrColumnBreak)
                {
                    result = new()
                    {
                        Stop = line.Result == FSFLRES.fsflrPageBreak ? FSFMTRKSTOP.fmtrBrokenPageBreak : FSFMTRKSTOP.fmtrBrokenColumnBreak,
                        Rest = new TextRest { Name = Name, Dcp = dcp, Record = record },
                    };
                    record = 0;
                    break;
                }
            }
            if (result.Stop == FSFMTRKSTOP.fmtrGoalReached && _later.Count != 0)
                result = new() { Stop = FSFMTRKSTOP.fmtrBrokenDelayable, Forced = result.Forced, Rest = new TextRest { Name = Name, Dcp = dcp, Ended = true } };
        }
        finally { TextRest.Drop(E, ref record); }
        if (result.NoProgress) { Used = Above = 0; TextRest.Drop(E, _later); return result; }
        if (result.Rest is TextRest rest) rest.Objects.AddRange(_later);
        _later.Clear();
        // The text itself leaves no margin after it: that is of the paragraph around it.
        if (Lines.Count != 0) v = Lines[^1].V + Lines[^1].Height;
        if (p.Finite && Lines.Count != 0 && !result.Forced) v = Math.Min(v, Math.Max(p.Bottom, p.V));
        Used = v - p.V;
        Measure();
        return result;
    }

    private void Measure()
    {
        Box = default;
        foreach (var l in Lines)
        {
            int u = int.MaxValue, r = int.MinValue;
            foreach (var piece in l.Pieces) { u = Math.Min(u, piece.InkU); r = Math.Max(r, piece.InkU + piece.InkDu); }
            Join(ref Box, new FSBBOX { fDefined = 1, fsrc = new(u, l.V, r - u, l.Height) });
        }
        foreach (var o in Objects) Join(ref Box, o.Box);
    }

    private static bool Ends(FSFLRES r) => r is >= FSFLRES.fsflrEndOfParagraph and <= FSFLRES.fsflrEndOfParagraphClearBoth;

    private static FSKCLEAR ClearOf(FSFLRES r) => r switch
    {
        FSFLRES.fsflrEndOfParagraphClearLeft or FSFLRES.fsflrSoftBreakClearLeft => FSKCLEAR.fskclearLeft,
        FSFLRES.fsflrEndOfParagraphClearRight or FSFLRES.fsflrSoftBreakClearRight => FSKCLEAR.fskclearRight,
        FSFLRES.fsflrEndOfParagraphClearBoth or FSFLRES.fsflrSoftBreakClearBoth => FSKCLEAR.fskclearBoth,
        _ => FSKCLEAR.fskclearNone,
    };

    /// <summary>The page is full before the line at <paramref name="dcp"/>. How many lines may stand alone is the paragraph's to say.</summary>
    private Outcome Stop(in Place p, int dcp, nint record, FSFMTRKSTOP why, State start, bool isFirst, bool placed)
    {
        var keep = Lines.Count;
        if (p.MayBeEmpty && _text.fKeepTogether != 0 && isFirst) keep = 0;
        if (_text.cMinLinesAfterBreak > 1 && keep > 0)
        {
            var after = CountAhead(p, dcp, record, _text.cMinLinesAfterBreak);
            keep = Math.Max(0, keep - (_text.cMinLinesAfterBreak - after));
        }
        if (keep < _text.cMinLinesBeforeBreak && isFirst) keep = 0;
        if (keep == 0 && !p.MayBeEmpty && start.Objects == 0) keep = Lines.Count;
        if (keep == 0 && start.Objects == 0)
        {
            TextRest.Drop(E, ref record);
            TakeBack(p, start);
            while (Lines.Count > 0) RemoveLast(false);
            return Outcome.Nothing(FSFMTRKSTOP.fmtrNoProgressOutOfSpace);
        }
        if (keep < Lines.Count)
        {
            TextRest.Drop(E, ref record);
            while (Lines.Count > keep)
            {
                dcp = Lines[^1].Start;
                TextRest.Drop(E, ref record);
                record = RemoveLast(true);
            }
            placed = keep == 0;
            TakeBack(p, keep == 0 ? start : Lines[^1].After);
        }
        return new() { Stop = why, Rest = new TextRest { Name = Name, Dcp = dcp, Record = record, First = isFirst && keep == 0, Placed = placed } };
    }

    private nint RemoveLast(bool keepRecord)
    {
        var line = Lines[^1];
        Lines.RemoveAt(Lines.Count - 1);
        nint record = 0;
        if (keepRecord) (record, line.Pieces[0].Record) = (line.Pieces[0].Record, 0);
        Release(line);
        return record;
    }

    private void Release(Line line)
    {
        foreach (var piece in line.Pieces)
        {
            TextRest.Drop(E, ref piece.Record);
            TextRest.Drop(E, ref piece.Next);
        }
        if (line.Number != 0) { E.Forget(line.Number); line.Number = 0; }
    }

    /// <summary>A line that does not stay; the state it started from goes back to the one who gave it.</summary>
    private void DropLine(Line line, nint record)
    {
        if (line.Pieces.Count != 0 && line.Pieces[0].Record == record) line.Pieces[0].Record = 0;
        Release(line);
    }

    private int CountAhead(in Place p, int dcp, nint record, int enough)
    {
        List<Piece> ahead = [];
        var from = TextRest.Copy(E, record);
        var n = 0;
        while (n < enough)
        {
            var piece = Cut(p, dcp, from, new(p.U, p.Du, true, true), false, out var line);
            Engine.Check(E.Text.pfnDestroyLine(E.Client, line));
            ahead.Add(piece);
            n++;
            if (Ends(piece.Result)) break;
            (dcp, from, piece.Next) = (piece.End, piece.Next, 0);
        }
        foreach (var piece in ahead) { TextRest.Drop(E, ref piece.Record); TextRest.Drop(E, ref piece.Next); }
        return n;
    }

    // ---- one line

    /// <summary>Asks the document's side for the line that starts at <paramref name="dcp"/> and goes into this width.</summary>
    private Piece Cut(in Place p, int dcp, nint record, Space space, bool first, out nint line)
    {
        Engine.Check(E.Text.pfnFormatLine(E.Client, Client, Name, 0, dcp, record, p.Direction, space.U, space.Du, p.U, p.Du, p.U,
            1, space.ClearLeft ? 1 : 0, space.ClearRight ? 1 : 0, first ? 1 : 0, 0, p.Suppress && first ? 1 : 0,
            out line, out var length, out var next, out var broken, out var result, out var ascent, out var descent, out var u, out var du, out var depends, out _));
        return new()
        {
            Record = record, Dcp = dcp, Length = length, Space = space, Next = next, Broken = broken != 0, Result = result,
            Ascent = ascent, Descent = descent, InkU = u, InkDu = du, Depends = depends,
        };
    }

    /// <summary>The next line with the floaters anchored in it, or null when it or one of these does not go into the page.</summary>
    private Line? NextLine(in Place p, ref int v, int dcp, nint record, bool first)
    {
        var line = Fill(p, ref v, dcp, record, first, out var names);
        if (p.Finite && line.V + line.Height - line.Spare > p.Bottom && (Lines.Count > 0 || Objects.Count > 0 || p.MayBeEmpty)) { DropLine(line, record); return null; }
        // The line knows its floaters only after it is made: they stand under it.
        var top = line.V + line.Height;
        foreach (var (name, kind, anchor) in names)
            if (!PlaceObject(p, ref top, name, kind, anchor, true)) { DropLine(line, record); return null; }
        return line;
    }

    private unsafe Line Fill(in Place p, ref int v, int dcp, nint record, bool first, out List<(nint Name, int Kind, int At)> names)
    {
        names = [];
        int height = 0;
        if (p.Geometry.Count != 0) Engine.Check(E.Text.pfnGetDvrAdvance(E.Client, Client, Name, dcp, p.Direction, out height));
        for (var attempt = 0; ; attempt++)
        {
            var spaces = p.Geometry.Spaces(p.Direction, p.U, p.Du, v, height);
            var line = new Line { V = v, First = first };
            var at = dcp;
            var from = record;
            names.Clear();
            foreach (var space in spaces)
            {
                if (space.Du <= 0) continue;
                // A floater that starts exactly here has to be placed before the text goes on.
                if (line.Pieces.Count != 0)
                {
                    Engine.Check(E.Text.pfnGetNumberAttachedObjectsBeforeTextLine(E.Client, Name, at, out var waiting));
                    if (waiting != 0) break;
                }
                var piece = Cut(p, at, from, space, first && line.Pieces.Count == 0, out var number);
                var narrow = space.Du < p.Du;
                if (narrow && piece.Broken)
                {
                    // Not even a word goes in here.
                    Engine.Check(E.Text.pfnDestroyLine(E.Client, number));
                    TextRest.Drop(E, ref piece.Next);
                    continue;
                }
                AskObjects(number, piece, names);
                AskSpare(p, v, number, piece, line);
                Engine.Check(E.Text.pfnDestroyLine(E.Client, number));
                line.Pieces.Add(piece);
                line.Ascent = Math.Max(line.Ascent, piece.Ascent);
                line.Descent = Math.Max(line.Descent, piece.Descent);
                at = piece.End;
                (from, piece.Next) = (piece.Next, 0);
                if (piece.Result is not (FSFLRES.fsflrOutOfSpace or FSFLRES.fsflrOutOfSpaceHyphenated)) break;
            }
            if (line.Pieces.Count == 0)
            {
                var next = p.Geometry.Next(p.Direction, p.U, p.Du, v, height);
                if (next > v) { v = next; continue; }
                // It is as wide as it can be: the word is broken then.
                var piece = Cut(p, dcp, record, new(p.U, p.Du, true, true), first, out var number);
                AskObjects(number, piece, names);
                line.V = v;
                AskSpare(p, v, number, piece, line);
                Engine.Check(E.Text.pfnDestroyLine(E.Client, number));
                line.Pieces.Add(piece);
                (line.Ascent, line.Descent) = (piece.Ascent, piece.Descent);
                return line;
            }
            line.Pieces[^1].Next = from;
            if (p.Geometry.Count != 0 && line.Height > height && attempt < 8)
            {
                // Taller than thought: something under it may be in the way.
                var now = p.Geometry.Spaces(p.Direction, p.U, p.Du, v, line.Height);
                var same = now.Count == spaces.Count;
                for (var i = 0; same && i < now.Count; i++) same = now[i] == spaces[i];
                if (!same)
                {
                    height = line.Height;
                    DropLine(line, record);
                    continue;
                }
            }
            return line;
        }
    }

    private void AskSpare(in Place p, int v, nint number, Piece piece, Line line)
    {
        if (!p.Finite || !p.Geometry.Whole || v + piece.Ascent + piece.Descent <= p.Bottom) return;
        Engine.Check(E.Text.pfnGetDvrSuppressibleBottomSpace(E.Client, Client, number, p.Direction, out var spare));
        line.Spare = line.Pieces.Count == 0 ? spare : Math.Min(line.Spare, spare);
    }

    private unsafe void AskObjects(nint line, Piece piece, List<(nint, int, int)> names)
    {
        Engine.Check(E.Text.pfnGetNumberAttachedObjectsInTextLine(E.Client, line, Name, piece.Dcp, piece.End, 0, 0, out var count));
        if (count == 0) return;
        nint* name = stackalloc nint[count];
        int* kind = stackalloc int[count], at = stackalloc int[count];
        Engine.Check(E.Text.pfnGetAttachedObjectsInTextLine(E.Client, line, Name, piece.Dcp, piece.End, 0, 0, count, name, kind, at, out count));
        for (var i = 0; i < count; i++) names.Add((name[i], kind[i], at[i]));
    }

    // ---- floaters and figures

    private unsafe bool PlaceObjectsBefore(in Place p, ref int v, int dcp)
    {
        Engine.Check(E.Text.pfnGetNumberAttachedObjectsBeforeTextLine(E.Client, Name, dcp, out var count));
        if (count == 0) return true;
        nint* name = stackalloc nint[count];
        int* kind = stackalloc int[count], at = stackalloc int[count];
        Engine.Check(E.Text.pfnGetAttachedObjectsBeforeTextLine(E.Client, Name, dcp, count, name, kind, at, out count, out _));
        for (var i = 0; i < count; i++)
        {
            var top = v;
            if (!PlaceObject(p, ref top, name[i], kind[i], at[i], false)) return false;
        }
        return true;
    }

    private bool PlaceObject(in Place p, ref int v, nint name, int kind, int anchor, bool inLine)
    {
        var o = Make(name, kind, anchor, inLine, 0);
        // At the top of a page it has to go in, however large.
        var place = p with { V = v, From = null, MayBeEmpty = p.MayBeEmpty || Lines.Count != 0, Margin = 0 };
        var result = o.Format(place);
        if (result.NoProgress)
        {
            if (!o.MayWait) return false;
            // It goes to the next page alone, the text goes on here.
            Objects.RemoveAt(Objects.Count - 1);
            o.Destroy();
            _later.Add((name, kind, 0));
            return true;
        }
        if (result.Rest is TextRest { Objects: [var left] } rest)
        {
            _later.Add(left);
            rest.Objects.Clear();
        }
        return true;
    }

    private Para Make(nint name, int kind, int anchor, bool inLine, nint content)
    {
        Para o = kind == fsidobjFigure ? new Figure(E) { Text = this, Anchor = anchor, InLine = inLine } : new Floater(E) { Attached = true, Content = content };
        o.Name = name;
        o.Kind = kind;
        Engine.Check(E.General.pfnCreateParaclient(E.Client, name, out o.Client));
        Objects.Add(o);
        return o;
    }

    private void Continue(in Place p, ref int v, nint name, int kind, nint content)
    {
        var o = Make(name, kind, -1 - Objects.Count, false, content);
        // One of them at least has to go in here.
        var result = o.Format(p with { V = v, From = null, MayBeEmpty = Objects.Count > 1, Margin = 0 });
        if (result.NoProgress)
        {
            Objects.RemoveAt(Objects.Count - 1);
            o.Destroy();
            if (content != 0) Engine.Check(E.Floaters.pfnDuplicateFloaterContentBreakRecord(E.Client, content, out content));
            _later.Add((name, kind, content));
            return;
        }
        if (result.Rest is TextRest { Objects: [var left] } rest)
        {
            _later.Add(left);
            rest.Objects.Clear();
        }
    }

    private State Now(in Place p) => new(Objects.Count, _later.Count, p.Geometry.Mark);

    private void TakeBack(in Place p, in State to)
    {
        p.Geometry.Cut(to.Page);
        TextRest.Drop(E, _later, to.Later);
        for (var i = Objects.Count - 1; i >= to.Objects; i--)
        {
            Objects[i].Destroy();
            Objects.RemoveAt(i);
        }
    }

    // ---- changes

    protected override bool Fits(in Place p)
    {
        // Of the paragraph before, the text takes only the space above.
        if (BesideFloaters || p.Geometry.Count != 0 || Objects.Count != 0 || p.U != PlacedU || p.Du != PlacedDu) return false;
        return Above == E.Above(this, p.Direction, p.Margin, p.Suppress);
    }

    public override void Change(in Place p, FSKCHANGE change)
    {
        if (change == FSKCHANGE.fskchInside) Engine.Check(E.Text.pfnUpdGetChangeInText(E.Client, Name, out _, out _, out _));
        Remember(p);
        var old = Lines;
        Lines = [];
        foreach (var l in old) Release(l);
        foreach (var o in Objects) o.Destroy();
        Objects.Clear();
        LayOut(p, old);
        _linesKept = false;
        if (Update.fskupd != FSKUPDATE.fskupdNew) Update = new() { fskupd = FSKUPDATE.fskupdChangeInside };
    }

    protected override void Moved(in Place p, int dv)
    {
        foreach (var l in Lines) l.V += dv;
        foreach (var o in Objects) o.Shift(p, dv);
        if (Update.fskupd is FSKUPDATE.fskupdNew or FSKUPDATE.fskupdChangeInside) return;
        _linesKept = true;
        (_before, _changed, _more, _shiftAfter) = (Lines.Count, 0, 0, 0);
        _shift += dv;
    }

    public override void ClearUpdate()
    {
        base.ClearUpdate();
        _linesKept = false;
        _shift = 0;
        foreach (var o in Objects) o.ClearUpdate();
    }

    protected override void DestroyContent()
    {
        if (_number != 0) { E.Forget(_number); _number = 0; }
        foreach (var l in Lines) Release(l);
        Lines.Clear();
        TextRest.Drop(E, _later);
        foreach (var o in Objects) o.Destroy();
        Objects.Clear();
    }

    // ---- answers

    public FSTEXTDETAILSFULL Details() => new()
    {
        fswdir = _direction,
        fsklines = FSKTEXTLINES.fsklinesNormal,
        fLinesComposite = Composite ? 1 : 0,
        cLines = Lines.Count,
        cAttachedObjects = Objects.Count,
        dcpFirst = Lines.Count != 0 ? Lines[0].Start : _first,
        dcpLim = Lines.Count != 0 ? Lines[^1].End : _first,
        fUpdateInfoForLinesPresent = _linesKept ? 1 : 0,
        cLinesBeforeChange = _before, dvrShiftBeforeChange = _shift,
        cLinesChanged = _changed, dcLinesChanged = _more, dvrShiftAfterChange = _shiftAfter,
    };

    public static FSLINEDESCRIPTIONSINGLE Single(Line l)
    {
        var p = l.Pieces[0];
        return new()
        {
            pfsbreakreclineclient = p.Record, dcpFirst = p.Dcp, dcpLim = p.End, urStart = p.Space.U, dur = p.Space.Du, fAllowHyphenation = 1,
            urBBox = p.InkU, durBBox = p.InkDu, vrStart = l.V, dvrAscent = l.Ascent, dvrDescent = l.Descent,
            fClearOnLeft = p.Space.ClearLeft ? 1 : 0, fClearOnRight = p.Space.ClearRight ? 1 : 0,
            fTreatedAsFirst = l.First ? 1 : 0, fForceBroken = p.Broken ? 1 : 0,
        };
    }

    public FSLINEDESCRIPTIONCOMPOSITE Several(Line l)
    {
        if (l.Number == 0) l.Number = E.Keep(l);
        return new()
        {
            pline = l.Number, cElements = l.Pieces.Count, vrStart = l.V, dvrAscent = l.Ascent, dvrDescent = l.Descent, fTreatedAsFirst = l.First ? 1 : 0,
        };
    }

    public static FSLINEELEMENT Element(Piece p) => new()
    {
        dcpFirst = p.Dcp, pfsbreakreclineclient = p.Record, dcpLim = p.End, urStart = p.Space.U, dur = p.Space.Du, fAllowHyphenation = 1,
        urBBox = p.InkU, durBBox = p.InkDu, dvrAscent = p.Ascent, dvrDescent = p.Descent,
        fClearOnLeft = p.Space.ClearLeft ? 1 : 0, fClearOnRight = p.Space.ClearRight ? 1 : 0, fForceBroken = p.Broken ? 1 : 0,
    };

    public static FSATTACHEDOBJECTDESCRIPTION Attached(Para o) => new()
    {
        fsupdinf = o.Update, pfspara = o.Number, pfsparaclient = o.Client, nmp = o.Name, idobj = o.Kind,
        vrStart = o.Box.fsrc.v, dvrUsed = o.Used, fsbbox = o.Box, dvrTopSpace = o.Above,
    };
}
