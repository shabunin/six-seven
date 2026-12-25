using System.Windows;

namespace WorkBench.Extended;

/// <summary>
/// A window that asks something, or lets one choose or set something. It has the ground that the theme has for such windows, for in some
/// themes only lists and fields are white.
/// </summary>
public class DialogWindow : Window
{
    public DialogWindow()
    {
        SetResourceReference(BackgroundProperty, Looks.Key("Form"));
        SetResourceReference(ForegroundProperty, Looks.Key("Text"));
        // A window as high as its content would end within a point, and the rest of that point is black.
        UseLayoutRounding = true;
    }
}
