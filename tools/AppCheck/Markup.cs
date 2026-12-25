using System.Reflection.Metadata;
using System.Resources;
using System.Text;
using System.Windows;

namespace SixSeven.AppCheck;

/// <summary>Finds the types and properties of WPF that the compiled markup of an assembly names.</summary>
internal static class Markup
{
    // What follows the number of a record, where that is always the same; -1: the size is written there.
    private static readonly int[] Sizes =
    [
        0, 6, 0, 3, 0, -1, -1, 2, 0, 2, 0, 2, 0, 2, 0, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, 0, -1, -1, -1, -1, -1, -1, 4, 4, 6, -1, 4, -1, 9, 9, 0, 0, 0, 2, 4, 2, -2, 3, 0, 2, -1, -1, 8, 4, 3, 4,
    ];

    /// <summary>Gives what is missing, each with the kind of thing it is.</summary>
    public static IEnumerable<(string What, string How)> Missing(Library library) => Names(library).Missing;

    /// <summary>The same, and the members that are there, with the type that has them; a type alone has no member.</summary>
    public static (HashSet<(string What, string How)> Missing, HashSet<(string Type, string? Member)> Used) Names(Library library)
    {
        var (missing, used) = (new HashSet<(string, string)>(), new HashSet<(string, string?)>());
        foreach (var page in Pages(library)) Read(page, missing, used);
        return (missing, used);
    }

    private static IEnumerable<byte[]> Pages(Library library)
    {
        var r = library.Reader;
        foreach (var h in r.ManifestResources)
        {
            var res = r.GetManifestResource(h);
            if (!res.Implementation.IsNil || !r.GetString(res.Name).EndsWith(".g.resources", StringComparison.Ordinal)) continue;
            var data = Packed(library, (int)res.Offset);
            using var all = new ResourceReader(new MemoryStream(data));
            var e = all.GetEnumerator();
            while (e.MoveNext())
                if (((string)e.Key).EndsWith(".baml", StringComparison.OrdinalIgnoreCase) && e.Value is Stream s)
                {
                    var m = new MemoryStream();
                    s.CopyTo(m);
                    yield return m.ToArray();
                }
        }
    }

    private static byte[] Packed(Library library, int from)
    {
        var at = library.Resources[from..];
        return at.Slice(4, BitConverter.ToInt32(at)).ToArray();
    }

    private static void Read(byte[] page, HashSet<(string, string)> missing, HashSet<(string, string?)> used)
    {
        using var b = new BinaryReader(new MemoryStream(page), Encoding.UTF8);
        b.BaseStream.Position = 28;
        var assemblies = new Dictionary<short, string>();
        var types = new Dictionary<short, (string Name, string Assembly)>();
        var attributes = new Dictionary<short, (short Owner, string Name)>();

        // Null for a type that is not one of WPF.
        (string Name, Type? Type)? TypeOf(short id)
        {
            if (id < 0) return BamlKnown.Types[-id - 1] is var known && (Type.GetType("System." + known) ?? typeof(System.ComponentModel.TypeConverter).Assembly.GetType("System.ComponentModel." + known)) is { } net ? (known, net) : (known, Layer.Find(known));
            if (!types.TryGetValue(id, out var t) || t.Assembly is not ("PresentationFramework" or "PresentationCore" or "WindowsBase" or "System.Xaml")) return null;
            var simple = t.Name[(t.Name.LastIndexOf('.') + 1)..];
            return (t.Name, Layer.FindFull(t.Name) ?? Layer.Find(simple));
        }

        void UseType(short id)
        {
            if (TypeOf(id) is not { } t) return;
            if (t.Type == null) missing.Add(($"markup: {t.Name}", "type"));
            else used.Add((t.Type.FullName!, null));
        }

        void UseAttribute(short id)
        {
            (string Name, Type? Type)? owner;
            string name;
            if (id < 0) { var p = BamlKnown.Properties[-id - 1].Split('.'); (owner, name) = ((p[0], Layer.Find(p[0])), p[1]); }
            else if (attributes.TryGetValue(id, out var a)) (owner, name) = (TypeOf(a.Owner), a.Name);
            else return;
            if (owner is not { } o) return;
            if (o.Type == null) missing.Add(($"markup: {o.Name}.{name}", "member of a missing type"));
            else if (!Layer.Has(o.Type, name)) missing.Add(($"markup: {o.Name}.{name}", "member"));
            else used.Add((o.Type.FullName!, name));
        }

        while (b.BaseStream.Position < page.Length)
        {
            var kind = b.ReadByte();
            var from = b.BaseStream.Position;
            var end = Sizes[kind] switch { -1 => from + b.Read7BitEncodedInt(), -2 => throw new NotSupportedException("A named element"), var n => from + n };
            switch (kind)
            {
                case 28: assemblies[b.ReadInt16()] = new System.Reflection.AssemblyName(b.ReadString()).Name!; break;
                case 29 or 30: { var id = b.ReadInt16(); var a = (short)(b.ReadInt16() & 0xFFF); types[id] = (b.ReadString(), a < 0 ? "PresentationFramework" : assemblies.GetValueOrDefault(a) ?? ""); break; }
                case 31: { var id = b.ReadInt16(); var owner = b.ReadInt16(); b.ReadByte(); attributes[id] = (owner, b.ReadString()); break; }
                case 3 or 39 or 40 or 44 or 48: UseType(b.ReadInt16()); break;
                case 5 or 6 or 7 or 9 or 11 or 13 or 33 or 36 or 56:
                    UseAttribute(b.ReadInt16());
                    if (kind == 6 && b.ReadInt16() is 137) UseAttribute(b.ReadInt16());
                    break;
                case 34: UseAttribute(b.ReadInt16()); UseType(b.ReadInt16()); break;
                case 35:
                    UseAttribute(b.ReadInt16());
                    var extension = b.ReadInt16();
                    var value = b.ReadInt16();
                    if ((extension & 0xFFF) == 634 || (extension & 0x2000) != 0 && value > 0 || (extension & 0xFFF) == 602 && value > 0) UseAttribute(value);
                    else if ((extension & 0xFFF) == 691 || (extension & 0x4000) != 0) UseType(value);
                    break;
                case 55: { var flags = b.ReadByte(); var v = b.ReadInt16(); if ((flags & 1) != 0) UseType(v); break; }
            }
            b.BaseStream.Position = end;
        }
    }
}
