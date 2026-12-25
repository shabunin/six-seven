using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using SixSeven.Scripting;

namespace ScriptStudio;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Tell([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Tell(name);
    }
}

/// <summary>A parameter of a script, with what the user has given for it.</summary>
public sealed class Input(ScriptParameter of, string value) : Observable
{
    private string _value = value;
    public ScriptParameter Of { get; } = of;
    public string Label => Of.Text.Length > 0 ? Of.Text : Of.Name;
    public string Hint => Of.IsRequired ? $"{Of.Name} · has to be given" : Of.Name;
    public string Value { get => _value; set { Set(ref _value, value); Tell(nameof(IsOn)); } }
    public bool IsOn { get => _value == "true"; set => Value = value ? "true" : "false"; }
    /// <summary>The name of the file that the value came from.</summary>
    public string File { get => field ?? "No file"; set => Set(ref field, value); }
}

/// <summary>A line at which a script stops. It stays with its line when others are written above.</summary>
public sealed class Break(TextAnchor anchor) : Observable
{
    private bool _isOn = true;
    private string? _condition, _message;
    internal TextAnchor Anchor { get; } = anchor;
    public int Line => Anchor.IsDeleted ? 0 : Anchor.Line;
    public bool IsOn { get => _isOn; set => Set(ref _isOn, value); }
    public string? Condition { get => _condition; set { Set(ref _condition, value); Tell(nameof(Asked)); } }
    public string? Message { get => _message; set { Set(ref _message, value); Tell(nameof(Asked)); } }
    public string Place => $"Line {Line}";
    public string Asked => (Condition == null ? "" : $"when {Condition}") + (Message == null ? "" : $"{(Condition == null ? "" : ", ")}logs {Message}");
}

/// <summary>A script in the editor, with what came of it last.</summary>
public sealed class OpenScript : Observable
{
    /// <summary>What a new script begins with: it does something already, and changes nothing.</summary>
    private const string Template = "/**\n * @name New script\n * What it does.\n */\n\nfor (const device of project.devices) {\n  log(device.address, device.name);\n}\n";

    /// <summary>The text as it is kept, as far as that is known here. Null when it is not kept any more.</summary>
    private string? _saved;
    private ScriptPlace _place;
    private ScriptResult? _result;

    /// <param name="place">Where a new one will be kept.</param>
    public OpenScript(SavedScript? from, ScriptPlace place)
    {
        (_saved, _place) = (from?.Code ?? Template, from?.Place ?? place);
        if (from is { IsSample: false }) (Kept, LastName) = (from, from.Name);
        Origin = from?.Key;
        Document = new(_saved);
        Document.UndoStack.SizeLimit = 1000;
        Document.TextChanged += (_, _) => { Tell(nameof(IsChanged)); Tell(nameof(Title)); };
        ReadHeader();
    }

    public TextDocument Document { get; }
    /// <summary>What it is among the saved scripts. Null for a new one, for a sample, and when it is not there any more.</summary>
    public SavedScript? Kept { get; private set; }
    /// <summary>The name under which it was kept last.</summary>
    public string? LastName { get; private set; }
    /// <summary>The key of the saved script or sample that it was opened from.</summary>
    public string? Origin { get; private set; }
    /// <summary>Where it is kept, or will be when it is saved.</summary>
    public ScriptPlace Place { get => _place; set { Set(ref _place, value); Tell(nameof(Icon)); Tell(nameof(Where)); } }
    public ImageSource Icon => StudioView.IconOf(Place);
    public string Where => (Kept, Place) switch
    {
        (null, ScriptPlace.Sample) => "It comes with the program. When you save it, it is a global script of your own.",
        (null, ScriptPlace.Project) => "Not saved. It will be kept in this project.",
        (null, _) => "Not saved. It will be a global script, for all projects.",
        ({ Path: { } file }, _) => $"A global script, for all projects: {file}",
        _ => "A script of this project. It goes with its file.",
    };
    public bool IsChanged => Document.Text != _saved;
    /// <summary>A new script in which nobody has done anything yet.</summary>
    public bool IsUntouched => Origin == null && Result == null && Breaks.Count == 0 && !IsChanged;
    public string Title => Header.Name ?? LastName ?? "New script";
    public ScriptHeader Header { get; private set; } = new(null, "", []);
    public ObservableCollection<Input> Inputs { get; } = [];
    public ObservableCollection<Break> Breaks { get; } = [];
    public bool HasInputs => Inputs.Count > 0;
    public ScriptResult? Result { get => _result; set => Set(ref _result, value); }

    /// <summary>Makes the script stop at a line, or the next one that does something; or no longer when it does already.</summary>
    public Break? Switch(int line)
    {
        if (ScriptRunner.BreakLine(Document.Text, line) is not { } at) return null;
        foreach (var gone in Breaks.Where(b => b.Line == 0).ToList()) Breaks.Remove(gone);
        if (Breaks.FirstOrDefault(b => b.Line == at) is { } known) { Breaks.Remove(known); return null; }
        var made = new Break(Document.CreateAnchor(Document.GetLineByNumber(at).Offset));
        Breaks.Insert(Breaks.Count(b => b.Line < at), made);
        return made;
    }

    /// <summary>Takes the parameters out of the header. What the user has given for them stays.</summary>
    public void ReadHeader()
    {
        var now = ScriptHeader.Read(Document.Text);
        if (!now.Parameters.SequenceEqual(Header.Parameters, Same))
        {
            var given = Inputs.Where(i => i.Value != (i.Of.Default ?? "")).ToDictionary(i => i.Of.Name);
            Inputs.Clear();
            foreach (var p in now.Parameters) Inputs.Add(given.TryGetValue(p.Name, out var g) && g.Of.Type == p.Type ? new(p, g.Value) { File = g.File } : new(p, p.Default ?? (p.Type == ScriptParameterType.Choice ? p.Choices[0] : "")));
        }
        Header = now;
        Tell(nameof(Header));
        Tell(nameof(Title));
        Tell(nameof(HasInputs));
    }

    private static readonly IEqualityComparer<ScriptParameter> Same = EqualityComparer<ScriptParameter>.Create((a, b) => a!.Name == b!.Name && a.Type == b.Type && a.Default == b.Default && a.Text == b.Text && a.Choices.SequenceEqual(b.Choices));

    // ------------------------------------------------------------ where it is kept

    /// <summary>Whether a saved script is the one that is open here.</summary>
    public bool IsIn(SavedScript s) => Kept is { } k ? s.Is(k) : s.Key == Origin && s.IsSample == (Place == ScriptPlace.Sample);
    /// <summary>Whether what is kept now is what this one was opened from or saved as.</summary>
    public bool Knows(SavedScript now) => now.Code == _saved;

    public void Saved(SavedScript s)
    {
        _saved = s.Code;
        Keep(s);
    }

    private void Keep(SavedScript? s)
    {
        Kept = s;
        if (s != null) (LastName, Origin, Place) = (s.Name, s.Key, s.Place);
        foreach (var name in new[] { nameof(IsChanged), nameof(Title), nameof(Where) }) Tell(name);
    }

    /// <summary>
    /// It may have changed where it is kept: somebody else has saved it, or undo has taken something back. The text goes along,
    /// unless somebody has written in it here.
    /// </summary>
    /// <returns>True when that is so for the first time, and there are two of them now.</returns>
    public bool Follow(SavedScript? now)
    {
        if (LastName == null) return false;
        var (isOwn, isNew) = (IsChanged, now != null && now.Code != Kept?.Code);
        if (now == null) _saved = null;
        else if (!isOwn || Document.Text == now.Code)
        {
            Put(now.Code);
            _saved = now.Code;
        }
        if (Kept != now) Keep(now);
        return isNew && _saved != now!.Code && _saved != null;
    }

    /// <summary>It has another name now, and maybe another one in its header. What is not saved stays.</summary>
    public void Renamed(SavedScript was, SavedScript now)
    {
        if (!IsChanged) Put(now.Code);
        else if (now.Header.Name is { } name && ScriptHeader.NameIn(Document.Text) is var (at, length)) Document.Replace(at, length, name);
        if (Knows(was)) _saved = now.Code;
        Keep(now);
        ReadHeader();
    }

    /// <summary>Changes only the part of the text that is another one, so the caret and the breakpoints stay where they are.</summary>
    private void Put(string text)
    {
        var old = Document.Text;
        var (from, end, most) = (0, 0, Math.Min(old.Length, text.Length));
        while (from < most && old[from] == text[from]) from++;
        while (end < most - from && old[^(end + 1)] == text[^(end + 1)]) end++;
        if (old.Length != text.Length || from < most) Document.Replace(from, old.Length - from - end, text[from..^end]);
        ReadHeader();
    }

    public Dictionary<string, object?> Parameters() => Inputs.Where(i => !i.Of.IsRequired || i.Value.Length > 0).ToDictionary(i => i.Of.Name, i => (object?)i.Value);
}

/// <summary>A change in the list of what a script does.</summary>
public sealed class ChangeRow(SixSeven.Scripting.Api.ScriptChange of)
{
    public string Sign => of.Kind.ToString() switch { "Add" => "+", "Remove" => "−", "Link" => "⇄", "Unlink" => "⇎", "Move" => "→", "Send" => "↗", _ => "~" };
    public string Colour => of.Kind.ToString() switch { "Add" => "Added", "Remove" => "Removed", "Link" or "Unlink" or "Move" => "Linked", _ => "Changed" };
    public string Kind => of.What.Split(' ', 2)[0] switch { "GroupAddress" => "Group address", var k => k };
    /// <summary>A room is told by its own name first, since the end of a long way is what does not fit.</summary>
    public string What => Room is (var name, _) ? name : Name;
    public string Detail => Room is (_, var place) ? $"in {place}" : of.Detail;
    public string Whole => Name;
    private string Name => of.What.Split(' ', 2) is [_, var name] ? name : "";
    private (string Name, string Place)? Room => Kind == "Space" && of.Detail.Length == 0 && Name.LastIndexOf('/') is var i and > 0 ? (Name[(i + 1)..], Name[..i]) : null;
}
