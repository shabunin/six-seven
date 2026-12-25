using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// What apps keep in a project. Each piece has the identifier of its app and a name, and two apps may use the same name.
/// The element that holds all of them is called like each of them.
/// </summary>
public static class AppData
{
    private const string Element = "AddinData";
    /// <summary>Under this identifier the program keeps notes of its own there, such as what was taken over from a draft. They are no work of anybody.</summary>
    public const string Notes = "6f0c2f4e-3c0b-4d5b-9a53-1f0f5f6f7a21";

    /// <summary>Whether something is such a piece, and not what holds them.</summary>
    public static bool Is(XElement e) => e.Name.LocalName == Element && e.Attribute("AddinId") != null;
    public static bool IsNote(XElement e) => Is(e) && AppOf(e) == Notes;
    /// <summary>Whether something is what holds all the pieces.</summary>
    internal static bool IsHolder(XElement e) => e.Name.LocalName == Element && !Is(e);
    public static string AppOf(XElement data) => (string?)data.Attribute("AddinId") ?? "";
    public static string NameOf(XElement data) => (string?)data.Attribute("Name") ?? "";

    public static IEnumerable<XElement> In(KnxProject file) => file.Information.Element(file.Information.Name.Namespace + Element)?.Elements().Where(Is) ?? [];
    public static XElement? Find(KnxProject file, string app, string name) => In(file).FirstOrDefault(e => AppOf(e) == app && NameOf(e) == name);

    /// <summary>Keeps something under a name that the app has not used yet.</summary>
    /// <param name="text">The data in the letters of base64.</param>
    public static void Add(KnxProject file, string app, string name, string text) =>
        file.Container(file.Information, Element).Add(new XElement(file.Information.Name.Namespace + Element, new XAttribute("AddinId", app), new XAttribute("Name", name), text));

    /// <summary>Takes a piece out, and what holds them all with the last one: ETS writes nothing that is empty there.</summary>
    public static void Remove(XElement data)
    {
        if (data.Parent is not { } around) return;
        data.Remove();
        if (!around.HasElements) around.Remove();
    }
}
