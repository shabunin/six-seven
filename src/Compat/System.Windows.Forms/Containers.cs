using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Forms;

using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using W = System.Windows.Controls;

public class ScrollableControl : Control
{
    public virtual bool AutoScroll { get; set { field = value; Put(); } }
    public Size AutoScrollMargin { get; set; }
    public Size AutoScrollMinSize { get; set { field = value; if (!value.IsEmpty) AutoScroll = true; } }
    private W.ScrollViewer? Scroller => HasFace ? Face.Inner as W.ScrollViewer : null;
    public Point AutoScrollPosition
    {
        get => Scroller is { } s ? new(-(int)s.HorizontalOffset, -(int)s.VerticalOffset) : default;
        set { Scroller?.ScrollToHorizontalOffset(value.X); Scroller?.ScrollToVerticalOffset(value.Y); }
    }
    public void ScrollControlIntoView(Control? activeControl) { if (activeControl is { HasFace: true }) activeControl.Face.BringIntoView(); }
    public event ScrollEventHandler? Scroll;
    protected virtual void OnScroll(ScrollEventArgs se) => Scroll?.Invoke(this, se);
    internal override void Put()
    {
        if (HasFace && AutoScroll && Face.Inner == null)
        {
            var s = new W.ScrollViewer { HorizontalScrollBarVisibility = W.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = W.ScrollBarVisibility.Auto, Focusable = false };
            s.ScrollChanged += (_, e) =>
            {
                if (e.VerticalChange != 0) OnScroll(new(ScrollEventType.ThumbPosition, (int)(e.VerticalOffset - e.VerticalChange), (int)e.VerticalOffset, ScrollOrientation.VerticalScroll));
                if (e.HorizontalChange != 0) OnScroll(new(ScrollEventType.ThumbPosition, (int)(e.HorizontalOffset - e.HorizontalChange), (int)e.HorizontalOffset, ScrollOrientation.HorizontalScroll));
            };
            Face.Inner = s;
        }
        base.Put();
    }
}

public interface IContainerControl { Control? ActiveControl { get; set; } bool ActivateControl(Control active); }

public class ContainerControl : ScrollableControl, IContainerControl
{
    public SizeF AutoScaleDimensions { get; set; }
    public AutoScaleMode AutoScaleMode { get; set; } = AutoScaleMode.Inherit;
    public SizeF CurrentAutoScaleDimensions => AutoScaleDimensions;
    public Control? ActiveControl { get => FocusIn(this); set => value?.Focus(); }
    private static Control? FocusIn(Control c) => c.Controls.Cast<Control>().Select(i => i.Focused ? i : i.ContainsFocus ? FocusIn(i) : null).FirstOrDefault(i => i != null);
    bool IContainerControl.ActivateControl(Control active) => active.Focus();
    public bool Validate() => true;
    public virtual bool ValidateChildren() => true;
}

public class UserControl : ContainerControl
{
    private bool _loaded;
    protected override Size DefaultSize => new(150, 150);
    public AutoSizeMode AutoSizeMode { get; set; } = AutoSizeMode.GrowOnly;
    public BorderStyle BorderStyle { get; set { field = value; Put(); } }
    public event EventHandler? Load;
    protected virtual void OnLoad(EventArgs e) => Load?.Invoke(this, e);
    protected override void OnCreateControl() { base.OnCreateControl(); if (_loaded) return; _loaded = true; OnLoad(EventArgs.Empty); }
    internal override void Put() { base.Put(); Borders.Put(this, BorderStyle); }
}

internal static class Borders
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, W.Border> All = [];
    public static void Put(Control of, BorderStyle style)
    {
        if (!of.HasFace || style == BorderStyle.None && !All.TryGetValue(of, out _)) return;
        if (!All.TryGetValue(of, out var b)) { All.Add(of, b = new() { BorderBrush = System.Windows.Media.Brushes.Gray, IsHitTestVisible = false }); of.Face.Children.Add(b); }
        b.BorderThickness = new(style == BorderStyle.None ? 0 : 1);
    }
}

public class Panel : ScrollableControl
{
    protected override Size DefaultSize => new(200, 100);
    public virtual AutoSizeMode AutoSizeMode { get; set; } = AutoSizeMode.GrowOnly;
    public BorderStyle BorderStyle { get; set { field = value; Put(); } }
    internal override void Put() { base.Put(); Borders.Put(this, BorderStyle); }
}

public class GroupBox : Control
{
    protected override Size DefaultSize => new(200, 100);
    protected override Padding DefaultPadding => new(3);
    public FlatStyle FlatStyle { get; set; } = FlatStyle.Standard;
    public override Rectangle DisplayRectangle { get { var r = base.DisplayRectangle; return new(r.X, r.Y + 13, r.Width, Math.Max(0, r.Height - 13)); } }
    internal override FrameworkElement Make() => new W.GroupBox { Focusable = false };
    internal override void Put() { base.Put(); if (HasFace) ((W.GroupBox)Face.Inner!).Header = Looks.Access(Text); }
}

public class FlowLayoutPanel : Panel
{
    private readonly HashSet<Control> _breaks = [];
    public FlowDirection FlowDirection { get; set { field = value; PerformLayout(); } }
    public bool WrapContents { get; set { field = value; PerformLayout(); } } = true;
    public void SetFlowBreak(Control control, bool value) { if (value) _breaks.Add(control); else _breaks.Remove(control); PerformLayout(); }
    public bool GetFlowBreak(Control control) => _breaks.Contains(control);

    internal override void Arrange()
    {
        var area = DisplayRectangle;
        var across = FlowDirection is FlowDirection.LeftToRight or FlowDirection.RightToLeft;
        var (at, line, thick, most) = (0, 0, 0, across ? area.Width : area.Height);
        foreach (Control c in Controls)
        {
            if (!c.Wanted) continue;
            if (c.AutoSize) c.Place(new(c.Location, c.Fitting(0)));
            var (w, h) = (c.Width + c.Margin.Horizontal, c.Height + c.Margin.Vertical);
            var (length, height) = across ? (w, h) : (h, w);
            if (WrapContents && at > 0 && at + length > most) { line += thick; at = thick = 0; }
            var (x, y) = across ? (at, line) : (line, at);
            if (FlowDirection == FlowDirection.RightToLeft) x = area.Width - at - w;
            if (FlowDirection == FlowDirection.BottomUp) y = area.Height - at - h;
            c.Place(new(area.X + x + c.Margin.Left, area.Y + y + c.Margin.Top, c.Width, c.Height));
            at += length;
            thick = Math.Max(thick, height);
            if (_breaks.Contains(c)) { line += thick; at = thick = 0; }
        }
    }
}

public abstract class TableLayoutStyle
{
    public SizeType SizeType { get; set; }
    internal float Amount;
}
public class ColumnStyle : TableLayoutStyle
{
    public ColumnStyle() { }
    public ColumnStyle(SizeType sizeType) => SizeType = sizeType;
    public ColumnStyle(SizeType sizeType, float width) => (SizeType, Amount) = (sizeType, width);
    public float Width { get => Amount; set => Amount = value; }
}
public class RowStyle : TableLayoutStyle
{
    public RowStyle() { }
    public RowStyle(SizeType sizeType) => SizeType = sizeType;
    public RowStyle(SizeType sizeType, float height) => (SizeType, Amount) = (sizeType, height);
    public float Height { get => Amount; set => Amount = value; }
}
public abstract class TableLayoutStyleCollection : IEnumerable
{
    private protected readonly List<TableLayoutStyle> All = [];
    public int Count => All.Count;
    public void Clear() => All.Clear();
    public void RemoveAt(int index) => All.RemoveAt(index);
    public int Add(TableLayoutStyle style) { All.Add(style); return All.Count - 1; }
    public IEnumerator GetEnumerator() => All.GetEnumerator();
    internal TableLayoutStyle? At(int i) => i < All.Count ? All[i] : null;
}
public class TableLayoutColumnStyleCollection : TableLayoutStyleCollection
{
    public int Add(ColumnStyle columnStyle) => base.Add(columnStyle);
    public ColumnStyle this[int index] { get => (ColumnStyle)All[index]; set => All[index] = value; }
}
public class TableLayoutRowStyleCollection : TableLayoutStyleCollection
{
    public int Add(RowStyle rowStyle) => base.Add(rowStyle);
    public RowStyle this[int index] { get => (RowStyle)All[index]; set => All[index] = value; }
}

public class TableLayoutControlCollection(TableLayoutPanel container) : Control.ControlCollection(container)
{
    public TableLayoutPanel Container => container;
    public virtual void Add(Control control, int column, int row) { container.Tell(control, p => p with { Column = column, Row = row }); Add(control); }
}

public class TableLayoutPanel : Panel
{
    internal readonly record struct Cell(int Column, int Row, int Columns, int Rows);
    private readonly Dictionary<Control, Cell> _cells = [];
    private Cell Of(Control c) => _cells.TryGetValue(c, out var p) ? p : new Cell(-1, -1, 1, 1);
    internal void Tell(Control c, Func<Cell, Cell> how) { _cells[c] = how(Of(c)); if (c.Parent == this) PerformLayout(); }

    public new TableLayoutControlCollection Controls => (TableLayoutControlCollection)base.Controls;
    protected override ControlCollection CreateControlsInstance() => new TableLayoutControlCollection(this);
    public TableLayoutColumnStyleCollection ColumnStyles { get; } = new();
    public TableLayoutRowStyleCollection RowStyles { get; } = new();
    public int ColumnCount { get; set { field = value; PerformLayout(); } }
    public int RowCount { get; set { field = value; PerformLayout(); } }
    public TableLayoutPanelCellBorderStyle CellBorderStyle { get; set { field = value; PerformLayout(); } }
    /// <summary>How thick the lines between the cells are. There is one before the first cell and one after the last too.</summary>
    private int Line => CellBorderStyle switch { TableLayoutPanelCellBorderStyle.None => 0, TableLayoutPanelCellBorderStyle.InsetDouble or TableLayoutPanelCellBorderStyle.OutsetDouble or TableLayoutPanelCellBorderStyle.OutsetPartial => 3, TableLayoutPanelCellBorderStyle.Single => 1, _ => 2 };
    public void SetColumn(Control control, int column) => Tell(control, p => p with { Column = column });
    public void SetRow(Control control, int row) => Tell(control, p => p with { Row = row });
    public void SetColumnSpan(Control control, int value) => Tell(control, p => p with { Columns = value });
    public void SetRowSpan(Control control, int value) => Tell(control, p => p with { Rows = value });
    public int GetColumn(Control control) => Of(control).Column;
    public int GetRow(Control control) => Of(control).Row;
    public int GetColumnSpan(Control control) => Of(control).Columns;
    public int GetRowSpan(Control control) => Of(control).Rows;
    public Control? GetControlFromPosition(int column, int row) =>
        Places().FirstOrDefault(p => column >= p.At.Column && column < p.At.Column + p.At.Columns && row >= p.At.Row && row < p.At.Row + p.At.Rows).Of;

    /// <summary>Who has no place of their own takes the next free one.</summary>
    private List<(Control Of, Cell At)> Places()
    {
        var all = base.Controls.Cast<Control>().Where(c => c.Wanted).Select(c => (Of: c, At: Of(c))).ToList();
        var taken = new HashSet<(int, int)>();
        void Take(Cell p) { for (var x = 0; x < p.Columns; x++) for (var y = 0; y < p.Rows; y++) taken.Add((p.Column + x, p.Row + y)); }
        foreach (var (_, p) in all) if (p is { Column: >= 0, Row: >= 0 }) Take(p);
        for (var i = 0; i < all.Count; i++)
        {
            var p = all[i].At;
            if (p is { Column: >= 0, Row: >= 0 }) continue;
            var columns = Math.Max(Math.Max(1, ColumnCount), p.Column + 1);
            (int X, int Y) at;
            if (p.Row >= 0) { at = (0, p.Row); while (taken.Contains(at)) at.X++; }
            else if (p.Column >= 0) { at = (p.Column, 0); while (taken.Contains(at)) at.Y++; }
            else { at = default; while (taken.Contains(at)) at = at.X + 1 < columns ? (at.X + 1, at.Y) : (0, at.Y + 1); }
            p = p with { Column = at.X, Row = at.Y };
            Take(p);
            all[i] = (all[i].Of, p);
        }
        return all;
    }

    private static int[] Lengths(int count, int whole, Func<int, TableLayoutStyle?> style, Func<int, int> need)
    {
        var l = new int[count];
        var percent = 0f;
        for (var i = 0; i < count; i++)
            if (style(i) is { SizeType: SizeType.Percent } p) percent += p.Amount;
            else l[i] = style(i) is { SizeType: SizeType.Absolute } a ? (int)a.Amount : need(i);
        var left = Math.Max(0, whole - l.Sum());
        if (percent > 0) { for (var i = 0; i < count; i++) if (style(i) is { SizeType: SizeType.Percent } p) l[i] = (int)(left * p.Amount / percent); }
        else if (count > 0) l[^1] += left; // The last one has what is left.
        return l;
    }

    internal override void Arrange()
    {
        var (area, all) = (DisplayRectangle, Places());
        foreach (var (c, _) in all) if (c.AutoSize) c.Place(new(c.Location, c.Fitting(0)));
        var (across, down, line) = (Math.Max(ColumnCount, all.Select(p => p.At.Column + p.At.Columns).DefaultIfEmpty().Max()), Math.Max(RowCount, all.Select(p => p.At.Row + p.At.Rows).DefaultIfEmpty().Max()), Line);
        var columns = Lengths(across, area.Width - line * (across + 1), ColumnStyles.At,
            i => all.Where(p => p.At.Column == i && p.At.Columns == 1).Select(p => p.Of.Natural.Width + p.Of.Margin.Horizontal).DefaultIfEmpty().Max());
        var rows = Lengths(down, area.Height - line * (down + 1), RowStyles.At,
            i => all.Where(p => p.At.Row == i && p.At.Rows == 1).Select(p => p.Of.Natural.Height + p.Of.Margin.Vertical).DefaultIfEmpty().Max());
        Draw(area, columns, rows);
        foreach (var (c, p) in all)
        {
            var (m, b) = (c.Margin, c.Bounds);
            var cell = new Rectangle(area.X + columns.Take(p.Column).Sum() + line * (p.Column + 1) + m.Left, area.Y + rows.Take(p.Row).Sum() + line * (p.Row + 1) + m.Top,
                Math.Max(0, columns.Skip(p.Column).Take(p.Columns).Sum() + line * (p.Columns - 1) - m.Horizontal), Math.Max(0, rows.Skip(p.Row).Take(p.Rows).Sum() + line * (p.Rows - 1) - m.Vertical));
            bool Has(AnchorStyles a, DockStyle d) => c.Dock == DockStyle.Fill || c.Dock == d || c.Dock == DockStyle.None && (c.Anchor & a) != 0;
            static (int, int) Fit(bool near, bool far, int from, int room, int own) => near && far ? (from, room) : (near ? from : far ? from + room - own : from + (room - own) / 2, own);
            var isWide = c.Dock is DockStyle.Top or DockStyle.Bottom;
            var isHigh = c.Dock is DockStyle.Left or DockStyle.Right;
            (b.X, b.Width) = Fit(isWide || Has(AnchorStyles.Left, DockStyle.Left), isWide || Has(AnchorStyles.Right, DockStyle.Right), cell.X, cell.Width, b.Width);
            (b.Y, b.Height) = Fit(isHigh || Has(AnchorStyles.Top, DockStyle.Top), isHigh || Has(AnchorStyles.Bottom, DockStyle.Bottom), cell.Y, cell.Height, b.Height);
            c.Place(b);
        }
    }

    private Shapes.Path? _lines;
    /// <summary>Draws the lines between the cells. Where one lies over several, they go through behind it.</summary>
    private void Draw(Rectangle area, int[] columns, int[] rows)
    {
        if (!HasFace || Line == 0 && _lines == null) return;
        if (_lines == null) Face.Children.Insert(0, _lines = new() { IsHitTestVisible = false, StrokeThickness = 1, SnapsToDevicePixels = true });
        var (all, line, x, y) = (new GeometryGroup(), Line, (double)area.X, (double)area.Y);
        if (line > 0 && area is { Width: > 0, Height: > 0 })
        {
            for (var i = 0; i <= columns.Length; i++) { all.Children.Add(new LineGeometry(new(x + line / 2.0, area.Y), new(x + line / 2.0, area.Bottom))); if (i < columns.Length) x += columns[i] + line; }
            for (var i = 0; i <= rows.Length; i++) { all.Children.Add(new LineGeometry(new(area.X, y + line / 2.0), new(area.Right, y + line / 2.0))); if (i < rows.Length) y += rows[i] + line; }
        }
        (_lines.Data, _lines.Stroke) = (all, System.Windows.Media.Brushes.Gray);
    }
}

public sealed class SplitterPanel(SplitContainer owner) : Panel { internal SplitContainer Split => owner; }

public class SplitContainer : ContainerControl, ISupportInitialize
{
    private int _distance = 50, _was;
    public SplitContainer() { Panel1 = new(this); Panel2 = new(this); Controls.AddRange(Panel1, Panel2, Bar); }
    protected override Size DefaultSize => new(150, 100);
    public SplitterPanel Panel1 { get; }
    public SplitterPanel Panel2 { get; }
    private Splitter Bar { get; } = new();
    public BorderStyle BorderStyle { get; set; }
    public FixedPanel FixedPanel { get; set; }
    public bool IsSplitterFixed { get; set { field = value; Bar.Enabled = !value; } }
    public Orientation Orientation { get; set { field = value; PerformLayout(); } } = Orientation.Vertical;
    public bool Panel1Collapsed { get => !Panel1.Wanted; set => Panel1.Visible = !value; }
    public bool Panel2Collapsed { get => !Panel2.Wanted; set => Panel2.Visible = !value; }
    public int Panel1MinSize { get; set; } = 25;
    public int Panel2MinSize { get; set; } = 25;
    public int SplitterWidth { get; set { field = value; PerformLayout(); } } = 4;
    public int SplitterDistance { get => _distance; set { _distance = Math.Max(0, value); PerformLayout(); SplitterMoved?.Invoke(this, new(0, 0, Bar.Left, Bar.Top)); } }
    public event SplitterEventHandler? SplitterMoved;
    public void BeginInit() { }
    public void EndInit() { }
    private int Whole => Orientation == Orientation.Vertical ? Width : Height;
    internal void Drag(int by) { var to = Math.Min(_distance + by, Whole - SplitterWidth - Panel2MinSize); SplitterDistance = Math.Max(Panel1MinSize, to); }

    internal override void Arrange()
    {
        if (Panel2 == null) return; // Not yet made.
        var (across, whole) = (Orientation == Orientation.Vertical, Whole);
        if (_was > 0 && whole != _was) _distance = FixedPanel switch { FixedPanel.Panel1 => _distance, FixedPanel.Panel2 => _distance + whole - _was, _ => (int)((long)_distance * whole / _was) };
        _was = whole;
        var both = Panel1.Wanted && Panel2.Wanted;
        if (Bar.Wanted != both) Bar.Visible = both;
        var first = !Panel2.Wanted ? whole : !Panel1.Wanted ? 0 : Math.Clamp(_distance, 0, Math.Max(0, whole - SplitterWidth));
        var second = both ? first + SplitterWidth : first;
        Rectangle Part(int from, int length) => across ? new(from, 0, length, Height) : new(0, from, Width, length);
        Panel1.Place(Part(0, first));
        Bar.Place(Part(first, SplitterWidth));
        Panel2.Place(Part(second, Math.Max(0, whole - second)));
    }
}

/// <summary>The bar between two parts. It moves with the mouse: in a SplitContainer its parts, else the control that it stands by.</summary>
public class Splitter : Control
{
    public Splitter() => Dock = DockStyle.Left;
    protected override Size DefaultSize => new(3, 3);
    internal override FrameworkElement Make()
    {
        var t = new W.Primitives.Thumb { Opacity = 0, Focusable = false };
        t.DragDelta += (_, e) =>
        {
            if (Parent is SplitContainer s) { s.Drag((int)(s.Orientation == Orientation.Vertical ? e.HorizontalChange : e.VerticalChange)); return; }
            var next = Parent?.Controls.Cast<Control>().SkipWhile(c => c != this).Skip(1).FirstOrDefault(c => c.Dock == Dock);
            if (next == null) return;
            if (Dock is DockStyle.Left or DockStyle.Right) next.Width += (int)(Dock == DockStyle.Left ? e.HorizontalChange : -e.HorizontalChange);
            else next.Height += (int)(Dock == DockStyle.Top ? e.VerticalChange : -e.VerticalChange);
        };
        return t;
    }
    internal override void Put()
    {
        base.Put();
        if (HasFace) Face.Cursor = (Parent is SplitContainer s ? s.Orientation == Orientation.Vertical : Dock is DockStyle.Left or DockStyle.Right) ? System.Windows.Input.Cursors.SizeWE : System.Windows.Input.Cursors.SizeNS;
    }
}

public class TabPage : Panel
{
    public TabPage() { }
    public TabPage(string? text) => Text = text ?? "";
    public int ImageIndex { get; set; } = -1;
    public string ToolTipText { get; set; } = "";
    public bool UseVisualStyleBackColor { get; set; }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Parent?.Put(); }
}

public class TabControl : Control
{
    public TabControl() => TabPages = new(this);
    protected override Size DefaultSize => new(200, 100);
    public TabPageCollection TabPages { get; }
    public int TabCount => Controls.Count;
    public int SelectedIndex { get; set { if (field == value) return; field = value; Put(); PerformLayout(); OnSelectedIndexChanged(EventArgs.Empty); } }
    public TabPage? SelectedTab { get => SelectedIndex >= 0 && SelectedIndex < TabCount ? (TabPage)Controls[SelectedIndex] : null; set => SelectedIndex = Controls.IndexOf(value); }
    public bool Multiline { get; set; }
    public event EventHandler? SelectedIndexChanged;
    protected virtual void OnSelectedIndexChanged(EventArgs e) => SelectedIndexChanged?.Invoke(this, e);
    public override Rectangle DisplayRectangle => new(4, 26, Math.Max(0, Width - 8), Math.Max(0, Height - 30));
    protected override void OnControlAdded(ControlEventArgs e) { base.OnControlAdded(e); Put(); }
    protected override void OnControlRemoved(ControlEventArgs e) { base.OnControlRemoved(e); if (SelectedIndex >= TabCount) SelectedIndex = Math.Max(0, TabCount - 1); Put(); }
    internal override FrameworkElement Make()
    {
        var t = new W.TabControl();
        t.SelectionChanged += (_, e) => { if (e.OriginalSource == t && t.SelectedIndex >= 0) SelectedIndex = t.SelectedIndex; };
        return t;
    }
    internal override void Put()
    {
        base.Put();
        for (var i = 0; i < TabCount; i++) Controls[i].Visible = i == SelectedIndex;
        if (!HasFace) return;
        var t = (W.TabControl)Face.Inner!;
        var selected = SelectedIndex;
        while (t.Items.Count > TabCount) t.Items.RemoveAt(t.Items.Count - 1);
        while (t.Items.Count < TabCount) t.Items.Add(new W.TabItem());
        for (var i = 0; i < TabCount; i++) ((W.TabItem)t.Items[i]!).Header = Controls[i].Text;
        t.SelectedIndex = selected;
    }
    internal override void Arrange() { foreach (Control c in Controls) c.Place(DisplayRectangle); }

    public class TabPageCollection(TabControl owner) : IEnumerable
    {
        public int Count => owner.Controls.Count;
        public TabPage this[int index] => (TabPage)owner.Controls[index];
        public TabPage? this[string key] => owner.Controls[key] as TabPage;
        public void Add(TabPage value) => owner.Controls.Add(value);
        public void Add(string? text) => Add(new TabPage(text));
        public void AddRange(params TabPage[] pages) => owner.Controls.AddRange(pages);
        public void Remove(TabPage value) => owner.Controls.Remove(value);
        public void RemoveAt(int index) => owner.Controls.RemoveAt(index);
        public void Clear() => owner.Controls.Clear();
        public bool Contains(TabPage page) => owner.Controls.Contains(page);
        public int IndexOf(TabPage page) => owner.Controls.IndexOf(page);
        public IEnumerator GetEnumerator() => owner.Controls.GetEnumerator();
    }
}

/// <summary>A window. It is one of WPF with the controls in it.</summary>
public class Form : ContainerControl
{
    private Window? _window;
    private bool _asked, _loaded;
    private DialogResult _answer;
    private CloseReason _reason = CloseReason.UserClosing;
    public Form() => NotYet();
    protected override Size DefaultSize => new(300, 300);
    public AutoSizeMode AutoSizeMode { get; set { field = value; Fit(); } } = AutoSizeMode.GrowOnly;
    /// <summary>One that has the size of what is in it. It may be larger, unless it shall shrink too.</summary>
    private void Fit()
    {
        if (!AutoSize || _window is not { WindowState: System.Windows.WindowState.Normal } w || Controls.Count == 0) return;
        var (want, own) = (PreferredSize, Asked);
        if (AutoSizeMode == AutoSizeMode.GrowOnly) want = new(Math.Max(want.Width, own.Width), Math.Max(want.Height, own.Height));
        if (w.Width != want.Width) w.Width = want.Width;
        if (w.Height != want.Height) w.Height = want.Height;
    }
    protected override void OnLayout(LayoutEventArgs levent) { base.OnLayout(levent); Fit(); }
    internal override Size Frame => FormBorderStyle == FormBorderStyle.None ? default : new(16, 39);
    protected override void SetVisibleCore(bool value)
    {
        if (TopLevel) { if (value) Open(null); else { _window?.Hide(); base.SetVisibleCore(false); } return; }
        // This one stands in a panel or in a page, as any control does.
        if (value && Parent is not { HasFace: false }) { CreateControl(); Loads(); }
        base.SetVisibleCore(value);
    }
    protected override void OnCreateControl() { base.OnCreateControl(); if (!TopLevel && Wanted) Loads(); }
    private void Loads()
    {
        if (_loaded || !HasFace) return;
        _loaded = true;
        OnLoad(EventArgs.Empty);
        if (!TopLevel) Face.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (!IsDisposed) OnShown(EventArgs.Empty); });
    }

    public IButtonControl? AcceptButton { get; set; }
    public IButtonControl? CancelButton { get; set; }
    /// <summary>The window goes when the work that is going on has come to its end, and only if the answer still stands then.</summary>
    public DialogResult DialogResult
    {
        get => _answer;
        set { _answer = value; if (_asked && value != DialogResult.None) _window?.Dispatcher.BeginInvoke(DispatcherPriority.Send, Answered); }
    }
    private void Answered()
    {
        if (!_asked || _answer == DialogResult.None || _window is not { } w) return;
        _reason = CloseReason.None;
        try { w.Close(); } finally { _reason = CloseReason.UserClosing; }
    }
    public FormBorderStyle FormBorderStyle { get; set { field = value; Put(); } } = FormBorderStyle.Sizable;
    public FormStartPosition StartPosition { get; set; } = FormStartPosition.WindowsDefaultLocation;
    public FormWindowState WindowState
    {
        get => _window == null ? field : _window.WindowState == System.Windows.WindowState.Minimized ? FormWindowState.Minimized : _window.WindowState == System.Windows.WindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
        set { field = value; if (_window != null) _window.WindowState = (WindowState)(int)value; }
    }
    public bool MaximizeBox { get; set { field = value; Put(); } } = true;
    public bool MinimizeBox { get; set { field = value; Put(); } } = true;
    public bool ControlBox { get; set; } = true;
    public bool ShowIcon { get; set; } = true;
    public bool ShowInTaskbar { get; set { field = value; Put(); } } = true;
    public bool TopMost { get; set { field = value; Put(); } }
    public bool KeyPreview { get; set; }
    public double Opacity { get; set { field = value; Put(); } } = 1;
    public Icon? Icon { get; set; }
    public Form? Owner { get; set; }
    public bool Modal => _asked;
    /// <summary>One that is not has no window: it is put into a panel or into a page.</summary>
    public bool TopLevel
    {
        get;
        set { if (value && Parent != null) throw new ArgumentException("Top-level style of a parented control cannot be changed.", nameof(value)); field = value; }
    } = true;

    public event EventHandler? Load, Shown, Activated, Deactivate;
    public event FormClosingEventHandler? FormClosing;
    public event FormClosedEventHandler? FormClosed;
    protected virtual void OnLoad(EventArgs e) => Load?.Invoke(this, e);
    protected virtual void OnShown(EventArgs e) => Shown?.Invoke(this, e);
    protected virtual void OnActivated(EventArgs e) => Activated?.Invoke(this, e);
    protected virtual void OnDeactivate(EventArgs e) => Deactivate?.Invoke(this, e);
    protected virtual void OnFormClosing(FormClosingEventArgs e) => FormClosing?.Invoke(this, e);
    protected virtual void OnFormClosed(FormClosedEventArgs e) => FormClosed?.Invoke(this, e);

    internal Window Window
    {
        get
        {
            if (_window != null) return _window;
            var w = _window = new Window { Width = Width, Height = Height };
            if (StartPosition == FormStartPosition.Manual) (w.Left, w.Top) = (Left, Top);
            else w.WindowStartupLocation = StartPosition == FormStartPosition.CenterScreen ? WindowStartupLocation.CenterScreen : StartPosition == FormStartPosition.CenterParent ? WindowStartupLocation.CenterOwner : WindowStartupLocation.Manual;
            w.Content = new Place(this);
            Loads();
            Put();
            Fit();
            foreach (var (b, accept) in new[] { (AcceptButton as Button, true), (CancelButton as Button, false) })
                if (b?.Face.Inner is W.Button i) { if (accept) i.IsDefault = true; else i.IsCancel = true; }
            var shown = false;
            w.ContentRendered += (_, _) => { if (shown) return; shown = true; OnShown(EventArgs.Empty); };
            w.Activated += (_, _) => OnActivated(EventArgs.Empty);
            w.Deactivated += (_, _) => OnDeactivate(EventArgs.Empty);
            w.Closing += (_, e) =>
            {
                if (_asked && _answer == DialogResult.None) _answer = DialogResult.Cancel;
                e.Cancel = !_leaves && !MayClose();
            };
            w.Closed += (_, _) =>
            {
                LetGo(w);
                OnFormClosed(new(_reason));
                if (_asked) return;
                NotYet();
                Dispose();
            };
            return w;
        }
    }

    /// <summary>The next time it gets another window.</summary>
    private void LetGo(Window w)
    {
        if (w.Content is Place p) p.Child = null;
        (_window, w.Content) = (null, null);
    }
    private bool _leaves;

    /// <summary>An app ends. All its forms are asked first, and if one refuses, all of them stay.</summary>
    internal static void Exit(IReadOnlyList<Form> forms)
    {
        foreach (var f in forms) f._reason = CloseReason.ApplicationExitCall;
        try
        {
            if (!forms.All(f => f.MayClose())) return;
            foreach (var f in forms) { f._leaves = true; f._window?.Close(); }
        }
        finally { foreach (var f in forms) (f._reason, f._leaves) = (CloseReason.UserClosing, false); }
    }

    private bool MayClose()
    {
        var c = new FormClosingEventArgs(_reason, false);
        OnFormClosing(c);
        if (c.Cancel) _answer = DialogResult.None;
        return !c.Cancel;
    }

    internal override void Put()
    {
        base.Put();
        if (_window is not { } w) return;
        Face.Visibility = Visibility.Visible;
        w.Title = Text;
        w.Topmost = TopMost;
        w.ShowInTaskbar = ShowInTaskbar;
        w.WindowStyle = FormBorderStyle switch { FormBorderStyle.None => WindowStyle.None, FormBorderStyle.FixedToolWindow or FormBorderStyle.SizableToolWindow => WindowStyle.ToolWindow, _ => WindowStyle.SingleBorderWindow };
        w.ResizeMode = FormBorderStyle is FormBorderStyle.Sizable or FormBorderStyle.SizableToolWindow ? ResizeMode.CanResize : MinimizeBox ? ResizeMode.CanMinimize : ResizeMode.NoResize;
        if (GivenBack.IsEmpty) w.Background = System.Windows.SystemColors.ControlBrush;
        if (Opacity < 1) w.Opacity = Opacity;
    }

    private Window Ready(IWin32Window? owner)
    {
        var w = Window;
        if (((owner as Form ?? Owner)?._window ?? CommonDialog.Front) is { IsVisible: true } o && o != w) w.Owner = o;
        return w;
    }
    private void Open(IWin32Window? owner)
    {
        if (IsDisposed) throw new ObjectDisposedException(GetType().Name);
        var w = Ready(owner);
        if (w != _window) return; // It has closed itself while it was loading.
        base.SetVisibleCore(true);
        w.Show();
    }
    public void Show(IWin32Window? owner) => Open(owner);
    public DialogResult ShowDialog() => ShowDialog(null);
    public DialogResult ShowDialog(IWin32Window? owner)
    {
        if (Visible) throw new InvalidOperationException("Form that is already visible cannot be displayed as a modal dialog box. Set the form's visible property to false before calling showDialog.");
        if (!TopLevel) throw new InvalidOperationException("Form that is not a top-level form cannot be displayed as a modal dialog box. Remove the form from any parent form before calling showDialog.");
        (_answer, _loaded, _asked) = (DialogResult.None, false, true);
        try
        {
            var w = Ready(owner);
            if (w != _window) return _answer == DialogResult.None ? _answer = DialogResult.Cancel : _answer;
            // One that has its answer before it is seen is not shown at all.
            if (_answer != DialogResult.None) { LetGo(w); return _answer; }
            base.SetVisibleCore(true);
            w.ShowDialog();
        }
        finally { _asked = false; base.SetVisibleCore(false); }
        return _answer == DialogResult.None ? _answer = DialogResult.Cancel : _answer;
    }
    public void Close()
    {
        if (_window != null) { _window.Close(); return; }
        if (!TopLevel && HasFace)
        {
            if (!MayClose()) return;
            OnFormClosed(new(_reason));
            base.SetVisibleCore(false);
        }
        Dispose();
    }
    public void Activate() => _window?.Activate();
    protected void CenterToScreen() => StartPosition = FormStartPosition.CenterScreen;
    protected void CenterToParent() => StartPosition = FormStartPosition.CenterParent;
}

/// <summary>Where a control stands in what is of WPF. The control is as large as its place.</summary>
internal sealed class Place : W.Decorator
{
    private readonly Control _control;
    public Place(Control control)
    {
        Child = (_control = control).Face;
        (control.Face.Width, control.Face.Height) = (double.NaN, double.NaN);
        // Not while it is being arranged: what gets another size then keeps the old clip.
        SizeChanged += (_, e) => control.Place(new(control.Location, new Size((int)e.NewSize.Width, (int)e.NewSize.Height) + control.Frame));
    }
    protected override System.Windows.Size MeasureOverride(System.Windows.Size constraint)
    {
        var s = _control.AutoSize ? _control.PreferredSize : _control.Asked - _control.Frame;
        Child!.Measure(constraint);
        return new(Math.Min(s.Width, constraint.Width), Math.Min(s.Height, constraint.Height));
    }
}
