#nullable enable
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using Portable.Windows;

namespace Portable.Automation;

/// <summary>What can be done with a window itself. On Windows the system offers this for every window.</summary>
internal sealed class Frame(Window window) : IWindowProvider, ITransformProvider
{
    public static object? Pattern(Window? w, int id) =>
        w is { IsChild: false, IsDestroyed: false } && (w.Style & WS.Caption) == WS.Caption && (id == WindowPattern.Pattern.Id || id == TransformPattern.Pattern.Id) ? new Frame(w) : null;

    private bool Has(int style) => (window.Style & style) != 0;
    public void Close() => window.Post(WM.Close, 0, 0);
    public void SetVisualState(WindowVisualState to) => On(() => window.Show(to switch { WindowVisualState.Maximized => SW.ShowMaximized, WindowVisualState.Minimized => SW.ShowMinimized, _ => SW.ShowNormal }));
    public bool WaitForInputIdle(int milliseconds) => true;
    public bool Maximizable => Has(WS.MaximizeBox);
    public bool Minimizable => Has(WS.MinimizeBox);
    public bool IsModal => window.Owner is { IsEnabled: false };
    public bool IsTopmost => (window.ExStyle & WS.Topmost) != 0;
    public WindowVisualState VisualState => window.IsMaximized ? WindowVisualState.Maximized : window.IsMinimized ? WindowVisualState.Minimized : WindowVisualState.Normal;
    public WindowInteractionState InteractionState => window.IsEnabled ? WindowInteractionState.ReadyForUserInteraction : WindowInteractionState.BlockedByModalWindow;

    public bool CanMove => VisualState == WindowVisualState.Normal;
    public bool CanResize => CanMove && Has(WS.SizeBox);
    public bool CanRotate => false;
    public void Move(double x, double y) => On(() => window.SetPlace(0, (int)x, (int)y, 0, 0, SWP.NoSize | SWP.NoZOrder | SWP.NoActivate));
    public void Resize(double width, double height) => On(() => window.SetPlace(0, 0, 0, (int)width, (int)height, SWP.NoMove | SWP.NoZOrder | SWP.NoActivate));
    public void Rotate(double angle) => throw new System.InvalidOperationException();

    /// <summary>On the thread that the window belongs to.</summary>
    private void On(System.Action what)
    {
        if (window.Queue == MessageQueue.Current) { what(); return; }
        using var done = new System.Threading.ManualResetEventSlim();
        window.Queue.Later(() => { try { what(); } finally { done.Set(); } });
        done.Wait(10000);
    }
}
