using System.Collections.ObjectModel;
using System.Drawing;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Forms;

using Brush = System.Windows.Media.Brush;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using W = System.Windows.Controls;

// What is seen of a table: one of WPF, which has the look of the program. It only shows, moves and chooses; what is written is written in a control
// of Windows Forms, as the app expects it.

public partial class DataGridView
{
    private readonly ObservableCollection<DataGridViewRow> _shown = [];
    private readonly HashSet<CellView> _views = [];
    private readonly HashSet<W.DataGridRow> _rowsInSight = [];
    private bool _isStale, _isShowing, _isSettling;
    private Place? _editorPlace;
    private W.DataGrid Table => (W.DataGrid)Face.Inner!;
    internal override bool DrawsOver => true;

    internal override FrameworkElement Make()
    {
        var t = new W.DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false, IsReadOnly = true, ItemsSource = _shown, RowHeaderTemplate = CellView.Template };
        t.CurrentCellChanged += (_, _) => Moved();
        t.SelectedCellsChanged += (_, _) => Chose();
        t.LoadingRow += (_, e) => { _rowsInSight.Add(e.Row); Dress(e.Row); DrawAgain(); };
        t.UnloadingRow += (_, e) => _rowsInSight.Remove(e.Row);
        t.ColumnReordered += (_, _) =>
        {
            var was = InOrder.ToArray();
            InOrder.Clear();
            InOrder.AddRange(t.Columns.OrderBy(c => c.DisplayIndex).Select(c => ((FaceColumn)c).Of));
            Moved(was);
        };
        t.GotKeyboardFocus += (_, e) => { if (e.NewFocus != t) return; First(withNew: true); FocusCurrent(); };
        t.LayoutUpdated += (_, _) => { if (!_isShowing && t is { IsArrangeValid: true, ActualWidth: > 0 }) foreach (var c in t.Columns.ToArray()) ((FaceColumn)c).Measured(); };
        t.AddHandler(W.ScrollViewer.ScrollChangedEvent, new W.ScrollChangedEventHandler((_, e) =>
        {
            if (e.VerticalChange != 0) OnScroll(new(ScrollEventType.ThumbPosition, (int)(e.VerticalOffset - e.VerticalChange), (int)e.VerticalOffset, ScrollOrientation.VerticalScroll));
            if (e.HorizontalChange != 0) OnScroll(new(ScrollEventType.ThumbPosition, (int)(e.HorizontalOffset - e.HorizontalChange), (int)e.HorizontalOffset, ScrollOrientation.HorizontalScroll));
            DrawAgain();
        }));
        return t;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); First(); }

    // Changes are shown a moment later, all together.

    internal void Stale()
    {
        if (!HasFace || _isStale) return;
        _isStale = true;
        Face.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, Fresh);
    }
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        _isStale = false;
        Stale();
    }
    internal override void Again() { if (HasFace) foreach (var v in _views.ToArray()) v.Later(); }
    /// <summary>Shows a cell again.</summary>
    internal void Show(DataGridViewCell c) { if (c.View is { } v) v.Later(); }
    /// <summary>What was changed is shown now, and everything has its place.</summary>
    internal void Settle()
    {
        if (!HasFace || _isSettling || !Face.Dispatcher.CheckAccess()) return;
        _isSettling = true;
        try { Fresh(); Face.UpdateLayout(); }
        finally { _isSettling = false; }
    }
    private void Fresh()
    {
        if (!_isStale) return;
        _isStale = false;
        var t = Table;
        _isShowing = true;
        try
        {
            t.HeadersVisibility = ColumnHeadersVisible ? RowHeadersVisible ? W.DataGridHeadersVisibility.All : W.DataGridHeadersVisibility.Column : RowHeadersVisible ? W.DataGridHeadersVisibility.Row : W.DataGridHeadersVisibility.None;
            var (right, below) = (AdvancedCellBorderStyle.Right != DataGridViewAdvancedCellBorderStyle.None, AdvancedCellBorderStyle.Bottom != DataGridViewAdvancedCellBorderStyle.None);
            t.GridLinesVisibility = right ? below ? W.DataGridGridLinesVisibility.All : W.DataGridGridLinesVisibility.Vertical : below ? W.DataGridGridLinesVisibility.Horizontal : W.DataGridGridLinesVisibility.None;
            Put(t, W.DataGrid.HorizontalGridLinesBrushProperty, GridColor);
            Put(t, W.DataGrid.VerticalGridLinesBrushProperty, GridColor);
            Put(t, W.Control.BackgroundProperty, BackgroundColor);
            if (BorderStyle == BorderStyle.None) t.BorderThickness = default; else t.ClearValue(W.Control.BorderThicknessProperty);
            t.SelectionMode = MultiSelect ? W.DataGridSelectionMode.Extended : W.DataGridSelectionMode.Single;
            t.SelectionUnit = SelectionMode switch { DataGridViewSelectionMode.FullRowSelect => W.DataGridSelectionUnit.FullRow, DataGridViewSelectionMode.RowHeaderSelect => W.DataGridSelectionUnit.CellOrRowHeader, _ => W.DataGridSelectionUnit.Cell };
            (t.CanUserReorderColumns, t.CanUserResizeColumns, t.CanUserResizeRows) = (AllowUserToOrderColumns, AllowUserToResizeColumns, AllowUserToResizeRows);
            t.RowHeaderWidth = RowHeadersWidth;
            t.HorizontalScrollBarVisibility = (ScrollBars & ScrollBars.Horizontal) != 0 ? W.ScrollBarVisibility.Auto : W.ScrollBarVisibility.Hidden;
            t.VerticalScrollBarVisibility = (ScrollBars & ScrollBars.Vertical) != 0 ? W.ScrollBarVisibility.Auto : W.ScrollBarVisibility.Hidden;

            if (!t.Columns.Select(c => ((FaceColumn)c).Of).SequenceEqual(InOrder))
            {
                t.Columns.Clear();
                foreach (var c in InOrder) { var f = new FaceColumn(c); f.Put(); t.Columns.Add(f); }
            }
            foreach (FaceColumn c in t.Columns) c.Put();
            t.FrozenColumnCount = InOrder.TakeWhile(c => c.Frozen).Count();

            DataGridViewRow[] now = [.. Rows.All.Where(r => r.Visible)];
            if (_shown.Count == 0 && now.Length > 100)
            {
                t.ItemsSource = null;
                foreach (var r in now) _shown.Add(r);
                t.ItemsSource = _shown;
            }
            // Rows that stay are not touched.
            var (from, end, least) = (0, 0, Math.Min(now.Length, _shown.Count));
            while (from < least && now[from] == _shown[from]) from++;
            while (end < least - from && now[^(end + 1)] == _shown[^(end + 1)]) end++;
            for (var i = _shown.Count - end - 1; i >= from; i--) _shown.RemoveAt(i);
            for (var i = from; i < now.Length - end; i++) _shown.Insert(i, now[i]);
            foreach (var r in _rowsInSight) Dress(r);
            foreach (var v in _views.ToArray()) v.Take();
        }
        finally { _isShowing = false; }
        ShowCurrent();
        ShowChoice();
        DrawAgain();
    }
    private static void Put(DependencyObject to, DependencyProperty what, Color color) { if (IsGiven(color)) to.SetValue(what, Looks.Of(color)); else to.ClearValue(what); }
    /// <summary>The colours of the system are those of the program here.</summary>
    internal static bool IsGiven(Color c) => c is { IsEmpty: false, IsSystemColor: false };
    private void Dress(W.DataGridRow row)
    {
        if (row.Item is not DataGridViewRow r) return;
        if (!Portable.Windows.Cells.On) row.MinHeight = r.Height;
        if (row.Header != r.HeaderCell) row.Header = r.HeaderCell;
    }
    /// <summary>The font that the app has given to a cell, or to something around it.</summary>
    internal Font? FontOf(DataGridViewCellStyle style) => style.Font == Font ? GivenFont : style.Font;

    // Which cell is meant.

    private static DataGridViewCell? CellOf(W.DataGridCellInfo i) => i.IsValid && i is { Item: DataGridViewRow { DataGridView: not null } r, Column: FaceColumn { Of.Index: >= 0 and var at } } && at < r.Cells.Count ? r.Cells[at] : null;
    private W.DataGridCellInfo InfoOf(DataGridViewCell c) => new(c.OwningRow!, Table.Columns.First(i => ((FaceColumn)i).Of == c.OwningColumn));
    private static DependencyObject? Above(DependencyObject o) => (o is Visual ? VisualTreeHelper.GetParent(o) : null) ?? LogicalTreeHelper.GetParent(o);
    private DataGridViewCell? Under(int x, int y) => HitTest(x, y) is { Type: DataGridViewHitTestType.Cell or DataGridViewHitTestType.ColumnHeader or DataGridViewHitTestType.RowHeader or DataGridViewHitTestType.TopLeftHeader } h ? CellAt(h.ColumnIndex, h.RowIndex) : null;
    public HitTestInfo HitTest(int x, int y)
    {
        if (!HasFace) return HitTestInfo.Nowhere;
        Settle();
        HitTestInfo At(DataGridViewHitTestType type, int column, int row) => new(type, column, row, CellAt(column, row) is { } c ? WhereIs(c).Location : default);
        for (var o = Face.InputHitTest(new(x, y)) as DependencyObject; o != null && o != Face; o = Above(o))
            switch (o)
            {
                case W.DataGridCell { Content: CellView { Cell: { } c } }: return At(DataGridViewHitTestType.Cell, c.ColumnIndex, c.RowIndex);
                case DataGridColumnHeader { Column: FaceColumn f }: return At(DataGridViewHitTestType.ColumnHeader, f.Of.Index, -1);
                case DataGridRowHeader { Content: DataGridViewRowHeaderCell c }: return At(DataGridViewHitTestType.RowHeader, -1, c.RowIndex);
                case W.Button { Command: RoutedCommand { Name: "SelectAll" } }: return At(DataGridViewHitTestType.TopLeftHeader, -1, -1);
                case W.Primitives.ScrollBar b: return At(b.Orientation == W.Orientation.Horizontal ? DataGridViewHitTestType.HorizontalScrollBar : DataGridViewHitTestType.VerticalScrollBar, -1, -1);
            }
        return HitTestInfo.Nowhere;
    }

    public sealed class HitTestInfo
    {
        internal HitTestInfo(DataGridViewHitTestType type, int column, int row, Point at) => (Type, ColumnIndex, RowIndex, ColumnX, RowY) = (type, column, row, at.X, at.Y);
        public static readonly HitTestInfo Nowhere = new(DataGridViewHitTestType.None, -1, -1, new(-1, -1));
        public int ColumnIndex { get; }
        public int RowIndex { get; }
        public int ColumnX { get; }
        public int RowY { get; }
        public DataGridViewHitTestType Type { get; }
        public override bool Equals(object? value) => value is HitTestInfo o && (Type, ColumnIndex, RowIndex) == (o.Type, o.ColumnIndex, o.RowIndex);
        public override int GetHashCode() => (Type, ColumnIndex, RowIndex).GetHashCode();
        public override string ToString() => $"{{ Type:{Type}, Column:{ColumnIndex}, Row:{RowIndex} }}";
    }

    // Where things are.

    internal Rectangle WhereIs(DataGridViewCell c, bool isCut = true)
    {
        Settle();
        if (!HasFace) return default;
        if (c is DataGridViewTopLeftHeaderCell) return ColumnHeadersVisible && RowHeadersVisible ? Rectangle.FromLTRB(0, 0, First(w => w.X), First(w => w.Y)) : default;
        return c.View?.Place is { } p ? Spot(p, isCut) : default;
        int First(Func<Point, int> of) => _views.Where(v => v.Place != null && v.Cell is not DataGridViewHeaderCell).Select(v => of(Spot(v.Place!, false).Location)).DefaultIfEmpty().Min();
    }
    /// <summary>Where an element is seen in the table, in whole dots.</summary>
    internal Rectangle Spot(FrameworkElement e, bool isCut)
    {
        if (!Face.IsAncestorOf(e) || e.Visibility == Visibility.Collapsed) return default;
        var r = e.TransformToAncestor(Face).TransformBounds(new(e.RenderSize));
        if (isCut) r.Intersect(new(Face.RenderSize));
        return r.IsEmpty || r.Width < 1 || r.Height < 1 ? default : Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top), (int)Math.Round(r.Right), (int)Math.Round(r.Bottom));
    }
    /// <summary>Where a part of a cell is, seen from the cell.</summary>
    internal Rectangle Within(DataGridViewCell c, FrameworkElement part)
    {
        if (c.View?.Place is not { } p || !p.IsAncestorOf(part)) return default;
        var r = part.TransformToAncestor(p).TransformBounds(new(part.RenderSize));
        return new((int)r.X, (int)r.Y, (int)Math.Ceiling(r.Width), (int)Math.Ceiling(r.Height));
    }
    public Rectangle GetCellDisplayRectangle(int columnIndex, int rowIndex, bool cutOverflow) => CellAt(columnIndex, rowIndex) is { } c ? WhereIs(c, cutOverflow) : throw new ArgumentOutOfRangeException(nameof(columnIndex));
    public Rectangle GetColumnDisplayRectangle(int columnIndex, bool cutOverflow)
    {
        var head = columnIndex < 0 ? Rows.Count > 0 ? WhereIs(Rows[Math.Max(0, FirstDisplayedScrollingRowIndex)].HeaderCell, cutOverflow) : default : WhereIs(Columns[columnIndex].HeaderCell, cutOverflow);
        if (head.IsEmpty && columnIndex >= 0) head = _views.Where(v => v.Cell?.OwningColumn == Columns[columnIndex] && v.Place != null).Select(v => Spot(v.Place!, cutOverflow)).FirstOrDefault(r => !r.IsEmpty);
        return head.IsEmpty ? default : new(head.X, 0, head.Width, Seen.Height);
    }
    public Rectangle GetRowDisplayRectangle(int rowIndex, bool cutOverflow)
    {
        Settle();
        var all = _views.Where(v => v.Cell?.OwningRow is { } r && r == Rows[rowIndex] && v.Place != null).Select(v => Spot(v.Place!, cutOverflow)).Where(r => !r.IsEmpty).ToList();
        return all.Count == 0 ? default : all.Aggregate(Rectangle.Union);
    }
    /// <summary>The room without the scroll bars.</summary>
    private System.Drawing.Size Seen => Scroller is { } s ? new((int)(s.ActualWidth - (s.ComputedVerticalScrollBarVisibility == Visibility.Visible ? SystemParameters.VerticalScrollBarWidth : 0)), (int)(s.ActualHeight - (s.ComputedHorizontalScrollBarVisibility == Visibility.Visible ? SystemParameters.HorizontalScrollBarHeight : 0))) : ClientSize;
    private W.ScrollViewer? Scroller
    {
        get
        {
            static W.ScrollViewer? Find(DependencyObject o)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i)!; if ((c as W.ScrollViewer ?? Find(c)) is { } s) return s; }
                return null;
            }
            return HasFace ? field ??= Find(Table) : null;
        }
    }
    public int FirstDisplayedScrollingRowIndex
    {
        get { Settle(); return Scroller is { } s && _shown.Count > 0 ? _shown[Math.Clamp((int)s.VerticalOffset, 0, _shown.Count - 1)].Index : -1; }
        set { var r = Rows[value]; Settle(); if (_shown.IndexOf(r) is var at and >= 0) Scroller?.ScrollToVerticalOffset(at); }
    }
    public int FirstDisplayedScrollingColumnIndex
    {
        get { Settle(); return InOrder.Where(c => c.Visible && !c.Frozen).FirstOrDefault(c => !WhereIs(c.HeaderCell).IsEmpty)?.Index ?? -1; }
        set { var c = Columns[value]; Settle(); Scroller?.ScrollToHorizontalOffset(InOrder.TakeWhile(i => i != c).Where(i => i.Visible && !i.Frozen).Sum(i => i.Width)); }
    }
    public DataGridViewCell? FirstDisplayedCell
    {
        get => FirstDisplayedScrollingRowIndex is >= 0 and var r && FirstDisplayedScrollingColumnIndex is >= 0 and var c ? this[c, r] : null;
        set { if (value == null) return; (FirstDisplayedScrollingRowIndex, FirstDisplayedScrollingColumnIndex) = (value.RowIndex, value.ColumnIndex); }
    }
    public int HorizontalScrollingOffset { get => (int)(Scroller?.HorizontalOffset ?? 0); set => Scroller?.ScrollToHorizontalOffset(value); }
    public int VerticalScrollingOffset => _shown.Take((int)(Scroller?.VerticalOffset ?? 0)).Sum(r => r.Height);
    private int InSight(IEnumerable<DataGridViewCell> heads, bool withParts, Func<Rectangle, bool> isWhole) => heads.Select(h => WhereIs(h, isCut: false)).Count(r => !r.IsEmpty && r.IntersectsWith(new(default, Seen)) && (withParts || isWhole(r)));
    public int DisplayedRowCount(bool includePartialRow) => InSight(_views.Select(v => v.Cell).OfType<DataGridViewCell>().Where(c => c is not DataGridViewHeaderCell).DistinctBy(c => c.OwningRow).ToArray(), includePartialRow, r => r.Bottom <= Seen.Height);
    public int DisplayedColumnCount(bool includePartialColumns) => InSight(Columns.All.Where(c => c.Visible).Select(c => c.HeaderCell), includePartialColumns, r => r.Right <= Seen.Width);

    // Widths and heights that fit.

    /// <summary>As long as nothing is seen, a share of the room is worked out here.</summary>
    internal int? WidthOf(DataGridViewColumn c)
    {
        if (c is { Fitted: null, InheritedAutoSizeMode: DataGridViewAutoSizeColumnMode.None or DataGridViewAutoSizeColumnMode.NotSet }) return null;
        if (HasFace) { Settle(); return null; }
        if (c.InheritedAutoSizeMode != DataGridViewAutoSizeColumnMode.Fill || !c.Visible) return null;
        var (shares, others) = (0f, 2 + (RowHeadersVisible ? RowHeadersWidth : 0));
        foreach (var i in InOrder.Where(i => i.Visible)) if (i.InheritedAutoSizeMode == DataGridViewAutoSizeColumnMode.Fill) shares += i.FillWeight; else others += i.Taken;
        return Math.Max(c.MinimumWidth, (int)((Width - others) * c.FillWeight / shares));
    }
    internal int Needed(DataGridViewColumn c, DataGridViewAutoSizeColumnMode mode)
    {
        var width = c.MinimumWidth;
        if (mode is not (DataGridViewAutoSizeColumnMode.AllCellsExceptHeader or DataGridViewAutoSizeColumnMode.DisplayedCellsExceptHeader)) width = Math.Max(width, c.HeaderCell.PreferredSize.Width + 12);
        if (mode != DataGridViewAutoSizeColumnMode.ColumnHeader) foreach (var r in Rows.All) width = Math.Max(width, r.Cells[c.Index].PreferredSize.Width);
        return width;
    }
    public void AutoResizeColumns() => AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
    public void AutoResizeColumns(DataGridViewAutoSizeColumnsMode autoSizeColumnsMode) { foreach (var c in Columns.All) AutoResizeColumn(c.Index, (DataGridViewAutoSizeColumnMode)autoSizeColumnsMode); }
    protected void AutoResizeColumns(DataGridViewAutoSizeColumnsMode autoSizeColumnsMode, bool fixedHeight) => AutoResizeColumns(autoSizeColumnsMode);
    public void AutoResizeColumn(int columnIndex) => AutoResizeColumn(columnIndex, DataGridViewAutoSizeColumnMode.AllCells);
    public void AutoResizeColumn(int columnIndex, DataGridViewAutoSizeColumnMode autoSizeColumnMode)
    {
        var c = Columns[columnIndex];
        if (HasFace) { c.Fitted = autoSizeColumnMode; Stale(); } else c.Width = Needed(c, autoSizeColumnMode);
    }
    protected void AutoResizeColumn(int columnIndex, DataGridViewAutoSizeColumnMode autoSizeColumnMode, bool fixedHeight) => AutoResizeColumn(columnIndex, autoSizeColumnMode);
    // Rows and headings are never lower than what is in them.
    public void AutoResizeRows() => AutoResizeRows(DataGridViewAutoSizeRowsMode.AllCells);
    public void AutoResizeRows(DataGridViewAutoSizeRowsMode autoSizeRowsMode) { foreach (var r in Rows.All) AutoResizeRow(r.Index); }
    public void AutoResizeRow(int rowIndex) => AutoResizeRow(rowIndex, DataGridViewAutoSizeRowMode.AllCells);
    public void AutoResizeRow(int rowIndex, DataGridViewAutoSizeRowMode autoSizeRowMode) => Rows[rowIndex].Height = Rows[rowIndex].Cells.All.Select(c => c.PreferredSize.Height).Prepend(RowTemplate.Height).Max();
    public void AutoResizeColumnHeadersHeight() => Stale();
    public void AutoResizeColumnHeadersHeight(int columnIndex) => Stale();
    public void AutoResizeRowHeadersWidth(DataGridViewRowHeadersWidthSizeMode rowHeadersWidthSizeMode) => RowHeadersWidth = Rows.All.Select(r => r.HeaderCell.PreferredSize.Width + 16).Prepend(41).Max();
    public void AutoResizeRowHeadersWidth(int rowIndex, DataGridViewRowHeadersWidthSizeMode rowHeadersWidthSizeMode) => RowHeadersWidth = Math.Max(41, Rows[rowIndex].HeaderCell.PreferredSize.Width + 16);

    // The current cell and what is chosen, in both directions.

    private void Later(Action how) => Face.Dispatcher.BeginInvoke(DispatcherPriority.Input, how);
    private void ShowCurrent()
    {
        if (!HasFace || _isStale) return;
        foreach (var v in _views.Where(v => v.Cell is DataGridViewRowHeaderCell).ToArray()) v.Later();
        if (CellOf(Table.CurrentCell) == _current) return;
        _isShowing = true;
        try
        {
            Table.CurrentCell = _current == null ? default : InfoOf(_current);
            if (_current != null) Table.ScrollIntoView(_current.OwningRow!, Table.CurrentCell.Column);
        }
        finally { _isShowing = false; }
    }
    /// <summary>The user goes to another cell.</summary>
    private void Moved()
    {
        if (_isShowing || CellOf(Table.CurrentCell) is not { } c || c == _current) return;
        var isTab = Keyboard.IsKeyDown(Key.Tab);
        // What a heading or one of these keys chooses comes from the face.
        var isMore = _pressedAt is DataGridViewHeaderCell || !isTab && (Keyboard.Modifiers & (System.Windows.Input.ModifierKeys.Shift | System.Windows.Input.ModifierKeys.Control)) != 0;
        if (!Go(c, choose: !isMore, byUser: !isTab)) Later(() => { ShowCurrent(); ShowChoice(); FocusCurrent(); });
    }
    internal void FocusCurrent()
    {
        if (EditingControl != null) EditingControl.Focus(); else (_current?.View?.Place ?? (IInputElement)Table).Focus();
    }
    private void ShowChoice()
    {
        if (!HasFace || _isStale) return;
        foreach (var v in _views) v.Dress();
        var t = Table;
        List<DataGridViewRow> rows = [.. ChosenRows.Of.Where(r => r.Visible)];
        List<DataGridViewCell> cells = t.SelectionUnit == W.DataGridSelectionUnit.FullRow ? [] : [.. ChosenCells.Of.Concat(ChosenColumns.Of.SelectMany(c => Rows.All.Select(r => r.Cells[c.Index]))).Where(c => c.Visible)];
        var chosen = rows.ToHashSet();
        if (chosen.SetEquals(t.SelectedItems.OfType<DataGridViewRow>()) && (t.SelectionUnit == W.DataGridSelectionUnit.FullRow || cells.ToHashSet().SetEquals(Alone(chosen)))) return;
        _isShowing = true;
        try
        {
            if (t.SelectedItems.Count > 0 || t.SelectedCells.Count > 0) t.UnselectAllCells();
            if (rows.Count == _shown.Count && rows.Count > 1) t.SelectAll();
            else if (t.SelectionMode == W.DataGridSelectionMode.Single) { if (rows.Count > 0) t.SelectedItem = rows[^1]; }
            else foreach (var r in rows) t.SelectedItems.Add(r);
            foreach (var c in cells) t.SelectedCells.Add(InfoOf(c));
        }
        finally { _isShowing = false; }
    }
    /// <summary>The cells that are chosen in the face, but not with their whole row.</summary>
    private IEnumerable<DataGridViewCell> Alone(HashSet<DataGridViewRow> rows) => Table.SelectedCells.Select(CellOf).OfType<DataGridViewCell>().Where(c => !rows.Contains(c.OwningRow!));
    /// <summary>The user chooses.</summary>
    private void Chose()
    {
        if (_isShowing) return;
        Choosing(() =>
        {
            var rows = Table.SelectedItems.OfType<DataGridViewRow>().ToHashSet();
            var cells = Table.SelectionUnit == W.DataGridSelectionUnit.FullRow ? [] : Alone(rows).ToHashSet();
            if (ChosenColumns.Of.Count > 0) { if (cells.SetEquals(ChosenColumns.Of.SelectMany(c => Rows.All.Select(r => r.Cells[c.Index])))) return; ChosenColumns.Clear(); }
            foreach (var r in ChosenRows.Of.ToArray()) if (!rows.Contains(r)) ChosenRows.Remove(r);
            foreach (var r in rows) ChosenRows.Add(r);
            foreach (var c in ChosenCells.Of.ToArray()) if (!cells.Contains(c)) ChosenCells.Remove(c);
            foreach (var c in cells) ChosenCells.Add(c);
        }, isSeen: true);
        foreach (var v in _views) v.Dress();
    }

    // The control in which a value is written stands in the place of the cell.

    private void ShowEditor(DataGridViewCell c, Control control)
    {
        if (!HasFace) return;
        Settle();
        if (c.View == null) { Table.ScrollIntoView(c.OwningRow!, InfoOf(c).Column); Face.UpdateLayout(); }
        if (c.View is not { } v) return;
        v.Host(_editorPlace ??= new(EditingPanel));
        if (ContainsFocus) control.Focus();
    }
    private void HideEditor() { if (_editorPlace?.Parent is CellView v) v.Host(null); }
    /// <summary>A key is pressed in that control. Some of them are for the table.</summary>
    internal bool Edited(Keys key)
    {
        if (EditingControl is not IDataGridViewEditingControl e || _current is not { } c) return false;
        var code = key & Keys.KeyCode;
        if (code is not (Keys.Escape or Keys.Enter or Keys.Tab or Keys.Up or Keys.Down or Keys.Left or Keys.Right) || e.EditingControlWantsInputKey(key, true)) return false;
        switch (code)
        {
            case Keys.Escape: return ProcessEscapeKey(key);
            case Keys.Enter: return ProcessEnterKey(key);
            case Keys.Up or Keys.Down: return Step(c, 0, code == Keys.Up ? -1 : 1);
            default: return Step(c, code == Keys.Left || code == Keys.Tab && (key & Keys.Shift) != 0 ? -1 : 1, 0, wraps: code == Keys.Tab);
        }
    }
    private bool Step(DataGridViewCell from, int columns, int rows, bool wraps = false)
    {
        var across = InOrder.FindAll(c => c.Visible);
        var (x, y) = (across.IndexOf(from.OwningColumn!) + columns, _shown.IndexOf(from.OwningRow!) + rows);
        if (wraps && (x < 0 || x >= across.Count)) (x, y) = (x < 0 ? across.Count - 1 : 0, y + columns);
        if (x < 0 || y < 0 || x >= across.Count || y >= _shown.Count) return false;
        Go(_shown[y].Cells[across[x].Index], byUser: !wraps);
        FocusCurrent();
        return true;
    }

    // Cells that the app draws.

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, string), bool> Own = [];
    /// <summary>Whether somebody else's class has its own way to do something.</summary>
    private static bool HasOwn(Type type, string method) => Own.GetOrAdd((type, method), static k =>
    {
        for (var t = k.Item1; t != null && t.Assembly != typeof(Control).Assembly; t = t.BaseType)
            if (t.GetMember(k.Item2, Reflection.MemberTypes.Method, Reflection.BindingFlags.Instance | Reflection.BindingFlags.Public | Reflection.BindingFlags.NonPublic | Reflection.BindingFlags.DeclaredOnly).Length > 0) return true;
        return false;
    });
    /// <summary>In a terminal the text is shown: a picture could not be read there.</summary>
    internal bool IsDrawn(DataGridViewCell c) => !Portable.Windows.Cells.On && (CellPainting != null || HasOwn(GetType(), nameof(OnCellPainting)) || HasOwn(c.GetType(), "Paint"));
    /// <summary>Lets the app draw a cell. It says whether it has done so.</summary>
    internal bool Draw(DataGridViewCell c, Graphics g, Rectangle bounds, Color ground, Color ink)
    {
        var style = c.InheritedStyle;
        var shown = c.GetEditedFormattedValue(c.RowIndex, DataGridViewDataErrorContexts.Formatting);
        if (!IsGiven(style.ForeColor)) style.ForeColor = IsGiven(style.BackColor) ? System.Drawing.SystemColors.ControlText : ink;
        if (!IsGiven(style.BackColor)) style.BackColor = ground;
        var lines = c is not DataGridViewHeaderCell ? AdvancedCellBorderStyle : c.RowIndex < 0 ? AdvancedColumnHeadersBorderStyle : AdvancedRowHeadersBorderStyle;
        var e = new DataGridViewCellPaintingEventArgs(this, g, bounds, bounds, c.RowIndex, c.ColumnIndex, c.State, c.Value, shown, c.ErrorText, style, lines, DataGridViewPaintParts.All);
        OnCellPainting(e);
        if (!e.Handled && HasOwn(c.GetType(), "Paint")) { c.PaintOn(e, bounds, DataGridViewPaintParts.All); e.Handled = true; }
        return e.Handled;
    }
    internal void Link(CellView v, bool isThere) { if (isThere) _views.Add(v); else _views.Remove(v); }
}

/// <summary>A column in the table of WPF.</summary>
internal sealed class FaceColumn : W.DataGridColumn
{
    public readonly DataGridViewColumn Of;
    private W.DataGridLength? _wanted;
    public FaceColumn(DataGridViewColumn of) => (Of, HeaderTemplate) = (of, CellView.Template);
    public void Put()
    {
        if (Header != Of.HeaderCell) Header = Of.HeaderCell;
        Visibility = Of.Visible ? Visibility.Visible : Visibility.Collapsed;
        CanUserResize = Of.Resizable != DataGridViewTriState.False;
        SortDirection = Of.HeaderCell.SortGlyphDirection switch { SortOrder.Ascending => ComponentModel.ListSortDirection.Ascending, SortOrder.Descending => ComponentModel.ListSortDirection.Descending, _ => null };
        MinWidth = Of.MinimumWidth;
        W.DataGridLength wanted = (Of.Fitted ?? Of.InheritedAutoSizeMode) switch
        {
            DataGridViewAutoSizeColumnMode.Fill => new(Of.FillWeight, W.DataGridLengthUnitType.Star),
            DataGridViewAutoSizeColumnMode.ColumnHeader => W.DataGridLength.SizeToHeader,
            DataGridViewAutoSizeColumnMode.AllCellsExceptHeader or DataGridViewAutoSizeColumnMode.DisplayedCellsExceptHeader => W.DataGridLength.SizeToCells,
            DataGridViewAutoSizeColumnMode.AllCells or DataGridViewAutoSizeColumnMode.DisplayedCells => W.DataGridLength.Auto,
            _ => new(Of.Taken),
        };
        // What the user has made of it stays until the app wants something else.
        if (_wanted != wanted) Width = (_wanted = wanted).Value;
    }
    /// <summary>Everything has its place now. Tells the width if it is another than before.</summary>
    public void Measured()
    {
        if (Visibility != Visibility.Visible || (int)Math.Round(ActualWidth) is not (> 0 and var now) || now == Of.Taken || Of.DataGridView is not { } grid) return;
        if (_wanted is { IsAbsolute: true }) _wanted = new(now);
        Of.Taken = now;
        grid.WidthChanged(Of);
    }
    protected override FrameworkElement GenerateElement(W.DataGridCell cell, object dataItem) => new CellView(this, cell);
    protected override FrameworkElement GenerateEditingElement(W.DataGridCell cell, object dataItem) => new CellView(this, cell);
    public override object? OnCopyingCellClipboardContent(object item) => item is DataGridViewRow { DataGridView: not null } r ? r.Cells[Of.Index].FormattedValue as string : null;
}

/// <summary>What is seen of one cell or heading: its value, what the app draws, or the control in which it is written.</summary>
internal sealed class CellView : W.Grid
{
    public static DataTemplate Template => field ??= new() { VisualTree = new(typeof(CellView)) };
    private readonly FaceColumn? _column;
    private bool _isStale;
    private object? _look;
    private DataGridView? _grid;
    private CellPicture? _drawn;
    private DataGridViewCellStyle? _style;
    /// <summary>The place in the table of WPF that it fills.</summary>
    public W.Control? Place { get; private set; }
    public DataGridViewCell? Cell { get; private set; }
    /// <summary>The element that shows the value.</summary>
    public FrameworkElement? Usual { get; private set; }
    /// <summary>Its button was pressed with the mouse, and the table does not know yet.</summary>
    public bool WasPressed;

    public CellView() : this(null, null) { }
    public CellView(FaceColumn? column, W.DataGridCell? place)
    {
        (_column, Place) = (column, place);
        DataContextChanged += (_, _) => Take();
        Loaded += (_, _) => Take();
        Unloaded += (_, _) => Leave();
        PreviewKeyDown += (_, e) => { if (IsHost && _grid?.Edited(Pressing.Of(e) | Pressing.Modifiers) == true) e.Handled = true; };
    }
    private void Leave()
    {
        if (Cell?.View == this) Cell.View = null;
        _grid?.Link(this, false);
    }
    public void Later()
    {
        if (_isStale) return;
        _isStale = true;
        Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => { if (_isStale) { _look = null; Take(); } });
    }

    /// <summary>Finds out which cell it shows now.</summary>
    public void Take()
    {
        _isStale = false;
        var now = DataContext switch
        {
            DataGridViewHeaderCell { DataGridView: not null } h => h,
            DataGridViewRow { DataGridView: not null } r when _column is { Of.Index: >= 0 and var at } && at < r.Cells.Count => r.Cells[at],
            _ => null,
        };
        if (now != Cell) { Leave(); (Cell, _look) = (now, null); }
        if (now == null) { Children.Clear(); return; }
        (now.View, _grid) = (this, now.DataGridView!);
        _grid.Link(this, true);
        if (Place == null) for (DependencyObject? o = this; o != null; o = VisualTreeHelper.GetParent(o)) if (o is DataGridColumnHeader or DataGridRowHeader) { Place = (W.Control)o; break; }
        Show(now, _grid);
    }
    private void Show(DataGridViewCell c, DataGridView grid)
    {
        if (IsHost) return;
        var style = c.InheritedStyle;
        var shown = grid.EditedValue(c, DataGridViewDataErrorContexts.Formatting) ?? c.Shown(ref style);
        var error = grid.ShowCellErrors ? c.ErrorText : "";
        var look = (shown, style, error, c.ReadOnly, grid.CurrentRow == c.OwningRow, grid.IsDrawn(c));
        if (!Equals(_look, look))
        {
            (_look, _style, WasPressed) = (look, style, false);
            Children.Clear();
            Children.Add(Usual = c.Look(shown, style));
            if (error != "") Children.Add(new W.TextBlock { Text = "!", FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.Firebrick, ToolTip = error, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
            _drawn = look.Item6 ? new CellPicture(this) : null;
            if (_drawn != null) Children.Add(_drawn);
        }
        Dress();
    }

    /// <summary>Gives its place the colours and the font that the app wants. Without them it looks as everywhere in the program.</summary>
    public void Dress()
    {
        if (Place is not { } p || Cell is not { DataGridView: { } grid } c || _style is not { } s) return;
        var isHead = c is DataGridViewHeaderCell;
        var isLit = !isHead && grid.IsChosen(c);
        var (back, fore) = isHead && grid.EnableHeadersVisualStyles ? default : isLit ? (s.SelectionBackColor, s.SelectionForeColor) : (s.BackColor, s.ForeColor);
        if (DataGridView.IsGiven(back)) p.Background = Looks.Of(back); else p.ClearValue(W.Control.BackgroundProperty);
        // On a colour of the app stand the letters of Windows, not those of the program: they may be light.
        if (DataGridView.IsGiven(fore)) p.Foreground = Looks.Of(fore); else if (DataGridView.IsGiven(back)) p.Foreground = Looks.Of(isLit ? System.Drawing.SystemColors.HighlightText : System.Drawing.SystemColors.ControlText); else p.ClearValue(W.Control.ForegroundProperty);
        if (grid.FontOf(s) is { } font) Looks.Put(p, font); else foreach (var f in Fonts) p.ClearValue(f);
        if (!isHead) p.ToolTip = grid.ShowCellToolTips && c.ToolTipText != "" ? c.ToolTipText : null;
        else if (c.OwningColumn?.ToolTipText is { Length: > 0 } tip) p.ToolTip = tip;
        if (isHead && c.RowIndex < 0 && !Portable.Windows.Cells.On) p.MinHeight = grid.ColumnHeadersHeight;
        if ((c.ContextMenuStrip ?? c.OwningRow?.ContextMenuStrip ?? c.OwningColumn?.ContextMenuStrip) is { } menu) p.ContextMenu = menu.Menu; else p.ClearValue(ContextMenuProperty);
        System.Windows.Automation.AutomationProperties.SetName(p, (Usual as W.TextBlock)?.Text is { Length: > 0 } text ? text : c.FormattedValue as string ?? "");
        _drawn?.InvalidateVisual();
    }
    private static readonly DependencyProperty[] Fonts = [W.Control.FontFamilyProperty, W.Control.FontSizeProperty, W.Control.FontWeightProperty, W.Control.FontStyleProperty];

    public bool IsHost { get; private set; }
    /// <summary>The control in which the value is written stands here, or goes away again.</summary>
    public void Host(Place? editor)
    {
        IsHost = editor != null;
        var room = ActualHeight; // The row stays as high as it is.
        Children.Clear();
        if (editor == null) { _look = null; Margin = default; Take(); return; }
        (editor.Parent as W.Panel)?.Children.Remove(editor);
        // It fills the cell up to its edges.
        if (Place is { } p) Margin = new(-p.Padding.Left, 0, -p.Padding.Right, 0);
        (editor.HorizontalAlignment, editor.VerticalAlignment, editor.MaxHeight) = (System.Windows.HorizontalAlignment.Stretch, VerticalAlignment.Stretch, room > 1 ? room : 20);
        Children.Add(editor);
    }

    /// <summary>The colour of the page that it lies on.</summary>
    public Color Ground
    {
        get
        {
            for (DependencyObject? o = this; o != null; o = VisualTreeHelper.GetParent(o))
            {
                var b = o switch { W.Control c => c.Background, W.Border c => c.Background, W.Panel c => c.Background, _ => null };
                var c1 = b switch { System.Windows.Media.SolidColorBrush s => s.Color, GradientBrush { GradientStops: { Count: > 0 } g } => g[0].Color, _ => default };
                if (c1.A > 200) return Color.FromArgb(c1.R, c1.G, c1.B);
            }
            return Color.White;
        }
    }
    public Color Ink => System.Windows.Documents.TextElement.GetForeground(this) is System.Windows.Media.SolidColorBrush { Color: var c } ? Color.FromArgb(c.R, c.G, c.B) : Color.Black;
}

/// <summary>What the app draws in a cell. It lies over the whole cell and needs no room itself. What it covers can still be used.</summary>
internal sealed class CellPicture : FrameworkElement
{
    private readonly CellView _of;
    public CellPicture(CellView of) => (_of, IsHitTestVisible) = (of, false);
    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize) => default;
    protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize) => finalSize;
    protected override void OnRender(DrawingContext drawingContext)
    {
        if (_of is not { Place: { } place, Cell: { DataGridView: { } grid } cell, Usual: { } usual } || !place.IsAncestorOf(this)) return;
        var bounds = grid.Spot(place, isCut: false);
        if (bounds is not { Width: > 0, Height: > 0 }) return;
        using var image = new Bitmap(bounds.Width, bounds.Height);
        bool isDrawn;
        using (var g = Graphics.FromImage(image))
        {
            g.TranslateTransform(-bounds.X, -bounds.Y);
            isDrawn = grid.Draw(cell, g, bounds, _of.Ground, _of.Ink);
        }
        usual.Opacity = isDrawn ? 0 : 1;
        var from = TransformToAncestor(place).Transform(default);
        if (isDrawn) drawingContext.DrawImage(Looks.Of(image), new(-from.X, -from.Y, bounds.Width, bounds.Height));
    }
}
