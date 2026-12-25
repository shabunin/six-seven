using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace WorkBench.Extended;

/// <summary>
/// Colours and sizes of the theme by their names, for what there are very many of, such as the rows of a tree:
/// e:Kept.Ground="Soft" is what Background="{e:Theme Soft}" is elsewhere. They are set once and after each change of the
/// looks, and are not looked up again whenever a row comes or goes.
/// </summary>
public static class Kept
{
    private static readonly List<(DependencyProperty Name, DependencyProperty What)> All = new();
    private static readonly DependencyProperty IsKeptProperty = DependencyProperty.RegisterAttached("IsKept", typeof(bool), typeof(Kept), new PropertyMetadata(false));

    public static readonly DependencyProperty GroundProperty = Make("Ground", Panel.BackgroundProperty);
    /// <summary>The colour of its frame.</summary>
    public static readonly DependencyProperty RimProperty = Make("Rim", Border.BorderBrushProperty);
    public static readonly DependencyProperty InkProperty = Make("Ink", TextElement.ForegroundProperty);
    public static readonly DependencyProperty SizeProperty = Make("Size", TextElement.FontSizeProperty);
    public static readonly DependencyProperty RadiusProperty = Make("Radius", Border.CornerRadiusProperty);
    /// <summary>The least height.</summary>
    public static readonly DependencyProperty HeightProperty = Make("Height", FrameworkElement.MinHeightProperty);
    /// <summary>The room around it.</summary>
    public static readonly DependencyProperty RoomProperty = Make("Room", FrameworkElement.MarginProperty);

    public static string? GetGround(DependencyObject of) => (string?)of.GetValue(GroundProperty);
    public static void SetGround(DependencyObject of, string? name) => of.SetValue(GroundProperty, name);
    public static string? GetRim(DependencyObject of) => (string?)of.GetValue(RimProperty);
    public static void SetRim(DependencyObject of, string? name) => of.SetValue(RimProperty, name);
    public static string? GetInk(DependencyObject of) => (string?)of.GetValue(InkProperty);
    public static void SetInk(DependencyObject of, string? name) => of.SetValue(InkProperty, name);
    public static string? GetSize(DependencyObject of) => (string?)of.GetValue(SizeProperty);
    public static void SetSize(DependencyObject of, string? name) => of.SetValue(SizeProperty, name);
    public static string? GetRadius(DependencyObject of) => (string?)of.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject of, string? name) => of.SetValue(RadiusProperty, name);
    public static string? GetHeight(DependencyObject of) => (string?)of.GetValue(HeightProperty);
    public static void SetHeight(DependencyObject of, string? name) => of.SetValue(HeightProperty, name);
    public static string? GetRoom(DependencyObject of) => (string?)of.GetValue(RoomProperty);
    public static void SetRoom(DependencyObject of, string? name) => of.SetValue(RoomProperty, name);

    private static DependencyProperty Make(string name, DependencyProperty what)
    {
        var made = DependencyProperty.RegisterAttached(name, typeof(string), typeof(Kept), new PropertyMetadata(null, (o, e) =>
        {
            if (o is FrameworkElement who && !(bool)o.GetValue(IsKeptProperty))
            {
                o.SetValue(IsKeptProperty, true);
                Looks.Keep(who, Dress);
            }
            Put(o, what, (string?)e.NewValue);
        }));
        All.Add((made, what));
        return made;
    }

    private static void Dress(FrameworkElement who)
    {
        foreach (var (name, what) in All)
            if (who.GetValue(name) is string wanted) Put(who, what, wanted);
    }

    /// <summary>The row that it is in is marked now, or no longer.</summary>
    internal static void Reink(FrameworkElement who)
    {
        if (who.GetValue(InkProperty) is string wanted) Put(who, TextElement.ForegroundProperty, wanted);
    }

    private static void Put(DependencyObject to, DependencyProperty what, string? name)
    {
        if (name != null && what == TextElement.ForegroundProperty && Marked.IsWithin(to)) name = "OnMark";
        if (name != null && Looks.Named(name) is { } value) to.SetValue(what, value); else to.ClearValue(what);
    }
}
