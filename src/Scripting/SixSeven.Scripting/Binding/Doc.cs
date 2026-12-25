using System.Reflection;
using System.Text.Json;

namespace SixSeven.Scripting.Binding;

/// <summary>Shows a class or a member to scripts, and says what it is for. What does not have it stays hidden.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Method)]
public sealed class DocAttribute(string text) : Attribute
{
    public string Text { get; } = text;
    /// <summary>The type in TypeScript, where that of C# does not tell it.</summary>
    public string? Type { get; init; }
}

/// <summary>The type of a parameter in TypeScript, where that of C# does not tell it.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class AcceptsAttribute(string type) : Attribute
{
    public string Type { get; } = type;
}

/// <summary>Options that a script gives as { name: value }.</summary>
public abstract class Options;

/// <summary>A property or a method as scripts see it.</summary>
public sealed class ApiMember
{
    internal ApiMember(ApiType type, MemberInfo member, DocAttribute doc)
    {
        (Type, Text) = (type, doc.Text);
        Name = JsonNamingPolicy.CamelCase.ConvertName(member.Name);
        (Property, Method) = (member as PropertyInfo, member as MethodInfo);
        Signature = TypeScript.Of(this, doc.Type);
    }

    internal PropertyInfo? Property { get; }
    internal MethodInfo? Method { get; }
    public ApiType Type { get; }
    public string Name { get; }
    /// <summary>What it is for.</summary>
    public string Text { get; }
    /// <summary>How it is written in TypeScript: name: string, or link(address: GroupAddress | string): void.</summary>
    public string Signature { get; }
    public bool IsMethod => Method != null;
    public bool IsWritable => Property?.SetMethod is { IsPublic: true };
}

/// <summary>A class as scripts see it.</summary>
public sealed class ApiType
{
    private static readonly Dictionary<Type, ApiType> Known = [];

    private ApiType(Type type)
    {
        Clr = type;
        Name = NameOf(type);
        Text = type.GetCustomAttribute<DocAttribute>()?.Text ?? "";
    }

    internal Type Clr { get; }
    public string Name { get; }
    public string Text { get; }
    public IReadOnlyList<ApiMember> Members { get; private set; } = [];

    internal static string NameOf(Type type) => type.Name.EndsWith("Api", StringComparison.Ordinal) ? type.Name[..^3] : type.Name;

    public ApiMember? Find(string name) => _byName.GetValueOrDefault(name);
    private Dictionary<string, ApiMember> _byName = [];

    public static ApiType Of(Type type)
    {
        lock (Known)
        {
            if (Known.TryGetValue(type, out var known)) return known;
            var made = Known[type] = new(type);
            // Those of the base come first, as they are the ones that all have.
            var chain = new List<Type>();
            for (var t = type; t != null; t = t.BaseType) chain.Insert(0, t);
            made.Members = [.. type.GetMembers(BindingFlags.Instance | BindingFlags.Public)
                .Select(m => (Member: m, Doc: m.GetCustomAttribute<DocAttribute>()))
                .Where(m => m.Doc != null).OrderBy(m => chain.IndexOf(m.Member.DeclaringType!)).ThenBy(m => m.Member.MetadataToken)
                .Select(m => new ApiMember(made, m.Member, m.Doc!))];
            made._byName = made.Members.ToDictionary(m => m.Name);
            return made;
        }
    }

    public override string ToString() => Name;
}
