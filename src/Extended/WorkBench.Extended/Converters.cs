using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>
/// The space before a row of a tree: one step for each row that it is under. With it the row itself can be as wide
/// as the tree, so that the whole of it shows what is chosen.
/// </summary>
public sealed class TreeIndent : IValueConverter
{
    public double Step { get; set; } = 16;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var depth = -1;
        for (var at = value as DependencyObject; at is not (null or TreeView); at = VisualTreeHelper.GetParent(at))
            if (at is TreeViewItem) depth++;
        return new Thickness(Math.Max(depth, 0) * Step, 0, 0, 0);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// Takes the title of a tab such as "Devices (12)" apart: the name is written as it is, and the number goes into a
/// small badge after it. The parameter tells which part is wanted: none for the name, "count" or "badge".
/// </summary>
public sealed class TabTitle : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var match = value is string text ? Counted.Match(text) : Match.Empty;
        return (parameter as string) switch
        {
            "count" => match.Success ? match.Groups[2].Value : "",
            "badge" => match.Success ? Visibility.Visible : Visibility.Collapsed,
            _ => match.Success ? match.Groups[1].Value : value,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();

    private static readonly Regex Counted = new(@"^(.*\S)\s*\((\d+)\)$", RegexOptions.Singleline);
}
