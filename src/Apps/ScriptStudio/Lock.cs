using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace ScriptStudio;

/// <summary>
/// While a script is at work or has stopped somewhere, only its own panel takes the mouse and the keys. What it changes is
/// one step, and nobody else may change the project in the middle of it.
/// </summary>
internal sealed class Lock : IDisposable
{
    private readonly UIElement _panel;
    private readonly List<Window> _windows = [];
    private readonly Action _refused, _end;

    /// <param name="refused">Somebody has tried to do something else.</param>
    /// <param name="end">A window that holds the panel is to be closed: the script has to end first.</param>
    public Lock(UIElement panel, Action refused, Action end)
    {
        (_panel, _refused, _end) = (panel, refused, end);
        InputManager.Current.PreProcessInput += Look;
        _panel.KeyDown += Keep;
        // In a window of its own the panel goes with the main window too, and the project with it.
        for (var w = Window.GetWindow(panel); w != null; w = w.Owner)
        {
            _windows.Add(w);
            w.Closing += Stay;
        }
    }

    public void Dispose()
    {
        InputManager.Current.PreProcessInput -= Look;
        _panel.KeyDown -= Keep;
        foreach (var w in _windows) w.Closing -= Stay;
    }

    private void Look(object sender, PreProcessInputEventArgs e)
    {
        var at = e.StagingItem.Input switch
        {
            MouseButtonEventArgs or MouseWheelEventArgs => Mouse.DirectlyOver,
            KeyEventArgs or TextCompositionEventArgs => Keyboard.FocusedElement,
            _ => _panel,
        };
        if (IsOurs(at as DependencyObject)) return;
        e.Cancel();
        if (e.StagingItem.Input is MouseButtonEventArgs { ButtonState: MouseButtonState.Pressed }) _refused();
    }

    /// <summary>It lies in the panel, or in a small window that belongs to it.</summary>
    private bool IsOurs(DependencyObject? d)
    {
        while (d != null)
        {
            if (d == _panel || d is ICSharpCode.AvalonEdit.CodeCompletion.CompletionWindowBase) return true;
            d = (d is Visual or Visual3D ? VisualTreeHelper.GetParent(d) : null) ?? LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    /// <summary>Shortcuts that the panel does not know go no further, or the window would take them for its own.</summary>
    private static void Keep(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0 || e.Key is Key.Delete or Key.System or (>= Key.F1 and <= Key.F24)) e.Handled = true;
    }

    private void Stay(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;
        _end();
    }
}
