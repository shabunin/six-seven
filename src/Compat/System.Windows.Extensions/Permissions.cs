using System.Reflection;

namespace System.Xaml.Permissions;

/// <summary>Says whose hidden members a piece of XAML may use.</summary>
public class XamlAccessLevel
{
    private readonly string _assembly;

    private XamlAccessLevel(string assembly, string? type) => (_assembly, PrivateAccessToTypeName) = (assembly, type);

    public AssemblyName AssemblyAccessToAssemblyName => new(_assembly);
    public string? PrivateAccessToTypeName { get; }

    public static XamlAccessLevel AssemblyAccessTo(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return new(assembly.FullName!, null);
    }

    public static XamlAccessLevel AssemblyAccessTo(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);
        return new(assemblyName.FullName, null);
    }

    public static XamlAccessLevel PrivateAccessTo(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new(type.Assembly.FullName!, type.FullName);
    }

    public static XamlAccessLevel PrivateAccessTo(string assemblyQualifiedTypeName)
    {
        ArgumentNullException.ThrowIfNull(assemblyQualifiedTypeName);
        // The comma behind the name of the type: those inside of brackets belong to its arguments.
        var depth = 0;
        for (var i = 0; i < assemblyQualifiedTypeName.Length; i++)
        {
            var c = assemblyQualifiedTypeName[i];
            if (c == '[') depth++;
            else if (c == ']') depth--;
            else if (c == ',' && depth == 0) return new(new AssemblyName(assemblyQualifiedTypeName[(i + 1)..].Trim()).FullName, assemblyQualifiedTypeName[..i].Trim());
        }
        throw new ArgumentException("The name of the type has to come with that of its assembly.", nameof(assemblyQualifiedTypeName));
    }
}
