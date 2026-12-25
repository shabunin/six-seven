using System.Windows;
using System.Windows.Markup;

namespace WorkBench.Extended;

/// <summary>
/// A colour, a shape or a size of the theme in markup: Background="{e:Theme Soft}". It follows the theme of the program, and is plain
/// and light where there is none. The names are those of <see cref="Looks.Named"/>.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class ThemeExtension : DynamicResourceExtension
{
    public ThemeExtension() { }
    public ThemeExtension(string name) => Name = name;

    private string _name = "";
    [ConstructorArgument("name")]
    public string Name { get => _name; set { _name = value; ResourceKey = Looks.Key(value); } }
}
