using System.Globalization;
using System.Xml.Linq;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;

namespace SixSeven.Core;

/// <summary>A script of a program that could not be run.</summary>
public sealed class ScriptException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// The scripts that a program brings: they work out parameters from others, judge values, and do what
/// its buttons are for. They come with the products, so they get neither files nor time without end.
/// </summary>
internal sealed class ProgramScripts(XElement program, Func<string, ValueFormat> formats, Func<string, string> names)
{
    private readonly string _script = string.Concat(program.Elements().Where(e => e.Name.LocalName == "Static").Elements().Where(e => e.Name.LocalName == "Script").Select(e => e.Value));
    private Prepared<Acornima.Ast.Script>? _prepared;

    private Engine Engine()
    {
        var engine = new Engine(o => o.TimeoutInterval(TimeSpan.FromSeconds(5)).LimitMemory(200_000_000).LimitRecursion(500).Culture(CultureInfo.InvariantCulture));
        if (_script.Length > 0) engine.Execute(_prepared ??= Jint.Engine.PrepareScript(_script));
        return engine;
    }

    private static T Run<T>(string what, Func<T> work)
    {
        try { return work(); }
        catch (Exception e) when (e is JintException or FormatException or TimeoutException or InvalidOperationException or ArgumentException or Acornima.ParseErrorException) { throw new ScriptException($"{what}: {e.Message}", e); }
    }

    /// <summary>Where a parameter has no other name for the script, its own is used.</summary>
    private List<(string Reference, string Alias)> References(XElement? e) =>
        [.. (e?.Descendants() ?? []).Where(r => r.Name.LocalName == "ParameterRefRef").Select(r => (Reference: (string?)r.Attribute("RefId") ?? "", Alias: (string?)r.Attribute("AliasName"))).Select(r => (r.Reference, r.Alias is { Length: > 0 } a ? a : names(r.Reference)))];

    /// <summary>The two sides of a ParameterCalculation.</summary>
    public (List<(string Reference, string Alias)> Left, List<(string Reference, string Alias)> Right) Sides(XElement calculation)
    {
        List<(string, string)> Side(string name) => References(calculation.Elements().FirstOrDefault(e => e.Name.LocalName == name));
        return (Side("LParameters"), Side("RParameters"));
    }

    private static JsValue Parameters(Engine engine, string? text) => string.IsNullOrWhiteSpace(text) ? new JsObject(engine) : engine.Evaluate($"({text})");

    private JsObject Input(Engine engine, IEnumerable<(string Reference, string Alias)> from, Func<string, string> value)
    {
        var input = new JsObject(engine);
        foreach (var (r, alias) in from) input.Set(alias, JsValue.FromObject(engine, formats(r).ToScript(value(r))));
        return input;
    }

    /// <summary>Works out one side of a calculation from the other.</summary>
    /// <param name="value">The value of a parameter, by the reference that the calculation names.</param>
    public List<(string Reference, string Value)> Calculate(XElement calculation, bool fromLeft, Func<string, string> value)
    {
        var (left, right) = Sides(calculation);
        var (from, to) = fromLeft ? (left, right) : (right, left);
        var kind = fromLeft ? "LRTransformation" : "RLTransformation";
        return Run($"Calculation {(string?)calculation.Attribute("Name")}", () =>
        {
            var engine = Engine();
            var results = new List<(string, string)>();
            if ((string?)calculation.Attribute(kind + "Func") is { Length: > 0 } function)
            {
                var output = new JsObject(engine);
                engine.Invoke(function, Input(engine, from, value), output, Parameters(engine, (string?)calculation.Attribute(kind + "Parameters")));
                foreach (var (r, alias) in to) if (output.HasProperty(alias)) results.Add((r, formats(r).FromScript(output.Get(alias).ToObject())));
                return results;
            }
            if (calculation.Elements().FirstOrDefault(e => e.Name.LocalName == kind)?.Value is not { } text || string.IsNullOrWhiteSpace(text)) return results;
            // Here all parameters are variables, those that are worked out too.
            var isBasic = (string?)calculation.Attribute("Language") == "VBScript";
            string Name(string alias) => isBasic ? alias.ToLowerInvariant() : alias;
            foreach (var (r, alias) in from.Concat(to)) engine.SetValue(Name(alias), formats(r).ToScript(value(r)));
            engine.Execute(isBasic ? BasicScript.Functions + BasicScript.ToJavaScript(text) : text);
            foreach (var (r, alias) in to) if (engine.GetValue(Name(alias)) is { } v && !v.IsUndefined()) results.Add((r, formats(r).FromScript(v.ToObject())));
            return results;
        });
    }

    /// <summary>Whether the values of some parameters go together.</summary>
    public bool IsValid(XElement validation, Func<string, string> value) => Run($"Check {(string?)validation.Attribute("Name")}", () =>
    {
        var engine = Engine();
        if ((string?)validation.Attribute("ValidationFunc") is not { Length: > 0 } function) return true;
        var answer = engine.Invoke(function, Input(engine, References(validation), value), JsValue.Undefined, JsValue.Undefined, Parameters(engine, (string?)validation.Attribute("ValidationParameters")));
        return !answer.IsBoolean() || answer.AsBoolean();
    });

    /// <summary>Does what a button is for, as far as it needs no device on the bus.</summary>
    /// <param name="find">The reference for the short identifier of one, or for the name of a parameter.</param>
    public List<(string Reference, string Value)> Press(XElement button, Func<string, string?> find, Func<string, string> value) => Run($"Button {(string?)button.Attribute("Text")}", () =>
    {
        var engine = Engine();
        var changes = new List<(string, string)>();
        if ((string?)button.Attribute("EventHandler") is not { Length: > 0 } handler) return changes;
        var device = new ScriptDevice(find, r => formats(r).ToScript(changes.FindLast(c => c.Item1 == r) is { Item2: { } now } ? now : value(r)), (r, v) => changes.Add((r, formats(r).FromScript(v))));
        engine.Invoke(handler, device, new ScriptProgress(), new ScriptProgress(), Parameters(engine, (string?)button.Attribute("EventHandlerParameters")));
        return changes;
    });
}

// The names are those that the scripts use.
#pragma warning disable IDE1006

/// <summary>The device as a script of a button sees it.</summary>
internal sealed class ScriptDevice(Func<string, string?> find, Func<string, object> get, Action<string, object?> set)
{
    private ScriptParameter? Of(string key) => find(key) is { } r ? new(() => get(r), v => set(r, v)) : null;
    public ScriptParameter? getParameterById(string id) => Of(id);
    public ScriptParameter? getParameterByName(string name) => Of(name);
}

internal sealed class ScriptParameter(Func<object> get, Action<object?> set)
{
    public object? value { get => get(); set => set(value); }
    public bool isActive => true;
}

internal sealed class ScriptProgress
{
    public void setText(string text) { }
    public void setProgress(double percent) { }
    public bool isCanceled => false;
}
