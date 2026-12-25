#nullable enable
using System;
using System.Collections.Generic;
using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace Portable.Documents;

/// <summary>One row of a table on one page.</summary>
internal sealed class Row
{
    public nint Name, Number;
    public FSTABLEROWPROPS Properties;
    public nint[] Cells = [], Names = [];
    public FSTABLEKCELLMERGE[] Merge = [];
    public int Above, Below, Content;
    public FSKTABLEROWBOUNDARY BoundaryAbove = FSKTABLEROWBOUNDARY.fsktablerowboundaryInner, BoundaryBelow = FSKTABLEROWBOUNDARY.fsktablerowboundaryInner;
    public bool Forced;
    public int Height => Above + Content + Below;

    public FSTABLEROWDETAILS Details() => new()
    {
        fskboundaryAbove = BoundaryAbove, dvrAbove = Above, fskboundaryBelow = BoundaryBelow, dvrBelow = Below, cCells = Cells.Length, fForcedRow = Forced ? 1 : 0,
    };
}

/// <summary>The table goes on with this row on the next page.</summary>
internal sealed class TableRest : Rest
{
    public nint Row;
    /// <summary>The row itself began on this page.</summary>
    public bool Inside;
    /// <summary>If it did not, the row before it: it knows best what follows when the next page is made.</summary>
    public nint After;
    /// <summary>Where it stands in the column and the space that its columns were made for: that stays on the next pages.</summary>
    public int Offset, Width;
    /// <summary>What is left of the cells; 0 for those that are complete.</summary>
    public Dictionary<nint, nint> Cells = [];

    public override void Destroy(Engine e)
    {
        foreach (var c in Cells.Values)
            if (c != 0) Engine.Check(e.Tables.tablecbkcell.pfnDestroyCellBreakRecord(e.Client, c));
        Cells.Clear();
    }

    public override Rest Copy(Engine e)
    {
        var copy = new TableRest { Name = Name, Row = Row, Inside = Inside, After = After, Offset = Offset, Width = Width };
        foreach (var (name, c) in Cells)
        {
            nint record = 0;
            if (c != 0) Engine.Check(e.Tables.tablecbkcell.pfnDuplicateCellBreakRecord(e.Client, c, out record));
            copy.Cells[name] = record;
        }
        return copy;
    }
}

/// <summary>A table: rows one under another, with cells that may go through several of them.</summary>
internal sealed class Table(Engine engine) : Para(engine)
{
    private nint _number;
    private FSRECT _rect;
    private uint _direction;
    private readonly HashSet<nint> _cells = [];
    public List<Row> Rows = [];

    public override nint Number => _number == 0 ? _number = E.Keep(this) : _number;

    private (bool, nint) First()
    {
        Engine.Check(E.Tables.tablecbkfetch.pfnGetFirstRow(E.Client, Name, out var found, out var row));
        return (found != 0, row);
    }

    private (bool, nint) Next(nint row)
    {
        Engine.Check(E.Tables.tablecbkfetch.pfnGetNextRow(E.Client, Name, row, out var found, out var next));
        return (found != 0, next);
    }

    private unsafe Row Read(nint name)
    {
        var row = new Row { Name = name };
        Engine.Check(E.Tables.tablecbkfetch.pfnGetRowProperties(E.Client, name, _direction, out row.Properties));
        var n = row.Properties.cCells;
        row.Names = new nint[n];
        row.Cells = new nint[n];
        row.Merge = new FSTABLEKCELLMERGE[n];
        if (n != 0)
            fixed (nint* names = row.Names)
            fixed (FSTABLEKCELLMERGE* merge = row.Merge)
                Engine.Check(E.Tables.tablecbkfetch.pfnGetCells(E.Client, name, n, names, merge));
        return row;
    }

    public override Outcome Format(in Place p)
    {
        Remember(p);
        Engine.Check(E.Tables.tableobjcbk.pfnGetTableProperties(E.Client, Name, p.Direction, out var props));
        _direction = props.fswdirTable;
        var from = p.From as TableRest;
        Above = from == null ? E.Above(this, p.Direction, p.Margin, p.Suppress) : 0;
        var v = p.Geometry.Clear(p.Direction, p.U, p.Du, p.V + Above, p.Clear);
        v = p.Geometry.Clear(p.Direction, p.U, p.Du, v, props.fskclear);
        var (u, width, space) = FindPlace(p, from, ref v);
        var o = p.Finite ? Fill(p, v, from) : Pour();
        if (o.Rest is TableRest rest) (rest.Offset, rest.Width) = (u - p.U, space);
        if (o.NoProgress) { Clear(); Used = Above = 0; return o; }
        var height = 0;
        foreach (var r in Rows) height += r.Height;
        SetHeights();
        _rect = new(u, v, width, height);
        Box = new() { fDefined = 1, fsrc = _rect };
        Used = v + height - p.V;
        ClearAfter = FSKCLEAR.fskclearNone;
        E.Drop(ref After);
        if (o.Rest == null)
        {
            // The margin before the table goes through it: after a wide one the next paragraph keeps its distance too.
            Engine.Check(E.Tables.tableobjcbk.pfnGetMCSClientAfterTable(E.Client, Client, Name, p.Direction, p.Margin, out After));
        }
        return o;
    }

    /// <summary>Beside floaters, where its columns go into the space that these leave, or else under them.</summary>
    private (int U, int Width, int Space) FindPlace(in Place p, TableRest? from, ref int v)
    {
        if (from != null)
        {
            Engine.Check(E.Tables.tableobjcbk.pfnAutofitTable(E.Client, Client, Name, p.Direction, from.Width, out var width));
            return (p.U + from.Offset, width, from.Width);
        }
        while (true)
        {
            foreach (var space in p.Geometry.Spaces(p.Direction, p.U, p.Du, v, 1))
            {
                if (space.Du <= 0) continue;
                Engine.Check(E.Tables.tableobjcbk.pfnAutofitTable(E.Client, Client, Name, p.Direction, space.Du, out var width));
                if (width <= space.Du || space.Du == p.Du) return (space.U, width, space.Du);
            }
            var next = p.Geometry.Next(p.Direction, p.U, p.Du, v, 1);
            if (next <= v) throw new Fault(tserrInvalidFormatterResult);
            v = next;
        }
    }

    private static int Restrict(in FSTABLEROWPROPS p, int content) => p.fskrowheight switch
    {
        FSKROWHEIGHTRESTRICTION.fskrowheightAtLeast => Math.Max(content, p.dvrRowHeightRestriction),
        FSKROWHEIGHTRESTRICTION.fskrowheightAtMostNoBreak => Math.Min(content, p.dvrRowHeightRestriction),
        FSKROWHEIGHTRESTRICTION.fskrowheightExactNoBreak => p.dvrRowHeightRestriction,
        _ => content,
    };

    /// <summary>How much of a cell stands above the content of row <paramref name="index"/>: the rows it goes through before that.</summary>
    private int Extra(nint cell, int index)
    {
        var extra = 0;
        for (var i = index - 1; i >= 0 && Array.IndexOf(Rows[i].Names, cell) >= 0; i--) extra += Rows[i].Height;
        if (extra == 0) return 0;
        var first = index;
        while (first > 0 && Array.IndexOf(Rows[first - 1].Names, cell) >= 0) first--;
        return extra - Rows[first].Above + Rows[index].Above;
    }

    private void Put(nint name, nint cell, int last)
    {
        if (cell != 0) _cells.Add(cell);
        for (var i = last; i >= 0; i--)
        {
            var at = Array.IndexOf(Rows[i].Names, name);
            if (at < 0) break;
            Rows[i].Cells[at] = cell;
        }
    }

    private static bool EndsHere(FSTABLEKCELLMERGE m) => m is FSTABLEKCELLMERGE.fskcellmergeNo or FSTABLEKCELLMERGE.fskcellmergeLast;

    private Outcome Pour()
    {
        var first = true;
        for (var (found, name) = First(); found;)
        {
            var row = Read(name);
            var (more, next) = Next(name);
            row.Above = first ? row.Properties.dvrAboveTopRow : row.Properties.dvrAboveRow;
            row.Below = more ? row.Properties.dvrBelowRow : row.Properties.dvrBelowBottomRow;
            if (first) row.BoundaryAbove = FSKTABLEROWBOUNDARY.fsktablerowboundaryOuter;
            if (!more) row.BoundaryBelow = FSKTABLEROWBOUNDARY.fsktablerowboundaryOuter;
            Rows.Add(row);
            var content = 0;
            for (var i = 0; i < row.Cells.Length; i++)
            {
                if (!EndsHere(row.Merge[i])) continue;
                Engine.Check(E.Tables.tablecbkcell.pfnFormatCellBottomless(E.Client, Client, row.Names[i], _direction, out _, out var cell, out var used));
                Put(row.Names[i], cell, Rows.Count - 1);
                content = Math.Max(content, used - Extra(row.Names[i], Rows.Count - 1));
            }
            row.Content = Restrict(row.Properties, content);
            first = false;
            (found, name) = (more, next);
        }
        return Outcome.Done;
    }

    private Outcome Fill(in Place p, int v, TableRest? from)
    {
        var (found, name) = from == null ? First() : from.After != 0 ? Next(from.After) : (true, from.Row);
        var first = from == null;
        var forced = false;
        while (found)
        {
            var row = Read(name);
            var (more, next) = Next(name);
            var goesOn = from is { Inside: true } && Rows.Count == 0;
            row.Above = first ? row.Properties.dvrAboveTopRow : Rows.Count == 0 ? row.Properties.dvrAboveRowBreak : row.Properties.dvrAboveRow;
            row.Below = more ? row.Properties.dvrBelowRow : row.Properties.dvrBelowBottomRow;
            row.BoundaryAbove = first ? FSKTABLEROWBOUNDARY.fsktablerowboundaryOuter : goesOn ? FSKTABLEROWBOUNDARY.fsktablerowboundaryBreak : FSKTABLEROWBOUNDARY.fsktablerowboundaryInner;
            if (!more) row.BoundaryBelow = FSKTABLEROWBOUNDARY.fsktablerowboundaryOuter;
            Rows.Add(row);
            var index = Rows.Count - 1;
            var left = p.Bottom - v - row.Above - row.Below;
            var mayBeEmpty = p.MayBeEmpty || index > 0;
            var rest = new TableRest { Name = Name, Row = name, Inside = true };
            var content = 0;
            var nothing = left <= 0 && mayBeEmpty;
            var broken = false;
            for (var i = 0; i < row.Cells.Length && !nothing; i++)
            {
                if (!EndsHere(row.Merge[i])) continue;
                var extra = Extra(row.Names[i], index);
                var o = Cell(from, row.Names[i], index, extra, Math.Max(left, 0) + extra, mayBeEmpty, rest, out var used);
                if (o.NoProgress) { nothing = true; break; }
                forced |= o.Forced;
                row.Forced |= o.Forced;
                broken |= o.Stop != FSFMTRKSTOP.fmtrGoalReached;
                content = Math.Max(content, used - extra);
            }
            if (nothing)
            {
                // The row begins on the next page. The cells that came into it from above end here.
                foreach (var cell in row.Cells)
                    if (cell != 0) Drop(cell);
                rest.Destroy(E);
                rest.Inside = goesOn;
                Rows.RemoveAt(index);
                if (!goesOn && index > 0) rest.After = Rows[^1].Name;
                if (index == 0) return Outcome.Nothing(FSFMTRKSTOP.fmtrNoProgressOutOfSpace);
                EndSpans(from, rest);
                return new() { Stop = FSFMTRKSTOP.fmtrBrokenOutOfSpace, Forced = forced, Rest = rest };
            }
            row.Content = Restrict(row.Properties, content);
            if (broken)
            {
                row.BoundaryBelow = FSKTABLEROWBOUNDARY.fsktablerowboundaryBreak;
                row.Below = row.Properties.dvrBelowRowBreak;
                EndSpans(from, rest);
                return new() { Stop = FSFMTRKSTOP.fmtrBrokenOutOfSpace, Forced = forced, Rest = rest };
            }
            rest.Destroy(E);
            v += row.Height;
            first = false;
            (found, name) = (more, next);
        }
        return new() { Forced = forced };
    }

    private Outcome Cell(TableRest? from, nint name, int index, int extra, int available, bool mayBeEmpty, TableRest rest, out int used)
    {
        used = 0;
        var start = (nint)0;
        if (from != null && from.Cells.TryGetValue(name, out start) && start == 0)
        {
            // Complete since the page before.
            rest.Cells[name] = 0;
            return Outcome.Done;
        }
        Engine.Check(E.Tables.tablecbkcell.pfnFormatCellFinite(E.Client, Client, start, name, 0, mayBeEmpty ? 1 : 0, _direction, extra, available,
            out var result, out var cell, out var more, out used));
        if (result.kstop >= FSFMTRKSTOP.fmtrNoProgressOutOfSpace) return Outcome.Nothing(result.kstop);
        Put(name, cell, index);
        rest.Cells[name] = more;
        return new() { Stop = more != 0 ? FSFMTRKSTOP.fmtrBrokenOutOfSpace : FSFMTRKSTOP.fmtrGoalReached, Forced = result.fForcedProgress != 0 };
    }

    /// <summary>The page ends under the last row: the cells that go on below it get what is there.</summary>
    private void EndSpans(TableRest? from, TableRest rest)
    {
        var index = Rows.Count - 1;
        var row = Rows[index];
        for (var i = 0; i < row.Cells.Length; i++)
        {
            if (EndsHere(row.Merge[i])) continue;
            var extra = Extra(row.Names[i], index);
            var o = Cell(from, row.Names[i], index, extra, extra + row.Content, true, rest, out _);
            if (!o.NoProgress) continue;
            // Not a line of it goes in: it starts on the next page, as if it had been there always.
            if (from != null && from.Cells.TryGetValue(row.Names[i], out var start) && start != 0)
            {
                Engine.Check(E.Tables.tablecbkcell.pfnDuplicateCellBreakRecord(E.Client, start, out var copy));
                rest.Cells[row.Names[i]] = copy;
            }
        }
    }

    private void SetHeights()
    {
        HashSet<nint> done = [];
        for (var index = Rows.Count - 1; index >= 0; index--)
        {
            var row = Rows[index];
            for (var i = 0; i < row.Cells.Length; i++)
            {
                if (row.Cells[i] == 0 || !done.Add(row.Cells[i])) continue;
                Engine.Check(E.Tables.tablecbkcell.pfnSetCellHeight(row.Cells[i], Client, 0, row.Names[i],
                    row.BoundaryBelow == FSKTABLEROWBOUNDARY.fsktablerowboundaryBreak ? 1 : 0, _direction, Extra(row.Names[i], index) + row.Content));
            }
        }
    }

    public override void Change(in Place p, FSKCHANGE change)
    {
        // Its number stays: WPF keeps it.
        Clear();
        Format(p);
        if (Update.fskupd != FSKUPDATE.fskupdNew) Update = new() { fskupd = FSKUPDATE.fskupdChangeInside };
    }

    protected override void Moved(in Place p, int dv) => _rect.v += dv;

    public override void ClearUpdate()
    {
        base.ClearUpdate();
        foreach (var c in _cells) Engine.Check(E.Tables.tablecbkcell.pfnClearUpdateInfoInCell(c));
    }

    private void Drop(nint cell)
    {
        if (!_cells.Remove(cell)) return;
        foreach (var r in Rows)
            for (var i = 0; i < r.Cells.Length; i++)
                if (r.Cells[i] == cell) r.Cells[i] = 0;
        Engine.Check(E.Tables.tablecbkcell.pfnDestroyCell(cell));
    }

    protected override void DestroyContent()
    {
        if (_number != 0) { E.Forget(_number); _number = 0; }
        Clear();
    }

    private void Clear()
    {
        foreach (var r in Rows)
            if (r.Number != 0) E.Forget(r.Number);
        Rows.Clear();
        var cells = new List<nint>(_cells);
        _cells.Clear();
        foreach (var c in cells) Engine.Check(E.Tables.tablecbkcell.pfnDestroyCell(c));
    }

    // ---- answers

    // The rows are always new here: WPF keeps the places of the cells otherwise, and they may have moved.
    public FSTABLEOBJDETAILS Details() => new()
    {
        fsnmTable = Name, fsrcTableObj = _rect, fswdirTable = _direction, fskupdTableProper = FSKUPDATE.fskupdNew, pfstableProper = Number,
    };

    public FSTABLEDETAILS Proper() => new() { dvrTable = _rect.dv, cRows = Rows.Count };

    public FSTABLEROWDESCRIPTION Describe(Row r)
    {
        if (r.Number == 0) r.Number = E.Keep(r);
        var d = new FSTABLEROWDESCRIPTION { fsupdinf = new() { fskupd = FSKUPDATE.fskupdNew }, fsnmRow = r.Name, pfstablerow = r.Number };
        d.u.dvrRow = r.Height;
        return d;
    }
}
