using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

// What the quick menu finds: all that can be done here and all that one can go to, each of it with one line.
public sealed partial class ProjectView
{
    /// <summary>One thing to do, or one place to go to.</summary>
    /// <param name="Key">It is known by this when it was used before. Empty for what nobody has to remember.</param>
    /// <param name="Place">More words to find it by, less surely than by its name: the menu that it is in.</param>
    /// <param name="Lift">How much more it is wanted here than others that fit as well.</param>
    /// <param name="Check">Why it cannot be done, where it takes time to know that. It is asked when the line is seen.</param>
    private sealed record Way(string Key, QuickLine Line, string? Place = null, double Lift = 0, Func<string?>? Check = null);

    private Habits Used => field ??= new(Path.Combine(_settings.Folder, "quick.json"));

    // ------------------------------------------------------------ open and closed

    private void ShowQuick(object sender, RoutedEventArgs e) => ShowQuick(QuickIn(e.OriginalSource as DependencyObject));

    /// <summary>Opens the quick menu, or closes it when it is open.</summary>
    private void ShowQuick(QuickMenu menu)
    {
        if (menu.IsOpen) menu.Close(); else Begin(menu, Everything);
    }

    private void Begin(QuickMenu menu, Func<QuickStep> step)
    {
        // What is being written in the table counts, or has to be put right first.
        if (_model != null && !EndEdit()) return;
        Used.Renew();
        UsedHere.Renew();
        Words?.Renew(CurrentDevice, AtOnce);
        _asked = _model;
        menu.Open(step());
    }
    /// <summary>The project that the steps of the open menu are about.</summary>
    private ProjectWorkspace? _asked;

    /// <summary>A panel with a window of its own has a quick menu there, so nobody has to look at another window.</summary>
    private QuickMenu QuickIn(DependencyObject? at) =>
        at != null && Window.GetWindow(at) is { } window && window != Frame && AllPanels.FirstOrDefault(p => p.Floating == window)?.Quick is { } own ? own : Frame.QuickMenu;

    private IEnumerable<WorkPanel> AllPanels => _panels.Append(ProjectPanel);

    private IEnumerable<QuickMenu> OpenMenus => AllPanels.Select(p => p.Quick).Append(Frame.Current == this ? Frame.QuickMenu : null).OfType<QuickMenu>().Where(q => q.IsOpen);

    /// <summary>Shows what is in the project now, while it is open. Somebody else may have changed it.</summary>
    private void RenewQuick()
    {
        if (!OpenMenus.Any()) return;
        Words?.Renew(CurrentDevice, AtOnce);
        ShowWords();
    }

    /// <summary>There are new words for what is in the project. When it was closed, there is nothing left to ask about it.</summary>
    private void ShowWords() { foreach (var menu in OpenMenus.ToList()) if (_asked == _model) menu.Refresh(); else menu.Close(); }

    // ------------------------------------------------------------ the first step

    /// <summary>With an empty field there is what can be done with what is chosen, and what was used last. With a few letters there is everything.</summary>
    private QuickStep Everything() => new("", () =>
    {
        var c = _overviewOpen ? Chosen.Nothing : Here;
        List<Way> first = c.Kinds == Thing.None ? [] : [.. ActionsFor(c)];
        List<Way> commands = [.. Commands(c)], panels = [.. PanelWays()], views = [.. ViewWays()], apps = [.. AppWays()], projects = [.. ProjectWays()], settings = [.. SettingWays()];
        // Without a project most of it has the same reason why not. That is worth to be told only when nothing else fits.
        List<Way> waiting = [.. new[] { commands, panels, apps }.SelectMany(w => w).Where(IsWaiting)];
        foreach (var some in new[] { commands, panels, apps }) some.RemoveAll(IsWaiting);
        var all = new Dictionary<string, Way>();
        foreach (var way in commands.Concat(panels).Concat(apps).Concat(projects).Concat(settings)) all.TryAdd(way.Key, way);
        // What was done with the program, and the things that somebody went to in this project.
        var last = Used.Uses.Where(u => first.All(f => f.Key != u.Key)).Select(u => (u.At, Way: all.GetValueOrDefault(u.Key))).Where(u => u.Way is { Line.Off: null }).Select(u => (u.At, Way: Told(u.Way!))).Take(6)
            .Concat(UsedHere.Uses.Select(u => (u.At, Thing: ThingOf(u.Key))).Where(u => u.Thing != null && !c.Things.Contains(u.Thing)).Take(6).Select(u => (u.At, Way: new Way("", LineOf(u.Thing!)))))
            .OrderByDescending(u => u.At).Take(6).Select(u => u.Way).ToList();
        return
        [
            // Of these only what can be done now is seen at once. The heading leads to all of them.
            Group(c.Text, first, "do it", QuickWhen.Empty, most: Math.Clamp(first.Count(w => w.Line.Off == null), 1, 8)),
            // Without a project one opens one, or begins one.
            Group("Projects", projects, "open it", _model == null ? QuickWhen.Always : QuickWhen.Typed, 0.9),
            Group("Used last", last, "do it", QuickWhen.Empty),
            Group("To begin with", _model != null ? [] : commands.Where(w => w.Key is "menu:File/Open project…" or "menu:File/New project…" or "menu:Session/Attach to a session…"), "do it", QuickWhen.Empty),
            Group("Commands", commands, "do it"),
            .. ProjectThings(c),
            Group("Panels", panels, "go to it"),
            Group("Open views", views, "go to it", weight: 0.95),
            Group("Apps", apps, "start it", weight: 0.95),
            Group("Settings", settings, "open it", weight: 0.85),
            Catalogue(c),
            Group("In a project", waiting, "do it", weight: 0.5),
            new("Elsewhere", Elsewhere) { When = QuickWhen.Nothing },
            new("New", t => NewThere(c, t)) { When = QuickWhen.Nothing, Does = "make it" },
        ];
        bool IsWaiting(Way w) => _model == null && w.Line.Off == NoProject;
        // There is no heading over it that would tell that this is a page of the settings.
        Way Told(Way w) => settings.Contains(w) && w.Line is { Act: not null } l ? w with { Line = new(l.Name, l.Act) { Icon = l.Icon, Details = "Settings" } } : w;
    }) { Hint = "Type what you want to do, or where to go" };

    private QuickGroup Group(string name, IEnumerable<Way> ways, string does, QuickWhen when = QuickWhen.Typed, double weight = 1, int most = 5)
    {
        Way[] all = [.. ways];
        // The search runs on another thread, so it gets all of this ready. Of two that fit equally well the one that can be done now comes first.
        double[] lifts = [.. all.Select(w => w.Lift + (w.Line.Off != null ? -0.02 : Used.Lift(w.Key)))];
        return new(name, [.. all.Select(w => new Words(w.Line.Name, (w.Line.Also, 0.8), (w.Place, 0.5)))], LineOf) { Does = does, When = when, Weight = weight, Lift = i => lifts[i], Most = most };

        QuickLine LineOf(int i)
        {
            if (all[i].Check is { } check) all[i].Line.Off = check();
            return all[i].Line;
        }
    }

    /// <summary>A line that is remembered when it was used.</summary>
    private Way Kept(Way way)
    {
        if (way.Line.Act is { } act) way.Line.Act = () =>
        {
            if (way.Key.Length > 0) Used.Note(way.Key);
            // What it does is to be seen.
            SetOverview(false);
            act();
        };
        return way;
    }

    /// <summary>When nothing fits, the text may still be somewhere in the project or in the catalog.</summary>
    private IEnumerable<QuickLine> Elsewhere(string text)
    {
        text = text.Trim();
        if (_model != null) yield return new($"Look for “{text}” in the whole project", () => FindProject(text)) { Icon = Icons.Search };
        yield return LookInCatalog(text);
    }

    /// <summary>What nobody knows may be the name of something new, where that can be added to what is chosen.</summary>
    private IEnumerable<QuickLine> NewThere(Chosen c, string text) => Forms.Adding.Zip(_adding).Where(a => a.Second?.Covers(c) == true).SelectMany(a => NewOf(a.First!, c.Target, text).Take(1)).Where(l => l.Off == null);

    /// <summary>All products that there are. Enter adds one where new devices go now. What is in the project already comes before them.</summary>
    private QuickGroup Catalogue(Chosen c)
    {
        var group = ProductsOf("Catalog", Offered.All, e => _model != null ? LineOf(e, c.Target) : LineOf(e, () => ShowProduct(e)));
        (group.When, group.Weight, group.Does) = (QuickWhen.Typed, 0.6, _model == null ? "show it in the catalog" : LineAt(c.Target) is { } line ? $"add to {Chosen.NameOf(c.Things is [BuildingPart or Trade] ? c.Things[0] : line)}" : "add it");
        return group;
    }

    // ------------------------------------------------------------ what can be done with things

    /// <summary>What people do most with a thing. It always stands in this order, so the fingers can learn it. The rest follows as in the menus.</summary>
    private static readonly string[] Mostly =
        ["Edit Parameters", "Link with…", "Link in Order", "Unlink", "Open", "Read Value", "Write Value…", "Download", "Put into Room…", "Device Info…", "Copy", "Delete", "Properties"];

    /// <summary>All that is there for things, wherever they were found. What cannot be done right now comes last.</summary>
    private IEnumerable<Way> ActionsFor(Chosen c)
    {
        Act[] add = [.. _adding.OfType<Act>()], others = [.. ForThings];
        // The parts of a building that have others in them mostly get more of these, and all other places get devices.
        var isBuilding = c.Things is [BuildingPart { Type: BuildingPartType.Building or BuildingPartType.BuildingPart or BuildingPartType.Floor }];
        add = [.. add.OrderBy(a => a == _addDevice ? 1 : isBuilding && (a.Of & Thing.Buildings) != 0 ? 0 : 2)];
        // Who has copied something is about to paste it.
        Act[] mostly = [_paste, .. add, .. Mostly.Select(n => others.Single(a => a.Name == n))];
        List<Way> first = [.. There(mostly)], rest = [.. There(others.Except(mostly))];
        foreach (var way in first.Where(w => w.Line.Off == null)) yield return way;
        // Different things have little in common, and each kind for itself has more.
        if (c.Parts is { Count: > 1 } parts)
            foreach (var part in parts) yield return new("", new($"Only {The(part)}") { Icon = IconOf(part), Next = () => StepFor(part) });
        foreach (var way in rest.Where(w => w.Line.Off == null)) yield return way;
        foreach (var way in first.Concat(rest).Where(w => w.Line.Off != null)) yield return way;
        IEnumerable<Way> There(IEnumerable<Act> acts) => acts.Where(a => a.Covers(c)).Select(a => WayOf(a, c, a.Tells?.Invoke(c)));
    }

    /// <summary>The step with all that can be done with these things, and with what is in one of them.</summary>
    private QuickStep StepFor(Chosen c) => new(c.Text, With(c.Things, () =>
    {
        QuickGroup[] inside = c.Things is [var one] ? [.. Inside(one)] : [];
        return [Group("Actions", ActionsFor(c), "do it", QuickWhen.Always, most: inside.Length > 0 ? 7 : 100), .. inside];
    })) { Hint = "What to do with it" };

    /// <summary>1.1.5 Switch actuator, or the 2 devices.</summary>
    private static string The(Chosen c) => c.IsOne ? c.Text : $"the {c.Text}";

    private static ImageSource IconOf(Chosen c) => c.Kinds switch
    {
        Thing.Area => Icons.Area,
        Thing.Line or Thing.Segment => Icons.Line,
        Thing.Device => Icons.Device,
        Thing.GroupObject => Icons.Objects,
        Thing.MainGroup or Thing.MiddleGroup or Thing.GroupRange => Icons.Groups,
        Thing.GroupAddress or Thing.FunctionAddress => Icons.Address,
        Thing.BuildingPart => Icons.Room,
        Thing.Function => Icons.Function,
        _ => Icons.Folder,
    };

    private Way WayOf(Act a, Chosen c, string? details, string? menu = null)
    {
        var line = new QuickLine(a.Name, () => a.Do(c)) { Icon = a.Icon, Details = a.IsOn is { } isOn ? isOn() ? "on" : "off" : details, Note = a.Gesture, Also = a.Also, Off = (a.Of != Thing.None ? NoProject : null) ?? (a.WhyNot(c) is { } why ? why.Length > 0 ? why : "Not possible now" : null) };
        // The next step asks it here, and no window.
        if (a.Asks is { } asks) (line.Act, line.Next) = (null, () => { Used.Note("do:" + a.Name); return asks(c); });
        if (a == _download)
        {
            // As the button in the toolbar: without a connection it asks for one.
            if (c.Devices.Count > 0 && !Bus.Info.IsOn)
            {
                (line.Off, line.Act, line.Details, line.Next) = (null, null, $"{(details == null ? "" : details + ", ")}asks for the bus first", () => { Word.Text = "Connect to the bus, then download."; return ConnectStep(); });
                return Kept(new("do:" + a.Name, line, menu));
            }
            line.Next = () => new("Download", With(c.Things, () => [Group("Download", _loading.OfType<Act>().Where(l => l.Covers(c)).Select(l => WayOf(l, c, Waits(l, c))), "do it", QuickWhen.Always)])) { Hint = $"What to do with {The(c)}" };
        }
        return Kept(new("do:" + a.Name, line, menu));
    }

    // ------------------------------------------------------------ the commands

    /// <summary>All that the menus have, as they would show it now, and what has only keys.</summary>
    private IEnumerable<Way> Commands(Chosen c)
    {
        foreach (var a in _adding.OfType<Act>().Concat(ForThings))
        {
            var some = a.IsFree || a.Covers(c) ? c : a.For(c);
            var isPart = some != c && some.Kinds != Thing.None;
            var way = isPart ? WayOf(a, some, $"only {The(some)}") : WayOf(a, c, a.Tells?.Invoke(c) ?? (a.IsFree ? null : c.Text));
            // What is for the chosen things is wanted more than what is for others. And most of what is ever added are devices.
            yield return way with { Lift = (some.Kinds != Thing.None && a.Covers(some) ? 0.04 : 0) + (a == _addDevice ? 0.03 : 0) };
        }
        foreach (var a in _others.Where(a => a.Of == Thing.None)) yield return WayOf(a, c, a.Tells?.Invoke(c));
        // They are made when they are opened.
        FillBusMenu();
        FillSessionMenu();
        FillBesideMenu();
        foreach (var top in Bar.Items.OfType<MenuItem>())
            foreach (var way in Under(top, Plain(top.Header))) yield return way;

        IEnumerable<Way> Under(MenuItem menu, string name)
        {
            foreach (var i in menu.Items.OfType<MenuItem>())
            {
                // This one tells what the table of now has. It is a step and no list of commands.
                if (i == ColumnsMenu) { if (_table is { } table) yield return new("columns", new("Table Columns") { Icon = Icons.Rows, Details = table.Title, Next = () => Columns(table) }, name); }
                else if (i.Items.Count > 0) foreach (var way in Under(i, Plain(i.Header))) yield return way;
                // What has a line of its own among the actions, the panels or the apps is told by its tag.
                else if (i.Tag is Act { Panel: null } a) { if (!IsListed(a)) yield return WayOf(a, c, name, name); }
                else if (i.Tag is Func<QuickStep> step) yield return new($"menu:{name}/{Plain(i.Header)}", new(Plain(i.Header)) { Icon = (i.Icon as Glyph)?.Source, Details = name, Off = i.IsEnabled ? null : WhyOff(i), Next = () => { Used.Note($"menu:{name}/{Plain(i.Header)}"); return step(); } }, name);
                else if (i.Tag == null) yield return EntryWay(i, name);
            }
        }
        bool IsListed(Act a) => _adding.Contains(a) || _acts.Contains(a) || _loading.Contains(a);
    }

    private Way EntryWay(MenuItem i, string menu)
    {
        var name = Plain(i.Header);
        return Kept(new($"menu:{menu}/{name}", new(name, () =>
        {
            if (i.IsCheckable) i.IsChecked = !i.IsChecked;
            i.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        })
        {
            Icon = (i.Icon as Glyph)?.Source, Note = i.InputGestureText, Off = i.IsEnabled ? null : WhyOff(i),
            Details = i.IsCheckable ? i.IsChecked ? "on" : "off" : menu,
        }, menu));
    }

    private string WhyOff(MenuItem i) => NoProject ?? (i == SaveItem || i == UndoItem || i == RedoItem || i == MergeItem || i == PasswordItem || i == ImportGroupsItem ? Locked : null) ?? (i == SaveItem ? NoFile ?? "All is saved" : i == UndoItem ? "There is nothing to undo" : i == RedoItem ? "Nothing was undone" : i == MergeItem ? "This project is a split one itself"
        : i == PasswordItem ? "The password is that of the project, and is changed there" : i == BackUpItem ? "Save the project first" : "Not possible now");

    /// <summary>The text of an entry without the mark of its key.</summary>
    private static string Plain(object? header) => (header as string ?? "").Replace("__", "\0", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace('\0', '_');

    /// <summary>What is in no menu of the bar.</summary>
    private Act[] Others()
    {
        string? NoPanel() => NoProject ?? (ActivePanel == null ? "No panel is open" : null);
        return
        [
            new("New View", _ => NewWorkTab(), "Ctrl+T") { Lacks = _ => NoProject, Also = "tab window" },
            new("Close View", _ => CloseWorkTab(_workIndex)) { Lacks = _ => NoProject ?? (_work.Count < 2 ? "There is only one" : null), Also = "tab" },
            new("Move View to a New Window", _ => Frame.Detach(_work[_workIndex], null)) { Lacks = _ => NoProject ?? (CanLeave(_work[_workIndex]) ? null : "It is the only one here"), Also = "tab detach" },
            new("Next Panel", _ => Cycle(1), "F6") { Lacks = _ => NoPanel() },
            new("Previous Panel", _ => Cycle(-1), "Shift+F6") { Lacks = _ => NoPanel() },
            new("Float or Dock Panel", _ => FloatOrDock(ActivePanel!), "Ctrl+Shift+Enter") { Lacks = _ => NoPanel(), Also = "window detach", Tells = _ => ActivePanel?.Title },
            new("Move Panel to Another View", _ => ShowStep(() => ViewStep(ActivePanel!))) { Lacks = _ => NoPanel(), Also = "tab detach", Tells = _ => ActivePanel?.Title, Asks = _ => ViewStep(ActivePanel!) },
            new("Close Panel", _ => RemovePanel(ActivePanel!), "Ctrl+Shift+F4") { Lacks = _ => NoPanel(), Tells = _ => ActivePanel?.Title },
            new("Whole Project Tree", _ => SetTreePart(null), "Ctrl+F11") { Lacks = _ => NoProject ?? (_treePart == null ? "All of it is shown" : null) },
            new("Only the Topology in the Tree", _ => SetTreePart(Part.Topology)) { Lacks = _ => NoProject ?? (_treePart == Part.Topology ? "It is so now" : null) },
            new("Save Workspace", _ => SaveLayout()) { Lacks = _ => NoProject, Also = "layout panels keep" },
            new("Restore Workspace", _ => LoadLayout()) { Lacks = _ => NoProject ?? (File.Exists(LayoutFile) ? null : "None was saved yet"), Also = "layout panels" },
            new("Overview of the Projects", _ => SetOverview(true)) { Lacks = _ => NoProject, Also = "home start" },
            // For another program, such as a list or a mail.
            new("Copy Address", c => Clipboard.SetText(string.Join(Environment.NewLine, c.Things.Select(AddressOf))))
            {
                Icon = Icons.Copy, Of = Thing.Line | Thing.Device | Thing.GroupAddress, Also = "text clipboard number", Tells = c => c.Things switch { [] => null, [var one] => AddressOf(one), _ => "one below the other" },
                Lacks = c => c.Things.Any(t => t is Device { IndividualAddress: null }) ? "It has no address yet" : null,
            },
        ];
    }
    private Act[] _others = [];

    /// <summary>All but adding that is done with things: what the menus have, and what is only here.</summary>
    private IEnumerable<Act> ForThings => _acts.Concat(_loading).OfType<Act>().Concat(_others.Where(a => a.Of != Thing.None));

    /// <summary>The columns of a table. With Ctrl+Enter one goes on to the next.</summary>
    private static QuickStep Columns(ColumnSet table) => new("Table Columns", () =>
    {
        var menu = new MenuItem();
        GridColumns.FillChooser(menu.Items, table, () => { });
        return [new(table.Title, menu.Items.OfType<MenuItem>().Select(i => new QuickLine(Plain(i.Header), () =>
        {
            if (i.IsCheckable) i.IsChecked = !i.IsChecked;
            i.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }) { Note = i.IsChecked ? "shown" : null })) { Does = "show or hide it" }];
    }) { Hint = "Which column", Help = "" };

    // ------------------------------------------------------------ where one can go to

    /// <summary>Each panel, and each page of the diagnostics. Enter goes to the one that is open, or opens it.</summary>
    private IEnumerable<Way> PanelWays()
    {
        Way To(string name, Action go, string also, string keys = "", bool isFree = false, string? kind = null) => Kept(new("panel:" + name, new(name, go)
        {
            Icon = IconOf(kind ?? name), Also = also, Note = keys, Off = isFree ? null : NoProject,
            Details = kind != null ? kind : AllPanels.Any(p => p.Kind == name && p.IsOpen) ? "open" : null,
        }));
        yield return To(ProjectKind, () => FocusPanel(null), "tree table parameters group objects");
        yield return To("Group Addresses", () => ShowTool("Group Addresses"), "groups");
        yield return To("Topology", () => ShowTool("Topology"), "areas lines devices");
        yield return To("Buildings", () => ShowTool("Buildings"), "rooms");
        yield return To("Trades", () => ShowTool("Trades"), "");
        yield return To(CatalogKind, () => ShowCatalog(this, new()), "products order number", "Ctrl+K", true);
        yield return To(SearchKind, () => ShowTool(SearchKind), "find in project", "Ctrl+Shift+F");
        yield return To("Group Editor", () => ShowTool("Group Editor"), "assign link matrix");
        yield return To(JobsKind, () => ShowTool(JobsKind), "downloads jobs", "Ctrl+Shift+F7");
        yield return To("Project Tracing", () => ShowTool("Project Tracing"), "history changes");
        yield return To(SessionKind, () => ShowTool(SessionKind), "people who history steps take back agent together");
        yield return To(MessagesKind, () => ShowMessages(this, new()), "log errors warnings", isFree: true);
        yield return To("Diagnostics", () => ShowBus(this, new()), "bus", "Ctrl+B", true);
        foreach (var (page, also, keys, isFree) in new[]
        {
            (DiagnosticsView.GroupMonitor, "telegrams bus", "Ctrl+Shift+M", true), (DiagnosticsView.BusMonitor, "telegrams raw", "Ctrl+M", true), (DiagnosticsView.Activity, "load traffic", "", true),
            (DiagnosticsView.Values, "watch live", "", false), (DiagnosticsView.DeviceInfo, "read mask", "", true), (DiagnosticsView.Programming, "button", "", true),
            (DiagnosticsView.Check, "individual address exists", "", true), (DiagnosticsView.Scan, "find devices", "", false),
        }) yield return To(page, () => ShowDiagnostics(page), also, keys, isFree, "Diagnostics");
    }

    /// <summary>The other views that are open, in all windows.</summary>
    private IEnumerable<Way> ViewWays() =>
        from window in Frame.Desk.Windows
        from page in window.Strip
        where page != _work[_workIndex] || _overviewOpen
        select Kept(new("", new(page.View.NameOf(page), () => { page.View.Come(); window.Choose(page); })
        {
            Icon = Icons.Panels, Details = page.View.PanelsOf(page) + (window == Frame ? "" : ", in another window"), Also = page.View.PanelsOf(page),
        }));

    private IEnumerable<Way> AppWays() => _runtime.Packages.Select(p => Kept(new("app:" + p.AppId, new(p.Name, () => Start(p))
    {
        Icon = Pictures.Of(p.Icon)?.Source ?? Icons.Cards, Details = _open.ContainsKey(p) ? "open" : null,
        Off = NoProject ?? (p.IsForDevices && !_open.ContainsKey(p) && !Selection.OfType<Device>().Any() ? "Choose a device first" : null),
    })));

    /// <summary>The projects that were open before. Those that are open now are among the views.</summary>
    private IEnumerable<Way> ProjectWays() => LocalProjects().Where(p => !p.IsOpen).Select(p => Kept(new("project:" + p.Path, new(p.Name, () => OpenRecent(p, false))
    {
        Icon = Icons.Project, Details = p.Folder, Also = p.Tags,
        // The file may be on another computer that does not answer.
    }, p.Folder, Check: () => p.IsMissing ? "The file is not there any more" : null)));

    // ------------------------------------------------------------ the settings

    private IEnumerable<Way> SettingWays()
    {
        var (p, skin) = (Preferences.Current, Skin.By(Preferences.Current.Theme));
        Way Page(string name, string also) => Kept(new("setting:" + name, new(name, () => ShowSettings(name)) { Icon = Icons.Settings, Also = also }));
        Way Step(string name, string now, string also, Func<QuickStep> next) => new("setting:" + name, new(name) { Icon = Icons.Highlight, Details = now, Also = also, Next = () => { Used.Note("setting:" + name); return next(); } });
        yield return Step("Theme", skin.Name, "look skin appearance style", () => Look("Theme", [.. Skin.All.Select(s => (s.Id, s.Name, (string?)s.About))], v => p.Theme = v, () => p.Theme));
        yield return Step("Light or Dark", NameOf(Taste.Shades, p.Shade), "shade night mode theme", () => Look("Light or Dark", [.. Taste.Shades.Select(s => (s.Value, s.Text, (string?)null))], v => p.Shade = v, () => p.Shade));
        yield return Step("Accent Colour", skin.Choices.FirstOrDefault(a => a.Color == (Theme.Read(p.Accent) ?? skin.OwnAccent)).Name ?? p.Accent, "color theme",
            () => Look("Accent Colour", [.. skin.Choices.Select(a => (a.Color == skin.OwnAccent ? "" : Theme.Write(a.Color), a.Name, a.Color == skin.OwnAccent ? "The own colour of this theme" : null))], v => p.Accent = v, () => p.Accent));
        yield return Step("Size of the Text", NameOf(Taste.Sizes, p.TextSize), "font large small zoom", () => Look("Size of the Text", [.. Taste.Sizes.Select(s => (s.Value, s.Text, (string?)null))], v => p.TextSize = v, () => p.TextSize));
        yield return Page("Presentation", "start reopen overview order cards ask delete columns");
        yield return Page("Appearance", "theme dark accent font size apps light");
        yield return Page("Downloads", "serial number address");
        yield return Page("Data Storage", "archive restore points copies folder unsaved");
        yield return Page("Passwords", "remembered");
        yield return Page("Diagnostics", "monitor telegrams colours time record");
        yield return Page("Apps", "installed etsapp");
        yield return Page("Shortcuts", "keys keyboard");
        static string NameOf(Choice[] all, string value) => all.FirstOrDefault(c => c.Value == value)?.Text ?? "";
    }

    /// <summary>A step for something of the looks. One sees it while going through the list, Enter keeps it, and all else takes it back.</summary>
    private static QuickStep Look(string name, (string Value, string Text, string? About)[] all, Action<string> set, Func<string> now)
    {
        var (p, was) = (Preferences.Current, now());
        void See(string value)
        {
            // Only the looks change. If something else is saved meanwhile, this is not saved with it.
            set(value);
            try { Theme.Use(p); }
            finally { set(was); }
        }
        return new(name, new QuickGroup(name, all.Select(a => new QuickLine(a.Text, () => { set(a.Value); p.Save(); }) { Details = a.About, Note = a.Value == was ? "now" : null, Preview = () => See(a.Value) }))
        {
            Does = "keep it", Now = Array.FindIndex(all, a => a.Value == was),
        }) { Hint = "Go through the list to see them", Left = () => Theme.Use(p) };
    }
}
