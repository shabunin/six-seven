using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SixSeven.Scripting;

namespace ScriptStudio;

/// <summary>A name with a letter before it that tells what it is.</summary>
internal sealed class Offer : TextBlock
{
    public Offer(Suggestion s)
    {
        var (letter, colour) = s.Kind switch
        {
            SuggestionKind.Function => ("ƒ", "Call"),
            SuggestionKind.Property => ("•", "Ours"),
            SuggestionKind.Variable => ("x", "Digits"),
            SuggestionKind.Value => ("\"", "String"),
            _ => ("k", "Keyword"),
        };
        Padding = new(0, 1, 0, 1);
        var sign = new Run(letter + "  ") { FontWeight = FontWeights.Bold };
        sign.SetResourceReference(ForegroundProperty, Looks.Key(colour));
        Inlines.Add(sign);
        Inlines.Add(new Run(s.Name));
    }
}

/// <summary>How something is written, and what it is for.</summary>
internal sealed class Explanation : StackPanel
{
    public Explanation(Suggestion s, FrameworkElement at)
    {
        MaxWidth = 420;
        // It lies in a small window of the editor, which knows nothing of our colours.
        Loaded += (_, _) =>
        {
            DependencyObject? up = this;
            while (up != null && up is not System.Windows.Controls.ToolTip) up = VisualTreeHelper.GetParent(up);
            if (up is System.Windows.Controls.ToolTip tip) (tip.Background, tip.Foreground, tip.BorderBrush, tip.Padding) = (Theme.Brush(at, "Tip"), Theme.Brush(at, "Text"), Theme.Brush(at, "PopupEdge"), new(8, 6, 8, 6));
        };
        if (s.Signature.Length > 0) Children.Add(new TextBlock { Text = s.Signature, TextWrapping = TextWrapping.Wrap, FontFamily = (FontFamily)Looks.Of(at, "CodeFont")!, FontSize = (double)Looks.Of(at, "CodeText.Size")!, Foreground = Theme.Brush(at, "Call") });
        if (s.Text.Length > 0) Children.Add(new TextBlock { Text = s.Text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 0) });
    }
}
