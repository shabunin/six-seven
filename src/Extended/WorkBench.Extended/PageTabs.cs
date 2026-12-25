using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkBench.Extended;

/// <summary>
/// Pages with their tabs in one row. A second row would move the page away under the mouse when a page comes or goes, so arrows
/// appear where the row is wider than its place.
/// </summary>
[TemplatePart(Name = "PART_Strip", Type = typeof(ScrollViewer))]
[TemplatePart(Name = "PART_Back", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_On", Type = typeof(ButtonBase))]
public class PageTabs : TabControl
{
    /// <summary>How far one turn of the wheel or one press of an arrow goes.</summary>
    private const double Step = 144;
    private ScrollViewer? _strip;
    private ButtonBase? _back, _on;

    static PageTabs() => DefaultStyleKeyProperty.OverrideMetadata(typeof(PageTabs), new FrameworkPropertyMetadata(typeof(PageTabs)));

    public static readonly DependencyProperty ToolsProperty = DependencyProperty.Register(nameof(Tools), typeof(object), typeof(PageTabs), new PropertyMetadata(null, (o, e) =>
    {
        // It belongs to the pages, so names, resources and the data are found through them.
        var pages = (PageTabs)o;
        if (e.OldValue != null) pages.RemoveLogicalChild(e.OldValue);
        if (e.NewValue != null) pages.AddLogicalChild(e.NewValue);
    }));
    /// <summary>What stands at the end of the row of tabs, such as a search in the page that is seen.</summary>
    public object? Tools { get => GetValue(ToolsProperty); set => SetValue(ToolsProperty, value); }

    protected override IEnumerator LogicalChildren
    {
        get
        {
            for (var all = base.LogicalChildren; all != null && all.MoveNext();) yield return all.Current;
            if (Tools != null) yield return Tools;
        }
    }

    protected override DependencyObject GetContainerForItemOverride() => new PageTab();

    private static readonly DependencyPropertyKey HasTabsKey = DependencyProperty.RegisterReadOnly(nameof(HasTabs), typeof(bool), typeof(PageTabs), new PropertyMetadata(true));
    public static readonly DependencyProperty HasTabsProperty = HasTabsKey.DependencyProperty;
    /// <summary>A tab can be seen. When all of them are hidden, their row takes no room.</summary>
    public bool HasTabs => (bool)GetValue(HasTabsProperty);

    internal void CountTabs()
    {
        var any = false;
        foreach (var item in Items) any |= (item as TabItem ?? ItemContainerGenerator.ContainerFromItem(item) as TabItem) is not { Visibility: not Visibility.Visible };
        SetValue(HasTabsKey, any);
    }

    protected override void OnItemsChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(e);
        CountTabs();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_strip != null) { _strip.ScrollChanged -= Scrolled; _strip.PreviewMouseWheel -= Turned; }
        if (_back != null) _back.Click -= GoBack;
        if (_on != null) _on.Click -= GoOn;
        (_strip, _back, _on) = (GetTemplateChild("PART_Strip") as ScrollViewer, GetTemplateChild("PART_Back") as ButtonBase, GetTemplateChild("PART_On") as ButtonBase);
        if (_strip != null) { _strip.ScrollChanged += Scrolled; _strip.PreviewMouseWheel += Turned; }
        if (_back != null) _back.Click += GoBack;
        if (_on != null) _on.Click += GoOn;
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        // The choice of a list within a page comes by here too.
        if (e.OriginalSource == this) ShowTab();
    }

    /// <summary>Brings the tab of the page that is seen into sight.</summary>
    public void ShowTab() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => (SelectedItem as TabItem ?? ItemContainerGenerator.ContainerFromItem(SelectedItem) as TabItem)?.BringIntoView()));

    private void GoBack(object sender, RoutedEventArgs e) => Move(-Step);
    private void GoOn(object sender, RoutedEventArgs e) => Move(Step);
    private void Move(double by) => _strip!.ScrollToHorizontalOffset(_strip.HorizontalOffset + by);

    private void Turned(object sender, MouseWheelEventArgs e)
    {
        if (_strip!.ScrollableWidth <= 0) return;
        Move(-Math.Sign(e.Delta) * Step);
        e.Handled = true;
    }

    /// <summary>Shows the arrows on the sides where tabs are out of sight.</summary>
    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_back != null) _back.Visibility = _strip!.HorizontalOffset > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        if (_on != null) _on.Visibility = _strip!.HorizontalOffset < _strip.ScrollableWidth - 0.5 ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>A page with its tab: an icon, a name, and a number in a badge when the name ends with one, as in "Devices (12)".</summary>
public class PageTab : TabItem
{
    static PageTab()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PageTab), new FrameworkPropertyMetadata(typeof(PageTab)));
        VisibilityProperty.OverrideMetadata(typeof(PageTab), new FrameworkPropertyMetadata(Visibility.Visible, (o, _) => (ItemsControl.ItemsControlFromItemContainer(o) as PageTabs)?.CountTabs()));
    }

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(ImageSource), typeof(PageTab), new PropertyMetadata(null));
    public static readonly DependencyProperty HeaderInkProperty = DependencyProperty.Register(nameof(HeaderInk), typeof(Brush), typeof(PageTab), new PropertyMetadata(SystemColors.ControlTextBrush));
    public static readonly DependencyProperty HeaderWeightProperty = DependencyProperty.Register(nameof(HeaderWeight), typeof(FontWeight), typeof(PageTab), new PropertyMetadata(FontWeights.Normal));
    public ImageSource? Icon { get => (ImageSource?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>
    /// The colour and the weight of the name. They are for the name alone. Foreground and FontWeight of a tab go down to its page too, as
    /// always in WPF, and all tables would be bold while the tab is.
    /// </summary>
    public Brush HeaderInk { get => (Brush)GetValue(HeaderInkProperty); set => SetValue(HeaderInkProperty, value); }
    public FontWeight HeaderWeight { get => (FontWeight)GetValue(HeaderWeightProperty); set => SetValue(HeaderWeightProperty, value); }

    /// <summary>An element as the name gets its letters from the tab, as the page does, and not from the template. So it is told.</summary>
    protected override void OnHeaderChanged(object oldHeader, object newHeader)
    {
        base.OnHeaderChanged(oldHeader, newHeader);
        if (newHeader is not FrameworkElement name) return;
        void Follow(DependencyProperty what, DependencyProperty from)
        {
            if (name.ReadLocalValue(what) == DependencyProperty.UnsetValue) name.SetBinding(what, new Binding { Path = new PropertyPath(from), Source = this });
        }
        Follow(TextElement.ForegroundProperty, HeaderInkProperty);
        Follow(TextElement.FontWeightProperty, HeaderWeightProperty);
    }
}
