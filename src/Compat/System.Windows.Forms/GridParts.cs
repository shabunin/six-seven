using System.Collections;
using System.ComponentModel;
using System.Drawing;

namespace System.Windows.Forms;

using Size = System.Drawing.Size;

// What a table is made of: rows, columns, and lists of them. The cells and the table itself have their own files.

/// <summary>A part of a table: a row, a column or a cell.</summary>
public class DataGridViewElement
{
    public virtual DataGridViewElementStates State => DataGridViewElementStates.Visible;
    public DataGridView? DataGridView { get; internal set { if (field == value) return; field = value; OnDataGridViewChanged(); } }
    protected virtual void OnDataGridViewChanged() { }
    protected void RaiseCellClick(DataGridViewCellEventArgs e) => DataGridView?.Raise(e, isContent: false);
    protected void RaiseCellContentClick(DataGridViewCellEventArgs e) => DataGridView?.Raise(e, isContent: true);
    protected void RaiseCellValueChanged(DataGridViewCellEventArgs e) { if (DataGridView?.CellAt(e.ColumnIndex, e.RowIndex) is { } c) DataGridView.ValueChanged(c); }
    protected void RaiseDataError(DataGridViewDataErrorEventArgs e) => DataGridView?.Raise(e);
    private protected static DataGridViewElementStates States(bool shown, bool readOnly, bool selected, bool frozen, bool sizes, bool seen) =>
        (shown ? DataGridViewElementStates.Visible : 0) | (readOnly ? DataGridViewElementStates.ReadOnly : 0) | (selected ? DataGridViewElementStates.Selected : 0) |
        (frozen ? DataGridViewElementStates.Frozen : 0) | (sizes ? DataGridViewElementStates.Resizable : 0) | (seen ? DataGridViewElementStates.Displayed : 0);
}

/// <summary>A row or a column.</summary>
public class DataGridViewBand : DataGridViewElement, ICloneable, IDisposable
{
    private DataGridViewCellStyle? _style;
    private bool _readOnly;
    internal DataGridViewBand() { }
    /// <summary>What is seen of it has changed.</summary>
    private protected void Again() => DataGridView?.Stale();
    private protected void Set<T>(ref T field, T value) { if (EqualityComparer<T>.Default.Equals(field, value)) return; field = value; Again(); }

    public int Index { get; internal set; } = -1;
    public object? Tag { get; set; }
    protected bool IsRow => this is DataGridViewRow;
    public Type DefaultHeaderCellType { get; set; } = typeof(DataGridViewHeaderCell);
    public virtual ContextMenuStrip? ContextMenuStrip { get; set; }
    public bool HasDefaultCellStyle => _style != null;
    public virtual DataGridViewCellStyle DefaultCellStyle
    {
        get { if (_style == null) (_style = new()).Changed += Again; return _style; }
        set { _style?.Changed -= Again; _style = value; value?.Changed += Again; Again(); }
    }
    public virtual DataGridViewCellStyle? InheritedStyle => null;
    /// <summary>All its cells are read only. What was said of one of them before does not count any more.</summary>
    internal bool IsReadOnly => _readOnly;
    public virtual bool ReadOnly { get => _readOnly || DataGridView?.ReadOnly == true; set { if (_readOnly == value) return; Set(ref _readOnly, value); if (value) foreach (var c in Mine) c.IsLocked = false; } }
    private protected virtual IEnumerable<DataGridViewCell> Mine => [];
    /// <summary>One of its cells can be written in. The others stay as they are.</summary>
    internal void Open(DataGridViewCell cell) { if (!_readOnly) return; ReadOnly = false; foreach (var c in Mine) c.IsLocked = c != cell; }
    public virtual bool Frozen { get; set => Set(ref field, value); }
    public virtual bool Visible { get; set { if (field == value) return; field = value; DataGridView?.ShownChanged(this); } } = true;
    public virtual DataGridViewTriState Resizable { get; set => Set(ref field, value); }
    public virtual bool Selected { get => DataGridView?.IsChosen(this) == true; set => DataGridView?.Choose(this, value); }
    public virtual bool Displayed => Visible && DataGridView?.IsHandleCreated == true;
    public override DataGridViewElementStates State => States(Visible, ReadOnly, Selected, Frozen, Resizable != DataGridViewTriState.False, Displayed);
    public virtual object Clone()
    {
        var b = (DataGridViewBand)Activator.CreateInstance(GetType())!;
        if (HasDefaultCellStyle) b.DefaultCellStyle = DefaultCellStyle.Clone();
        (b._readOnly, b.Frozen, b.Resizable, b.Tag, b.ContextMenuStrip) = (_readOnly, Frozen, Resizable, Tag, ContextMenuStrip);
        if (!Visible) b.Visible = false;
        return b;
    }
    public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
    protected virtual void Dispose(bool disposing) { }
    public override string ToString() => $"{GetType().Name} {{ Index={Index} }}";
}

public class DataGridViewColumn : DataGridViewBand, IComponent
{
    private int _width = 100;
    public DataGridViewColumn() : this(null) { }
    public DataGridViewColumn(DataGridViewCell? cellTemplate) { CellTemplate = cellTemplate; HeaderCell = new(); }

    public virtual DataGridViewCell? CellTemplate { get; set { field = value; value?.OwningColumn = this; } }
    public Type? CellType => CellTemplate?.GetType();
    /// <summary>The cells of the rows that are there already.</summary>
    private protected IEnumerable<T> Cells<T>() where T : DataGridViewCell => DataGridView?.Rows.All.Select(r => r.Cells[Index]).OfType<T>() ?? [];
    private protected override IEnumerable<DataGridViewCell> Mine => Cells<DataGridViewCell>();
    internal DataGridViewCell NewCell() => (DataGridViewCell)(CellTemplate ?? throw new InvalidOperationException("A column needs a cell to make others like it.")).Clone();
    public DataGridViewColumnHeaderCell HeaderCell { get; set { field = value; value.OwningColumn = this; value.DataGridView = DataGridView; Again(); } }
    protected override void OnDataGridViewChanged() { base.OnDataGridViewChanged(); HeaderCell?.DataGridView = DataGridView; }
    public string Name { get; set { field = value ?? ""; Again(); } } = "";
    public string HeaderText { get => HeaderCell.Value as string ?? ""; set => HeaderCell.Value = value; }
    public string ToolTipText { get; set => Set(ref field, value ?? ""); } = "";
    public string DataPropertyName { get; set; } = "";
    public bool IsDataBound => false;
    public Type? ValueType { get; set; }
    public ISite? Site { get; set; }
    public event EventHandler? Disposed;

    /// <summary>One that has the width of what is in it, or a share of the room, is as wide as it is seen.</summary>
    public int Width { get => DataGridView?.WidthOf(this) ?? _width; set { value = Math.Max(value, MinimumWidth); if (_width == value && Fitted == null) return; (_width, Fitted) = (value, null); Again(); DataGridView?.WidthChanged(this); } }
    /// <summary>The width that it has in the table of WPF.</summary>
    internal int Taken { get => _width; set => _width = value; }
    /// <summary>It once got the width of what is in it.</summary>
    internal DataGridViewAutoSizeColumnMode? Fitted;
    public int MinimumWidth { get; set { ArgumentOutOfRangeException.ThrowIfLessThan(value, 2); Set(ref field, value); if (_width < value) Width = value; } } = 5;
    public float FillWeight { get; set { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value); Set(ref field, value); } } = 100;
    public DataGridViewAutoSizeColumnMode AutoSizeMode { get; set => Set(ref field, value); }
    public DataGridViewAutoSizeColumnMode InheritedAutoSizeMode => AutoSizeMode != DataGridViewAutoSizeColumnMode.NotSet ? AutoSizeMode : (DataGridViewAutoSizeColumnMode)(DataGridView?.AutoSizeColumnsMode ?? DataGridViewAutoSizeColumnsMode.None);
    public int DividerWidth { get; set; }
    internal int? AskedIndex;
    public int DisplayIndex { get => DataGridView?.InOrder.IndexOf(this) ?? AskedIndex ?? -1; set { AskedIndex = value; DataGridView?.MoveTo(this, value); } }
    /// <summary>What stands before a column that does not scroll does not scroll either.</summary>
    public override bool Frozen
    {
        get => base.Frozen;
        set
        {
            base.Frozen = value;
            if (DataGridView is not { } grid) return;
            var at = DisplayIndex;
            foreach (var c in value ? grid.InOrder.Take(at) : grid.InOrder.Skip(at + 1)) if (c.Frozen != value) c.Frozen = value;
        }
    }
    public DataGridViewColumnSortMode SortMode { get; set => Set(ref field, value); }
    public virtual int GetPreferredWidth(DataGridViewAutoSizeColumnMode autoSizeColumnMode, bool fixedHeight) => DataGridView?.Needed(this, autoSizeColumnMode) ?? _width;
    public override DataGridViewCellStyle? InheritedStyle => DataGridView?.StyleOf(this);
    protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) Disposed?.Invoke(this, EventArgs.Empty); }
    public override object Clone()
    {
        var c = (DataGridViewColumn)base.Clone();
        c.CellTemplate = (DataGridViewCell?)CellTemplate?.Clone();
        (c.Name, c.ToolTipText, c.DataPropertyName, c.ValueType) = (Name, ToolTipText, DataPropertyName, ValueType);
        (c._width, c.MinimumWidth, c.FillWeight, c.AutoSizeMode, c.SortMode, c.DividerWidth) = (_width, MinimumWidth, FillWeight, AutoSizeMode, SortMode, DividerWidth);
        c.HeaderCell = (DataGridViewColumnHeaderCell)HeaderCell.Clone();
        c.HeaderText = HeaderText;
        return c;
    }
    public override string ToString() => $"{GetType().Name} {{ Name={Name}, Index={Index} }}";
}

public class DataGridViewTextBoxColumn : DataGridViewColumn
{
    public DataGridViewTextBoxColumn() : base(new DataGridViewTextBoxCell()) => SortMode = DataGridViewColumnSortMode.Automatic;
    private DataGridViewTextBoxCell Cell => (DataGridViewTextBoxCell)CellTemplate!;
    public int MaxInputLength { get => Cell.MaxInputLength; set { Cell.MaxInputLength = value; foreach (var c in Cells<DataGridViewTextBoxCell>()) c.MaxInputLength = value; } }
    public new DataGridViewColumnSortMode SortMode { get => base.SortMode; set => base.SortMode = value; }
}

public class DataGridViewButtonColumn : DataGridViewColumn
{
    public DataGridViewButtonColumn() : base(new DataGridViewButtonCell()) { }
    private DataGridViewButtonCell Cell => (DataGridViewButtonCell)CellTemplate!;
    public string? Text { get; set => Set(ref field, value); }
    public FlatStyle FlatStyle { get => Cell.FlatStyle; set { Cell.FlatStyle = value; foreach (var c in Cells<DataGridViewButtonCell>()) c.FlatStyle = value; } }
    public bool UseColumnTextForButtonValue { get => Cell.UseColumnTextForButtonValue; set { Cell.UseColumnTextForButtonValue = value; foreach (var c in Cells<DataGridViewButtonCell>()) c.UseColumnTextForButtonValue = value; Again(); } }
    public override object Clone() { var c = (DataGridViewButtonColumn)base.Clone(); c.Text = Text; return c; }
}

public class DataGridViewLinkColumn : DataGridViewColumn
{
    public DataGridViewLinkColumn() : base(new DataGridViewLinkCell()) { }
    private DataGridViewLinkCell Cell => (DataGridViewLinkCell)CellTemplate!;
    public string? Text { get; set => Set(ref field, value); }
    public LinkBehavior LinkBehavior { get => Cell.LinkBehavior; set { Cell.LinkBehavior = value; foreach (var c in Cells<DataGridViewLinkCell>()) c.LinkBehavior = value; } }
    public bool TrackVisitedState { get => Cell.TrackVisitedState; set { Cell.TrackVisitedState = value; foreach (var c in Cells<DataGridViewLinkCell>()) c.TrackVisitedState = value; } }
    public bool UseColumnTextForLinkValue { get => Cell.UseColumnTextForLinkValue; set { Cell.UseColumnTextForLinkValue = value; foreach (var c in Cells<DataGridViewLinkCell>()) c.UseColumnTextForLinkValue = value; Again(); } }
    public override object Clone() { var c = (DataGridViewLinkColumn)base.Clone(); c.Text = Text; return c; }
}

public class DataGridViewCheckBoxColumn : DataGridViewColumn
{
    public DataGridViewCheckBoxColumn() : this(false) { }
    public DataGridViewCheckBoxColumn(bool threeState) : base(new DataGridViewCheckBoxCell(threeState)) { }
    private DataGridViewCheckBoxCell Cell => (DataGridViewCheckBoxCell)CellTemplate!;
    private void Each(Action<DataGridViewCheckBoxCell> how) { how(Cell); foreach (var c in Cells<DataGridViewCheckBoxCell>()) how(c); Again(); }
    public bool ThreeState { get => Cell.ThreeState; set => Each(c => c.ThreeState = value); }
    public object? TrueValue { get => Cell.TrueValue; set => Each(c => c.TrueValue = value); }
    public object? FalseValue { get => Cell.FalseValue; set => Each(c => c.FalseValue = value); }
    public object? IndeterminateValue { get => Cell.IndeterminateValue; set => Each(c => c.IndeterminateValue = value); }
    public FlatStyle FlatStyle { get => Cell.FlatStyle; set => Each(c => c.FlatStyle = value); }
}

public class DataGridViewImageColumn : DataGridViewColumn
{
    public DataGridViewImageColumn() : this(false) { }
    public DataGridViewImageColumn(bool valuesAreIcons) : base(new DataGridViewImageCell(valuesAreIcons)) { }
    private DataGridViewImageCell Cell => (DataGridViewImageCell)CellTemplate!;
    /// <summary>What is seen in cells without a picture of their own.</summary>
    public Image? Image { get; set => Set(ref field, value); }
    public Icon? Icon { get; set => Set(ref field, value); }
    public string Description { get => Cell.Description; set => Cell.Description = value; }
    public bool ValuesAreIcons { get => Cell.ValueIsIcon; set => Cell.ValueIsIcon = value; }
    public DataGridViewImageCellLayout ImageLayout { get => Cell.ImageLayout; set { Cell.ImageLayout = value; foreach (var c in Cells<DataGridViewImageCell>()) c.ImageLayout = value; Again(); } }
    public override object Clone() { var c = (DataGridViewImageColumn)base.Clone(); (c.Image, c.Icon) = (Image, Icon); return c; }
}

public class DataGridViewComboBoxColumn : DataGridViewColumn
{
    public DataGridViewComboBoxColumn() : base(new DataGridViewComboBoxCell()) { }
    private DataGridViewComboBoxCell Cell => (DataGridViewComboBoxCell)CellTemplate!;
    private void Each(Action<DataGridViewComboBoxCell> how) { how(Cell); foreach (var c in Cells<DataGridViewComboBoxCell>()) how(c); Again(); }
    public DataGridViewComboBoxCell.ObjectCollection Items => Cell.Items;
    /// <summary>What is in the list of the column is in those of its cells too.</summary>
    internal void ItemsChanged() { foreach (var c in Cells<DataGridViewComboBoxCell>()) c.TakeItems(Cell); Again(); }
    public object? DataSource { get => Cell.DataSource; set => Each(c => c.DataSource = value); }
    public string DisplayMember { get => Cell.DisplayMember; set => Each(c => c.DisplayMember = value); }
    public string ValueMember { get => Cell.ValueMember; set => Each(c => c.ValueMember = value); }
    public DataGridViewComboBoxDisplayStyle DisplayStyle { get => Cell.DisplayStyle; set => Each(c => c.DisplayStyle = value); }
    public bool DisplayStyleForCurrentCellOnly { get => Cell.DisplayStyleForCurrentCellOnly; set => Each(c => c.DisplayStyleForCurrentCellOnly = value); }
    public FlatStyle FlatStyle { get => Cell.FlatStyle; set => Each(c => c.FlatStyle = value); }
    public bool AutoComplete { get => Cell.AutoComplete; set => Each(c => c.AutoComplete = value); }
    public bool Sorted { get => Cell.Sorted; set => Each(c => c.Sorted = value); }
    public int DropDownWidth { get => Cell.DropDownWidth; set => Each(c => c.DropDownWidth = value); }
    public int MaxDropDownItems { get => Cell.MaxDropDownItems; set => Each(c => c.MaxDropDownItems = value); }
}

public class DataGridViewRow : DataGridViewBand
{
    public DataGridViewRow() { Cells = CreateCellsInstance(); HeaderCell = new(); }
    public DataGridViewCellCollection Cells { get; }
    private protected override IEnumerable<DataGridViewCell> Mine => Cells.All;
    protected virtual DataGridViewCellCollection CreateCellsInstance() => new(this);
    public DataGridViewRowHeaderCell HeaderCell { get; set { field = value; value.OwningRow = this; value.DataGridView = DataGridView; Again(); } }
    protected override void OnDataGridViewChanged() { base.OnDataGridViewChanged(); HeaderCell?.DataGridView = DataGridView; Cells?.Own(); }
    public int Height { get; set { value = Math.Max(value, MinimumHeight); if (field == value) return; Set(ref field, value); DataGridView?.HeightChanged(this); } } = 22;
    public int MinimumHeight { get; set { ArgumentOutOfRangeException.ThrowIfLessThan(value, 2); Set(ref field, value); if (Height < value) Height = value; } } = 3;
    public int DividerHeight { get; set; }
    public string ErrorText { get; set => Set(ref field, value ?? ""); } = "";
    public string GetErrorText(int rowIndex) => ErrorText;
    public object? DataBoundItem => null;
    /// <summary>The empty row at the end, where the user begins another one.</summary>
    public bool IsNewRow => DataGridView is { } g && g.NewRow == this;
    public override bool Visible { get => base.Visible; set { if (!value && IsNewRow) throw new InvalidOperationException("Uncommitted new row cannot be made invisible."); base.Visible = value; } }
    public override DataGridViewCellStyle? InheritedStyle => DataGridView?.StyleOf(this);
    public virtual DataGridViewElementStates GetState(int rowIndex) => State;
    public void CreateCells(DataGridView dataGridView)
    {
        ArgumentNullException.ThrowIfNull(dataGridView);
        if (DataGridView != null) throw new InvalidOperationException("The row stands in a table already.");
        Cells.Clear();
        foreach (DataGridViewColumn c in dataGridView.Columns) Cells.Add(c.NewCell());
    }
    public void CreateCells(DataGridView dataGridView, params object?[] values) { CreateCells(dataGridView); SetValues(values); }
    public bool SetValues(params object?[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        for (var i = 0; i < Math.Min(values.Length, Cells.Count); i++) Cells[i].Value = values[i];
        return values.Length <= Cells.Count;
    }
    public override object Clone()
    {
        var r = (DataGridViewRow)base.Clone();
        (r.MinimumHeight, r.Height, r.ErrorText, r.DividerHeight) = (MinimumHeight, Height, ErrorText, DividerHeight);
        r.HeaderCell = (DataGridViewRowHeaderCell)HeaderCell.Clone();
        foreach (DataGridViewCell c in Cells) r.Cells.Add((DataGridViewCell)c.Clone());
        return r;
    }
}

// The lists.

/// <summary>What the lists of a table have in common. What has the type of its things in its signature stands in the classes made of it.</summary>
public abstract class TableItems<T> : BaseCollection, IList where T : class
{
    private protected TableItems(IEnumerable<T> of) : base(new List<T>(of)) { }
    internal List<T> All => (List<T>)Inner;
    private protected virtual void Put(int index, T item) => throw new NotSupportedException();
    private protected virtual void Take(int index) => throw new NotSupportedException();
    private protected virtual void Change(int index, T item) => throw new NotSupportedException();
    public event CollectionChangeEventHandler? CollectionChanged;
    private protected void Say(CollectionChangeAction action, object? what) => CollectionChanged?.Invoke(this, new(action, what));
    bool IList.IsFixedSize => false;
    object? IList.this[int index] { get => All[index]; set => Change(index, (T)value!); }
    int IList.Add(object? value) { Put(All.Count, (T)value!); return All.IndexOf((T)value!); }
    void IList.Clear() { while (All.Count > 0) Take(All.Count - 1); }
    bool IList.Contains(object? value) => value is T i && All.Contains(i);
    int IList.IndexOf(object? value) => value is T i ? All.IndexOf(i) : -1;
    void IList.Insert(int index, object? value) => Put(index, (T)value!);
    void IList.Remove(object? value) { if (value is T i && All.IndexOf(i) is var at and >= 0) Take(at); }
    void IList.RemoveAt(int index) => Take(index);
}

public class DataGridViewCellCollection(DataGridViewRow dataGridViewRow) : TableItems<DataGridViewCell>([])
{
    /// <summary>Tells each cell where it stands. A row that is in no table has no columns.</summary>
    internal void Own()
    {
        var grid = dataGridViewRow.DataGridView;
        for (var i = 0; i < All.Count; i++) (All[i].OwningRow, All[i].OwningColumn, All[i].DataGridView) = (dataGridViewRow, grid != null && i < grid.Columns.Count ? grid.Columns[i] : null, grid);
    }
    internal void Set(int index, DataGridViewCell cell) { All.Insert(index, cell); Own(); }
    internal void Drop(int index) { var c = All[index]; All.RemoveAt(index); (c.OwningRow, c.OwningColumn, c.DataGridView) = (null, null, null); Own(); }
    private void Free() { if (dataGridViewRow.DataGridView != null) throw new InvalidOperationException("The cells of a row that stands in a table come and go with its columns."); }
    private protected override void Put(int index, DataGridViewCell item)
    {
        Free();
        if (item.OwningRow != null) throw new InvalidOperationException("The cell stands in a row already.");
        Set(index, item);
        Say(CollectionChangeAction.Add, item);
    }
    private protected override void Take(int index) { Free(); var c = All[index]; Drop(index); Say(CollectionChangeAction.Remove, c); }
    private protected override void Change(int index, DataGridViewCell item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var was = All[index];
        if (was == item) return;
        if (item.OwningRow != null) throw new InvalidOperationException("The cell stands in a row already.");
        All[index] = item;
        (was.OwningRow, was.OwningColumn) = (null, null);
        Own();
        dataGridViewRow.DataGridView?.Changed(was, item);
        was.DataGridView = null;
        Say(CollectionChangeAction.Refresh, item);
    }
    private int At(string name) => dataGridViewRow.DataGridView?.Columns.All.FindIndex(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is int i and >= 0 ? i : throw new ArgumentException($"Column named {name} cannot be found.", "columnName");
    public DataGridViewCell this[int index] { get => All[index]; set => Change(index, value); }
    public DataGridViewCell this[string columnName] { get => All[At(columnName)]; set => Change(At(columnName), value); }
    public virtual int Add(DataGridViewCell dataGridViewCell) { Put(Count, dataGridViewCell); return Count - 1; }
    public virtual void AddRange(params DataGridViewCell[] dataGridViewCells) { foreach (var c in dataGridViewCells) Add(c); }
    public virtual void Insert(int index, DataGridViewCell dataGridViewCell) => Put(index, dataGridViewCell);
    public virtual void Remove(DataGridViewCell cell) { if (IndexOf(cell) is var i and >= 0) Take(i); else throw new ArgumentException("The cell is not in this row.", nameof(cell)); }
    public virtual void RemoveAt(int index) => Take(index);
    public virtual void Clear() { Free(); while (All.Count > 0) Drop(All.Count - 1); }
    public virtual bool Contains(DataGridViewCell dataGridViewCell) => All.Contains(dataGridViewCell);
    public int IndexOf(DataGridViewCell dataGridViewCell) => All.IndexOf(dataGridViewCell);
    public void CopyTo(DataGridViewCell[] array, int index) => All.CopyTo(array, index);
}

public class DataGridViewColumnCollection(DataGridView dataGridView) : TableItems<DataGridViewColumn>([])
{
    protected DataGridView DataGridView => dataGridView;
    private void Number() { for (var i = 0; i < All.Count; i++) All[i].Index = i; }
    private protected override void Put(int index, DataGridViewColumn item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.DataGridView != null) throw new InvalidOperationException("Provided column already belongs to the DataGridView control.");
        if (item.CellTemplate == null) throw new InvalidOperationException("Column cannot be added because its CellType property is null.");
        if (index < 0 || index > Count) throw new ArgumentOutOfRangeException(nameof(index), $"There is no place {index} for a column.");
        dataGridView.Came(item, index < Count, () => { All.Insert(index, item); Number(); item.DataGridView = dataGridView; });
        Say(CollectionChangeAction.Add, item);
    }
    private protected override void Take(int index)
    {
        var c = All[index];
        dataGridView.Goes(c, () => { All.RemoveAt(index); Number(); (c.Index, c.DataGridView) = (-1, null); });
        Say(CollectionChangeAction.Remove, c);
    }
    public DataGridViewColumn this[int index] => All[index];
    public DataGridViewColumn? this[string columnName] => All.Find(c => string.Equals(c.Name, columnName, StringComparison.OrdinalIgnoreCase));
    public virtual int Add(DataGridViewColumn dataGridViewColumn) { Put(Count, dataGridViewColumn); return dataGridViewColumn.Index; }
    public virtual int Add(string? columnName, string? headerText) => Add(new DataGridViewTextBoxColumn { Name = columnName ?? "", HeaderText = headerText ?? "" });
    public virtual void AddRange(params DataGridViewColumn[] dataGridViewColumns) { foreach (var c in dataGridViewColumns) Add(c); }
    public virtual void Insert(int columnIndex, DataGridViewColumn dataGridViewColumn) => Put(columnIndex, dataGridViewColumn);
    public virtual void Remove(DataGridViewColumn dataGridViewColumn) { if (IndexOf(dataGridViewColumn) is var i and >= 0) Take(i); else throw new ArgumentException("The column is not in this table.", nameof(dataGridViewColumn)); }
    public virtual void Remove(string columnName) => Remove(this[columnName] ?? throw new ArgumentException($"Column named {columnName} cannot be found.", nameof(columnName)));
    public virtual void RemoveAt(int index) => Take(index);
    public virtual void Clear()
    {
        if (Count == 0) return;
        DataGridViewColumn[] all = [.. All];
        dataGridView.AllGo(all, () => { All.Clear(); foreach (var c in all) (c.Index, c.DataGridView) = (-1, null); });
        Say(CollectionChangeAction.Refresh, null);
    }
    public virtual bool Contains(DataGridViewColumn dataGridViewColumn) => All.Contains(dataGridViewColumn);
    public virtual bool Contains(string columnName) => this[columnName] != null;
    public int IndexOf(DataGridViewColumn dataGridViewColumn) => All.IndexOf(dataGridViewColumn);
    public void CopyTo(DataGridViewColumn[] array, int index) => All.CopyTo(array, index);

    private IEnumerable<DataGridViewColumn> Like(DataGridViewElementStates with, DataGridViewElementStates without = 0) => dataGridView.InOrder.Where(c => (c.State & with) == with && (c.State & without) == 0);
    public int GetColumnCount(DataGridViewElementStates includeFilter) => Like(includeFilter).Count();
    public int GetColumnsWidth(DataGridViewElementStates includeFilter) => Like(includeFilter).Sum(c => c.Width);
    public DataGridViewColumn? GetFirstColumn(DataGridViewElementStates includeFilter) => Like(includeFilter).FirstOrDefault();
    public DataGridViewColumn? GetFirstColumn(DataGridViewElementStates includeFilter, DataGridViewElementStates excludeFilter) => Like(includeFilter, excludeFilter).FirstOrDefault();
    public DataGridViewColumn? GetLastColumn(DataGridViewElementStates includeFilter, DataGridViewElementStates excludeFilter) => Like(includeFilter, excludeFilter).LastOrDefault();
    public DataGridViewColumn? GetNextColumn(DataGridViewColumn dataGridViewColumnStart, DataGridViewElementStates includeFilter, DataGridViewElementStates excludeFilter) => Like(includeFilter, excludeFilter).FirstOrDefault(c => c.DisplayIndex > dataGridViewColumnStart.DisplayIndex);
    public DataGridViewColumn? GetPreviousColumn(DataGridViewColumn dataGridViewColumnStart, DataGridViewElementStates includeFilter, DataGridViewElementStates excludeFilter) => Like(includeFilter, excludeFilter).LastOrDefault(c => c.DisplayIndex < dataGridViewColumnStart.DisplayIndex);
}

public class DataGridViewRowCollection(DataGridView dataGridView) : IList
{
    internal List<DataGridViewRow> All { get; } = [];
    protected DataGridView DataGridView => dataGridView;
    public event CollectionChangeEventHandler? CollectionChanged;
    protected virtual void OnCollectionChanged(CollectionChangeEventArgs e) => CollectionChanged?.Invoke(this, e);
    /// <summary>Behind the last row, but before the empty one of the user.</summary>
    private int End => dataGridView.NewRow is { } n ? n.Index : All.Count;
    private void Number() { for (var i = 0; i < All.Count; i++) All[i].Index = i; }

    internal void Put(int at, IReadOnlyCollection<DataGridViewRow> rows, bool isNew = false)
    {
        if (dataGridView.Columns.Count == 0) throw new InvalidOperationException("No row can be added to a DataGridView control that does not have columns. Columns must be added first.");
        if (at < 0 || at > All.Count) throw new ArgumentOutOfRangeException(nameof(at), $"There is no row {at}.");
        if (!isNew && at > End) throw new InvalidOperationException("No row can be inserted after the uncommitted new row.");
        foreach (var r in rows)
        {
            ArgumentNullException.ThrowIfNull(r, nameof(rows));
            if (r.DataGridView != null) throw new InvalidOperationException("Row provided already belongs to a DataGridView control.");
            if (r.Cells.Count > dataGridView.Columns.Count) throw new ArgumentException("The row has more cells than the table has columns.", nameof(rows));
            for (var i = r.Cells.Count; i < dataGridView.Columns.Count; i++) r.Cells.Add(dataGridView.Columns[i].NewCell());
        }
        dataGridView.Came(at, rows.Count, isNew, () =>
        {
            All.InsertRange(at, rows);
            Number();
            foreach (var r in rows) r.DataGridView = dataGridView;
        });
        OnCollectionChanged(new(rows.Count == 1 ? CollectionChangeAction.Add : CollectionChangeAction.Refresh, rows.Count == 1 ? rows.First() : null));
    }
    internal void Take(int at, int count)
    {
        var rows = All.GetRange(at, count);
        if (rows.Exists(r => r.IsNewRow)) throw new InvalidOperationException("Uncommitted new row cannot be deleted.");
        dataGridView.Goes(at, rows, () =>
        {
            All.RemoveRange(at, count);
            Number();
            foreach (var r in rows) (r.Index, r.DataGridView) = (-1, null);
        });
        OnCollectionChanged(new(count == 1 ? CollectionChangeAction.Remove : CollectionChangeAction.Refresh, count == 1 ? rows[0] : null));
    }
    /// <summary>Puts them in another order.</summary>
    internal void Order(IEnumerable<DataGridViewRow> rows) { DataGridViewRow[] now = [.. rows]; All.Clear(); All.AddRange(now); Number(); }

    public int Count => All.Count;
    public DataGridViewRow this[int index] => index >= 0 && index < All.Count ? All[index] : throw new ArgumentOutOfRangeException(nameof(index), $"There is no row {index}.");
    public DataGridViewRow SharedRow(int rowIndex) => this[rowIndex];
    public virtual int Add() => Add(1);
    public virtual int Add(int count) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count); var at = End; Insert(at, count); return at + count - 1; }
    public virtual int Add(params object?[] values) { var at = End; Insert(at, values); return at; }
    public virtual int Add(DataGridViewRow dataGridViewRow) { var at = End; Insert(at, dataGridViewRow); return at; }
    public virtual int AddCopy(int indexSource) => AddCopies(indexSource, 1);
    public virtual int AddCopies(int indexSource, int count) { var at = End; InsertCopies(indexSource, at, count); return at + count - 1; }
    public virtual void AddRange(params DataGridViewRow[] dataGridViewRows) => Put(End, dataGridViewRows);
    public virtual void Insert(int rowIndex, int count) => Put(rowIndex, [.. Enumerable.Range(0, count).Select(_ => dataGridView.Another())]);
    public virtual void Insert(int rowIndex, params object?[] values) { ArgumentNullException.ThrowIfNull(values); var r = dataGridView.Another(); r.SetValues(values); Put(rowIndex, [r]); }
    public virtual void Insert(int rowIndex, DataGridViewRow dataGridViewRow) => Put(rowIndex, [dataGridViewRow]);
    public virtual void InsertCopy(int indexSource, int indexDestination) => InsertCopies(indexSource, indexDestination, 1);
    public virtual void InsertCopies(int indexSource, int indexDestination, int count) { var of = this[indexSource]; Put(indexDestination, [.. Enumerable.Range(0, count).Select(_ => (DataGridViewRow)of.Clone())]); }
    public virtual void InsertRange(int rowIndex, params DataGridViewRow[] dataGridViewRows) => Put(rowIndex, dataGridViewRows);
    public virtual void Remove(DataGridViewRow dataGridViewRow) => RemoveAt(IndexOf(dataGridViewRow) is var i and >= 0 ? i : throw new ArgumentException("The row is not in this table.", nameof(dataGridViewRow)));
    public virtual void RemoveAt(int index) { _ = this[index]; Take(index, 1); }
    /// <summary>If the user may add rows, there is an empty one again afterwards.</summary>
    public virtual void Clear() => dataGridView.ClearRows();
    public virtual bool Contains(DataGridViewRow dataGridViewRow) => All.Contains(dataGridViewRow);
    public int IndexOf(DataGridViewRow dataGridViewRow) => All.IndexOf(dataGridViewRow);
    public void CopyTo(DataGridViewRow[] array, int index) => All.CopyTo(array, index);
    public void CopyTo(Array array, int index) => ((ICollection)All).CopyTo(array, index);
    public IEnumerator GetEnumerator() => All.GetEnumerator();

    private int Find(int from, int step, DataGridViewElementStates with, DataGridViewElementStates without = 0)
    {
        for (var i = from; i >= 0 && i < All.Count; i += step) if (All[i].State is var s && (s & with) == with && (s & without) == 0) return i;
        return -1;
    }
    public int GetFirstRow(DataGridViewElementStates includeFilter) => Find(0, 1, includeFilter);
    public int GetFirstRow(DataGridViewElementStates includeFilter, DataGridViewElementStates excludeFilter) => Find(0, 1, includeFilter, excludeFilter);
    public int GetLastRow(DataGridViewElementStates includeFilter) => Find(All.Count - 1, -1, includeFilter);
    public int GetNextRow(int indexStart, DataGridViewElementStates includeFilter) => Find(indexStart + 1, 1, includeFilter);
    public int GetNextRow(int indexStart, DataGridViewElementStates includeFilter, DataGridViewElementStates excludeFilter) => Find(indexStart + 1, 1, includeFilter, excludeFilter);
    public int GetPreviousRow(int indexStart, DataGridViewElementStates includeFilter) => Find(indexStart - 1, -1, includeFilter);
    public int GetPreviousRow(int indexStart, DataGridViewElementStates includeFilter, DataGridViewElementStates excludeFilter) => Find(indexStart - 1, -1, includeFilter, excludeFilter);
    public int GetRowCount(DataGridViewElementStates includeFilter) => All.Count(r => (r.State & includeFilter) == includeFilter);
    public int GetRowsHeight(DataGridViewElementStates includeFilter) => All.Where(r => (r.State & includeFilter) == includeFilter).Sum(r => r.Height);
    public virtual DataGridViewElementStates GetRowState(int rowIndex) => this[rowIndex].State;

    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;
    bool IList.IsFixedSize => false;
    bool IList.IsReadOnly => false;
    object? IList.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
    int IList.Add(object? value) => Add((DataGridViewRow)value!);
    bool IList.Contains(object? value) => value is DataGridViewRow r && Contains(r);
    int IList.IndexOf(object? value) => value is DataGridViewRow r ? IndexOf(r) : -1;
    void IList.Insert(int index, object? value) => Insert(index, (DataGridViewRow)value!);
    void IList.Remove(object? value) => Remove((DataGridViewRow)value!);
}

public class DataGridViewSelectedCellCollection : TableItems<DataGridViewCell>
{
    internal DataGridViewSelectedCellCollection(IEnumerable<DataGridViewCell> all) : base(all) { }
    public DataGridViewCell this[int index] => All[index];
    public bool Contains(DataGridViewCell dataGridViewCell) => All.Contains(dataGridViewCell);
    public void CopyTo(DataGridViewCell[] array, int index) => All.CopyTo(array, index);
}
public class DataGridViewSelectedRowCollection : TableItems<DataGridViewRow>
{
    internal DataGridViewSelectedRowCollection(IEnumerable<DataGridViewRow> all) : base(all) { }
    public DataGridViewRow this[int index] => All[index];
    public bool Contains(DataGridViewRow dataGridViewRow) => All.Contains(dataGridViewRow);
    public void CopyTo(DataGridViewRow[] array, int index) => All.CopyTo(array, index);
}
public class DataGridViewSelectedColumnCollection : TableItems<DataGridViewColumn>
{
    internal DataGridViewSelectedColumnCollection(IEnumerable<DataGridViewColumn> all) : base(all) { }
    public DataGridViewColumn this[int index] => All[index];
    public bool Contains(DataGridViewColumn dataGridViewColumn) => All.Contains(dataGridViewColumn);
    public void CopyTo(DataGridViewColumn[] array, int index) => All.CopyTo(array, index);
}
