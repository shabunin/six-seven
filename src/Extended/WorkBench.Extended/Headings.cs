using System.Windows;
using System.Windows.Controls;

namespace WorkBench.Extended;

/// <summary>The headings of a ListView with columns.</summary>
public static class Headings
{
    /// <summary>No heading is cut off, whatever the font and the size are: a column that is narrower than its name gets as wide as that when the list is shown.</summary>
    public static readonly DependencyProperty AreWholeProperty = DependencyProperty.RegisterAttached("AreWhole", typeof(bool), typeof(Headings), new PropertyMetadata(false, (o, e) =>
    {
        if (o is not GridViewColumnHeader head || e.NewValue is not true || Looks.InCells) return;
        head.Loaded += (_, _) => Fit(head);
        Looks.Follow(head, _ => Fit(head));
    }));
    public static bool GetAreWhole(DependencyObject of) => (bool)of.GetValue(AreWholeProperty);
    public static void SetAreWhole(DependencyObject of, bool value) => of.SetValue(AreWholeProperty, value);

    private static void Fit(GridViewColumnHeader head)
    {
        if (head.Column is not { } column || column.Header is not string { Length: > 0 } name) return;
        // A column without a width takes that of its content, and one of no width is hidden.
        if (column.Width > 0 && column.Width < TableGrid.RoomOf(name)) column.Width = TableGrid.RoomOf(name);
    }
}
