using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>The window of the program: the tree of the project on the left, tables and the panels of apps on the right.</summary>
public sealed partial class ProjectView : UserControl, IShellCallbacks
{
    private readonly IShellServices _runtime;
    private Settings _settings => _runtime.Settings;
    private readonly Dictionary<AppPackage, AppPage> _open = [];
    private readonly ProductLibrary _library;
    private readonly TemplateLibrary _templates;
    private readonly Passwords _passwords;
    private ProjectWorkspace? _model => _runtime.Workspace;
    private bool _isRefreshWanted;

    /// <summary>The window that it is in. It can be moved to another one.</summary>
    internal MainWindow Frame { get; private set; }
    internal IShellServices Runtime => _runtime;
    internal string Title { get; private set; } = "SixSeven";
    private event EventHandler? Closed;

    internal ProjectView(MainWindow frame, IShellServices runtime) : this(frame, runtime, new()) { }

    private ProjectView(MainWindow frame, IShellServices runtime, Together together)
    {
        Frame = frame;
        _together = together;
        together.Views.Add(this);
        _work = [new(this) { Number = 1 }];
        _runtime = runtime;
        _runtime.SetCallbacks(this);
        _runtime.Owner = () => Frame;
        _runtime.Registered += Register;
        _runtime.ProjectOpened += ProjectLoaded;
        _library = new(_settings.Folder);
        _library.Warned += t => Log.Write("Catalog", "WARN", t);
        _templates = new(System.IO.Path.Combine(_settings.Folder, "templates"));
        _passwords = new(System.IO.Path.Combine(_settings.Folder, "passwords.json"));
        InitializeComponent();
        SizeChanged += (_, _) => FitBar();
        TabBar.SizeChanged += (_, _) => FitBar();
        foreach (var package in _runtime.Packages) Register(package);
        BeginProjects();
        BeginWork();
        BeginEngineering();
        BesideMenu.SubmenuOpened += (_, _) => FillBesideMenu();
        FillBesideMenu();
        BeginSessions();
        NoticeBar.Notices = Notices;
        BeginBus();
        BeginLoading();
        foreach (var l in Log.Lines) _messages.Add(l);
        MessageList.Lines = _messages;
        Log.Written += Note;
    }

    // ------------------------------------------------------------ the project

    internal ProjectWorkspace? Model => _model;

    public bool Open(string path) => OpenFile(path, false);

    /// <summary>Opens something, and asks for a password when it needs one.</summary>
    /// <returns>Null when the user does not give it.</returns>
    /// <param name="path">The file, when its password may be remembered.</param>
    private T? Unlock<T>(string name, Func<string?, T> open, string? path = null) where T : class
    {
        try { return open(null); }
        catch (PasswordException) { }
        foreach (var known in path == null ? [] : _passwords.For(path))
            try { return open(known); }
            catch (PasswordException) { }
        T? opened = null;
        var remember = path != null && _passwords.Vault.IsAvailable ? RememberLine(_passwords, _passwords.Has(path)) : null;
        new FormWindow(Frame, UnlockForm(name, password =>
        {
            opened = open(password);
            if (remember?.IsChecked != true) return;
            // The project is open, whatever becomes of its password.
            try { _passwords.Remember(path!, password); }
            catch (IOException e) { Log.Write("Passwords", "ERROR", $"Password not remembered: {e.Message}"); }
        }, remember, path == null ? null : _passwords.Refusal)).ShowDialog();
        return opened;
    }

    private static CheckLine RememberLine(Passwords passwords, bool value) => Form.Check($"Remember the password on this computer, in {passwords.Vault.Name}", value);

    /// <param name="refusal">Why a password that is remembered has to be entered.</param>
    internal static Form UnlockForm(string name, Action<string> open, CheckLine? remember = null, string? refusal = null)
    {
        var password = Form.Secret("Password");
        return new("Protected Project", "Open", [Form.Note($"{name} is protected by a password.{(refusal == null ? "" : $" The remembered password is not available. {refusal}")}"), password, .. remember != null ? new FormLine[] { remember } : []], () => { open(password.Value); return []; });
    }

    internal static Form PasswordForm(KnxProject file, CheckLine? remember = null)
    {
        var (now, next, again) = (Form.Secret("Current password"), Form.Secret("New password", "Leave empty to remove the password"), Form.Secret("Confirm new password"));
        return new("Project Password", "Change",
        [
            Form.Note("The project file is encrypted with this password when it is saved. A lost password cannot be recovered."),
            .. file.Password != null ? new FormLine[] { now } : [], next, again, .. remember != null ? new FormLine[] { remember } : [],
        ], () =>
        {
            if (file.Password != null && now.Value != file.Password) throw new PasswordException(true);
            if (next.Value != again.Value) throw new ValueException("The new passwords do not match.");
            file.Password = next.Value;
            return [];
        });
    }

    /// <summary>The user wants the password remembered with the next saving.</summary>
    private bool _wantsPassword;

    internal void Show(ProjectWorkspace model) { _wantsPassword = false; _runtime.Attach(model); }

    private void ProjectLoaded()
    {
        var model = _model!;
        SetProjectLayout(true);
        StartEngineering(model);
        Word.Text = "";
        model.File.History.Changed += Refresh;
        model.File.BecameChanged += ShowUnsaved;
        if (IsFirst)
        {
            // The connection of a session has them already.
            _ownBus.Security.Clear();
            model.File.Keys.Supply(_ownBus.Security);
        }
        var tree = new ObservableCollection<ProjectNode>();
        ProjectTree.Fit(tree, ProjectTree.WithFolders(model.Project, _treePart));
        foreach (var n in tree.Concat(tree.Where(t => t.Key is Place { Part: Part.Topology }).SelectMany(t => t.Children))) n.IsExpanded = true;
        // Open on the project table. Selecting the folder does not start a device app.
        if (tree.FirstOrDefault(n => n.Key is Place { Part: Part.Topology }) is { } first)
            first.IsSelected = true;
        Tree.ItemsSource = tree;
        RefreshNow();
        if (TablePage.Visibility == Visibility.Visible) Pages.SelectedItem = TablePage;
        // The other windows of the project say what this one is to show, and are in the session already.
        if (IsFirst) { if (ProjectLayout is { } path) LoadLayout(path, false); }
        else if (_session is { } s) Listen(s);
        BeginKeeping();
    }

    /// <returns>False: the user, or an app, wants it to stay open.</returns>
    public bool CloseProject() => Frame.CloseTab(this);

    /// <summary>What the project was known by that was closed last, see <see cref="Known"/>. Null when it is still open elsewhere, or is not opened again.</summary>
    internal string? ClosedFile { get; private set; }

    internal bool CloseDocument()
    {
        ClosedFile = null;
        if (_model is not { } model) return true;
        // It counts when the user is asked whether to save.
        EndEdit();
        var path = _session == null ? model.File.Path : null;
        var goesOn = _runtime.IsShared;
        if (!MayEndLoading() || !goesOn && !MayEndAgentApps() || !_runtime.CloseProject(Confirm)) return false;
        // What is not over yet goes on in the other windows.
        if (goesOn) { _keeper?.Stop(); LeaveOthers(); }
        else
        {
            EndJobs();
            EndKeeping();
            ArchiveClosed(path);
            // This view may stay with its connection.
            Monitors.EndProject();
            _together.Notices.Clear();
            _together.InterfaceTold = null;
            // The next project may be of another house.
            _together.Keys.Clear();
            model.File.Keys.Leave(_ownBus.Security);
        }
        bool Confirm()
        {
            if (goesOn)
            {
                // At the next start the project has these views too.
                if (Frame.Desk.Leaving is { } leaving) Beside.First().Adopt(Layouts(), (i, with) => leaving.GoesOn(_work[i], with));
                GiveAgentAppsTo(Beside.First());
                EndEngineering();
                model.File.History.Changed -= Refresh;
                model.File.BecameChanged -= ShowUnsaved;
                return true;
            }
            // A session goes on with what is not saved.
            if (_session == null && model.File.IsChanged)
                switch (MessageBox.Show(Frame, $"Save the changes to {model.File.Name}?", "Close Project", MessageBoxButton.YesNoCancel, MessageBoxImage.Question))
                {
                    case MessageBoxResult.Yes when !Save(model.File.Path): return false;
                    case MessageBoxResult.Yes when path == null: path = model.File.Path; break;
                    case MessageBoxResult.Yes or MessageBoxResult.No: break;
                    default: return false;
                }
            // The other monitors record all the time. This one was started by somebody who wants to know something.
            if (Monitors[MonitorMode.Bus].Unsaved is > 0 and var frames && Preferences.Current.WarnOnClear && !Monitors.IsWritten
                && MessageBox.Show(Frame, $"{BusView.Some(frames)} of the Bus Monitor {(frames == 1 ? "is" : "are")} not saved and will be deleted.", "Close Project", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return false;
            if (!MayLeaveSession()) return false;
            EndAgentApps();
            if (ProjectLayout is { } layout)
            {
                ClosedFile = Known;
                if (_session is { } s) Frame.Desk.InSessions[ClosedFile!] = new(s.Name, s.Started); else Frame.Desk.InSessions.Remove(ClosedFile!);
                SaveLayout(layout, false);
                if (ClosedFile is { } file) Frame.Desk.Leaving?.Kept(file, [.. _work]);
            }
            EndEngineering();
            model.File.History.Changed -= Refresh;
            model.File.BecameChanged -= ShowUnsaved;
            Detach();
            return true;
        }
        foreach (var p in _open.Keys.ToList()) CloseApp(p);
        EndFollowing();
        (_clip, _isTableUsed) = (null, false);
        ClearMarks();
        Tree.ItemsSource = null;
        SetProjectLayout(false);
        RefreshNow();
        // This view waits for the next project, and until then it must not hold the one that is gone.
        Parameters.Show(null);
        return true;
    }

    private bool Save(string? path)
    {
        if (_model is not { } model) return false;
        // What is still being written belongs to the project too. When it is refused, the reason stands there and the rest is saved.
        foreach (var v in _together.Views) v.EndEdit();
        if (path == null)
        {
            var ask = new SaveFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", FileName = model.File.Name + (UnsavedCopy ? " - copy" : "") + ".knxproj" };
            if (ask.ShowDialog(Frame) != true) return false;
            path = ask.FileName;
        }
        try
        {
            if (SaveConflict(path) is { } conflict)
            {
                MessageBox.Show(Frame, conflict, "Project not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (!MayLoseSignature(model.File, model.File.Path is not { } own || !Paths.Equals(Path.GetFullPath(path), own))) return false;
            KeepRestorePoint(path);
            if (_session is { } s) s.Save(path); else _runtime.Save(path);
            _openedFile = FileStamp.Read(path);
            DropKept();
            RememberProject(path);
            try { _passwords.Saved(path, model.File.Password, _wantsPassword); }
            catch (IOException e) { Log.Write("Passwords", "ERROR", $"Password not remembered: {e.Message}"); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Frame, e.Message, "Project not saved", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        foreach (var v in _together.Views) v.Refreshed();
        return true;
    }

    private void Refresh()
    {
        if (_isRefreshWanted) return;
        _isRefreshWanted = true;
        // Many changes come one after the other, and one look at the project is enough for all.
        Dispatcher.BeginInvoke(() =>
        {
            if (_isRefreshWanted && _model != null) RefreshNow();
        });
    }

    /// <summary>There is something to save now. An app that writes its data makes no step, so nothing else tells that.</summary>
    private void ShowUnsaved() => Dispatcher.BeginInvoke(() => { if (_model is { File.History.Current: null }) Refreshed(); });

    /// <summary>Shows everything as it is in the project now.</summary>
    private void RefreshNow()
    {
        _isRefreshWanted = false;
        FitTree();
        ShowTable();
        ShowSelection();
        ShowPeople();
        Monitors.Renew(_model);
        InvalidateSearch();
        UpdateEngineering();
        Refreshed();
        RenewQuick();
    }

    /// <summary>Makes the tree be as the project is now.</summary>
    private void FitTree()
    {
        if (_model == null || Tree.ItemsSource is not ObservableCollection<ProjectNode> tree) return;
        ProjectTree.Fit(tree, ProjectTree.WithFolders(_model.Project, _treePart));
        CheckMarks();
    }

    private void Refreshed()
    {
        var history = _model?.File.History;
        var isFree = _model != null && Locked == null;
        SaveItem.IsEnabled = isFree && NoFile == null && (_model!.File.IsChanged || UnsavedCopy);
        ProjectSummary();
        MergeItem.IsEnabled = isFree && !ProjectSplit.IsSplit(_model!.File);
        SaveAsItem.IsEnabled = PrintItem.IsEnabled = ExportGroupsItem.IsEnabled = _model != null;
        ImportGroupsItem.IsEnabled = isFree;
        PasswordItem.IsEnabled = isFree && OwnDraft == null;
        UndoItem.IsEnabled = isFree && history!.Undoable.Count > 0;
        RedoItem.IsEnabled = isFree && history!.Redoable.Count > 0;
        UpdateToolbarActions();
        RefreshSidebarDrawers();
        Title = _model == null ? "SixSeven" : $"{ShownName()}{(_session is { } s ? $" [{s.Draft?.Session ?? s.Name}]" : "")} – SixSeven";
        Frame.RefreshHeader();
        FitOffer();
        var installations = _model?.Project.Installations.Of<Installation>().ToArray();
        Status.Text = installations == null ? "No project"
            : $"{Workbench.Some(installations.Sum(i => i.AllDevices.Count), "device")}, {Workbench.Some(installations.Sum(i => i.AllGroupAddresses.Count), "group address", "group addresses")}";
    }

    // ------------------------------------------------------------ what is selected

    private ProjectNode? Node => Tree.SelectedItem as ProjectNode;

    /// <summary>The rows of the table when it was used last, or else the line of the tree.</summary>
    internal IReadOnlyList<DomObject> Selection => _isTableUsed && Table.SelectedItems.Count > 0 ? [.. Table.SelectedItems.Cast<Row>().Select(r => r.Of)] : [.. Nodes.Select(n => n.Target).OfType<DomObject>()];

    private void Selected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // The line has only got another item, for it has moved or has come back into sight. The rows of it that are chosen stay chosen.
        if (e.OldValue == e.NewValue) return;
        // The line before may have no item in the tree any more that would tell it. It would take the choice back as soon as
        // it comes into sight again.
        if (e.OldValue is ProjectNode before && before != e.NewValue) before.IsSelected = false;
        ClearMarks();
        _isTableUsed = false;
        RecordNavigation(Node);
        ShowTable();
        ShowSelection();
        if (Node?.Target is not Device { Hardware2Program.ApplicationProgram: { } program } device) return;
        // A tree binding may select a device during layout. A DCA that asks a
        // question at startup needs a dispatcher that can run its dialog.
        foreach (var p in _runtime.ForDevice(device).Where(p => !_open.ContainsKey(p)))
            Dispatcher.BeginInvoke(() =>
            {
                if (!_open.ContainsKey(p) && Selection is [Device current] && current == device
                    && current.Hardware2Program?.ApplicationProgram == program)
                    Start(p, isByItself: true);
            });
    }

    /// <summary>Tells the apps what is selected, where that is something else than before.</summary>
    private void TellApps()
    {
        var now = Selection;
        if (_told.SequenceEqual(now)) return;
        _told = now;
        _runtime.Select(now);
        foreach (var p in _open.Values.ToList())
            if (p.Package.IsForDevices) ShowDevice(p);
    }
    private IReadOnlyList<DomObject> _told = [];

    /// <summary>
    /// Goes to an object, as an app asked for. The keyboard stays where it is. The user looks at this object now, unless the project is not seen, or they
    /// work in a panel with a tree of its own, or write in the properties of what is chosen there. They go on with that.
    /// </summary>
    bool IShellCallbacks.Navigate(DomObject target)
    {
        if (!GoTo(target)) return false;
        if (!Primary.IsVisible || _activePanel?.Project != null || LastTree != null && PropertiesBody.IsKeyboardFocusWithin) return true;
        // The app may have a window of its own. The buttons are for this object too when the user comes back from it.
        if (!IsWorkedIn(_activePanel)) _workedIn = null;
        if (LastTree != null)
        {
            _lastTree = null;
            ShowSelection();
        }
        return true;
    }

    // ------------------------------------------------------------ apps

    /// <summary>Puts an app into the menu.</summary>
    public AppPackage? Add(string path)
    {
        try
        {
            var package = _runtime.Load(path);
            if (Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), MainWindow.OwnApps)) Frame.Desk.OwnApps.Add(package.Folder);
            Frame.SharePackage(this, package);
            return package;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Log.Write("Apps", "ERROR", $"{path}: {e.Message}");
            return null;
        }
    }

    private void Register(AppPackage package)
    {
        if (_runtime.Packages.Count == 1) AppsMenu.Items.Add(new Separator());
        AppsMenu.Items.Add(EntryOf(package, null));
    }

    private MenuItem EntryOf(AppPackage package, WorkPanel? instead)
    {
        var item = new MenuItem { Header = package.Name.Replace("_", "__", StringComparison.Ordinal), ToolTip = package.ToString(), Icon = Pictures.Of(package.Icon), Tag = package };
        item.Click += (_, _) => StartHere(package, instead);
        return item;
    }

    /// <summary>Something is chosen in another panel than that of the project, and that one is used.</summary>
    private bool IsChoiceBeside => _activePanel is { Project: not null } or { Search.Target: not null };

    /// <summary>The devices that an app is opened with.</summary>
    private Chosen DevicesForApp => (IsChoiceBeside ? Here : InProject).Only(Thing.Device);

    /// <summary>Opens an app from a menu. The page of an app for devices is in the panel of the project, and is for what is chosen there.</summary>
    /// <param name="instead">A panel whose place it takes.</param>
    private void StartHere(AppPackage package, WorkPanel? instead = null)
    {
        if (_model != null && package.IsForDevices && IsChoiceBeside)
        {
            if (DevicesForApp is { Things.Count: > 0 } devices) ChooseInProject(devices);
            else if (!_open.ContainsKey(package)) { AskForDevice(package); return; }
        }
        Start(package, instead);
    }

    private void AskForDevice(AppPackage package) => MessageBox.Show(Frame, "Select a device first.", package.Name, MessageBoxButton.OK, MessageBoxImage.Information);

    /// <summary>The apps in the menu of a panel.</summary>
    /// <param name="instead">The panel whose place an app takes, or null when it gets one of its own.</param>
    private MenuItem AppsEntry(WorkPanel? instead)
    {
        var apps = new MenuItem { Header = "Apps", Icon = new Glyph { Source = Icons.Cards, Width = 15, Height = 15 } };
        FillApps(apps.Items, instead);
        return apps;
    }

    private void FillApps(ItemCollection to, WorkPanel? instead)
    {
        foreach (var package in _runtime.Packages) to.Add(EntryOf(package, instead));
        if (to.Count > 0) to.Add(new Separator());
        var add = new MenuItem { Header = "Add app…" };
        add.Click += AddApp;
        to.Add(add);
    }

    /// <summary>Opens the panel of an app, or goes to it.</summary>
    /// <param name="instead">A panel whose place it takes. An app for devices is a tab of the project, so it takes none.</param>
    /// <param name="isQuiet">The user has not asked for it just now, so they stay where they are.</param>
    /// <param name="isByItself">A device for it was chosen in the project. Its page is shown there, and the user stays in the panel that they are in.</param>
    internal AppPage? Start(AppPackage package, WorkPanel? instead = null, bool isQuiet = false, bool isByItself = false)
    {
        if (_model == null)
        {
            MessageBox.Show(Frame, "Open a project first.", package.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        if (_open.TryGetValue(package, out var page)) { GoToApp(page); return page; }
        if (package.IsForDevices && !Selection.OfType<Device>().Any())
        {
            AskForDevice(package);
            return null;
        }
        if (AgentIn(package) is { } agent) { if (!isQuiet) TellInTheWay(agent, package); return null; }
        if (package.IsForDevices) instead = null;
        if (instead != null && !CanReplace(instead)) return null;
        _runtime.Select(Selection);
        page = MakePage(package);
        if (page.Tab != null)
        {
            Pages.Items.Add(page.Tab);
            if (isByItself) Pages.SelectedItem = page.Tab;
            else if (!isQuiet) GoToApp(page);
        }
        else
        {
            if (!isQuiet) SetOverview(false);
            var panel = CreatePanel(page);
            if (instead != null)
            {
                TakeTurn(panel, instead);
                Replace(instead, panel, !isQuiet);
            }
            else if (isQuiet) PutQuietly(panel);
            else
            {
                PutWhereRoom(panel);
                FocusPanel(panel);
            }
        }
        Run(page);
        return page;
    }

    /// <summary>Makes the page of an app that is not open. It has no place yet, and the app is not started.</summary>
    private AppPage MakePage(AppPackage package)
    {
        var page = new AppPage(package);
        page.Closed += () => Close(package);
        return _open[package] = page;
    }

    /// <summary>Starts the app of a page that has its place.</summary>
    private void Run(AppPage page)
    {
        var package = page.Package;
        page.Start(subscribe => _runtime.Start(package, app =>
        {
            if (ActiveApp == page) _runtime.Activate(package);
            subscribe(app);
            app.WidthSuggested += w => { if (w is >= 80 and < 2000) TreeColumn.Width = new GridLength(w); };
            app.StatusChanged += t => Word.Text = t;
        }));
        _told = Selection;
        if (package.IsForDevices) ShowDevice(page); else page.App?.Select(_told);
    }

    /// <summary>Goes to an app that is open, also when it is in another view.</summary>
    private void GoToApp(AppPage page)
    {
        if (page.Tab != null)
        {
            // It is in the panel of the project, so the user goes there with it.
            ShowTab(page.Tab);
            ActivatePanel(null);
            return;
        }
        SwitchWorkTab(_work.FindIndex(w => w.Panels.Contains(page.Panel!)));
        if (_panels.Contains(page.Panel!)) FocusPanel(page.Panel);
    }

    private bool IsOnDeviceApp => _open.Values.Any(p => p.Tab is { IsSelected: true });

    /// <summary>The app that is used: that of the active panel, or else the one whose tab is chosen.</summary>
    private AppPage? ActiveApp => _activePanel?.App ?? _open.Values.FirstOrDefault(p => p.Tab is { IsSelected: true });

    /// <summary>What an app does by itself, as when one of its buttons is pressed, is done by the one that is used.</summary>
    /// <remarks>An app that has ended is still in the active panel while its window closes.</remarks>
    private void ActivateApp() => _runtime.Activate(ActiveApp is { App: not null } page && _open.ContainsKey(page.Package) ? page.Package : null);

    private void ShowDevice(AppPage page)
    {
        if (page.App == null) return;
        var devices = Selection.OfType<Device>().ToList();
        if (devices.Count == 0) return;
        if (AgentIn(page.Package) is { } agent) { if (CloseApp(page.Package)) TellInTheWay(agent, page.Package); }
        else if (devices.All(page.App.IsFor))
        {
            page.Devices = devices;
            page.ShowUI(() => page.App.GetUI(devices));
        }
        else CloseApp(page.Package);
    }

    internal void Close(AppPackage package) => CloseApp(package);

    /// <returns>False when the app wants to stay.</returns>
    private bool CloseApp(AppPackage package)
    {
        if (!_runtime.Close(package)) return false;
        if (!_open.Remove(package, out var page)) return true;
        // What is of the app goes first. The rest is ours, and nothing can go wrong with it.
        page.Dispose();
        if (page.Panel != null) Discard(page.Panel);
        if (page.Tab != null) Pages.Items.Remove(page.Tab);
        if (page.Tab != null && Pages.SelectedItem == null) Pages.SelectedItem = TablePage;
        return true;
    }

    private void PageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == Pages && IsOtherTable(Pages.SelectedItem)) return;
        if (e.OriginalSource == Pages) UpdatePageTabs();
        if (_model == null || e.OriginalSource != Pages) return;
        UpdateEngineering();
        UpdateActions();
        // A telegram that is chosen has its properties for as long as its page is seen.
        ApplyProperties(_inspected);
        Frame.RefreshHeader();
        ActivateApp();
        ShowPage();
    }

    /// <summary>What was told so far, for all that show it.</summary>
    private readonly ObservableCollection<LogLine> _messages = [];

    private void Note(LogLine line) => Dispatcher.BeginInvoke(() =>
    {
        _messages.Add(line);
        if (line.Level is "ERROR" or "GAP") Word.Text = line.Text.Split('\n')[0].TrimEnd();
    });

    // ------------------------------------------------------------ the menu

    internal void OpenProject(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", Multiselect = true };
        if (ask.ShowDialog(Frame) == true)
            foreach (var path in ask.FileNames) Frame.Open(path);
    }

    private void SaveProject(object sender, RoutedEventArgs e) { if (Computer != null) SaveThere(); else Save(_model?.File.Path); }
    private void SaveProjectAs(object sender, RoutedEventArgs e) => Save(null);
    private void ChangePassword(object sender, RoutedEventArgs e)
    {
        if (_model is not { } m) return;
        var remember = _passwords.Vault.IsAvailable ? RememberLine(_passwords, _wantsPassword || _passwords.Has(m.File.Path)) : null;
        // It is remembered when the project is saved: until then the file has the old one.
        if (new FormWindow(Frame, PasswordForm(m.File, remember)).ShowDialog() == true)
        {
            _wantsPassword = remember?.IsChecked == true;
            if (remember is { IsChecked: false } && _passwords.All.FirstOrDefault(p => m.File.Path is { } path && Paths.Equals(p.Path, path)) is { } known)
                try { _passwords.Forget(known); }
                catch (IOException x) { Log.Write("Passwords", "ERROR", $"Remembered password not removed: {x.Message}"); }
        }
        Refreshed();
    }
    private void PrintProject(object sender, RoutedEventArgs e) { if (_model is { } m) new ReportWindow(Frame, m, [.. Selection.OfType<Knx.Ets.Sdk.Project.Device>()]).ShowDialog(); }
    private const string GroupFiles = "Group addresses (*.xml, *.csv)|*.xml;*.csv";

    private void ExportGroups(object sender, RoutedEventArgs e)
    {
        if (_model is not { } m) return;
        var ask = new SaveFileDialog { Filter = "XML with groups (*.xml)|*.xml|Table (*.csv)|*.csv", FileName = $"{m.File.Name} group addresses.xml", Title = "Export Group Addresses" };
        if (ask.ShowDialog(Frame) == true) Try(() => ExportGroups(ask.FileName));
    }

    internal void ExportGroups(string path)
    {
        var file = GroupFile.Of(Workbench.InstallationOf(Target, _model!));
        file.Save(path, _model!.Project.GroupAddressStyle);
        Word.Text = $"{Workbench.Some(file.Groups.Count, "group address", "group addresses")} written to {Path.GetFileName(path)}";
    }

    private void ImportGroups(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        var ask = new OpenFileDialog { Filter = GroupFiles, Title = "Import Group Addresses" };
        if (ask.ShowDialog(Frame) == true) ImportGroups(ask.FileName);
    }

    /// <summary>Shows what the file would do, and does it when the user agrees.</summary>
    internal void ImportGroups(string path) => Try(() =>
    {
        var window = new GroupImportWindow(Frame, Path.GetFileName(path), new(GroupFile.Read(path), Workbench.InstallationOf(Target, _model!)));
        if (window.ShowDialog() != true) return;
        ShowMade(window.Made);
        Word.Text = $"{Workbench.Some(window.Made.Count, "group address", "group addresses")} imported from {Path.GetFileName(path)}";
    });
    private void Exit(object sender, RoutedEventArgs e) => Frame.CloseAll();
    private void Undo(object sender, RoutedEventArgs e) { if (Locked == null && _model?.File.History is { Undoable.Count: > 0 } h) h.Undo(); }
    private void Redo(object sender, RoutedEventArgs e) { if (Locked == null && _model?.File.History is { Redoable.Count: > 0 } h) h.Redo(); }

    private void AddApp(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFileDialog { Filter = "ETS app (*.etsapp)|*.etsapp" };
        if (ask.ShowDialog(Frame) != true) return;
        if (Add(ask.FileName) is not { } package) MessageBox.Show(Frame, Log.Lines[^1].Text, "Invalid app", MessageBoxButton.OK, MessageBoxImage.Error);
        else
        {
            if (!Preferences.Current.Apps.Contains(package.Source))
            {
                Preferences.Current.Apps.Add(package.Source);
                Preferences.Current.Save();
            }
            if (_model != null) StartHere(package);
        }
    }

    internal void Release()
    {
        _keeper?.Stop();
        Log.Written -= Note;
        _runtime.Registered -= Register;
        _runtime.ProjectOpened -= ProjectLoaded;
        foreach (var other in _beside) other.File.Dispose();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
