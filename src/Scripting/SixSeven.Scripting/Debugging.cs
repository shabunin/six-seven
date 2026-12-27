using System.Globalization;
using System.Text;
using Jint;
using Jint.Native;
using Jint.Runtime.Debugger;
using SixSeven.Scripting.Api;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

/// <summary>A place where a script stops, so that one can look at it.</summary>
/// <param name="File">The saved script that it is in; null for the one that is run.</param>
/// <param name="Condition">It stops only when this is true.</param>
/// <param name="Message">When this is given the script does not stop, and the value of this goes to the log.</param>
public sealed record ScriptBreak(int Line, string? File = null, string? Condition = null, string? Message = null);

/// <summary>How a script goes on after it has stopped.</summary>
public enum ScriptStep
{
    /// <summary>To the next place where it shall stop.</summary>
    Continue,
    /// <summary>To the next line, over the functions in this one.</summary>
    Over,
    /// <summary>Into the function that is called here.</summary>
    Into,
    /// <summary>Out of this function.</summary>
    Out,
}

/// <summary>Lets somebody look into a script while it runs.</summary>
/// <param name="paused">Called when the script has stopped. The script goes on when this returns, so it has to wait for the user in it.</param>
public sealed class ScriptDebug(Func<ScriptPause, ScriptStep> paused)
{
    /// <summary>Where it stops. They are read again after each stop.</summary>
    public IReadOnlyCollection<ScriptBreak> Breaks { get; set; } = [];
    /// <summary>It stops at its first line.</summary>
    public bool IsStepping { get; init; }
    internal ScriptStep Pause(ScriptPause p) => paused(p);
}

/// <summary>A function that has been called and is not done yet, and the place where it is now.</summary>
public sealed record ScriptFrame(string Name, string? File, int Line, int Column);

/// <summary>Variables that belong together.</summary>
public sealed record ScriptScope(string Name, IReadOnlyList<ScriptValue> Variables);

public enum ValueKind { Nothing, Text, Number, Boolean, Object, Function, Error }

/// <summary>A value of a script, to be looked at. It is only there for as long as the script is.</summary>
public sealed class ScriptValue
{
    /// <summary>Of a longer list only these are told one by one.</summary>
    public const int Most = 200;
    private readonly Func<IReadOnlyList<ScriptValue>>? _members;

    private ScriptValue(string name, ValueKind kind, string text, Func<IReadOnlyList<ScriptValue>>? members = null) => (Name, Kind, Text, _members) = (name, kind, text, members);

    public string Name { get; }
    public ValueKind Kind { get; }
    /// <summary>The value in one line.</summary>
    public string Text { get; }
    public bool HasMembers => _members != null;
    /// <summary>What it consists of. This is only looked for when it is asked for.</summary>
    public IReadOnlyList<ScriptValue> Members() => _members?.Invoke() ?? [];
    public override string ToString() => Name.Length > 0 ? $"{Name}: {Text}" : Text;

    internal static ScriptValue Error(string name, string text) => new(name, ValueKind.Error, text);

    internal static ScriptValue Of(string name, JsValue? v, Converter with)
    {
        if (v is null) return new(name, ValueKind.Nothing, "not initialized");
        if (v.IsNull() || v.IsUndefined()) return new(name, ValueKind.Nothing, v.ToString());
        if (v.IsString()) return new(name, ValueKind.Text, Line(v));
        if (v.IsNumber()) return new(name, ValueKind.Number, Line(v));
        if (v.IsBoolean()) return new(name, ValueKind.Boolean, v.ToString());
        if (v is Face f)
            return new(name, ValueKind.Object, Line(v), () => [.. f.Kind.Members.Where(m => m.Property != null).Select(m => One(m.Name, () => with.ToJs(m.Property!.GetValue(f.Target))))]);
        if (v.IsCallable()) return new(name, ValueKind.Function, $"function {v.AsObject().Get("name")}()");
        if (v.IsArray())
        {
            var all = v.AsArray();
            return new(name, ValueKind.Object, Line(v), all.Length == 0 ? null : () =>
            [
                .. Enumerable.Range(0, (int)Math.Min(all.Length, Most)).Select(i => Of(i.ToString(CultureInfo.InvariantCulture), all.Get(i), with)),
                .. all.Length > Most ? [new ScriptValue("…", ValueKind.Nothing, $"{all.Length - Most} more")] : Array.Empty<ScriptValue>(),
            ]);
        }
        if (!v.IsObject()) return new(name, ValueKind.Object, v.ToString());
        var o = v.AsObject();
        var names = Names(o);
        return new(name, ValueKind.Object, Line(v), names.Count == 0 ? null : () => [.. names.Select(n => One(n, () => o.Get(n)))]);

        ScriptValue One(string n, Func<JsValue> get)
        {
            try { return Of(n, get(), with); }
            catch (Exception e) when (e is ScriptMistake or JintException or System.Reflection.TargetInvocationException) { return Error(n, (e.InnerException ?? e).Message); }
        }
    }

    private static List<string> Names(Jint.Native.Object.ObjectInstance o) => [.. o.GetOwnProperties().Where(p => p.Value.Enumerable && p.Key.IsString()).Select(p => p.Key.AsString())];

    /// <summary>A value in one line that is not too long.</summary>
    internal static string Line(JsValue v)
    {
        var to = new StringBuilder();
        Write(v, 0);
        return Near.Short(to.ToString().ReplaceLineEndings(" "), 160);

        void Write(JsValue v, int depth)
        {
            if (to.Length > 160) return;
            if (v is Face or JsDate || v.IsCallable() || !v.IsObject()) to.Append(v.IsString() ? $"\"{v.AsString().Replace("\n", "\\n", StringComparison.Ordinal)}\"" : Shown.Text(v));
            else if (v.IsArray())
            {
                var all = v.AsArray();
                // Many of one kind are counted: 12 × Device.
                if (all.Length > 3 && all.Get(0) is Face { Kind: var kind } && all.All(o => o is Face g && g.Kind == kind)) { to.Append($"{all.Length} × {kind.Name}"); return; }
                if (depth > 1 && all.Length > 0) { to.Append($"[{all.Length}]"); return; }
                to.Append('[');
                for (var i = 0; i < all.Length && to.Length < 160; i++) { if (i > 0) to.Append(", "); Write(all.Get(i), depth + 1); }
                to.Append(']');
            }
            else
            {
                var o = v.AsObject();
                var names = Names(o);
                if (names.Count == 0) { to.Append(v is JsMap or JsSet or Jint.Native.Error.ErrorInstance || v.IsRegExp() ? v.ToString() : "{}"); return; }
                if (depth > 1) { to.Append("{…}"); return; }
                to.Append("{ ");
                for (var i = 0; i < names.Count && to.Length < 160; i++) { if (i > 0) to.Append(", "); to.Append(names[i]).Append(": "); Write(o.Get(names[i]), depth + 1); }
                to.Append(" }");
            }
        }
    }
}

public enum PauseReason { Break, Step, Statement }

/// <summary>A script that has stopped at a place. It is good until the script goes on.</summary>
public sealed class ScriptPause
{
    private readonly ScriptRunner.Work _work;
    private readonly DebugInformation _now;

    internal ScriptPause(ScriptRunner.Work work, DebugInformation now)
    {
        (_work, _now) = (work, now);
        Reason = now.PauseType switch { PauseType.Break => PauseReason.Break, PauseType.DebuggerStatement => PauseReason.Statement, _ => PauseReason.Step };
        Frames = [.. now.CallStack.Select(f => new ScriptFrame(f.FunctionName is "(anonymous)" or "" ? f.FunctionLocation == null ? "the script" : "a function" : f.FunctionName, ScriptRunner.Work.FileOf(f.Location.SourceFile), f.Location.Start.Line, f.Location.Start.Column + 1))];
        Returned = now.ReturnValue is { } r && !r.IsUndefined() ? ScriptValue.Of("returns", r, work.Converter) : null;
    }

    public PauseReason Reason { get; }
    /// <summary>The functions that are at work, the innermost first.</summary>
    public IReadOnlyList<ScriptFrame> Frames { get; }
    public string? File => Frames[0].File;
    public int Line => Frames[0].Line;
    /// <summary>What the script has changed until now.</summary>
    public IReadOnlyList<ScriptChange> Changes => _work.Changes;
    /// <summary>What the function gives back, when it has stopped at its end.</summary>
    public ScriptValue? Returned { get; }

    /// <summary>The variables that one of the functions sees, the innermost first.</summary>
    public IReadOnlyList<ScriptScope> Scopes(int frame = 0)
    {
        // The blocks of a function lie in each other, and each has its own variables for the engine. For people it is one place.
        var (here, around, script) = (new List<ScriptValue>(), new List<ScriptValue>(), new List<ScriptValue>());
        foreach (var s in _now.CallStack[frame].ScopeChain)
        {
            // What is always there is known, and there is much of it.
            if (s.ScopeType == DebugScopeType.Global) continue;
            var to = s.ScopeType switch { DebugScopeType.Local or DebugScopeType.Block or DebugScopeType.Catch => here, DebugScopeType.Closure => around, _ => script };
            foreach (var n in s.BindingNames)
                if (n is not ("this" or "arguments") && !n.StartsWith("__", StringComparison.Ordinal) && to.All(v => v.Name != n)) to.Add(ScriptValue.Of(n, s.GetBindingValue(n), _work.Converter));
        }
        var all = new List<ScriptScope>();
        foreach (var (name, values) in new[] { ("Local", here), ("Closure", around), ("Script", script) }) if (values.Count > 0) all.Add(new(name, values));
        return all;
    }

    /// <summary>The value of an expression at this place. It may also set variables, and change the project like the script itself.</summary>
    public ScriptValue Evaluate(string expression) => _work.Look(expression);
}

internal static class BreakPlaces
{
    /// <summary>All places where the engine can stop, in the order of the code. Columns count from 0.</summary>
    public static List<(int Line, int Column)> In(string code)
    {
        var found = new List<(int, int)>();
        try
        {
            var parser = new Acornima.Parser(new Acornima.ParserOptions { AllowReturnOutsideFunction = true });
            Look(ScriptRunner.Work.IsModule(code) ? parser.ParseModule(code) : parser.ParseScript(code));
        }
        catch (Acornima.ParseErrorException) { return []; }
        found.Sort();
        return found;

        void Add(Acornima.Ast.Node? n) { if (n != null) found.Add((n.Location.Start.Line, n.Location.Start.Column)); }
        void Look(Acornima.Ast.Node n)
        {
            // A function does nothing where it is written. An export is not a step of its own.
            if (n is Acornima.Ast.Statement and not (Acornima.Ast.BlockStatement or Acornima.Ast.FunctionDeclaration or Acornima.Ast.EmptyStatement or Acornima.Ast.ImportOrExportDeclaration)) Add(n);
            if (n is Acornima.Ast.ArrowFunctionExpression { Body: Acornima.Ast.Expression body }) Add(body);
            foreach (var c in n.ChildNodes) Look(c);
        }
    }
}
