using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Portable;

/// <summary>What somebody has to know who reads a page as text, and what WPF keeps to itself.</summary>
public static class Readable
{
    private static readonly RoutedEvent[] Presses =
    [
        UIElement.MouseLeftButtonDownEvent, UIElement.MouseLeftButtonUpEvent, UIElement.MouseDownEvent, UIElement.MouseUpEvent, UIElement.PreviewMouseLeftButtonDownEvent,
        UIElement.PreviewMouseLeftButtonUpEvent, UIElement.PreviewMouseDownEvent, UIElement.PreviewMouseUpEvent, Control.MouseDoubleClickEvent, Control.PreviewMouseDoubleClickEvent,
    ];

    /// <summary>Whether an app does something when the mouse is pressed there. What WPF and our own controls listen to does not count.</summary>
    public static bool IsPressed(UIElement element)
    {
        if (element.InputBindings.OfType<MouseBinding>().Any()) return true;
        if (element.EventHandlersStore is not { } store) return false;
        foreach (var e in Presses)
            if (store.GetRoutedEventHandlers(e) is { } all && all.Any(static h => IsOfApp(h.Handler))) return true;
        return false;
    }
    private static bool IsOfApp(Delegate handler) => handler.Method.Module.Assembly.GetName().Name is not { } name
        || !name.StartsWith("Presentation", StringComparison.Ordinal) && !name.StartsWith("WorkBench", StringComparison.Ordinal);

    /// <summary>The words by which an item of a list is found when somebody types them. Empty when it has none that are meant for people.</summary>
    public static string WordsOf(ItemsControl list, object item)
    {
        if (item == null) return "";
        var words = TextSearch.GetPrimaryTextFromItem(list, item);
        // What says nothing of itself says only of which type it is.
        return words == item.GetType().ToString() ? "" : words;
    }

    /// <summary>Whether a box only shows what is in a cell of a table. It is changed by editing the cell.</summary>
    public static bool IsOnlyShown(ComboBox box) => box is DataGridComboBoxColumn.TextBlockComboBox;

    /// <summary>The panel in which the lines of a list stand. Nothing when it has not been drawn yet.</summary>
    public static Panel PanelOf(ItemsControl list) => list.ItemsHost;
}
