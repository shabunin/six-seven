using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>
/// People of a session, each as one or two letters on a colour of their own. The colour is the same in all windows, wherever
/// somebody is shown. Most rows have nobody, so nothing is made for them.
/// </summary>
public sealed class PeopleMarks : Decorator
{
    // White letters can be read on all of them, and all of them are seen on a light ground and on a dark one.
    private static readonly SolidColorBrush[] Colours = [.. new[] { 0x2172CE, 0xBB530E, 0x1F824A, 0x8C58C7, 0x0F7D8A, 0xCF307A, 0x81720E, 0xCF3D32 }.Select(c => Frozen(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)))];
    /// <summary>It parts a mark from a row that is marked in the same colour.</summary>
    private static readonly SolidColorBrush Ring = Frozen(Color.FromArgb(110, 255, 255, 255));

    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static readonly DependencyProperty PeopleProperty = DependencyProperty.Register(nameof(People), typeof(IReadOnlyList<Person>), typeof(PeopleMarks), new(null, (o, _) => ((PeopleMarks)o).Show()));
    public IReadOnlyList<Person>? People { get => (IReadOnlyList<Person>?)GetValue(PeopleProperty); set => SetValue(PeopleProperty, value); }

    /// <summary>The colour of somebody, by their number in the session.</summary>
    internal static SolidColorBrush ColourOf(int number) => Colours[Math.Max(number - 1, 0) % Colours.Length];

    /// <summary>
    /// One letter for one word, and that of the first and the last one for more: B, B2, DM. An agent has one letter, its number, and
    /// that of its owner: "Claude Code (Anna)" is CA, "Claude Code 2 (Anna)" is C2A, and "Claude Code (no owner)" is C.
    /// </summary>
    internal static string LettersOf(string name)
    {
        static string[] Words(string text) => text.Split([' ', '.', '-', '_', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        static string First(string word) => StringInfo.GetNextTextElement(word).ToUpper(CultureInfo.CurrentCulture);
        var end = name.EndsWith(')') ? name.LastIndexOf(" (", StringComparison.Ordinal) : -1;
        if (end > 0 && Words(name[..end]) is { Length: > 0 } its && Words(name[end..]) is { Length: > 0 } owner)
            return First(its[0]) + (its.Length > 1 && its[^1].All(char.IsAsciiDigit) ? its[^1] : "") + (name.EndsWith($" ({Person.NoOwner})", StringComparison.Ordinal) ? "" : First(owner[0]));
        var words = Words(name);
        return words.Length switch { 0 => "?", 1 => First(words[0]), _ => First(words[0]) + First(words[^1]) };
    }

    /// <summary>Who they are, for a tip and for those who cannot see the colours.</summary>
    internal static string Tell(IReadOnlyList<Person> people) => $"{string.Join(", ", people.Select(p => p.Away == null ? p.Name : $"{p.Name} (away)"))} {(people.Count == 1 ? "is" : "are")} here";

    private void Show()
    {
        if (People is not { Count: > 0 } all) { Child = null; return; }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var p in all) row.Children.Add(Mark(p));
        Child = row;
    }

    private static Border Mark(Person p)
    {
        var letters = new TextBlock { Text = LettersOf(p.Name), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var mark = new Border { Child = letters, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(mark, p.Name);
        // Whoever is away has only a frame.
        if (p.Away == null) (mark.Background, letters.Foreground) = (ColourOf(p.Number), Brushes.White); else letters.Ink = Palette.TextSoft;
        if (Looks.InCells) { mark.Margin = new(0, 0, 8, 0); return mark; }
        (mark.MinWidth, mark.Height, mark.Padding, mark.Margin, mark.BorderThickness) = (Looks.Grow(16), Looks.Grow(16), new(3, 0, 3, 0), new(0, 0, 4, 0), new(1));
        mark.BorderBrush = p.Away == null ? Ring : ColourOf(p.Number);
        mark.SetResourceReference(Border.CornerRadiusProperty, Letters.Badge);
        letters.FontWeight = FontWeights.SemiBold;
        letters.FontSize = Looks.Grow(10);
        return mark;
    }
}
