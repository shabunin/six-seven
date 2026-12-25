using System.Collections.ObjectModel;
using System.Xml.Linq;
using Tree = SixSeven.Core.GroupObjectTree;

// The group objects of a device as ETS shows them: in channels, and in folders for some pages of its parameters.
namespace Knx.Ets.Sdk.Project
{
    public sealed partial class Folder
    {
        internal Device Of { get; init; } = null!;
        internal IGroupObjectTreeElement? Within { get; init; }
        public Device Parent => Of;
        public IGroupObjectTreeElement ParentTreeElement => Within!;
        public string ParameterBlockId { get; internal init; } = "";
        public string Text { get; internal init; } = "";
        public string Icon => (string?)(Of.Program is { } p ? XmlNames.Select(p.Xml, "Dynamic//ParameterBlock").FirstOrDefault(b => (string?)b.Attribute("Id") == ParameterBlockId) : null)?.Attribute("Icon") ?? "";
        public ObservableCollection<IGroupObjectTreeElement> ChildGroupTreeElements { get; } = [];
        public override string ToString() => Text;
        // The tree is made anew when something in the device changes, and the folders in it are still the same ones.
        public override bool Equals(object? obj) => obj is Folder f && f.Of == Of && f.ParameterBlockId == ParameterBlockId;
        public override int GetHashCode() => ParameterBlockId.GetHashCode(StringComparison.Ordinal);
    }

    public partial class GroupObjectTree
    {
        internal Device Of { get; init; } = null!;
        public Device Parent => Of;

        private object? _for;
        private List<IGroupObjectTreeElement> _top = [];
        private readonly Dictionary<IGroupObjectTreeElement, List<IGroupObjectTreeElement>> _children = [];
        private readonly Dictionary<IGroupObjectTreeElement, IGroupObjectTreeElement> _parents = [];

        /// <summary>What is in no channel and no folder stands at the end.</summary>
        public ObservableCollection<IGroupObjectTreeElement> TreeElements { get { Build(); return [.. _top]; } }
        internal IGroupObjectTreeElement? ParentOf(IGroupObjectTreeElement o) { Build(); return _parents.GetValueOrDefault(o); }
        internal IEnumerable<IGroupObjectTreeElement> ChildrenOf(IGroupObjectTreeElement o) { Build(); return _children.GetValueOrDefault(o) ?? []; }

        private void Build()
        {
            var shown = Of.Shown;
            if (ReferenceEquals(_for, shown)) return;
            _for = shown;
            _children.Clear();
            _parents.Clear();
            // Without the program there is the note that ETS made.
            var tree = Of.Program is { } p ? Tree.Build(shown, p.Id, Of.Model.Ns, true) : Of.Xml.Element(Of.Model.Ns + "GroupObjectTree");
            _top = tree == null ? [.. Of.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>()] : Fill(tree, null);

            List<IGroupObjectTreeElement> Fill(XElement at, IGroupObjectTreeElement? parent)
            {
                var all = new List<IGroupObjectTreeElement>();
                foreach (var node in at.Element(at.Name.Namespace + "Nodes")?.Elements() ?? [])
                {
                    var id = Of.FullId((string?)node.Attribute("RefId") ?? "");
                    IGroupObjectTreeElement? made = (string?)node.Attribute("Type") == "Channel" ? Of.ChannelInstances.Of<ChannelInstance>().FirstOrDefault(c => c.RefId == id)
                        : new Folder { Of = Of, Within = parent, ParameterBlockId = id, Text = (string?)node.Attribute("Text") ?? "" };
                    // A channel that nothing is known of does not hide what is in it.
                    if (made == null) { all.AddRange(Fill(node, parent)); continue; }
                    Put(made);
                    _children[made] = Fill(node, made);
                    if (made is Folder f) foreach (var c in _children[made]) f.ChildGroupTreeElements.Add(c);
                }
                foreach (var o in ((string?)at.Attribute("GroupObjectInstances") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Of.Object).OrderBy(o => o.Number)) Put(o);
                return all;

                void Put(IGroupObjectTreeElement e) { all.Add(e); if (parent != null) _parents[e] = parent; }
            }
        }
    }
}
