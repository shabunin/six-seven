using System.ComponentModel;
using System.Drawing;
using System.Windows.Media;

namespace System.Windows.Forms;

using Color = System.Drawing.Color;
using Size = System.Drawing.Size;
using W = System.Windows.Controls;

public class Label : Control
{
    public Label() => TabStop = false;
    protected override Size DefaultSize => new(100, 23);
    protected override Padding DefaultMargin => new(3, 0, 3, 0);
    public virtual ContentAlignment TextAlign { get; set { field = value; Put(); } } = ContentAlignment.TopLeft;
    public virtual BorderStyle BorderStyle { get; set { field = value; Put(); } }
    public Image? Image { get; set { field = value; Put(); } }
    public bool UseMnemonic { get; set; } = true;
    public bool AutoEllipsis { get; set; }
    public FlatStyle FlatStyle { get; set; } = FlatStyle.Standard;
    public bool UseCompatibleTextRendering { get; set; }
    internal override FrameworkElement Make() => new W.TextBlock { TextWrapping = TextWrapping.Wrap };
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var t = (W.TextBlock)Face.Inner!;
        t.Text = UseMnemonic ? Text.Replace("&&", "\0", StringComparison.Ordinal).Replace("&", "", StringComparison.Ordinal).Replace('\0', '&') : Text;
        (t.HorizontalAlignment, t.VerticalAlignment, t.TextAlignment) = Looks.Of(TextAlign);
        t.Margin = Padding.Thick;
        if (AutoEllipsis) t.TextTrimming = TextTrimming.CharacterEllipsis;
        if (Image != null) Face.Background = Looks.Of(Image, ImageLayout.Center);
        Borders.Put(this, BorderStyle);
    }
}

public class LinkLabel : Label
{
    public event LinkLabelLinkClickedEventHandler? LinkClicked;
    public Color LinkColor { get; set { field = value; Put(); } } = Color.FromArgb(0, 0, 255);
    public bool LinkVisited { get; set; }
    protected virtual void OnLinkClicked(LinkLabelLinkClickedEventArgs e) => LinkClicked?.Invoke(this, e);
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); OnLinkClicked(new(e.Button)); }
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var t = (W.TextBlock)Face.Inner!;
        (t.Foreground, t.TextDecorations, t.Cursor) = (Looks.Of(LinkColor), TextDecorations.Underline, System.Windows.Input.Cursors.Hand);
    }
}

public interface IButtonControl { DialogResult DialogResult { get; set; } void NotifyDefault(bool value); void PerformClick(); }

/// <summary>How the edge of a flat button looks.</summary>
public class FlatButtonAppearance
{
    private readonly ButtonBase _of;
    internal FlatButtonAppearance(ButtonBase of) => _of = of;
    public Color BorderColor { get; set { field = value; _of.Put(); } }
    public int BorderSize { get; set { ArgumentOutOfRangeException.ThrowIfNegative(value); field = value; _of.Put(); } } = 1;
    public Color CheckedBackColor { get; set; }
    public Color MouseDownBackColor { get; set; }
    public Color MouseOverBackColor { get; set; }
}

public abstract class ButtonBase : Control
{
    private protected ButtonBase() { }
    protected override Size DefaultSize => new(75, 23);
    protected override ImeMode DefaultImeMode => ImeMode.Disable;
    public virtual ContentAlignment TextAlign { get; set { field = value; Put(); } } = ContentAlignment.MiddleCenter;
    // It has a picture of its own or one of a list. The one that is given last counts.
    public Image? Image { get => field ?? Listed?.Ready; set { field = value; if (value != null) (ImageList, ImageIndex, ImageKey) = (null, -1, ""); Put(); } }
    public ImageList? ImageList { get; set { if (value != null) Image = null; field = value; Put(); } }
    public int ImageIndex { get; set { if (value >= 0) (Image, ImageKey) = (null, ""); field = value; Put(); } } = -1;
    public string ImageKey { get; set { if (!string.IsNullOrEmpty(value)) (Image, ImageIndex) = (null, -1); field = value ?? ""; Put(); } } = "";
    private ImageList.Picture? Listed => ImageList?.Find(ImageIndex, ImageKey);
    public FlatButtonAppearance FlatAppearance => field ??= new(this);
    public ContentAlignment ImageAlign { get; set; } = ContentAlignment.MiddleCenter;
    public TextImageRelation TextImageRelation { get; set { field = value; Put(); } }
    public FlatStyle FlatStyle { get; set { field = value; Put(); } } = FlatStyle.Standard;
    public bool UseVisualStyleBackColor { get; set; }
    public bool UseMnemonic { get; set; } = true;
    public bool AutoEllipsis { get; set; }
    internal override bool ClicksItself => true;
    internal abstract W.Primitives.ButtonBase NewButton();
    internal override FrameworkElement Make() { var b = NewButton(); b.Click += (_, _) => OnClick(EventArgs.Empty); return b; }
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var b = (W.Primitives.ButtonBase)Face.Inner!;
        (b.HorizontalContentAlignment, b.VerticalContentAlignment, _) = Looks.Of(TextAlign);
        if (FlatStyle == FlatStyle.Flat && this is Button)
        {
            b.BorderThickness = new(FlatAppearance.BorderSize);
            if (!FlatAppearance.BorderColor.IsEmpty) b.BorderBrush = Looks.Of(FlatAppearance.BorderColor);
        }
        if ((Listed?.Source ?? Looks.Of(Image)) is not { } picture) { b.Content = Looks.Access(Text, UseMnemonic); return; }
        var both = new W.StackPanel { Orientation = TextImageRelation is TextImageRelation.ImageAboveText or TextImageRelation.TextAboveImage ? W.Orientation.Vertical : W.Orientation.Horizontal };
        both.Children.Add(new W.Image { Source = picture, Stretch = Stretch.None });
        if (Text != "") both.Children.Insert(TextImageRelation is TextImageRelation.TextBeforeImage or TextImageRelation.TextAboveImage ? 0 : 1, new W.AccessText { Text = Looks.Access(Text, UseMnemonic), VerticalAlignment = VerticalAlignment.Center, Margin = new(both.Orientation == W.Orientation.Horizontal ? 3 : 0, 0, both.Orientation == W.Orientation.Horizontal ? 3 : 0, 0) });
        b.Content = both;
    }
}

public class Button : ButtonBase, IButtonControl
{
    public virtual DialogResult DialogResult { get; set; }
    public AutoSizeMode AutoSizeMode { get; set; } = AutoSizeMode.GrowOnly;
    internal override W.Primitives.ButtonBase NewButton() => new W.Button();
    public virtual void NotifyDefault(bool value) { }
    public void PerformClick() { if (Enabled) OnClick(EventArgs.Empty); }
    protected override void OnClick(EventArgs e)
    {
        if (FindForm() is { } form) form.DialogResult = DialogResult; // Whoever hears of the click may still take the answer back.
        base.OnClick(e);
    }
}

public class CheckBox : ButtonBase
{
    public CheckBox() => TextAlign = ContentAlignment.MiddleLeft;
    protected override Size DefaultSize => new(104, 24);
    public ContentAlignment CheckAlign { get; set; } = ContentAlignment.MiddleLeft;
    public bool AutoCheck { get; set; } = true;
    public bool ThreeState { get; set { field = value; Put(); } }
    public bool Checked { get => CheckState != CheckState.Unchecked; set { if (value != Checked) CheckState = value ? CheckState.Checked : CheckState.Unchecked; } }
    public CheckState CheckState
    {
        get;
        set { if (field == value) return; var was = Checked; field = value; Put(); if (was != Checked) OnCheckedChanged(EventArgs.Empty); OnCheckStateChanged(EventArgs.Empty); }
    }
    public event EventHandler? CheckedChanged, CheckStateChanged;
    protected virtual void OnCheckedChanged(EventArgs e) => CheckedChanged?.Invoke(this, e);
    protected virtual void OnCheckStateChanged(EventArgs e) => CheckStateChanged?.Invoke(this, e);
    internal override W.Primitives.ButtonBase NewButton() => new W.CheckBox();
    protected override void OnClick(EventArgs e)
    {
        if (AutoCheck && HasFace) CheckState = ((W.CheckBox)Face.Inner!).IsChecked switch { true => CheckState.Checked, false => CheckState.Unchecked, _ => CheckState.Indeterminate };
        else Put();
        base.OnClick(e);
    }
    internal override void Put() { base.Put(); if (HasFace) { var c = (W.CheckBox)Face.Inner!; c.IsThreeState = ThreeState; c.IsChecked = CheckState == CheckState.Indeterminate ? null : Checked; } }
}

public class RadioButton : ButtonBase
{
    public RadioButton() => TextAlign = ContentAlignment.MiddleLeft;
    protected override Size DefaultSize => new(104, 24);
    public ContentAlignment CheckAlign { get; set; } = ContentAlignment.MiddleLeft;
    public bool AutoCheck { get; set; } = true;
    public bool Checked
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Put();
            if (value && AutoCheck && Parent != null) foreach (Control c in Parent.Controls) if (c is RadioButton r && r != this) r.Checked = false; // One of those that stand together.
            OnCheckedChanged(EventArgs.Empty);
        }
    }
    public event EventHandler? CheckedChanged;
    protected virtual void OnCheckedChanged(EventArgs e) => CheckedChanged?.Invoke(this, e);
    public void PerformClick() => OnClick(EventArgs.Empty);
    internal override W.Primitives.ButtonBase NewButton() => new W.RadioButton { GroupName = Guid.NewGuid().ToString() };
    protected override void OnClick(EventArgs e) { if (AutoCheck) Checked = true; else Put(); base.OnClick(e); }
    internal override void Put() { base.Put(); if (HasFace) ((W.RadioButton)Face.Inner!).IsChecked = Checked; }
}

public abstract class TextBoxBase : Control
{
    private protected TextBoxBase() { }
    internal override bool HearsRight => false;
    protected override Size DefaultSize => new(100, 20);
    public virtual bool ReadOnly { get; set { field = value; Put(); } }
    public virtual bool Multiline { get; set { field = value; Put(); } }
    public virtual bool WordWrap { get; set { field = value; Put(); } } = true;
    public bool AcceptsTab { get; set { field = value; Put(); } }
    public BorderStyle BorderStyle { get; set { field = value; Put(); } } = BorderStyle.Fixed3D;
    public virtual int MaxLength { get; set { field = value; Put(); } } = 32767;
    public bool HideSelection { get; set; } = true;
    public virtual int TextLength => Text.Length;
    public bool Modified { get; set; }
    public string[] Lines { get => Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'); set => Text = string.Join(Between, value ?? []); }
    private protected virtual string Between => "\r\n";
    public void AppendText(string? text) { Text += text; if (Box is { } b) { b.CaretIndex = b.Text.Length; b.ScrollToEnd(); } }
    public void Clear() => Text = "";

    /// <summary>The text as it stands in the field.</summary>
    private protected virtual string Seen { get => Text; set => Text = value; }
    internal W.TextBox? Box => HasFace ? Face.Inner as W.TextBox : null;
    private W.PasswordBox? Secret => HasFace ? Face.Inner as W.PasswordBox : null;
    /// <summary>A field that does not show what is written in it.</summary>
    private protected W.PasswordBox NewSecret()
    {
        var p = new W.PasswordBox { Password = Text };
        p.PasswordChanged += (_, _) => Text = p.Password;
        return p;
    }
    private int _start, _length;
    public int SelectionStart { get => Box?.SelectionStart ?? _start; set { _start = value; Box?.Select(value, Box.SelectionLength); } }
    public virtual int SelectionLength { get => Box?.SelectionLength ?? _length; set { _length = value; Box?.Select(Box.SelectionStart, value); } }
    public virtual string SelectedText
    {
        get { if (Box is { } b) return b.SelectedText; var from = Math.Min(_start, TextLength); return Text.Substring(from, Math.Min(_length, TextLength - from)); }
        set { if (Box is { } b) b.SelectedText = value ?? ""; else Text = Text.Remove(_start, _length).Insert(_start, value ?? ""); }
    }
    public void Select(int start, int length) { (_start, _length) = (start, length); Box?.Select(start, length); }
    public void SelectAll() => Select(0, TextLength);
    public void DeselectAll() => SelectionLength = 0;
    public void ScrollToCaret() { if (Box is { } b) b.ScrollToLine(Math.Max(0, b.GetLineIndexFromCharacterIndex(b.CaretIndex))); }
    public void Copy() => Box?.Copy();
    public void Cut() => Box?.Cut();
    public void Paste() => Box?.Paste();
    public void Undo() { if (CanUndo) System.Windows.Input.ApplicationCommands.Undo.Execute(null, Box); }
    public bool CanUndo => Box is { } b && System.Windows.Input.ApplicationCommands.Undo.CanExecute(null, b);

    internal override FrameworkElement Make()
    {
        var b = new W.TextBox { Text = Seen };
        b.TextChanged += (_, _) => { if (b.Text == Seen) return; Modified = true; Seen = b.Text; };
        b.Select(_start, _length);
        return b;
    }
    internal virtual bool Returns => Multiline;
    internal override void Put()
    {
        base.Put();
        if (Secret is { } s && s.Password != Text) s.Password = Text;
        if (Box is not { } b) return;
        if (b.Text != Seen) b.Text = Seen;
        b.IsReadOnly = ReadOnly;
        b.AcceptsReturn = Returns;
        b.AcceptsTab = AcceptsTab;
        b.TextWrapping = Multiline && WordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        b.VerticalContentAlignment = Multiline ? VerticalAlignment.Top : VerticalAlignment.Center;
        b.MaxLength = MaxLength == 32767 ? 0 : MaxLength;
        if (BorderStyle == BorderStyle.None) b.BorderThickness = default;
    }
}

public class TextBox : TextBoxBase
{
    public bool AcceptsReturn { get; set { field = value; Put(); } }
    public char PasswordChar { get; set; }
    public bool UseSystemPasswordChar { get; set; }
    public CharacterCasing CharacterCasing { get; set { field = value; Put(); } }
    public ScrollBars ScrollBars { get; set { field = value; Put(); } }
    public HorizontalAlignment TextAlign { get; set { field = value; Put(); } }
    public virtual string PlaceholderText { get; set; } = "";
    internal override FrameworkElement Make() => PasswordChar == 0 && !UseSystemPasswordChar ? base.Make() : NewSecret();
    internal override void Put()
    {
        base.Put();
        if (Box is not { } b) return;
        b.CharacterCasing = CharacterCasing switch { CharacterCasing.Upper => W.CharacterCasing.Upper, CharacterCasing.Lower => W.CharacterCasing.Lower, _ => W.CharacterCasing.Normal };
        b.TextAlignment = TextAlign switch { HorizontalAlignment.Right => TextAlignment.Right, HorizontalAlignment.Center => TextAlignment.Center, _ => TextAlignment.Left };
        if (!Multiline) return;
        b.VerticalScrollBarVisibility = (ScrollBars & ScrollBars.Vertical) != 0 ? W.ScrollBarVisibility.Visible : W.ScrollBarVisibility.Hidden;
        b.HorizontalScrollBarVisibility = (ScrollBars & ScrollBars.Horizontal) != 0 && !WordWrap ? W.ScrollBarVisibility.Visible : W.ScrollBarVisibility.Hidden;
    }
}

/// <summary>Takes a text in RTF and shows it without its looks.</summary>
public class RichTextBox : TextBoxBase
{
    private string? _rtf;
    public RichTextBox() => Multiline = true;
    protected override Size DefaultSize => new(100, 96);
    private protected override string Between => "\n";
    public override string Text { get => base.Text; set { _rtf = null; base.Text = (value ?? "").Replace("\r\n", "\n", StringComparison.Ordinal); } }
    public string? Rtf
    {
        get => _rtf ?? ToRtf(Text);
        set { base.Text = string.IsNullOrEmpty(value) ? "" : ToPlain(value); _rtf = string.IsNullOrEmpty(value) ? null : value; }
    }

    private static string ToPlain(string rtf)
    {
        var d = new System.Windows.Documents.FlowDocument();
        var all = new System.Windows.Documents.TextRange(d.ContentStart, d.ContentEnd);
        // RTF is ASCII, and everything else is written out in it.
        using (var s = new MemoryStream(System.Text.Encoding.Latin1.GetBytes(rtf))) all.Load(s, System.Windows.DataFormats.Rtf);
        all = new(d.ContentStart, d.ContentEnd);
        var text = all.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return text.EndsWith('\n') ? text[..^1] : text;
    }

    private static string ToRtf(string text)
    {
        var d = new System.Windows.Documents.FlowDocument();
        foreach (var line in text.Split('\n')) d.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(line)));
        using var s = new MemoryStream();
        new System.Windows.Documents.TextRange(d.ContentStart, d.ContentEnd).Save(s, System.Windows.DataFormats.Rtf);
        return System.Text.Encoding.Latin1.GetString(s.ToArray());
    }
    internal override void Put() { base.Put(); if (Box is { } b) b.VerticalScrollBarVisibility = W.ScrollBarVisibility.Auto; }
}

public class PictureBox : Control, ISupportInitialize
{
    public PictureBox() => TabStop = false;
    protected override Size DefaultSize => new(100, 50);
    public Image? Image { get; set { field = value; if (value != null && SizeMode == PictureBoxSizeMode.AutoSize) Size = value.Size; Put(); } }
    public PictureBoxSizeMode SizeMode { get; set { field = value; if (value == PictureBoxSizeMode.AutoSize && Image != null) Size = Image.Size; Put(); } }
    public BorderStyle BorderStyle { get; set { field = value; Put(); } }
    public string? ImageLocation { get; set { field = value; if (value != null) Image = Image.FromFile(value); } }
    public void BeginInit() { }
    public void EndInit() { }
    internal override FrameworkElement Make() => new W.Image();
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var i = (W.Image)Face.Inner!;
        i.Source = Looks.Of(Image);
        i.Stretch = SizeMode switch { PictureBoxSizeMode.StretchImage => Stretch.Fill, PictureBoxSizeMode.Zoom => Stretch.Uniform, _ => Stretch.None };
        (i.HorizontalAlignment, i.VerticalAlignment) = SizeMode is PictureBoxSizeMode.Normal or PictureBoxSizeMode.AutoSize ? (System.Windows.HorizontalAlignment.Left, VerticalAlignment.Top) : (System.Windows.HorizontalAlignment.Center, VerticalAlignment.Center);
        Borders.Put(this, BorderStyle);
    }
}

/// <summary>What has a value between two others.</summary>
public abstract class RangeControl : Control
{
    private protected RangeControl() { }
    private protected int From, To = 100, At;
    private protected void Go(int to, bool strict = true)
    {
        if (strict && (to < From || to > To)) throw new ArgumentOutOfRangeException(nameof(to), $"{to} is not between {From} and {To}.");
        to = Math.Clamp(to, From, To);
        if (At == to) return;
        At = to;
        Put();
        Moved();
    }
    private protected virtual void Moved() { }
    public int Minimum { get => From; set { From = value; To = Math.Max(To, value); Go(Math.Max(At, From)); Put(); } }
    public int Maximum { get => To; set { To = value; From = Math.Min(From, value); Go(Math.Min(At, To)); Put(); } }
    public int Value { get => At; set => Go(value); }
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var (r, at) = ((W.Primitives.RangeBase)Face.Inner!, At);
        (r.Minimum, r.Maximum, r.Value) = (From, To, at);
    }
}

public class ProgressBar : RangeControl
{
    public ProgressBar() => TabStop = false;
    protected override Size DefaultSize => new(100, 23);
    public int Step { get; set; } = 10;
    public int MarqueeAnimationSpeed { get; set; } = 100;
    public ProgressBarStyle Style { get; set { field = value; Put(); } }
    public void PerformStep() => Increment(Step);
    public void Increment(int value) => Go(At + value, false);
    internal override FrameworkElement Make() => new W.ProgressBar();
    internal override void Put() { base.Put(); if (HasFace) ((W.ProgressBar)Face.Inner!).IsIndeterminate = Style == ProgressBarStyle.Marquee; }
}

public class TrackBar : RangeControl, ISupportInitialize
{
    public TrackBar() => To = 10;
    protected override Size DefaultSize => new(104, 45);
    public int SmallChange { get; set; } = 1;
    public int LargeChange { get; set; } = 5;
    public int TickFrequency { get; set { field = value; Put(); } } = 1;
    public TickStyle TickStyle { get; set { field = value; Put(); } } = TickStyle.BottomRight;
    public Orientation Orientation { get; set { field = value; Put(); } }
    public event EventHandler? ValueChanged, Scroll;
    protected virtual void OnValueChanged(EventArgs e) => ValueChanged?.Invoke(this, e);
    protected virtual void OnScroll(EventArgs e) => Scroll?.Invoke(this, e);
    private protected override void Moved() => OnValueChanged(EventArgs.Empty);
    public void BeginInit() { }
    public void EndInit() { }
    internal override FrameworkElement Make()
    {
        var s = new W.Slider { Minimum = From, Maximum = To, Value = At };
        s.ValueChanged += (_, e) => { var to = (int)Math.Round(e.NewValue); if (to == At) return; Go(to, false); OnScroll(EventArgs.Empty); };
        return s;
    }
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var s = (W.Slider)Face.Inner!;
        (s.SmallChange, s.LargeChange, s.TickFrequency, s.Orientation) = (SmallChange, LargeChange, TickFrequency, (W.Orientation)(int)Orientation);
        s.TickPlacement = TickStyle switch { TickStyle.None => W.Primitives.TickPlacement.None, TickStyle.TopLeft => W.Primitives.TickPlacement.TopLeft, TickStyle.Both => W.Primitives.TickPlacement.Both, _ => W.Primitives.TickPlacement.BottomRight };
    }
}

public abstract class ScrollBar : RangeControl
{
    private protected ScrollBar() => TabStop = false;
    public int SmallChange { get; set; } = 1;
    public int LargeChange { get; set; } = 10;
    public event EventHandler? ValueChanged;
    public event ScrollEventHandler? Scroll;
    protected virtual void OnValueChanged(EventArgs e) => ValueChanged?.Invoke(this, e);
    protected virtual void OnScroll(ScrollEventArgs se) => Scroll?.Invoke(this, se);
    private protected override void Moved() => OnValueChanged(EventArgs.Empty);
    internal abstract W.Orientation Way { get; }
    internal override FrameworkElement Make()
    {
        var b = new W.Primitives.ScrollBar { Orientation = Way, Minimum = From, Maximum = To, Value = At };
        b.ValueChanged += (_, e) => { var (was, to) = (At, (int)Math.Round(e.NewValue)); if (to == At) return; Go(to, false); OnScroll(new(ScrollEventType.ThumbPosition, was, to, (ScrollOrientation)(int)Way)); };
        return b;
    }
    internal override void Put() { base.Put(); if (!HasFace) return; var b = (W.Primitives.ScrollBar)Face.Inner!; (b.SmallChange, b.LargeChange, b.ViewportSize) = (SmallChange, LargeChange, LargeChange); }
}
public class HScrollBar : ScrollBar { protected override Size DefaultSize => new(80, 17); internal override W.Orientation Way => W.Orientation.Horizontal; }
public class VScrollBar : ScrollBar { protected override Size DefaultSize => new(17, 80); internal override W.Orientation Way => W.Orientation.Vertical; }

public class NumericUpDown : ContainerControl, ISupportInitialize
{
    private readonly TextBox _box = new() { Dock = DockStyle.Fill };
    private decimal _value, _min, _max = 100;
    public NumericUpDown()
    {
        var keys = new Panel { Dock = DockStyle.Right, Width = 17 };
        foreach (var (text, by, dock) in new[] { ("▲", 1, DockStyle.Top), ("▼", -1, DockStyle.Fill) })
        {
            var b = new Button { Text = text, Dock = dock, Height = 10, TabStop = false };
            b.Click += (_, _) => { if (by > 0) UpButton(); else DownButton(); };
            keys.Controls.Add(b);
            b.BringToFront();
        }
        Controls.Add(_box);
        Controls.Add(keys);
        _box.Leave += (_, _) => Read();
        _box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Up) UpButton(); else if (e.KeyCode == Keys.Down) DownButton(); else if (e.KeyCode == Keys.Enter) { Read(); return; } else return;
            e.Handled = true;
        };
        Write();
    }
    protected override Size DefaultSize => new(120, 20);
    public decimal Value { get { Read(); return _value; } set { if (value < _min || value > _max) throw new ArgumentOutOfRangeException(nameof(value)); Go(value); } }
    public decimal Minimum { get => _min; set { _min = value; _max = Math.Max(_max, value); Go(Math.Max(_value, _min)); } }
    public decimal Maximum { get => _max; set { _max = value; _min = Math.Min(_min, value); Go(Math.Min(_value, _max)); } }
    public decimal Increment { get; set; } = 1;
    public int DecimalPlaces { get; set { field = value; Write(); } }
    public bool ThousandsSeparator { get; set { field = value; Write(); } }
    public bool Hexadecimal { get; set { field = value; Write(); } }
    public bool ReadOnly { get => _box.ReadOnly; set => _box.ReadOnly = value; }
    public HorizontalAlignment TextAlign { get => _box.TextAlign; set => _box.TextAlign = value; }
    public override string Text { get => _box.Text; set => _box.Text = value; }
    public event EventHandler? ValueChanged;
    protected virtual void OnValueChanged(EventArgs e) => ValueChanged?.Invoke(this, e);
    public void UpButton() { Read(); Go(Math.Min(_max, _value + Increment)); }
    public void DownButton() { Read(); Go(Math.Max(_min, _value - Increment)); }
    public void BeginInit() { }
    public void EndInit() { }
    private void Go(decimal to) { var other = to != _value; _value = to; Write(); if (other) OnValueChanged(EventArgs.Empty); }
    private void Write() => _box.Text = Hexadecimal ? ((long)_value).ToString("X", null) : _value.ToString((ThousandsSeparator ? "N" : "F") + DecimalPlaces, null);
    private void Read()
    {
        decimal? read = Hexadecimal ? long.TryParse(_box.Text, Globalization.NumberStyles.HexNumber, null, out var h) ? h : null : decimal.TryParse(_box.Text, out var v) ? v : null;
        if (read is { } r && r != Math.Round(_value, DecimalPlaces)) Go(Math.Clamp(r, _min, _max)); else if (read == null) Write();
    }
}

public class DateTimePicker : Control
{
    public static readonly DateTime MinDateTime = new(1753, 1, 1), MaxDateTime = new(9998, 12, 31);
    protected override Size DefaultSize => new(200, 20);
    public DateTime Value { get; set { if (field == value) return; field = value; Put(); OnValueChanged(EventArgs.Empty); } } = DateTime.Now;
    public DateTime MinDate { get; set { field = value; Put(); } } = MinDateTime;
    public DateTime MaxDate { get; set { field = value; Put(); } } = MaxDateTime;
    public DateTimePickerFormat Format { get; set; } = DateTimePickerFormat.Long;
    public string? CustomFormat { get; set; }
    public bool ShowCheckBox { get; set; }
    public bool Checked { get; set; } = true;
    public bool ShowUpDown { get; set; }
    public event EventHandler? ValueChanged;
    protected virtual void OnValueChanged(EventArgs e) => ValueChanged?.Invoke(this, e);
    internal override FrameworkElement Make()
    {
        var d = new W.DatePicker { SelectedDate = Value.Date };
        d.SelectedDateChanged += (_, _) => { if (d.SelectedDate is { } to && to.Date != Value.Date) Value = to.Date + Value.TimeOfDay; };
        return d;
    }
    internal override void Put()
    {
        base.Put();
        if (!HasFace) return;
        var d = (W.DatePicker)Face.Inner!;
        d.SelectedDate = Value.Date;
        d.SelectedDateFormat = Format == DateTimePickerFormat.Long ? W.DatePickerFormat.Long : W.DatePickerFormat.Short;
        (d.DisplayDateStart, d.DisplayDateEnd) = (MinDate == MinDateTime ? null : MinDate, MaxDate == MaxDateTime ? null : MaxDate);
    }
}
