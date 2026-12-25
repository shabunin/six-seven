using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SixSeven.SdkGen;

/// <summary>
/// The public surface of the SDK: names and signatures only, which interoperability needs. The
/// descriptions of the documentation are not copied.
/// </summary>
public sealed record ApiModel(string Version, List<ApiType> Types)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static ApiModel Load(string path) =>
        JsonSerializer.Deserialize<ApiModel>(File.ReadAllText(path), Options) ?? throw new InvalidDataException(path);

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Options) + "\n");
}

/// <param name="Id">Full name, with the enclosing type for a nested one.</param>
/// <param name="Outer">Full name of the enclosing type, or null.</param>
public sealed record ApiType(string Id, string Assembly, string Namespace, string? Outer, string Declaration)
{
    public List<string> Members { get; init; } = [];
    public List<ApiEnumValue> EnumValues { get; init; } = [];

    [JsonIgnore] public string Name => Id[(Id.LastIndexOf('.') + 1)..];
}

public sealed record ApiEnumValue(string Name, string? Value);
