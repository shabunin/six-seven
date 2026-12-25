using System.ComponentModel;

namespace System.Windows.Forms;

// What a table tells the app. The names are all there, but not everything happens here: nothing is bound to a source of data, and no row is shared.

public partial class DataGridView
{
    public event DataGridViewAutoSizeColumnModeEventHandler? AutoSizeColumnModeChanged;
    public event DataGridViewAutoSizeColumnsModeEventHandler? AutoSizeColumnsModeChanged;
    public event DataGridViewAutoSizeModeEventHandler? AutoSizeRowsModeChanged, ColumnHeadersHeightSizeModeChanged, RowHeadersWidthSizeModeChanged;
    public event DataGridViewBindingCompleteEventHandler? DataBindingComplete;
    public event DataGridViewCellCancelEventHandler? CellBeginEdit, RowValidating;
    public event DataGridViewCellContextMenuStripNeededEventHandler? CellContextMenuStripNeeded;
    public event DataGridViewCellErrorTextNeededEventHandler? CellErrorTextNeeded;
    public event DataGridViewCellEventHandler? CellClick, CellContentClick, CellContentDoubleClick, CellContextMenuStripChanged, CellDoubleClick, CellEndEdit, CellEnter, CellErrorTextChanged, CellLeave, CellMouseEnter,
        CellMouseLeave, CellStyleChanged, CellToolTipTextChanged, CellValidated, CellValueChanged, RowEnter, RowLeave, RowValidated;
    public event DataGridViewCellFormattingEventHandler? CellFormatting;
    public event DataGridViewCellMouseEventHandler? CellMouseClick, CellMouseDoubleClick, CellMouseDown, CellMouseMove, CellMouseUp, ColumnHeaderMouseClick, ColumnHeaderMouseDoubleClick, RowHeaderMouseClick,
        RowHeaderMouseDoubleClick;
    public event DataGridViewCellPaintingEventHandler? CellPainting;
    public event DataGridViewCellParsingEventHandler? CellParsing;
    public event DataGridViewCellStateChangedEventHandler? CellStateChanged;
    public event DataGridViewCellStyleContentChangedEventHandler? CellStyleContentChanged;
    public event DataGridViewCellToolTipTextNeededEventHandler? CellToolTipTextNeeded;
    public event DataGridViewCellValidatingEventHandler? CellValidating;
    public event DataGridViewCellValueEventHandler? CellValueNeeded, CellValuePushed;
    public event DataGridViewColumnDividerDoubleClickEventHandler? ColumnDividerDoubleClick;
    public event DataGridViewColumnEventHandler? ColumnAdded, ColumnContextMenuStripChanged, ColumnDataPropertyNameChanged, ColumnDefaultCellStyleChanged, ColumnDisplayIndexChanged, ColumnDividerWidthChanged,
        ColumnHeaderCellChanged, ColumnMinimumWidthChanged, ColumnNameChanged, ColumnRemoved, ColumnSortModeChanged, ColumnToolTipTextChanged, ColumnWidthChanged;
    public event DataGridViewColumnStateChangedEventHandler? ColumnStateChanged;
    public event DataGridViewDataErrorEventHandler? DataError;
    public event DataGridViewEditingControlShowingEventHandler? EditingControlShowing;
    public event DataGridViewRowCancelEventHandler? UserDeletingRow;
    public event DataGridViewRowContextMenuStripNeededEventHandler? RowContextMenuStripNeeded;
    public event DataGridViewRowDividerDoubleClickEventHandler? RowDividerDoubleClick;
    public event DataGridViewRowEventHandler? DefaultValuesNeeded, NewRowNeeded, RowContextMenuStripChanged, RowDefaultCellStyleChanged, RowDividerHeightChanged, RowErrorTextChanged, RowHeaderCellChanged,
        RowHeightChanged, RowMinimumHeightChanged, RowUnshared, UserAddedRow, UserDeletedRow;
    public event DataGridViewRowStateChangedEventHandler? RowStateChanged;
    public event DataGridViewRowsAddedEventHandler? RowsAdded;
    public event DataGridViewRowsRemovedEventHandler? RowsRemoved;
    public event DataGridViewSortCompareEventHandler? SortCompare;
    public event EventHandler? AllowUserToAddRowsChanged, AllowUserToDeleteRowsChanged, AllowUserToOrderColumnsChanged, AllowUserToResizeColumnsChanged, AllowUserToResizeRowsChanged,
        AlternatingRowsDefaultCellStyleChanged, AutoGenerateColumnsChanged, BackgroundColorChanged, BorderStyleChanged, CellBorderStyleChanged, ColumnHeadersBorderStyleChanged, ColumnHeadersDefaultCellStyleChanged,
        ColumnHeadersHeightChanged, DataMemberChanged, DataSourceChanged, DefaultCellStyleChanged, EditModeChanged, GridColorChanged, MultiSelectChanged, ReadOnlyChanged, RowHeadersBorderStyleChanged,
        RowHeadersDefaultCellStyleChanged, RowHeadersWidthChanged, RowsDefaultCellStyleChanged, CurrentCellChanged, CurrentCellDirtyStateChanged, SelectionChanged, Sorted;
    public event QuestionEventHandler? CancelRowEdit, RowDirtyStateNeeded;
    public event ScrollEventHandler? Scroll;

    protected virtual void OnAllowUserToAddRowsChanged(EventArgs e) => AllowUserToAddRowsChanged?.Invoke(this, e);
    protected virtual void OnAllowUserToDeleteRowsChanged(EventArgs e) => AllowUserToDeleteRowsChanged?.Invoke(this, e);
    protected virtual void OnAllowUserToOrderColumnsChanged(EventArgs e) => AllowUserToOrderColumnsChanged?.Invoke(this, e);
    protected virtual void OnAllowUserToResizeColumnsChanged(EventArgs e) => AllowUserToResizeColumnsChanged?.Invoke(this, e);
    protected virtual void OnAllowUserToResizeRowsChanged(EventArgs e) => AllowUserToResizeRowsChanged?.Invoke(this, e);
    protected virtual void OnAlternatingRowsDefaultCellStyleChanged(EventArgs e) => AlternatingRowsDefaultCellStyleChanged?.Invoke(this, e);
    protected virtual void OnAutoGenerateColumnsChanged(EventArgs e) => AutoGenerateColumnsChanged?.Invoke(this, e);
    protected virtual void OnAutoSizeColumnModeChanged(DataGridViewAutoSizeColumnModeEventArgs e) => AutoSizeColumnModeChanged?.Invoke(this, e);
    protected virtual void OnAutoSizeColumnsModeChanged(DataGridViewAutoSizeColumnsModeEventArgs e) => AutoSizeColumnsModeChanged?.Invoke(this, e);
    protected virtual void OnAutoSizeRowsModeChanged(DataGridViewAutoSizeModeEventArgs e) => AutoSizeRowsModeChanged?.Invoke(this, e);
    protected virtual void OnBackgroundColorChanged(EventArgs e) => BackgroundColorChanged?.Invoke(this, e);
    protected virtual void OnBorderStyleChanged(EventArgs e) => BorderStyleChanged?.Invoke(this, e);
    protected virtual void OnCancelRowEdit(QuestionEventArgs e) => CancelRowEdit?.Invoke(this, e);
    protected virtual void OnCellBeginEdit(DataGridViewCellCancelEventArgs e) => CellBeginEdit?.Invoke(this, e);
    protected virtual void OnCellBorderStyleChanged(EventArgs e) => CellBorderStyleChanged?.Invoke(this, e);
    protected virtual void OnCellClick(DataGridViewCellEventArgs e) => CellClick?.Invoke(this, e);
    protected virtual void OnCellContextMenuStripChanged(DataGridViewCellEventArgs e) => CellContextMenuStripChanged?.Invoke(this, e);
    protected virtual void OnCellContextMenuStripNeeded(DataGridViewCellContextMenuStripNeededEventArgs e) => CellContextMenuStripNeeded?.Invoke(this, e);
    protected virtual void OnCellDoubleClick(DataGridViewCellEventArgs e) => CellDoubleClick?.Invoke(this, e);
    protected virtual void OnCellEndEdit(DataGridViewCellEventArgs e) => CellEndEdit?.Invoke(this, e);
    protected virtual void OnCellEnter(DataGridViewCellEventArgs e) => CellEnter?.Invoke(this, e);
    protected virtual void OnCellErrorTextChanged(DataGridViewCellEventArgs e) => CellErrorTextChanged?.Invoke(this, e);
    protected virtual void OnCellErrorTextNeeded(DataGridViewCellErrorTextNeededEventArgs e) => CellErrorTextNeeded?.Invoke(this, e);
    protected virtual void OnCellFormatting(DataGridViewCellFormattingEventArgs e) => CellFormatting?.Invoke(this, e);
    protected virtual void OnCellLeave(DataGridViewCellEventArgs e) => CellLeave?.Invoke(this, e);
    protected virtual void OnCellMouseClick(DataGridViewCellMouseEventArgs e) => CellMouseClick?.Invoke(this, e);
    protected virtual void OnCellMouseDoubleClick(DataGridViewCellMouseEventArgs e) => CellMouseDoubleClick?.Invoke(this, e);
    protected virtual void OnCellMouseDown(DataGridViewCellMouseEventArgs e) => CellMouseDown?.Invoke(this, e);
    protected virtual void OnCellMouseEnter(DataGridViewCellEventArgs e) => CellMouseEnter?.Invoke(this, e);
    protected virtual void OnCellMouseLeave(DataGridViewCellEventArgs e) => CellMouseLeave?.Invoke(this, e);
    protected virtual void OnCellMouseMove(DataGridViewCellMouseEventArgs e) => CellMouseMove?.Invoke(this, e);
    protected virtual void OnCellMouseUp(DataGridViewCellMouseEventArgs e) => CellMouseUp?.Invoke(this, e);
    protected virtual void OnCellPainting(DataGridViewCellPaintingEventArgs e) => CellPainting?.Invoke(this, e);
    protected virtual void OnCellParsing(DataGridViewCellParsingEventArgs e) => CellParsing?.Invoke(this, e);
    protected virtual void OnCellStateChanged(DataGridViewCellStateChangedEventArgs e) => CellStateChanged?.Invoke(this, e);
    protected virtual void OnCellStyleChanged(DataGridViewCellEventArgs e) => CellStyleChanged?.Invoke(this, e);
    protected virtual void OnCellStyleContentChanged(DataGridViewCellStyleContentChangedEventArgs e) => CellStyleContentChanged?.Invoke(this, e);
    protected virtual void OnCellToolTipTextChanged(DataGridViewCellEventArgs e) => CellToolTipTextChanged?.Invoke(this, e);
    protected virtual void OnCellToolTipTextNeeded(DataGridViewCellToolTipTextNeededEventArgs e) => CellToolTipTextNeeded?.Invoke(this, e);
    protected virtual void OnCellValidated(DataGridViewCellEventArgs e) => CellValidated?.Invoke(this, e);
    protected virtual void OnCellValidating(DataGridViewCellValidatingEventArgs e) => CellValidating?.Invoke(this, e);
    protected virtual void OnCellValueChanged(DataGridViewCellEventArgs e) => CellValueChanged?.Invoke(this, e);
    protected virtual void OnCellValueNeeded(DataGridViewCellValueEventArgs e) => CellValueNeeded?.Invoke(this, e);
    protected virtual void OnCellValuePushed(DataGridViewCellValueEventArgs e) => CellValuePushed?.Invoke(this, e);
    protected virtual void OnColumnAdded(DataGridViewColumnEventArgs e) => ColumnAdded?.Invoke(this, e);
    protected virtual void OnColumnContextMenuStripChanged(DataGridViewColumnEventArgs e) => ColumnContextMenuStripChanged?.Invoke(this, e);
    protected virtual void OnColumnDataPropertyNameChanged(DataGridViewColumnEventArgs e) => ColumnDataPropertyNameChanged?.Invoke(this, e);
    protected virtual void OnColumnDefaultCellStyleChanged(DataGridViewColumnEventArgs e) => ColumnDefaultCellStyleChanged?.Invoke(this, e);
    protected virtual void OnColumnDisplayIndexChanged(DataGridViewColumnEventArgs e) => ColumnDisplayIndexChanged?.Invoke(this, e);
    protected virtual void OnColumnDividerDoubleClick(DataGridViewColumnDividerDoubleClickEventArgs e) => ColumnDividerDoubleClick?.Invoke(this, e);
    protected virtual void OnColumnDividerWidthChanged(DataGridViewColumnEventArgs e) => ColumnDividerWidthChanged?.Invoke(this, e);
    protected virtual void OnColumnHeaderCellChanged(DataGridViewColumnEventArgs e) => ColumnHeaderCellChanged?.Invoke(this, e);
    protected virtual void OnColumnHeaderMouseDoubleClick(DataGridViewCellMouseEventArgs e) => ColumnHeaderMouseDoubleClick?.Invoke(this, e);
    protected virtual void OnColumnHeadersBorderStyleChanged(EventArgs e) => ColumnHeadersBorderStyleChanged?.Invoke(this, e);
    protected virtual void OnColumnHeadersDefaultCellStyleChanged(EventArgs e) => ColumnHeadersDefaultCellStyleChanged?.Invoke(this, e);
    protected virtual void OnColumnHeadersHeightChanged(EventArgs e) => ColumnHeadersHeightChanged?.Invoke(this, e);
    protected virtual void OnColumnHeadersHeightSizeModeChanged(DataGridViewAutoSizeModeEventArgs e) => ColumnHeadersHeightSizeModeChanged?.Invoke(this, e);
    protected virtual void OnColumnMinimumWidthChanged(DataGridViewColumnEventArgs e) => ColumnMinimumWidthChanged?.Invoke(this, e);
    protected virtual void OnColumnNameChanged(DataGridViewColumnEventArgs e) => ColumnNameChanged?.Invoke(this, e);
    protected virtual void OnColumnRemoved(DataGridViewColumnEventArgs e) => ColumnRemoved?.Invoke(this, e);
    protected virtual void OnColumnSortModeChanged(DataGridViewColumnEventArgs e) => ColumnSortModeChanged?.Invoke(this, e);
    protected virtual void OnColumnStateChanged(DataGridViewColumnStateChangedEventArgs e) => ColumnStateChanged?.Invoke(this, e);
    protected virtual void OnColumnToolTipTextChanged(DataGridViewColumnEventArgs e) => ColumnToolTipTextChanged?.Invoke(this, e);
    protected virtual void OnColumnWidthChanged(DataGridViewColumnEventArgs e) => ColumnWidthChanged?.Invoke(this, e);
    protected virtual void OnCurrentCellChanged(EventArgs e) => CurrentCellChanged?.Invoke(this, e);
    protected virtual void OnCurrentCellDirtyStateChanged(EventArgs e) => CurrentCellDirtyStateChanged?.Invoke(this, e);
    protected virtual void OnDataBindingComplete(DataGridViewBindingCompleteEventArgs e) => DataBindingComplete?.Invoke(this, e);
    protected virtual void OnDataMemberChanged(EventArgs e) => DataMemberChanged?.Invoke(this, e);
    protected virtual void OnDataSourceChanged(EventArgs e) => DataSourceChanged?.Invoke(this, e);
    protected virtual void OnDefaultCellStyleChanged(EventArgs e) => DefaultCellStyleChanged?.Invoke(this, e);
    protected virtual void OnDefaultValuesNeeded(DataGridViewRowEventArgs e) => DefaultValuesNeeded?.Invoke(this, e);
    protected virtual void OnEditingControlShowing(DataGridViewEditingControlShowingEventArgs e) => EditingControlShowing?.Invoke(this, e);
    protected virtual void OnEditModeChanged(EventArgs e) => EditModeChanged?.Invoke(this, e);
    protected virtual void OnGridColorChanged(EventArgs e) => GridColorChanged?.Invoke(this, e);
    protected virtual void OnMultiSelectChanged(EventArgs e) => MultiSelectChanged?.Invoke(this, e);
    protected virtual void OnNewRowNeeded(DataGridViewRowEventArgs e) => NewRowNeeded?.Invoke(this, e);
    protected virtual void OnReadOnlyChanged(EventArgs e) => ReadOnlyChanged?.Invoke(this, e);
    protected virtual void OnRowContextMenuStripChanged(DataGridViewRowEventArgs e) => RowContextMenuStripChanged?.Invoke(this, e);
    protected virtual void OnRowContextMenuStripNeeded(DataGridViewRowContextMenuStripNeededEventArgs e) => RowContextMenuStripNeeded?.Invoke(this, e);
    protected virtual void OnRowDefaultCellStyleChanged(DataGridViewRowEventArgs e) => RowDefaultCellStyleChanged?.Invoke(this, e);
    protected virtual void OnRowDirtyStateNeeded(QuestionEventArgs e) => RowDirtyStateNeeded?.Invoke(this, e);
    protected virtual void OnRowDividerDoubleClick(DataGridViewRowDividerDoubleClickEventArgs e) => RowDividerDoubleClick?.Invoke(this, e);
    protected virtual void OnRowDividerHeightChanged(DataGridViewRowEventArgs e) => RowDividerHeightChanged?.Invoke(this, e);
    protected virtual void OnRowEnter(DataGridViewCellEventArgs e) => RowEnter?.Invoke(this, e);
    protected virtual void OnRowErrorTextChanged(DataGridViewRowEventArgs e) => RowErrorTextChanged?.Invoke(this, e);
    protected virtual void OnRowHeaderCellChanged(DataGridViewRowEventArgs e) => RowHeaderCellChanged?.Invoke(this, e);
    protected virtual void OnRowHeaderMouseClick(DataGridViewCellMouseEventArgs e) => RowHeaderMouseClick?.Invoke(this, e);
    protected virtual void OnRowHeaderMouseDoubleClick(DataGridViewCellMouseEventArgs e) => RowHeaderMouseDoubleClick?.Invoke(this, e);
    protected virtual void OnRowHeadersBorderStyleChanged(EventArgs e) => RowHeadersBorderStyleChanged?.Invoke(this, e);
    protected virtual void OnRowHeadersDefaultCellStyleChanged(EventArgs e) => RowHeadersDefaultCellStyleChanged?.Invoke(this, e);
    protected virtual void OnRowHeadersWidthChanged(EventArgs e) => RowHeadersWidthChanged?.Invoke(this, e);
    protected virtual void OnRowHeadersWidthSizeModeChanged(DataGridViewAutoSizeModeEventArgs e) => RowHeadersWidthSizeModeChanged?.Invoke(this, e);
    protected virtual void OnRowHeightChanged(DataGridViewRowEventArgs e) => RowHeightChanged?.Invoke(this, e);
    protected virtual void OnRowLeave(DataGridViewCellEventArgs e) => RowLeave?.Invoke(this, e);
    protected virtual void OnRowMinimumHeightChanged(DataGridViewRowEventArgs e) => RowMinimumHeightChanged?.Invoke(this, e);
    protected virtual void OnRowsAdded(DataGridViewRowsAddedEventArgs e) => RowsAdded?.Invoke(this, e);
    protected virtual void OnRowsDefaultCellStyleChanged(EventArgs e) => RowsDefaultCellStyleChanged?.Invoke(this, e);
    protected virtual void OnRowsRemoved(DataGridViewRowsRemovedEventArgs e) => RowsRemoved?.Invoke(this, e);
    protected virtual void OnRowUnshared(DataGridViewRowEventArgs e) => RowUnshared?.Invoke(this, e);
    protected virtual void OnRowValidating(DataGridViewCellCancelEventArgs e) => RowValidating?.Invoke(this, e);
    protected virtual void OnRowValidated(DataGridViewCellEventArgs e) => RowValidated?.Invoke(this, e);
    protected virtual void OnScroll(ScrollEventArgs e) => Scroll?.Invoke(this, e);
    protected virtual void OnSelectionChanged(EventArgs e) => SelectionChanged?.Invoke(this, e);
    protected virtual void OnSortCompare(DataGridViewSortCompareEventArgs e) => SortCompare?.Invoke(this, e);
    protected virtual void OnSorted(EventArgs e) => Sorted?.Invoke(this, e);
    protected virtual void OnUserAddedRow(DataGridViewRowEventArgs e) => UserAddedRow?.Invoke(this, e);
    protected virtual void OnUserDeletedRow(DataGridViewRowEventArgs e) => UserDeletedRow?.Invoke(this, e);
    protected virtual void OnUserDeletingRow(DataGridViewRowCancelEventArgs e) => UserDeletingRow?.Invoke(this, e);
    protected virtual void OnRowStateChanged(int rowIndex, DataGridViewRowStateChangedEventArgs e) => RowStateChanged?.Invoke(this, e);
}
