using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>On which side of a button another one belongs to it, such as the arrow that opens a list of what else can be done.</summary>
public enum Joint { None, Right, Left }

/// <summary>A button of a toolbar: an icon, a word or both. Whether it has an edge while nobody points at it depends on the theme.</summary>
public class ToolButton : Button
{
    static ToolButton() => DefaultStyleKeyProperty.OverrideMetadata(typeof(ToolButton), new FrameworkPropertyMetadata(typeof(ToolButton)));

    // A terminal has no thin lines, so the ground tells where the keyboard is.
    public ToolButton() { if (Looks.InCells) DefaultStyleKey = Looks.Key("ToolButtonInCells"); }

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(ImageSource), typeof(ToolButton), new PropertyMetadata(null));
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(ToolButton), new PropertyMetadata(false));
    public static readonly DependencyProperty HasListProperty = DependencyProperty.Register(nameof(HasList), typeof(bool), typeof(ToolButton), new PropertyMetadata(false));
    public static readonly DependencyProperty SignProperty = DependencyProperty.Register(nameof(Sign), typeof(ImageSource), typeof(ToolButton), new PropertyMetadata(null));
    public static readonly DependencyProperty JoinsProperty = DependencyProperty.Register(nameof(Joins), typeof(Joint), typeof(ToolButton), new PropertyMetadata(Joint.None));

    public ImageSource? Icon { get => (ImageSource?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>What it switches is on: it stays pressed.</summary>
    public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    /// <summary>A small arrow after the word tells that a list opens.</summary>
    public bool HasList { get => (bool)GetValue(HasListProperty); set => SetValue(HasListProperty, value); }
    /// <summary>A small picture after the word of an entry in a list. It tells how it is with that page, such as that something goes on there.</summary>
    public ImageSource? Sign { get => (ImageSource?)GetValue(SignProperty); set => SetValue(SignProperty, value); }
    public Joint Joins { get => (Joint)GetValue(JoinsProperty); set => SetValue(JoinsProperty, value); }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Dress();
    }

    /// <summary>On the title of a window its icons have the colour of the words there. Those of the menu that it opens do not.</summary>
    internal void Dress()
    {
        foreach (var name in new[] { "Picture", "Arrow" })
        {
            if (GetTemplateChild(name) is not Glyph icon) continue;
            if (Band.GetWithin(this) == BandKind.Title) Glyph.SetLook(icon, GlyphLook.OnTop); else Glyph.EndLook(icon, GlyphLook.OnTop);
        }
    }

    // ------------------------------------------------------------ the keyboard

    private UIElement? _before;

    /// <summary>
    /// The mouse only borrows the keyboard for a button of a toolbar. It goes back before the click does anything, so the arrows go on in
    /// the table that the user works in, and a menu or a dialog gives it back to there too. A button on a sheet is a part of that sheet,
    /// and takes the user there from another one. Who comes to a button with the Tab key stays on it.
    /// </summary>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _before = Keyboard.FocusedElement is UIElement before and not Window && before != this && IsBeside(before) ? before : null;
        // The box to write in goes when the table takes the text, and the cell stays.
        if (TableGrid.Around<DataGridCell>(_before) is { IsEditing: true } cell) _before = cell;
        base.OnMouseLeftButtonDown(e);
        if (!IsKeyboardFocused) _before = null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        GiveBack();
    }

    protected override void OnClick()
    {
        GiveBack();
        base.OnClick();
    }

    private bool IsBeside(UIElement other) => PresentationSource.FromVisual(other) == PresentationSource.FromVisual(this) && (Sheet.Around(this) is not { } sheet || sheet.IsAncestorOf(other));

    private void GiveBack()
    {
        var to = _before;
        _before = null;
        if (IsKeyboardFocused && to is { IsVisible: true, IsEnabled: true }) Keyboard.Focus(to);
    }
}

/// <summary>The head of a part of a sidebar that opens and closes.</summary>
public class RailButton : Button
{
    static RailButton() => DefaultStyleKeyProperty.OverrideMetadata(typeof(RailButton), new FrameworkPropertyMetadata(typeof(RailButton)));

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(ImageSource), typeof(RailButton), new PropertyMetadata(null));
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(RailButton), new PropertyMetadata(false));
    public ImageSource? Icon { get => (ImageSource?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>What it opens is seen now.</summary>
    public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
}

/// <summary>The usual button of the theme, with room at its sides and with an icon when it has one.</summary>
// It keeps the style of its parent, so a theme that knows nothing of this library draws it like any other button.
public class PushButton : Button
{
    static PushButton() => PaddingProperty.OverrideMetadata(typeof(PushButton), new FrameworkPropertyMetadata(new Thickness(1), null, static (_, room) =>
        // The themes for a screen say 1 or nothing. Who sets another room, in markup or in a style, gets it.
        (Thickness)room == new Thickness(1) && !Looks.InCells && Looks.Named("ButtonRoom") is Thickness usual ? usual : room));

    public PushButton()
    {
        CoerceValue(PaddingProperty);
        Looks.Keep(this, static b => b.CoerceValue(PaddingProperty));
    }

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(ImageSource), typeof(PushButton), new PropertyMetadata(null, (o, e) =>
    {
        if (e.NewValue == null) o.ClearValue(ContentTemplateProperty); else ((PushButton)o).ContentTemplate = WithIcon;
    }));
    public ImageSource? Icon { get => (ImageSource?)GetValue(IconProperty); set => SetValue(IconProperty, value); }

    private static readonly DataTemplate WithIcon = Make();
    private static DataTemplate Make()
    {
        Binding Of(DependencyProperty what) { return new Binding { Path = new PropertyPath(what), RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(PushButton), 1) }; }
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var icon = new FrameworkElementFactory(typeof(Glyph));
        icon.SetBinding(Glyph.SourceProperty, Of(IconProperty));
        icon.SetValue(WidthProperty, 15.0);
        icon.SetValue(HeightProperty, 15.0);
        // The lines of some fonts are lower than the icon, and the button is as high as one without it all the same.
        icon.SetValue(MarginProperty, new Thickness(0, -2, 5, -2));
        icon.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var text = new FrameworkElementFactory(typeof(ContentPresenter));
        text.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetBinding(ContentPresenter.ContentProperty, new Binding());
        row.AppendChild(icon);
        row.AppendChild(text);
        var made = new DataTemplate { VisualTree = row };
        made.Seal();
        return made;
    }
}
