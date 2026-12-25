using System.Windows;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

// The catalog stands beside the trees. What is chosen in the tree that was used last tells where new devices go.
public sealed partial class ProjectView
{
    private WorkPanel? _lastTree;
    /// <summary>The panel with a tree that was used last in this view. Null: that of the project.</summary>
    private WorkPanel? LastTree => _lastTree is { IsOpen: true } last && _panels.Contains(last) ? last : null;
    private (ProjectWorkspace Model, int Version, IReadOnlyList<CatalogEntry> Entries)? _ownProducts;

    /// <summary>Gives a catalog the products of this window, and makes it add devices to the project.</summary>
    private void Equip(CatalogView view)
    {
        view.Library = _library;
        view.Templates = _templates;
        view.Wanted += (product, count) => Try(() => AddDevices(product, count, CatalogTarget));
        view.IsVisibleChanged += (_, _) => Tell(view);
        Dragging.AttachProducts(view.Products, this, () => _model, product => new(product.Name, target =>
        {
            AddDevices(product, view.Amount, target);
            view.Used(product);
        }));
    }

    /// <summary>Where new devices from the catalog go.</summary>
    private object? CatalogTarget
    {
        get
        {
            var tree = LastTree ?? (ProjectPanel.IsOpen ? null : _panels.Find(p => p.Project != null));
            return tree?.Project is { } pane ? pane.Target : Target;
        }
    }

    /// <summary>The products of the project. They are read again only when it has changed.</summary>
    private IReadOnlyList<CatalogEntry> OwnProducts(ProjectWorkspace m)
    {
        if (_ownProducts is not { } known || known.Model != m || known.Version != m.Version)
            _ownProducts = known = (m, m.Version, [.. new ProductDatabase(m.File.Archive).Entries()]);
        return known.Entries;
    }

    /// <summary>Tells the catalogs that are seen what is in the project, and where new devices go.</summary>
    private void TellCatalogs()
    {
        Tell(Catalog);
        foreach (var panel in _panels) if (panel.Catalog is { } view) Tell(view);
    }

    private void Tell(CatalogView view)
    {
        if (!view.IsVisible || _restoring) return;
        if (_model is not { } m) { _ownProducts = null; view.Set([], null); return; }
        string where;
        try
        {
            var target = CatalogTarget;
            var line = Workbench.LineFor(target, m);
            where = target is BuildingPart or Trade ? $"{((DomObject)target).Read("Name")} ({line.AddressString})" : line.ToString();
        }
        catch (ValueException) { where = "the project"; }
        view.Set(OwnProducts(m), where);
    }
}
