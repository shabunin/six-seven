using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;

namespace WorkBench.Extended;

/// <summary>A width or a height that grows with the text: Width="{e:Size 90}" is 90 with text of the normal size.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class SizeExtension(double size) : MarkupExtension
{
    private static readonly Growing Now = new();
    private static readonly Times Factor = new();

    /// <summary>All sizes that are seen follow.</summary>
    internal static void Told() => Now.Tell();

    /// <summary>The same for code: the size of something that stays open while the text gets another size.</summary>
    public static void Set(DependencyObject of, DependencyProperty what, double size) => BindingOperations.SetBinding(of, what, By(size));

    private static Binding By(double size) => new(nameof(Growing.Scale)) { Source = Now, Converter = Factor, ConverterParameter = size, Mode = BindingMode.OneWay };

    public override object ProvideValue(IServiceProvider services)
    {
        var binding = By(size);
        // A template asks once for all that it will make, with no element to bind yet. It takes the binding itself.
        return services.GetService(typeof(IProvideValueTarget)) is IProvideValueTarget { TargetObject: DependencyObject } ? binding.ProvideValue(services) : binding;
    }

    private sealed class Growing : INotifyPropertyChanged
    {
        public double Scale => Looks.Scale;
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Tell() => PropertyChanged?.Invoke(this, new(nameof(Scale)));
    }

    private sealed class Times : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var size = Math.Round((double)parameter! * (double)value!);
            return targetType == typeof(DataGridLength) ? new DataGridLength(size) : targetType == typeof(GridLength) ? new GridLength(size) : size;
        }
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
