using System.ComponentModel;
using System.Drawing;
using System.Globalization;

namespace System.Windows.Forms;

using Color = System.Drawing.Color;

// The small things of the table, with the numbers that compiled code has for them.

public enum DataGridViewAdvancedCellBorderStyle { NotSet = 0, None = 1, Single = 2, Inset = 3, InsetDouble = 4, Outset = 5, OutsetDouble = 6, OutsetPartial = 7 }
public enum DataGridViewAutoSizeColumnMode { NotSet = 0, None = 1, ColumnHeader = 2, AllCellsExceptHeader = 4, AllCells = 6, DisplayedCellsExceptHeader = 8, DisplayedCells = 10, Fill = 16 }
public enum DataGridViewAutoSizeColumnsMode { None = 1, ColumnHeader = 2, AllCellsExceptHeader = 4, AllCells = 6, DisplayedCellsExceptHeader = 8, DisplayedCells = 10, Fill = 16 }
public enum DataGridViewAutoSizeRowMode { RowHeader = 1, AllCellsExceptHeader = 2, AllCells = 3 }
public enum DataGridViewAutoSizeRowsMode { None = 0, AllHeaders = 5, AllCellsExceptHeaders = 6, AllCells = 7, DisplayedHeaders = 9, DisplayedCellsExceptHeaders = 10, DisplayedCells = 11 }
public enum DataGridViewCellBorderStyle { Custom = 0, Single = 1, Raised = 2, Sunken = 3, None = 4, SingleVertical = 5, RaisedVertical = 6, SunkenVertical = 7, SingleHorizontal = 8, RaisedHorizontal = 9, SunkenHorizontal = 10 }
[Flags] public enum DataGridViewCellStyleScopes { None = 0, Cell = 1, Column = 2, Row = 4, DataGridView = 8, ColumnHeaders = 16, RowHeaders = 32, Rows = 64, AlternatingRows = 128 }
public enum DataGridViewClipboardCopyMode { Disable = 0, EnableWithAutoHeaderText = 1, EnableWithoutHeaderText = 2, EnableAlwaysIncludeHeaderText = 3 }
public enum DataGridViewColumnHeadersHeightSizeMode { EnableResizing = 0, DisableResizing = 1, AutoSize = 2 }
public enum DataGridViewColumnSortMode { NotSortable = 0, Automatic = 1, Programmatic = 2 }
public enum DataGridViewComboBoxDisplayStyle { ComboBox = 0, DropDownButton = 1, Nothing = 2 }
public enum DataGridViewContentAlignment { NotSet = 0, TopLeft = 1, TopCenter = 2, TopRight = 4, MiddleLeft = 16, MiddleCenter = 32, MiddleRight = 64, BottomLeft = 256, BottomCenter = 512, BottomRight = 1024 }
[Flags] public enum DataGridViewDataErrorContexts { Formatting = 1, Display = 2, PreferredSize = 4, RowDeletion = 8, Parsing = 256, Commit = 512, InitialValueRestoration = 1024, LeaveControl = 2048, CurrentCellChange = 4096, Scroll = 8192, ClipboardContent = 16384 }
public enum DataGridViewEditMode { EditOnEnter = 0, EditOnKeystroke = 1, EditOnKeystrokeOrF2 = 2, EditOnF2 = 3, EditProgrammatically = 4 }
[Flags] public enum DataGridViewElementStates { None = 0, Displayed = 1, Frozen = 2, ReadOnly = 4, Resizable = 8, ResizableSet = 16, Selected = 32, Visible = 64 }
public enum DataGridViewHeaderBorderStyle { Custom = 0, Single = 1, Raised = 2, Sunken = 3, None = 4 }
public enum DataGridViewHitTestType { None = 0, Cell = 1, ColumnHeader = 2, RowHeader = 3, TopLeftHeader = 4, HorizontalScrollBar = 5, VerticalScrollBar = 6 }
public enum DataGridViewImageCellLayout { NotSet = 0, Normal = 1, Stretch = 2, Zoom = 3 }
[Flags] public enum DataGridViewPaintParts { None = 0, Background = 1, Border = 2, ContentBackground = 4, ContentForeground = 8, ErrorIcon = 16, Focus = 32, SelectionBackground = 64, All = 127 }
public enum DataGridViewRowHeadersWidthSizeMode { EnableResizing = 0, DisableResizing = 1, AutoSizeToAllHeaders = 2, AutoSizeToDisplayedHeaders = 3, AutoSizeToFirstHeader = 4 }
public enum DataGridViewSelectionMode { CellSelect = 0, FullRowSelect = 1, FullColumnSelect = 2, RowHeaderSelect = 3, ColumnHeaderSelect = 4 }
public enum DataGridViewTriState { NotSet = 0, True = 1, False = 2 }
public enum LinkBehavior { SystemDefault = 0, AlwaysUnderline = 1, HoverUnderline = 2, NeverUnderline = 3 }

/// <summary>What lines the four edges of a cell have.</summary>
public sealed class DataGridViewAdvancedBorderStyle : ICloneable
{
    public DataGridViewAdvancedCellBorderStyle All { get => Top == Left && Top == Right && Top == Bottom ? Top : DataGridViewAdvancedCellBorderStyle.NotSet; set => Top = Left = Right = Bottom = value; }
    public DataGridViewAdvancedCellBorderStyle Top { get; set; } = DataGridViewAdvancedCellBorderStyle.None;
    public DataGridViewAdvancedCellBorderStyle Left { get; set; } = DataGridViewAdvancedCellBorderStyle.None;
    public DataGridViewAdvancedCellBorderStyle Right { get; set; } = DataGridViewAdvancedCellBorderStyle.None;
    public DataGridViewAdvancedCellBorderStyle Bottom { get; set; } = DataGridViewAdvancedCellBorderStyle.None;
    object ICloneable.Clone() => MemberwiseClone();
    public override bool Equals(object? other) => other is DataGridViewAdvancedBorderStyle o && (Top, Left, Right, Bottom) == (o.Top, o.Left, o.Right, o.Bottom);
    public override int GetHashCode() => (Top, Left, Right, Bottom).GetHashCode();
    public override string ToString() => $"DataGridViewAdvancedBorderStyle {{ All={All}, Left={Left}, Right={Right}, Top={Top}, Bottom={Bottom} }}";
}

/// <summary>How cells look. What is not given here comes from the row, the column or the table.</summary>
public class DataGridViewCellStyle : ICloneable
{
    private string? _format;
    private (bool IsGiven, object? Value) _null, _sourceNull;
    /// <summary>One style can stand in several places.</summary>
    internal event Action? Changed;

    public DataGridViewCellStyle() { }
    public DataGridViewCellStyle(DataGridViewCellStyle dataGridViewCellStyle) { ArgumentNullException.ThrowIfNull(dataGridViewCellStyle); ApplyStyle(dataGridViewCellStyle); Tag = dataGridViewCellStyle.Tag; }

    private void Set<T>(ref T field, T value) { if (EqualityComparer<T>.Default.Equals(field, value)) return; field = value; Changed?.Invoke(); }
    public DataGridViewContentAlignment Alignment { get; set => Set(ref field, value); }
    public Color BackColor { get; set => Set(ref field, value); }
    public Color ForeColor { get; set => Set(ref field, value); }
    public Color SelectionBackColor { get; set => Set(ref field, value); }
    public Color SelectionForeColor { get; set => Set(ref field, value); }
    public Font? Font { get; set => Set(ref field, value); }
    public string Format { get => _format ?? ""; set => Set(ref _format, value); }
    public IFormatProvider FormatProvider { get => field ?? CultureInfo.CurrentCulture; set { field = value; Changed?.Invoke(); } }
    public object? NullValue { get => _null.IsGiven ? _null.Value : ""; set => Set(ref _null, (true, value)); }
    public object? DataSourceNullValue { get => _sourceNull.IsGiven ? _sourceNull.Value : DBNull.Value; set => Set(ref _sourceNull, (true, value)); }
    public Padding Padding { get; set => Set(ref field, value); }
    public DataGridViewTriState WrapMode { get; set => Set(ref field, value); }
    public object? Tag { get; set; }
    public bool IsNullValueDefault => !_null.IsGiven || _null.Value is "";
    public bool IsDataSourceNullValueDefault => !_sourceNull.IsGiven || _sourceNull.Value == DBNull.Value;
    public bool IsFormatProviderDefault => ReferenceEquals(FormatProvider, CultureInfo.CurrentCulture);

    /// <summary>Takes from another style what is given there.</summary>
    public virtual void ApplyStyle(DataGridViewCellStyle dataGridViewCellStyle)
    {
        var s = dataGridViewCellStyle;
        ArgumentNullException.ThrowIfNull(s, nameof(dataGridViewCellStyle));
        if (s.Alignment != DataGridViewContentAlignment.NotSet) Alignment = s.Alignment;
        if (!s.BackColor.IsEmpty) BackColor = s.BackColor;
        if (!s.ForeColor.IsEmpty) ForeColor = s.ForeColor;
        if (!s.SelectionBackColor.IsEmpty) SelectionBackColor = s.SelectionBackColor;
        if (!s.SelectionForeColor.IsEmpty) SelectionForeColor = s.SelectionForeColor;
        if (s.Font != null) Font = s.Font;
        if (!string.IsNullOrEmpty(s._format)) Format = s._format;
        if (!s.IsFormatProviderDefault) FormatProvider = s.FormatProvider;
        if (s._null.IsGiven) NullValue = s.NullValue;
        if (s._sourceNull.IsGiven) DataSourceNullValue = s.DataSourceNullValue;
        if (s.Padding != Padding.Empty) Padding = s.Padding;
        if (s.WrapMode != DataGridViewTriState.NotSet) WrapMode = s.WrapMode;
        if (s.Tag != null) Tag = s.Tag;
    }
    public virtual DataGridViewCellStyle Clone() => new(this);
    object ICloneable.Clone() => Clone();
    private (object?, object?, object?, object?) All => ((Alignment, BackColor, ForeColor, SelectionBackColor, SelectionForeColor), (Font, Format), (NullValue, DataSourceNullValue), (Padding, WrapMode, Tag));
    public override bool Equals(object? o) => o is DataGridViewCellStyle s && All.Equals(s.All);
    public override int GetHashCode() => All.GetHashCode();
    public override string ToString() => $"DataGridViewCellStyle {{ BackColor={BackColor}, ForeColor={ForeColor}, Alignment={Alignment}, Format={Format} }}";
}

// What its events tell.

public class ConvertEventArgs(object? value, Type? desiredType) : EventArgs
{
    public object? Value { get; set; } = value;
    public Type? DesiredType => desiredType;
}
public class QuestionEventArgs(bool response) : EventArgs { public QuestionEventArgs() : this(false) { } public bool Response { get; set; } = response; }
public class DataGridViewCellEventArgs(int columnIndex, int rowIndex) : EventArgs { public int ColumnIndex => columnIndex; public int RowIndex => rowIndex; }
public class DataGridViewCellCancelEventArgs(int columnIndex, int rowIndex) : CancelEventArgs { public int ColumnIndex => columnIndex; public int RowIndex => rowIndex; }
public class DataGridViewCellMouseEventArgs(int columnIndex, int rowIndex, int localX, int localY, MouseEventArgs e) : MouseEventArgs(e.Button, e.Clicks, localX, localY, e.Delta) { public int ColumnIndex => columnIndex; public int RowIndex => rowIndex; }
public class DataGridViewCellValueEventArgs(int columnIndex, int rowIndex) : EventArgs { public int ColumnIndex => columnIndex; public int RowIndex => rowIndex; public object? Value { get; set; } }
public class DataGridViewCellValidatingEventArgs : CancelEventArgs
{
    internal DataGridViewCellValidatingEventArgs(int column, int row, object? shown) => (ColumnIndex, RowIndex, FormattedValue) = (column, row, shown);
    public int ColumnIndex { get; }
    public int RowIndex { get; }
    public object? FormattedValue { get; }
}
public class DataGridViewCellFormattingEventArgs(int columnIndex, int rowIndex, object? value, Type? desiredType, DataGridViewCellStyle? cellStyle) : ConvertEventArgs(value, desiredType)
{
    public int ColumnIndex => columnIndex;
    public int RowIndex => rowIndex;
    public DataGridViewCellStyle? CellStyle { get; set; } = cellStyle;
    public bool FormattingApplied { get; set; }
}
public class DataGridViewCellParsingEventArgs(int rowIndex, int columnIndex, object? value, Type? desiredType, DataGridViewCellStyle? inheritedCellStyle) : ConvertEventArgs(value, desiredType)
{
    public int RowIndex => rowIndex;
    public int ColumnIndex => columnIndex;
    public DataGridViewCellStyle? InheritedCellStyle { get; set; } = inheritedCellStyle;
    public bool ParsingApplied { get; set; }
}
public class DataGridViewCellPaintingEventArgs(DataGridView dataGridView, Graphics graphics, Rectangle clipBounds, Rectangle cellBounds, int rowIndex, int columnIndex, DataGridViewElementStates cellState, object? value, object? formattedValue,
    string? errorText, DataGridViewCellStyle cellStyle, DataGridViewAdvancedBorderStyle? advancedBorderStyle, DataGridViewPaintParts paintParts) : HandledEventArgs
{
    public Graphics Graphics => graphics;
    public Rectangle ClipBounds => clipBounds;
    public Rectangle CellBounds => cellBounds;
    public int RowIndex => rowIndex;
    public int ColumnIndex => columnIndex;
    public DataGridViewElementStates State => cellState;
    public object? Value => value;
    public object? FormattedValue => formattedValue;
    public string? ErrorText => errorText;
    public DataGridViewCellStyle CellStyle => cellStyle;
    public DataGridViewAdvancedBorderStyle? AdvancedBorderStyle => advancedBorderStyle;
    public DataGridViewPaintParts PaintParts => paintParts;
    public void Paint(Rectangle clipBounds, DataGridViewPaintParts paintParts) => dataGridView.CellAt(columnIndex, rowIndex)?.PaintOn(this, clipBounds, paintParts);
    public void PaintBackground(Rectangle clipBounds, bool cellsPaintSelectionBackground) => Paint(clipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border | (cellsPaintSelectionBackground ? DataGridViewPaintParts.SelectionBackground : 0));
    public void PaintContent(Rectangle clipBounds) => Paint(clipBounds, DataGridViewPaintParts.ContentBackground | DataGridViewPaintParts.ContentForeground | DataGridViewPaintParts.ErrorIcon);
}
public class DataGridViewCellStateChangedEventArgs(DataGridViewCell dataGridViewCell, DataGridViewElementStates stateChanged) : EventArgs { public DataGridViewCell Cell => dataGridViewCell; public DataGridViewElementStates StateChanged => stateChanged; }
public class DataGridViewCellStyleContentChangedEventArgs : EventArgs
{
    internal DataGridViewCellStyleContentChangedEventArgs(DataGridViewCellStyle style, DataGridViewCellStyleScopes where) => (CellStyle, CellStyleScope) = (style, where);
    public DataGridViewCellStyle CellStyle { get; }
    public DataGridViewCellStyleScopes CellStyleScope { get; }
}
public class DataGridViewCellErrorTextNeededEventArgs : DataGridViewCellEventArgs { internal DataGridViewCellErrorTextNeededEventArgs(int column, int row, string text) : base(column, row) => ErrorText = text; public string ErrorText { get; set; } }
public class DataGridViewCellToolTipTextNeededEventArgs : DataGridViewCellEventArgs { internal DataGridViewCellToolTipTextNeededEventArgs(int column, int row, string text) : base(column, row) => ToolTipText = text; public string ToolTipText { get; set; } }
public class DataGridViewCellContextMenuStripNeededEventArgs(int columnIndex, int rowIndex) : DataGridViewCellEventArgs(columnIndex, rowIndex) { public ContextMenuStrip? ContextMenuStrip { get; set; } }
public class DataGridViewDataErrorEventArgs(Exception? exception, int columnIndex, int rowIndex, DataGridViewDataErrorContexts context) : DataGridViewCellCancelEventArgs(columnIndex, rowIndex)
{
    public Exception? Exception => exception;
    public DataGridViewDataErrorContexts Context => context;
    public bool ThrowException { get; set; }
}
public class DataGridViewEditingControlShowingEventArgs(Control control, DataGridViewCellStyle cellStyle) : EventArgs { public Control Control => control; public DataGridViewCellStyle CellStyle { get; set; } = cellStyle; }
public class DataGridViewColumnEventArgs(DataGridViewColumn dataGridViewColumn) : EventArgs { public DataGridViewColumn Column => dataGridViewColumn; }
public class DataGridViewColumnStateChangedEventArgs(DataGridViewColumn dataGridViewColumn, DataGridViewElementStates stateChanged) : EventArgs { public DataGridViewColumn Column => dataGridViewColumn; public DataGridViewElementStates StateChanged => stateChanged; }
public class DataGridViewColumnDividerDoubleClickEventArgs(int columnIndex, HandledMouseEventArgs e) : HandledMouseEventArgs(e.Button, e.Clicks, e.X, e.Y, e.Delta, e.Handled) { public int ColumnIndex => columnIndex; }
public class DataGridViewAutoSizeColumnModeEventArgs(DataGridViewColumn? dataGridViewColumn, DataGridViewAutoSizeColumnMode previousMode) : EventArgs { public DataGridViewColumn? Column => dataGridViewColumn; public DataGridViewAutoSizeColumnMode PreviousMode => previousMode; }
public class DataGridViewAutoSizeColumnsModeEventArgs(DataGridViewAutoSizeColumnMode[]? previousModes) : EventArgs { public DataGridViewAutoSizeColumnMode[]? PreviousModes => previousModes; }
public class DataGridViewAutoSizeModeEventArgs(bool previousModeAutoSized) : EventArgs { public bool PreviousModeAutoSized => previousModeAutoSized; }
public class DataGridViewBindingCompleteEventArgs(ListChangedType listChangedType) : EventArgs { public ListChangedType ListChangedType => listChangedType; }
public class DataGridViewRowEventArgs(DataGridViewRow dataGridViewRow) : EventArgs { public DataGridViewRow Row => dataGridViewRow; }
public class DataGridViewRowCancelEventArgs(DataGridViewRow? dataGridViewRow) : CancelEventArgs { public DataGridViewRow? Row => dataGridViewRow; }
public class DataGridViewRowsAddedEventArgs(int rowIndex, int rowCount) : EventArgs { public int RowIndex => rowIndex; public int RowCount => rowCount; }
public class DataGridViewRowsRemovedEventArgs(int rowIndex, int rowCount) : EventArgs { public int RowIndex => rowIndex; public int RowCount => rowCount; }
public class DataGridViewRowStateChangedEventArgs(DataGridViewRow dataGridViewRow, DataGridViewElementStates stateChanged) : EventArgs { public DataGridViewRow Row => dataGridViewRow; public DataGridViewElementStates StateChanged => stateChanged; }
public class DataGridViewRowDividerDoubleClickEventArgs(int rowIndex, HandledMouseEventArgs e) : HandledMouseEventArgs(e.Button, e.Clicks, e.X, e.Y, e.Delta, e.Handled) { public int RowIndex => rowIndex; }
public class DataGridViewRowContextMenuStripNeededEventArgs(int rowIndex) : EventArgs { public int RowIndex => rowIndex; public ContextMenuStrip? ContextMenuStrip { get; set; } }
public class DataGridViewSortCompareEventArgs(DataGridViewColumn dataGridViewColumn, object? cellValue1, object? cellValue2, int rowIndex1, int rowIndex2) : HandledEventArgs
{
    public DataGridViewColumn Column => dataGridViewColumn;
    public object? CellValue1 => cellValue1;
    public object? CellValue2 => cellValue2;
    public int RowIndex1 => rowIndex1;
    public int RowIndex2 => rowIndex2;
    public int SortResult { get; set; }
}

public delegate void ConvertEventHandler(object? sender, ConvertEventArgs e);
public delegate void QuestionEventHandler(object? sender, QuestionEventArgs e);
public delegate void DataGridViewAutoSizeColumnModeEventHandler(object? sender, DataGridViewAutoSizeColumnModeEventArgs e);
public delegate void DataGridViewAutoSizeColumnsModeEventHandler(object? sender, DataGridViewAutoSizeColumnsModeEventArgs e);
public delegate void DataGridViewAutoSizeModeEventHandler(object? sender, DataGridViewAutoSizeModeEventArgs e);
public delegate void DataGridViewBindingCompleteEventHandler(object? sender, DataGridViewBindingCompleteEventArgs e);
public delegate void DataGridViewCellCancelEventHandler(object? sender, DataGridViewCellCancelEventArgs e);
public delegate void DataGridViewCellContextMenuStripNeededEventHandler(object? sender, DataGridViewCellContextMenuStripNeededEventArgs e);
public delegate void DataGridViewCellErrorTextNeededEventHandler(object? sender, DataGridViewCellErrorTextNeededEventArgs e);
public delegate void DataGridViewCellEventHandler(object? sender, DataGridViewCellEventArgs e);
public delegate void DataGridViewCellFormattingEventHandler(object? sender, DataGridViewCellFormattingEventArgs e);
public delegate void DataGridViewCellMouseEventHandler(object? sender, DataGridViewCellMouseEventArgs e);
public delegate void DataGridViewCellPaintingEventHandler(object? sender, DataGridViewCellPaintingEventArgs e);
public delegate void DataGridViewCellParsingEventHandler(object? sender, DataGridViewCellParsingEventArgs e);
public delegate void DataGridViewCellStateChangedEventHandler(object? sender, DataGridViewCellStateChangedEventArgs e);
public delegate void DataGridViewCellStyleContentChangedEventHandler(object? sender, DataGridViewCellStyleContentChangedEventArgs e);
public delegate void DataGridViewCellToolTipTextNeededEventHandler(object? sender, DataGridViewCellToolTipTextNeededEventArgs e);
public delegate void DataGridViewCellValidatingEventHandler(object? sender, DataGridViewCellValidatingEventArgs e);
public delegate void DataGridViewCellValueEventHandler(object? sender, DataGridViewCellValueEventArgs e);
public delegate void DataGridViewColumnDividerDoubleClickEventHandler(object? sender, DataGridViewColumnDividerDoubleClickEventArgs e);
public delegate void DataGridViewColumnEventHandler(object? sender, DataGridViewColumnEventArgs e);
public delegate void DataGridViewColumnStateChangedEventHandler(object? sender, DataGridViewColumnStateChangedEventArgs e);
public delegate void DataGridViewEditingControlShowingEventHandler(object? sender, DataGridViewEditingControlShowingEventArgs e);
public delegate void DataGridViewDataErrorEventHandler(object? sender, DataGridViewDataErrorEventArgs e);
public delegate void DataGridViewRowCancelEventHandler(object? sender, DataGridViewRowCancelEventArgs e);
public delegate void DataGridViewRowContextMenuStripNeededEventHandler(object? sender, DataGridViewRowContextMenuStripNeededEventArgs e);
public delegate void DataGridViewRowDividerDoubleClickEventHandler(object? sender, DataGridViewRowDividerDoubleClickEventArgs e);
public delegate void DataGridViewRowEventHandler(object? sender, DataGridViewRowEventArgs e);
public delegate void DataGridViewRowsAddedEventHandler(object? sender, DataGridViewRowsAddedEventArgs e);
public delegate void DataGridViewRowsRemovedEventHandler(object? sender, DataGridViewRowsRemovedEventArgs e);
public delegate void DataGridViewRowStateChangedEventHandler(object? sender, DataGridViewRowStateChangedEventArgs e);
public delegate void DataGridViewSortCompareEventHandler(object? sender, DataGridViewSortCompareEventArgs e);
