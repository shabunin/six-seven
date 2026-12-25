using System.ComponentModel;
using System.Drawing;
using System.Windows.Input;

namespace System.Windows.Forms;

using W = System.Windows.Controls;

public class MaskInputRejectedEventArgs(int position, MaskedTextResultHint rejectionHint) : EventArgs
{
    public int Position => position;
    public MaskedTextResultHint RejectionHint => rejectionHint;
}
public delegate void MaskInputRejectedEventHandler(object? sender, MaskInputRejectedEventArgs e);

/// <summary>A field that takes only what fits a pattern. What the pattern means is known to .NET. Without one it is a usual field.</summary>
public class MaskedTextBox : TextBoxBase
{
    private MaskedTextProvider? _mask;
    public MaskedTextBox() { }
    public MaskedTextBox(string mask) => Mask = mask;
    public MaskedTextBox(MaskedTextProvider maskedTextProvider) => _mask = (MaskedTextProvider)maskedTextProvider.Clone();

    public string Mask
    {
        get => _mask?.Mask ?? "";
        set
        {
            if (Mask == (value ?? "")) return;
            var was = Text;
            _mask = string.IsNullOrEmpty(value) ? null : new(value) { PromptChar = PromptChar, PasswordChar = _hides };
            base.Text = "";
            Text = was;
            MaskChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    public MaskedTextProvider? MaskedTextProvider => (MaskedTextProvider?)_mask?.Clone();
    public char PromptChar { get; set { field = value; _mask?.PromptChar = value; Put(); } } = '_';
    public MaskFormat TextMaskFormat { get; set; } = MaskFormat.IncludeLiterals;
    public MaskFormat CutCopyMaskFormat { get; set; } = MaskFormat.IncludeLiterals;
    public InsertKeyMode InsertKeyMode { get; set; }
    public bool AllowPromptAsInput { get; set; } = true;
    public bool AsciiOnly { get; set; }
    public bool BeepOnError { get; set; }
    public bool HidePromptOnLeave { get; set; }
    public bool RejectInputOnFirstFailure { get; set; }
    public bool ResetOnPrompt { get; set { field = value; _mask?.ResetOnPrompt = value; } } = true;
    public bool ResetOnSpace { get; set { field = value; _mask?.ResetOnSpace = value; } } = true;
    public bool SkipLiterals { get; set { field = value; _mask?.SkipLiterals = value; } } = true;
    public Type? ValidatingType { get; set; }
    public HorizontalAlignment TextAlign { get; set { field = value; Put(); } }
    public bool MaskFull => _mask?.MaskFull ?? true;
    public bool MaskCompleted => _mask?.MaskCompleted ?? true;
    public event EventHandler? MaskChanged;
    public event MaskInputRejectedEventHandler? MaskInputRejected;

    private char _hides => UseSystemPasswordChar ? '●' : PasswordChar;
    public char PasswordChar { get; set { field = value; _mask?.PasswordChar = _hides; Put(); } }
    public bool UseSystemPasswordChar { get; set { field = value; _mask?.PasswordChar = _hides; Put(); } }

    public override string Text
    {
        get => _mask is { } m ? m.ToString(true, TextMaskFormat is MaskFormat.IncludePrompt or MaskFormat.IncludePromptAndLiterals, TextMaskFormat is MaskFormat.IncludeLiterals or MaskFormat.IncludePromptAndLiterals, 0, m.Length) : base.Text;
        set
        {
            if (_mask is not { } m) { base.Text = value; return; }
            if (!m.Set(value ?? "", out var at, out var hint)) MaskInputRejected?.Invoke(this, new(at, hint));
            Told();
        }
    }
    /// <summary>The text in the pattern has changed.</summary>
    private void Told() { var now = Text; if (base.Text != now) base.Text = now; else Put(); }
    private protected override string Seen { get => _mask?.ToDisplayString() ?? Text; set => Text = value; }
    public override string ToString() => $"{GetType()}, Text: {Text}";

    internal override FrameworkElement Make()
    {
        if (_mask == null && _hides != 0) return NewSecret();
        var b = (W.TextBox)base.Make();
        b.PreviewTextInput += (_, e) =>
        {
            if (_mask == null || ReadOnly || e.Handled) return;
            e.Handled = true;
            foreach (var c in e.Text ?? "") Take(b, c);
        };
        b.PreviewKeyDown += (_, e) =>
        {
            if (_mask is not { } m || ReadOnly || e.Handled || e.Key is not (Key.Back or Key.Delete or Key.Space)) return;
            e.Handled = true;
            if (e.Key == Key.Space) { Take(b, ' '); return; }
            var (from, to) = (b.SelectionStart, b.SelectionStart + b.SelectionLength - 1);
            if (b.SelectionLength == 0) from = to = e.Key == Key.Back ? m.FindEditPositionFrom(from - 1, false) : m.FindEditPositionFrom(from, true);
            if (from < 0 || from == MaskedTextProvider.InvalidIndex || !m.RemoveAt(from, Math.Min(to, m.Length - 1))) return;
            Told();
            b.CaretIndex = from;
        };
        return b;
    }
    private void Take(W.TextBox b, char c)
    {
        if (_mask is not { } m) return;
        if (b.SelectionLength > 0 && m.RemoveAt(b.SelectionStart, Math.Min(b.SelectionStart + b.SelectionLength, m.Length) - 1)) { var at = b.SelectionStart; Told(); b.Select(at, 0); }
        var to = m.FindEditPositionFrom(b.CaretIndex, true);
        var hint = MaskedTextResultHint.UnavailableEditPosition;
        if (to == MaskedTextProvider.InvalidIndex || !(InsertKeyMode == InsertKeyMode.Overwrite ? m.Replace(c, to, out var put, out hint) : m.InsertAt(c, to, out put, out hint)))
        {
            MaskInputRejected?.Invoke(this, new(b.CaretIndex, hint));
            return;
        }
        Told();
        b.CaretIndex = m.FindEditPositionFrom(put + 1, true) is var next && next != MaskedTextProvider.InvalidIndex ? next : put + 1;
    }
    internal override void Put()
    {
        base.Put();
        if (Box is { } b) b.TextAlignment = TextAlign switch { HorizontalAlignment.Right => TextAlignment.Right, HorizontalAlignment.Center => TextAlignment.Center, _ => TextAlignment.Left };
    }
}
