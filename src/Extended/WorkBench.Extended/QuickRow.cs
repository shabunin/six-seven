using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>A row of a <see cref="QuickMenu"/>: a line, or the heading of a group. There may be many of them, and the line is made only when it is seen.</summary>
internal sealed class QuickRow
{
    private readonly int _thing;
    private QuickLine? _line;

    /// <param name="all">How many lines the group has, when not all of them are here.</param>
    public QuickRow(QuickGroup? group, string head, int all) => (Group, Head, All) = (group, head, all);
    public QuickRow(QuickGroup group, int thing, QuickLine? made, Typed? typed) => (Group, Head, _thing, _line, Typed, IsText) = (group, "", thing, made, typed, made?.IsText ?? group.IsText(thing));

    public QuickGroup? Group { get; }
    public string Head { get; }
    public int All { get; }
    public Typed? Typed { get; }
    public bool IsHead => Head.Length > 0;
    /// <summary>It is there to be read, and for nothing else.</summary>
    public bool IsText { get; }
    /// <summary>A heading can be chosen too when it leads to more lines.</summary>
    public bool CanChoose => IsHead ? All > 0 : !IsText;
    /// <summary>Other lines have an icon, so this one leaves the room for it when it has none.</summary>
    public bool HasIcons { get; set; }
    public bool IsFirst { get; set; }
    /// <summary>It is the one that holds now.</summary>
    public bool IsNow => !IsHead && Group!.Now == _thing;
    public QuickLine? Line => IsHead ? null : _line ??= Group!.LineOf(_thing);

    /// <summary>It stands for the same as another one, which was made before the things have changed.</summary>
    public bool IsSame(QuickRow other) => Head == other.Head && Group?.Name == other.Group?.Name && Name == other.Name;
    private string? Name => IsHead ? null : Group!.Made != null ? _line!.Name : Group.Things[_thing].Name;
}

/// <summary>Shows a row. The parts are made in code, for most lines have few of them, and the found letters are pieces of text of their own.</summary>
internal sealed class QuickRowView : Decorator
{
    private FrameworkElement? _sign;

    public QuickRowView() => DataContextChanged += (_, _) =>
    {
        _sign = null;
        Child = Row is not { } row ? null : row.Line is { } line ? Made(line, row.Typed, row.HasIcons) : HeadOf(row);
    };

    public QuickRow? Row => DataContext as QuickRow;

    internal static QuickRowView? In(DependencyObject of)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
        {
            var child = VisualTreeHelper.GetChild(of, i);
            if ((child as QuickRowView ?? In(child)) is { } found) return found;
        }
        return null;
    }

    /// <summary>The mouse is on the sign at the end, or behind it.</summary>
    internal bool IsOnSign(MouseEventArgs e) => _sign != null && e.GetPosition(_sign).X >= -6;

    private static TextBlock Text(string ink, string size) => Text(ink, t => t.SetResourceReference(TextBlock.FontSizeProperty, Looks.Key(size)));
    private static TextBlock Text(string ink, Action<TextBlock> size)
    {
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, Looks.Key(ink));
        size(text);
        return text;
    }

    private static void Put(DockPanel to, UIElement what, Dock side) { DockPanel.SetDock(what, side); to.Children.Add(what); }
    private static Glyph Sign(double size, Thickness room) => new() { Source = Icons.ChevronRight, Width = size, Height = size, Margin = room, VerticalAlignment = VerticalAlignment.Center };

    private UIElement HeadOf(QuickRow row)
    {
        // In a terminal a free row stands above each heading but the first.
        var all = new DockPanel { Margin = Looks.InCells ? new(0, row.IsFirst ? 0 : 16, 0, 0) : new(0, 5, 0, -1) };
        if (row.All > 0)
        {
            Put(all, Sign(9, new(4, 1, 0, 0)), Dock.Right);
            var more = Text("AccentText", "Caption.Size");
            more.Text = "All " + row.All.ToString("N0", CultureInfo.CurrentCulture);
            Put(all, more, Dock.Right);
        }
        var name = Text("Dim", "Caption.Size");
        (name.Text, name.FontWeight) = (row.Head, FontWeights.SemiBold);
        all.Children.Add(name);
        return all;
    }

    private UIElement Made(QuickLine line, Typed? typed, bool hasIcons)
    {
        var row = new DockPanel();
        // Of what cannot be done the name is pale. Why it cannot be done is there to be read.
        var isOff = line.Off != null;
        var details = line.Off ?? line.Details;
        var marks = typed?.Marks(line.Name, details);
        if (hasIcons || line.Icon != null) Put(row, new Glyph { Source = line.Icon, Width = 16, Height = 16, Margin = new(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = isOff ? 0.4 : 1 }, Dock.Left);
        if (line.IsText)
        {
            var told = Text("Text", t => SizeExtension.Set(t, TextBlock.FontSizeProperty, 13));
            (told.Text, told.TextWrapping, told.TextTrimming) = (line.Name, TextWrapping.Wrap, TextTrimming.None);
            row.Children.Add(told);
            return row;
        }
        // Where nothing comes after a line its end stays free, so the notes of all lines end at one place.
        _sign = Sign(11, new(8, 0, 0, 0));
        if (line.Next == null || isOff) _sign.Visibility = Visibility.Hidden;
        Put(row, _sign, Dock.Right);
        if (_sign.Visibility == Visibility.Hidden) _sign = null;
        if (!string.IsNullOrEmpty(line.Note))
        {
            var note = Text(isOff ? "Off" : "Dim", "Caption.Size");
            (note.Text, note.Margin, note.IsEnabled) = (line.Note, new(12, 0, 0, 0), !isOff);
            Put(row, note, Dock.Right);
        }
        var name = Text(isOff ? "Off" : "Text", t => SizeExtension.Set(t, TextBlock.FontSizeProperty, 13));
        name.IsEnabled = !isOff;
        Write(name, line.Name, marks?[0]);
        Put(row, name, Dock.Left);
        if (string.IsNullOrEmpty(details)) return row;
        var more = Text("Dim", "Body.Size");
        more.Margin = new(10, 1, 0, 0);
        Write(more, details!, marks?[1]);
        row.Children.Add(more);
        return row;
    }

    /// <summary>Text with its found letters in bold.</summary>
    private static void Write(TextBlock to, string text, IReadOnlyList<(int From, int Length)>? marks)
    {
        if (marks == null || marks.Count == 0) { to.Text = text; return; }
        // The places are those of the letters with their accents.
        text = Words.Whole(text);
        var at = 0;
        foreach (var (from, length) in marks)
        {
            if (from > at) to.Inlines.Add(new Run(text.Substring(at, from - at)));
            to.Inlines.Add(new Run(text.Substring(from, length)) { FontWeight = FontWeights.Bold });
            at = from + length;
        }
        if (at < text.Length) to.Inlines.Add(new Run(text.Substring(at)));
    }
}
