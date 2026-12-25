using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace System.Windows.Forms;

using Brush = System.Windows.Media.Brush;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using SystemColors = System.Drawing.SystemColors;
using W = System.Windows.Controls;

/// <summary>
/// A control of Windows Forms. What is seen of it is an element of WPF, its face, and that is made when it is first needed:
/// an app may use a control without ever showing it. A place is counted in the units of WPF.
/// </summary>
public class Control : Component, IWin32Window, ISynchronizeInvoke
{
    public Control() { _bounds.Size = Asked = DefaultSize; _margin = DefaultMargin; _padding = DefaultPadding; Controls = CreateControlsInstance(); }
    public Control(string? text) : this() => Text = text ?? "";
    public Control(Control? parent, string? text) : this(text) => Parent = parent;

    protected virtual Size DefaultSize => default;
    protected virtual Padding DefaultMargin => new(3);
    protected virtual Padding DefaultPadding => default;

    // What it is told.

    private string _text = "";
    private Rectangle _bounds;
    private Padding _margin, _padding;
    private bool _enabled = true, _visible = true, _autoSize, _tabStop = true;
    private int _tabIndex;
    private Color _back, _fore;
    private Font? _font;
    private Cursor? _cursor;
    private Image? _backgroundImage;
    private DockStyle _dock;
    private AnchorStyles _anchor = AnchorStyles.Top | AnchorStyles.Left;

    private bool Set<T>(ref T field, T value, Action<EventArgs>? changed = null, bool layout = false)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Put();
        changed?.Invoke(EventArgs.Empty);
        if (!layout) return true;
        if (AutoSize && Controls.Count == 0 && Dock == DockStyle.None && CanShow) Place(new(Location, Fitting(0)));
        (Parent ?? this).PerformLayout();
        return true;
    }

    public string Name { get; set; } = "";
    public object? Tag { get; set; }
    public virtual string Text { get => _text; set => Set(ref _text, value ?? "", OnTextChanged, AutoSize); }
    public bool Enabled { get => _enabled && Parent?.Enabled != false; set => Set(ref _enabled, value, OnEnabledChanged); }
    public bool Visible { get => _visible && Parent?.Visible != false; set => SetVisibleCore(value); }
    protected virtual void SetVisibleCore(bool value) => Set(ref _visible, value, OnVisibleChanged, true);
    internal bool Wanted => _visible;
    /// <summary>A form is not seen until somebody shows it. Everything else is, as soon as that in which it stands is seen.</summary>
    internal void NotYet() => _visible = false;
    public virtual bool AutoSize { get => _autoSize; set => Set(ref _autoSize, value, layout: true); }
    public Padding Margin { get => _margin; set => Set(ref _margin, value, layout: true); }
    public Padding Padding { get => _padding; set => Set(ref _padding, value, layout: true); }
    public virtual Size MinimumSize { get; set; }
    public virtual Size MaximumSize { get; set; }
    public virtual DockStyle Dock { get => _dock; set { if (Set(ref _dock, value, layout: true)) DockChanged?.Invoke(this, EventArgs.Empty); } }
    public virtual AnchorStyles Anchor { get => _anchor; set { _dock = DockStyle.None; _held = null; Set(ref _anchor, value, layout: true); } }
    public int TabIndex { get => _tabIndex; set => Set(ref _tabIndex, value); }
    public bool TabStop { get => _tabStop; set => Set(ref _tabStop, value); }
    public bool CausesValidation { get; set; } = true;
    public virtual bool AllowDrop { get; set; }
    public virtual RightToLeft RightToLeft { get; set; } = RightToLeft.No;
    public bool UseWaitCursor { get; set; }
    /// <summary>How letters of other scripts are written. The system decides that here.</summary>
    public ImeMode ImeMode { get => _ime ?? (DefaultImeMode == ImeMode.Inherit ? Parent?.ImeMode ?? ImeMode.NoControl : DefaultImeMode); set => _ime = value == ImeMode.Inherit ? null : value; }
    protected virtual ImeMode DefaultImeMode => ImeMode.Inherit;
    private ImeMode? _ime;
    public string? AccessibleName { get; set; }
    public string? AccessibleDescription { get; set; }
    public ContextMenuStrip? ContextMenuStrip { get; set { field = value; Put(); } }

    // What it does not know of itself, it has from what it stands in.

    public static Color DefaultBackColor => SystemColors.Control;
    public static Color DefaultForeColor => SystemColors.ControlText;
    public static Font DefaultFont => field ??= new Font("Microsoft Sans Serif", 8.25f);
    public virtual Color BackColor { get => !_back.IsEmpty ? _back : Parent?.BackColor ?? DefaultBackColor; set { if (Set(ref _back, value, OnBackColorChanged)) PutAll(); } }
    public virtual Color ForeColor { get => !_fore.IsEmpty ? _fore : Parent?.ForeColor ?? DefaultForeColor; set { if (Set(ref _fore, value, OnForeColorChanged)) PutAll(); } }
    public virtual Font Font { get => _font ?? Parent?.Font ?? DefaultFont; set { if (Set(ref _font, value, OnFontChanged, AutoSize)) PutAll(); } }
    public virtual Cursor Cursor { get => _cursor ?? Parent?.Cursor ?? Cursors.Default; set => Set(ref _cursor, value); }
    public virtual Image? BackgroundImage { get => _backgroundImage; set => Set(ref _backgroundImage, value); }
    public virtual ImageLayout BackgroundImageLayout { get; set { field = value; Put(); } } = ImageLayout.Tile;
    public virtual void ResetBackColor() => BackColor = Color.Empty;
    public virtual void ResetForeColor() => ForeColor = Color.Empty;
    public virtual void ResetText() => Text = "";
    internal Color GivenBack => _back;
    internal Color GivenFore => !_fore.IsEmpty ? _fore : Parent?.GivenFore ?? Color.Empty;
    internal Font? GivenFont => _font ?? Parent?.GivenFont;

    // Where it is.

    public Rectangle Bounds { get => _bounds; set => SetBounds(value.X, value.Y, value.Width, value.Height); }
    public Point Location { get => _bounds.Location; set => SetBounds(value.X, value.Y, Width, Height); }
    public Size Size { get => _bounds.Size; set => SetBounds(Left, Top, value.Width, value.Height); }
    public int Left { get => _bounds.X; set => SetBounds(value, Top, Width, Height); }
    public int Top { get => _bounds.Y; set => SetBounds(Left, value, Width, Height); }
    public int Width { get => _bounds.Width; set => SetBounds(Left, Top, value, Height); }
    public int Height { get => _bounds.Height; set => SetBounds(Left, Top, Width, value); }
    public int Right => _bounds.Right;
    public int Bottom => _bounds.Bottom;
    internal virtual Size Frame => default;
    public Size ClientSize { get => Size - Frame; set => SetClientSizeCore(value.Width, value.Height); }
    protected virtual void SetClientSizeCore(int x, int y) => Size = new Size(x, y) + Frame;
    public Rectangle ClientRectangle => new(default, ClientSize);
    public virtual Rectangle DisplayRectangle => new(Padding.Left, Padding.Top, ClientSize.Width - Padding.Horizontal, ClientSize.Height - Padding.Vertical);

    public void SetBounds(int x, int y, int width, int height)
    {
        (_held, Asked) = (null, new(width, height));
        Place(new(x, y, width, height));
        Parent?.PerformLayout();
        ((_face?.Parent as UIElement) is Place p ? p : null)?.InvalidateMeasure();
    }
    /// <summary>The size that it was given, whatever its place made of it.</summary>
    internal Size Asked;
    internal Size Natural => AutoSize ? Size : Asked;
    protected virtual void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified) => SetBounds(x, y, width, height);

    internal void Place(Rectangle to)
    {
        static int Between(int v, int min, int max) => Math.Max(min, max > 0 ? Math.Min(v, max) : Math.Max(0, v));
        to.Size = new(Between(to.Width, MinimumSize.Width, MaximumSize.Width), Between(to.Height, MinimumSize.Height, MaximumSize.Height));
        var was = _bounds;
        if (was == to) return;
        _bounds = to;
        if (_face?.Parent is Field) Field.Put(_face);
        if (was.Location != to.Location) { OnLocationChanged(EventArgs.Empty); OnMove(EventArgs.Empty); }
        if (was.Size == to.Size) return;
        OnResize(EventArgs.Empty);
        OnSizeChanged(EventArgs.Empty);
        PerformLayout();
        if (Draws) Invalidate();
    }

    public Size PreferredSize => GetPreferredSize(default);
    public virtual Size GetPreferredSize(Size proposedSize)
    {
        if (Controls.Count > 0) return Around() + new Size(Padding.Right, Padding.Bottom) + Frame;
        if (!CanShow || Face.Inner is not { } inner) return Size;
        inner.Measure(new(proposedSize.Width > 0 ? proposedSize.Width : double.PositiveInfinity, double.PositiveInfinity));
        return new((int)Math.Ceiling(inner.DesiredSize.Width), (int)Math.Ceiling(inner.DesiredSize.Height));
    }
    /// <summary>How much room those in it need. Who goes with an edge needs no more than that the edge is there.</summary>
    internal Size Around()
    {
        var (stand, dock, fill) = (default(Size), default(Size), default(Size));
        static Size Most(Size a, int width, int height) => new(Math.Max(a.Width, width), Math.Max(a.Height, height));
        foreach (Control c in Controls)
        {
            if (!c.Wanted) continue;
            if (c.Dock is DockStyle.Left or DockStyle.Right) dock.Width += c.Width;
            else if (c.Dock is DockStyle.Top or DockStyle.Bottom) dock.Height += c.Height;
            else if (c.Dock == DockStyle.Fill) fill = c.Controls.Count > 0 ? Most(fill, c.Around().Width, c.Around().Height) : fill;
            else stand = Most(stand, (c.Anchor & AnchorStyles.Right) == 0 ? c.Right + c.Margin.Right : 0, (c.Anchor & AnchorStyles.Bottom) == 0 ? c.Bottom + c.Margin.Bottom : 0);
        }
        return Most(stand, dock.Width + fill.Width, dock.Height + fill.Height);
    }

    // How it lays out what stands in it.

    private int _suspended;
    private Size? _held; // How far its right and lower edges are from those of what it stands in.

    public void SuspendLayout() => _suspended++;
    public void ResumeLayout() => ResumeLayout(true);
    public void ResumeLayout(bool performLayout)
    {
        if (_suspended > 0 && --_suspended > 0) return;
        if (performLayout) PerformLayout(); else foreach (Control c in Controls) c.Hold(DisplayRectangle);
    }
    public void PerformLayout() => PerformLayout(this, null);
    public void PerformLayout(Control? affectedControl, string? affectedProperty)
    {
        if (_suspended > 0) return;
        _suspended++;
        try { OnLayout(new LayoutEventArgs(affectedControl, affectedProperty)); }
        finally { _suspended--; }
        _face?.Field.Spread();
    }
    private void Hold(Rectangle area) => _held ??= new(area.Right - Right, area.Bottom - Bottom);

    internal virtual void Arrange()
    {
        var area = DisplayRectangle;
        for (var i = Controls.Count - 1; i >= 0; i--) // What is farthest behind comes first.
        {
            var c = Controls[i];
            if (!c.Wanted) continue;
            if (c.AutoSize && c.Dock != DockStyle.Fill) c.Place(new(c.Location, c.Fitting(c.Dock is DockStyle.Top or DockStyle.Bottom ? area.Width : 0)));
            switch (c.Dock)
            {
                case DockStyle.Top: c.Place(new(area.X, area.Y, area.Width, c.Height)); area.Y += c.Height; area.Height -= c.Height; break;
                case DockStyle.Bottom: c.Place(new(area.X, area.Bottom - c.Height, area.Width, c.Height)); area.Height -= c.Height; break;
                case DockStyle.Left: c.Place(new(area.X, area.Y, c.Width, area.Height)); area.X += c.Width; area.Width -= c.Width; break;
                case DockStyle.Right: c.Place(new(area.Right - c.Width, area.Y, c.Width, area.Height)); area.Width -= c.Width; break;
                case DockStyle.Fill: c.Place(area); break;
                default:
                    var (b, whole) = (c.Bounds, DisplayRectangle);
                    if (c._held is not { } held) { c.Hold(whole); break; }
                    var (left, right, top, bottom) = ((c.Anchor & AnchorStyles.Left) != 0, (c.Anchor & AnchorStyles.Right) != 0, (c.Anchor & AnchorStyles.Top) != 0, (c.Anchor & AnchorStyles.Bottom) != 0);
                    var (dx, dy) = (whole.Right - held.Width - b.Right, whole.Bottom - held.Height - b.Bottom);
                    if (right) { if (left) b.Width += dx; else b.X += dx; }
                    if (bottom) { if (top) b.Height += dy; else b.Y += dy; }
                    c.Place(b);
                    break;
            }
        }
    }
    internal Size Fitting(int width) => GetPreferredSize(new(width, 0));

    // What it stands in, and what stands in it.

    private Control? _parent;
    public Control? Parent { get => _parent; set { if (_parent == value) return; if (value == null) _parent!.Controls.Remove(this); else value.Controls.Add(this); } }
    internal void Stand(Control? parent) { (_parent, _held) = (parent, null); OnParentChanged(EventArgs.Empty); PutAll(); }
    public Control? TopLevelControl { get { var c = this; while (c.Parent is { } p) c = p; return c; } }
    public ControlCollection Controls { get; }
    public bool HasChildren => Controls.Count > 0;
    protected virtual ControlCollection CreateControlsInstance() => new(this);
    public Form? FindForm() { var c = this; while (c is not null and not Form) c = c.Parent; return c as Form; }
    public bool Contains(Control? control) { for (var c = control?.Parent; c != null; c = c.Parent) if (c == this) return true; return false; }
    public Control? GetChildAtPoint(Point pt) => Controls.Cast<Control>().FirstOrDefault(c => c.Visible && c.Bounds.Contains(pt));
    public Control? GetNextControl(Control? ctl, bool forward)
    {
        var all = Controls.Cast<Control>().OrderBy(c => c.TabIndex).ToList();
        var i = ctl == null ? (forward ? 0 : all.Count - 1) : all.IndexOf(ctl) + (forward ? 1 : -1);
        return i >= 0 && i < all.Count ? all[i] : null;
    }
    public void BringToFront() => Parent?.Controls.SetChildIndex(this, 0);
    public void SendToBack() => Parent?.Controls.SetChildIndex(this, Parent.Controls.Count - 1);

    public class ControlCollection(Control owner) : Layout.ArrangedElementCollection(new List<Control>()), IList
    {
        private List<Control> _all => (List<Control>)Inner;
        public Control Owner => owner;
        public virtual Control this[int index] => _all[index];
        public virtual Control? this[string? key] => _all.Find(c => string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase));
        public virtual void Add(Control? value)
        {
            if (value == null) return;
            if (value is Form { TopLevel: true }) throw new ArgumentException("Top-level control cannot be added to a control.", nameof(value));
            if (value.Parent == owner) { value.SendToBack(); return; }
            value.Parent?.Controls.Remove(value);
            _all.Add(value);
            value.Stand(owner);
            Changed();
            owner.OnControlAdded(new(value));
        }
        public virtual void AddRange(params Control[] controls) { owner.SuspendLayout(); foreach (var c in controls) Add(c); owner.ResumeLayout(true); }
        public virtual void Remove(Control? value)
        {
            if (value == null || !_all.Remove(value)) return;
            value.Stand(null);
            Changed();
            owner.OnControlRemoved(new(value));
        }
        public void RemoveAt(int index) => Remove(_all[index]);
        public virtual void RemoveByKey(string? key) => Remove(this[key]);
        public virtual void Clear() { foreach (var c in _all.ToArray()) Remove(c); }
        public bool Contains(Control? control) => control != null && _all.Contains(control);
        public virtual bool ContainsKey(string? key) => this[key] != null;
        public int IndexOf(Control? control) => control == null ? -1 : _all.IndexOf(control);
        public int GetChildIndex(Control child) => IndexOf(child);
        public virtual void SetChildIndex(Control child, int newIndex)
        {
            if (!_all.Remove(child)) return;
            _all.Insert(Math.Clamp(newIndex, 0, _all.Count), child);
            Changed();
        }
        public Control[] Find(string key, bool searchAllChildren) => [.. _all.Where(c => string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase)), .. searchAllChildren ? _all.SelectMany(c => c.Controls.Find(key, true)) : []];
        private void Changed() { owner._face?.Field.Take(); owner.PerformLayout(); }
        public override IEnumerator GetEnumerator() => _all.GetEnumerator();
        private protected override void Put(int index, object value) { if (index != Count) throw new NotSupportedException(); Add((Control)value); }
        private protected override void Take(int index) => RemoveAt(index);
    }

    // What is seen of it.

    private Face? _face;
    private static int _handles = 0x10000;
    private static readonly Dictionary<IntPtr, WeakReference<Control>> ByHandle = [];
    private IntPtr _handle;

    /// <summary>Elements can be made only where WPF runs.</summary>
    internal static bool CanShow => Dispatcher.FromThread(Thread.CurrentThread) != null;
    internal Face Face
    {
        get
        {
            if (_face != null) return _face;
            _face = new Face(this);
            _face.Field.Take();
            if (Make() is { } inner) _face.Inner = inner;
            Put();
            Listen(_face);
            OnHandleCreated(EventArgs.Empty);
            OnCreateControl();
            PerformLayout();
            if (Draws) Invalidate();
            return _face;
        }
    }
    internal bool HasFace => _face != null;

    /// <summary>The element of WPF that does the work of this control.</summary>
    internal virtual FrameworkElement? Make() => null;
    /// <summary>Tells the face everything that there is to tell.</summary>
    internal virtual void Put()
    {
        if (_face is not { } f) return;
        if (!f.Dispatcher.CheckAccess()) { f.Dispatcher.BeginInvoke(Put); return; }
        f.Visibility = _visible ? Visibility.Visible : Visibility.Collapsed;
        f.IsEnabled = _enabled;
        f.Background = Looks.Of(_backgroundImage, BackgroundImageLayout) ?? (_back.IsEmpty ? System.Windows.Media.Brushes.Transparent : Looks.Of(_back));
        f.Cursor = _cursor?.Its;
        f.ToolTip = ToolTip.Of(this);
        f.ContextMenu = ContextMenuStrip?.Menu;
        if (AccessibleName is { } n) System.Windows.Automation.AutomationProperties.SetName(f, n);
        if (_font != null) Looks.Put(f, _font); else if (_wore != null) Looks.Plain(f);
        if (!_fore.IsEmpty) f.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Looks.Of(_fore));
        KeyboardNavigation.SetTabIndex(f, _tabIndex);
        if (f.Inner is not W.Control c) return;
        c.TabIndex = _tabIndex;
        c.IsTabStop = _tabStop;
        if (!_back.IsEmpty) c.Background = Looks.Of(_back);
        if (!GivenFore.IsEmpty) c.Foreground = Looks.Of(GivenFore);
        if (GivenFont is { } font) Looks.Put(c, font); else if (_wore != null) Looks.Plain(c);
        _wore = GivenFont;
    }
    /// <summary>The font that its element has got. It must go again when the app takes it back.</summary>
    private Font? _wore;
    private void PutAll() { Put(); foreach (Control c in Controls) c.PutAll(); }

    public IntPtr Handle
    {
        get
        {
            if (_handle == 0) lock (ByHandle) ByHandle[_handle = ++_handles] = new(this);
            if (CanShow) _ = Face;
            return _handle;
        }
    }
    public bool IsHandleCreated => _face != null;
    public bool Created => _face != null && !IsDisposed;
    public bool IsDisposed { get; private set; }
    public bool Disposing { get; private set; }
    public static Control? FromHandle(IntPtr handle) { lock (ByHandle) return ByHandle.TryGetValue(handle, out var c) && c.TryGetTarget(out var t) ? t : null; }
    public static Control? FromChildHandle(IntPtr handle) => FromHandle(handle);
    public void CreateControl() { if (CanShow) _ = Face; }
    protected virtual void CreateHandle() => CreateControl();
    protected virtual void DestroyHandle() { }
    protected void RecreateHandle() { }
    protected virtual CreateParams CreateParams => new() { Caption = Text, X = Left, Y = Top, Width = Width, Height = Height };
    protected virtual void WndProc(ref Message m) { }
    protected virtual void DefWndProc(ref Message m) { }
    protected virtual bool DoubleBuffered { get; set; }
    protected bool ResizeRedraw { get; set; }
    private ControlStyles _styles = ControlStyles.UserPaint | ControlStyles.StandardClick | ControlStyles.Selectable | ControlStyles.StandardDoubleClick;
    protected void SetStyle(ControlStyles flag, bool value) => _styles = value ? _styles | flag : _styles & ~flag;
    protected bool GetStyle(ControlStyles flag) => (_styles & flag) == flag;
    protected void UpdateStyles() { }

    protected override void Dispose(bool disposing)
    {
        if (IsDisposed) return;
        Disposing = true;
        if (disposing) { Parent = null; foreach (var c in Controls.Cast<Control>().ToArray()) c.Dispose(); }
        (IsDisposed, Disposing) = (true, false);
        if (_face != null) OnHandleDestroyed(EventArgs.Empty);
        base.Dispose(disposing);
    }

    // Its own drawing.

    private bool _drawing;
    private bool Draws => Paint != null || GetType().GetMethod(nameof(OnPaint), Reflection.BindingFlags.Instance | Reflection.BindingFlags.NonPublic, [typeof(PaintEventArgs)])!.DeclaringType!.Assembly != typeof(Control).Assembly;

    /// <summary>What is seen of it shall be drawn again, by whoever has drawn it.</summary>
    internal virtual void Again() { }
    public void Invalidate()
    {
        if (_face == null) return;
        if (_face.Dispatcher.CheckAccess()) Again(); else _face.Dispatcher.BeginInvoke(Again);
        DrawAgain();
    }
    /// <summary>Its own drawing is made again, a moment later.</summary>
    internal void DrawAgain()
    {
        if (_face == null || _drawing || !Draws) return;
        _drawing = true;
        _face.Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { _drawing = false; Draw(); });
    }
    public void Invalidate(bool invalidateChildren) => Invalidate();
    public void Invalidate(Rectangle rc) => Invalidate();
    public void Invalidate(Rectangle rc, bool invalidateChildren) => Invalidate();
    public void Invalidate(Region? region) => Invalidate();
    public void Invalidate(Region? region, bool invalidateChildren) => Invalidate();
    public void Update() { if (_drawing) Draw(); }
    public virtual void Refresh() { Invalidate(); Update(); }
    public Graphics CreateGraphics() => Graphics.FromImage(new Bitmap(Math.Max(1, Width), Math.Max(1, Height)));

    /// <summary>What it draws itself lies over the element that does its work, not behind it.</summary>
    internal virtual bool DrawsOver => false;
    private void Draw()
    {
        if (_face == null || ClientSize is not { Width: > 0, Height: > 0 } size) return;
        using var image = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(image))
        {
            var e = new PaintEventArgs(g, new(default, size));
            if (!DrawsOver) OnPaintBackground(e);
            OnPaint(e);
        }
        _face.Painted = Looks.Of(image);
    }
    protected virtual void OnPaint(PaintEventArgs e) => Paint?.Invoke(this, e);
    protected virtual void OnPaintBackground(PaintEventArgs pevent) { if (!_back.IsEmpty) pevent.Graphics.Clear(_back); }

    // The mouse and the keys.

    private MouseButton? _pressed;
    public static Keys ModifierKeys => Pressing.Modifiers;
    public static MouseButtons MouseButtons => Pressing.Buttons;
    public static Point MousePosition => Cursor.Position;
    public virtual bool Focused => _face is { IsKeyboardFocusWithin: true } f && Keyboard.FocusedElement is DependencyObject o && Face.Around(o) == f;
    public bool ContainsFocus => _face is { IsKeyboardFocusWithin: true };
    public bool CanFocus => Visible && Enabled && _face != null;
    public bool CanSelect => CanFocus && GetStyle(ControlStyles.Selectable);
    public bool Capture { get => _face?.IsMouseCaptureWithin == true; set { if (value) _face?.CaptureMouse(); else if (_face?.IsMouseCaptured == true) _face.ReleaseMouseCapture(); } }
    public bool Focus()
    {
        if (_face == null) return false;
        if (_face.Inner is { Focusable: true } i) return i.Focus();
        return Controls.Cast<Control>().OrderBy(c => c.TabIndex).FirstOrDefault(c => c.CanSelect && c.TabStop && c is not Label)?.Focus() ?? _face.Focus();
    }
    public void Select() => Focus();
    public bool SelectNextControl(Control? ctl, bool forward, bool tabStopOnly, bool nested, bool wrap) => (ctl?._face ?? _face)?.MoveFocus(new(forward ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous)) == true;
    public void Show() => Visible = true;
    public void Hide() => Visible = false;
    protected virtual bool IsInputKey(Keys keyData) => false;
    protected virtual bool IsInputChar(char charCode) => true;
    protected virtual bool ProcessCmdKey(ref Message msg, Keys keyData) => Parent?.ProcessCmdKey(ref msg, keyData) ?? false;
    protected virtual bool ProcessDialogKey(Keys keyData) => Parent?.ProcessDialogKey(keyData) ?? false;

    public Point PointToScreen(Point p)
    {
        if (_face == null || PresentationSource.FromVisual(_face) == null) return p;
        var at = _face.PointToScreen(new(p.X, p.Y));
        return new((int)at.X, (int)at.Y);
    }
    public Point PointToClient(Point p)
    {
        if (_face == null || PresentationSource.FromVisual(_face) == null) return p;
        var at = _face.PointFromScreen(new(p.X, p.Y));
        return new((int)at.X, (int)at.Y);
    }
    public Rectangle RectangleToScreen(Rectangle r) => new(PointToScreen(r.Location), r.Size);
    public Rectangle RectangleToClient(Rectangle r) => new(PointToClient(r.Location), r.Size);

    private void Listen(Face f)
    {
        bool Mine(RoutedEventArgs e) => Face.Around(e.OriginalSource as DependencyObject) == f;
        MouseEventArgs M(System.Windows.Input.MouseEventArgs e, MouseButtons b, int clicks, int delta = 0) { var p = e.GetPosition(f); return new HandledMouseEventArgs(b, clicks, (int)p.X, (int)p.Y, delta); }
        // A second press soon after the first is a double click, and no click any more. A button is only pressed twice.
        var clicks = 1;
        f.AddHandler(Down, new MouseButtonEventHandler((_, e) =>
        {
            if (!Mine(e)) return;
            (_pressed, clicks) = (e.ChangedButton, e.ClickCount % 2 == 0 && !ClicksItself ? 2 : 1);
            if (e.ChangedButton == MouseButton.Left && f.Inner == null && GetStyle(ControlStyles.Selectable)) f.Focus();
            OnMouseDown(M(e, Pressing.Of(e.ChangedButton), clicks));
        }), true);
        f.AddHandler(UIElement.MouseUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (!Mine(e)) return;
            var m = M(e, Pressing.Of(e.ChangedButton), clicks);
            var isClick = e.ChangedButton == _pressed && ClientRectangle.Contains(m.Location) && (e.ChangedButton == MouseButton.Left || HearsRight);
            _pressed = null;
            if (isClick && clicks == 2) { OnDoubleClick(m); OnMouseDoubleClick(m); }
            else if (isClick) { if (!ClicksItself) OnClick(m); OnMouseClick(m); }
            OnMouseUp(m);
        }), true);
        f.MouseMove += (_, e) => { if (Mine(e)) OnMouseMove(M(e, Pressing.Buttons, 0)); };
        f.MouseEnter += (_, _) => OnMouseEnter(EventArgs.Empty);
        f.MouseLeave += (_, _) => OnMouseLeave(EventArgs.Empty);
        f.MouseWheel += (_, e) => { if (!Mine(e)) return; var m = (HandledMouseEventArgs)M(e, MouseButtons.None, 0, e.Delta); OnMouseWheel(m); if (m.Handled) e.Handled = true; };
        f.PreviewKeyDown += (_, e) =>
        {
            if (!Mine(e)) return;
            var key = Pressing.Of(e) | Pressing.Modifiers;
            var m = Message.Create(_handle, 0x100, (IntPtr)(int)(key & Keys.KeyCode), 0);
            if (ProcessCmdKey(ref m, key)) { e.Handled = true; return; }
            OnPreviewKeyDown(new(key));
            var k = new KeyEventArgs(key);
            if (FindForm() is { KeyPreview: true } form && form != this) form.OnKeyDown(k);
            if (!k.Handled) OnKeyDown(k);
            if (k.Handled) e.Handled = true;
        };
        f.PreviewKeyUp += (_, e) => { if (!Mine(e)) return; var k = new KeyEventArgs(Pressing.Of(e) | Pressing.Modifiers); OnKeyUp(k); if (k.Handled) e.Handled = true; };
        f.PreviewTextInput += (_, e) => { if (!Mine(e)) return; foreach (var c in e.Text ?? "") { var k = new KeyPressEventArgs(c); OnKeyPress(k); if (k.Handled) e.Handled = true; } };
        f.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is true) { OnEnter(EventArgs.Empty); return; }
            OnLeave(EventArgs.Empty);
            if (!CausesValidation) return;
            var c = new CancelEventArgs();
            OnValidating(c);
            if (!c.Cancel) OnValidated(EventArgs.Empty);
        };
        f.GotKeyboardFocus += (_, e) => { if (Mine(e)) OnGotFocus(EventArgs.Empty); };
        f.LostKeyboardFocus += (_, e) => { if (Mine(e)) OnLostFocus(EventArgs.Empty); };
    }
    /// <summary>Its element says when it is clicked, with a key too.</summary>
    internal virtual bool ClicksItself => false;
    /// <summary>A click with the right button is a click too.</summary>
    internal virtual bool HearsRight => !ClicksItself;
    /// <summary>What it hears when a button of the mouse goes down: before its element does something, or afterwards.</summary>
    internal virtual RoutedEvent Down => UIElement.MouseDownEvent;

    // The thread it lives on.

    private Dispatcher? Its => _face?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher;
    public bool InvokeRequired => Its is { } d && !d.CheckAccess();
    public object? Invoke(Delegate method) => Invoke(method, null);
    public object? Invoke(Delegate method, params object?[]? args) => InvokeRequired ? Its!.Invoke(() => method.DynamicInvoke(args)) : method.DynamicInvoke(args);
    public void Invoke(Action method) { if (InvokeRequired) Its!.Invoke(method); else method(); }
    public T Invoke<T>(Func<T> method) => InvokeRequired ? Its!.Invoke(method) : method();
    public IAsyncResult BeginInvoke(Delegate method) => BeginInvoke(method, null);
    public IAsyncResult BeginInvoke(Action method) => BeginInvoke(method, null);
    public IAsyncResult BeginInvoke(Delegate method, params object?[]? args)
    {
        var done = new TaskCompletionSource<object?>();
        void Do() { try { done.SetResult(method.DynamicInvoke(args)); } catch (Reflection.TargetInvocationException e) { done.SetException(e.InnerException!); } }
        if (Its is { } d) d.BeginInvoke(Do); else Do();
        return done.Task;
    }
    public object? EndInvoke(IAsyncResult asyncResult) => ((Task<object?>)asyncResult).GetAwaiter().GetResult();

    // What happens to it.

    public event EventHandler? Click, DoubleClick, TextChanged, EnabledChanged, VisibleChanged, LocationChanged, Move, Resize, SizeChanged, ParentChanged, DockChanged, BackColorChanged, ForeColorChanged, FontChanged,
        MouseEnter, MouseLeave, Enter, Leave, GotFocus, LostFocus, Validated, HandleCreated, HandleDestroyed;
#pragma warning disable CS0067 // Nobody says these here.
    public event EventHandler? MouseHover, MouseCaptureChanged;
#pragma warning restore CS0067
    public event CancelEventHandler? Validating;
    public event MouseEventHandler? MouseDown, MouseUp, MouseMove, MouseClick, MouseDoubleClick, MouseWheel;
    public event KeyEventHandler? KeyDown, KeyUp;
    public event KeyPressEventHandler? KeyPress;
    public event PreviewKeyDownEventHandler? PreviewKeyDown;
    public event PaintEventHandler? Paint;
    public event LayoutEventHandler? Layout;
    public event ControlEventHandler? ControlAdded, ControlRemoved;

    protected virtual void OnClick(EventArgs e) => Click?.Invoke(this, e);
    protected virtual void OnDoubleClick(EventArgs e) => DoubleClick?.Invoke(this, e);
    protected virtual void OnTextChanged(EventArgs e) => TextChanged?.Invoke(this, e);
    protected virtual void OnEnabledChanged(EventArgs e) => EnabledChanged?.Invoke(this, e);
    protected virtual void OnVisibleChanged(EventArgs e) => VisibleChanged?.Invoke(this, e);
    protected virtual void OnLocationChanged(EventArgs e) => LocationChanged?.Invoke(this, e);
    protected virtual void OnMove(EventArgs e) => Move?.Invoke(this, e);
    protected virtual void OnResize(EventArgs e) => Resize?.Invoke(this, e);
    protected virtual void OnSizeChanged(EventArgs e) => SizeChanged?.Invoke(this, e);
    protected virtual void OnParentChanged(EventArgs e) => ParentChanged?.Invoke(this, e);
    protected virtual void OnBackColorChanged(EventArgs e) => BackColorChanged?.Invoke(this, e);
    protected virtual void OnForeColorChanged(EventArgs e) => ForeColorChanged?.Invoke(this, e);
    protected virtual void OnFontChanged(EventArgs e) => FontChanged?.Invoke(this, e);
    protected virtual void OnMouseEnter(EventArgs e) => MouseEnter?.Invoke(this, e);
    protected virtual void OnMouseLeave(EventArgs e) => MouseLeave?.Invoke(this, e);
    protected virtual void OnEnter(EventArgs e) => Enter?.Invoke(this, e);
    protected virtual void OnLeave(EventArgs e) => Leave?.Invoke(this, e);
    protected virtual void OnGotFocus(EventArgs e) => GotFocus?.Invoke(this, e);
    protected virtual void OnLostFocus(EventArgs e) => LostFocus?.Invoke(this, e);
    protected virtual void OnValidating(CancelEventArgs e) => Validating?.Invoke(this, e);
    protected virtual void OnValidated(EventArgs e) => Validated?.Invoke(this, e);
    protected virtual void OnHandleCreated(EventArgs e) => HandleCreated?.Invoke(this, e);
    protected virtual void OnHandleDestroyed(EventArgs e) => HandleDestroyed?.Invoke(this, e);
    protected virtual void OnCreateControl() { }
    protected virtual void OnMouseDown(MouseEventArgs e) => MouseDown?.Invoke(this, e);
    protected virtual void OnMouseUp(MouseEventArgs e) => MouseUp?.Invoke(this, e);
    protected virtual void OnMouseMove(MouseEventArgs e) => MouseMove?.Invoke(this, e);
    protected virtual void OnMouseClick(MouseEventArgs e) => MouseClick?.Invoke(this, e);
    protected virtual void OnMouseDoubleClick(MouseEventArgs e) => MouseDoubleClick?.Invoke(this, e);
    protected virtual void OnMouseWheel(MouseEventArgs e) => MouseWheel?.Invoke(this, e);
    protected virtual void OnKeyDown(KeyEventArgs e) => KeyDown?.Invoke(this, e);
    protected virtual void OnKeyUp(KeyEventArgs e) => KeyUp?.Invoke(this, e);
    protected virtual void OnKeyPress(KeyPressEventArgs e) => KeyPress?.Invoke(this, e);
    protected virtual void OnPreviewKeyDown(PreviewKeyDownEventArgs e) => PreviewKeyDown?.Invoke(this, e);
    protected virtual void OnControlAdded(ControlEventArgs e) => ControlAdded?.Invoke(this, e);
    protected virtual void OnControlRemoved(ControlEventArgs e) => ControlRemoved?.Invoke(this, e);
    protected virtual void OnLayout(LayoutEventArgs levent) { Arrange(); Layout?.Invoke(this, levent); }
    protected void InvokeOnClick(Control? toInvoke, EventArgs e) => toInvoke?.OnClick(e);

    public override string ToString() => $"{GetType()}, Text: {Text}";
}

/// <summary>A control of COM. It stays empty: there are only the names, so that an app loads that has one in a corner of it.</summary>
public abstract class AxHost : Control
{
    protected AxHost(string clsid) : this(clsid, 0) { }
    protected AxHost(string clsid, int flags) => throw new PlatformNotSupportedException($"Controls of COM cannot be shown here: {clsid}.");

    public class ConnectionPointCookie
    {
        public ConnectionPointCookie(object source, object sink, Type eventInterface) => throw new PlatformNotSupportedException($"Events of COM do not come through here: {eventInterface}.");
        public void Disconnect() { }
    }
}

/// <summary>What is seen of a control: what it draws itself, the element that does its work, and the faces of those in it.</summary>
internal sealed class Face : W.Grid
{
    public readonly Control Owner;
    public readonly Field Field;
    private W.Image? _painted;

    public Face(Control owner)
    {
        (Owner, Field) = (owner, new Field(owner));
        ClipToBounds = true;
        Focusable = false;
        Children.Add(Field);
    }

    public FrameworkElement? Inner
    {
        get;
        set
        {
            if (field == value) return;
            if (field != null) Children.Remove(field);
            field = value;
            if (value is W.ScrollViewer s) { Children.Remove(Field); s.Content = Field; }
            if (value != null) Children.Insert(_painted == null ? 0 : 1, value);
            if (value is not W.ScrollViewer && !Children.Contains(Field)) Children.Add(Field);
        }
    }

    public ImageSource? Painted
    {
        set
        {
            if (_painted == null) Children.Insert(Owner.DrawsOver ? Children.Count : 0, _painted = new W.Image { Stretch = Stretch.None, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false });
            _painted.Source = value;
        }
    }

    /// <summary>The face that something lies in.</summary>
    public static Face? Around(DependencyObject? o)
    {
        while (o is not null and not Face) o = (o is Visual ? VisualTreeHelper.GetParent(o) : null) ?? LogicalTreeHelper.GetParent(o);
        return o as Face;
    }
}

/// <summary>Where the faces of those lie that stand in a control, at the places that its layout gave them.</summary>
internal sealed class Field(Control owner) : W.Canvas
{
    public void Take()
    {
        Children.Clear();
        for (var i = owner.Controls.Count - 1; i >= 0; i--) // Here the first one lies at the top.
        {
            var f = owner.Controls[i].Face;
            (f.Parent as W.Panel)?.Children.Remove(f);
            Put(f);
            Children.Add(f);
        }
        foreach (Control c in owner.Controls) if (c.Wanted && ErrorProvider.Beside(c) is { } sign) Children.Add(sign.Element(c));
    }

    public static void Put(Face f)
    {
        var b = f.Owner.Bounds;
        SetLeft(f, b.X);
        SetTop(f, b.Y);
        (f.Width, f.Height) = (b.Width, b.Height);
        ErrorProvider.Beside(f.Owner)?.Stand(b);
    }

    /// <summary>What is scrolled must say how large it is.</summary>
    public void Spread() { if (Parent is W.ScrollViewer && owner.Around() is var s) (Width, Height) = (s.Width, s.Height); }
}

/// <summary>From what System.Drawing has to what WPF has.</summary>
internal static class Looks
{
    public static Brush Of(Color c) { var b = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B)); b.Freeze(); return b; }

    public static ImageSource? Of(Image? image)
    {
        if (image == null) return null;
        var s = new MemoryStream();
        image.Save(s, System.Drawing.Imaging.ImageFormat.Png);
        s.Position = 0;
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.StreamSource = s;
        b.EndInit();
        b.Freeze();
        return b;
    }

    /// <summary>A text with a picture before it. Without a picture it stays a text.</summary>
    public static object With(ImageList.Picture? picture, string text)
    {
        if (picture == null) return text;
        var both = new W.StackPanel { Orientation = W.Orientation.Horizontal };
        both.Children.Add(new W.Image { Source = picture.Source, Stretch = Stretch.None, Margin = new(0, 0, 3, 0) });
        both.Children.Add(new W.TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return both;
    }

    public static Brush? Of(Image? image, ImageLayout how) => Of(image) is not { } s ? null : new ImageBrush(s)
    {
        Stretch = how switch { ImageLayout.Stretch => Stretch.Fill, ImageLayout.Zoom => Stretch.Uniform, _ => Stretch.None },
        TileMode = how == ImageLayout.Tile ? TileMode.Tile : TileMode.None,
        AlignmentX = how == ImageLayout.None ? AlignmentX.Left : AlignmentX.Center,
        AlignmentY = how == ImageLayout.None ? AlignmentY.Top : AlignmentY.Center,
        ViewportUnits = how == ImageLayout.Tile ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox,
        Viewport = how == ImageLayout.Tile ? new(0, 0, s.Width, s.Height) : new(0, 0, 1, 1),
    };

    public static void Put(FrameworkElement to, Font font)
    {
        to.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, new System.Windows.Media.FontFamily(font.Name));
        to.SetValue(System.Windows.Documents.TextElement.FontSizeProperty, font.SizeInPoints * 96.0 / 72);
        to.SetValue(System.Windows.Documents.TextElement.FontWeightProperty, font.Bold ? FontWeights.Bold : FontWeights.Normal);
        to.SetValue(System.Windows.Documents.TextElement.FontStyleProperty, font.Italic ? FontStyles.Italic : FontStyles.Normal);
    }

    /// <summary>The font of the program again.</summary>
    public static void Plain(FrameworkElement of)
    {
        foreach (var p in new[] { System.Windows.Documents.TextElement.FontFamilyProperty, System.Windows.Documents.TextElement.FontSizeProperty, System.Windows.Documents.TextElement.FontWeightProperty, System.Windows.Documents.TextElement.FontStyleProperty }) of.ClearValue(p);
    }

    /// <summary>The letter to press with Alt stands after another sign there.</summary>
    public static string Access(string text, bool mnemonic = true)
    {
        text = text.Replace("_", "__", StringComparison.Ordinal);
        return mnemonic ? text.Replace("&&", "\0", StringComparison.Ordinal).Replace('&', '_').Replace('\0', '&') : text;
    }

    public static (System.Windows.HorizontalAlignment X, VerticalAlignment Y, TextAlignment Text) Of(ContentAlignment a)
    {
        var x = ((int)a & 0x111) != 0 ? 0 : ((int)a & 0x222) != 0 ? 1 : 2;
        return ((System.Windows.HorizontalAlignment)x, (int)a < 0x10 ? VerticalAlignment.Top : (int)a < 0x100 ? VerticalAlignment.Center : VerticalAlignment.Bottom, x == 0 ? TextAlignment.Left : x == 1 ? TextAlignment.Center : TextAlignment.Right);
    }
}

/// <summary>From the keys and buttons of WPF to those here.</summary>
internal static class Pressing
{
    public static Keys Of(System.Windows.Input.KeyEventArgs e) => (Keys)KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key);
    public static Keys Modifiers
    {
        get { var m = Keyboard.Modifiers; return ((m & System.Windows.Input.ModifierKeys.Shift) != 0 ? Keys.Shift : 0) | ((m & System.Windows.Input.ModifierKeys.Control) != 0 ? Keys.Control : 0) | ((m & System.Windows.Input.ModifierKeys.Alt) != 0 ? Keys.Alt : 0); }
    }
    public static MouseButtons Buttons => (Mouse.LeftButton == MouseButtonState.Pressed ? MouseButtons.Left : 0) | (Mouse.RightButton == MouseButtonState.Pressed ? MouseButtons.Right : 0) | (Mouse.MiddleButton == MouseButtonState.Pressed ? MouseButtons.Middle : 0);
    public static MouseButtons Of(MouseButton b) => b switch { MouseButton.Left => MouseButtons.Left, MouseButton.Right => MouseButtons.Right, MouseButton.Middle => MouseButtons.Middle, MouseButton.XButton1 => MouseButtons.XButton1, _ => MouseButtons.XButton2 };
}
