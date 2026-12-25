using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

// What can be done with the project, and the menus that show it. The keys, the toolbar and the quick menu use the same actions.
public sealed partial class ProjectView
{
    private Act?[] _acts = [], _adding = [];
    private Act _addDevice = null!, _readValue = null!, _writeValue = null!, _delete = null!, _linkInOrder = null!, _paste = null!;

    /// <summary>What is chosen where the user works: in the search, in the tree or the table of the project, or in a panel with a tree of its own.</summary>
    private Chosen Here => _model == null ? Chosen.Nothing
        : _activePanel?.Search is { } search ? new(search.Target is { } found ? [found] : [])
        : OnProject ? InProject
        : _activePanel?.Project is { } pane ? pane.Chosen : Chosen.Nothing;

    private Chosen InProject => new(Selection, Node?.Key, Node?.Text) { Listed = () => Table.Items.OfType<DeviceRow>().Select(r => (Device)r.Of).Distinct() };

    /// <summary>These things are chosen in the project now, and not only found somewhere.</summary>
    private bool IsChosen(Chosen c) => OnProject && Selection is { Count: > 0 } now && c.Things.All(now.Contains);

    // ------------------------------------------------------------ why something cannot be done

    private string? NoProject => _model == null ? "Open a project first" : null;
    /// <summary>Why the user may not change the project now, as in a session where they may only look; null when they may.</summary>
    private string? Locked => _model?.File.Forbidden;
    /// <summary>Why nothing can be sent or asked on the bus.</summary>
    private string? NoBus => NoBusFor(BusDeed.Look);
    private string? NoBusFor(BusDeed deed) => _session?.ForbiddenOnBus(deed) is { } why ? why : Bus.Info switch
    {
        { CanSend: true } => null,
        { IsOn: false } => "Connect to the bus first",
        { ListensOnly: true } => "The program only listens to the bus. Turn off Listen only in the menu Bus",
        _ => "The interface only listens to the bus",
    };

    private static string? NoOneProgram(Chosen c) => ProgramUpdate.CanUpdate(c.Things) ? null
        : c.Things.Any(o => (o as Device)?.Hardware2Program?.ApplicationProgram == null) ? "The program of the device is not in the project" : "The devices have different programs";

    private static string? NotToDelete(Chosen c) => c.Things.All(o => Workbench.CanDelete(o) || o is ComObjectInstanceRef) ? null : "A line has at least one segment";

    // ------------------------------------------------------------ the actions

    /// <summary>
    /// What is done with the chosen things. The order is the one that people know from other KNX tools: what is done with the
    /// thing itself, then deleting, then the clipboard, and the properties last.
    /// </summary>
    private Act?[] Editing() =>
    [
        new("_Open", OpenSelected, "Ctrl+G", Key.G, ModifierKeys.Control)
        {
            Of = Thing.Things, One = Thing.Things, Also = "show go into",
            Lacks = c => IsChosen(c) && !_isTableUsed && Node is not { Children.Count: > 0 } ? "There is nothing in it" : null,
        },
        new("Edit Para_meters", EditParameters, "Ctrl+Shift+P", Key.P, ModifierKeys.Control | ModifierKeys.Shift)
        {
            // A group object stands for its device here.
            Icon = Icons.Parameters, Of = Thing.Device | Thing.GroupObject, One = Thing.Device, Fits = c => c.Devices.Count == 1, Also = "settings configure",
        },
        new("_Link with…", c => ShowStep(() => LinkStep(c)), "Ctrl+L", Key.L, ModifierKeys.Control)
        {
            Icon = Icons.Groups, Changes = true, Of = Thing.GroupObject | Thing.GroupAddress, One = Thing.GroupAddress, Fits = c => c.Parts.Count == 1, Wants = "group objects or a group address", Also = "connect assign",
            Asks = LinkStep, Lacks = OtherSizes,
        },
        _linkInOrder = new("Link in _Order", LinkInOrder, "Ctrl+Alt+L", Key.L, ModifierKeys.Control | ModifierKeys.Alt)
        {
            Icon = Icons.Link, Changes = true, Of = Thing.GroupObject, Wants = "group objects", Lacks = _ => GroupsAtHand.Count == 0 ? "Choose group addresses in the sidebar first, or copy some" : null,
            Tells = _ => GroupsAtHand is { Count: > 0 } groups ? $"with {Chosen.Count(groups)}" : null,
        },
        new("Unlin_k", UnlinkObjects) { Changes = true, Of = Thing.GroupObject, Wants = "group objects", Also = "disconnect remove", Lacks = c => c.Things.All(o => ((ComObjectInstanceRef)o).Connectors.Count == 0) ? "There are no links" : null },
        new("Put _into Room…", c => ShowStep(() => RoomStep(c))) { Icon = Icons.Room, Changes = true, Of = Thing.Device, Also = "assign move building", Asks = RoomStep },
        new("Mo_ve to…", c => ShowStep(() => MoveStep(c)))
        {
            Changes = true, Of = Thing.Line | Thing.Segment | Thing.Device | Thing.MiddleGroup | Thing.GroupRange | Thing.GroupAddress | Thing.BuildingPart | Thing.Function | Thing.Trade,
            Wants = "something that can be elsewhere", Also = "line group place", Fits = CanMove, Asks = MoveStep, Lacks = NotToDelete,
        },
        new("Par_k", Park) { Changes = true, Of = Thing.Device, Also = "remove from line", Lacks = c => c.Things.Any(o => o.Up<Line>() == null) ? "It is in no line" : null },
        new("Update _Application Program…", c => ShowStep(() => UpdateStep(c))) { Changes = true, Of = Thing.Device, Also = "version", Lacks = NoOneProgram, Asks = UpdateStep },
        new("_Replace Device…", c => ShowStep(() => ReplaceStep(c))) { Changes = true, Of = Thing.Device, Also = "exchange swap product", Lacks = NoOneProgram, Asks = ReplaceStep },
        new("Add to Device _Templates…", c => KeepAsTemplates(c)) { Of = Thing.Device, Also = "save catalog", Lacks = c => c.Things.All(o => o is Device { Product: not null }) ? null : "The product of the device is not in the project" },
        new("Sp_lit Project…", SplitProject)
        {
            Changes = true, Of = Thing.Area | Thing.Line | Thing.Segment | Thing.BuildingPart | Thing.Trade, Wants = "lines, or rooms, or trades", Fits = c => ProjectSplit.AreAlike(c.Things),
            Lacks = _ => ProjectSplit.IsSplit(_model!.File) ? "This project is a split one itself" : null,
        },
        new("Preview _Filter Table…", c => DeviceSheets.Filter(Frame, _model!, (Device)c.Things[0]).ShowDialog())
        {
            Of = Thing.Device, One = Thing.Device, Wants = "a coupler", Fits = c => c.Things is [Device d] && FilterTable.IsCoupler(_model!.File, d.Element()),
        },
        new("Print La_bels…", c => DeviceSheets.Labels(Frame, c.Devices).ShowDialog()) { Icon = Icons.Print, Of = Thing.WithDevices | Thing.GroupObject, Wants = "a device", Lacks = c => c.Devices.Count == 0 ? "There is no device in it" : null, Tells = c => TellOf(c.Devices, c) },
        _readValue = new("Read _Value", c => ReadValues(GroupsIn(c)), "Ctrl+Shift+R", Key.R, ModifierKeys.Control | ModifierKeys.Shift)
        {
            Of = Thing.GroupAddress | Thing.Groups | Thing.GroupObject | Thing.Function | Thing.FunctionAddress, Wants = "a group address",
            Lacks = c => NoBus ?? (GroupsIn(c).Count == 0 ? "There is no group address in it" : null),
        },
        _writeValue = new("Write Val_ue…", c => ShowStep(() => WriteStep(c)))
        {
            Of = Thing.GroupAddress | Thing.GroupObject | Thing.Function | Thing.FunctionAddress, One = Thing.Things, Wants = "a group address", Also = "send set switch",
            Lacks = c => NoBus ?? (GroupsIn(c).Count == 0 ? "There is no group address in it" : null), Asks = WriteStep,
        },
        new("Device I_nfo…", c => DeviceInfo((ushort)((Device)c.Things[0]).IndividualAddress!), "Ctrl+I", Key.I, ModifierKeys.Control)
        {
            Icon = Icons.Info, Of = Thing.Device, One = Thing.Device, Also = "read mask serial", Lacks = c => NoBus ?? (c.Things is [Device { IndividualAddress: not null }] ? null : "It has no address yet"),
        },
        null,
        _delete = new("_Delete", Delete, "Del", Key.Delete) { Icon = Icons.Delete, Changes = true, Of = Thing.Things, Also = "remove", Lacks = NotToDelete, Tells = c => c.Kinds == Thing.GroupObject ? "the links" : null },
        null,
        new("Cu_t", c => Take(c, true), "Ctrl+X", Key.X, ModifierKeys.Control) { Changes = true, Of = Thing.Things & ~Thing.GroupObject, Also = "move", Lacks = NotToDelete },
        new("_Copy", c => Take(c, false), "Ctrl+C", Key.C, ModifierKeys.Control) { Icon = Icons.Copy, Of = Thing.Things },
        _paste = new("_Paste", Paste, "Ctrl+V", Key.V, ModifierKeys.Control)
        {
            Changes = true, Of = Thing.Everything, Also = "insert", Tells = _ => _clip is { } clip ? Chosen.Count(clip.Objects) : null,
            Lacks = c => _clip is not { } clip ? "Nothing is copied" : !clip.Objects.All(o => o.IsInProject()) ? "What was copied is not there any more" : CanLink(clip, c) || Workbench.CanPaste(clip.Objects, c.Target) ? null : $"{Fields.Title(clip.Objects)} cannot be put there",
        },
        new("Paste _Special…", c => Ask(() => Forms.PasteOnto((Device)_clip!.Objects[0], [.. c.Things.Cast<Device>()], t => Word.Text = t)), "Ctrl+Alt+V", Key.V, ModifierKeys.Control | ModifierKeys.Alt)
        {
            Changes = true, Of = Thing.Device, Also = "parameters links onto", Lacks = c => _clip is { IsCut: false } clip && PasteOnto.CanPaste(clip.Objects, c.Things) ? null : "Copy another device first",
        },
        new("Paste E_xtended…", PasteExtended, "Ctrl+Shift+V", Key.V, ModifierKeys.Control | ModifierKeys.Shift)
        {
            Changes = true, Of = Thing.Everything, Also = "copies many multiply", Lacks = c => ToCopyWide(c) is { Count: > 0 } all && all.All(ExtendedCopy.CanCopy) ? null : "Nothing is copied that can be there more than once",
        },
        null,
        // The properties of the project are there too when nothing is chosen. Different things have none in common.
        new("Prop_erties", ShowProperties, "Alt+Enter", Key.Enter, ModifierKeys.Alt)
        {
            Icon = Icons.Properties, IsFree = true, Of = Thing.Things, Also = "name description",
            Lacks = c => NoProject ?? (c.Things.Any(o => o.GetType() != c.Things[0].GetType()) ? "Different things have none in common" : null),
        },
    ];

    private Act?[] Adding() =>
    [
        .. Forms.Adding.Select(a => a == null ? null : new Act(a.Header, c => Ask(() => a.Make(_model!, c.Target)))
        {
            Name = a.Name, Icon = Icons.Add, Changes = true, IsFree = true, Of = a.Of, One = a.Of, Also = "new create", Asks = c => AddStep(a, c.Target),
            Lacks = c => NoProject ?? a.Lacks?.Invoke(_model!, c.Target), Tells = c => To(a.Into, c.Target),
        }),
        null,
        _addDevice = new("_Device from the catalog…", AddDevice, "Ctrl+K")
        {
            Name = "Add device…", Icon = Icons.Add, Changes = true, IsFree = true, Of = Thing.Line | Thing.Segment | Thing.BuildingPart | Thing.Trade, One = Thing.Things, Also = "new create product catalog",
            Asks = c => DeviceStep(c.Target),
            Lacks = _ => NoProject, Tells = c => To((m, to) => Workbench.LineFor(to, m), c.Target) is { } line ? line + (c.Things is [BuildingPart or Trade] ? $", and to {Chosen.NameOf(c.Things[0])}" : "") : null,
        },
    ];

    /// <summary>Where something new comes to: "to 1.1 Ground floor".</summary>
    private string? To(Func<ProjectWorkspace, object?, DomObject?>? into, object? target)
    {
        try { return _model is { } m && into?.Invoke(m, target) is { } place ? $"to {Chosen.NameOf(place)}" : null; }
        // There is no line yet, for example. The window that asks says so.
        catch (ValueException) { return null; }
    }

    /// <summary>The catalog adds to what is chosen in the tree, so the user is brought there first.</summary>
    private void AddDevice(Chosen c)
    {
        if (c.Things is [var to] && CatalogTarget != to) VisitFromPanel(to);
        ShowCatalog(this, new());
    }

    // ------------------------------------------------------------ the menus

    private void BeginActions()
    {
        _acts = Editing();
        _adding = Adding();
        _loading = Loading();
        _others = Others();
        foreach (var a in _acts.Concat(_adding).Concat(_loading).Concat(_others)) if (a is { Changes: true }) a.Locked = () => Locked;
        FillMenu(EditMenu.Items, _acts);
        FillMenu(AddMenu.Items, _adding);
        EditMenu.SubmenuOpened += (_, e) => { if (e.OriginalSource == EditMenu) Check(EditMenu.Items, Here); };
        AddMenu.SubmenuOpened += (_, e) => { if (e.OriginalSource == AddMenu) Check(AddMenu.Items, Here); };
        Tree.ContextMenu = ContextOf();
        Table.ContextMenu = ContextOf();
    }

    /// <summary>
    /// Puts other lines into a menu that is just being opened. The old ones go last: without any line it would be no menu any more, and
    /// would close again when the button of the mouse is up already, as it is in a terminal over ssh.
    /// </summary>
    private static void Refill(MenuItem menu, Action fill)
    {
        var before = menu.Items.Count;
        fill();
        for (; before > 0; before--) menu.Items.RemoveAt(0);
    }

    private void FillMenu(ItemCollection to, IEnumerable<Act?> acts)
    {
        foreach (var a in acts)
        {
            if (a == null) { to.Add(new Separator()); continue; }
            var item = new MenuItem { Header = a.Header, InputGestureText = a.Gesture, Tag = a, Icon = a.Icon == null || a.Icon == Icons.Add ? null : new Glyph { Source = a.Icon, Width = 15, Height = 15 } };
            if (a.IsOn is { } isOn) (item.IsCheckable, item.IsChecked) = (true, isOn());
            item.Click += (_, e) => { e.Handled = true; a.Do(Here); };
            // It says why it is off.
            ToolTipService.SetShowOnDisabled(item, true);
            to.Add(item);
        }
    }

    private ContextMenu ContextOf()
    {
        var menu = new ContextMenu();
        // Open comes first and what is loaded next. What is added stands by Delete, where people look for it who know other KNX tools.
        FillMenu(menu.Items, _acts.Take(1));
        MenuItem Sub(string header, ImageSource? icon, IEnumerable<Act?> acts)
        {
            var sub = new MenuItem { Header = header, Icon = icon == null ? null : new Glyph { Source = icon, Width = 15, Height = 15 } };
            FillMenu(sub.Items, acts);
            menu.Items.Add(sub);
            return sub;
        }
        // In the menu of the window all of it stands in one list with lines between. Here each part has a place of its own.
        var parts = new List<List<Act?>> { new() };
        foreach (var a in _loading) if (a == null) parts.Add([]); else parts[^1].Add(a);
        Act?[] Those(params string[] headers) => [.. headers.Select(h => _acts.Single(a => a?.Header == h))];
        const string info = "Device I_nfo…", filter = "Preview _Filter Table…", labels = "Print La_bels…";
        var load = Sub("Do_wnload", Icons.Download, parts[0]);
        var unload = Sub("Unloa_d", null, parts[1]);
        var about = Sub("_Info", Icons.Info, [.. Those(info), .. parts[3]]);
        FillMenu(menu.Items, [.. parts[2], .. Those(filter, labels)]);
        FillMenu(menu.Items, _acts.Skip(1).TakeWhile(a => a?.Header != "_Delete").Where(a => a?.Header is not (info or filter or labels)));
        var add = new MenuItem { Header = "_Add", Icon = new Glyph { Source = Icons.Add, Width = 15, Height = 15 } };
        FillMenu(add.Items, _adding);
        menu.Items.Add(add);
        FillMenu(menu.Items, _acts.SkipWhile(a => a?.Header != "_Delete"));
        menu.Opened += (_, _) =>
        {
            var c = Here;
            Check(menu.Items, c);
            foreach (var sub in new[] { add, load, unload, about }) Check(sub.Items, c);
            load.IsEnabled = unload.IsEnabled = about.IsEnabled = c.Devices.Count > 0;
        };
        return menu;
    }

    /// <summary>Turns those entries off that cannot be used now, and lets them tell why.</summary>
    /// <param name="c">What they are for. A menu that has nothing to do with the project needs none.</param>
    private static void Check(ItemCollection items, Chosen? c = null)
    {
        foreach (var i in items.OfType<MenuItem>())
        {
            if (i.Tag is not Act a) continue;
            var why = a.WhyNot(c ?? Chosen.Nothing);
            i.IsEnabled = why == null;
            i.ToolTip = string.IsNullOrEmpty(why) ? null : why;
        }
    }
}
