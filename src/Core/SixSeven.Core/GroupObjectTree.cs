using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>The note that ETS makes in a device of its group objects: in channels and folders, as they stand in the tree of the project.</summary>
public static class GroupObjectTree
{
    /// <param name="programId">The program, whose identifier is left out of those of its parts.</param>
    /// <param name="withTexts">Whether the nodes have texts too, as in the files of ETS 5.</param>
    /// <returns>Nothing when the device has no group objects.</returns>
    public static XElement? Build(Shown shown, string programId, XNamespace ns, bool withTexts = false)
    {
        if (shown.Root == null) return null;
        string Short(string id) => id.StartsWith(programId + "_", StringComparison.Ordinal) ? id[(programId.Length + 1)..] : id;

        var root = new XElement(ns + "GroupObjectTree");
        Fill(root, shown.Root);
        return root.HasAttributes || root.HasElements ? root : null;

        void Fill(XElement at, ViewNode from)
        {
            var (objects, nodes) = (new List<string>(), new List<XElement>());
            Collect(from);
            if (objects.Count > 0) at.SetAttributeValue("GroupObjectInstances", string.Join(' ', objects));
            if (nodes.Count > 0) at.Add(new XElement(ns + "Nodes", nodes));

            void Collect(ViewNode n)
            {
                foreach (var c in n.Children)
                {
                    if (c.Kind == "ComObjectRefRef") { if (Short(c.Id) is var o && !objects.Contains(o)) objects.Add(o); continue; }
                    var text = (string?)c.Renamed?.Attribute("Text") ?? c.Read("Text");
                    var type = c.Kind switch { "Channel" when !string.IsNullOrEmpty(text) => "Channel", "ParameterBlock" when c.Is("ShowInComObjectTree") => "Folder", _ => null };
                    if (type == null) { Collect(c); continue; }
                    var node = new XElement(ns + "Node", new XAttribute("Type", type), new XAttribute("RefId", Short(c.Id)), withTexts ? new XAttribute("Text", text ?? "") : null);
                    Fill(node, c);
                    // Folders without group objects are left out, channels are not.
                    if (type == "Channel" || node.HasElements || node.Attribute("GroupObjectInstances") != null) nodes.Add(node);
                }
            }
        }
    }
}
