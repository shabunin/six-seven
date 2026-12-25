namespace System.AddIn;

/// <summary>Marks the class of an app; the attribute is all that apps use of System.AddIn.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AddInAttribute(string name) : Attribute
{
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));
    public string? Description { get; set; }
    public string? Publisher { get; set; }
    public string? Version { get; set; }
}
