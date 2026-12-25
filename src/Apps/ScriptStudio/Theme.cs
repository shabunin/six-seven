using System.Windows;
using System.Windows.Media;

namespace ScriptStudio;

/// <summary>The colours of the program for what is drawn or made in code. The markup follows them by itself.</summary>
internal static class Theme
{
    /// <summary>A colour as it is now.</summary>
    public static Brush Brush(FrameworkElement at, string name) => (Brush)Looks.Of(at, name)!;

    /// <summary>What the lists of the editor take from the system: the corner between two scroll bars, and what is selected.</summary>
    public static void PutSystem(ResourceDictionary to, FrameworkElement at)
    {
        to[SystemColors.ControlBrushKey] = Brush(at, "Page");
        to[SystemColors.HighlightBrushKey] = to[SystemColors.InactiveSelectionHighlightBrushKey] = Brush(at, "Chosen");
        to[SystemColors.HighlightTextBrushKey] = to[SystemColors.InactiveSelectionHighlightTextBrushKey] = Brush(at, "Text");
    }
}
