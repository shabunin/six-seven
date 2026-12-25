using System.Windows;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

// Build the index only on demand. Typing in the search box never reopens a product catalog.
internal sealed record SearchHit(DomObject Target, string Address, string Name, string Detail,
    string State, bool Review, bool Pending, string Terms)
{
    internal static HashSet<ushort> Duplicates(IEnumerable<Device> devices) =>
        devices.Select(d => d.IndividualAddress).OfType<ushort>().GroupBy(a => a)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

    internal static string? Issue(Device device, HashSet<ushort> duplicates)
    {
        if (device.IndividualAddress is not { } address) return "No address";
        if (duplicates.Contains(address)) return "Duplicate address";
        if (device.Hardware2Program?.ApplicationProgram == null) return "Missing application";
        return null;
    }

    internal static IEnumerable<SearchHit> Index(Project project)
    {
        static string Join(params string?[] parts) => string.Join("  /  ", parts.Where(s => !string.IsNullOrWhiteSpace(s)));
        foreach (var installation in project.Installations.Of<Installation>())
        {
            var site = project.Installations.Count > 1 ? installation.Name : null;
            var devices = installation.AllDevices.Of<Device>().ToArray();
            var duplicates = Duplicates(devices);
            foreach (var d in devices.OrderBy(d => d.IndividualAddress))
            {
                var issue = Issue(d, duplicates);
                var pending = ProjectTree.NeedsDownload(d);
                var state = issue ?? (pending ? "Pending download" : "Loaded");
                var detail = Join(site, d.Building?.Name, d.Product?.OrderNumber, d.Product?.Text);
                var name = ProjectTree.NameOf(d);
                yield return new(d, d.IndividualAddressString, name, detail, state, issue != null, issue == null && pending,
                    Join(d.IndividualAddressString, name, detail, d.Description, d.Hardware2Program?.ApplicationProgram?.Name, state));
            }
            foreach (var g in installation.AllGroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address))
            {
                var linked = g.IsConnected;
                var detail = Join(site, Tables.NameOf(g.DatapointTypeObject), g.Description);
                var state = linked ? "Linked" : "No links";
                yield return new(g, g.AddressString, g.Name, detail, state, !linked, false,
                    Join(g.AddressString, g.Name, detail, state));
            }
        }
    }

    public override string ToString() => $"{Address} {Name}";
}

public sealed partial class ProjectView
{
    private SearchHit[]? _search;

    /// <summary>Makes a panel's search know this project. All of them look into one index.</summary>
    private SearchView MakeSearch() => new()
    {
        Index = () => _model == null ? [] : _search ??= [.. SearchHit.Index(_model.Project)],
        Visit = VisitHit,
        Chosen = UpdateCheckButton,
    };

    /// <summary>What is found is not what was found before the project was changed.</summary>
    private void InvalidateSearch()
    {
        _search = null;
        foreach (var panel in _panels) panel.Search?.Renew();
    }

    private void FindProject(object sender, RoutedEventArgs e) { if (_model != null) ShowTool(SearchKind); }

    /// <summary>Looks for something in the whole project.</summary>
    private void FindProject(string text, int scope = SearchView.Everything)
    {
        if (_model != null) ShowTool(SearchKind).Search!.Find(text, scope);
    }

    private void VisitHit(SearchHit hit)
    {
        if (_model == null || hit.Target.Workspace() != _model) return;
        VisitFromPanel(hit.Target);
        Tree.Focus();
    }
}
