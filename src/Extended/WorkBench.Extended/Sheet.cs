using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>
/// The ground of a panel, with everything in it docked to its sides. In most themes it is a plain place. In others the panels are sheets
/// with round corners that lie apart from each other, and then nothing in them goes over the corners.
/// </summary>
public class Sheet : DockPanel
{
    public static readonly DependencyProperty CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner(typeof(Sheet), new FrameworkPropertyMetadata(new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender, (o, _) => ((Sheet)o).Edge()));
    public static readonly DependencyProperty IsBareProperty = DependencyProperty.Register(nameof(IsBare), typeof(bool), typeof(Sheet), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender, (o, _) => ((Sheet)o).Edge()));
    private static readonly DependencyProperty IsCutProperty = DependencyProperty.RegisterAttached("IsCut", typeof(bool), typeof(Sheet), new PropertyMetadata(false));

    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    /// <summary>It is only a place, for the things in it are sheets themselves.</summary>
    public bool IsBare { get => (bool)GetValue(IsBareProperty); set => SetValue(IsBareProperty, value); }

    /// <summary>The edge and the shadow. They lie over all that is in the sheet.</summary>
    private Relief? _rim;

    public Sheet()
    {
        SetResourceReference(BackgroundProperty, Looks.Key("Sheet"));
        SetResourceReference(CornerRadiusProperty, Looks.Key("RadiusPanel"));
    }

    /// <summary>There is a sheet around this thing.</summary>
    internal static bool Has(DependencyObject? of)
    {
        while (of != null)
        {
            if (of is Sheet { IsBare: false }) return true;
            of = VisualTreeHelper.GetParent(of);
        }
        return false;
    }

    /// <summary>The panel that this thing is in. It may have sheets in it itself.</summary>
    internal static Sheet? Around(DependencyObject? of)
    {
        Sheet? last = null;
        while (of != null)
        {
            last = of as Sheet ?? last;
            of = VisualTreeHelper.GetParent(of);
        }
        return last;
    }

    private double Round => IsBare || Looks.InCells ? 0 : CornerRadius.TopLeft;

    private void Edge()
    {
        if (Round > 0 == (_rim != null)) return;
        if (_rim != null)
        {
            RemoveVisualChild(_rim);
            _rim = null;
        }
        else
        {
            _rim = new Relief { IsHitTestVisible = false, Bevel = 0, Background = null };
            _rim.SetResourceReference(Relief.BorderBrushProperty, Looks.Key("SheetEdge"));
            _rim.SetResourceReference(Relief.CastSizeProperty, Looks.Key("PanelCast"));
            _rim.SetBinding(Relief.CornerRadiusProperty, new System.Windows.Data.Binding(nameof(CornerRadius)) { Source = this });
            AddVisualChild(_rim);
        }
        InvalidateMeasure();
    }

    protected override int VisualChildrenCount => base.VisualChildrenCount + (_rim == null ? 0 : 1);
    protected override Visual GetVisualChild(int index) => _rim != null && index == base.VisualChildrenCount ? _rim : base.GetVisualChild(index);

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        // In another place it has its corners again.
        if (visualRemoved is UIElement gone) Whole(gone);
    }

    private static void Whole(UIElement child)
    {
        if (!(bool)child.GetValue(IsCutProperty)) return;
        child.ClearValue(ClipProperty);
        child.ClearValue(IsCutProperty);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        _rim?.Measure(constraint);
        return base.MeasureOverride(constraint);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = base.ArrangeOverride(arrangeSize);
        _rim?.Arrange(new Rect(size));
        var round = Round;
        foreach (UIElement child in InternalChildren)
        {
            if (child == null) continue;
            if (round > 0)
            {
                // The corners of the sheet, as they are seen from the child.
                var at = VisualTreeHelper.GetOffset(child);
                var cut = new RectangleGeometry(new Rect(-at.X, -at.Y, size.Width, size.Height), round, round);
                cut.Freeze();
                child.Clip = cut;
                child.SetValue(IsCutProperty, true);
            }
            else Whole(child);
        }
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (IsBare) return;
        if (Round <= 0) { base.OnRender(dc); return; }
        if (Background is { } ground) dc.DrawRoundedRectangle(ground, null, new Rect(RenderSize), Round, Round);
    }
}
