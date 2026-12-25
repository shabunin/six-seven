using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Portable.Windows;

namespace Portable;

/// <summary>A thread for windows that are all on one stage. Whatever waits or hangs there keeps nobody else waiting.</summary>
public sealed class StageThread
{
    private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private MessageQueue _queue;
    private long _asked;

    /// <param name="name">Who works there. The log names it.</param>
    /// <param name="width">The size of the view in points of the screen.</param>
    /// <param name="height">The same.</param>
    public StageThread(string name, int width, int height)
    {
        Stage = new Stage(width, height) { Name = name };
        using var ready = new ManualResetEventSlim();
        var (culture, texts) = (Thread.CurrentThread.CurrentCulture, Thread.CurrentThread.CurrentUICulture);
        var thread = new Thread(() =>
        {
            Stage.Desktop.Take();
            (Thread.CurrentThread.CurrentCulture, Thread.CurrentThread.CurrentUICulture) = (culture, texts);
            _queue = MessageQueue.Current;
            Dispatcher = Dispatcher.CurrentDispatcher;
            Dispatcher.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                Failed?.Invoke(e.Exception);
            };
            Application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ready.Set();
            try { Dispatcher.Run(); }
            finally
            {
                Stage.End();
                _over.SetResult();
            }
        }) { Name = name, IsBackground = true };
        Apartment.Set(thread, ApartmentState.STA);
        thread.Start();
        ready.Wait();
    }

    public Stage Stage { get; }
    public Dispatcher Dispatcher { get; private set; }
    public Application Application { get; private set; }
    /// <summary>Told on its thread about a mistake that nobody else has caught there.</summary>
    public event Action<Exception> Failed;
    /// <summary>Done when the thread has come to its end.</summary>
    public Task Over => _over.Task;

    /// <summary>For how long it has not answered. Whoever wants to know asks again and again, for each question looks for a sign of life.</summary>
    public TimeSpan Silence
    {
        get
        {
            var now = Environment.TickCount64;
            var asked = Interlocked.CompareExchange(ref _asked, now, 0);
            if (asked != 0) return TimeSpan.FromMilliseconds(now - asked);
            _queue.Later(() => Interlocked.Exchange(ref _asked, 0));
            return default;
        }
    }

    /// <summary>Asks the thread to end. One that hangs does so when it goes on.</summary>
    public void End() => Dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
}

/// <summary>Shows a stage in a page. The user only looks on, until it is theirs to work with.</summary>
public sealed class StageView : FrameworkElement
{
    private readonly LiveImage _image;

    public StageView(Stage stage)
    {
        Stage = stage;
        _image = new(stage.Picture);
        (Focusable, FocusVisualStyle, ClipToBounds, UseLayoutRounding) = (false, null, true, true);
        stage.CursorChanged += () => Dispatcher.BeginInvoke(DispatcherPriority.Input, ShowCursor);
        stage.CaretMoved += () => Dispatcher.BeginInvoke(DispatcherPriority.Input, ShowCaret);
    }

    public Stage Stage { get; }

    /// <summary>The mouse and the keyboard of the user go on to the stage.</summary>
    public bool IsForUser
    {
        get => Stage.IsForUser;
        set
        {
            if (value == Stage.IsForUser) return;
            if (!value) Stage.LetGo();
            Stage.IsForUser = Focusable = value;
            ShowCursor();
            ShowCaret();
        }
    }

    /// <summary>The cursor of a terminal stands where the user writes, on a stage as everywhere else.</summary>
    private void ShowCaret()
    {
        if (!Cells.On || !IsKeyboardFocused) return;
        if (IsForUser && Stage.Caret is var (x, y) && PresentationSource.FromVisual(this) is { RootVisual: { } root })
        {
            var at = ToPoints.Transform(TransformToAncestor(root).Transform(new Point()));
            Host.Current.ShowCaret(Windows.Window.Focused, (int)Math.Round(at.X) + x, (int)Math.Round(at.Y) + y);
        }
        else Host.Current.ShowCaret(null, 0, 0);
    }

    private void ShowCursor()
    {
        if (!IsForUser) { ClearValue(CursorProperty); return; }
        if (Stage.Cursor is var h && h != 0 && Handles.AddRef(h) > 0) Cursor = CursorInteropHelper.Create(new Pointer(h));
    }
    private sealed class Pointer : System.Runtime.InteropServices.SafeHandle
    {
        public Pointer(nint number) : base(0, true) => SetHandle(number);
        public override bool IsInvalid => handle == 0;
        protected override bool ReleaseHandle() { Handles.Release(handle); return true; }
    }

    // The place.

    private Matrix ToPoints => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;

    protected override Size MeasureOverride(Size room) => new(double.IsInfinity(room.Width) ? 0 : room.Width, double.IsInfinity(room.Height) ? 0 : room.Height);
    protected override Size ArrangeOverride(Size size)
    {
        // One that is in no window keeps the size it had there.
        if (PresentationSource.FromVisual(this) != null)
        {
            var points = ToPoints.Transform((Vector)size);
            Stage.Resize((int)Math.Round(points.X), (int)Math.Round(points.Y));
        }
        return size;
    }
    protected override void OnRender(DrawingContext to)
    {
        var all = new Rect(RenderSize);
        to.DrawRectangle(Brushes.Transparent, null, all);
        if (all.Width > 0 && all.Height > 0) to.DrawImage(_image, all);
    }

    // The mouse.

    private (int X, int Y) At(MouseEventArgs e)
    {
        var p = ToPoints.Transform(e.GetPosition(this));
        return Stage.FromView(p.X, p.Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsForUser) return;
        var (x, y) = At(e);
        Stage.MoveMouse(x, y);
        e.Handled = true;
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsForUser) Stage.LeaveMouse();
    }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (!IsForUser) return;
        Focus();
        CaptureMouse();
        Press(e, true);
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (!IsForUser) return;
        Press(e, false);
        if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released && e.MiddleButton == MouseButtonState.Released) ReleaseMouseCapture();
    }
    private void Press(MouseButtonEventArgs e, bool down)
    {
        var (x, y) = At(e);
        Stage.PressMouse((int)e.ChangedButton switch { 0 => 0, 1 => 2, 2 => 1, var more => more }, down, x, y);
        e.Handled = true;
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!IsForUser) return;
        var (x, y) = At(e);
        Stage.TurnWheel(e.Delta, false, x, y);
        e.Handled = true;
    }

    // The keyboard.

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (IsForUser) Press(e, true);
    }
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (IsForUser) Press(e, false);
    }
    private void Press(KeyEventArgs e, bool down)
    {
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, var k => k };
        if (KeyInterop.VirtualKeyFromKey(key) is var number and not 0) Stage.PressKey(number, down);
        // A key that writes something goes on, for its text comes only then. All others would be shortcuts of the program around it.
        var held = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows);
        var writes = held is ModifierKeys.None or (ModifierKeys.Control | ModifierKeys.Alt)
            && (key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.Divide or >= Key.OemSemicolon and <= Key.Oem102 or Key.Space || e.Key is Key.ImeProcessed or Key.DeadCharProcessed);
        if (!down || !writes) e.Handled = true;
    }
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (!IsForUser) return;
        if (e.Text.Length > 0) Stage.Type(e.Text);
        e.Handled = true;
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        ShowCaret();
    }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (IsForUser) Stage.LetGo();
        if (Cells.On) Host.Current.ShowCaret(null, 0, 0);
    }
}
