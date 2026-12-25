using System.Globalization;
using Knx.Ets.Sdk;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

/// <summary>Something that scripts work with.</summary>
internal abstract class ApiObject(Scope scope)
{
    /// <summary>The object of JavaScript that stands for it.</summary>
    internal object? Face;
    internal Scope Scope { get; } = scope;
    /// <summary>What it is and which one: Device 1.1.5 Switch.</summary>
    internal virtual string Label => ToString()!;

    internal static string Show(object? value) => value switch
    {
        null => "nothing",
        string s => $"\"{Near.Short(s, 80)}\"",
        bool b => b ? "yes" : "no",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>Sets something, when it is another than before, and notes it.</summary>
    protected void Change<T>(string what, T old, T now, Action set)
    {
        if (EqualityComparer<T>.Default.Equals(old, now)) return;
        var label = Label;
        set();
        Scope.Note(ChangeKind.Change, label, $"{what}: {Show(old)} → {Show(now)}");
    }

    protected static string Named(string? text)
    {
        text ??= "";
        return text.Length <= 255 ? text : throw new ScriptMistake($"A name has at most 255 letters, and this one has {text.Length}: {Near.Short(text, 40)}");
    }
}

/// <summary>Something that scripts work with, and that is a part of the project.</summary>
internal abstract class ApiObject<T>(Scope scope, T dom) : ApiObject(scope) where T : DomObject
{
    private string? _gone;

    internal T Dom => _gone == null ? dom : throw new ScriptMistake($"{_gone} has been removed.");

    [Doc("Its identifier in the project. It stays the same for as long as it is there.")]
    public string Id => Dom.Id;

    /// <summary>Takes it out of the project, and out of use.</summary>
    protected void Gone(Action remove)
    {
        var label = Label;
        remove();
        Scope.Note(ChangeKind.Remove, label);
        _gone = label;
    }

    internal override string Label => $"{ApiType.NameOf(GetType())} {this}";
}
