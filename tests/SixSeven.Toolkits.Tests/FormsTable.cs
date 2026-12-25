using System.ComponentModel;
using System.Globalization;
using System.Windows.Forms.Integration;
using F = System.Windows.Forms;
using Color = System.Drawing.Color;

namespace SixSeven.Toolkits.Tests;

/// <summary>
/// The table of Windows Forms. The table in Windows was asked the same questions: its answers stand here, first the value and then all that the app is
/// told meanwhile, in the order that an app knows. Where ours is another on purpose, a remark says so.
/// </summary>
public partial class FormsTable : Desk
{
    private const string Refused = "InvalidOperationException: Operation did not succeed because the program cannot commit or quit a cell value change.";
    private readonly List<string> _told = [], _wrong = [];

    private static string At(F.DataGridViewCell? c) => c == null ? "null" : $"{c.RowIndex}/{c.ColumnIndex}";
    private void Tell(string what) => _told.Add(what);

    private void Ask(string what, Func<object?> value, string answer, string told = "")
    {
        string is1;
        try { is1 = value() is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture)! : "null"; }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { is1 = $"{e.GetType().Name}: {e.Message}".ReplaceLineEndings("\n").Split("\n")[0].Split(" (Parameter")[0]; }
        // Some things come a moment later here.
        Settle();
        var said = string.Join("; ", _told);
        _told.Clear();
        if (is1 != answer) _wrong.Add($"{what}\n    is        {is1}\n    should be {answer}");
        if (said != told) _wrong.Add($"{what}\n    tells       {said}\n    should tell {told}");
    }
    private void Table(Action ask) => On(() => { ask(); Assert.True(_wrong.Count == 0, string.Join("\n", _wrong)); });

    private F.DataGridView New(bool canAdd, int columns = 3)
    {
        var g = new F.DataGridView { AllowUserToAddRows = canAdd, Dock = F.DockStyle.Fill };
        for (var i = 0; i < columns; i++) g.Columns.Add(((char)('a' + i)).ToString(), ((char)('A' + i)).ToString());
        Show("Table", new UserControl { Content = new WindowsFormsHost { Child = g }, Width = 500, Height = 300 });
        g.CurrentCellChanged += (_, _) => Tell($"current {At(g.CurrentCell)}");
        g.SelectionChanged += (_, _) => Tell($"selection {g.SelectedCells.Count},{g.SelectedRows.Count}");
        g.CellBeginEdit += (_, e) => Tell($"begin {e.RowIndex}/{e.ColumnIndex}");
        g.CellEndEdit += (_, e) => Tell($"end {e.RowIndex}/{e.ColumnIndex}");
        g.CellValueChanged += (_, e) => Tell(string.Create(CultureInfo.InvariantCulture, $"changed {e.RowIndex}/{e.ColumnIndex} to {g[e.ColumnIndex, e.RowIndex].Value ?? "null"}"));
        g.CellValidating += (_, e) => Tell($"validating '{e.FormattedValue}'");
        g.CellValidated += (_, _) => Tell("validated");
        g.CellEnter += (_, e) => Tell($"enter {e.RowIndex}/{e.ColumnIndex}");
        g.CellLeave += (_, e) => Tell($"leave {e.RowIndex}/{e.ColumnIndex}");
        g.RowEnter += (_, e) => Tell($"row enter {e.RowIndex}");
        g.RowLeave += (_, e) => Tell($"row leave {e.RowIndex}");
        g.RowValidating += (_, e) => Tell($"row validating {e.RowIndex}");
        g.RowValidated += (_, e) => Tell($"row validated {e.RowIndex}");
        g.RowsAdded += (_, e) => Tell($"added {e.RowIndex}+{e.RowCount}");
        g.RowsRemoved += (_, e) => Tell($"removed {e.RowIndex}+{e.RowCount}");
        g.UserAddedRow += (_, e) => Tell($"user added {e.Row!.Index}");
        g.UserDeletingRow += (_, e) => Tell($"user deleting {e.Row!.Index}");
        g.UserDeletedRow += (_, e) => Tell($"user deleted {e.Row!.Index}");
        g.DefaultValuesNeeded += (_, e) => Tell($"defaults {e.Row!.Index}");
        g.CurrentCellDirtyStateChanged += (_, _) => Tell($"dirty {g.IsCurrentCellDirty}");
        g.Sorted += (_, _) => Tell("sorted");
        g.ColumnWidthChanged += (_, e) => Tell($"width {e.Column.Name} {e.Column.Width}");
        return g;
    }
    private void Quiet() { Settle(); _told.Clear(); }
    /// <summary>The user begins to write in a cell.</summary>
    private void Write(F.DataGridView g, int column, int row, string text) { g.EndEdit(); g.CurrentCell = g[column, row]; g.BeginEdit(true); g.EditingControl!.Text = text; Quiet(); }

    [Fact]
    public void ValuesAreWrittenAndRefused() => Table(() =>
    {
        var g = New(false);
        g.Columns[0].ValueType = typeof(int);
        g.Rows.Add(1, "x", "y");
        g.Rows.Add(2, "z", "w");
        Quiet();
        F.DataGridViewDataErrorEventHandler tell = (_, e) => Tell($"error {e.Context}: {e.Exception!.GetType().Name} cancel {e.Cancel} throws {e.ThrowException}");
        g.DataError += tell;
        Ask("wrong number, begin", () => g.BeginEdit(true), "True", "begin 0/0");
        Ask("wrong number, write", () => { g.EditingControl!.Text = "abc"; return g.IsCurrentCellDirty; }, "True", "dirty True");
        Ask("wrong number, end", () => $"{g.EndEdit()}, editing {g.IsCurrentCellInEditMode}, dirty {g.IsCurrentCellDirty}, value {g[0, 0].Value}",
            "False, editing True, dirty True, value 1", "error Parsing, Commit: FormatException cancel True throws False");
        Ask("wrong number, another cell", () => { g.CurrentCell = g[1, 1]; return At(g.CurrentCell); },
            Refused, "leave 0/0; row leave 0; validating 'abc'; error Parsing, Commit, CurrentCellChange: FormatException cancel True throws False; row enter 0; enter 0/0");
        Ask("wrong number, cancel", () => $"{g.CancelEdit()}, editing {g.IsCurrentCellInEditMode}, dirty {g.IsCurrentCellDirty}, value {g[0, 0].Value}, control {g.EditingControl?.Text ?? "null"}",
            "True, editing True, dirty False, value 1, control 1", "dirty False");
        g.DataError -= tell;
        g.DataError += (_, e) => { Tell("error, let go"); e.Cancel = false; };
        Write(g, 0, 0, "abc");
        Ask("wrong number let go, end", () => $"{g.EndEdit()}, editing {g.IsCurrentCellInEditMode}, dirty {g.IsCurrentCellDirty}, value {g[0, 0].Value}", "True, editing False, dirty False, value 1", "error, let go; dirty False; end 0/0");
        Write(g, 0, 0, "abc");
        Ask("wrong number let go, another cell", () => { g.CurrentCell = g[1, 1]; return $"{At(g.CurrentCell)}, value {g[0, 0].Value}"; }, "1/1, value 1",
            "leave 0/0; row leave 0; validating 'abc'; error, let go; dirty False; end 0/0; row validating 0; row validated 0; selection 1,0; row enter 1; current 1/1; enter 1/1");
        Write(g, 0, 0, "7");
        Ask("right number, another row", () => { g.CurrentCell = g[1, 1]; return $"{At(g.CurrentCell)}, value {g[0, 0].Value} {g[0, 0].Value!.GetType().Name}"; }, "1/1, value 7 Int32",
            "leave 0/0; row leave 0; validating '7'; changed 0/0 to 7; dirty False; validated; end 0/0; row validating 0; row validated 0; selection 1,0; row enter 1; current 1/1; enter 1/1");
        Write(g, 0, 0, "");
        Ask("no number, end", () => { g.EndEdit(); return g[0, 0].Value?.GetType().Name; }, "DBNull", "changed 0/0 to ; dirty False; end 0/0");
        Write(g, 1, 0, "");
        Ask("no text, end", () => { g.EndEdit(); return g[1, 0].Value?.GetType().Name; }, "null", "changed 0/1 to null; dirty False; end 0/1");
        Write(g, 1, 0, "q");
        Ask("cancel an edit", () => $"{g.CancelEdit()}, editing {g.IsCurrentCellInEditMode}, value {g[1, 0].Value ?? "null"}, control '{g.EditingControl!.Text}'", "True, editing True, value null, control ''", "dirty False");
        g.EndEdit();
        F.DataGridViewCellValidatingEventHandler refuse = (_, e) => { Tell("refused"); e.Cancel = true; };
        g.CellValidating += refuse;
        Quiet();
        Ask("refused by the app", () => { g.CurrentCell = g[1, 1]; return At(g.CurrentCell); }, Refused, "leave 0/1; row leave 0; validating ''; refused; row enter 0; enter 0/1");
        g.CellValidating -= refuse;
        g.RowValidating += (_, e) => e.Cancel = true;
        Ask("row refused by the app", () => { g.CurrentCell = g[1, 1]; return At(g.CurrentCell); }, Refused, "leave 0/1; row leave 0; validating ''; validated; row validating 0; row enter 0; enter 0/1");
        g.ReadOnly = true;
        Ask("begin when read only", () => g.BeginEdit(true), "False");

        g = New(false);
        g.Rows.Add("1", "2", "3");
        g.CurrentCell = null;
        Quiet();
        Ask("begin without a cell", () => g.BeginEdit(true), "InvalidOperationException: Operation cannot be performed because there is no current cell. The CurrentCell property needs to be set first.");
        g.Columns[1].ReadOnly = true;
        Ask("read only column", () => $"{g[1, 0].ReadOnly} {g.Rows[0].ReadOnly}", "True False");
        Ask("a cell of it that is not", () => { g[1, 0].ReadOnly = false; return $"{g[1, 0].ReadOnly}, column {g.Columns[1].ReadOnly}"; }, "False, column False");
        g.Rows[0].ReadOnly = true;
        Ask("a cell of a read only row", () => { g[0, 0].ReadOnly = false; return $"{g[0, 0].ReadOnly} {g[1, 0].ReadOnly}, row {g.Rows[0].ReadOnly}"; }, "False True, row False");
    });

    [Fact]
    public void RowsComeAndGo() => Table(() =>
    {
        var g = New(false);
        for (var i = 0; i < 5; i++) g.Rows.Add("r" + i, i, "z");
        g.CurrentCell = g[1, 2];
        Quiet();
        Ask("remove the current row", () => { g.Rows.RemoveAt(2); return $"{At(g.CurrentCell)}, rows {g.Rows.Count}"; }, "2/1, rows 4", "current null; removed 2+1; row enter 2; current 2/1; enter 2/1; selection 1,0");
        g.CurrentCell = g[1, 3];
        Quiet();
        Ask("remove the current row, the last", () => { g.Rows.RemoveAt(3); return At(g.CurrentCell); }, "2/1", "current null; removed 3+1; row enter 2; current 2/1; enter 2/1; selection 1,0");
        Ask("remove a row before", () => { g.Rows.RemoveAt(0); return At(g.CurrentCell); }, "1/1",
            "leave 2/1; row leave 2; validating '3'; validated; row validating 2; row validated 2; current null; removed 0+1; row enter 1; current 1/1; enter 1/1");
        Ask("insert a row before", () => { g.Rows.Insert(0, "n", 9, "n"); return At(g.CurrentCell); }, "2/1",
            "leave 1/1; row leave 1; validating '3'; validated; row validating 1; row validated 1; current null; added 0+1; row enter 2; current 2/1; enter 2/1");
        Ask("clear", () => { g.Rows.Clear(); return $"{At(g.CurrentCell)}, rows {g.Rows.Count}"; }, "null, rows 0",
            "selection 0,0; leave 2/1; row leave 2; validating '3'; validated; row validating 2; row validated 2; current null; removed 0+3");
        Ask("add again", () => { g.Rows.Add("a", 1, "b"); return At(g.CurrentCell); }, "0/0", "added 0+1; row enter 0; current 0/0; enter 0/0; selection 1,0");
        g.Rows.Add("b", 2, "c");
        g.Rows.Add("c", 3, "d");
        g.CurrentCell = g[1, 1];
        Quiet();
        Ask("hide the current row", () => { g.Rows[1].Visible = false; return At(g.CurrentCell); }, "null", "leave 1/1; row leave 1; validating '2'; validated; row validating 1; row validated 1; selection 0,0; current null");
        Ask("current cell in a hidden row", () => { g.CurrentCell = g[0, 1]; return At(g.CurrentCell); }, "InvalidOperationException: Current cell cannot be set to an invisible cell.");

        g = New(true);
        g.Rows.Add("a", 1, "b");
        g.Rows.Add("b", 1, "b");
        g.CurrentCell = g[1, 1];
        Quiet();
        Ask("clear with a new row", () => { g.Rows.Clear(); return $"{At(g.CurrentCell)}, rows {g.Rows.Count}, new {g.NewRowIndex}"; }, "null, rows 1, new 0",
            "selection 0,0; leave 1/1; row leave 1; validating '1'; validated; row validating 1; row validated 1; current null; removed 0+3; added 0+1");
        Ask("RowCount = 4", () => { g.RowCount = 4; return $"{g.Rows.Count}, new {g.NewRowIndex}"; }, "4, new 3", "added 0+3; row enter 0; current 0/0; enter 0/0; selection 1,0");
        Ask("RowCount = 1", () => { g.RowCount = 1; return $"{g.Rows.Count}, new {g.NewRowIndex}"; }, "1, new 0", "removed 2+1; removed 1+1; current null; removed 0+1; defaults 0; row enter 0; current 0/0; enter 0/0; selection 1,0");
        Ask("RowCount = 0", () => { g.RowCount = 0; return g.Rows.Count; }, "ArgumentOutOfRangeException: Value of '0' is not valid for 'RowCount'. 'RowCount' must be greater than or equal to 1.");
        Ask("ColumnCount = 5", () => { g.ColumnCount = 5; return $"{g.Columns.Count} '{g.Columns[4].Name}' '{g.Columns[4].HeaderText}' {g.Columns[4].GetType().Name}, cells {g.Rows[0].Cells.Count}"; }, "5 '' '' DataGridViewTextBoxColumn, cells 5");
        Ask("ColumnCount = 0", () => { g.ColumnCount = 0; return $"{g.Columns.Count}, rows {g.Rows.Count}"; }, "0, rows 0",
            "selection 0,0; leave 0/0; row leave 0; validating ''; validated; row validating 0; row validated 0; current null; removed 0+1");
        var n = new F.DataGridView();
        Ask("RowCount without a column", () => { n.RowCount = 2; return $"{n.Rows.Count}, columns {n.Columns.Count}"; }, "2, columns 1");
        Ask("first shown row without a handle", () => n.FirstDisplayedScrollingRowIndex, "-1");
    });

    [Fact]
    public void AnEmptyRowWaitsAtTheEnd() => Table(() =>
    {
        var g = New(true);
        g.Rows.Add("1", "2", "3");
        Quiet();
        Ask("go to the new row", () => { g.CurrentCell = g[0, 1]; return $"{At(g.CurrentCell)}, new {g.NewRowIndex} {g.Rows[1].IsNewRow}"; }, "1/0, new 1 True",
            "leave 0/0; row leave 0; validating '1'; validated; row validating 0; row validated 0; selection 1,0; defaults 1; row enter 1; current 1/0; enter 1/0");
        Ask("begin there", () => $"{g.BeginEdit(true)}, rows {g.Rows.Count}", "True, rows 2", "begin 1/0");
        Ask("write there", () => { g.EditingControl!.Text = "n"; return $"rows {g.Rows.Count}, new {g.NewRowIndex}, row dirty {g.IsCurrentRowDirty}"; }, "rows 3, new 2, row dirty True", "added 2+1; user added 2; dirty True");
        Ask("cancel there", () => $"{g.CancelEdit()}, rows {g.Rows.Count}, new {g.NewRowIndex}, editing {g.IsCurrentCellInEditMode}, row dirty {g.IsCurrentRowDirty}", "True, rows 2, new 1, editing True, row dirty False",
            "dirty False; user deleting 2; removed 2+1; user deleted -1; defaults 1");
        Ask("write again", () => { g.EditingControl!.Text = "m"; return $"rows {g.Rows.Count}, new {g.NewRowIndex}"; }, "rows 3, new 2", "added 2+1; user added 2; dirty True");
        Ask("end", () => $"{g.EndEdit()}, rows {g.Rows.Count}, new {g.NewRowIndex}, row dirty {g.IsCurrentRowDirty}", "True, rows 3, new 2, row dirty True", "changed 1/0 to m; dirty False; end 1/0");
        Ask("leave the row", () => { g.CurrentCell = g[0, 0]; return $"rows {g.Rows.Count}, value {g[0, 1].Value}"; }, "rows 3, value m",
            "leave 1/0; row leave 1; validating 'm'; validated; row validating 1; row validated 1; selection 1,0; row enter 0; current 0/0; enter 0/0");
        Ask("set a value in the new row", () => { g[0, 2].Value = "by the app"; return $"rows {g.Rows.Count}, new {g.NewRowIndex}"; }, "rows 3, new 2", "changed 2/0 to by the app");
        Ask("add behind it", () => { g.Rows.Add("8", "8", "8"); return $"rows {g.Rows.Count}, values {string.Join(",", g.Rows.Cast<F.DataGridViewRow>().Select(r => r.Cells[0].Value ?? "null"))}"; }, "rows 4, values 1,m,8,by the app", "added 2+1");
        Ask("no more new rows", () => { g.AllowUserToAddRows = false; return $"rows {g.Rows.Count}, new {g.NewRowIndex}"; }, "rows 3, new -1", "removed 3+1");
    });

    [Fact]
    public void CellsAreOfManyKinds() => Table(() =>
    {
        var g = New(false);
        g.Columns.Add(new F.DataGridViewCheckBoxColumn { Name = "k", HeaderText = "K" });
        g.Rows.Add("1", "2", "3");
        g.Rows.Add("1", "2", "3", true);
        var c = (F.DataGridViewCheckBoxCell)g[3, 0];
        g.CurrentCell = c;
        Quiet();
        Ask("a check box", () => $"{c.Value} / {c.FormattedValue} / {c.FormattedValueType} / {c.ValueType}, second {g[3, 1].Value}", " / False / System.Boolean / System.Boolean, second True");
        Ask("begin", () => $"{g.BeginEdit(false)}, editing {g.IsCurrentCellInEditMode}, control {(g.EditingControl == null ? "null" : "there")}", "True, editing True, control null", "begin 0/3");
        Ask("mark it", () => { c.EditingCellFormattedValue = true; g.NotifyCurrentCellDirty(true); return $"value {c.Value ?? "null"}, edited {c.EditedFormattedValue}, formatted {c.FormattedValue}"; }, "value null, edited True, formatted False", "dirty True");
        Ask("commit it", () => $"{g.CommitEdit(F.DataGridViewDataErrorContexts.Commit)}, value {c.Value} {c.Value?.GetType().Name}", "True, value True Boolean", "changed 0/3 to True; dirty False");
        Ask("end", () => $"{g.EndEdit()}, editing {g.IsCurrentCellInEditMode}", "True, editing False", "end 0/3");
        (c.TrueValue, c.FalseValue, c.Value) = ("yes", "no", "yes");
        Ask("own words", () => $"{c.FormattedValue}, {c.ParseFormattedValue(false, c.InheritedStyle, null, null)}", "True, no", "changed 0/3 to yes");
        g.CurrentCell = null;
        c.Value = "perhaps";
        Quiet();
        g.DataError += (_, e) => { if (e.Context == F.DataGridViewDataErrorContexts.Formatting) Tell($"error {e.Exception!.GetType().Name} {e.Exception.Message}"); };
        Ask("another word", () => { var shown = c.FormattedValue; _told.RemoveRange(1, _told.Count - 1); return shown; }, "perhaps", "error FormatException perhaps is not a valid value for Boolean.");
        c.Value = null;
        g.Columns.Add(new F.DataGridViewButtonColumn { Name = "p", Text = "Press", UseColumnTextForButtonValue = true });
        Quiet();
        Ask("a button", () => $"{g[4, 0].Value} / {g[4, 0].FormattedValue} / read only {g[4, 0].ReadOnly}", "Press / Press / read only False");
        g.CurrentCell = g[4, 0];
        Quiet();
        Ask("begin at a button", () => $"{g.BeginEdit(false)} {g.IsCurrentCellInEditMode}", "False False");
        g.Columns.Add(new F.DataGridViewImageColumn { Name = "i" });
        // Windows shows a red cross where there is no picture. Here the cell stays empty.
        Quiet();
        Ask("a picture", () => $"{g[5, 0].Value ?? "null"} / {g[5, 0].FormattedValue ?? "null"} / {g[5, 0].FormattedValueType} / {g[5, 0].ValueType}", "null / null / System.Drawing.Image / System.Drawing.Image");
        g.Columns.Add(new F.DataGridViewLinkColumn { Name = "l" });
        g[6, 0].Value = "there";
        Quiet();
        Ask("a link", () => $"{g[6, 0].FormattedValue} {((F.DataGridViewLinkCell)g[6, 0]).LinkBehavior} {((F.DataGridViewLinkCell)g[6, 0]).TrackVisitedState}", "there SystemDefault True");
        (g[0, 0].Style.Format, g[0, 0].Style.FormatProvider, g[0, 0].Value) = ("N2", CultureInfo.InvariantCulture, 1234.5);
        Ask("a format", () => g[0, 0].FormattedValue, "1,234.50", "changed 0/0 to 1234.5");
        (g[0, 0].Style.NullValue, g[0, 0].Value) = ("none", null);
        Ask("no value", () => g[0, 0].FormattedValue, "none", "changed 0/0 to null");
        g.CellFormatting += (_, e) => { if (e.ColumnIndex == 1) (e.Value, e.FormattingApplied) = ($"<{e.Value}>", true); if (e.ColumnIndex == 2) e.Value = $"({e.Value})"; };
        Ask("by the app", () => $"{g[1, 0].FormattedValue} {g[2, 0].FormattedValue}", "<2> (3)");
    });

    [Fact]
    public void RowsAreSorted() => Table(() =>
    {
        var g = New(true);
        foreach (var v in new[] { "b", "C", "a", null, "10", "9" }) g.Rows.Add(v, "x" + v, "z");
        g.CurrentCell = g[1, 0];
        Quiet();
        string Order() => string.Join(",", g.Rows.Cast<F.DataGridViewRow>().Select(r => r.IsNewRow ? "*" : r.Cells[0].Value ?? "null"));
        static string Moves(int from, int to, string text) => $"leave {from}/1; row leave {from}; validating '{text}'; validated; row validating {from}; row validated {from}; current null; row enter {to}; current {to}/1; enter {to}/1; sorted";
        Ask("sort up", () => { g.Sort(g.Columns[0], ListSortDirection.Ascending); return $"{Order()}, current {At(g.CurrentCell)} {g.CurrentCell!.Value}, {g.SortedColumn!.Name} {g.SortOrder} {g.Columns[0].HeaderCell.SortGlyphDirection}"; },
            "null,10,9,a,b,C,*, current 4/1 xb, a Ascending Ascending", Moves(0, 4, "xb"));
        Ask("sort down", () => { g.Sort(g.Columns[0], ListSortDirection.Descending); return $"{Order()}, {g.SortOrder}"; }, "C,b,a,9,10,null,*, Descending", Moves(4, 1, "xb"));
        Ask("sort another", () => { g.Sort(g.Columns[1], ListSortDirection.Ascending); return $"{g.SortedColumn!.Name}, first {g.Columns[0].HeaderCell.SortGlyphDirection}"; }, "b, first None", Moves(1, 4, "xb"));
        Ask("add after sorting", () => { g.Rows.Add("aa", "xaa", "z"); return $"{Order()}, {g.SortOrder}, {g.SortedColumn?.Name ?? "null"}"; }, "null,10,9,a,b,C,aa,*, Ascending, b", "added 6+1");
        Ask("sort with a comparer", () => { g.Sort(new Back()); return $"{Order()}, {g.SortOrder}, {g.SortedColumn?.Name ?? "null"}"; }, "b,aa,a,C,9,10,null,*, None, null", Moves(4, 0, "xb"));
        var asked = 0;
        g.SortCompare += (_, e) => { asked++; (e.SortResult, e.Handled) = (0, true); };
        // The app says that all are equal. Windows mixes them then, here they stay as they are.
        Ask("sort by the app", () => { g.Sort(g.Columns[0], ListSortDirection.Ascending); return $"{Order()}, asked {asked > 0}"; }, "b,aa,a,C,9,10,null,*, asked True", Moves(0, 0, "xb"));
    });
    private sealed class Back : System.Collections.IComparer
    {
        private static string Of(object? row) => ((F.DataGridViewRow)row!).Cells[0].Value as string ?? "";
        public int Compare(object? x, object? y) => -string.CompareOrdinal(Of(x), Of(y));
    }

    private static string Chosen(F.DataGridView g) =>
        $"cells {string.Join(" ", g.SelectedCells.Cast<F.DataGridViewCell>().Select(At))}, rows {string.Join(" ", g.SelectedRows.Cast<F.DataGridViewRow>().Select(r => r.Index))}, columns {string.Join(" ", g.SelectedColumns.Cast<F.DataGridViewColumn>().Select(c => c.Index))}";

    [Theory]
    [InlineData(F.DataGridViewSelectionMode.CellSelect)]
    [InlineData(F.DataGridViewSelectionMode.RowHeaderSelect)]
    [InlineData(F.DataGridViewSelectionMode.FullRowSelect)]
    public void CellsAndRowsAreChosen(F.DataGridViewSelectionMode mode) => Table(() =>
    {
        var g = New(false, 2);
        g.SelectionMode = mode;
        for (var i = 0; i < 4; i++) g.Rows.Add("r" + i, i);
        Quiet();
        var (byCells, byRows) = (mode == F.DataGridViewSelectionMode.CellSelect, mode == F.DataGridViewSelectionMode.FullRowSelect);
        string One(string cells, string heads, string rows) => byCells ? cells : byRows ? rows : heads;
        Ask("at first", () => $"{Chosen(g)}, current {At(g.CurrentCell)}", One("cells 0/0, rows , columns , current 0/0", "cells 0/0, rows , columns , current 0/0", "cells 0/0 0/1, rows 0, columns , current 0/0"));
        Ask("a row", () => { g.Rows[2].Selected = true; return $"{Chosen(g)}, current {At(g.CurrentCell)}, row {g.Rows[2].Selected}, cell {g[0, 2].Selected}"; },
            One("cells 0/0, rows , columns , current 0/0, row False, cell False", "cells 2/0 2/1 0/0, rows 2, columns , current 0/0, row True, cell True", "cells 2/0 2/1 0/0 0/1, rows 2 0, columns , current 0/0, row True, cell True"),
            One("", "selection 3,1", "selection 4,2"));
        Ask("another", () => { g.Rows[1].Selected = true; return Chosen(g); }, One("cells 0/0, rows , columns ", "cells 1/0 1/1 2/0 2/1 0/0, rows 1 2, columns ", "cells 1/0 1/1 2/0 2/1 0/0 0/1, rows 1 2 0, columns "), One("", "selection 5,2", "selection 6,3"));
        Ask("a cell", () => { g[1, 3].Selected = true; return Chosen(g); },
            One("cells 3/1 0/0, rows , columns ", "cells 1/0 1/1 2/0 2/1 3/1 0/0, rows 1 2, columns ", "cells 3/0 3/1 1/0 1/1 2/0 2/1 0/0 0/1, rows 3 1 2 0, columns "), One("selection 2,0", "selection 6,2", "selection 8,4"));
        Ask("a cell off", () => { g[1, 1].Selected = false; return Chosen(g); },
            One("cells 3/1 0/0, rows , columns ", "cells 2/0 2/1 1/0 3/1 0/0, rows 2, columns ", "cells 3/0 3/1 2/0 2/1 0/0 0/1, rows 3 2 0, columns "), One("", "selection 5,1", "selection 6,3"));
        Ask("none", () => { g.ClearSelection(); return $"{Chosen(g)}, current {At(g.CurrentCell)}"; }, "cells , rows , columns , current 0/0", "selection 0,0");
        Ask("all", () => { g.SelectAll(); return $"{Chosen(g)}, all {g.AreAllCellsSelected(true)}"; },
            One("cells 3/1 3/0 2/1 2/0 1/1 1/0 0/1 0/0, rows , columns , all True", "cells 3/0 3/1 2/0 2/1 1/0 1/1 0/0 0/1, rows 3 2 1 0, columns , all True", "cells 3/0 3/1 2/0 2/1 1/0 1/1 0/0 0/1, rows 3 2 1 0, columns , all True"),
            One("selection 8,0", "selection 8,4", "selection 8,4"));
        g.MultiSelect = false;
        Quiet();
        Ask("only one", () => { g.Rows[0].Selected = true; g.Rows[1].Selected = true; return Chosen(g); }, One("cells , rows , columns ", "cells 1/0 1/1, rows 1, columns ", "cells 1/0 1/1, rows 1, columns "),
            One("", "selection 2,1; selection 2,1", "selection 2,1; selection 2,1"));
        Ask("go", () => { g.CurrentCell = g[1, 3]; return Chosen(g); }, One("cells 3/1, rows , columns ", "cells 3/1, rows , columns ", "cells 3/0 3/1, rows 3, columns "),
            $"leave 0/0; row leave 0; validating 'r0'; validated; row validating 0; row validated 0; {One("selection 1,0", "selection 1,0", "selection 2,1")}; row enter 3; current 3/1; enter 3/1");
        Ask("a column", () => { g.Columns[1].Selected = true; return Chosen(g); }, One("cells 3/1, rows , columns ", "cells 3/1, rows , columns ", "cells 3/0 3/1, rows 3, columns "));
        Ask("select columns while they can be sorted", () => g.SelectionMode = F.DataGridViewSelectionMode.FullColumnSelect,
            "InvalidOperationException: DataGridView control's SelectionMode cannot be set to FullColumnSelect while it has a column with SortMode set to DataGridViewColumnSortMode.Automatic.");
    });

    [Fact]
    public void ColumnsAndRowsHaveSizesAndStyles() => Table(() =>
    {
        var g = New(false);
        g.Rows.Add("1", "a longer text that needs room", "3");
        Quiet();
        string Widths() => string.Join(" ", g.Columns.Cast<F.DataGridViewColumn>().Select(c => c.Width));
        // Windows gives the last dot to the one in the middle.
        Ask("fill", () => { g.AutoSizeColumnsMode = F.DataGridViewAutoSizeColumnsMode.Fill; return $"{Widths()} {g.Columns[0].InheritedAutoSizeMode}"; }, "152 152 152 Fill", "width a 152; width b 152; width c 152");
        Ask("fill weights", () => { g.Columns[1].FillWeight = 200; return Widths(); }, "114 228 114", "width a 114; width b 228; width c 114");
        Ask("one fixed", () => { (g.Columns[0].AutoSizeMode, g.Columns[0].Width) = (F.DataGridViewAutoSizeColumnMode.None, 50); return Widths(); }, "50 271 136", "width a 50; width b 271; width c 136");
        g.AutoSizeColumnsMode = F.DataGridViewAutoSizeColumnsMode.None;
        Quiet();
        Ask("fitted", () => { g.AutoResizeColumns(); var s = string.Join(" ", g.Columns.Cast<F.DataGridViewColumn>().Select(c => c.Width > 100 ? "wide" : c.Width < 60 ? "narrow" : "as before")); Quiet(); return s; }, "narrow wide narrow");
        Ask("width below the least", () => { g.Columns[0].Width = 2; return g.Columns[0].Width; }, "5", "width a 5");
        Ask("row height below the least", () => { g.Rows[0].Height = 1; return g.Rows[0].Height; }, "3");
        Ask("row height", () => { g.Rows[0].Height = 40; return $"{g.Rows[0].Height} {g.GetRowDisplayRectangle(0, false).Height}"; }, "40 40");
        Ask("template", () => { (g.RowTemplate.Height, g.RowTemplate.DefaultCellStyle.BackColor) = (30, Color.Yellow); var r = g.Rows[g.Rows.Add("n")]; return $"{r.Height} {r.DefaultCellStyle.BackColor} {r.Cells.Count} {r.Cells[2].Value ?? "null"}"; },
            "30 Color [Yellow] 3 null", "added 1+1");
        g.DefaultCellStyle.BackColor = Color.Red;
        g.RowsDefaultCellStyle.BackColor = Color.Green;
        g.AlternatingRowsDefaultCellStyle.BackColor = Color.Blue;
        g.Columns[0].DefaultCellStyle.BackColor = Color.Pink;
        string Back(F.DataGridViewCellStyle? s) => s!.BackColor.Name;
        Ask("styles", () => $"{Back(g[0, 0].InheritedStyle)} {Back(g[1, 0].InheritedStyle)} {Back(g[0, 1].InheritedStyle)}, column {Back(g.Columns[0].InheritedStyle)}, row {Back(g.Rows[1].InheritedStyle)}", "Green Green Yellow, column Pink, row Yellow");
        Ask("styles of its own", () => { g[0, 0].Style.BackColor = Color.White; g.Rows[0].DefaultCellStyle.BackColor = Color.Gray; return $"{Back(g[0, 0].InheritedStyle)} {Back(g[1, 0].InheritedStyle)}"; }, "White Gray");
        // The cells have these colours on the screen, if they are not chosen.
        g.ClearSelection();
        Settle();
        var cells = Below(Application.Current.Windows.Cast<Window>().Last(w => w.IsVisible)).OfType<DataGridCell>().ToList();
        Assert.Equal(["#FFFFFFFF", "#FF808080", "#FF808080", "#FFFFFF00"], cells.Take(4).Select(c => c.Background.ToString(CultureInfo.InvariantCulture)));
    });

    [Fact]
    public void ColumnsComeAndGo() => Table(() =>
    {
        var g = New(false);
        g.Rows.Add("1", "2", "3");
        g.ColumnDisplayIndexChanged += (_, e) => Tell($"place {e.Column.Name} {e.Column.DisplayIndex}");
        Quiet();
        string Places() => string.Join(" ", g.Columns.Cast<F.DataGridViewColumn>().Select(c => c.Name + c.DisplayIndex));
        const string Leaves = "leave 0/0; row leave 0; validating '1'; validated; row validating 0; row validated 0; current null", Enters = "row enter 0; current 0/0; enter 0/0";
        Ask("move a column", () => { g.Columns[0].DisplayIndex = 2; return Places(); }, "a2 b0 c1", "place a 2; place b 0; place c 1");
        Ask("insert a column", () => { g.Columns.Insert(1, new F.DataGridViewTextBoxColumn { Name = "n" }); return $"{Places()}, cells {g.Rows[0].Cells.Count}, value {g[1, 0].Value ?? "null"} {g["b", 0].Value}"; },
            "a3 n1 b0 c2, cells 4, value null 2", $"{Leaves}; place a 3; place c 2; {Enters}");
        Ask("remove a column", () => { g.Columns.Remove("b"); return $"{Places()}, {g["c", 0].Value}"; }, "a2 n0 c1, 3", $"{Leaves}; place a 2; place n 0; place c 1; {Enters}");
        Ask("the same name twice", () => { g.Columns.Add("a", "again"); return Places(); }, "a2 n0 c1 a3");
        Ask("the same column twice", () => { g.Columns.Add(g.Columns[0]); return Places(); }, "InvalidOperationException: Provided column already belongs to the DataGridView control.");
        Ask("clear", () => { g.Columns.Clear(); return $"{g.Rows.Count} rows, current {At(g.CurrentCell)}"; }, "0 rows, current null", $"selection 0,0; {Leaves}; removed 0+1");
        Ask("frozen", () => { g.Columns.Add("x", "X"); g.Columns.Add("y", "Y"); g.Columns[1].Frozen = true; return g.Columns[0].Frozen; }, "True");
    });

    private static string All(F.DataGridView g) => $"{string.Join(",", g.Rows.Cast<F.DataGridViewRow>().Select(r => r.IsNewRow ? "*" : r.Cells[0].Value ?? "null"))} current {At(g.CurrentCell)} chosen {g.SelectedCells.Count}";
    private const string Goes = "row leave {0}; validating '{1}'; validated; row validating {0}; row validated {0}";
    private static string Left(int row, int column, string text) => $"leave {row}/{column}; {string.Format(CultureInfo.InvariantCulture, Goes, row, text)}";
    private static string Entered(int row, int column) => $"row enter {row}; current {row}/{column}; enter {row}/{column}";

    [Fact]
    public void TheCurrentCellGoesWithItsRow() => Table(() =>
    {
        var g = New(true);
        Ask("only the new row", () => All(g), "* current null chosen 0");
        Ask("a row added", () => { g.Rows.Add("1", "2", "3"); return All(g); }, "1,* current 0/0 chosen 1", $"added 0+1; {Entered(0, 0)}; selection 1,0");
        Ask("a second row", () => { g.Rows.Add("4", "5", "6"); return All(g); }, "1,4,* current 0/0 chosen 1", "added 1+1");
        Ask("a row in front", () => { g.Rows.Insert(0, "0", "0", "0"); return All(g); }, "0,1,4,* current 1/0 chosen 1", $"{Left(0, 0, "1")}; current null; added 0+1; {Entered(1, 0)}");
        Ask("to the new row", () => { g.CurrentCell = g[0, 3]; return All(g); }, "0,1,4,* current 3/0 chosen 1", $"{Left(1, 0, "1")}; selection 1,0; defaults 3; {Entered(3, 0)}");
        Ask("a row added while there", () => { g.Rows.Add("7", "8", "9"); return All(g); }, "0,1,4,7,* current 4/0 chosen 1", $"{Left(3, 0, "")}; current null; added 3+1; defaults 4; {Entered(4, 0)}");
        Ask("no new row while there", () => { g.AllowUserToAddRows = false; return All(g); }, "0,1,4,7 current 3/0 chosen 1", $"current null; removed 4+1; {Entered(3, 0)}; selection 1,0");
        Ask("a new row again", () => { g.AllowUserToAddRows = true; return All(g); }, "0,1,4,7,* current 3/0 chosen 1", "added 4+1");
        Ask("three empty rows", () => { g.Rows.Add(3); return All(g); }, "0,1,4,7,null,null,null,* current 3/0 chosen 1", "added 4+3");
        Ask("a range", () => { F.DataGridViewRow a = new(), b = new(); a.CreateCells(g, "a"); b.CreateCells(g, "b"); g.Rows.AddRange(a, b); return All(g); }, "0,1,4,7,null,null,null,a,b,* current 3/0 chosen 1", "added 7+2");
        Ask("current cell away", () => { g.CurrentCell = null; return All(g); }, "0,1,4,7,null,null,null,a,b,* current null chosen 0", $"selection 0,0; {Left(3, 0, "7")}; current null");
        Ask("a row more", () => { g.Rows.Add("c"); return All(g); }, "0,1,4,7,null,null,null,a,b,c,* current 0/0 chosen 1", $"added 9+1; {Entered(0, 0)}; selection 1,0");
        Ask("hide the first column", () => { g.Columns[0].Visible = false; return All(g); }, "0,1,4,7,null,null,null,a,b,c,* current null chosen 1", $"{Left(0, 0, "0")}; current null");
        Ask("show it again", () => { g.Columns[0].Visible = true; return All(g); }, "0,1,4,7,null,null,null,a,b,c,* current null chosen 1");

        g = New(true, 1);
        for (var i = 0; i < 6; i++) g.Rows.Add("r" + i);
        g.CurrentCell = g[0, 2];
        Quiet();
        Ask("remove the current one with rows after it", () => { g.Rows.RemoveAt(2); return All(g); }, "r0,r1,r3,r4,r5,* current 2/0 chosen 1", $"current null; removed 2+1; {Entered(2, 0)}; selection 1,0");
        g.CurrentCell = g[0, 4];
        Quiet();
        Ask("remove the current one before the new row", () => { g.Rows.RemoveAt(4); return All(g); }, "r0,r1,r3,r4,* current 3/0 chosen 1", $"current null; removed 4+1; {Entered(3, 0)}; selection 1,0");
        Ask("RowCount = 3", () => { g.RowCount = 3; return All(g); }, "r0,r1,* current 1/0 chosen 1", $"current null; removed 3+1; {Entered(2, 0)}; selection 1,0; current null; removed 2+1; {Entered(1, 0)}; selection 1,0");
        Ask("RowCount = 1", () => { g.RowCount = 1; return All(g); }, "* current 0/0 chosen 1", $"current null; removed 1+1; {Entered(0, 0)}; selection 1,0; current null; removed 0+1; defaults 0; {Entered(0, 0)}; selection 1,0");
        Ask("clear an empty one", () => { g.Rows.Clear(); return All(g); }, "* current null chosen 0", $"selection 0,0; {Left(0, 0, "")}; current null; removed 0+1; added 0+1");

        g = New(false);
        for (var i = 0; i < 4; i++) g.Rows.Add("r" + i);
        g.CurrentCell = g[0, 2];
        Quiet();
        Ask("RowCount = 1 without a new row", () => { g.RowCount = 1; return All(g); }, "r0 current 0/0 chosen 1", $"removed 3+1; current null; removed 2+1; {Entered(1, 0)}; selection 1,0; current null; removed 1+1; {Entered(0, 0)}; selection 1,0");
        Ask("the only row", () => { g.Rows.RemoveAt(0); return All(g); }, " current null chosen 0", "current null; removed 0+1; selection 0,0");
        for (var i = 0; i < 4; i++) g.Rows.Add("r" + i);
        Quiet();
        Ask("RowCount = 0", () => { g.RowCount = 0; return All(g); }, " current null chosen 0", $"selection 0,0; {Left(0, 0, "r0")}; current null; removed 0+4");
        for (var i = 0; i < 4; i++) g.Rows.Add("r" + i);
        g.SelectAll();
        Quiet();
        Ask("remove a chosen row", () => { g.Rows.RemoveAt(3); return All(g); }, "r0,r1,r2 current 0/0 chosen 9", "removed 3+1; selection 9,3");
        Ask("remove the first, chosen", () => { g.Rows.RemoveAt(0); return All(g); }, "r1,r2 current 0/0 chosen 6", $"current null; removed 0+1; {Entered(0, 0)}; selection 6,2");
        g.ClearSelection();
        g.Rows[1].Selected = true;
        Quiet();
        Ask("remove the only chosen one", () => { g.Rows.RemoveAt(1); return All(g); }, "r1 current 0/0 chosen 0", "removed 1+1; selection 0,0");
        Ask("RowCount = -1", () => g.RowCount = -1, "ArgumentOutOfRangeException: Value of '-1' is not valid for 'RowCount'. 'RowCount' must be greater than or equal to 0.");
    });

    [Fact]
    public void TheCurrentCellGoesWithItsColumn() => Table(() =>
    {
        void Hear(F.DataGridView g)
        {
            g.ColumnAdded += (_, e) => Tell($"column {e.Column.Name} added");
            g.ColumnRemoved += (_, e) => Tell($"column {e.Column.Name} removed");
            g.ColumnDisplayIndexChanged += (_, e) => Tell($"place {e.Column.Name} {e.Column.DisplayIndex}");
        }
        var g = New(true);
        g.Rows.Add("1", "2", "3");
        g.CurrentCell = g[1, 0];
        Hear(g);
        Quiet();
        Ask("insert a column before the current cell", () => { g.Columns.Insert(0, new F.DataGridViewTextBoxColumn { Name = "n" }); return All(g); }, "null,* current 0/2 chosen 1", $"{Left(0, 1, "2")}; current null; place a 1; place b 2; place c 3; column n added; {Entered(0, 2)}");
        Ask("insert a column after it", () => { g.Columns.Insert(3, new F.DataGridViewTextBoxColumn { Name = "m" }); return All(g); }, "null,* current 0/2 chosen 1", $"{Left(0, 2, "2")}; current null; place c 4; column m added; {Entered(0, 2)}");
        Ask("remove a column after it", () => { g.Columns.Remove("m"); return All(g); }, "null,* current 0/2 chosen 1", $"{Left(0, 2, "2")}; current null; place c 3; column m removed; {Entered(0, 2)}");
        Ask("remove a column before it", () => { g.Columns.Remove("n"); return All(g); }, "1,* current 0/1 chosen 1", $"{Left(0, 2, "2")}; current null; place a 0; place b 1; place c 2; column n removed; {Entered(0, 1)}");
        Ask("remove its own column", () => { g.Columns.Remove("b"); return All(g); }, "1,* current 0/1 chosen 1", $"current null; place c 1; column b removed; {Entered(0, 1)}; selection 1,0");
        Ask("remove its own column, the last", () => { g.Columns.Remove("c"); return All(g); }, "1,* current 0/0 chosen 1", $"current null; column c removed; {Entered(0, 0)}; selection 1,0");
        Ask("a column of another table", () => { var o = New(true); _told.Clear(); g.Columns.Add(o.Columns[0]); return All(g); }, "InvalidOperationException: Provided column already belongs to the DataGridView control.");
        Ask("a column without cells", () => { g.Columns.Add(new F.DataGridViewColumn()); return All(g); }, "InvalidOperationException: Column cannot be added because its CellType property is null.");
        Ask("clear the columns", () => { g.Columns.Clear(); return All(g); }, " current null chosen 0", $"selection 0,0; {Left(0, 0, "1")}; current null; removed 0+2; column a removed");

        g = New(false);
        g.Rows.Add("1", "2", "3");
        g.Rows.Add("4", "5", "6");
        g.CurrentCell = g[1, 1];
        Hear(g);
        Quiet();
        Ask("hide the column of the current cell", () => { g.Columns[1].Visible = false; return All(g); }, "1,4 current null chosen 1", $"{Left(1, 1, "5")}; current null");
        Ask("clear the columns, no new row", () => { g.Columns.Clear(); return All(g); }, " current null chosen 0", "selection 0,0; removed 0+2; column a removed; column b removed; column c removed");
    });

    [Fact]
    public void WhatIsChosenIsCopied() => Table(() =>
    {
        var g = New(false);
        g.Rows.Add("1", "2", "3");
        g.Rows.Add("4", "5", "6");
        string? Copied() => (g.GetClipboardContent()?.GetData(F.DataFormats.UnicodeText) as string)?.Replace("\t", "<t>", StringComparison.Ordinal).Replace("\r\n", "<n>", StringComparison.Ordinal);
        void Choose(params F.DataGridViewCell[] cells) { g.ClearSelection(); foreach (var c in cells) c.Selected = true; }
        g.SelectAll();
        Quiet();
        Ask("copied", Copied, "<t>1<t>2<t>3<n><t>4<t>5<t>6");
        Choose(g[1, 0], g[2, 1]);
        Quiet();
        Ask("copied apart", Copied, "2<t><n><t>6");
        g.ClearSelection();
        g.Rows[0].Selected = true;
        Quiet();
        Ask("copied row", Copied, "<t>1<t>2<t>3");
        g.ClearSelection();
        Quiet();
        Ask("copied nothing", Copied, "null");
        Ask("where", () => $"{g.HitTest(5, 5)} {g.HitTest(50, 5).Type} {g.HitTest(50, 35).Type} {g.HitTest(5, 35).Type} {g.HitTest(490, 290).Type}", "{ Type:TopLeftHeader, Column:-1, Row:-1 } ColumnHeader Cell RowHeader None");
    });
}
