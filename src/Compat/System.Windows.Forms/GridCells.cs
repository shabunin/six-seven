using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Windows.Media;

namespace System.Windows.Forms;

using Color = System.Drawing.Color;
using Pen = System.Drawing.Pen;
using Size = System.Drawing.Size;
using SolidBrush = System.Drawing.SolidBrush;
using SystemColors = System.Drawing.SystemColors;
using W = System.Windows.Controls;

/// <summary>A cell that is edited in itself, without a control for it.</summary>
public interface IDataGridViewEditingCell
{
    object EditingCellFormattedValue { get; set; }
    bool EditingCellValueChanged { get; set; }
    object GetEditingCellFormattedValue(DataGridViewDataErrorContexts context);
    void PrepareEditingCellForEdit(bool selectAll);
}

/// <summary>A control in which the value of a cell is edited.</summary>
public interface IDataGridViewEditingControl
{
    DataGridView? EditingControlDataGridView { get; set; }
    object EditingControlFormattedValue { get; set; }
    int EditingControlRowIndex { get; set; }
    bool EditingControlValueChanged { get; set; }
    Cursor EditingPanelCursor { get; }
    bool RepositionEditingControlOnValueChange { get; }
    void ApplyCellStyleToEditingControl(DataGridViewCellStyle dataGridViewCellStyle);
    bool EditingControlWantsInputKey(Keys keyData, bool dataGridViewWantsInputKey);
    object GetEditingControlFormattedValue(DataGridViewDataErrorContexts context);
    void PrepareEditingControlForEdit(bool selectAll);
}

public abstract class DataGridViewCell : DataGridViewElement, ICloneable, IDisposable
{
    private DataGridViewCellStyle? _style;
    private object? _value;
    /// <summary>It is read only, whatever is said of its row and its column.</summary>
    internal bool IsLocked { get; set => Set(ref field, value); }
    protected DataGridViewCell() { }

    /// <summary>Where it is seen, as long as it is.</summary>
    internal CellView? View;
    internal void Again() => DataGridView?.Show(this);
    private protected void Set<T>(ref T field, T value) { if (EqualityComparer<T>.Default.Equals(field, value)) return; field = value; Again(); }

    // Where it stands.

    public DataGridViewRow? OwningRow { get; internal set; }
    public DataGridViewColumn? OwningColumn { get; internal set; }
    public int RowIndex => DataGridView == null ? -1 : OwningRow?.Index ?? -1;
    public int ColumnIndex => DataGridView == null ? -1 : OwningColumn?.Index ?? -1;
    public Size Size => GetSize(RowIndex);
    protected virtual Size GetSize(int rowIndex) => new(OwningColumn?.Width ?? DataGridView?.RowHeadersWidth ?? -1, OwningRow?.Height ?? DataGridView?.ColumnHeadersHeight ?? -1);
    public Size PreferredSize { get { if (DataGridView == null) return new(-1, -1); var s = InheritedStyle; return TextRenderer.MeasureText(Shown(ref s) as string, s.Font) + new Size(6, 4); } }

    // How it is.

    public object? Tag { get; set; }
    public string ToolTipText { get; set => Set(ref field, value ?? ""); } = "";
    public string ErrorText { get; set { value ??= ""; if (field == value) return; Set(ref field, value); DataGridView?.ErrorChanged(this); } } = "";
    public virtual ContextMenuStrip? ContextMenuStrip { get; set; }
    public bool HasStyle => _style != null;
    public DataGridViewCellStyle Style
    {
        get { if (_style == null) (_style = new()).Changed += Again; return _style; }
        set { _style?.Changed -= Again; _style = value; value?.Changed += Again; Again(); }
    }
    public DataGridViewCellStyle InheritedStyle => DataGridView?.StyleOf(this) ?? new(Style);
    public virtual bool ReadOnly
    {
        get => IsLocked || DataGridView?.ReadOnly == true || OwningRow?.IsReadOnly == true || OwningColumn?.IsReadOnly == true;
        set { if (!value && DataGridView != null) { OwningRow?.Open(this); OwningColumn?.Open(this); } IsLocked = value; }
    }
    public virtual bool Selected { get => DataGridView?.IsChosen(this) == true; set => DataGridView?.Choose(this, value); }
    public virtual bool Visible => OwningRow?.Visible != false && OwningColumn?.Visible != false;
    public virtual bool Frozen => OwningRow?.Frozen == true || OwningColumn?.Frozen == true;
    public virtual bool Resizable => OwningRow?.Resizable != DataGridViewTriState.False || OwningColumn?.Resizable != DataGridViewTriState.False;
    public virtual bool Displayed => View != null && DataGridView?.WhereIs(this).IsEmpty == false;
    public override DataGridViewElementStates State => States(Visible, ReadOnly, Selected, Frozen, Resizable, Displayed);
    public DataGridViewElementStates InheritedState => State;
    public Rectangle ContentBounds => GetContentBounds(RowIndex);
    /// <summary>The sign at the head of a row is not what is in it.</summary>
    public Rectangle GetContentBounds(int rowIndex) => DataGridView is { } g && View is { Usual: { } e } && (this is not DataGridViewRowHeaderCell || Value != null) ? g.Within(this, e) : default;
    public bool IsInEditMode => DataGridView is { IsCurrentCellInEditMode: true } g && g.CurrentCell == this;

    // What is in it.

    public object? Value { get => GetValue(RowIndex); set => SetValue(RowIndex, value); }
    protected virtual object? GetValue(int rowIndex) => _value;
    protected virtual bool SetValue(int rowIndex, object? value)
    {
        if (Equals(_value, value)) return true;
        _value = value;
        DataGridView?.ValueChanged(this);
        return true;
    }
    public virtual object? DefaultNewRowValue => null;
    private Type? _type;
    public virtual Type? ValueType { get => _type ?? OwningColumn?.ValueType ?? typeof(object); set => _type = value; }
    public virtual Type? FormattedValueType => typeof(string);
    public virtual Type? EditType => typeof(DataGridViewTextBoxEditingControl);
    public object? FormattedValue { get { var s = InheritedStyle; return Shown(ref s); } }
    public object? EditedFormattedValue => GetEditedFormattedValue(RowIndex, DataGridViewDataErrorContexts.Formatting);
    public object? GetEditedFormattedValue(int rowIndex, DataGridViewDataErrorContexts context) => DataGridView?.EditedValue(this, context) ?? FormattedValue;
    /// <summary>The value as it is shown. The app can change the value and the style for it.</summary>
    internal object? Shown(ref DataGridViewCellStyle style, DataGridViewDataErrorContexts why = DataGridViewDataErrorContexts.Formatting) => GetFormattedValue(Value, RowIndex, ref style, null, null, why);
    protected virtual object? GetFormattedValue(object? value, int rowIndex, ref DataGridViewCellStyle cellStyle, TypeConverter? valueTypeConverter, TypeConverter? formattedValueTypeConverter, DataGridViewDataErrorContexts context)
    {
        if (DataGridView is not { } grid) return null;
        var e = new DataGridViewCellFormattingEventArgs(ColumnIndex, rowIndex, value, FormattedValueType, cellStyle);
        grid.Raise(e);
        cellStyle = e.CellStyle ?? cellStyle;
        return e.FormattingApplied ? e.Value : Format(e.Value, cellStyle, context);
    }
    private protected virtual object? Format(object? value, DataGridViewCellStyle style, DataGridViewDataErrorContexts context) => value switch
    {
        null or DBNull => style.NullValue,
        string s => s,
        IFormattable f => f.ToString(style.Format == "" ? null : style.Format, style.FormatProvider),
        _ => value.ToString(),
    };
    /// <summary>From what the user has written to a value.</summary>
    public virtual object? ParseFormattedValue(object? formattedValue, DataGridViewCellStyle cellStyle, TypeConverter? formattedValueTypeConverter, TypeConverter? valueTypeConverter)
    {
        ArgumentNullException.ThrowIfNull(cellStyle);
        var type = ValueType ?? typeof(object);
        if (formattedValue == null || Equals(formattedValue, cellStyle.NullValue)) return cellStyle.IsDataSourceNullValueDefault && !type.IsValueType ? null : cellStyle.DataSourceNullValue;
        if (type.IsInstanceOfType(formattedValue)) return formattedValue;
        try { return (valueTypeConverter ?? TypeDescriptor.GetConverter(type)).ConvertFrom(null, cellStyle.FormatProvider as CultureInfo ?? CultureInfo.CurrentCulture, formattedValue); }
        catch (Exception e) when (e is not FormatException) { throw new FormatException($"\"{formattedValue}\" is not a value of the type {type.Name}.", e); }
    }

    // How it is edited.

    /// <summary>Gives the control that edits the value what it needs.</summary>
    public virtual void InitializeEditingControl(int rowIndex, object? initialFormattedValue, DataGridViewCellStyle dataGridViewCellStyle) { }
    public virtual void DetachEditingControl() { }
    public virtual bool KeyEntersEditMode(KeyEventArgs e) => false;

    // What is seen of it.

    /// <summary>An element of WPF that shows the value.</summary>
    internal virtual FrameworkElement Look(object? shown, DataGridViewCellStyle style) => TextOf(shown as string ?? "", style);
    private protected static W.TextBlock TextOf(string text, DataGridViewCellStyle style)
    {
        var (x, y, t) = Looks.Of((ContentAlignment)style.Alignment);
        var p = style.Padding.Thick;
        return new()
        {
            Text = text, HorizontalAlignment = x, VerticalAlignment = y, TextAlignment = t, Margin = new(3 + p.Left, p.Top, 3 + p.Right, p.Bottom),
            TextWrapping = style.WrapMode == DataGridViewTriState.True ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
        };
    }
    /// <summary>A click on its element does more than one on the cell.</summary>
    internal virtual bool HasButton => false;

    internal void PaintOn(DataGridViewCellPaintingEventArgs e, Rectangle clip, DataGridViewPaintParts parts) => Paint(e.Graphics, clip, e.CellBounds, e.RowIndex, e.State, e.Value, e.FormattedValue, e.ErrorText, e.CellStyle, e.AdvancedBorderStyle ?? new(), parts);
    /// <summary>Draws the cell for an app that draws the rest itself.</summary>
    protected virtual void Paint(Graphics graphics, Rectangle clipBounds, Rectangle cellBounds, int rowIndex, DataGridViewElementStates cellState, object? value, object? formattedValue, string? errorText, DataGridViewCellStyle cellStyle,
        DataGridViewAdvancedBorderStyle advancedBorderStyle, DataGridViewPaintParts paintParts)
    {
        bool Has(DataGridViewPaintParts p) => (paintParts & p) != 0;
        var isLit = (cellState & DataGridViewElementStates.Selected) != 0 && Has(DataGridViewPaintParts.SelectionBackground);
        var was = graphics.Save();
        try
        {
            graphics.IntersectClip(clipBounds);
            if (Has(DataGridViewPaintParts.Background)) { using var b = new SolidBrush(isLit ? cellStyle.SelectionBackColor : cellStyle.BackColor); graphics.FillRectangle(b, cellBounds); }
            if (Has(DataGridViewPaintParts.Border)) PaintBorder(graphics, clipBounds, cellBounds, cellStyle, advancedBorderStyle);
            var p = cellStyle.Padding;
            var inside = new Rectangle(cellBounds.X + p.Left, cellBounds.Y + p.Top, Math.Max(0, cellBounds.Width - 1 - p.Horizontal), Math.Max(0, cellBounds.Height - 1 - p.Vertical));
            if (Has(DataGridViewPaintParts.ContentForeground)) Draw(graphics, inside, formattedValue, cellStyle, isLit ? cellStyle.SelectionForeColor : cellStyle.ForeColor);
            if (Has(DataGridViewPaintParts.ErrorIcon) && !string.IsNullOrEmpty(errorText)) TextRenderer.DrawText(graphics, "!", cellStyle.Font, inside, Color.Firebrick, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
        finally { graphics.Restore(was); }
    }
    protected virtual void PaintBorder(Graphics graphics, Rectangle clipBounds, Rectangle bounds, DataGridViewCellStyle cellStyle, DataGridViewAdvancedBorderStyle advancedBorderStyle)
    {
        using var pen = new Pen(DataGridView?.GridColor ?? SystemColors.ControlDark);
        if (advancedBorderStyle.Right != DataGridViewAdvancedCellBorderStyle.None) graphics.DrawLine(pen, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom - 1);
        if (advancedBorderStyle.Bottom != DataGridViewAdvancedCellBorderStyle.None) graphics.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
    }
    private protected virtual void Draw(Graphics g, Rectangle at, object? shown, DataGridViewCellStyle style, Color fore) => TextRenderer.DrawText(g, shown as string, style.Font, at, fore, Flags(style));
    private protected static TextFormatFlags Flags(DataGridViewCellStyle style)
    {
        var a = (int)style.Alignment;
        return ((a & 0x222) != 0 ? TextFormatFlags.HorizontalCenter : (a & 0x444) != 0 ? TextFormatFlags.Right : 0) | (a >= 0x100 ? TextFormatFlags.Bottom : a is > 0 and < 0x10 ? TextFormatFlags.Top : TextFormatFlags.VerticalCenter)
            | (style.WrapMode == DataGridViewTriState.True ? TextFormatFlags.WordBreak : TextFormatFlags.EndEllipsis) | TextFormatFlags.NoPrefix;
    }

    /// <summary>Another cell like this one. The value does not go with it.</summary>
    public virtual object Clone()
    {
        var c = (DataGridViewCell)Activator.CreateInstance(GetType())!;
        if (HasStyle) c.Style = Style.Clone();
        (c.IsLocked, c._type, c.Tag, c.ToolTipText, c.ErrorText, c.ContextMenuStrip) = (IsLocked, _type, Tag, ToolTipText, ErrorText, ContextMenuStrip);
        return c;
    }
    public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
    protected virtual void Dispose(bool disposing) { }
    public override string ToString() => $"{GetType().Name} {{ ColumnIndex={ColumnIndex}, RowIndex={RowIndex} }}";
}

public class DataGridViewTextBoxCell : DataGridViewCell
{
    public virtual int MaxInputLength { get; set { ArgumentOutOfRangeException.ThrowIfNegative(value); field = value; } } = 32767;
    public override bool KeyEntersEditMode(KeyEventArgs e) => e.KeyCode is >= Keys.D0 and <= Keys.Z or >= Keys.NumPad0 and <= Keys.Divide or >= Keys.OemSemicolon and <= Keys.OemBackslash or Keys.Space && e.Modifiers is Keys.None or Keys.Shift;
    public override void InitializeEditingControl(int rowIndex, object? initialFormattedValue, DataGridViewCellStyle dataGridViewCellStyle)
    {
        base.InitializeEditingControl(rowIndex, initialFormattedValue, dataGridViewCellStyle);
        if (DataGridView?.EditingControl is not TextBox t) return;
        (t.Multiline, t.MaxLength, t.Text) = (dataGridViewCellStyle.WrapMode == DataGridViewTriState.True, MaxInputLength, initialFormattedValue as string ?? "");
    }
    public override object Clone() { var c = (DataGridViewTextBoxCell)base.Clone(); c.MaxInputLength = MaxInputLength; return c; }
}

public class DataGridViewButtonCell : DataGridViewCell
{
    public FlatStyle FlatStyle { get; set => Set(ref field, value); } = FlatStyle.Standard;
    /// <summary>All buttons of the column say the same.</summary>
    public bool UseColumnTextForButtonValue { get; set => Set(ref field, value); }
    protected override object? GetValue(int rowIndex) => UseColumnTextForButtonValue && OwningRow?.IsNewRow == false && OwningColumn is DataGridViewButtonColumn c ? c.Text : base.GetValue(rowIndex);
    public override Type? EditType => null;
    internal override bool HasButton => true;
    internal override FrameworkElement Look(object? shown, DataGridViewCellStyle style)
    {
        var b = new W.Button { Content = Looks.Access(shown as string ?? "", false), Focusable = false, Padding = new(2, 0, 2, 0), Margin = new(1), MinHeight = 0, MinWidth = 0 };
        if (FlatStyle == FlatStyle.Flat) b.BorderThickness = new(1);
        if (!style.BackColor.IsEmpty) b.Background = Looks.Of(style.BackColor);
        if (!style.ForeColor.IsEmpty) b.Foreground = Looks.Of(style.ForeColor);
        b.Click += (_, _) => DataGridView?.Pressed(this);
        return b;
    }
    private protected override void Draw(Graphics g, Rectangle at, object? shown, DataGridViewCellStyle style, Color fore)
    {
        at.Inflate(-1, -1);
        if (at is not { Width: > 0, Height: > 0 }) return;
        using (var b = new SolidBrush(Color.FromArgb(24, fore))) g.FillRectangle(b, at);
        ControlPaint.DrawBorder(g, at, Color.FromArgb(128, fore), ButtonBorderStyle.Solid);
        TextRenderer.DrawText(g, shown as string, style.Font, at, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    public override object Clone() { var c = (DataGridViewButtonCell)base.Clone(); (c.FlatStyle, c.UseColumnTextForButtonValue) = (FlatStyle, UseColumnTextForButtonValue); return c; }
}

public class DataGridViewLinkCell : DataGridViewCell
{
    public LinkBehavior LinkBehavior { get; set => Set(ref field, value); }
    public Color LinkColor { get; set => Set(ref field, value); }
    public Color ActiveLinkColor { get; set => Set(ref field, value); }
    public Color VisitedLinkColor { get; set => Set(ref field, value); }
    public bool TrackVisitedState { get; set; } = true;
    public bool LinkVisited { get; set => Set(ref field, value); }
    public bool UseColumnTextForLinkValue { get; set => Set(ref field, value); }
    protected override object? GetValue(int rowIndex) => UseColumnTextForLinkValue && OwningRow?.IsNewRow == false && OwningColumn is DataGridViewLinkColumn c ? c.Text : base.GetValue(rowIndex);
    public override Type? EditType => null;
    internal override bool HasButton => true;
    internal override FrameworkElement Look(object? shown, DataGridViewCellStyle style)
    {
        var t = TextOf("", style);
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(shown as string ?? "")) { Focusable = false };
        if (!LinkColor.IsEmpty) link.Foreground = Looks.Of(LinkColor);
        if (LinkBehavior == LinkBehavior.NeverUnderline) link.TextDecorations = null;
        link.Click += (_, _) => { if (TrackVisitedState) LinkVisited = true; DataGridView?.Pressed(this); };
        t.Inlines.Add(link);
        return t;
    }
    public override object Clone()
    {
        var c = (DataGridViewLinkCell)base.Clone();
        (c.LinkBehavior, c.LinkColor, c.ActiveLinkColor, c.VisitedLinkColor, c.TrackVisitedState, c.UseColumnTextForLinkValue) = (LinkBehavior, LinkColor, ActiveLinkColor, VisitedLinkColor, TrackVisitedState, UseColumnTextForLinkValue);
        return c;
    }
}

public class DataGridViewImageCell : DataGridViewCell
{
    public DataGridViewImageCell() : this(false) { }
    public DataGridViewImageCell(bool valueIsIcon) => ValueIsIcon = valueIsIcon;
    public bool ValueIsIcon { get; set; }
    public string Description { get; set => Set(ref field, value ?? ""); } = "";
    public DataGridViewImageCellLayout ImageLayout { get; set => Set(ref field, value); }
    protected override object? GetValue(int rowIndex) => base.GetValue(rowIndex) ?? (OwningColumn is DataGridViewImageColumn c ? (object?)c.Image ?? c.Icon : null);
    public override Type? EditType => null;
    public override Type? ValueType { get => ValueIsIcon ? typeof(Icon) : typeof(Image); set { } }
    public override Type? FormattedValueType => ValueType;
    private protected override object? Format(object? value, DataGridViewCellStyle style, DataGridViewDataErrorContexts context) => value is DBNull ? null : value;
    private static Image? Of(object? shown) => shown as Image ?? (shown as Icon)?.ToBitmap();
    internal override FrameworkElement Look(object? shown, DataGridViewCellStyle style)
    {
        var (x, y, _) = Looks.Of((ContentAlignment)(style.Alignment is DataGridViewContentAlignment.NotSet or DataGridViewContentAlignment.MiddleLeft ? DataGridViewContentAlignment.MiddleCenter : style.Alignment));
        var i = new W.Image { Source = Looks.Of(Of(shown)), HorizontalAlignment = x, VerticalAlignment = y, Margin = style.Padding.Thick };
        i.Stretch = ImageLayout switch { DataGridViewImageCellLayout.Stretch => Stretch.Fill, DataGridViewImageCellLayout.Zoom => Stretch.Uniform, _ => Stretch.None };
        System.Windows.Automation.AutomationProperties.SetName(i, Description);
        return i;
    }
    private protected override void Draw(Graphics g, Rectangle at, object? shown, DataGridViewCellStyle style, Color fore) { if (Of(shown) is { } i) g.DrawImage(i, at.X + (at.Width - i.Width) / 2, at.Y + (at.Height - i.Height) / 2, i.Width, i.Height); }
    public override object Clone() { var c = (DataGridViewImageCell)base.Clone(); (c.ValueIsIcon, c.Description, c.ImageLayout) = (ValueIsIcon, Description, ImageLayout); return c; }
}

public class DataGridViewCheckBoxCell : DataGridViewCell, IDataGridViewEditingCell
{
    private CheckState? _edited;
    public DataGridViewCheckBoxCell() : this(false) { }
    public DataGridViewCheckBoxCell(bool threeState) => ThreeState = threeState;
    public bool ThreeState { get; set => Set(ref field, value); }
    public object? TrueValue { get; set => Set(ref field, value); }
    public object? FalseValue { get; set => Set(ref field, value); }
    public object? IndeterminateValue { get; set => Set(ref field, value); }
    public FlatStyle FlatStyle { get; set; } = FlatStyle.Standard;
    public override Type? EditType => null;
    public override Type? FormattedValueType => ThreeState ? typeof(CheckState) : typeof(bool);
    public override Type? ValueType { get => base.ValueType is { } t && t != typeof(object) ? t : FormattedValueType; set => base.ValueType = value; }

    private object Of(CheckState s) => ThreeState ? s : s == CheckState.Checked;
    /// <summary>Nothing, if the value says neither yes nor no.</summary>
    private CheckState? StateOf(object? value)
    {
        if (value is null or DBNull) return ThreeState ? CheckState.Indeterminate : CheckState.Unchecked;
        if (TrueValue != null && Equals(value, TrueValue)) return CheckState.Checked;
        if (FalseValue != null && Equals(value, FalseValue)) return CheckState.Unchecked;
        if (IndeterminateValue != null && Equals(value, IndeterminateValue)) return CheckState.Indeterminate;
        static CheckState Is(bool yes) => yes ? CheckState.Checked : CheckState.Unchecked;
        return value switch { CheckState s => s, bool b => Is(b), string t => bool.TryParse(t, out var b) ? Is(b) : null, char or DateTime => null, IConvertible c => Is(c.ToDouble(CultureInfo.InvariantCulture) != 0), _ => null };
    }
    private protected override object? Format(object? value, DataGridViewCellStyle style, DataGridViewDataErrorContexts context)
    {
        if (StateOf(value) is { } s) return Of(s);
        DataGridView?.Raise(new DataGridViewDataErrorEventArgs(new FormatException($"{value} is not a valid value for Boolean."), ColumnIndex, RowIndex, context));
        return value;
    }
    public override object? ParseFormattedValue(object? formattedValue, DataGridViewCellStyle cellStyle, TypeConverter? formattedValueTypeConverter, TypeConverter? valueTypeConverter)
    {
        var s = StateOf(formattedValue) ?? throw new FormatException($"{formattedValue} is not a valid value for Boolean.");
        if ((s switch { CheckState.Checked => TrueValue, CheckState.Unchecked => FalseValue, _ => IndeterminateValue }) is { } own) return own;
        return ValueType is { } t && t != typeof(bool) && t != typeof(CheckState) && typeof(IConvertible).IsAssignableFrom(t) ? Convert.ChangeType(s == CheckState.Checked, t, CultureInfo.InvariantCulture) : ValueType == typeof(CheckState) ? s : s == CheckState.Checked;
    }

    public virtual object EditingCellFormattedValue { get => GetEditingCellFormattedValue(DataGridViewDataErrorContexts.Formatting); set { _edited = StateOf(value); Again(); } }
    public virtual bool EditingCellValueChanged { get; set; }
    private CheckState Now => _edited ?? StateOf(Value) ?? CheckState.Unchecked;
    public virtual object GetEditingCellFormattedValue(DataGridViewDataErrorContexts context) => Of(Now);
    public virtual void PrepareEditingCellForEdit(bool selectAll) { }
    public override void DetachEditingControl() { base.DetachEditingControl(); (_edited, EditingCellValueChanged) = (null, false); }
    /// <summary>The user has clicked at it.</summary>
    internal void Toggle()
    {
        _edited = !ThreeState ? Now == CheckState.Checked ? CheckState.Unchecked : CheckState.Checked : Now switch { CheckState.Unchecked => CheckState.Checked, CheckState.Checked => CheckState.Indeterminate, _ => CheckState.Unchecked };
        EditingCellValueChanged = true;
        DataGridView?.NotifyCurrentCellDirty(true);
        Again();
    }
    internal override bool HasButton => true;
    internal override FrameworkElement Look(object? shown, DataGridViewCellStyle style)
    {
        var state = StateOf(shown) ?? CheckState.Unchecked;
        var c = new W.CheckBox { IsThreeState = ThreeState, IsChecked = state == CheckState.Indeterminate ? null : state == CheckState.Checked, Focusable = false, IsHitTestVisible = !ReadOnly, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinHeight = 0, MinWidth = 0 };
        System.Windows.Automation.AutomationProperties.SetName(c, OwningColumn?.HeaderText ?? "");
        // It shows what the table has made of the click, not what it would do itself.
        c.Click += (_, _) => { Again(); DataGridView?.Pressed(this); };
        return c;
    }
    private protected override void Draw(Graphics g, Rectangle at, object? shown, DataGridViewCellStyle style, Color fore)
    {
        var box = new Rectangle(at.X + (at.Width - 12) / 2, at.Y + (at.Height - 12) / 2, 12, 12);
        ControlPaint.DrawBorder(g, box, fore, ButtonBorderStyle.Solid);
        using var pen = new Pen(fore, 2);
        if (StateOf(shown) == CheckState.Checked) g.DrawLines(pen, [new(box.X + 2, box.Y + 6), new(box.X + 5, box.Y + 9), new(box.X + 10, box.Y + 3)]);
    }
    public override object Clone()
    {
        var c = (DataGridViewCheckBoxCell)base.Clone();
        (c.ThreeState, c.TrueValue, c.FalseValue, c.IndeterminateValue, c.FlatStyle) = (ThreeState, TrueValue, FalseValue, IndeterminateValue, FlatStyle);
        return c;
    }
}

public class DataGridViewComboBoxCell : DataGridViewCell
{
    public DataGridViewComboBoxCell() { Items = new(this); Items.Text = TextOf; Items.Changed = () => { if (DataGridView == null) (OwningColumn as DataGridViewComboBoxColumn)?.ItemsChanged(); Again(); }; }
    public virtual ObjectCollection Items { get; }
    public virtual object? DataSource
    {
        get;
        set { field = value; if (((value as IListSource)?.GetList() ?? value as System.Collections.IEnumerable) is { } all) Items.Take(all.Cast<object>()); }
    }
    public virtual string DisplayMember { get; set => Set(ref field, value ?? ""); } = "";
    public virtual string ValueMember { get; set => Set(ref field, value ?? ""); } = "";
    public virtual bool Sorted { get => Items.IsSorted; set { Items.IsSorted = value; Items.Changed(); } }
    public DataGridViewComboBoxDisplayStyle DisplayStyle { get; set => Set(ref field, value); } = DataGridViewComboBoxDisplayStyle.DropDownButton;
    public bool DisplayStyleForCurrentCellOnly { get; set; }
    public FlatStyle FlatStyle { get; set; } = FlatStyle.Standard;
    public virtual bool AutoComplete { get; set; } = true;
    public virtual int DropDownWidth { get; set; } = 1;
    public virtual int MaxDropDownItems { get; set; } = 8;
    public override Type? EditType => typeof(DataGridViewComboBoxEditingControl);
    internal void TakeItems(DataGridViewComboBoxCell of) => Items.Take(of.Items.Cast<object>());

    private string TextOf(object item) => ListControl.Member(item, DisplayMember != "" ? DisplayMember : ValueMember)?.ToString() ?? "";
    private object? ValueOf(object item) => ListControl.Member(item, ValueMember != "" ? ValueMember : DisplayMember);
    private protected override object? Format(object? value, DataGridViewCellStyle style, DataGridViewDataErrorContexts context)
    {
        if (value is null or DBNull) return style.NullValue;
        foreach (var i in Items) if (Equals(ValueOf(i), value) || i is string s && value is string v && s == v) return TextOf(i);
        DataGridView?.Raise(new DataGridViewDataErrorEventArgs(new ArgumentException("DataGridViewComboBoxCell value is not valid."), ColumnIndex, RowIndex, context));
        return base.Format(value, style, context);
    }
    public override object? ParseFormattedValue(object? formattedValue, DataGridViewCellStyle cellStyle, TypeConverter? formattedValueTypeConverter, TypeConverter? valueTypeConverter)
    {
        ArgumentNullException.ThrowIfNull(cellStyle);
        if (formattedValue is null or "" && Items.Cast<object>().All(i => TextOf(i) != "")) return cellStyle.IsDataSourceNullValueDefault ? null : cellStyle.DataSourceNullValue;
        foreach (var i in Items) if (TextOf(i) == formattedValue as string) return ValueOf(i);
        throw new ArgumentException("DataGridViewComboBoxCell value is not valid.");
    }
    public override bool KeyEntersEditMode(KeyEventArgs e) => e.KeyCode is Keys.F4 or >= Keys.D0 and <= Keys.Z or >= Keys.NumPad0 and <= Keys.NumPad9 && e.Modifiers is Keys.None or Keys.Shift;
    public override void InitializeEditingControl(int rowIndex, object? initialFormattedValue, DataGridViewCellStyle dataGridViewCellStyle)
    {
        base.InitializeEditingControl(rowIndex, initialFormattedValue, dataGridViewCellStyle);
        if (DataGridView?.EditingControl is not ComboBox b) return;
        (b.DropDownStyle, b.MaxDropDownItems, b.SelectedIndex) = (ComboBoxStyle.DropDownList, MaxDropDownItems, -1);
        b.Items.Clear();
        (b.DisplayMember, b.ValueMember) = (DisplayMember, ValueMember);
        b.Items.Take(Items.Cast<object>());
        b.SelectedIndex = Items.Cast<object>().ToList().FindIndex(i => TextOf(i) == initialFormattedValue as string);
    }
    internal override FrameworkElement Look(object? shown, DataGridViewCellStyle style)
    {
        var text = TextOf(shown as string ?? "", style);
        if (DisplayStyle == DataGridViewComboBoxDisplayStyle.Nothing) return text;
        var arrow = new W.TextBlock { Text = "▾", VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 4, 0), Opacity = ReadOnly ? 0.4 : 1 };
        W.DockPanel.SetDock(arrow, W.Dock.Right);
        // It is open to clicks everywhere.
        return new W.DockPanel { Background = System.Windows.Media.Brushes.Transparent, Children = { arrow, text } };
    }
    private protected override void Draw(Graphics g, Rectangle at, object? shown, DataGridViewCellStyle style, Color fore)
    {
        if (DisplayStyle != DataGridViewComboBoxDisplayStyle.Nothing) TextRenderer.DrawText(g, "▾", style.Font, at, fore, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        base.Draw(g, new(at.X, at.Y, Math.Max(0, at.Width - 14), at.Height), shown, style, fore);
    }
    public override object Clone()
    {
        var c = (DataGridViewComboBoxCell)base.Clone();
        (c.DisplayMember, c.ValueMember, c.DisplayStyle, c.DisplayStyleForCurrentCellOnly, c.FlatStyle, c.AutoComplete, c.DropDownWidth, c.MaxDropDownItems, c.Items.IsSorted) =
            (DisplayMember, ValueMember, DisplayStyle, DisplayStyleForCurrentCellOnly, FlatStyle, AutoComplete, DropDownWidth, MaxDropDownItems, Items.IsSorted);
        if (DataSource != null) c.DataSource = DataSource; else c.TakeItems(this);
        return c;
    }

    public class ObjectCollection(DataGridViewComboBoxCell owner) : ListControl.ItemList
    {
        private readonly DataGridViewComboBoxCell _owner = owner;
        public void AddRange(ObjectCollection value) { ArgumentNullException.ThrowIfNull(value); AddRange([.. value.Cast<object>()]); }
        public override string ToString() => $"{_owner}: {Count}";
    }
}

// What stands at the edges.

public class DataGridViewHeaderCell : DataGridViewCell
{
    public override Type? EditType => null;
    public override bool ReadOnly { get => true; set => throw new InvalidOperationException("A head is always read only."); }
    public override bool Selected { get => false; set => throw new InvalidOperationException("A head cannot be selected."); }
    public override bool Visible => DataGridView is not { } g || (RowIndex < 0 || g.RowHeadersVisible) && (ColumnIndex < 0 || g.ColumnHeadersVisible);
    public override DataGridViewElementStates State => States(Visible, false, false, Frozen, false, false);
}
public class DataGridViewColumnHeaderCell : DataGridViewHeaderCell
{
    public SortOrder SortGlyphDirection { get; set { if (field == value) return; field = value; DataGridView?.Stale(); } }
    /// <summary>Without a text of its own it says the name of the column.</summary>
    protected override object? GetValue(int rowIndex) => base.GetValue(rowIndex) ?? (OwningColumn?.Name is { Length: > 0 } n ? n : null);
    public override object Clone() { var c = (DataGridViewColumnHeaderCell)base.Clone(); c.SortGlyphDirection = SortGlyphDirection; return c; }
}
public class DataGridViewTopLeftHeaderCell : DataGridViewColumnHeaderCell;
public class DataGridViewRowHeaderCell : DataGridViewHeaderCell
{
    /// <summary>It tells the row that the user stands in, and the empty one.</summary>
    internal override FrameworkElement Look(object? shown, DataGridViewCellStyle style)
    {
        var sign = OwningRow?.IsNewRow == true ? "*" : DataGridView?.CurrentRow == OwningRow ? "▸" : "";
        var t = TextOf(shown is string { Length: > 0 } s ? sign == "" ? s : $"{sign} {s}" : sign, style);
        if (OwningRow?.ErrorText is { Length: > 0 } wrong) (t.Text, t.ToolTip) = ($"{t.Text} !", wrong);
        return t;
    }
}

// The controls in which a value is edited.

public class DataGridViewTextBoxEditingControl : TextBox, IDataGridViewEditingControl
{
    public DataGridViewTextBoxEditingControl() => (TabStop, BorderStyle) = (false, BorderStyle.None);
    public virtual DataGridView? EditingControlDataGridView { get; set; }
    public virtual object EditingControlFormattedValue { get => GetEditingControlFormattedValue(DataGridViewDataErrorContexts.Formatting); set => Text = value as string ?? ""; }
    public virtual int EditingControlRowIndex { get; set; }
    public virtual bool EditingControlValueChanged { get; set; }
    public virtual Cursor EditingPanelCursor => Cursors.Default;
    public virtual bool RepositionEditingControlOnValueChange => false;
    public virtual void ApplyCellStyleToEditingControl(DataGridViewCellStyle dataGridViewCellStyle)
    {
        DataGridView.Dress(this, dataGridViewCellStyle);
        TextAlign = ((int)dataGridViewCellStyle.Alignment & 0x444) != 0 ? HorizontalAlignment.Right : ((int)dataGridViewCellStyle.Alignment & 0x222) != 0 ? HorizontalAlignment.Center : HorizontalAlignment.Left;
    }
    /// <summary>At the ends of the text the arrows lead out of it.</summary>
    public virtual bool EditingControlWantsInputKey(Keys keyData, bool dataGridViewWantsInputKey) => (keyData & Keys.KeyCode) switch
    {
        Keys.Left => SelectionLength > 0 || SelectionStart > 0,
        Keys.Right => SelectionLength > 0 || SelectionStart < TextLength,
        Keys.Home or Keys.End => SelectionLength < TextLength,
        Keys.Delete => true,
        Keys.Up or Keys.Down or Keys.Prior or Keys.Next => Multiline,
        Keys.Enter => Multiline && AcceptsReturn,
        _ => !dataGridViewWantsInputKey,
    };
    public virtual object GetEditingControlFormattedValue(DataGridViewDataErrorContexts context) => Text;
    public virtual void PrepareEditingControlForEdit(bool selectAll) { if (selectAll) SelectAll(); else Select(TextLength, 0); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); EditingControlValueChanged = true; EditingControlDataGridView?.NotifyCurrentCellDirty(true); }
    internal override void Put() { base.Put(); if (Box is { } b) (b.MinHeight, b.MinWidth, b.Padding) = (0, 0, new(1, 0, 1, 0)); }
}

public class DataGridViewComboBoxEditingControl : ComboBox, IDataGridViewEditingControl
{
    public DataGridViewComboBoxEditingControl() => TabStop = false;
    public virtual DataGridView? EditingControlDataGridView { get; set; }
    public virtual object EditingControlFormattedValue { get => GetEditingControlFormattedValue(DataGridViewDataErrorContexts.Formatting); set { Text = value as string ?? ""; if (value as string != Text) SelectedIndex = -1; } }
    public virtual int EditingControlRowIndex { get; set; }
    public virtual bool EditingControlValueChanged { get; set; }
    public virtual Cursor EditingPanelCursor => Cursors.Default;
    public virtual bool RepositionEditingControlOnValueChange => false;
    public virtual void ApplyCellStyleToEditingControl(DataGridViewCellStyle dataGridViewCellStyle) => DataGridView.Dress(this, dataGridViewCellStyle);
    public virtual bool EditingControlWantsInputKey(Keys keyData, bool dataGridViewWantsInputKey) => (keyData & Keys.KeyCode) is Keys.Down or Keys.Up || DroppedDown && (keyData & Keys.KeyCode) is Keys.Escape or Keys.Enter || !dataGridViewWantsInputKey;
    public virtual object GetEditingControlFormattedValue(DataGridViewDataErrorContexts context) => Text;
    public virtual void PrepareEditingControlForEdit(bool selectAll) { if (selectAll) SelectAll(); }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); if (SelectedIndex < 0) return; EditingControlValueChanged = true; EditingControlDataGridView?.NotifyCurrentCellDirty(true); }
    internal override void Put() { base.Put(); if (HasFace && Face.Inner is W.ComboBox b) (b.MinHeight, b.MinWidth, b.Padding) = (0, 0, new(2, 0, 2, 0)); }
}
