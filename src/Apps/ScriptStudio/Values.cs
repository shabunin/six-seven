using SixSeven.Scripting;

namespace ScriptStudio;

/// <summary>A value in a tree. What it consists of is looked for when it is opened.</summary>
public sealed class ValueNode : Observable
{
    private readonly ScriptValue? _value;
    private readonly HashSet<string> _open;
    private readonly string _path;
    private bool _isExpanded;
    private IReadOnlyList<ValueNode>? _children;

    /// <param name="open">The paths of those that were opened, so that they are open again after the next step.</param>
    public ValueNode(ScriptValue value, HashSet<string> open, string path = "", string? name = null)
    {
        (_value, _open, Name) = (value, open, name ?? value.Name);
        _path = $"{path}/{Name}";
        _isExpanded = value.HasMembers && open.Contains(_path);
    }

    /// <summary>A heading with values below it.</summary>
    public ValueNode(string name, IReadOnlyList<ScriptValue> values, HashSet<string> open)
    {
        (_open, Name, _path, _isExpanded) = (open, name, name, true);
        _children = [.. values.Select(v => new ValueNode(v, open, name))];
    }

    public string Name { get; }
    public string Text => _value?.Text ?? "";
    public bool IsHeading => _value == null;
    public string Between => IsHeading || Name.Length == 0 ? "" : ": ";
    public ValueKind Kind => _value?.Kind ?? ValueKind.Nothing;
    public bool HasChildren => _value?.HasMembers ?? true;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (value) _open.Add(_path); else _open.Remove(_path);
            Set(ref _isExpanded, value);
            Tell(nameof(Children));
        }
    }

    // Until it is opened one empty line says that there is something.
    private static readonly ValueNode[] Something = [new("", [], [])];
    public IReadOnlyList<ValueNode> Children => _children ?? (!HasChildren ? [] : !_isExpanded ? Something : _children = [.. _value!.Members().Select(m => new ValueNode(m, _open, _path))]);
}

public enum RowKind { Run, Input, Info, Warning, Error, Result, Change }

/// <summary>A line of the console.</summary>
public sealed class ConsoleRow(RowKind kind, string text, ScriptValue? value = null)
{
    public RowKind Kind { get; } = kind;
    public string Sign => Kind switch { RowKind.Run => "▶", RowKind.Input => "›", RowKind.Result => "‹", RowKind.Warning => "!", RowKind.Error => "×", RowKind.Change => "~", _ => "" };
    public string Text { get; } = text;
    /// <summary>The value as a tree, when there is something in it.</summary>
    public IReadOnlyList<ValueNode>? Nodes { get; } = value is { HasMembers: true } ? [new(value, [])] : null;
    public bool IsTree => Nodes != null;
}
