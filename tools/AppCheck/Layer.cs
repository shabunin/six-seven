using System.Reflection;
using System.Windows;
using System.Windows.Markup;

namespace SixSeven.AppCheck;

/// <summary>The WPF that the markup is checked against.</summary>
internal static class Layer
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static Assembly[] Assemblies => [typeof(FrameworkElement).Assembly, typeof(UIElement).Assembly, typeof(DependencyObject).Assembly, typeof(MarkupExtension).Assembly];

    private static readonly Lazy<Dictionary<string, Type>> Names = new(() =>
    {
        var all = new Dictionary<string, Type>();
        foreach (var a in Assemblies)
        {
            var spaces = a.GetCustomAttributesData().Where(d => d.AttributeType.Name == nameof(XmlnsDefinitionAttribute) && d.ConstructorArguments is [{ Value: string n }, _] && n == Presentation).Select(d => (string)d.ConstructorArguments[1].Value!).Append("System.Windows.Markup").ToHashSet();
            foreach (var t in a.GetTypes()) if (t.Namespace != null && !t.IsNested && spaces.Contains(t.Namespace)) all.TryAdd(t.Name, t);
        }
        return all;
    });

    /// <summary>The type that a name without a prefix means.</summary>
    public static Type? Find(string name) => Names.Value.GetValueOrDefault(name);

    /// <summary>The type with its whole name.</summary>
    public static Type? FindFull(string name) => Assemblies.Select(a => a.GetType(name)).FirstOrDefault(t => t != null);

    /// <summary>Whether markup can set it: a property or an event, of the type or attached to others.</summary>
    public static bool Has(Type type, string member)
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        for (var t = type; t != null; t = t.BaseType)
            if (new[] { member, "Get" + member, "Set" + member, $"Add{member}Handler", member + "Property" }.Any(n => t.GetMember(n, All).Length > 0)) return true;
        return false;
    }
}
