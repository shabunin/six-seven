using System.Collections;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

[assembly: XmlnsDefinition("http://schemas.microsoft.com/winfx/2006/xaml/presentation", "System.Windows.Forms.Integration")]

namespace System.Windows.Forms.Integration;

using Documents = System.Windows.Documents;
using W = System.Windows.Controls;

public class ChildChangedEventArgs(object? previousChild) : EventArgs { public object? PreviousChild => previousChild; }

public class IntegrationExceptionEventArgs(bool throwException, Exception exception) : EventArgs
{
    public Exception Exception => exception;
    public bool ThrowException { get; set; } = throwException;
}
public class LayoutExceptionEventArgs(Exception exception) : IntegrationExceptionEventArgs(true, exception);
public class PropertyMappingExceptionEventArgs(Exception exception, string propertyName, object? propertyValue) : IntegrationExceptionEventArgs(true, exception)
{
    public string PropertyName => propertyName;
    public object? PropertyValue => propertyValue;
}

public delegate void PropertyTranslator(object host, string propertyName, object value);

/// <summary>Who hears of a property of the host, to tell the one that is in it.</summary>
public class PropertyMap(object? source)
{
    private readonly Dictionary<string, PropertyTranslator?> _all = [];
    private readonly Dictionary<string, PropertyTranslator> _usual = [];
    public PropertyMap() : this(null) { }
    protected object? SourceObject => source;
    internal void Usually(string name, PropertyTranslator how) => _usual[name] = _all.TryAdd(name, how) ? how : how;

    public PropertyTranslator? this[string propertyName] { get => _all.GetValueOrDefault(propertyName); set => _all[propertyName] = value; }
    public ICollection Keys => _all.Keys;
    public ICollection Values => _all.Values;
    public event EventHandler<PropertyMappingExceptionEventArgs>? PropertyMappingError;
    public void Add(string propertyName, PropertyTranslator translator) { if (Contains(propertyName)) throw new ArgumentException($"There is one for {propertyName} already.", nameof(propertyName)); _all[propertyName] = translator; }
    public bool Contains(string propertyName) => _all.ContainsKey(propertyName);
    public void Remove(string propertyName) => _all.Remove(propertyName);
    public void Clear() => _all.Clear();
    public void Reset(string propertyName) { if (_usual.TryGetValue(propertyName, out var t)) { _all[propertyName] = t; Apply(propertyName); } else Remove(propertyName); }
    public void ResetAll() { _all.Clear(); foreach (var (name, _) in _usual) Reset(name); }
    public void ApplyAll() { foreach (var name in _all.Keys.ToArray()) Apply(name); }
    public void Apply(string propertyName)
    {
        if (source == null || !_all.TryGetValue(propertyName, out var t) || t == null) return;
        var value = TypeDescriptor.GetProperties(source)[propertyName]?.GetValue(source);
        try { t(source, propertyName, value!); }
        catch (Exception e)
        {
            var args = new PropertyMappingExceptionEventArgs(e, propertyName, value);
            PropertyMappingError?.Invoke(source, args);
            if (args.ThrowException) throw;
        }
    }
}

/// <summary>
/// A control of Windows Forms in a page of WPF. There it has a window of its own; here it is made of elements of WPF itself,
/// and simply lies in the page like everything else.
/// </summary>
[ContentProperty(nameof(Child))]
public class WindowsFormsHost : FrameworkElement, IDisposable
{
    public static readonly DependencyProperty BackgroundProperty = W.Control.BackgroundProperty.AddOwner(typeof(WindowsFormsHost), Told());
    public static readonly DependencyProperty ForegroundProperty = Documents.TextElement.ForegroundProperty.AddOwner(typeof(WindowsFormsHost), Told());
    public static readonly DependencyProperty FontFamilyProperty = Documents.TextElement.FontFamilyProperty.AddOwner(typeof(WindowsFormsHost), Told());
    public static readonly DependencyProperty FontSizeProperty = Documents.TextElement.FontSizeProperty.AddOwner(typeof(WindowsFormsHost), Told());
    public static readonly DependencyProperty FontStyleProperty = Documents.TextElement.FontStyleProperty.AddOwner(typeof(WindowsFormsHost), Told());
    public static readonly DependencyProperty FontWeightProperty = Documents.TextElement.FontWeightProperty.AddOwner(typeof(WindowsFormsHost), Told());
    public static readonly DependencyProperty PaddingProperty = W.Control.PaddingProperty.AddOwner(typeof(WindowsFormsHost), Told());
    public static readonly DependencyProperty TabIndexProperty = W.Control.TabIndexProperty.AddOwner(typeof(WindowsFormsHost), Told());
    private static FrameworkPropertyMetadata Told() => new((o, e) => ((WindowsFormsHost)o).PropertyMap.Apply(e.Property.Name));

    private Place? _place;

    public WindowsFormsHost()
    {
        PropertyMap = new(this);
        PropertyMap.Usually(nameof(Background), (_, _, v) => { if (Child != null && v is SolidColorBrush { Color: var c }) Child.BackColor = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B); });
        PropertyMap.Usually(nameof(Foreground), (_, _, v) => { if (Child != null && v is SolidColorBrush { Color: var c } && ReadLocalValue(ForegroundProperty) != DependencyProperty.UnsetValue) Child.ForeColor = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B); });
        PropertyMap.Usually(nameof(Padding), (_, _, v) => { if (Child != null && v is Thickness t && t != default) Child.Padding = new((int)t.Left, (int)t.Top, (int)t.Right, (int)t.Bottom); });
        // The font comes to it by itself: it lies in the same tree.
    }

    public PropertyMap PropertyMap { get; }
    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush? Foreground { get => (Brush?)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty)!; set => SetValue(FontFamilyProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty)!; set => SetValue(FontSizeProperty, value); }
    public FontStyle FontStyle { get => (FontStyle)GetValue(FontStyleProperty)!; set => SetValue(FontStyleProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty)!; set => SetValue(FontWeightProperty, value); }
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty)!; set => SetValue(PaddingProperty, value); }
    public int TabIndex { get => (int)GetValue(TabIndexProperty)!; set => SetValue(TabIndexProperty, value); }
    public IntPtr Handle => Child?.Handle ?? IntPtr.Zero;

    public event EventHandler<ChildChangedEventArgs>? ChildChanged;
#pragma warning disable CS0067 // Their layout is ours, and does not fail by itself.
    public event EventHandler<LayoutExceptionEventArgs>? LayoutError;
#pragma warning restore CS0067

    public Control? Child
    {
        get;
        set
        {
            if (field == value) return;
            if (value is Form form)
            {
                if (form.TopLevel) throw new ArgumentException("The child control cannot be a top-level form.", nameof(value));
                form.ControlBox = false;
            }
            var was = field;
            if (_place != null) { RemoveVisualChild(_place); RemoveLogicalChild(_place); _place.Child = null; _place = null; }
            field = value;
            if (value != null) { _place = new(value); AddLogicalChild(_place); AddVisualChild(_place); value.Visible = true; }
            PropertyMap.ApplyAll();
            InvalidateMeasure();
            ChildChanged?.Invoke(this, new(was));
        }
    }

    protected override int VisualChildrenCount => _place == null ? 0 : 1;
    protected override Visual GetVisualChild(int index) => _place ?? throw new ArgumentOutOfRangeException(nameof(index));
    protected override IEnumerator LogicalChildren => _place == null ? Array.Empty<object>().GetEnumerator() : new[] { _place }.GetEnumerator();
    protected override Size MeasureOverride(Size constraint) { if (_place == null) return default; _place.Measure(constraint); return _place.DesiredSize; }
    protected override Size ArrangeOverride(Size finalSize) { _place?.Arrange(new(finalSize)); return finalSize; }

    public virtual bool TabInto(TraversalRequest request) => _place?.MoveFocus(request) == true;
    public static void EnableWindowsFormsInterop() { }
    public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
    protected virtual void Dispose(bool disposing) { if (disposing) Child?.Dispose(); }
}

/// <summary>Something of WPF among controls of Windows Forms.</summary>
[ContentProperty(nameof(Child))]
public class ElementHost : Control
{
    private W.Grid? _container;
    public ElementHost() => PropertyMap = new(this);
    protected override System.Drawing.Size DefaultSize => new(200, 100);
    public PropertyMap PropertyMap { get; }
    public bool BackColorTransparent { get; set; }
    public override bool Focused => ContainsFocus;
    public W.Panel HostContainer => _container ??= new W.Grid();
    public event EventHandler<ChildChangedEventArgs>? ChildChanged;
    public UIElement? Child
    {
        get;
        set
        {
            if (field == value) return;
            var was = field;
            HostContainer.Children.Clear();
            field = value;
            if (value != null) HostContainer.Children.Add(value);
            if (AutoSize) Parent?.PerformLayout();
            ChildChanged?.Invoke(this, new(was));
        }
    }
    internal override FrameworkElement Make() => (FrameworkElement)HostContainer;
    public static void EnableModelessKeyboardInterop(Window window) { }
}
