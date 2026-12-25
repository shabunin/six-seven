using System.Windows;
using System.Windows.Controls;

namespace WorkBench.Extended;

/// <summary>
/// What a row of a tree says beside its name: who is there, or how many things are in it, on a ground of its own. Most rows
/// have nothing to say, so nothing is made for them.
/// </summary>
public sealed class RowNote : Decorator
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(object), typeof(RowNote), new(null, (o, _) => ((RowNote)o).Show()));
    public object? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>A number on a ground, and not plain text in the colour of the accent. A template may give it after the text.</summary>
    public static readonly DependencyProperty IsNumberProperty = DependencyProperty.Register(nameof(IsNumber), typeof(bool), typeof(RowNote), new(false, (o, _) => { var n = (RowNote)o; (n.Child, n._text) = (null, null); n.Show(); }));
    public bool IsNumber { get => (bool)GetValue(IsNumberProperty); set => SetValue(IsNumberProperty, value); }

    private TextBlock? _text;

    /// <summary>On a row that is marked strongly the ground of the number would be too bright.</summary>
    internal void Dress() { if (Child is Border ground) Kept.SetGround(ground, Marked.IsWithin(this) ? "None" : "Track"); }

    private void Show()
    {
        var text = Text?.ToString() ?? "";
        if (text.Length == 0) { (Child, _text) = (null, null); return; }
        if (_text == null)
        {
            _text = new();
            Kept.SetInk(_text, IsNumber ? "TextSoft" : "AccentText");
            if (IsNumber)
            {
                Kept.SetSize(_text, "Caption.Size");
                var ground = new Border { Padding = new(6, 0, 6, 0), Margin = new(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = _text };
                Kept.SetRadius(ground, "RadiusBadge");
                Child = ground;
                Dress();
            }
            else Child = _text;
        }
        _text.Text = text;
    }
}
