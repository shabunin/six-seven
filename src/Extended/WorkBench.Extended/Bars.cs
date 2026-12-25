using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>What a bar is for. The theme has a ground, a line and a colour of text for each.</summary>
public enum BandKind
{
    /// <summary>The toolbar of a window.</summary>
    Bar,
    /// <summary>The bar with the title, at the top of a window.</summary>
    Top,
    /// <summary>The bar with the menus.</summary>
    Menu,
    /// <summary>The toolbar within a panel.</summary>
    Tools,
    /// <summary>The head of a panel, with its name. The buttons in it have no edges of their own.</summary>
    Head,
    /// <summary>A row of fields below a toolbar, or a heading within a page.</summary>
    Strap,
    /// <summary>The bar at the bottom of a window.</summary>
    Status,
    /// <summary>The head of a panel that has a window of its own: it is the title of that window too, and has the colours of one.</summary>
    Title
}

/// <summary>A bar that goes from one side to the other, with a line where it ends.</summary>
public class Band : Relief
{
    static Band() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Band), new FrameworkPropertyMetadata(typeof(Band)));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(BandKind), typeof(Band), new PropertyMetadata(BandKind.Bar, (o, _) => ((Band)o).Dress()));
    public BandKind Kind { get => (BandKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    internal static readonly DependencyPropertyKey WithinKey = DependencyProperty.RegisterAttachedReadOnly("Within", typeof(BandKind), typeof(Band),
        new FrameworkPropertyMetadata(BandKind.Bar, FrameworkPropertyMetadataOptions.Inherits, (o, _) => (o as ToolButton)?.Dress()));
    public static readonly DependencyProperty WithinProperty = WithinKey.DependencyProperty;
    /// <summary>
    /// Tells what stands in the head of a panel or in the title of a window that it does: the buttons have other colours there. Resources
    /// of the band would do it too, but WPF gives them to the menu and the tip of a button as well, and nobody could read those.
    /// </summary>
    public static BandKind GetWithin(DependencyObject of) => (BandKind)of.GetValue(WithinProperty);

    private void Dress()
    {
        if (Kind is BandKind.Head or BandKind.Title && !Looks.InCells) SetValue(WithinKey, Kind); else ClearValue(WithinKey);
    }
}

/// <summary>What the user drags to give two parts of a window other sizes. It takes a column of a grid for itself, or a row when it lies across.</summary>
public class Splitter : GridSplitter
{
    static Splitter() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Splitter), new FrameworkPropertyMetadata(typeof(Splitter)));

    public Splitter()
    {
        if (Looks.InCells) { DefaultStyleKey = typeof(GridSplitter); return; }
        Loaded += (_, _) => SetValue(IsWithinKey, Sheet.Has(this));
    }

    public static readonly DependencyProperty IsAcrossProperty = DependencyProperty.Register(nameof(IsAcross), typeof(bool), typeof(Splitter), new PropertyMetadata(false));
    /// <summary>It lies between something above it and something below.</summary>
    public bool IsAcross { get => (bool)GetValue(IsAcrossProperty); set => SetValue(IsAcrossProperty, value); }

    private static readonly DependencyPropertyKey IsWithinKey = DependencyProperty.RegisterReadOnly(nameof(IsWithin), typeof(bool), typeof(Splitter), new PropertyMetadata(false));
    public static readonly DependencyProperty IsWithinProperty = IsWithinKey.DependencyProperty;
    /// <summary>It divides one sheet, and does not lie between two of them. So a theme with room between its sheets shows a line here.</summary>
    public bool IsWithin => (bool)GetValue(IsWithinProperty);
}

/// <summary>
/// The ground of a small window that opens over the page, such as a list or a question. It is the child of a Popup with
/// AllowsTransparency, and keeps the room around it that the shadow of the theme needs.
/// </summary>
public class Flyout : Relief
{
    static Flyout() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Flyout), new FrameworkPropertyMetadata(typeof(Flyout)));

    // What opens from the head of a panel has a ground of its own.
    public Flyout() => SetValue(Band.WithinKey, BandKind.Bar);
}

/// <summary>A small thing with a name that can be taken away or moved, such as an address that something is linked to.</summary>
public class Chip : Relief
{
    static Chip() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Chip), new FrameworkPropertyMetadata(typeof(Chip)));

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(Chip), new PropertyMetadata(false));
    public static readonly DependencyProperty IsFirstProperty = DependencyProperty.Register(nameof(IsFirst), typeof(bool), typeof(Chip), new PropertyMetadata(false));
    /// <summary>It is chosen, or in the hand.</summary>
    public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    /// <summary>It is the one of several that counts more.</summary>
    public bool IsFirst { get => (bool)GetValue(IsFirstProperty); set => SetValue(IsFirstProperty, value); }
}
