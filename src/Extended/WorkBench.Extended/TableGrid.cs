using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkBench.Extended;

/// <summary>
/// A table to look something up in: one line for each thing, headings that are never cut off, and nothing to write in unless somebody
/// wants it. It is a DataGrid with these settings, and all of them can be changed.
/// </summary>
public class TableGrid : DataGrid
{
    static TableGrid() => DefaultStyleKeyProperty.OverrideMetadata(typeof(TableGrid), new FrameworkPropertyMetadata(typeof(TableGrid)));

    public TableGrid()
    {
        // The lines and the arrows of a heading need others where one point of the screen is a letter.
        if (Looks.InCells) DefaultStyleKey = Looks.Key("TableInCells");
        ((INotifyCollectionChanged)Columns).CollectionChanged += (_, e) =>
        {
            if (e.NewItems == null) return;
            foreach (DataGridColumn c in e.NewItems)
            {
                Straighten(c);
                if (IsLoaded) Fit(c);
            }
        };
        Loaded += (_, _) => FitAll();
        LayoutUpdated += (_, _) => Widen();
        Looks.Follow(this, _ => FitAll());
    }

    /// <summary>The text of a cell without the small margin that WPF gives it, so that it begins where the heading does. In a box to write in it stays in its place.</summary>
    private static readonly Style Word = Look(typeof(TextBlock), (FrameworkElement.MarginProperty, new Thickness(0))),
        Line = Look(typeof(TextBox), (FrameworkElement.MarginProperty, new Thickness(-2, 0, 0, 0)), (Control.PaddingProperty, new Thickness(0)), (Control.BorderThicknessProperty, new Thickness(0)), (Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));

    private static Style Look(Type of, params (DependencyProperty What, object Value)[] all)
    {
        var look = new Style(of);
        foreach (var (what, value) in all) look.Setters.Add(new Setter(what, value));
        look.Seal();
        return look;
    }

    private static void Straighten(DataGridColumn column)
    {
        if (Looks.InCells || column is not DataGridTextColumn text) return;
        if (DependencyPropertyHelper.GetValueSource(text, DataGridBoundColumn.ElementStyleProperty).BaseValueSource == BaseValueSource.Default) text.ElementStyle = Word;
        if (DependencyPropertyHelper.GetValueSource(text, DataGridBoundColumn.EditingElementStyleProperty).BaseValueSource == BaseValueSource.Default) text.EditingElementStyle = Line;
    }

    /// <summary>What a heading takes with the room around it, in the letters of now.</summary>
    public static double RoomOf(string heading) => Looks.WidthOf(heading) + 18 + 2 * Looks.Size("BevelThin");

    /// <summary>The least width that a column has from here, and not from somebody who wants another one.</summary>
    private static readonly DependencyProperty FittedProperty = DependencyProperty.RegisterAttached("Fitted", typeof(double), typeof(TableGrid), new PropertyMetadata(double.NaN));

    /// <summary>
    /// Chooses these lines and no others, all in one step. A line that is added to <see cref="System.Windows.Controls.Primitives.MultiSelector.SelectedItems"/>
    /// is a step of its own, and each one takes the longer the more are chosen already.
    /// </summary>
    public void Choose(System.Collections.IEnumerable lines)
    {
        BeginUpdateSelectedItems();
        try
        {
            SelectedItems.Clear();
            foreach (var line in lines) SelectedItems.Add(line);
        }
        finally { EndUpdateSelectedItems(); }
    }

    private void FitAll() { foreach (var c in Columns) Fit(c); }

    /// <summary>No column gets narrower than its heading, whatever the font and the size are.</summary>
    private static void Fit(DataGridColumn column)
    {
        if (column.Header is not string { Length: > 0 } heading) return;
        var room = RoomOf(heading);
        if (column.MinWidth >= room && !column.MinWidth.Equals((double)column.GetValue(FittedProperty))) return;
        column.SetValue(FittedProperty, room);
        column.MinWidth = room;
    }

    /// <summary>The width for which a column got more room the last time. It is asked for once, or a table without room would never be done.</summary>
    private static readonly DependencyProperty WidenedProperty = DependencyProperty.RegisterAttached("Widened", typeof(double), typeof(TableGrid), new PropertyMetadata(double.NaN));

    /// <summary>
    /// A column as wide as its cells grows when a wider one comes. WPF takes the room for that from the columns behind it only. The one that
    /// has the rest often stands before it, such as a name before a value, and then the new text would be cut off.
    /// </summary>
    private void Widen()
    {
        foreach (var c in Columns)
        {
            var width = c.Width;
            if (width.IsStar || width.IsAbsolute || c.Visibility != Visibility.Visible || !(width.DesiredValue > width.DisplayValue + 0.5) || width.DesiredValue.Equals((double)c.GetValue(WidenedProperty))) continue;
            var canGive = false;
            foreach (var o in Columns) canGive |= o.Width.IsStar && o.Visibility == Visibility.Visible && o.DisplayIndex < c.DisplayIndex && o.ActualWidth > o.MinWidth;
            if (!canGive) continue;
            c.SetValue(WidenedProperty, width.DesiredValue);
            // The room is shared out anew when a width is set.
            c.Width = new(width.Value, width.UnitType, width.DesiredValue, width.DesiredValue);
        }
    }

    // ------------------------------------------------------------ the keyboard

    /// <summary>The place that had the keyboard last.</summary>
    private int _row = -1, _column;
    private bool _isLost;

    /// <summary>The nearest one of this kind around a thing. The mouse may also be over letters, and these are no visual.</summary>
    internal static T? Around<T>(object? what) where T : DependencyObject
    {
        var d = what as DependencyObject;
        while (d != null && d is not T) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return (T?)d;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (Around<DataGridCell>(e.NewFocus) is { Column: { } column } cell && Around<DataGridRow>(cell) is { } row) (_row, _column) = (row.GetIndex(), column.DisplayIndex);
    }

    /// <summary>
    /// What is written in a cell counts as soon as the user goes to something else, such as a button or a menu. WPF leaves the cell open
    /// then, and the button does its work without the new text. Another program is no reason yet, and the menu of the cell is none.
    /// </summary>
    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        if (IsReadOnly || IsKeyboardFocusWithin || Keyboard.FocusedElement is not { } now || now is ContextMenu { PlacementTarget: { } of } && IsAncestorOf(of)) return;
        if (CommitEdit(DataGridEditingUnit.Cell, true)) CommitEdit(DataGridEditingUnit.Row, true);
    }

    /// <summary>
    /// A row goes when what it shows is deleted, and all of them are made anew when they are sorted or get new looks. WPF gives the keyboard
    /// to the window then, and the arrows do nothing any more. Here it stays in the table, also while another window has it.
    /// </summary>
    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (!_isLost && element == Around<DataGridRow>(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this))))
        {
            _isLost = true;
            // After the new rows, and after WPF has looked where the keyboard is.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(TakeKeyboardBack));
        }
        base.ClearContainerForItemOverride(element, item);
    }

    private void TakeKeyboardBack()
    {
        _isLost = false;
        var scope = FocusManager.GetFocusScope(this);
        // Somebody else may have it by now.
        if (FocusManager.GetFocusedElement(scope) is { } holder && holder != scope && (holder is not Visual v || scope is Visual all && all.IsAncestorOf(v))) return;
        var at = CurrentCell.IsValid ? Items.IndexOf(CurrentCell.Item) : -1;
        if (at < 0) at = Math.Min(_row, Items.Count - 1);
        if (at < 0 || Columns.Count == 0 || ItemContainerGenerator.ContainerFromIndex(at) is not DataGridRow row) return;
        var column = ColumnFromDisplayIndex(Math.Min(_column, Columns.Count - 1));
        if (Around<DataGridCell>(column.GetCellContent(row)) is not { } cell) return;
        if (Keyboard.FocusedElement is not { } now || now == scope) cell.Focus();
        else FocusManager.SetFocusedElement(scope, cell);
    }
}
