using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Threading;

namespace System.Windows.Forms;

using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using W = System.Windows.Controls;

// Strips with buttons, and menus.

public abstract class ToolStripItem : Component
{
    internal ToolStripItemCollection? In;
    private FrameworkElement? _made;
    private protected ToolStripItem() { }
    private protected ToolStripItem(string? text, Image? image, EventHandler? onClick) { Text = text ?? ""; Image = image; if (onClick != null) Click += onClick; }
    public virtual string Text { get; set { field = value ?? ""; Put(); } } = "";
    public string Name { get; set; } = "";
    public object? Tag { get; set; }
    public virtual Image? Image { get; set { field = value; Put(); } }
    public virtual bool Enabled { get; set { field = value; Put(); } } = true;
    public bool Visible { get; set { field = value; Put(); } } = true;
    public bool Available { get => Visible; set => Visible = value; }
    public string? ToolTipText { get; set { field = value; Put(); } }
    public ToolStripItemAlignment Alignment { get; set; }
    public virtual ToolStripItemDisplayStyle DisplayStyle { get; set { field = value; Put(); } } = ToolStripItemDisplayStyle.ImageAndText;
    public TextImageRelation TextImageRelation { get; set; } = TextImageRelation.ImageBeforeText;
    public System.Drawing.Color ImageTransparentColor { get; set; }
    public virtual bool AutoSize { get; set; } = true;
    public virtual Size Size { get; set { field = value; Put(); } }
    public int Width { get => Size.Width; set => Size = new(value, Size.Height); }
    public int Height { get => Size.Height; set => Size = new(Size.Width, value); }
    public ToolStrip? Owner => In?.Strip;
    public event EventHandler? Click;
    protected virtual void OnClick(EventArgs e) => Click?.Invoke(this, e);
    public void PerformClick() => Press();
    internal void Press() { if (!Enabled) return; OnClick(EventArgs.Empty); In?.Say(this); }

    internal FrameworkElement Element { get { if (_made == null) { _made = Make(); Put(); } return _made; } }
    internal abstract FrameworkElement Make();
    internal object Look
    {
        get
        {
            var (text, image) = ((DisplayStyle & ToolStripItemDisplayStyle.Text) != 0 && Text != "", (DisplayStyle & ToolStripItemDisplayStyle.Image) != 0 ? Looks.Of(Image) : null);
            if (image == null) return Looks.Access(Text);
            var all = new W.StackPanel { Orientation = W.Orientation.Horizontal };
            all.Children.Add(new W.Image { Source = image, Width = 16, Height = 16 });
            if (text) all.Children.Add(new W.AccessText { Text = Looks.Access(Text), Margin = new(4, 0, 0, 0) });
            return all;
        }
    }
    internal virtual void Put()
    {
        if (_made is not { } m) return;
        m.IsEnabled = Enabled;
        m.Visibility = Visible ? Visibility.Visible : Visibility.Collapsed;
        m.ToolTip = string.IsNullOrEmpty(ToolTipText) ? null : ToolTipText;
        if (!AutoSize && Width > 0) m.Width = Width;
        if (m is W.HeaderedItemsControl h) h.Header = Look; else if (m is W.ContentControl c) c.Content = Look;
    }
}

public class ToolStripItemCollection : Layout.ArrangedElementCollection, IList
{
    private List<ToolStripItem> Items => (List<ToolStripItem>)Inner;
    internal readonly ToolStrip? Strip;
    internal Func<W.ItemCollection?> Shown;
    internal ToolStripItemCollection(ToolStrip? strip, Func<W.ItemCollection?> shown) : base(new List<ToolStripItem>()) => (Strip, Shown) = (strip, shown);
    public virtual ToolStripItem this[int index] => Items[index];
    public virtual ToolStripItem? this[string key] => Items.FirstOrDefault(i => string.Equals(i.Name, key, StringComparison.OrdinalIgnoreCase));
    public ToolStripItem Add(string? text) => Add(text, null, null);
    public ToolStripItem Add(Image? image) => Add(null, image, null);
    public ToolStripItem Add(string? text, Image? image) => Add(text, image, null);
    public ToolStripItem Add(string? text, Image? image, EventHandler? onClick)
    {
        ToolStripItem i = text == "-" ? new ToolStripSeparator() : Strip is null or ToolStripDropDown or MenuStrip ? new ToolStripMenuItem(text, image, onClick) : new ToolStripButton(text, image, onClick);
        Add(i);
        return i;
    }
    public int Add(ToolStripItem value) { Insert(Count, value); return IndexOf(value); }
    public void AddRange(params ToolStripItem[] toolStripItems) { foreach (var i in toolStripItems) Add(i); }
    public void AddRange(ToolStripItemCollection toolStripItems) { foreach (var i in toolStripItems.Items.ToArray()) Add(i); }
    public void Insert(int index, ToolStripItem value)
    {
        value.In?.Remove(value); // It lies in one only.
        value.In = this;
        Items.Insert(index = Math.Min(index, Count), value);
        Shown()?.Insert(index, value.Element);
    }
    public void Remove(ToolStripItem value) { if (IndexOf(value) is var i and >= 0) RemoveAt(i); }
    public void RemoveAt(int index) { Items[index].In = null; Items.RemoveAt(index); Shown()?.RemoveAt(index); }
    public virtual void RemoveByKey(string key) { if (this[key] is { } i) Remove(i); }
    public virtual void Clear() { while (Count > 0) RemoveAt(Count - 1); }
    public bool Contains(ToolStripItem value) => Items.Contains(value);
    public int IndexOf(ToolStripItem value) => Items.IndexOf(value);
    public virtual int IndexOfKey(string key) => this[key] is { } i ? IndexOf(i) : -1;
    public void CopyTo(ToolStripItem[] array, int index) => Items.CopyTo(array, index);
    public virtual bool ContainsKey(string key) => this[key] != null;
    private protected override void Put(int index, object value) => Insert(index, (ToolStripItem)value);
    private protected override void Take(int index) => RemoveAt(index);
    internal void Say(ToolStripItem i) => Strip?.Say(i);
    internal void Fill() { if (Shown() is { } s) { s.Clear(); foreach (var i in Items) s.Add(i.Element); } }
}

public class ToolStripButton : ToolStripItem
{
    public ToolStripButton() { }
    public ToolStripButton(string? text) : this(text, null, null) { }
    public ToolStripButton(Image? image) : this(null, image, null) { }
    public ToolStripButton(string? text, Image? image) : this(text, image, null) { }
    public ToolStripButton(string? text, Image? image, EventHandler? onClick) : base(text, image, onClick) { }
    public bool CheckOnClick { get; set; }
    public bool Checked { get; set { if (field == value) return; field = value; Put(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }
    public event EventHandler? CheckedChanged;
    internal override FrameworkElement Make() { var b = new W.Primitives.ToggleButton(); b.Click += (_, _) => { if (CheckOnClick) Checked = !Checked; else Put(); Press(); }; return b; }
    internal override void Put() { base.Put(); if (In != null && Owner is { HasFace: true }) ((W.Primitives.ToggleButton)Element).IsChecked = Checked; }
}

public class ToolStripLabel : ToolStripItem
{
    public ToolStripLabel() { }
    public ToolStripLabel(string? text) : base(text, null, null) { }
    internal override FrameworkElement Make() { var l = new W.Label { Padding = new(3, 0, 3, 0), VerticalContentAlignment = VerticalAlignment.Center }; l.MouseLeftButtonUp += (_, _) => Press(); return l; }
}
public class ToolStripStatusLabel : ToolStripLabel
{
    public ToolStripStatusLabel() { }
    public ToolStripStatusLabel(string? text) : base(text) { }
    public bool Spring { get; set; }
}

public class ToolStripSeparator : ToolStripItem
{
    internal override FrameworkElement Make() => new W.Separator();
}

/// <summary>A control that stands in a strip.</summary>
public class ToolStripControlHost : ToolStripItem
{
    public ToolStripControlHost(Control c) { Control = c; base.Size = c.Size; }
    public ToolStripControlHost(Control c, string? name) : this(c) => Name = name ?? "";
    public Control Control { get; }
    public override string Text { get => Control?.Text ?? ""; set { if (Control != null) Control.Text = value ?? ""; } }
    public override bool Enabled { get => Control?.Enabled ?? true; set { if (Control != null) Control.Enabled = value; } }
    public override Size Size { get => base.Size; set { base.Size = value; if (Control != null) Control.Size = value; } }
    internal override FrameworkElement Make() => Control.Face;
    internal override void Put() { base.Put(); if (In != null && Width > 0) Element.Width = Width; }
}

public class ToolStripTextBox() : ToolStripControlHost(new TextBox())
{
    public TextBox TextBox => (TextBox)Control;
}

public class ToolStripProgressBar() : ToolStripControlHost(new ProgressBar { Size = new(100, 15) })
{
    public ToolStripProgressBar(string? name) : this() => Name = name ?? "";
    public ProgressBar ProgressBar => (ProgressBar)Control;
    public int Minimum { get => ProgressBar.Minimum; set => ProgressBar.Minimum = value; }
    public int Maximum { get => ProgressBar.Maximum; set => ProgressBar.Maximum = value; }
    public int Value { get => ProgressBar.Value; set => ProgressBar.Value = value; }
    public int Step { get => ProgressBar.Step; set => ProgressBar.Step = value; }
    public int MarqueeAnimationSpeed { get => ProgressBar.MarqueeAnimationSpeed; set => ProgressBar.MarqueeAnimationSpeed = value; }
    public ProgressBarStyle Style { get => ProgressBar.Style; set => ProgressBar.Style = value; }
    public void PerformStep() => ProgressBar.PerformStep();
    public void Increment(int value) => ProgressBar.Increment(value);
    internal override FrameworkElement Make() { var f = base.Make(); f.Height = Height; return f; }
}

public class ToolStripComboBox() : ToolStripControlHost(new ComboBox())
{
    public ComboBox ComboBox => (ComboBox)Control;
    public ComboBox.ObjectCollection Items => ComboBox.Items;
    public int SelectedIndex { get => ComboBox.SelectedIndex; set => ComboBox.SelectedIndex = value; }
    public object? SelectedItem { get => ComboBox.SelectedItem; set => ComboBox.SelectedItem = value; }
    public ComboBoxStyle DropDownStyle { get => ComboBox.DropDownStyle; set => ComboBox.DropDownStyle = value; }
    public event EventHandler? SelectedIndexChanged { add => ComboBox.SelectedIndexChanged += value; remove => ComboBox.SelectedIndexChanged -= value; }
}

public abstract class ToolStripDropDownItem : ToolStripItem
{
    private W.MenuItem? _item;
    private protected ToolStripDropDownItem(string? text, Image? image, EventHandler? onClick) : base(text, image, onClick) => DropDownItems = new(null, () => _item?.Items);
    public ToolStripItemCollection DropDownItems { get; }
    public bool HasDropDownItems => DropDownItems.Count > 0;
    public event EventHandler? DropDownOpening;
    protected virtual void OnDropDownOpening(EventArgs e) => DropDownOpening?.Invoke(this, e);
    internal W.MenuItem Menu
    {
        get
        {
            if (_item != null) return _item;
            _item = new();
            DropDownItems.Fill();
            _item.SubmenuOpened += (_, e) => { if (e.OriginalSource == _item) OnDropDownOpening(EventArgs.Empty); };
            _item.Click += (_, e) => { if (e.OriginalSource == _item) Press(); };
            return _item;
        }
    }
    internal override FrameworkElement Make() => Menu;
}

public class ToolStripMenuItem : ToolStripDropDownItem
{
    public ToolStripMenuItem() : this(null, null, (EventHandler?)null) { }
    public ToolStripMenuItem(string? text) : this(text, null, (EventHandler?)null) { }
    public ToolStripMenuItem(string? text, Image? image) : this(text, image, (EventHandler?)null) { }
    public ToolStripMenuItem(string? text, Image? image, EventHandler? onClick) : base(text, image, onClick) { }
    public ToolStripMenuItem(string? text, Image? image, params ToolStripItem[]? dropDownItems) : this(text, image, (EventHandler?)null) => DropDownItems.AddRange(dropDownItems ?? []);
    public bool CheckOnClick { get; set; }
    public bool Checked { get; set { if (field == value) return; field = value; Put(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }
    public Keys ShortcutKeys { get; set; }
    public string? ShortcutKeyDisplayString { get; set; }
    public event EventHandler? CheckedChanged;
    protected override void OnClick(EventArgs e) { if (CheckOnClick) Checked = !Checked; base.OnClick(e); }
    internal override void Put()
    {
        base.Put();
        if (In == null) return;
        var m = Menu;
        m.Header = Looks.Access(Text);
        m.Icon = Looks.Of(Image) is { } i ? new W.Image { Source = i, Width = 16, Height = 16 } : null;
        m.IsChecked = Checked;
        m.InputGestureText = ShortcutKeyDisplayString ?? (ShortcutKeys == 0 ? "" : ((ShortcutKeys & Keys.Control) != 0 ? "Ctrl+" : "") + ((ShortcutKeys & Keys.Alt) != 0 ? "Alt+" : "") + ((ShortcutKeys & Keys.Shift) != 0 ? "Shift+" : "") + (ShortcutKeys & Keys.KeyCode));
    }
}

public class ToolStripDropDownButton : ToolStripDropDownItem
{
    public ToolStripDropDownButton() : this(null, null, null) { }
    public ToolStripDropDownButton(string? text) : this(text, null, null) { }
    public ToolStripDropDownButton(string? text, Image? image, EventHandler? onClick) : base(text, image, onClick) { }
    internal override FrameworkElement Make() { var m = new W.Menu { Background = System.Windows.Media.Brushes.Transparent }; m.Items.Add(Menu); return m; }
    internal override void Put() { base.Put(); if (In != null) Menu.Header = Look; }
}

/// <summary>A button with a second one beside it that opens a menu.</summary>
public class ToolStripSplitButton : ToolStripDropDownItem
{
    private W.Button? _button;
    public ToolStripSplitButton() : this(null, null, (EventHandler?)null) { }
    public ToolStripSplitButton(string? text) : this(text, null, (EventHandler?)null) { }
    public ToolStripSplitButton(Image? image) : this(null, image, (EventHandler?)null) { }
    public ToolStripSplitButton(string? text, Image? image) : this(text, image, (EventHandler?)null) { }
    public ToolStripSplitButton(string? text, Image? image, EventHandler? onClick) : base(text, image, onClick) { }
    public ToolStripSplitButton(string? text, Image? image, params ToolStripItem[]? dropDownItems) : this(text, image, (EventHandler?)null) => DropDownItems.AddRange(dropDownItems ?? []);
    public ToolStripItem? DefaultItem { get; set { if (field == value) return; field = value; DefaultItemChanged?.Invoke(this, EventArgs.Empty); } }
    public event EventHandler? ButtonClick, DefaultItemChanged;
    protected virtual void OnButtonClick(EventArgs e) { DefaultItem?.PerformClick(); ButtonClick?.Invoke(this, e); }
    public void PerformButtonClick() { if (Enabled) OnButtonClick(EventArgs.Empty); }
    internal override FrameworkElement Make()
    {
        _button = new();
        _button.Click += (_, _) => { Press(); PerformButtonClick(); };
        var more = new W.Menu { Background = System.Windows.Media.Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        more.Items.Add(Menu);
        Menu.Header = "▾";
        return new W.StackPanel { Orientation = W.Orientation.Horizontal, Children = { _button, more } };
    }
    internal override void Put() { base.Put(); _button?.Content = Look; }
}

public class ToolStrip : ScrollableControl
{
    public ToolStrip() { Dock = DockStyle.Top; TabStop = false; Items = new(this, () => HasFace ? (Face.Inner as W.ItemsControl)?.Items : null); }
    public ToolStrip(params ToolStripItem[] items) : this() => Items.AddRange(items);
    protected override Size DefaultSize => new(100, 25);
    public virtual ToolStripItemCollection Items { get; }
    public ToolStripGripStyle GripStyle { get; set; } = ToolStripGripStyle.Visible;
    public Size ImageScalingSize { get; set; } = new(16, 16);
    public bool ShowItemToolTips { get; set; } = true;
    public bool Stretch { get; set; }
    public event ToolStripItemClickedEventHandler? ItemClicked;
    protected virtual void OnItemClicked(ToolStripItemClickedEventArgs e) => ItemClicked?.Invoke(this, e);
    internal void Say(ToolStripItem i) => OnItemClicked(new(i));
    internal virtual W.ItemsControl Bar() => new W.ToolBar { Focusable = false };
    internal override FrameworkElement Make() { var b = Bar(); foreach (ToolStripItem i in Items) b.Items.Add(i.Element); return b; }
}
public class MenuStrip : ToolStrip { protected override Size DefaultSize => new(200, 24); internal override W.ItemsControl Bar() => new W.Menu(); }
public class StatusStrip : ToolStrip
{
    public StatusStrip() => Dock = DockStyle.Bottom;
    protected override Size DefaultSize => new(200, 22);
    public bool SizingGrip { get; set; } = true;
    internal override W.ItemsControl Bar() => new W.Primitives.StatusBar();
}
/// <summary>The older bar at the lower edge. It shows its text or its panels.</summary>
public class StatusBar : Control
{
    public StatusBar() { Dock = DockStyle.Bottom; TabStop = false; Panels = new(this); }
    protected override Size DefaultSize => new(100, 22);
    public StatusBarPanelCollection Panels { get; }
    public bool ShowPanels { get; set { field = value; Put(); } }
    public bool SizingGrip { get; set; } = true;
    public event StatusBarPanelClickEventHandler? PanelClick;
    protected virtual void OnPanelClick(StatusBarPanelClickEventArgs e) => PanelClick?.Invoke(this, e);
    internal override FrameworkElement Make() => new W.Primitives.StatusBar();
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var bar = (W.Primitives.StatusBar)Face.Inner!;
        bar.Items.Clear();
        if (!ShowPanels) { bar.Items.Add(new W.TextBlock { Text = Text }); return; }
        var row = new W.Grid();
        foreach (var p in Panels.All)
        {
            row.ColumnDefinitions.Add(new() { MinWidth = p.MinWidth, Width = p.AutoSize switch { StatusBarPanelAutoSize.Spring => new(1, GridUnitType.Star), StatusBarPanelAutoSize.Contents => GridLength.Auto, _ => new(p.Width) } });
            var text = new W.TextBlock { Text = p.Text, Margin = new(4, 0, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = p.Alignment switch { HorizontalAlignment.Right => TextAlignment.Right, HorizontalAlignment.Center => TextAlignment.Center, _ => TextAlignment.Left }, ToolTip = p.ToolTipText == "" ? null : p.ToolTipText };
            text.MouseLeftButtonUp += (_, e) => { var at = e.GetPosition(Face); OnPanelClick(new(p, MouseButtons.Left, 1, (int)at.X, (int)at.Y)); };
            W.Grid.SetColumn(text, row.ColumnDefinitions.Count - 1);
            row.Children.Add(text);
        }
        bar.Items.Add(new W.Primitives.StatusBarItem { Content = row, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch, Padding = default });
    }

    public class StatusBarPanelCollection(StatusBar owner) : ShownItems<StatusBarPanel>, IList
    {
        internal new IReadOnlyList<StatusBarPanel> All => base.All;
        public virtual StatusBarPanel this[int index] { get => base.All[index]; set => Change(index, value); }
        public virtual StatusBarPanel? this[string? key] => base.All.Find(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
        public virtual int Add(StatusBarPanel value) { Put(Count, value); return Count - 1; }
        public virtual StatusBarPanel Add(string? text) { var p = new StatusBarPanel { Text = text ?? "" }; Add(p); return p; }
        public virtual void AddRange(params StatusBarPanel[] panels) { foreach (var p in panels) Add(p); }
        public virtual void Insert(int index, StatusBarPanel value) => Put(index, value);
        public virtual void Remove(StatusBarPanel value) => TakeOut(value);
        public bool Contains(StatusBarPanel? panel) => panel != null && base.All.Contains(panel);
        public int IndexOf(StatusBarPanel? panel) => panel == null ? -1 : base.All.IndexOf(panel);
        private protected override void Comes(StatusBarPanel item) => item.Parent = owner;
        private protected override void Goes(StatusBarPanel item) => item.Parent = null;
        private protected override void Changed() => owner.Put();
    }
}
public class StatusBarPanel : Component, ISupportInitialize
{
    public StatusBar? Parent { get; internal set; }
    public string Text { get; set { field = value ?? ""; Parent?.Put(); } } = "";
    public string Name { get; set; } = "";
    public object? Tag { get; set; }
    public int Width { get; set { field = value; Parent?.Put(); } } = 100;
    public int MinWidth { get; set { field = value; Parent?.Put(); } } = 10;
    public StatusBarPanelAutoSize AutoSize { get; set { field = value; Parent?.Put(); } } = StatusBarPanelAutoSize.None;
    public HorizontalAlignment Alignment { get; set { field = value; Parent?.Put(); } }
    public string ToolTipText { get; set { field = value ?? ""; Parent?.Put(); } } = "";
    public StatusBarPanelBorderStyle BorderStyle { get; set; } = StatusBarPanelBorderStyle.Sunken;
    public StatusBarPanelStyle Style { get; set; } = StatusBarPanelStyle.Text;
    public Icon? Icon { get; set; }
    public void BeginInit() { }
    public void EndInit() { }
    public override string ToString() => $"StatusBarPanel: {{{Text}}}";
}

public class ToolStripDropDown : ToolStrip
{
    private W.ContextMenu? _menu;
    public ToolStripDropDown() => Items.Shown = () => _menu?.Items;
    public event CancelEventHandler? Opening;
    public event EventHandler? Opened;
    public event ToolStripDropDownClosedEventHandler? Closed;
    protected virtual void OnClosed(ToolStripDropDownClosedEventArgs e) => Closed?.Invoke(this, e);
    protected virtual void OnOpening(CancelEventArgs e) => Opening?.Invoke(this, e);
    protected virtual void OnOpened(EventArgs e) => Opened?.Invoke(this, e);
    internal W.ContextMenu Menu
    {
        get
        {
            if (_menu != null) return _menu;
            _menu = new();
            Items.Fill();
            _menu.Opened += (_, _) => { var e = new CancelEventArgs(); OnOpening(e); if (e.Cancel) _menu.IsOpen = false; else OnOpened(EventArgs.Empty); };
            _menu.Closed += (_, _) => OnClosed(new(ToolStripDropDownCloseReason.AppFocusChange));
            return _menu;
        }
    }
    public void Show(Control control, Point position) { Menu.PlacementTarget = control.Face; Menu.Placement = W.Primitives.PlacementMode.RelativePoint; (Menu.HorizontalOffset, Menu.VerticalOffset) = (position.X, position.Y); Menu.IsOpen = true; }
    public void Show(Control control, int x, int y) => Show(control, new Point(x, y));
    public void Show(Point screenLocation) { Menu.Placement = W.Primitives.PlacementMode.AbsolutePoint; (Menu.HorizontalOffset, Menu.VerticalOffset) = (screenLocation.X, screenLocation.Y); Menu.IsOpen = true; }
    public void Show(int x, int y) => Show(new Point(x, y));
    public void Close() { if (_menu != null) _menu.IsOpen = false; }
}
public class ContextMenuStrip : ToolStripDropDown
{
    public ContextMenuStrip() { }
    public ContextMenuStrip(IContainer container) => container.Add(this);
}

// What has no face.

public class ToolTip : Component
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, string> All = [];
    public ToolTip() { }
    public ToolTip(IContainer cont) => cont.Add(this);
    public bool Active { get; set; } = true;
    public bool ShowAlways { get; set; }
    public int AutomaticDelay { get; set; } = 500;
    public int AutoPopDelay { get; set; } = 5000;
    public int InitialDelay { get; set; } = 500;
    public int ReshowDelay { get; set; } = 100;
    public string ToolTipTitle { get; set; } = "";
    public void SetToolTip(Control control, string? caption) { if (string.IsNullOrEmpty(caption)) All.Remove(control); else All.AddOrUpdate(control, caption); control.Put(); }
    public string GetToolTip(Control? control) => control != null && Of(control) is { } t ? t : "";
    public void RemoveAll() { foreach (var (c, _) in All.ToArray()) SetToolTip(c, null); }
    internal static string? Of(Control c) => All.TryGetValue(c, out var t) ? t : null;
}

public class Timer : Component
{
    private readonly Lazy<DispatcherTimer> _timer;
    public Timer() => _timer = new(() => { var t = new DispatcherTimer(); t.Tick += (_, _) => OnTick(EventArgs.Empty); return t; });
    public Timer(IContainer container) : this() => container.Add(this);
    public int Interval { get; set { field = value; if (_timer.IsValueCreated) _timer.Value.Interval = TimeSpan.FromMilliseconds(value); } } = 100;
    public virtual bool Enabled { get => _timer.IsValueCreated && _timer.Value.IsEnabled; set { if (value == Enabled) return; _timer.Value.Interval = TimeSpan.FromMilliseconds(Interval); if (value) _timer.Value.Start(); else _timer.Value.Stop(); } }
    public object? Tag { get; set; }
    public event EventHandler? Tick;
    protected virtual void OnTick(EventArgs e) => Tick?.Invoke(this, e);
    public void Start() => Enabled = true;
    public void Stop() => Enabled = false;
    protected override void Dispose(bool disposing) { if (disposing) Stop(); base.Dispose(disposing); }
}

public sealed class Cursor : IDisposable
{
    internal readonly System.Windows.Input.Cursor Its;
    internal Cursor(System.Windows.Input.Cursor its) => Its = its;
    public Cursor(IO.Stream stream) => Its = new(stream);
    public Cursor(string fileName) => Its = new(IO.Path.GetFullPath(fileName));
    public static Cursor? Current { get => System.Windows.Input.Mouse.OverrideCursor is { } c ? new(c) : Cursors.Default; set => System.Windows.Input.Mouse.OverrideCursor = value == null || value == Cursors.Default ? null : value.Its; }
    public static Point Position
    {
        get
        {
            if (CommonDialog.Front is not { } w || PresentationSource.FromVisual(w) == null) return default;
            var p = w.PointToScreen(System.Windows.Input.Mouse.GetPosition(w));
            return new((int)p.X, (int)p.Y);
        }
        set { } // The mouse is its user's.
    }
    public static void Show() { }
    public static void Hide() { }
    public void Dispose() { }
    public override bool Equals(object? obj) => obj is Cursor c && ReferenceEquals(c.Its, Its);
    public override int GetHashCode() => Its.GetHashCode();
    public static bool operator ==(Cursor? a, Cursor? b) => Equals(a, b);
    public static bool operator !=(Cursor? a, Cursor? b) => !Equals(a, b);
}

public static class Cursors
{
    private static readonly Dictionary<string, Cursor> All = [];
    private static Cursor Of(System.Windows.Input.Cursor c, [System.Runtime.CompilerServices.CallerMemberName] string name = "") { lock (All) return All.TryGetValue(name, out var made) ? made : All[name] = new(c); }
    public static Cursor Default => Of(System.Windows.Input.Cursors.Arrow);
    public static Cursor Arrow => Of(System.Windows.Input.Cursors.Arrow);
    public static Cursor AppStarting => Of(System.Windows.Input.Cursors.AppStarting);
    public static Cursor Cross => Of(System.Windows.Input.Cursors.Cross);
    public static Cursor Hand => Of(System.Windows.Input.Cursors.Hand);
    public static Cursor Help => Of(System.Windows.Input.Cursors.Help);
    public static Cursor IBeam => Of(System.Windows.Input.Cursors.IBeam);
    public static Cursor No => Of(System.Windows.Input.Cursors.No);
    public static Cursor SizeAll => Of(System.Windows.Input.Cursors.SizeAll);
    public static Cursor SizeNESW => Of(System.Windows.Input.Cursors.SizeNESW);
    public static Cursor SizeNS => Of(System.Windows.Input.Cursors.SizeNS);
    public static Cursor SizeNWSE => Of(System.Windows.Input.Cursors.SizeNWSE);
    public static Cursor SizeWE => Of(System.Windows.Input.Cursors.SizeWE);
    public static Cursor HSplit => Of(System.Windows.Input.Cursors.SizeNS);
    public static Cursor VSplit => Of(System.Windows.Input.Cursors.SizeWE);
    public static Cursor WaitCursor => Of(System.Windows.Input.Cursors.Wait);
}

public static class SystemInformation
{
    public static Size DragSize => new(4, 4);
    public static Size DoubleClickSize => new(4, 4);
    public static int DoubleClickTime => 500;
    public static int HorizontalScrollBarHeight => (int)SystemParameters.HorizontalScrollBarHeight;
    public static int VerticalScrollBarWidth => (int)SystemParameters.VerticalScrollBarWidth;
    public static int MouseWheelScrollLines => 3;
    public static bool HighContrast => false;
    public static Size PrimaryMonitorSize => Screen.PrimaryScreen!.Bounds.Size;
    public static Rectangle WorkingArea => Screen.PrimaryScreen!.WorkingArea;
    public static string ComputerName => Environment.MachineName;
    public static string UserName => Environment.UserName;
}

/// <summary>The screen. Only the first one is known here.</summary>
public class Screen
{
    private Screen() { }
    public static Screen? PrimaryScreen { get; } = new();
    public static Screen[] AllScreens => [PrimaryScreen!];
    public bool Primary => true;
    public string DeviceName => "DISPLAY1";
    public Rectangle Bounds => new(0, 0, (int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight);
    public Rectangle WorkingArea { get { var a = SystemParameters.WorkArea; return new((int)a.X, (int)a.Y, (int)a.Width, (int)a.Height); } }
    public static Screen FromControl(Control control) => PrimaryScreen!;
    public static Screen FromHandle(IntPtr hwnd) => PrimaryScreen!;
    public static Screen FromPoint(Point point) => PrimaryScreen!;
    public static Rectangle GetWorkingArea(Control ctl) => PrimaryScreen!.WorkingArea;
    public static Rectangle GetWorkingArea(Point pt) => PrimaryScreen!.WorkingArea;
    public static Rectangle GetWorkingArea(Rectangle rect) => PrimaryScreen!.WorkingArea;
}

public static class Clipboard
{
    public static void SetText(string text) => System.Windows.Clipboard.SetText(text);
    public static string GetText() => System.Windows.Clipboard.GetText();
    public static bool ContainsText() => System.Windows.Clipboard.ContainsText();
    public static void Clear() => System.Windows.Clipboard.Clear();
    public static IDataObject? GetDataObject() => System.Windows.Clipboard.GetDataObject() is { } its ? new DataObject(its) : null;
    public static void SetDataObject(object data) => SetDataObject(data, false);
    public static void SetDataObject(object data, bool copy) => System.Windows.Clipboard.SetDataObject(data is DataObject d ? d.Its : data, copy);
}

public interface IDataObject
{
    object? GetData(string format, bool autoConvert);
    object? GetData(string format);
    object? GetData(Type format);
    void SetData(string format, bool autoConvert, object? data);
    void SetData(string format, object? data);
    void SetData(Type format, object? data);
    void SetData(object? data);
    bool GetDataPresent(string format, bool autoConvert);
    bool GetDataPresent(string format);
    bool GetDataPresent(Type format);
    string[] GetFormats(bool autoConvert);
    string[] GetFormats();
}

/// <summary>Data that is copied or dragged, in one form or several. WPF holds it.</summary>
public class DataObject : IDataObject
{
    internal readonly System.Windows.IDataObject Its;
    internal DataObject(System.Windows.IDataObject its) => Its = its;
    public DataObject() : this(new System.Windows.DataObject()) { }
    public DataObject(object data) : this(new System.Windows.DataObject(data)) { }
    public DataObject(string format, object data) : this(new System.Windows.DataObject(format, data)) { }
    public virtual object? GetData(string format, bool autoConvert) => Its.GetData(format, autoConvert);
    public virtual object? GetData(string format) => Its.GetData(format);
    public virtual object? GetData(Type format) => Its.GetData(format);
    public virtual void SetData(string format, bool autoConvert, object? data) => Its.SetData(format, data, autoConvert);
    public virtual void SetData(string format, object? data) => Its.SetData(format, data);
    public virtual void SetData(Type format, object? data) => Its.SetData(format, data);
    public virtual void SetData(object? data) => Its.SetData(data);
    public virtual bool GetDataPresent(string format, bool autoConvert) => Its.GetDataPresent(format, autoConvert);
    public virtual bool GetDataPresent(string format) => Its.GetDataPresent(format);
    public virtual bool GetDataPresent(Type format) => Its.GetDataPresent(format);
    public virtual string[] GetFormats(bool autoConvert) => Its.GetFormats(autoConvert);
    public virtual string[] GetFormats() => Its.GetFormats();
}

/// <summary>The names of the forms that data has. They are the same everywhere in Windows.</summary>
public static class DataFormats
{
    public static readonly string Text = System.Windows.DataFormats.Text, UnicodeText = System.Windows.DataFormats.UnicodeText, OemText = System.Windows.DataFormats.OemText, Rtf = System.Windows.DataFormats.Rtf,
        Html = System.Windows.DataFormats.Html, CommaSeparatedValue = System.Windows.DataFormats.CommaSeparatedValue, StringFormat = System.Windows.DataFormats.StringFormat, Serializable = System.Windows.DataFormats.Serializable,
        FileDrop = System.Windows.DataFormats.FileDrop, Bitmap = System.Windows.DataFormats.Bitmap, Dib = System.Windows.DataFormats.Dib, Tiff = System.Windows.DataFormats.Tiff, Palette = System.Windows.DataFormats.Palette,
        EnhancedMetafile = System.Windows.DataFormats.EnhancedMetafile, MetafilePict = System.Windows.DataFormats.MetafilePicture, SymbolicLink = System.Windows.DataFormats.SymbolicLink, Dif = System.Windows.DataFormats.Dif,
        PenData = System.Windows.DataFormats.PenData, Riff = System.Windows.DataFormats.Riff, WaveAudio = System.Windows.DataFormats.WaveAudio, Locale = System.Windows.DataFormats.Locale;
}

public sealed class Application
{
    private Application() { }
    public static string ExecutablePath => Environment.ProcessPath ?? "";
    public static string StartupPath => AppContext.BaseDirectory.TrimEnd(IO.Path.DirectorySeparatorChar);
    public static string ProductName => Reflection.Assembly.GetEntryAssembly()?.GetCustomAttributes(typeof(Reflection.AssemblyProductAttribute), false).OfType<Reflection.AssemblyProductAttribute>().FirstOrDefault()?.Product ?? "";
    public static string ProductVersion => Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "";
    public static bool MessageLoop => Control.CanShow;
    public static bool RenderWithVisualStyles => true;
    public static FormCollection OpenForms => new(System.Windows.Application.Current is { } a ? a.Windows.Cast<Window>().Select(w => (w.Content as Place)?.Child is Face { Owner: Form f } ? f : null).OfType<Form>() : []);
    public static void EnableVisualStyles() { }
    public static void SetCompatibleTextRenderingDefault(bool defaultValue) { }
    public static void AddMessageFilter(IMessageFilter? value) { } // There are no messages to look at.
    public static void RemoveMessageFilter(IMessageFilter? value) { }
    /// <summary>Lets everything happen that waits.</summary>
    public static void DoEvents()
    {
        if (!Control.CanShow) return;
        var f = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => f.Continue = false);
        Dispatcher.PushFrame(f);
    }
    public static void Run() => Dispatcher.Run();
    public static void Run(Form? mainForm)
    {
        if (mainForm == null) { Run(); return; }
        var f = new DispatcherFrame();
        mainForm.FormClosed += (_, _) => f.Continue = false;
        mainForm.Show();
        Dispatcher.PushFrame(f);
    }
    /// <summary>Closes the windows of the app that says it. The program goes on: it does not belong to the app.</summary>
    public static void Exit()
    {
        var app = Portable.Copies.Asking();
        System.Windows.Application.Current?.Dispatcher.Invoke(() => Form.Exit([.. OpenForms.Cast<Form>().Where(f => Portable.Copies.Of(f.GetType().Assembly) == app)]));
    }
    public static event EventHandler? ApplicationExit { add { if (System.Windows.Application.Current is { } a && value != null) a.Exit += (s, e) => value(s, e); } remove { } }
    public static event EventHandler? Idle { add { } remove { } }
}

