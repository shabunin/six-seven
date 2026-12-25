using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Jint.Native;
using SixSeven.Scripting.Api;

namespace SixSeven.Scripting.Binding;

/// <summary>Writes what scripts can use as a declaration file of TypeScript. Editors know this form, and so do people and language models.</summary>
public static class TypeScript
{
    private static readonly NullabilityInfoContext Nullability = new();

    internal static string Of(ApiMember m, string? type)
    {
        if (m.Property is { } p)
        {
            bool isNullable;
            lock (Nullability) isNullable = Nullability.Create(p).ReadState == NullabilityState.Nullable;
            return $"{(m.IsWritable ? "" : "readonly ")}{m.Name}: {type ?? NameOf(p.PropertyType, isNullable, false)}";
        }
        var parameters = m.Method!.GetParameters().Select(a =>
        {
            bool isNullable;
            lock (Nullability) isNullable = Nullability.Create(a).ReadState == NullabilityState.Nullable;
            var isRest = a.GetCustomAttribute<ParamArrayAttribute>() != null;
            var name = a.GetCustomAttribute<AcceptsAttribute>()?.Type ?? NameOf(a.ParameterType, isNullable && !a.HasDefaultValue, true);
            return $"{(isRest ? "..." : "")}{a.Name!}{(a.HasDefaultValue ? "?" : "")}: {name}";
        });
        bool mayBeNull;
        lock (Nullability) mayBeNull = Nullability.Create(m.Method.ReturnParameter).ReadState == NullabilityState.Nullable;
        return $"{m.Name}({string.Join(", ", parameters)}): {type ?? NameOf(m.Method.ReturnType, mayBeNull, false)}";
    }

    /// <param name="isGiven">It is what a script gives: a thing may be named by its address, and one thing may stand for a list.</param>
    private static string NameOf(Type t, bool isNullable, bool isGiven)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return NameOf(inner, false, isGiven) + " | null";
        var name = t == typeof(string) ? "string"
            : t == typeof(bool) ? "boolean"
            : t == typeof(void) ? "void"
            : t == typeof(JsValue) || t == typeof(object) ? "any"
            : t.IsEnum ? string.Join(" | ", Enum.GetNames(t).Select(n => $"\"{JsonNamingPolicy.CamelCase.ConvertName(n)}\""))
            : t.IsPrimitive ? "number"
            // They are read as "2026-01-31T12:00:00Z", or null when there is none.
            : t == typeof(DateTime) ? isGiven ? "Date | string" : "string | null"
            : t.IsArray ? isGiven ? $"{NameOf(t.GetElementType()!, false, true)} | {ListOf(t, true)}" : ListOf(t, false)
            : typeof(Options).IsAssignableFrom(t) ? $"{{ {string.Join("; ", ApiType.Of(t).Members.Select(Option))} }}"
            : typeof(IDictionary).IsAssignableFrom(t) ? "object"
            : ApiType.NameOf(t) + (isGiven && Converter.IsNamed(t) ? " | string" : "");
        return isNullable ? name + " | null" : name;
    }

    private static string ListOf(Type t, bool isGiven)
    {
        var one = NameOf(t.GetElementType()!, false, isGiven);
        return one.Contains(' ', StringComparison.Ordinal) ? $"({one})[]" : one + "[]";
    }

    private static string Option(ApiMember m) => m.Property is { } p ? $"{m.Name}?: {p.GetCustomAttribute<DocAttribute>()!.Type ?? NameOf(Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType, false, true)}" : m.Name;

    private static void Comment(StringBuilder to, string indent, string text) { if (text.Length > 0) to.Append(indent).Append("/** ").Append(text).Append(" */\n"); }

    /// <summary>All classes that scripts can meet, the project first.</summary>
    public static IReadOnlyList<ApiType> Types { get; } = [.. new[]
    {
        typeof(ProjectApi), typeof(GroupApi), typeof(GroupAddressApi), typeof(DeviceApi), typeof(GroupObjectApi), typeof(ParameterApi), typeof(ChannelApi),
        typeof(AreaApi), typeof(LineApi), typeof(SegmentApi), typeof(SpaceApi), typeof(FunctionApi), typeof(TradeApi), typeof(ProductApi), typeof(DatapointTypeApi),
        typeof(InterfaceApi), typeof(TodoApi), typeof(BusApi), typeof(TelegramApi), typeof(CsvApi), typeof(ConsoleApi),
    }.Select(ApiType.Of)];

    /// <summary>What a script can use without any object before it.</summary>
    public static ApiType Globals { get; } = ApiType.Of(typeof(GlobalsApi));

    /// <summary>One class, or the globals.</summary>
    /// <param name="isShort">For AI agents, who read it often. Nothing is missing there, but what a name says already is not said again.</param>
    public static string Declare(ApiType type, bool isShort = false)
    {
        if (isShort) return Shortly(type);
        var to = new StringBuilder();
        if (type == Globals)
        {
            foreach (var m in type.Members)
            {
                Comment(to, "", m.Text);
                to.Append("declare ").Append(m.IsMethod ? "function " : "const ").Append(m.Signature.Replace("readonly ", "", StringComparison.Ordinal)).Append(";\n");
            }
            return to.ToString();
        }
        Comment(to, "", type.Text);
        to.Append("interface ").Append(type.Name).Append(" {\n");
        foreach (var m in type.Members)
        {
            Comment(to, "  ", m.Text);
            to.Append("  ").Append(m.Signature).Append(";\n");
        }
        return to.Append("}\n").ToString();
    }

    /// <summary>The whole declaration file.</summary>
    public static string Declare(bool isShort = false) => string.Join("\n", Types.Prepend(Globals).Select(t => Declare(t, isShort)));

    private static string Shortly(ApiType type)
    {
        var to = new StringBuilder();
        void Add(string what, string text) => to.Append(what).Append(text.Length > 0 ? $" // {text.TrimEnd('.')}" : "").Append('\n');
        void All(string indent, IEnumerable<ApiMember> members) { foreach (var m in members) Add(indent + m.Signature.Replace("readonly ", "", StringComparison.Ordinal), IsPlain(m) ? "" : m.Text); }
        if (type == Globals) { All("", type.Members); return to.ToString(); }
        Add($"interface {type.Name} {{", type.Text);
        All("  ", type.Members.Where(m => m.IsMethod || m.IsWritable));
        // One line for all of them is shorter than a word at each.
        if (type.Members.Where(m => !m.IsMethod && !m.IsWritable).ToList() is { Count: > 0 } rest) { Add("  // cannot be set:", ""); All("  ", rest); }
        return to.Append("}\n").ToString();
    }

    /// <summary>The name and the type of a member say all that its text does.</summary>
    private static bool IsPlain(ApiMember m)
    {
        static IEnumerable<string> Words(string text) => text.Split([' ', '.', ',', ':', ';'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant());
        if (m.Name == "id" || m.Text.StartsWith("The same, but null", StringComparison.Ordinal)) return true;
        var name = Words(string.Concat(m.Name.Select(c => char.IsUpper(c) ? $" {c}" : $"{c}"))).ToHashSet();
        return Words(m.Text).All(w => w is "the" or "a" or "an" or "its" || name.Contains(w));
    }
}
