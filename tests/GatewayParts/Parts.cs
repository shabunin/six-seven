using System.ComponentModel;
using System.Globalization;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;

[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]
[assembly: XmlnsDefinition("http://gateway.example/parts", "GatewayParts")]
[assembly: XmlnsPrefix("http://gateway.example/parts", "p")]

namespace GatewayParts;

/// <summary>Tells one running copy of the app from another. All its libraries have the same mark, and each copy has one of its own.</summary>
public static class Mark
{
    public static string Of(Type type) => $"copy {AssemblyLoadContext.GetLoadContext(type.Assembly)!.GetHashCode()}";
    public static string Copy { get; } = Of(typeof(Mark));
}

/// <summary>Gives the mark of its own copy, whatever it gets.</summary>
public sealed class MarkConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Mark.Of(GetType());
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>How bright something is: a control with a look of its own.</summary>
public class Level : Control
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Level), new PropertyMetadata(0.0));
    static Level() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Level), new FrameworkPropertyMetadata(typeof(Level)));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
}

/// <summary>A property for elements of others.</summary>
public static class Hint
{
    public static readonly DependencyProperty CopyProperty = DependencyProperty.RegisterAttached("Copy", typeof(string), typeof(Hint), new PropertyMetadata(Mark.Copy));
    public static string GetCopy(DependencyObject e) => (string)e.GetValue(CopyProperty);
    public static void SetCopy(DependencyObject e, string value) => e.SetValue(CopyProperty, value);
}

/// <summary>Something without a look of its own: a template is found by its type.</summary>
public sealed class Thing
{
    public string Copy { get; set; } = Mark.Copy;
    public string Picture => "/GatewayParts;component/Images/lamp.png";
}

/// <summary>A value that is written as text. An attribute names its converter with the name of the library.</summary>
[TypeConverter(typeof(SignConverter))]
public sealed record Sign(string Copy);

public sealed class SignConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
    public override object ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) => new Sign(Mark.Of(GetType()));
}

public class SignText : TextBlock
{
    public static readonly DependencyProperty SignProperty = DependencyProperty.Register(nameof(Sign), typeof(Sign), typeof(SignText),
        new PropertyMetadata(null, static (d, e) => ((SignText)d).Text = ((Sign)e.NewValue).Copy));
    public Sign Sign { get => (Sign)GetValue(SignProperty); set => SetValue(SignProperty, value); }
}
