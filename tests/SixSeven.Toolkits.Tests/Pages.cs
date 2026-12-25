using System.Reflection;
using SixSeven.Host;

namespace SixSeven.Toolkits.Tests;

/// <summary>Shows the pages of tests/Toolkits. With the variable TOOLKIT_PICTURES, a folder, each is drawn into a file too.</summary>
public abstract class Pages(string assembly) : Desk
{
    protected bool IsOld => assembly == "OldToolkits";

    private static readonly Dictionary<string, Assembly> Known = [];

    protected Type PageType(string name)
    {
        lock (Known)
        {
            if (!Known.TryGetValue(assembly, out var found))
            {
                var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../..", assembly, "debug"));
                Assert.SkipUnless(Directory.Exists(folder), "The pages are built on Windows only.");
                var app = Directory.CreateTempSubdirectory("six-toolkit-").FullName;
                foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    var to = Path.Combine(app, Path.GetRelativePath(folder, f));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(f, to);
                }
                File.WriteAllText(Path.Combine(app, "AddInManifest.xml"), $"""<Knxapp AppId="{assembly}" AddInAssembly="{assembly}.dll" />""");
                var package = AppPackage.Open(app);
                OldFramework.Prepare(package);
                Known[assembly] = found = new AppLoadContext(package).LoadFromAssemblyPath(package.Assembly);
            }
            return found.GetType($"{assembly}.{name}", true)!;
        }
    }

    protected Window Show(string page)
    {
        var w = Show(page, (UserControl)Activator.CreateInstance(PageType(page))!);
        Picture(w, page);
        return w;
    }

    /// <summary>The parts of a kind in an element, with what its templates have made.</summary>
    protected static IEnumerable<T> Parts<T>(DependencyObject root) where T : UIElement
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is T found) yield return found;
            foreach (var below in Parts<T>(c)) yield return below;
        }
    }

    protected static UIElement Part(DependencyObject root, string name) =>
        Parts<FrameworkElement>(root).FirstOrDefault(e => e.Name == name) ?? throw new InvalidOperationException($"No {name} in {string.Join(", ", Parts<FrameworkElement>(root).Select(e => e.Name).Where(n => n.Length > 0))}");

    protected void Picture(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("TOOLKIT_PICTURES") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        if (Picture(w) is { } png) File.WriteAllBytes(Path.Combine(folder, $"{assembly}.{name}.png"), png);
    }
}
