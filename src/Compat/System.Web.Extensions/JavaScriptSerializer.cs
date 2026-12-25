using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Web.Script.Serialization;

// The .NET Framework JSON methods used by DCA configuration files.
public sealed class JavaScriptSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        PropertyNameCaseInsensitive = true,
        MaxDepth = 100,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(info =>
        {
            foreach (var member in info.Properties)
                if (member.AttributeProvider?.IsDefined(typeof(ScriptIgnoreAttribute), true) == true)
                    member.ShouldSerialize = static (_, _) => false;
        })
    };

    public string Serialize(object? obj) => JsonSerializer.Serialize(obj, Options);
    public T? Deserialize<T>(string input) => JsonSerializer.Deserialize<T>(input, Options);
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class ScriptIgnoreAttribute : Attribute;
