using System.Text;
using System.Text.RegularExpressions;

namespace SixSeven.AppCheck;

/// <summary>What is missing, sorted by the work that brings it, as a page to read. The numbers go down as the work goes on.</summary>
internal static class Summary
{
    private sealed record Theme(string Name, Func<Report.Use, string, bool> Holds);

    private static Theme ByName(string name, string pattern) { var r = new Regex(pattern); return new(name, (_, n) => r.IsMatch(n)); }
    private static Theme ByAssembly(string name, string pattern) { var r = new Regex(pattern); return new(name, (u, _) => r.IsMatch(u.Assembly) || r.IsMatch(u.Home)); }
    private static bool IsWpf(Report.Use u) => u.Assembly is "markup" or "System.AddIn" or "WindowsBase" or "PresentationCore" or "PresentationFramework" or "System.Xaml";

    // The first one that holds counts.
    private static readonly Theme[] Themes =
    [
        ByName("SDK: bus", @"Sdk\.Network\.(?!ImageSegment|ResourceLocation)|Root\.(CreateDevice|CreateNetwork|CreateSync|CreateAsync|CreateGroup|StartDownload|StartUnload|ReadDeviceInfo|ResetDevice|IsConnectionAvailable|CancelPending)|OnOnlineOperations"),
        ByAssembly("SDK: the rest", @"^Knx\."),
        ByAssembly("Windows Forms", @"^System\.Windows\.Forms$|^WindowsFormsIntegration$"),
        ByAssembly("WCF", @"^System\.ServiceModel"),
        ByAssembly("Packages of .NET", @"^System\.(Security\.(Permissions|Cryptography\.Pkcs)|CodeDom|Management|Runtime\.Caching|Windows\.Extensions|Diagnostics\.PerformanceCounter|Data\.OleDb|ServiceProcess\.|IO\.Ports|ComponentModel\.Composition)"),
        new("Documents and printing", (u, n) => u.Assembly is "ReachFramework" or "System.Printing" || Regex.IsMatch(n, @"PrintDialog|Paginator|DocumentViewer|FixedDocument|FixedPage|PageContent|FlowDocument|Documents\.(Block|Table|Section|List|Paragraph|Figure|Floater|TextRange|TextPointer|TextSelection|EditingCommands|Page)|RichTextBox|ContainerVisual|DocumentPage")),
        ByAssembly("Automation", "^UIAutomation"),
        new("Stand-ins for .NET Framework", (u, _) => !IsWpf(u)),
        ByName("WPF: makes no difference", @"AddInAttribute|CacheOption|CreateOptions|SnapsToDevicePixels|UseLayoutRounding|IsInDesignMode|BeginInit|EndInit|CanFreeze|DecodePixel|Virtualiz|CanContentScroll|AllowsTransparency|PopupAnimation|FromEmptyOptions|\.Uid|(Row|Column)Definition\.Name|BeginStoryboard\.Name|OverridesDefaultStyle|ApplyTemplate|ColorInterpolationMode|Dpi[XY]|Page\.Title|ShowsPreview|FontStretch|ForceCursor|CompositionTarget|RenderingBias|BitmapScaling|EdgeMode|ClearTypeHint|PresentationTraceSources|UpdateDefaultStyle"),
        ByName("WPF: tables", "DataGrid"),
        ByName("WPF: drag and drop", @"Drag|AllowDrop|\.Drop\b|DataFormat|DataObject|GiveFeedback"),
        ByName("WPF: drawing", @"Brush\.|Pen\.|Geometry|PathFigure|Segment|DrawingGroup|Drawing\.|DrawingContext|DrawingVisual|Effect|OpacityMask|LayoutTransform|Shapes\.|Imaging\.|RenderTarget|\.Clip|VisualTreeHelper|RenderOptions|TransformCollection|Shader|TextOptions|FormattedText|Adorner|DashStyle|Typeface"),
        ByName("WPF: states and animation", "Animation|Storyboard|KeyFrame|VisualState|VisualTransition|Ease"),
        ByName("WPF: keyboard, mouse and windows", @"Input\.|Focus|AccessKey|MouseD|MouseC|Keyboard|CommandTarget|TabNavigation|Manipulation|Interop\.|ComponentDispatcher|Gesture|QueryCursor"),
        ByName("WPF: parts of templates", @"Track|TickBar|ScrollBar|Slider|GridViewHeader|GridViewRow|GridViewColumnHeader|SelectionBoxItem|BulletDecorator|HasOverflow|ScrollViewer|ScrollContent|ToolTipService|ContextMenuService"),
        new("WPF: the rest", (_, _) => true),
    ];

    public static void Write(Report report, string file)
    {
        var b = new StringBuilder("# What the apps lack\n\nWritten by `tools/AppCheck --markdown`. Only names are compared: a name that is not listed has code behind it, which does not say that the code does all that it should.\n\n");
        b.Append("Behind each name: `-` it is not there, `!` it throws, `0` the method does nothing, `~` the property is kept and nobody looks at it, `?` nobody raises the event.\n\n");
        var found = new Dictionary<string, List<(Report.Use Use, string Name, string Theme)>>();
        foreach (var app in report.Apps)
            found[app.Name] = [.. app.Uses.Where(u => u.State is not ("Code" or "Type" or "Interface" or "Changed")).Select(u =>
            {
                var n = u.Member.Length > 0 ? $"{u.Type}.{u.Member}" : u.Type;
                return (u, n, Themes.First(t => t.Holds(u, n)).Name);
            })];

        b.Append("## By app\n\nWhat the app itself uses, and after the + what the libraries need that it brings along.\n\n| App | ").AppendJoin(" | ", Themes.Select((_, i) => i + 1)).Append(" |\n|---|").Insert(b.Length, "---|", Themes.Length).Append('\n');
        foreach (var (app, all) in found)
            b.Append($"| {Short(app)} | ").AppendJoin(" | ", Themes.Select(t =>
            {
                var (own, others) = (all.Count(x => x.Theme == t.Name && x.Use.Own), all.Count(x => x.Theme == t.Name && !x.Use.Own));
                return others > 0 ? $"{own}+{others}" : own > 0 ? own.ToString() : "";
            })).Append(" |\n");
        b.Append('\n').AppendJoin('\n', Themes.Select((t, i) => $"{i + 1}. {t.Name}")).Append("\n\n");

        b.Append("## By work\n\nThe number of apps, then the names.\n");
        foreach (var t in Themes)
        {
            var names = found.SelectMany(x => x.Value.Where(u => u.Theme == t.Name).Select(u => (App: x.Key, Name: NameOf(u.Use)))).Distinct().GroupBy(x => x.Name, x => x.App).Select(g => (g.Key, Count: g.Count())).ToList();
            if (names.Count == 0) continue;
            b.Append($"\n### {t.Name}: {names.Count}\n\n");
            foreach (var g in names.GroupBy(n => n.Count).OrderByDescending(g => g.Key)) b.Append($"- **{g.Key}** ").AppendJoin(", ", g.Select(n => n.Key).Order(StringComparer.Ordinal)).Append('\n');
        }

        b.Append("\n## Changed in .NET\n\nThe name is there, but it does not do what it did in .NET Framework.\n\n");
        foreach (var g in report.Apps.SelectMany(a => a.Uses.Where(u => u.State == "Changed").Select(u => (u.Type, App: Short(a.Name)))).Distinct().GroupBy(x => x.Type, x => x.App).OrderByDescending(g => g.Count()))
            b.Append($"- {g.Key}: ").AppendJoin(", ", g).Append('\n');
        b.Append("\n## Libraries of the system\n\n");
        foreach (var a in report.Apps.Where(a => a.Imports.Count > 0)) b.Append($"- {Short(a.Name)}: ").AppendJoin(", ", a.Imports.GroupBy(i => i.Library).Select(g => $"{g.Key} ({g.Count()})")).Append('\n');

        b.Append("\n## Names of the SDK\n\nAll of them, whether an app of these uses them or not.\n\n| | there | throws | the same always | kept only | never raised |\n|---|---|---|---|---|---|\n");
        foreach (var (ns, states) in report.Sdk.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            int N(string s) => states.GetValueOrDefault(s)?.Count ?? 0;
            if (N("Code") + N("Throws") + N("Empty") + N("Kept") + N("Silent") > 0) b.Append($"| {ns} | {N("Code")} | {N("Throws")} | {N("Empty")} | {N("Kept")} | {N("Silent")} |\n");
        }
        File.WriteAllText(file, b.ToString());
    }

    // The names of the files have a version and more behind the name of the app.
    private static string Short(string app) => Regex.Replace(app, @"[+-](KN|KNX|V?\d|reichweiten|unsigned).*$", "");

    private static string NameOf(Report.Use u)
    {
        var type = Regex.Replace(u.Type, @"^System\.Windows\.((Controls|Media|Documents|Input)\.)?|^Knx\.Ets\.(Sdk|Common\.Types)\.", "");
        var member = Regex.Replace(u.Member.Split(' ')[0], @"^(get|set|add|remove)_|(?<=\w)(Property|Event)$", "");
        return "`" + type + (member.Length > 0 ? (member.StartsWith('.') ? "" : ".") + member : "") + "`" + u.State switch { "Throws" => "!", "Empty" => "0", "Kept" => "~", "Silent" => "?", _ => "-" };
    }
}
