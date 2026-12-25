using System.Collections.ObjectModel;
using System.Windows.Media;
using Knx.Ets.Common.Resources.Enumerations;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>One line in the tree of the project.</summary>
public sealed class ProjectNode : Observable
{
    private string _text = "";
    private IReadOnlyList<Person> _people = [];
    private EtsImageResource _icon;
    private bool _isExpanded, _isSelected, _isMarked;
    private int? _count;

    internal ProjectNode(object key) => Key = key;

    /// <summary>The object that the line stands for, or the part of the tree, as a <see cref="Place"/>, or a search folder.</summary>
    public object Key { get; }
    public DomObject? Target => Key as DomObject;
    public string Text { get => _text; internal set => Set(ref _text, value); }
    /// <summary>Who else in the session is here.</summary>
    public IReadOnlyList<Person> People { get => _people; internal set { if (!_people.SequenceEqual(value)) Set(ref _people, value); } }
    internal IEnumerable<ProjectNode> All => Children.SelectMany(c => c.All).Prepend(this);
    public ImageSource Icon => Key is SearchFolders ? Icons.Search : Key is BuildingPart b ? EtsIcons.Of(b.Type) : EtsIcons.Tree(_icon);
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    /// <summary>It is one of several lines that are chosen together.</summary>
    public bool IsMarked { get => _isMarked; internal set => Set(ref _isMarked, value); }
    /// <summary>How many things a search folder has found.</summary>
    public int? Count { get => _count; private set { if (_count == value) return; _count = value; Raise(nameof(Count)); } }
    /// <summary>What a search folder has found.</summary>
    internal IReadOnlyList<DomObject> Found { get; private set; } = [];
    public ObservableCollection<ProjectNode> Children { get; } = [];
    public override string ToString() => Text;

    /// <summary>Shows who else is where in a tree.</summary>
    /// <param name="there">The people by what they have chosen.</param>
    internal static void Show(IEnumerable<ProjectNode> tree, ILookup<string, Person>? there)
    {
        // A line that is closed stands for those below it.
        List<Person> Mark(ProjectNode n)
        {
            var own = there != null && n.Target?.Id is { Length: > 0 } id ? there[id].ToList() : [];
            var below = n.Children.SelectMany(Mark).ToList();
            // A search folder has only found them, and nobody is in there.
            if (n.Key is SearchFolders or SearchFolder) below = [];
            n.People = n.IsExpanded || below.Count == 0 ? own : [.. own.Concat(below).Distinct()];
            return own.Count == 0 ? below : [.. below.Concat(own).Distinct()];
        }
        foreach (var n in tree) _ = Mark(n);
    }

    internal void Update(Wanted w)
    {
        Text = w.Text;
        if (_icon != w.Icon) { _icon = w.Icon; Raise(nameof(Icon)); }
        if (w is FolderWanted f) (Found, Count) = (f.Found, f.Found.Count);
        ProjectTree.Fit(Children, w.Children);
    }
}

/// <summary>The line above the search folders.</summary>
public sealed record SearchFolders;

/// <summary>What a search folder collects.</summary>
public enum FolderKind { Cabinets, DownloadRequired, WithoutRoom, WithoutLine, Commented, NotAssigned, Used }

/// <summary>A folder that is always filled with what fits its question.</summary>
public sealed record SearchFolder(FolderKind Kind)
{
    public bool IsForGroups => Kind is FolderKind.Commented or FolderKind.NotAssigned or FolderKind.Used;
}

internal sealed class FolderWanted(FolderKind kind, string text, IReadOnlyList<DomObject> found, List<Wanted> children) : Wanted(new SearchFolder(kind), text, EtsImageResource.Folder, children)
{
    public IReadOnlyList<DomObject> Found { get; } = found;
}

/// <summary>The project as a tree: topology, group addresses, buildings and trades.</summary>
internal static partial class ProjectTree
{
    /// <summary>The tree with the search folders above it.</summary>
    /// <param name="part">The part that is shown, which tells what folders there are; null for all of them.</param>
    public static List<Wanted> WithFolders(Project p, Part? part) => part == Part.Trades ? Of(p) : [new(new SearchFolders(), "Search Folders", EtsImageResource.Folder, Folders(p, part)), .. Of(p)];

    private static List<Wanted> Folders(Project p, Part? part)
    {
        var sites = p.Installations.OfType<Installation>().ToList();
        var folders = new List<Wanted>();
        if (part != Part.GroupAddresses)
        {
            var devices = sites.SelectMany(i => i.AllDevices.OfType<Device>()).OrderBy(d => d.IndividualAddress).ToList();
            if (part != Part.Topology) folders.Add(new FolderWanted(FolderKind.Cabinets, "Cabinets", [.. sites.SelectMany(i => i.Buildings.OfType<BuildingPart>()).SelectMany(AndBelow).Where(b => b.Type == BuildingPartType.DistributionBoard)], []));
            AddDevices(FolderKind.DownloadRequired, "Download required", devices.Where(NeedsDownload));
            if (part != Part.Topology) AddDevices(FolderKind.WithoutRoom, "Not assigned to a room", devices.Where(d => d.Building == null));
            if (part != Part.Buildings) AddDevices(FolderKind.WithoutLine, "Not assigned to a line", sites.SelectMany(i => i.UnassignedDevices.OfType<Device>()));
        }
        if (part is null or Part.GroupAddresses)
        {
            var groups = sites.SelectMany(i => i.AllGroupAddresses.OfType<GroupAddress>()).OrderBy(g => g.Address).ToLookup(g => g.IsConnected);
            folders.Add(new FolderWanted(FolderKind.Commented, "Addresses marked with comments", [.. groups.SelectMany(g => g).Where(g => g.Comment.Length > 0).OrderBy(g => g.Address)], []));
            folders.Add(new FolderWanted(FolderKind.NotAssigned, "Addresses not assigned", [.. groups[false]], []));
            folders.Add(new FolderWanted(FolderKind.Used, "Groups Used", [.. groups[true]], []));
        }
        return folders;

        void AddDevices(FolderKind kind, string text, IEnumerable<Device> found)
        {
            var all = found.ToList();
            folders.Add(new FolderWanted(kind, text, all, [.. all.Select(Of)]));
        }
        static IEnumerable<BuildingPart> AndBelow(BuildingPart b) => b.BuildingParts.OfType<BuildingPart>().SelectMany(AndBelow).Prepend(b);
    }

    /// <summary>Whether a device does not have what the project has for it.</summary>
    public static bool NeedsDownload(Device d) => !d.IndividualAddressLoaded || !d.ApplicationProgramLoaded || !d.ParametersLoaded || !d.CommunicationPartLoaded
        || !d.MediumConfigLoaded && SixSeven.Core.IpSettings.IsFor(d.Workspace().File, d.Element());

    /// <summary>Makes the lines be as wanted. Those that stay keep what the user sees of them: open or closed, and selected.</summary>
    public static void Fit(ObservableCollection<ProjectNode> lines, List<Wanted> wanted)
    {
        var known = lines.ToDictionary(l => l.Key);
        var keep = wanted.Select(w => w.Key).ToHashSet();
        for (var i = lines.Count - 1; i >= 0; i--) if (!keep.Contains(lines[i].Key)) lines.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (!known.TryGetValue(wanted[i].Key, out var line)) lines.Insert(i, line = new ProjectNode(wanted[i].Key));
            else if (lines[i] != line) lines.Move(lines.IndexOf(line), i);
            line.Update(wanted[i]);
        }
    }
}
