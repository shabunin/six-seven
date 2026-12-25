using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>One change of a project. Turned round, it takes the change back.</summary>
internal abstract class HistoryEdit
{
    /// <summary>It belongs to no step.</summary>
    public bool IsQuiet { get; set; }
    /// <summary>When several things were taken back at once, that was done in rounds, one after the other. It goes in rounds as well the other way.</summary>
    public int Round { get; set; }
    /// <summary>It is the way back from something that was taken back before, as far as that shows again only now.</summary>
    public bool IsRest { get; set; }
    public abstract HistoryEdit Reversed { get; }
    /// <summary>The same once more, for another step or for none.</summary>
    public HistoryEdit Copied() => (HistoryEdit)MemberwiseClone();
}

/// <summary>An attribute has got another value. Null stands for none.</summary>
internal sealed class ValueEdit(XElement of, XName name, string? from, string? to) : HistoryEdit
{
    public readonly XElement Of = of;
    public readonly XName Name = name;
    public readonly string? From = from, To = to;
    /// <summary>It took the place of a value that somebody else had set at the same moment. Whoever has made it did not know of that.</summary>
    public bool IsOver { get; init; }
    public override HistoryEdit Reversed => new ValueEdit(Of, Name, To, From) { IsQuiet = IsQuiet, Round = Round };
}

/// <summary>A part has come into another one, or has gone from it.</summary>
/// <param name="next">What stands behind it there.</param>
/// <param name="copy">What it was like at that moment. There is none of the things that people make and look for, see <see cref="ProjectParts.CopyOf"/>.</param>
internal sealed class PartEdit(XElement around, XNode part, XNode? next, bool hasCome, XElement? copy = null) : HistoryEdit
{
    public readonly XElement Around = around;
    public readonly XNode Part = part;
    public readonly XNode? Next = next;
    public readonly bool HasCome = hasCome;
    public readonly XElement? Copy = copy;
    /// <summary>It was taken out of something that had been deleted together with it, and goes back into that on the way back. That may come again some time.</summary>
    public (XElement Around, XNode? Next)? Was { get; init; }
    public override HistoryEdit Reversed => new PartEdit(Around, Part, Next, !HasCome, Copy) { IsQuiet = IsQuiet, Round = Round, Was = Was };

    /// <summary>Puts it back into what was deleted with it, when it is nowhere else.</summary>
    public void Return()
    {
        if (HasCome || Was is not { } was || Part.Parent != null || was.Around.Document != null) return;
        if (was.Next?.Parent == was.Around) was.Next.AddBeforeSelf(Part); else was.Around.Add(Part);
    }
}

/// <summary>A text was changed where it stands.</summary>
internal sealed class TextEdit(XText of, string from, string to) : HistoryEdit
{
    public readonly XText Of = of;
    public readonly string From = from, To = to;
    public override HistoryEdit Reversed => new TextEdit(Of, To, From) { IsQuiet = IsQuiet, Round = Round };
}

/// <summary>A file of the archive has got other contents. Null stands for no file.</summary>
internal sealed class FileEdit(string name, byte[]? from, byte[]? to) : HistoryEdit
{
    public readonly string Name = name;
    public readonly byte[]? From = from, To = to;
    public override HistoryEdit Reversed => new FileEdit(Name, To, From) { IsQuiet = IsQuiet, Round = Round };
}

/// <summary>Something that neither the documents nor the archive tell of.</summary>
internal sealed class ForeignEdit(Action undo, Action redo) : HistoryEdit
{
    public void Do() => redo();
    public override HistoryEdit Reversed => new ForeignEdit(redo, undo) { IsQuiet = IsQuiet, Round = Round };
}
