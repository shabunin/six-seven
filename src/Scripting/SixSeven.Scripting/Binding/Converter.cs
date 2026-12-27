using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;
using SixSeven.Scripting.Api;

namespace SixSeven.Scripting.Binding;

/// <summary>Something that a script has done wrong, told in words that help to do it right.</summary>
public sealed class ScriptMistake(string message) : Exception(message);

/// <summary>Turns values of C# into those of JavaScript and back, for one engine.</summary>
internal sealed class Converter(Engine engine, Scope scope)
{
    private readonly Dictionary<Type, ObjectInstance> _prototypes = [];

    /// <summary>Things that a script may name by a text, as "1.1.5" for a device.</summary>
    internal static bool IsNamed(Type t) => t == typeof(DeviceApi) || t == typeof(GroupAddressApi) || t == typeof(GroupApi) || t == typeof(AreaApi) || t == typeof(LineApi) || t == typeof(SpaceApi) || t == typeof(TradeApi) || t == typeof(ProductApi);

    private object Named(Type t, string text)
    {
        var p = scope.Project;
        return t == typeof(DeviceApi) ? p.Device(text) : t == typeof(GroupAddressApi) ? p.Address(text) : t == typeof(GroupApi) ? p.Group(text) : t == typeof(AreaApi) ? p.Area(text)
            : t == typeof(LineApi) ? p.Line(text) : t == typeof(SpaceApi) ? p.Space(text) : t == typeof(TradeApi) ? p.Trade(text) : p.Product(text);
    }

    // ------------------------------------------------------------ to JavaScript

    public JsValue ToJs(object? value) => value switch
    {
        null => JsValue.Null,
        JsValue js => js,
        string s => s,
        bool b => b ? JsBoolean.True : JsBoolean.False,
        int i => i,
        ApiObject o => FaceOf(o),
        Enum e => JsonNamingPolicy.CamelCase.ConvertName(e.ToString()),
        DateTime d => d.Year < 1900 ? JsValue.Null : d.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        IDictionary d => Plain(d),
        IEnumerable list => new JsArray(engine, [.. list.Cast<object?>().Select(ToJs)]),
        IConvertible n => n.ToDouble(CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private JsValue Plain(IDictionary d)
    {
        var o = new JsObject(engine);
        foreach (DictionaryEntry e in d) o.FastSetDataProperty((string)e.Key, ToJs(e.Value));
        return o;
    }

    public Face FaceOf(ApiObject o)
    {
        if (o.Face is Face known) return known;
        var made = new Face(engine, o, ApiType.Of(o.GetType()), PrototypeOf(o.GetType()));
        o.Face = made;
        return made;
    }

    private ObjectInstance PrototypeOf(Type t)
    {
        if (_prototypes.TryGetValue(t, out var known)) return known;
        var made = _prototypes[t] = new JsObject(engine);
        foreach (var m in ApiType.Of(t).Members)
            if (m.Method != null)
                made.FastSetProperty(m.Name, new PropertyDescriptor(FunctionOf(m, null), PropertyFlag.NonEnumerable));
            else
                made.FastSetProperty(m.Name, new GetSetPropertyDescriptor(
                    new ClrFunction(engine, m.Name, (self, _) => ToJs(Call(m.Property!.GetMethod!, Self(self, m), [])), 0, PropertyFlag.Configurable),
                    m is { IsWritable: true, Property: { } p } ? new ClrFunction(engine, m.Name, (self, a) =>
                    {
                        Call(p.SetMethod!, Self(self, m), [FromJs(a.Length > 0 ? a[0] : JsValue.Undefined, p.PropertyType, $"{m.Type.Name}.{m.Name}")]);
                        return JsValue.Undefined;
                    }, 1, PropertyFlag.Configurable) : null, true, true));
        void Add(string name, Func<ApiObject, JsValue> what) =>
            made.FastSetProperty(name, new PropertyDescriptor(new ClrFunction(engine, name, (self, _) => what((ApiObject)((Face)self).Target), 0, PropertyFlag.Configurable), PropertyFlag.NonEnumerable));
        Add("toString", o => o.ToString()!);
        Add("toJSON", o => ToJs(Fields(o)));
        return made;
    }

    private static ApiObject Self(JsValue self, ApiMember m) => self is Face { Target: var t } && m.Type.Clr.IsInstanceOfType(t) ? t
        : throw new ScriptMistake($"{m.Name} is a member of {m.Type.Name}. Use it as x.{m.Name}{(m.IsMethod ? "()" : "")}.");

    /// <summary>A method as a function of JavaScript.</summary>
    /// <param name="of">What it is called on; null when that is the object before the dot.</param>
    public ClrFunction FunctionOf(ApiMember m, ApiObject? of)
    {
        var parameters = m.Method!.GetParameters();
        var isVoid = m.Method.ReturnType == typeof(void);
        return new(engine, m.Name, (self, given) =>
        {
            var target = of ?? Self(self, m);
            var made = Call(m.Method, target, Arguments(m, parameters, given));
            return isVoid ? JsValue.Undefined : ToJs(made);
        }, parameters.Length, PropertyFlag.Configurable);
    }

    private object?[] Arguments(ApiMember m, ParameterInfo[] parameters, JsValue[] given)
    {
        var name = m.Type == TypeScript.Globals ? m.Name : $"{m.Type.Name}.{m.Name}";
        var isRest = parameters is [.., var last] && last.GetCustomAttribute<ParamArrayAttribute>() != null;
        if (given.Length > parameters.Length && !isRest) throw new ScriptMistake($"{name}() takes {parameters.Length switch { 0 => "no arguments", 1 => "at most 1 argument", var n => $"at most {n} arguments" }}: {m.Signature}");
        var made = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            if (isRest && i == parameters.Length - 1) made[i] = given.Skip(i).ToArray();
            else if (i < given.Length && !given[i].IsUndefined() && !(p.HasDefaultValue && given[i].IsNull())) made[i] = FromJs(given[i], p.ParameterType, $"{p.Name} of {name}()", IsNullable(p));
            else if (p.HasDefaultValue) made[i] = p.DefaultValue;
            else throw new ScriptMistake($"{name}() requires {p.Name}: {m.Signature}");
        }
        return made;
    }

    private static readonly NullabilityInfoContext Nullability = new();
    private static bool IsNullable(ParameterInfo p) { lock (Nullability) return Nullability.Create(p).WriteState == NullabilityState.Nullable; }

    private static object? Call(MethodInfo m, object target, object?[] arguments) => m.Invoke(target, BindingFlags.DoNotWrapExceptions, null, arguments, null);

    /// <summary>The values of an object that are no other objects: what it looks like in JSON.</summary>
    internal static Dictionary<string, object?> Fields(ApiObject o)
    {
        var all = new Dictionary<string, object?>();
        foreach (var m in ApiType.Of(o.GetType()).Members)
            if (m.Property is { } p && (p.PropertyType == typeof(string) || p.PropertyType == typeof(object) || (Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType) is { } t && (t.IsPrimitive || t.IsEnum || t == typeof(DateTime))))
                all[m.Name] = Call(p.GetMethod!, o, []);
        return all;
    }

    // ------------------------------------------------------------ from JavaScript

    /// <param name="what">What it is given for, to be named when it does not fit.</param>
    public object? FromJs(JsValue v, Type t, string what, bool isNullable = true)
    {
        if (t == typeof(JsValue)) return v;
        if (Nullable.GetUnderlyingType(t) is { } inner) return v.IsNull() || v.IsUndefined() ? null : FromJs(v, inner, what);
        if (v.IsNull() || v.IsUndefined()) return !t.IsValueType && isNullable ? null : throw new ScriptMistake($"{what} is {(v.IsNull() ? "null" : "undefined")}.");
        if (t == typeof(string)) return v.IsString() ? v.AsString() : v.IsNumber() || v.IsBoolean() ? TypeConverter.ToString(v) : throw Wrong(v, what, "a text");
        if (t == typeof(bool)) return v.IsBoolean() ? v.AsBoolean() : throw Wrong(v, what, "true or false");
        if (t == typeof(object)) return v.IsString() ? v.AsString() : v.IsBoolean() ? v.AsBoolean() : v.IsNumber() ? Number(v.AsNumber()) : throw Wrong(v, what, "a text, a number, or true or false");
        if (t == typeof(DateTime))
            return v.IsDate() ? v.AsDate().ToDateTime().ToLocalTime() : v.IsString() && DateTime.TryParse(v.AsString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : throw Wrong(v, what, "a date, for example \"2026-05-31\"");
        if (t.IsEnum)
            return v.IsString() && Enum.GetNames(t).FirstOrDefault(n => n.Equals(v.AsString(), StringComparison.OrdinalIgnoreCase)) is { } found ? Enum.Parse(t, found)
                : throw Wrong(v, what, string.Join(" or ", Enum.GetNames(t).Select(n => $"\"{JsonNamingPolicy.CamelCase.ConvertName(n)}\"")));
        if (t.IsPrimitive)
        {
            var n = v.IsNumber() ? v.AsNumber() : v.IsString() && double.TryParse(v.AsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : throw Wrong(v, what, "a number");
            if (t == typeof(double)) return n;
            if (n != Math.Floor(n) || n is < int.MinValue or > int.MaxValue) throw Wrong(v, what, "a whole number");
            return Convert.ChangeType(n, t, CultureInfo.InvariantCulture);
        }
        if (t.IsArray)
        {
            var one = t.GetElementType()!;
            var all = v.IsArray() ? v.AsArray().ToArray() : [v];
            var made = Array.CreateInstance(one, all.Length);
            for (var i = 0; i < all.Length; i++) made.SetValue(FromJs(all[i], one, v.IsArray() ? $"{what} [{i}]" : what, false), i);
            return made;
        }
        if (typeof(Options).IsAssignableFrom(t))
        {
            if (!v.IsObject() || v.IsArray() || v.IsCallable() || v is Face) throw Wrong(v, what, $"options like {{ {ApiType.Of(t).Members[0].Name}: … }}");
            var made = Activator.CreateInstance(t)!;
            foreach (var (key, value) in v.AsObject().GetOwnProperties())
            {
                var name = key.ToString();
                var m = ApiType.Of(t).Find(name) ?? throw new ScriptMistake($"{what} has no option {name}.{Near.Suggest(name, ApiType.Of(t).Members.Select(o => o.Name))}");
                if (v.AsObject().Get(key) is var set && !set.IsUndefined()) m.Property!.SetValue(made, FromJs(set, m.Property.PropertyType, $"{name} in {what}"));
            }
            return made;
        }
        if (v is Face { Target: var target } && t.IsInstanceOfType(target)) return target;
        if (v.IsString() && IsNamed(t)) return Named(t, v.AsString());
        throw Wrong(v, what, $"{Article(ApiType.NameOf(t))}{(IsNamed(t) ? " or its address or name" : "")}");
    }

    internal static object Number(double n) => n == Math.Floor(n) && Math.Abs(n) < 1e15 ? (object)(long)n : n;
    private static string Article(string name) => ("AEIO".Contains(name[0], StringComparison.Ordinal) ? "an " : "a ") + name;

    private static ScriptMistake Wrong(JsValue v, string what, string wanted) => new($"{what} must be {wanted}, not {Describe(v)}.");

    private static string Describe(JsValue v) => v switch
    {
        Face f => Article(ApiType.NameOf(f.Target.GetType())),
        _ when v.IsNull() => "null",
        _ when v.IsUndefined() => "undefined",
        _ when v.IsString() => $"\"{Near.Short(v.AsString(), 60)}\"",
        _ when v.IsArray() => "a list",
        _ when v.IsCallable() => "a function",
        _ when v.IsObject() => "an object",
        _ => v.ToString(),
    };
}

/// <summary>An object of the project as a script holds it.</summary>
internal sealed class Face : ObjectInstance
{
    public Face(Engine engine, ApiObject target, ApiType type, ObjectInstance prototype) : base(engine)
    {
        (Target, Kind) = (target, type);
        Prototype = prototype;
        SetPropertyAccessSemantics(PropertyAccessSemantics.Exotic);
    }

    public ApiObject Target { get; }
    public ApiType Kind { get; }

    // This is asked for by the engine and not in a function of ours, whose exceptions it would turn into those of JavaScript.
    private JavaScriptException Mistake(string message) => new(Engine.Intrinsics.Error, message);

    // A name that is written wrong is told at once. JavaScript itself would go on with undefined, and nobody would know why nothing happens.
    private JavaScriptException Unknown(string name) => Mistake($"{Kind.Name} has no {name}.{Near.Suggest(name, Kind.Members.Select(m => m.Name))}");

    public override JsValue Get(JsValue property, JsValue receiver)
    {
        var v = base.Get(property, receiver);
        // JavaScript asks for "then" by itself, to see whether something is a promise.
        return !v.IsUndefined() || !property.IsString() || property.AsString() is "then" or "constructor" ? v : throw Unknown(property.AsString());
    }

    public override bool Set(JsValue property, JsValue value, JsValue receiver)
    {
        var name = property.ToString();
        if (Kind.Find(name) is not { } m) throw Unknown(name);
        if (!m.IsWritable) throw Mistake(m.IsMethod ? $"{Kind.Name}.{name}() is a function and must be called." : $"{Kind.Name}.{name} is read-only.");
        return base.Set(property, value, receiver);
    }

    public override string ToString() => Target.ToString()!;
}
