using System.Windows.Forms.Integration;
using F = System.Windows.Forms;

namespace SixSeven.Toolkits.Tests;

public partial class FormsTable
{
    private const int F2 = 0x71, Escape = 27, Tab = 9, Right = 39, Down = 40, End = 35, Home = 36, Space = 32, Delete = 46;
    private WindowsFormsHost _host = null!;

    /// <summary>A table with a cell of each kind, and all that it tells when somebody uses it.</summary>
    private F.DataGridView Used(bool canAdd)
    {
        var g = new F.DataGridView { AllowUserToAddRows = canAdd, Dock = F.DockStyle.Fill };
        g.Columns.Add("a", "A");
        g.Columns.Add("b", "B");
        g.Columns.Add(new F.DataGridViewButtonColumn { Name = "p", HeaderText = "P" });
        g.Columns.Add(new F.DataGridViewCheckBoxColumn { Name = "k", HeaderText = "K" });
        var c = new F.DataGridViewComboBoxColumn { Name = "c", HeaderText = "C" };
        c.Items.AddRange("x", "y");
        g.Columns.Add(c);
        for (var i = 0; i < 4; i++) g.Rows.Add("text " + i, 9 - i, "press", false, "x");
        Show("Table", new UserControl { Content = _host = new WindowsFormsHost { Child = g }, Width = 700, Height = 300 });
        g.MouseDown += (_, _) => Tell("mouse down");
        g.MouseUp += (_, _) => Tell("mouse up");
        g.Click += (_, _) => Tell("click");
        g.MouseClick += (_, _) => Tell("mouse click");
        g.DoubleClick += (_, _) => Tell("double click");
        g.MouseDoubleClick += (_, _) => Tell("mouse double click");
        g.CellMouseDown += (_, e) => Tell($"cell mouse down {e.RowIndex}/{e.ColumnIndex} at {e.X},{e.Y}");
        g.CellMouseUp += (_, e) => Tell($"cell mouse up {e.RowIndex}/{e.ColumnIndex}");
        g.CellMouseClick += (_, e) => Tell($"cell mouse click {e.RowIndex}/{e.ColumnIndex}");
        g.CellMouseDoubleClick += (_, _) => Tell("cell mouse double click");
        g.CellDoubleClick += (_, _) => Tell("cell double click");
        g.CellContentDoubleClick += (_, _) => Tell("content double click");
        g.CellClick += (_, e) => Tell($"cell click {e.RowIndex}/{e.ColumnIndex}");
        g.CellContentClick += (_, e) => Tell($"content click {e.RowIndex}/{e.ColumnIndex}" + (e.RowIndex < 0 || e.ColumnIndex < 0 ? "" : $" value {g[e.ColumnIndex, e.RowIndex].Value} edited {g[e.ColumnIndex, e.RowIndex].EditedFormattedValue}"));
        g.ColumnHeaderMouseClick += (_, e) => Tell($"heading click {e.ColumnIndex}");
        g.RowHeaderMouseClick += (_, e) => Tell($"row heading click {e.RowIndex}");
        g.CurrentCellChanged += (_, _) => Tell($"current {At(g.CurrentCell)}");
        g.SelectionChanged += (_, _) => Tell($"selection {g.SelectedCells.Count},{g.SelectedRows.Count} while current {At(g.CurrentCell)}");
        g.RowEnter += (_, e) => Tell($"row enter {e.RowIndex} while current {At(g.CurrentCell)}");
        g.CellEnter += (_, e) => Tell($"enter {e.RowIndex}/{e.ColumnIndex}");
        g.CellBeginEdit += (_, e) => Tell($"begin {e.RowIndex}/{e.ColumnIndex}");
        g.CellEndEdit += (_, e) => Tell($"end {e.RowIndex}/{e.ColumnIndex}");
        g.CellValueChanged += (_, e) => Tell($"changed {e.RowIndex}/{e.ColumnIndex} to {g[e.ColumnIndex, e.RowIndex].Value}");
        g.CurrentCellDirtyStateChanged += (_, _) => Tell($"dirty {g.IsCurrentCellDirty}");
        g.EditingControlShowing += (_, _) => Tell("showing");
        g.UserDeletingRow += (_, e) => Tell($"deleting {e.Row!.Index}");
        g.UserDeletedRow += (_, e) => Tell($"deleted {e.Row!.Index}");
        g.RowsRemoved += (_, e) => Tell($"removed {e.RowIndex}+{e.RowCount}");
        g.Sorted += (_, _) => Tell("sorted");
        g.KeyDown += (_, _) => Tell("key down");
        g.KeyUp += (_, _) => Tell("key up");
        Quiet();
        return g;
    }
    /// <summary>Clicks at a place of a cell or a heading, seen from its corner.</summary>
    private void Hit(F.DataGridView g, int column, int row, int x = 8, int y = 11, int times = 1, int button = 0)
    {
        var r = g.GetCellDisplayRectangle(column, row, false);
        Pause();
        ClickAt(_host.PointToScreen(new(r.X + x, r.Y + y)), times, button);
    }
    private static string State(F.DataGridView g) => $"current {At(g.CurrentCell)}, editing {g.IsCurrentCellInEditMode}";

    private const string Clicked = "click; cell click {0}; mouse click; cell mouse click {0}; ";
    private static string To(string cell, string was, int at = 8, bool isOtherRow = false, string selection = "1,0") =>
        $"mouse down; cell mouse down {cell} at {at},11; {(isOtherRow ? $"row enter {cell.Split('/')[0]} while current {was}; " : "")}current {cell}; enter {cell}; selection {selection} while current {cell}";
    private static string Click(string cell, string content = "", string begins = "") =>
        $"click; cell click {cell}; mouse click; {begins}cell mouse click {cell}; {(content == "" ? "" : $"content click {cell}{content}; ")}cell mouse up {cell}; mouse up";

    [Fact]
    public void ItHearsTheMouse() => Table(() =>
    {
        var g = Used(false);
        Ask("click at a text", () => { Hit(g, 0, 1); return State(g); }, "current 1/0, editing False", $"{To("1/0", "0/0", isOtherRow: true)}; {Click("1/0", " value text 1 edited text 1")}");
        Ask("click beside the text", () => { Hit(g, 0, 1, 93); return State(g); }, "current 1/0, editing True", $"mouse down; cell mouse down 1/0 at 93,11; {Click("1/0", begins: "begin 1/0; showing; ")}");
        // The control in which the text is written hears it now.
        Ask("click again", () => { Hit(g, 0, 1); return State(g); }, "current 1/0, editing True");
        Ask("another cell", () => { Hit(g, 1, 0); return State(g); }, "current 0/1, editing False",
            $"mouse down; cell mouse down 0/1 at 8,11; end 1/0; row enter 0 while current 1/0; current 0/1; enter 0/1; selection 1,0 while current 0/1; {Click("0/1", " value 9 edited 9")}");
        Ask("a button", () => { Hit(g, 2, 0, 48); return State(g); }, "current 0/2, editing False", $"{To("0/2", "0/1", 48)}; {Click("0/2", " value press edited press")}");
        Ask("the button again", () => { Hit(g, 2, 0, 48); return State(g); }, "current 0/2, editing False", $"mouse down; cell mouse down 0/2 at 48,11; {Click("0/2", " value press edited press")}");
        Ask("a combo box beside its arrow", () => { Hit(g, 4, 0); return State(g); }, "current 0/4, editing False", $"{To("0/4", "0/2")}; {Click("0/4", " value x edited x")}");
        Ask("the combo box again", () => { Hit(g, 4, 0); return State(g); }, "current 0/4, editing True", $"mouse down; cell mouse down 0/4 at 8,11; {Click("0/4", " value x edited x", "begin 0/4; showing; ")}");
        g.EndEdit();
        g.CurrentCell = g[0, 0];
        Quiet();
        // Here the values are 9, 8, 7, 6 at first.
        Ask("a heading", () => { Hit(g, 1, -1, y: 9); return $"{State(g)}, {g.SortOrder}, first {g[1, 0].Value}"; }, "current 3/0, editing False, Ascending, first 6",
            "mouse down; cell mouse down -1/1 at 8,9; click; cell click -1/1; mouse click; cell mouse click -1/1; current null; row enter 3 while current null; current 3/0; enter 3/0; sorted; heading click 1; content click -1/1; cell mouse up -1/1; mouse up");
        Ask("the heading again", () => { Hit(g, 1, -1, y: 9); return $"{State(g)}, {g.SortOrder}, first {g[1, 0].Value}"; }, "current 0/0, editing False, Descending, first 9",
            "mouse down; cell mouse down -1/1 at 8,9; click; cell click -1/1; mouse click; cell mouse click -1/1; current null; row enter 0 while current null; current 0/0; enter 0/0; sorted; heading click 1; content click -1/1; cell mouse up -1/1; mouse up");
        Ask("the heading of buttons", () => { Hit(g, 2, -1, 80, 9); return $"{State(g)}, {g.SortedColumn!.Name}"; }, "current 0/0, editing False, b",
            "mouse down; cell mouse down -1/2 at 80,9; click; cell click -1/2; mouse click; cell mouse click -1/2; heading click 2; cell mouse up -1/2; mouse up");
        Ask("a row heading", () => { Hit(g, -1, 1); return $"{State(g)}, rows {g.SelectedRows.Count}"; }, "current 1/0, editing False, rows 1",
            "mouse down; cell mouse down 1/-1 at 8,11; row enter 1 while current 0/0; current 1/0; enter 1/0; selection 5,1 while current 1/0; click; cell click 1/-1; mouse click; cell mouse click 1/-1; row heading click 1; cell mouse up 1/-1; mouse up");
        Ask("the corner", () => { Hit(g, -1, -1, 9, 9); return $"{State(g)}, rows {g.SelectedRows.Count}"; }, "current 1/0, editing False, rows 4",
            "mouse down; cell mouse down -1/-1 at 9,9; selection 20,4 while current 1/0; click; cell click -1/-1; mouse click; cell mouse click -1/-1; cell mouse up -1/-1; mouse up");
        Ask("the right button", () => { Hit(g, 0, 3, button: 1); return State(g); }, "current 1/0, editing False", "mouse down; cell mouse down 3/0 at 8,11; click; mouse click; cell mouse click 3/0; cell mouse up 3/0; mouse up");
        Ask("beside everything", () => { ClickAt(_host.PointToScreen(new(690, 290))); return State(g); }, "current 1/0, editing False", "mouse down; click; mouse click; mouse up");
        Ask("twice", () => { Hit(g, 0, 0, times: 2); return State(g); }, "current 0/0, editing False", $"{To("0/0", "1/0", isOtherRow: true)}; {Click("0/0", " value text 0 edited text 0")}; " +
            "mouse down; cell mouse down 0/0 at 8,11; double click; cell double click; mouse double click; cell mouse double click; content double click; cell mouse up 0/0; mouse up");
    });

    [Fact]
    public void AClickMarksACheckBox() => Table(() =>
    {
        var g = Used(false);
        Ask("a check box", () => { Hit(g, 3, 0, 49); return $"{State(g)}, value {g[3, 0].Value}"; }, "current 0/3, editing True, value False",
            $"{To("0/3", "0/0", 49)}; click; cell click 0/3; mouse click; cell mouse click 0/3; begin 0/3; dirty True; content click 0/3 value False edited True; cell mouse up 0/3; mouse up");
        Ask("the check box again", () => { Hit(g, 3, 0, 49); return $"{State(g)}, value {g[3, 0].Value}"; }, "current 0/3, editing True, value False",
            $"mouse down; cell mouse down 0/3 at 49,11; {Click("0/3", " value False edited False")}");
        Ask("beside it", () => { Hit(g, 3, 0); return $"{State(g)}, value {g[3, 0].Value}"; }, "current 0/3, editing True, value False", $"mouse down; cell mouse down 0/3 at 8,11; {Click("0/3")}");
        // Somebody clicks quickly: that counts too.
        Ask("twice", () => { Hit(g, 3, 0, 49, times: 2); return $"{State(g)}, value {g[3, 0].Value}, edited {g[3, 0].EditedFormattedValue}"; }, "current 0/3, editing True, value False, edited False",
            $"mouse down; cell mouse down 0/3 at 49,11; {Click("0/3", " value False edited True")}; mouse down; cell mouse down 0/3 at 49,11; double click; cell double click; mouse double click; cell mouse double click; content double click; cell mouse up 0/3; mouse up");
        // Many apps take the value at once, when they hear that it was changed.
        g.CurrentCellDirtyStateChanged += (_, _) => { if (g.IsCurrentCellDirty) g.CommitEdit(F.DataGridViewDataErrorContexts.Commit); };
        g.CurrentCell = g[3, 1];
        Quiet();
        Ask("one that is taken at once", () => { Hit(g, 3, 1, 49); return $"{State(g)}, value {g[3, 1].Value}"; }, "current 1/3, editing True, value True",
            "mouse down; cell mouse down 1/3 at 49,11; click; cell click 1/3; mouse click; cell mouse click 1/3; begin 1/3; dirty True; changed 1/3 to True; dirty False; content click 1/3 value True edited True; cell mouse up 1/3; mouse up");
        g.Columns[3].ReadOnly = true;
        Quiet();
        Ask("a read only one", () => { Hit(g, 3, 2, 49); return $"{State(g)}, value {g[3, 2].Value}"; }, "current 2/3, editing False, value False",
            $"mouse down; cell mouse down 2/3 at 49,11; end 1/3; row enter 2 while current 1/3; current 2/3; enter 2/3; selection 1,0 while current 2/3; {Click("2/3", " value False edited False")}");
    });

    [Fact]
    public void ItHearsTheKeys() => Table(() =>
    {
        var g = Used(false);
        g.Focus();
        Quiet();
        void Key(string what, int key, string answer, string told) => Ask(what, () => { Press(key); return State(g); }, answer, told);
        Key("F2", F2, "current 0/0, editing True", "key down; begin 0/0; showing");
        // The control in which the text is written has the keys now.
        Key("Escape", Escape, "current 0/0, editing False", "end 0/0; key up");
        Key("Enter", Enter, "current 1/0, editing False", "key down; row enter 1 while current 0/0; current 1/0; enter 1/0; selection 1,0 while current 1/0; key up");
        Key("Tab", Tab, "current 1/1, editing False", "key down; selection 1,0 while current 1/0; current 1/1; enter 1/1; key up");
        Key("Right", Right, "current 1/2, editing False", "key down; current 1/2; enter 1/2; selection 1,0 while current 1/2; key up");
        Key("Down", Down, "current 2/2, editing False", "key down; row enter 2 while current 1/2; current 2/2; enter 2/2; selection 1,0 while current 2/2; key up");
        Key("End", End, "current 2/4, editing False", "key down; current 2/4; enter 2/4; selection 1,0 while current 2/4; key up");
        Key("Home", Home, "current 2/0, editing False", "key down; current 2/0; enter 2/0; selection 1,0 while current 2/0; key up");
        g.CurrentCell = g[4, 1];
        Quiet();
        Key("Tab at the end of a row", Tab, "current 2/0, editing False", "key down; selection 1,0 while current 1/4; row enter 2 while current 1/4; current 2/0; enter 2/0; key up");
        g.CurrentCell = g[2, 1];
        Quiet();
        Key("Space at a button", Space, "current 1/2, editing False", "key down; key up; cell click 1/2; content click 1/2 value press edited press");
        Key("Enter at a button", Enter, "current 2/2, editing False", "key down; row enter 2 while current 1/2; current 2/2; enter 2/2; selection 1,0 while current 2/2; key up");
        g.CurrentCell = g[3, 1];
        Quiet();
        Key("Space at a check box", Space, "current 1/3, editing True", "key down; key up; cell click 1/3; begin 1/3; dirty True; content click 1/3 value False edited True");
        g.EndEdit();
        g.CurrentCell = g[0, 0];
        Quiet();
        Ask("Delete with a cell chosen", () => { Press(Delete); return $"{State(g)}, rows {g.Rows.Count}"; }, "current 0/0, editing False, rows 4", "key down; key up");
        g.Rows[2].Selected = true;
        g.Rows[1].Selected = true;
        Quiet();
        Ask("Delete with two rows chosen", () => { Press(Delete); return $"{State(g)}, rows {g.Rows.Count}"; }, "current 0/0, editing False, rows 2",
            "key down; deleting 2; removed 2+1; selection 6,1 while current 0/0; deleted -1; deleting 1; removed 1+1; selection 1,0 while current 0/0; deleted -1; key up");
        // A letter begins to write, and is the first one that is written. When its key comes up, the control has the keys already.
        Ask("a letter", () => { Type("ab"); return $"{State(g)}, control {g.EditingControl!.Text}"; }, "current 0/0, editing True, control ab", "key down; begin 0/0; showing; dirty True");
        Key("Enter takes it", Enter, "current 1/0, editing False", "changed 0/0 to ab; dirty False; end 0/0; row enter 1 while current 0/0; current 1/0; enter 1/0; selection 1,0 while current 1/0; key up");
    });

    [Fact]
    public void TheUserWritesInTheEmptyRow() => Table(() =>
    {
        var g = Used(true);
        g.SelectionMode = F.DataGridViewSelectionMode.FullRowSelect;
        Quiet();
        string Rows() => string.Join(" ", g.SelectedRows.Cast<F.DataGridViewRow>().Select(r => r.Index));
        Ask("full rows, a cell", () => { Hit(g, 1, 1); return $"{State(g)}, rows {Rows()}"; }, "current 1/1, editing False, rows 1", $"{To("1/1", "0/0", isOtherRow: true, selection: "5,1")}; {Click("1/1", " value 8 edited 8")}");
        Ask("full rows, the new row", () => { Hit(g, 1, 4); return $"{State(g)}, rows {Rows()}, of {g.Rows.Count}"; }, "current 4/1, editing False, rows 4, of 5", $"{To("4/1", "1/1", isOtherRow: true, selection: "5,1")}; {Click("4/1")}");
        Ask("full rows, delete the new row", () => { Press(Delete); return $"rows {g.Rows.Count}"; }, "rows 5", "key down; key up");
        Ask("write there", () => { Type("n"); return $"{State(g)}, rows {g.Rows.Count}, value {g[1, 4].Value ?? "null"}"; }, "current 4/1, editing True, rows 6, value null", "key down; begin 4/1; showing; dirty True");
        Ask("the next cell", () => { Press(Tab); return $"{State(g)}, rows {g.Rows.Count}, value {g[1, 4].Value}"; }, "current 4/2, editing False, rows 6, value n", "changed 4/1 to n; dirty False; end 4/1; current 4/2; enter 4/2; key up");
    });
}
