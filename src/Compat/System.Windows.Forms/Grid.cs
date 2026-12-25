using System.Collections;
using System.ComponentModel;
using System.Drawing;

namespace System.Windows.Forms;

using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using SystemColors = System.Drawing.SystemColors;
using Why = DataGridViewDataErrorContexts;

/// <summary>
/// The table of Windows Forms. What is in it and what happens to it is kept here. What is seen of it is a table of WPF (GridFace.cs).
/// Values come from the app only: a table that is bound to a source of data stays empty.
/// </summary>
public partial class DataGridView : Control, ISupportInitialize
{
    public DataGridView()
    {
        Columns = CreateColumnsInstance();
        Rows = CreateRowsInstance();
        TopLeftHeaderCell = new DataGridViewTopLeftHeaderCell();
    }
    protected override Size DefaultSize => new(240, 150);
    protected virtual DataGridViewColumnCollection CreateColumnsInstance() => new(this);
    protected virtual DataGridViewRowCollection CreateRowsInstance() => new(this);
    public DataGridViewColumnCollection Columns { get; }
    public DataGridViewRowCollection Rows { get; }
    /// <summary>The columns as they stand beside each other.</summary>
    internal List<DataGridViewColumn> InOrder { get; } = [];
    void ISupportInitialize.BeginInit() { }
    void ISupportInitialize.EndInit() { }

    private void Set<T>(ref T field, T value, Action<EventArgs>? changed = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Stale();
        changed?.Invoke(EventArgs.Empty);
    }

    // How it is.

    public bool ReadOnly { get; set => Set(ref field, value, OnReadOnlyChanged); }
    public bool MultiSelect { get; set { if (field == value) return; ClearSelection(); Set(ref field, value, OnMultiSelectChanged); } } = true;
    public bool AllowUserToDeleteRows { get; set => Set(ref field, value, OnAllowUserToDeleteRowsChanged); } = true;
    public bool AllowUserToOrderColumns { get; set => Set(ref field, value, OnAllowUserToOrderColumnsChanged); }
    public bool AllowUserToResizeColumns { get; set => Set(ref field, value, OnAllowUserToResizeColumnsChanged); } = true;
    public bool AllowUserToResizeRows { get; set => Set(ref field, value, OnAllowUserToResizeRowsChanged); } = true;
    public bool AutoGenerateColumns { get; set => Set(ref field, value, OnAutoGenerateColumnsChanged); } = true;
    public DataGridViewEditMode EditMode { get; set => Set(ref field, value, OnEditModeChanged); } = DataGridViewEditMode.EditOnKeystrokeOrF2;
    public DataGridViewSelectionMode SelectionMode
    {
        get;
        set
        {
            if (field == value) return;
            if (value is DataGridViewSelectionMode.FullColumnSelect or DataGridViewSelectionMode.ColumnHeaderSelect && Columns.All.Exists(c => c.SortMode == DataGridViewColumnSortMode.Automatic))
                throw new InvalidOperationException($"DataGridView control's SelectionMode cannot be set to {value} while it has a column with SortMode set to DataGridViewColumnSortMode.Automatic.");
            ClearSelection();
            Set(ref field, value);
        }
    } = DataGridViewSelectionMode.RowHeaderSelect;
    public DataGridViewClipboardCopyMode ClipboardCopyMode { get; set => Set(ref field, value); } = DataGridViewClipboardCopyMode.EnableWithAutoHeaderText;
    public DataGridViewAutoSizeColumnsMode AutoSizeColumnsMode
    {
        get;
        set { if (field == value) return; DataGridViewAutoSizeColumnMode[] was = [.. Columns.All.Select(c => c.InheritedAutoSizeMode)]; Set(ref field, value); OnAutoSizeColumnsModeChanged(new(was)); }
    } = DataGridViewAutoSizeColumnsMode.None;
    public DataGridViewAutoSizeRowsMode AutoSizeRowsMode { get; set { if (field == value) return; var was = field; Set(ref field, value); OnAutoSizeRowsModeChanged(new(was != DataGridViewAutoSizeRowsMode.None)); } }
    public DataGridViewColumnHeadersHeightSizeMode ColumnHeadersHeightSizeMode { get; set { if (field == value) return; var was = field; Set(ref field, value); OnColumnHeadersHeightSizeModeChanged(new(was == DataGridViewColumnHeadersHeightSizeMode.AutoSize)); } }
    public DataGridViewRowHeadersWidthSizeMode RowHeadersWidthSizeMode { get; set { if (field == value) return; var was = field; Set(ref field, value); OnRowHeadersWidthSizeModeChanged(new(was > DataGridViewRowHeadersWidthSizeMode.DisableResizing)); } }
    public bool ColumnHeadersVisible { get; set => Set(ref field, value); } = true;
    public bool RowHeadersVisible { get; set => Set(ref field, value); } = true;
    public int ColumnHeadersHeight { get; set { ArgumentOutOfRangeException.ThrowIfLessThan(value, 4); Set(ref field, value, OnColumnHeadersHeightChanged); } } = 23;
    public int RowHeadersWidth { get; set { ArgumentOutOfRangeException.ThrowIfLessThan(value, 4); Set(ref field, value, OnRowHeadersWidthChanged); } } = 41;
    public ScrollBars ScrollBars { get; set => Set(ref field, value); } = ScrollBars.Both;
    public bool ShowCellErrors { get; set => Set(ref field, value); } = true;
    public bool ShowRowErrors { get; set => Set(ref field, value); } = true;
    public bool ShowCellToolTips { get; set => Set(ref field, value); } = true;
    public bool ShowEditingIcon { get; set; } = true;
    public bool StandardTab { get; set; }
    public DataGridViewHeaderCell TopLeftHeaderCell { get; set { field = value; value.DataGridView = this; Stale(); } }

    // How it looks.

    public Color BackgroundColor { get; set => Set(ref field, value, OnBackgroundColorChanged); } = SystemColors.AppWorkspace;
    public Color GridColor { get; set => Set(ref field, value, OnGridColorChanged); } = SystemColors.ControlDark;
    public BorderStyle BorderStyle { get; set => Set(ref field, value, OnBorderStyleChanged); } = BorderStyle.FixedSingle;
    public bool EnableHeadersVisualStyles { get; set => Set(ref field, value); } = true;
    public DataGridViewHeaderBorderStyle ColumnHeadersBorderStyle { get; set => Set(ref field, value, OnColumnHeadersBorderStyleChanged); } = DataGridViewHeaderBorderStyle.Raised;
    public DataGridViewHeaderBorderStyle RowHeadersBorderStyle { get; set => Set(ref field, value, OnRowHeadersBorderStyleChanged); } = DataGridViewHeaderBorderStyle.Raised;
    public DataGridViewCellBorderStyle CellBorderStyle { get; set { AdvancedCellBorderStyle.Right = Has(value, true); AdvancedCellBorderStyle.Bottom = Has(value, false); Set(ref field, value, OnCellBorderStyleChanged); } } = DataGridViewCellBorderStyle.Single;
    /// <summary>Whether cells have lines on their right side, or below them.</summary>
    private static DataGridViewAdvancedCellBorderStyle Has(DataGridViewCellBorderStyle s, bool onRight) =>
        s == DataGridViewCellBorderStyle.None || (onRight ? s >= DataGridViewCellBorderStyle.SingleHorizontal : s is >= DataGridViewCellBorderStyle.SingleVertical and <= DataGridViewCellBorderStyle.SunkenVertical)
            ? DataGridViewAdvancedCellBorderStyle.None : DataGridViewAdvancedCellBorderStyle.Single;
    public DataGridViewAdvancedBorderStyle AdvancedCellBorderStyle { get; } = new() { All = DataGridViewAdvancedCellBorderStyle.Single };
    public DataGridViewAdvancedBorderStyle AdvancedColumnHeadersBorderStyle { get; } = new() { All = DataGridViewAdvancedCellBorderStyle.Single };
    public DataGridViewAdvancedBorderStyle AdvancedRowHeadersBorderStyle { get; } = new() { All = DataGridViewAdvancedCellBorderStyle.Single };

    private DataGridViewCellStyle Follow(DataGridViewCellStyle? was, DataGridViewCellStyle now) { was?.Changed -= Stale; now.Changed += Stale; Stale(); return now; }
    public DataGridViewCellStyle DefaultCellStyle
    {
        get => field ??= Follow(null, new()
        {
            Alignment = DataGridViewContentAlignment.MiddleLeft, BackColor = SystemColors.Window, ForeColor = SystemColors.ControlText, SelectionBackColor = SystemColors.Highlight, SelectionForeColor = SystemColors.HighlightText,
            WrapMode = DataGridViewTriState.False,
        });
        set { field = Follow(field, value ?? new()); OnDefaultCellStyleChanged(EventArgs.Empty); }
    }
    public DataGridViewCellStyle RowsDefaultCellStyle { get => field ??= Follow(null, new()); set { field = Follow(field, value ?? new()); OnRowsDefaultCellStyleChanged(EventArgs.Empty); } }
    public DataGridViewCellStyle AlternatingRowsDefaultCellStyle { get => field ??= Follow(null, new()); set { field = Follow(field, value ?? new()); OnAlternatingRowsDefaultCellStyleChanged(EventArgs.Empty); } }
    private static DataGridViewCellStyle Heading => new()
    {
        Alignment = DataGridViewContentAlignment.MiddleLeft, BackColor = SystemColors.Control, ForeColor = SystemColors.WindowText, SelectionBackColor = SystemColors.Highlight, SelectionForeColor = SystemColors.HighlightText,
        WrapMode = DataGridViewTriState.True,
    };
    public DataGridViewCellStyle ColumnHeadersDefaultCellStyle { get => field ??= Follow(null, Heading); set { field = Follow(field, value ?? new()); OnColumnHeadersDefaultCellStyleChanged(EventArgs.Empty); } }
    public DataGridViewCellStyle RowHeadersDefaultCellStyle { get => field ??= Follow(null, Heading); set { field = Follow(field, value ?? new()); OnRowHeadersDefaultCellStyleChanged(EventArgs.Empty); } }

    /// <summary>What is said nearer to the cell counts more.</summary>
    internal DataGridViewCellStyle StyleOf(DataGridViewElement of)
    {
        var s = new DataGridViewCellStyle(DefaultCellStyle);
        void Over(DataGridViewBand? band) { if (band?.HasDefaultCellStyle == true) s.ApplyStyle(band.DefaultCellStyle); }
        void Row(DataGridViewRow? row)
        {
            s.ApplyStyle(RowsDefaultCellStyle);
            if (row?.Index % 2 == 1) s.ApplyStyle(AlternatingRowsDefaultCellStyle);
            Over(row);
        }
        switch (of)
        {
            case DataGridViewRowHeaderCell or DataGridViewColumnHeaderCell: s.ApplyStyle(of is DataGridViewRowHeaderCell ? RowHeadersDefaultCellStyle : ColumnHeadersDefaultCellStyle); break;
            case DataGridViewColumn c: Over(c); break;
            case DataGridViewRow r: Row(r); break;
            case DataGridViewCell c: Over(c.OwningColumn); Row(c.OwningRow); break;
        }
        if (of is DataGridViewCell { HasStyle: true } own) s.ApplyStyle(own.Style);
        s.Font ??= Font;
        return s;
    }

    // Cells, and how many there are.

    internal DataGridViewCell? CellAt(int column, int row) =>
        column < -1 || row < -1 || column >= Columns.Count || row >= Rows.Count ? null :
        row < 0 ? column < 0 ? TopLeftHeaderCell : Columns[column].HeaderCell : column < 0 ? Rows[row].HeaderCell : Rows[row].Cells[column];
    private static DataGridViewCellEventArgs At(DataGridViewCell c) => new(c.ColumnIndex, c.RowIndex);
    public DataGridViewCell this[int columnIndex, int rowIndex] { get => Rows[rowIndex].Cells[columnIndex]; set => Rows[rowIndex].Cells[columnIndex] = value; }
    public DataGridViewCell this[string columnName, int rowIndex] { get => Rows[rowIndex].Cells[columnName]; set => Rows[rowIndex].Cells[columnName] = value; }
    public int ColumnCount
    {
        get => Columns.Count;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (value == 0) Columns.Clear();
            while (Columns.Count > value) Columns.RemoveAt(Columns.Count - 1);
            while (Columns.Count < value) Columns.Add(null, null);
        }
    }
    public int RowCount
    {
        get => Rows.Count;
        set
        {
            var least = AllowUserToAddRows ? 1 : 0;
            if (value < least) throw new ArgumentOutOfRangeException(nameof(value), $"Value of '{value}' is not valid for 'RowCount'. 'RowCount' must be greater than or equal to {least}.");
            if (Columns.Count == 0 && value > 0) ColumnCount = 1;
            if (value > Rows.Count) Rows.Add(value - Rows.Count);
            else if (value == 0) Rows.Clear();
            else while (Rows.Count > value) Rows.RemoveAt(Rows.Count - 1 - (NewRow != null ? 1 : 0));
        }
    }
    public DataGridViewRow RowTemplate { get => field ??= new(); set { if (value?.DataGridView != null) throw new InvalidOperationException("A row that stands in a table cannot be the pattern for others."); field = value; } }
    internal DataGridViewRow Another()
    {
        var r = (DataGridViewRow)RowTemplate.Clone();
        if (r.Cells.Count == 0) r.CreateCells(this);
        return r;
    }

    // The empty row at the end, where the user begins another one.

    internal DataGridViewRow? NewRow { get; private set; }
    public int NewRowIndex => NewRow?.Index ?? -1;
    public bool AllowUserToAddRows { get; set { if (field == value) return; field = value; if (value) Offer(); else TakeBack(); OnAllowUserToAddRowsChanged(EventArgs.Empty); } } = true;
    private void Offer()
    {
        if (!AllowUserToAddRows || Columns.Count == 0 || NewRow != null) return;
        NewRow = Another();
        Rows.Put(Rows.Count, [NewRow], isNew: true);
    }
    private void TakeBack() { if (NewRow is not { } n) return; NewRow = null; Rows.Take(n.Index, 1); }
    /// <summary>The user has begun to write in the empty row, so it is a row like the others now.</summary>
    private void Accept()
    {
        if (NewRow == null || _current?.OwningRow != NewRow) return;
        _begun = NewRow;
        NewRow = null;
        Offer();
        if (NewRow is { } n) OnUserAddedRow(new(n));
    }
    /// <summary>A row that the user has begun, as long as nothing in it is a value.</summary>
    private DataGridViewRow? _begun;

    // Columns and rows come and go. Their lists say how. The current cell is left before, and entered again afterwards: it has another place then.

    internal void Came(DataGridViewColumn c, bool isBetween, Action how)
    {
        Stale();
        void Come()
        {
            how();
            var was = InOrder.ToArray();
            InOrder.Insert(Math.Clamp(c.AskedIndex ?? c.Index, 0, InOrder.Count), c);
            foreach (var r in Rows.All) r.Cells.Set(c.Index, c.NewCell());
            Moved(was);
            OnColumnAdded(new(c));
        }
        if (isBetween) Shift(Come); else Come();
        Offer();
    }
    internal void Goes(DataGridViewColumn c, Action how)
    {
        if (Columns.Count == 1) Empty();
        Stale();
        if (SortedColumn == c) (SortedColumn, SortOrder) = (null, SortOrder.None);
        Choosing(() =>
        {
            Forget(ChosenCells.Of.Where(i => i.OwningColumn == c));
            Forget(c);
            var row = _current?.OwningColumn == c ? _current.OwningRow : null;
            var next = InOrder.Skip(c.DisplayIndex + 1).Concat(InOrder.Take(c.DisplayIndex).Reverse()).FirstOrDefault(i => i.Visible);
            if (row != null) Lose();
            Shift(() =>
            {
                var (was, index) = (InOrder.ToArray(), c.Index);
                how();
                InOrder.Remove(c);
                foreach (var r in Rows.All) r.Cells.Drop(index);
                Moved(was);
                OnColumnRemoved(new(c));
            });
            if (row != null && next != null) Go(row.Cells[next.Index], choose: HasNoChoice, byUser: true);
        });
    }
    internal void AllGo(DataGridViewColumn[] columns, Action how)
    {
        Empty();
        Stale();
        ClearSelection();
        (SortedColumn, SortOrder) = (null, SortOrder.None);
        InOrder.Clear();
        how();
        foreach (var c in columns) OnColumnRemoved(new(c));
    }
    internal void MoveTo(DataGridViewColumn c, int to)
    {
        if (to < 0 || to >= InOrder.Count) throw new ArgumentOutOfRangeException(nameof(to), $"There is no place {to} for a column.");
        var was = InOrder.ToArray();
        InOrder.Remove(c);
        InOrder.Insert(to, c);
        Moved(was);
    }
    /// <summary>Tells which columns do not stand any more where they stood.</summary>
    private void Moved(DataGridViewColumn[] was)
    {
        foreach (var c in was.Where((c, i) => c.DataGridView == this && c.DisplayIndex != i).OrderBy(c => c.Index).ToArray()) OnColumnDisplayIndexChanged(new(c));
        Stale();
    }

    private void Shift(Action how)
    {
        if (_current is not { } c) { how(); return; }
        var moves = Go(null, choose: false);
        how();
        if (moves && c.DataGridView == this) Go(c, choose: false);
    }
    internal void Came(int at, int count, bool isNew, Action how)
    {
        Stale();
        void Come() { how(); OnRowsAdded(new(at, count)); }
        if (_current is { } c && c.RowIndex >= at) Shift(Come); else Come();
        if (!isNew) First();
    }
    /// <summary>Rows go. If the current cell is in one of them, the one that comes to its place becomes the current one, or else the one before it.</summary>
    internal void Goes(int at, List<DataGridViewRow> rows, Action how)
    {
        Stale();
        var gone = rows.ToHashSet();
        if (_begun != null && gone.Contains(_begun)) _begun = null;
        Choosing(() =>
        {
            foreach (var r in rows) Forget(r);
            Forget(ChosenCells.Of.Where(i => gone.Contains(i.OwningRow!)));
            var column = _current?.OwningRow is { } mine && gone.Contains(mine) ? _current.OwningColumn : null;
            if (column != null) Lose();
            void Take() { how(); OnRowsRemoved(new(at, rows.Count)); }
            if (_current is { } c && c.RowIndex >= at) Shift(Take); else Take();
            if (column != null && Rows.Count > 0 && Rows[Math.Clamp((NewRow?.Index ?? Rows.Count) - 1, 0, at)] is { Visible: true } next) Go(column is { Visible: true } ? next.Cells[column.Index] : FirstOf(next), choose: HasNoChoice, byUser: true);
        });
    }
    /// <summary>All rows go, the empty one too.</summary>
    private void Empty()
    {
        if (Rows.Count == 0) return;
        ClearSelection();
        Go(null, choose: false);
        NewRow = null;
        Rows.Take(0, Rows.Count);
    }
    internal void ClearRows() { Empty(); Offer(); }
    /// <summary>Another cell stands in the place of one.</summary>
    internal void Changed(DataGridViewCell was, DataGridViewCell now)
    {
        if (ChosenCells.Remove(was)) ChosenCells.Add(now);
        if (_current == was) { Drop(); _current = now; }
        if (was.View is { } v) v.Take();
    }

    // The current cell.

    private DataGridViewCell? _current;
    private bool _isGoing;
    public DataGridViewCell? CurrentCell
    {
        get => _current;
        set
        {
            if (value is DataGridViewHeaderCell || value != null && value.DataGridView != this) throw new ArgumentException("The cell is not one of this table.", nameof(value));
            if (value is { Visible: false }) throw new InvalidOperationException("Current cell cannot be set to an invisible cell.");
            if (value == null) ClearSelection();
            if (!Go(value)) throw new InvalidOperationException("Operation did not succeed because the program cannot commit or quit a cell value change.");
        }
    }
    public Point CurrentCellAddress => _current is { } c ? new(c.ColumnIndex, c.RowIndex) : new(-1, -1);
    public DataGridViewRow? CurrentRow => _current?.OwningRow;
    private DataGridViewCell? FirstOf(DataGridViewRow r) => InOrder.Find(c => c.Visible) is { } c ? r.Cells[c.Index] : null;
    /// <summary>As soon as there is a row to see, one cell is the current one. The empty row does not count, as long as the user does not come.</summary>
    private void First(bool withNew = false) { if (_current == null && HasFace && !_isGoing && Rows.All.Find(r => r.Visible && (withNew || r != NewRow)) is { } row && FirstOf(row) is { } c) Go(c, byUser: true); }
    /// <summary>The current cell goes away. The app is not asked.</summary>
    private void Lose() { Drop(); _current = null; OnCurrentCellChanged(EventArgs.Empty); }

    /// <summary>
    /// Another cell becomes the current one, if the app agrees with what is written in the old one. The app hears of it in the order that it knows:
    /// what is chosen changes before, when the app has asked for the move itself, and afterwards, when the user has.
    /// </summary>
    private bool Go(DataGridViewCell? to, bool choose = true, bool byUser = false)
    {
        if (_current is not { } was) was = null!;
        if (was == to) return true;
        if (_isGoing) return false;
        _isGoing = true;
        try
        {
            var isOtherRow = was?.OwningRow != to?.OwningRow;
            if (was != null)
            {
                OnCellLeave(At(was));
                if (isOtherRow) OnRowLeave(At(was));
                if (!Finish(Why.Parsing | Why.Commit | Why.CurrentCellChange) || isOtherRow && !LeaveRow(was))
                {
                    if (isOtherRow) OnRowEnter(At(was));
                    OnCellEnter(At(was));
                    ShowCurrent();
                    return false;
                }
            }
            void Choose() { if (choose) Choosing(() => { None(); if (to != null) SetSelectedCellCore(to.ColumnIndex, to.RowIndex, true); }); }
            if (!byUser) Choose();
            if (to != null && isOtherRow) { if (to.OwningRow!.IsNewRow) OnDefaultValuesNeeded(new(to.OwningRow)); OnRowEnter(At(to)); }
            _current = to;
            OnCurrentCellChanged(EventArgs.Empty);
            if (to != null) OnCellEnter(At(to));
            if (byUser) Choose();
        }
        finally { _isGoing = false; }
        ShowCurrent();
        if (EditMode == DataGridViewEditMode.EditOnEnter && ContainsFocus && _current != null) BeginEdit(true);
        return true;
    }
    private bool LeaveRow(DataGridViewCell was)
    {
        var e = new DataGridViewCellCancelEventArgs(was.ColumnIndex, was.RowIndex);
        OnRowValidating(e);
        if (e.Cancel) return false;
        OnRowValidated(At(was));
        (_begun, IsCurrentRowDirty) = (null, false);
        return true;
    }
    protected virtual bool SetCurrentCellAddressCore(int columnIndex, int rowIndex, bool setAnchorCellAddress, bool validateCurrentCell, bool throughMouseClick) => Go(columnIndex < 0 || rowIndex < 0 ? null : this[columnIndex, rowIndex], choose: false, byUser: throughMouseClick);

    // What is chosen. A whole row is one thing, and so is a whole column.

    private sealed class Chosen<T>(HashSet<object> changed) where T : class
    {
        private readonly HashSet<T> _all = [];
        /// <summary>What was chosen last stands at the end.</summary>
        public readonly List<T> Of = [];
        private void Changed(T what) { if (!changed.Remove(what)) changed.Add(what); }
        public bool Contains(T? what) => what != null && _all.Contains(what);
        public bool Add(T what) { if (!_all.Add(what)) return false; Of.Add(what); Changed(what); return true; }
        public bool Remove(T what) { if (!_all.Remove(what)) return false; Of.Remove(what); Changed(what); return true; }
        public void Clear() { foreach (var i in Of) Changed(i); Of.Clear(); _all.Clear(); }
    }
    private readonly HashSet<object> _changed = [];
    private Chosen<DataGridViewRow> ChosenRows => field ??= new(_changed);
    private Chosen<DataGridViewColumn> ChosenColumns => field ??= new(_changed);
    private Chosen<DataGridViewCell> ChosenCells => field ??= new(_changed);
    private bool _isChoosing;
    private bool ChoosesRows => SelectionMode is DataGridViewSelectionMode.FullRowSelect or DataGridViewSelectionMode.RowHeaderSelect;
    private bool ChoosesColumns => SelectionMode is DataGridViewSelectionMode.FullColumnSelect or DataGridViewSelectionMode.ColumnHeaderSelect;

    /// <summary>Changes what is chosen. The app hears of it once, and only if something is different afterwards.</summary>
    private void Choosing(Action how, bool isSeen = false)
    {
        if (_isChoosing) { how(); return; }
        _isChoosing = true;
        try { how(); }
        finally { _isChoosing = false; }
        if (_changed.Count == 0) return;
        _changed.Clear();
        if (!isSeen) ShowChoice();
        OnSelectionChanged(EventArgs.Empty);
    }
    private void None() { ChosenRows.Clear(); ChosenColumns.Clear(); ChosenCells.Clear(); }
    private bool HasNoChoice => ChosenRows.Of.Count + ChosenColumns.Of.Count + ChosenCells.Of.Count == 0;
    /// <summary>What goes away is not chosen any more.</summary>
    private void Forget(DataGridViewBand b) { if (b is DataGridViewRow r) ChosenRows.Remove(r); else ChosenColumns.Remove((DataGridViewColumn)b); }
    private void Forget(IEnumerable<DataGridViewCell> cells) { foreach (var c in cells.ToArray()) ChosenCells.Remove(c); }
    internal bool IsChosen(DataGridViewCell c) => ChosenCells.Contains(c) || ChosenRows.Contains(c.OwningRow) || ChosenColumns.Contains(c.OwningColumn);
    internal bool IsChosen(DataGridViewBand b) => b is DataGridViewRow r ? ChosenRows.Contains(r) : ChosenColumns.Contains((DataGridViewColumn)b);
    internal void Choose(DataGridViewCell c, bool on) => Choosing(() => { if (on && !MultiSelect && !IsChosen(c)) None(); SetSelectedCellCore(c.ColumnIndex, c.RowIndex, on); });
    internal void Choose(DataGridViewBand b, bool on) => Choosing(() =>
    {
        if (b is DataGridViewRow ? !ChoosesRows : !ChoosesColumns) return;
        if (on && !MultiSelect && !IsChosen(b)) None();
        if (b is DataGridViewRow) SetSelectedRowCore(b.Index, on); else SetSelectedColumnCore(b.Index, on);
    });
    protected virtual void SetSelectedRowCore(int rowIndex, bool selected) => Choosing(() =>
    {
        var r = Rows[rowIndex];
        if (selected) { Forget(ChosenCells.Of.Where(i => i.OwningRow == r)); ChosenRows.Add(r); } else ChosenRows.Remove(r);
    });
    protected virtual void SetSelectedColumnCore(int columnIndex, bool selected) => Choosing(() =>
    {
        var c = Columns[columnIndex];
        if (selected) { Forget(ChosenCells.Of.Where(i => i.OwningColumn == c)); ChosenColumns.Add(c); } else ChosenColumns.Remove(c);
    });
    protected virtual void SetSelectedCellCore(int columnIndex, int rowIndex, bool selected) => Choosing(() =>
    {
        var c = this[columnIndex, rowIndex];
        if (SelectionMode == DataGridViewSelectionMode.FullRowSelect) { SetSelectedRowCore(rowIndex, selected); return; }
        if (SelectionMode == DataGridViewSelectionMode.FullColumnSelect) { SetSelectedColumnCore(columnIndex, selected); return; }
        if (selected) { if (!IsChosen(c)) ChosenCells.Add(c); return; }
        // The others of its row, or of its column, stay chosen.
        if (ChosenRows.Remove(c.OwningRow!)) foreach (DataGridViewCell o in c.OwningRow!.Cells) if (o != c) ChosenCells.Add(o);
        if (ChosenColumns.Remove(c.OwningColumn!)) foreach (var r in Rows.All) if (r != c.OwningRow) ChosenCells.Add(r.Cells[columnIndex]);
        ChosenCells.Remove(c);
    });
    public void ClearSelection() => Choosing(None);
    public void SelectAll() => Choosing(() =>
    {
        if (!MultiSelect) return;
        None();
        if (ChoosesRows) foreach (var r in Rows.All) ChosenRows.Add(r);
        else if (ChoosesColumns) foreach (var c in Columns.All) ChosenColumns.Add(c);
        else foreach (var r in Rows.All) foreach (DataGridViewCell c in r.Cells) ChosenCells.Add(c);
    });
    public bool AreAllCellsSelected(bool includeInvisibleCells) => Rows.All.TrueForAll(r => r.Cells.All.TrueForAll(c => !includeInvisibleCells && !c.Visible || IsChosen(c)));
    public DataGridViewSelectedRowCollection SelectedRows => new(ChosenRows.Of.AsEnumerable().Reverse());
    public DataGridViewSelectedColumnCollection SelectedColumns => new(ChosenColumns.Of.AsEnumerable().Reverse());
    public DataGridViewSelectedCellCollection SelectedCells => new(
        [.. SelectedRows.All.SelectMany(r => r.Cells.All), .. SelectedColumns.All.SelectMany(c => Rows.All.Select(r => r.Cells[c.Index])), .. ChosenCells.Of.AsEnumerable().Reverse()]);

    // A value is written.

    private readonly Dictionary<Type, Control> _editors = [];
    private DataGridViewCell? _editing;
    public Control? EditingControl { get; private set; }
    public Panel EditingPanel { get { if (field != null) return field; field = new(); field.Stand(this); return field; } }
    public bool IsCurrentCellInEditMode => _editing != null;
    public bool IsCurrentCellDirty { get; private set; }
    public bool IsCurrentRowDirty { get; private set; }

    public virtual void NotifyCurrentCellDirty(bool dirty)
    {
        if (_isPreparing || IsCurrentCellDirty == dirty) return;
        if (dirty) { Accept(); IsCurrentRowDirty = true; }
        IsCurrentCellDirty = dirty;
        OnCurrentCellDirtyStateChanged(EventArgs.Empty);
    }
    /// <summary>The control gets its value, which is no change by the user.</summary>
    private bool _isPreparing;

    /// <summary>What the user sees in a cell that is written in.</summary>
    internal object? EditedValue(DataGridViewCell c, Why why) => _editing != c ? null : EditingControl is IDataGridViewEditingControl e ? e.GetEditingControlFormattedValue(why) : (c as IDataGridViewEditingCell)?.GetEditingCellFormattedValue(why);

    public virtual bool BeginEdit(bool selectAll)
    {
        if (_current is not { } c) throw new InvalidOperationException("Operation cannot be performed because there is no current cell. The CurrentCell property needs to be set first.");
        if (_editing != null) return true;
        if (c.ReadOnly || c.EditType == null && c is not IDataGridViewEditingCell) return false;
        var e = new DataGridViewCellCancelEventArgs(c.ColumnIndex, c.RowIndex);
        OnCellBeginEdit(e);
        if (e.Cancel || _current != c || _editing != null) return _editing != null;
        _isPreparing = true;
        try
        {
            if (c.EditType is { } type)
            {
                if (!_editors.TryGetValue(type, out var control)) _editors.Add(type, control = Activator.CreateInstance(type) as Control ?? throw new InvalidOperationException($"{type} is no control."));
                if (control is not IDataGridViewEditingControl editor) throw new InvalidOperationException($"{type} cannot edit the value of a cell.");
                var style = c.InheritedStyle;
                var shown = c.Shown(ref style);
                (_editing, EditingControl, editor.EditingControlDataGridView, editor.EditingControlRowIndex) = (c, control, this, c.RowIndex);
                c.InitializeEditingControl(c.RowIndex, shown, style);
                (control.Dock, EditingPanel.Size) = (DockStyle.Fill, c.Size);
                EditingPanel.Controls.Add(control);
                var s = new DataGridViewEditingControlShowingEventArgs(control, style);
                OnEditingControlShowing(s);
                editor.ApplyCellStyleToEditingControl(s.CellStyle);
                editor.EditingControlValueChanged = false;
                ShowEditor(c, control);
                editor.PrepareEditingControlForEdit(selectAll);
            }
            else { _editing = c; ((IDataGridViewEditingCell)c).PrepareEditingCellForEdit(selectAll); Show(c); }
        }
        finally { _isPreparing = false; }
        return true;
    }

    public bool EndEdit() => EndEdit(Why.Parsing | Why.Commit);
    public bool EndEdit(Why context) { if (_editing == null) return true; if (!CommitEdit(context)) return false; End(); return true; }

    /// <summary>What the user has written becomes the value. The cell is still written in afterwards.</summary>
    public bool CommitEdit(Why context) => Commit(context) != Outcome.Refused;
    private enum Outcome { Taken, LetGo, Refused }
    private Outcome Commit(Why context)
    {
        if (!IsCurrentCellDirty || _current is not { } c) return Outcome.Taken;
        var (style, written) = (c.InheritedStyle, c.GetEditedFormattedValue(c.RowIndex, context));
        try
        {
            var e = new DataGridViewCellParsingEventArgs(c.RowIndex, c.ColumnIndex, written, c.ValueType, style);
            OnCellParsing(e);
            c.Value = e.ParsingApplied ? e.Value : c.ParseFormattedValue(written, e.InheritedCellStyle ?? style, null, null);
        }
        catch (Exception wrong) when (wrong is FormatException or ArgumentException or InvalidCastException or OverflowException or NotSupportedException)
        {
            var e = new DataGridViewDataErrorEventArgs(wrong, c.ColumnIndex, c.RowIndex, context | Why.Parsing) { Cancel = true };
            OnDataError(true, e);
            if (e.ThrowException) throw;
            if (e.Cancel) return Outcome.Refused;
            CancelEdit();
            return Outcome.LetGo;
        }
        _begun = null;
        NotifyCurrentCellDirty(false);
        return Outcome.Taken;
    }

    /// <summary>The value comes back that was there before.</summary>
    public bool CancelEdit()
    {
        if (_editing is not { } c) return true;
        if (IsCurrentCellDirty) { RefreshEdit(); NotifyCurrentCellDirty(false); }
        // A row that was only begun is the empty one again.
        if (_begun == null || _begun != c.OwningRow || NewRow is not { } n) return true;
        OnUserDeletingRow(new(n));
        TakeBack();
        OnUserDeletedRow(new(n));
        (NewRow, _begun, IsCurrentRowDirty) = (c.OwningRow, null, false);
        OnDefaultValuesNeeded(new(NewRow!));
        Stale();
        return true;
    }
    public bool RefreshEdit()
    {
        if (_editing is not { } c) return false;
        _isPreparing = true;
        try
        {
            var style = c.InheritedStyle;
            if (EditingControl is IDataGridViewEditingControl e) { c.InitializeEditingControl(c.RowIndex, c.Shown(ref style), style); e.EditingControlValueChanged = false; e.PrepareEditingControlForEdit(true); }
            else c.DetachEditingControl();
        }
        finally { _isPreparing = false; }
        Show(c);
        return true;
    }

    private void End() { if (_editing is not { } c) return; Drop(); OnCellEndEdit(At(c)); }
    /// <summary>The cell shows its value again.</summary>
    private void Drop()
    {
        if (_editing is not { } c) return;
        var hadFocus = EditingControl?.ContainsFocus == true;
        c.DetachEditingControl();
        _editing = null;
        if (EditingControl is { } control)
        {
            EditingControl = null;
            HideEditor();
            _isPreparing = true;
            EditingPanel.Controls.Remove(control);
            _isPreparing = false;
        }
        IsCurrentCellDirty = false;
        Show(c);
        if (hadFocus) FocusCurrent();
    }
    /// <summary>The user goes away from the current cell. The app can refuse what is written in it.</summary>
    private bool Finish(Why why)
    {
        if (_current is not { } c) return true;
        var e = new DataGridViewCellValidatingEventArgs(c.ColumnIndex, c.RowIndex, c.GetEditedFormattedValue(c.RowIndex, why));
        OnCellValidating(e);
        if (e.Cancel || Commit(why) is var o && o == Outcome.Refused) return false;
        if (o == Outcome.Taken) OnCellValidated(At(c));
        End();
        return true;
    }
    /// <summary>Gives a control the look of the cell that it stands in.</summary>
    internal static void Dress(Control control, DataGridViewCellStyle style)
    {
        // The font of the program stays, if the app does not want another one.
        control.Font = ((control as IDataGridViewEditingControl)?.EditingControlDataGridView is { } g ? g.FontOf(style) : style.Font)!;
        if (!style.BackColor.IsSystemColor) (control.BackColor, control.ForeColor) = (style.BackColor, style.ForeColor);
        else { control.ResetBackColor(); if (style.ForeColor.IsSystemColor) control.ResetForeColor(); else control.ForeColor = style.ForeColor; }
    }

    // Sorting.

    public DataGridViewColumn? SortedColumn { get; private set; }
    public SortOrder SortOrder { get; private set; }
    public virtual void Sort(DataGridViewColumn dataGridViewColumn, ListSortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(dataGridViewColumn);
        if (dataGridViewColumn.DataGridView != this) throw new ArgumentException("The column is not one of this table.", nameof(dataGridViewColumn));
        var at = dataGridViewColumn.Index;
        Order((a, b) =>
        {
            var e = new DataGridViewSortCompareEventArgs(dataGridViewColumn, a.Cells[at].Value, b.Cells[at].Value, a.Index, b.Index);
            OnSortCompare(e);
            if (e.Handled) return e.SortResult;
            var (x, y) = (e.CellValue1 is DBNull ? null : e.CellValue1, e.CellValue2 is DBNull ? null : e.CellValue2);
            return x is IComparable && y != null && x.GetType() != y.GetType() || x is not null and not IComparable ? string.Compare(x.ToString(), y?.ToString(), StringComparison.CurrentCulture) : Comparer.Default.Compare(x, y);
        }, direction == ListSortDirection.Descending, dataGridViewColumn, direction == ListSortDirection.Descending ? SortOrder.Descending : SortOrder.Ascending);
    }
    public virtual void Sort(IComparer comparer) { ArgumentNullException.ThrowIfNull(comparer); Order(comparer.Compare, false, null, SortOrder.None); }
    private void Order(Comparison<DataGridViewRow> compare, bool isBack, DataGridViewColumn? column, SortOrder order)
    {
        // Rows that are equal stay in the order that they have. The empty one stays last.
        var rows = Rows.All.Where(r => r != NewRow).ToList();
        var sorted = isBack ? rows.OrderDescending(Comparer<DataGridViewRow>.Create(compare)) : rows.Order(Comparer<DataGridViewRow>.Create(compare));
        Stale();
        Shift(() => Rows.Order([.. sorted, .. NewRow is { } n ? [n] : Array.Empty<DataGridViewRow>()]));
        SortedColumn?.HeaderCell.SortGlyphDirection = SortOrder.None;
        (SortedColumn, SortOrder) = (column, order);
        column?.HeaderCell.SortGlyphDirection = order;
        OnSorted(EventArgs.Empty);
    }

    // What the user does. Which cell is meant, the face knows.

    private DataGridViewCell? _pressedAt, _currentBefore;
    private DataGridViewCellMouseEventArgs Local(DataGridViewCell c, MouseEventArgs e) { var r = WhereIs(c); return new(c.ColumnIndex, c.RowIndex, e.X - r.X, e.Y - r.Y, e); }
    /// <summary>The app hears of it before the cell becomes the current one.</summary>
    internal override RoutedEvent Down => UIElement.PreviewMouseDownEvent;
    protected override void OnMouseDown(MouseEventArgs e)
    {
        (_currentBefore, _pressedAt) = (_current, null);
        base.OnMouseDown(e);
        _pressedAt = Under(e.X, e.Y);
        if (_pressedAt is { } c) OnCellMouseDown(Local(c, e));
    }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (e is MouseEventArgs { Button: MouseButtons.Left } m && Under(m.X, m.Y) is { } c && c == _pressedAt) OnCellClick(At(c));
    }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (Under(e.X, e.Y) is not { } c || c != _pressedAt) return;
        var hitsContent = e.Button == MouseButtons.Left && (c.View?.WasPressed == true || c.ContentBounds is var b && Local(c, e) is var at && b.Contains(at.X, at.Y));
        if (e.Button == MouseButtons.Left && c == _current && EditMode != DataGridViewEditMode.EditProgrammatically) Touch(c, Local(c, e));
        OnCellMouseClick(Local(c, e));
        if (e.Button == MouseButtons.Left && c.RowIndex < 0 && c.ColumnIndex >= 0) OnColumnHeaderMouseClick(Local(c, e));
        if (c.ColumnIndex < 0 && c.RowIndex >= 0) OnRowHeaderMouseClick(Local(c, e));
        if (hitsContent && c.DataGridView == this) OnCellContentClick(At(c));
    }
    /// <summary>A click at the current cell begins to write in it.</summary>
    private void Touch(DataGridViewCell c, MouseEventArgs at)
    {
        var isAtArrow = c is DataGridViewComboBoxCell { DisplayStyle: not DataGridViewComboBoxDisplayStyle.Nothing } && at.X > c.Size.Width - 20;
        if (_currentBefore != c && !isAtArrow || _editing != null || c.EditType == null || !BeginEdit(true)) return;
        if (EditingControl is ComboBox { HasFace: true } b) b.DroppedDown = true;
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (Under(e.X, e.Y) is { } c && c == _pressedAt) OnCellMouseUp(Local(c, e));
        _pressedAt = null;
        base.OnMouseUp(e);
    }
    /// <summary>The button in a cell says that it was pressed. If that was the mouse, the click comes here by itself.</summary>
    internal void Pressed(DataGridViewCell c) { if (_pressedAt != null) c.View?.WasPressed = true; else if (Go(c, byUser: true)) Press(c); }
    private void Press(DataGridViewCell c) { OnCellClick(At(c)); if (c.DataGridView == this) OnCellContentClick(At(c)); }
    /// <summary>A check box has its new state before the app hears of the click. It becomes the value later.</summary>
    private void Mark(DataGridViewCellEventArgs e) { if (CellAt(e.ColumnIndex, e.RowIndex) is DataGridViewCheckBoxCell c && c == _current && EditMode != DataGridViewEditMode.EditProgrammatically && BeginEdit(false)) c.Toggle(); }
    protected virtual void OnCellContentClick(DataGridViewCellEventArgs e) { Mark(e); CellContentClick?.Invoke(this, e); }
    protected virtual void OnCellContentDoubleClick(DataGridViewCellEventArgs e) { Mark(e); CellContentDoubleClick?.Invoke(this, e); }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        var c = Under(e.X, e.Y);
        if (c != null && e.Button == MouseButtons.Left) OnCellDoubleClick(At(c));
        base.OnMouseDoubleClick(e);
        if (c == null) return;
        OnCellMouseDoubleClick(Local(c, e));
        if (c is DataGridViewColumnHeaderCell { ColumnIndex: >= 0 }) OnColumnHeaderMouseDoubleClick(Local(c, e));
        if (c is DataGridViewRowHeaderCell) OnRowHeaderMouseDoubleClick(Local(c, e));
        if (e.Button == MouseButtons.Left && (c.View?.WasPressed == true || Local(c, e) is var at && c.ContentBounds.Contains(at.X, at.Y))) OnCellContentDoubleClick(At(c));
    }
    private DataGridViewCell? _over;
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Hover(Under(e.X, e.Y));
        if (_over is { } c) OnCellMouseMove(Local(c, e));
    }
    protected override void OnMouseLeave(EventArgs e) { Hover(null); base.OnMouseLeave(e); }
    private void Hover(DataGridViewCell? c)
    {
        if (_over == c) return;
        if (_over is { } was && was.DataGridView == this) OnCellMouseLeave(At(was));
        _over = c;
        if (c != null) OnCellMouseEnter(At(c));
    }
    protected override void OnLeave(EventArgs e) { if (_editing != null) EndEdit(Why.Parsing | Why.Commit | Why.LeaveControl); base.OnLeave(e); }
    protected override void OnValidating(CancelEventArgs e) { if (_editing != null && !EndEdit(Why.Parsing | Why.Commit | Why.LeaveControl)) e.Cancel = true; base.OnValidating(e); }

    protected virtual void OnColumnHeaderMouseClick(DataGridViewCellMouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Columns[e.ColumnIndex] is { SortMode: DataGridViewColumnSortMode.Automatic } c)
            Sort(c, SortedColumn == c && SortOrder == SortOrder.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending);
        ColumnHeaderMouseClick?.Invoke(this, e);
    }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled && ProcessDataGridViewKey(e)) e.Handled = true; }
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (e.Handled || _editing != null || _current is not DataGridViewTextBoxCell || EditMode is not (DataGridViewEditMode.EditOnKeystroke or DataGridViewEditMode.EditOnKeystrokeOrF2) || char.IsControl(e.KeyChar)) return;
        if (!BeginEdit(true) || EditingControl is not TextBoxBase t) return;
        // The letter that began it stands there instead of the old text.
        t.Text = e.KeyChar.ToString();
        t.Select(t.TextLength, 0);
        e.Handled = true;
    }
    /// <summary>The keys that the table of WPF does not know, or that mean something else here. Those for moving it knows itself.</summary>
    protected virtual bool ProcessDataGridViewKey(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        switch (e.KeyCode)
        {
            case Keys.F2: return ProcessF2Key(e.KeyData);
            case Keys.Escape: return ProcessEscapeKey(e.KeyData);
            case Keys.Delete: return ProcessDeleteKey(e.KeyData);
            case Keys.Enter when _editing != null: return ProcessEnterKey(e.KeyData);
            default: return false;
        }
    }
    protected bool ProcessF2Key(Keys keyData) => _current != null && _editing == null && EditMode is DataGridViewEditMode.EditOnF2 or DataGridViewEditMode.EditOnKeystrokeOrF2 && BeginEdit(false);
    protected bool ProcessEscapeKey(Keys keyData) { if (_editing == null) return false; CancelEdit(); End(); return true; }
    /// <summary>A button is pressed when the key comes up again.</summary>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (!e.Handled && e.KeyData == Keys.Space && _current is { HasButton: true } c) Press(c);
    }
    protected bool ProcessSpaceKey(Keys keyData) => false;
    protected bool ProcessEnterKey(Keys keyData)
    {
        if (_current is not { } c) return false;
        if (!EndEdit()) return true;
        if (Rows.GetNextRow(c.RowIndex, DataGridViewElementStates.Visible) is var next and >= 0) Go(Rows[next].Cells[c.ColumnIndex], byUser: true);
        return true;
    }
    protected bool ProcessDeleteKey(Keys keyData)
    {
        if (!AllowUserToDeleteRows || ReadOnly || _editing != null || ChosenRows.Of.Count == 0) return false;
        foreach (var r in ChosenRows.Of.OrderByDescending(r => r.Index).ToArray())
        {
            if (r.IsNewRow || r.DataGridView != this) continue;
            var e = new DataGridViewRowCancelEventArgs(r);
            OnUserDeletingRow(e);
            if (e.Cancel) continue;
            Rows.Remove(r);
            OnUserDeletedRow(new(r));
        }
        return true;
    }

    // What cells, rows and columns say to it.

    internal void Raise(DataGridViewCellEventArgs e, bool isContent) { if (isContent) OnCellContentClick(e); else OnCellClick(e); }
    internal void Raise(DataGridViewDataErrorEventArgs e) { OnDataError(false, e); if (e.ThrowException && e.Exception != null) throw e.Exception; }
    internal void Raise(DataGridViewCellFormattingEventArgs e) => OnCellFormatting(e);
    internal void ValueChanged(DataGridViewCell c)
    {
        if (c is DataGridViewHeaderCell) { Stale(); return; }
        Show(c);
        OnCellValueChanged(At(c));
    }
    internal void ErrorChanged(DataGridViewCell c) => OnCellErrorTextChanged(At(c));
    internal void WidthChanged(DataGridViewColumn c) => OnColumnWidthChanged(new(c));
    internal void HeightChanged(DataGridViewRow r) => OnRowHeightChanged(new(r));
    /// <summary>A row or a column is shown or hidden.</summary>
    internal void ShownChanged(DataGridViewBand b)
    {
        Stale();
        if (!b.Visible && _current is { } c && (b == c.OwningRow || b == c.OwningColumn)) Go(null, choose: b is DataGridViewRow);
    }
    protected virtual void OnDataError(bool displayErrorDialogIfNoHandler, DataGridViewDataErrorEventArgs e)
    {
        // A box for each cell that cannot be shown would help nobody.
        if (DataError == null) global::System.Diagnostics.Trace.WriteLine($"A cell of the table \"{Name}\" has a wrong value ({e.RowIndex}, {e.ColumnIndex}): {e.Exception?.Message}");
        DataError?.Invoke(this, e);
    }
    public void UpdateCellValue(int columnIndex, int rowIndex) => Show(this[columnIndex, rowIndex]);
    public void InvalidateCell(DataGridViewCell dataGridViewCell) => Show(dataGridViewCell);
    public void InvalidateCell(int columnIndex, int rowIndex) { if (CellAt(columnIndex, rowIndex) is { } c) Show(c); }
    public void InvalidateColumn(int columnIndex) { foreach (var r in Rows.All) Show(r.Cells[columnIndex]); }
    public void InvalidateRow(int rowIndex) { foreach (DataGridViewCell c in Rows[rowIndex].Cells) Show(c); }

    /// <summary>What is chosen, as text with tabs between the columns.</summary>
    public virtual DataObject? GetClipboardContent()
    {
        var cells = SelectedCells.All.Where(c => c.Visible).ToHashSet();
        if (cells.Count == 0 || ClipboardCopyMode == DataGridViewClipboardCopyMode.Disable) return null;
        var hasHeads = ClipboardCopyMode == DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText;
        var isRows = RowHeadersVisible && ClipboardCopyMode != DataGridViewClipboardCopyMode.EnableWithoutHeaderText && ChosenCells.Of.Count == 0 && ChosenRows.Of.Count > 0;
        var columns = InOrder.Where(c => cells.Any(i => i.OwningColumn == c)).ToList();
        if (columns.Count > 0) columns = InOrder.GetRange(columns[0].DisplayIndex, columns[^1].DisplayIndex - columns[0].DisplayIndex + 1).Where(c => c.Visible).ToList();
        var (from, to) = (cells.Min(c => c.RowIndex), cells.Max(c => c.RowIndex));
        IEnumerable<string> lines = Rows.All.GetRange(from, to - from + 1).Where(r => r.Visible).Select(r =>
            string.Join('\t', [.. isRows ? [r.HeaderCell.Value as string ?? ""] : Array.Empty<string>(), .. columns.Select(c => cells.Contains(r.Cells[c.Index]) ? r.Cells[c.Index].FormattedValue as string ?? "" : "")]));
        if (hasHeads) lines = lines.Prepend(string.Join('\t', [.. isRows ? [""] : Array.Empty<string>(), .. columns.Select(c => c.HeaderText)]));
        var o = new DataObject();
        var text = string.Join("\r\n", lines);
        o.SetData(DataFormats.UnicodeText, text);
        o.SetData(DataFormats.Text, text);
        return o;
    }

    protected override void Dispose(bool disposing) { if (disposing) foreach (var c in _editors.Values) c.Dispose(); base.Dispose(disposing); }
}
