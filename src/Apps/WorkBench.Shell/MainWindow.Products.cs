using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

// Products from elsewhere: from the product databases, and from other projects that are open beside this one.
public sealed partial class ProjectView
{
    private readonly List<ProjectWorkspace> _beside = [];
    private readonly Dictionary<string, WeakReference<ProjectWorkspace>> _databases = new(StringComparer.Ordinal);

    IEnumerable<ProjectWorkspace> IShellCallbacks.Others => _beside;
    IReadOnlyList<CatalogEntry> IShellCallbacks.Library => _library.Entries;

    ProjectWorkspace IShellCallbacks.Products(string file)
    {
        lock (_databases)
        {
            if (_databases.TryGetValue(file, out var known) && known.TryGetTarget(out var model)) return model;
            model = new ProjectWorkspace(KnxProject.Around(KnxArchive.Open(file))) { Language = _model?.Language ?? System.Globalization.CultureInfo.CurrentUICulture };
            _databases[file] = new(model);
            return model;
        }
    }

    bool IShellCallbacks.AddProducts(IReadOnlyList<string> files)
    {
        try { return _library.Import(files); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write("Catalog", "ERROR", e.Message);
            return false;
        }
    }

    // ------------------------------------------------------------ projects beside this one

    private void FillBesideMenu() => Refill(BesideMenu, PutBesideMenu);

    private void PutBesideMenu()
    {
        void Put(string header, Action work)
        {
            var i = new MenuItem { Header = header };
            i.Click += (_, _) => Try(work);
            BesideMenu.Items.Add(i);
        }
        Put("_Open another project…", () =>
        {
            var ask = new OpenFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", Title = "Open another project beside this one" };
            if (ask.ShowDialog(Frame) == true) OpenBeside(ask.FileName);
        });
        if (_beside.Count > 0) BesideMenu.Items.Add(new Separator());
        foreach (var m in _beside.ToList()) Put($"Close {m.File.Name.Replace("_", "__", StringComparison.Ordinal)}", () => { _beside.Remove(m); m.File.Dispose(); });
    }

    /// <summary>Opens a project only for its products: apps can look at them and bring them into the project that is worked on.</summary>
    internal void OpenBeside(string path)
    {
        if (_beside.Any(m => m.File.Path == System.IO.Path.GetFullPath(path))) return;
        if (Unlock(System.IO.Path.GetFileName(path), password => KnxProject.Open(path, password), path) is not { } file) return;
        _beside.Add(new ProjectWorkspace(file) { Language = _model?.Language ?? System.Globalization.CultureInfo.CurrentUICulture });
        Word.Text = $"{file.Name} is open beside this project. Apps can take products from it.";
    }
}
