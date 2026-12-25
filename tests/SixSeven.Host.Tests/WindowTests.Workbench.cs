using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Knx.Ets.Sdk.Project;
using SixSeven.Host.Help;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    private static string WorkbenchPackage()
    {
        var path = Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH");
        Assert.SkipWhen(string.IsNullOrEmpty(path), "Set SIXSEVEN_WORKBENCH to the built WorkBench.etsapp.");
        return path!;
    }

    /// <summary>The package for ETS when there is one, and the one of this program otherwise. The panel in both is the same.</summary>
    private static string AnyWorkbenchPackage() => Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH") is { Length: > 0 } path ? path : Path.Combine(AppContext.BaseDirectory, "WorkBench.etsapp");

    [Fact]
    public void WorkBench_is_the_only_editor_across_projects()
    {
        With(() =>
        {
            var model = Open();
            Assert.Equal(Part.Topology, Assert.IsType<Place>(_window.Target).Part);
            var tree = Assert.Single(Below(_window).OfType<TreeView>(), t => t.IsVisible);
            Assert.Same(_window.Tree, tree);
            Assert.True(_window.TablePage.IsSelected);
            Assert.Equal(2, _window.Table.Items.Count);
            _window.FindRows.Text = "1.1.2";
            Settle();
            var device = Assert.IsType<Device>(Assert.IsType<DeviceRow>(Assert.Single(_window.Table.Items.Cast<object>())).Of);
            var original = device.Name;
            device.Name = "Updated elsewhere";
            Settle();
            Assert.Equal("Updated elsewhere", Assert.IsType<DeviceRow>(_window.Table.Items[0]).Name);
            model.Project.UndoManager.Undo();
            Settle();
            Assert.Equal(original, device.Name);
            Assert.True(_window.GoTo(device));
            Settle();
            Assert.Equal("", _window.FindRows.Text);
            Assert.Same(device, Assert.Single(_window.Selection));
            Assert.Equal(Visibility.Visible, _window.ParametersPage.Visibility);
            var dca = App("dca", "M-00FA_A-0001-10-0000");
            _window.Start(dca);
            Settle();
            Assert.Contains("Set up 1.1.2", Text);
            Assert.Same(tree, Assert.Single(Below(_window).OfType<TreeView>(), t => t.IsVisible));
            _window.Close(dca);
            model.File.Save(Path.Combine(_folder, "sample.knxproj"));
            Assert.True(_window.CloseProject());
            Settle();
            Open();
            Assert.True(_window.TablePage.IsSelected);
            Assert.Equal(2, _window.Table.Items.Count);
            Assert.Same(tree, _window.Tree);
        });
    }

    [Fact]
    public void Shell_initializes_each_app_once() => With(() =>
    {
        Open();
        var package = App();
        var page = _window.Start(package);
        Assert.NotNull(page);
        Assert.False(page.HasFailed);
        Assert.Same(page, _window.Start(package));
        Assert.Single(Logged, line => line.EndsWith(" Initialize", StringComparison.Ordinal));
        _window.Close(package);
    });

    [Fact]
    public void Shell_needs_no_friend_access_to_the_runtime_or_sdk()
    {
        foreach (var assembly in new[] { typeof(EngineeringRuntime).Assembly, typeof(Device).Assembly })
        {
            var friends = assembly.GetCustomAttributes(typeof(System.Runtime.CompilerServices.InternalsVisibleToAttribute), false);
            Assert.DoesNotContain(friends.Cast<System.Runtime.CompilerServices.InternalsVisibleToAttribute>(),
                a => a.AssemblyName.Split(',')[0] == typeof(MainWindow).Assembly.GetName().Name);
        }
    }

    [Fact]
    public void Worker_notifications_reach_the_shell_on_its_dispatcher_only_while_open() => With(() =>
    {
        Open();
        var package = App();
        var page = _window.Start(package)!;
        Settle();
        var notification = Assert.IsAssignableFrom<Knx.Ets.Sdk.AddIns.AddInViews.IHostNotification>(page.App);
        var received = new List<(string, bool)>();
        page.App.StatusChanged += text => received.Add((text, _window.Dispatcher.CheckAccess()));
        void Post()
        {
            var thread = new Thread(() => notification.SetStatusbarText("Worker", "ready")) { IsBackground = true };
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        }
        Post();
        Settle();
        Assert.Equal(("Worker  ready", true), Assert.Single(received));
        Post();
        _window.Close(package);
        Settle();
        Assert.Single(received);
    });

    [Fact]
    public void Runtime_opens_saves_and_reopens_projects_without_a_window()
    {
        using IShellServices runtime = new EngineeringRuntime(new Settings(_folder));
        var file = Path.Combine(_folder, "test.knxproj");
        var model = SixSeven.Sdk.Tests.Sample.Open("0001-10-ABCD");
        var workspace = ProjectWorkspace.Of(model);
        runtime.Attach(workspace);
        Assert.Same(workspace, runtime.Workspace);
        Assert.Same(workspace, runtime.Project!.Workspace());
        Assert.Throws<InvalidOperationException>(() => runtime.SetCallbacks(null));
        Assert.False(runtime.CloseProject(() => false));
        Assert.Same(workspace, runtime.Workspace);
        var device = model.Project.DefaultInstallation.AllDevices.Of<Device>().First();
        device.Name = "Standalone";
        runtime.Select([device]);
        runtime.Save(file);
        Assert.Throws<InvalidOperationException>(() => runtime.Open(file));
        Assert.True(runtime.CloseProject());
        Assert.Empty(runtime.Selection);
        runtime.Open(file);
        Assert.Equal("Standalone", runtime.Project!.DefaultInstallation.AllDevices.Of<Device>().First().Name);
        Assert.Throws<ArgumentException>(() => runtime.Select([device]));
        Assert.True(runtime.CloseProject());
    }

    [Fact]
    public void External_shell_loads_from_the_binary_sdk_and_owns_its_window()
    {
        var path = Environment.GetEnvironmentVariable("SIXSEVEN_TEST_SHELL");
        Assert.SkipWhen(string.IsNullOrEmpty(path), "Set SIXSEVEN_TEST_SHELL to the packaged MinimalShell sample.");
        using var zip = ZipFile.OpenRead(path!);
        Assert.Equal(new[] { "AddInManifest.xml", "MinimalShell.dll", "Shell.xml" },
            zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        var shell = ShellLoader.Load(path!, _folder);
        Assert.Equal("MinimalShell.Shell", shell.GetType().FullName);
        On(() =>
        {
            using var runtime = new EngineeringRuntime(new Settings(_folder));
            var window = shell.CreateWindow(runtime);
            Assert.Same(window, runtime.Owner());
            window.Show();
            runtime.Attach(ProjectWorkspace.Of(SixSeven.Sdk.Tests.Sample.Open("0001-10-ABCD")));
            Settle();
            Assert.NotNull(runtime.Project);
            Assert.Equal("Minimal shell", window.Title);
            window.Close();
            Assert.Null(runtime.Project);
        });
    }

    [Fact]
    public void Shell_and_its_window_are_supplied_by_the_package()
    {
        using var zip = ZipFile.OpenRead(ShellLoader.DefaultPackage);
        Assert.NotNull(zip.GetEntry("Shell.xml"));
        Assert.NotNull(zip.GetEntry("WorkBench.Shell.dll"));
        Assert.NotNull(zip.GetEntry("WorkBench.dll"));
        Assert.Null(typeof(EngineeringRuntime).Assembly.GetType(typeof(MainWindow).FullName!));
        Assert.DoesNotContain(typeof(EngineeringRuntime).Assembly.GetReferencedAssemblies(), n => n.Name == "WorkBench.Shell");
        var shell = ShellLoader.Load(ShellLoader.DefaultPackage, _folder);
        Assert.Equal("WorkBench.Shell", shell.GetType().Assembly.GetName().Name);
    }

    [Fact]
    public void DcaFixture_opens_after_tree_layout_only_for_the_current_device() => With(() =>
    {
        var m = Open();
        App("dca", "M-00FA_A-0001-10-0000");
        var devices = m.Project.DefaultInstallation.AllDevices.Of<Device>().ToArray();
        Assert.True(_window.GoTo(devices[0]));
        Assert.True(_window.GoTo(devices[1]));
        Assert.DoesNotContain("Set up 1.1.1", Text);
        Settle();
        Assert.Contains("Set up 1.1.2", Text);
    });

    [Fact]
    public void Missing_or_ordinary_apps_do_not_boot_as_shells()
    {
        Assert.Throws<FileNotFoundException>(() => ShellLoader.Load(Path.Combine(_folder, "missing.etsapp")));
        var ordinary = TestApps.Pack(_folder, "Ordinary", TestApps.Manifest("LOCAL-WorkBench"));
        Assert.Throws<InvalidDataException>(() => ShellLoader.Load(ordinary, _folder));
    }

    [Fact]
    public void WorkBench_has_no_private_host_dependencies()
    {
        using var zip = ZipFile.OpenRead(WorkbenchPackage());
        // The panel, and the library with the elements that it draws with.
        Assert.Equal(new[] { "WorkBench.Extended.dll", "WorkBench.dll" }, zip.Entries.Select(e => e.Name).Where(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal));
        foreach (var dll in new[] { "WorkBench.dll", "WorkBench.Extended.dll" }) CheckReferences(zip.GetEntry(dll)!, dll == "WorkBench.dll");
    }

    private static void CheckReferences(ZipArchiveEntry dll, bool usesSdk)
    {
        using var file = dll.Open();
        using var bytes = new MemoryStream();
        file.CopyTo(bytes);
        bytes.Position = 0;
        using var pe = new PEReader(bytes, PEStreamOptions.PrefetchMetadata);
        var metadata = pe.GetMetadataReader();
        var references = metadata.AssemblyReferences.Select(h => metadata.GetAssemblyReference(h)).ToArray();
        if (usesSdk)
        {
            var sdk = Assert.Single(references, a => metadata.GetString(a.Name) == "Knx.Ets.Sdk");
            Assert.Equal(6, sdk.Version.Major);
            Assert.False(sdk.PublicKeyOrToken.IsNil);
        }
        else Assert.DoesNotContain(references, a => metadata.GetString(a.Name).StartsWith("Knx.", StringComparison.Ordinal));
        foreach (var reference in references)
        {
            var name = metadata.GetString(reference.Name);
            Assert.True(name is "mscorlib" or "WindowsBase" or "PresentationCore" or "PresentationFramework" or "System"
                or "Knx.Ets.Sdk" or "Knx.Ets.Sdk.AddIns.AddInViews" or "Knx.Ets.Common.Types" or "Knx.Ets.Common.Resources" or "WorkBench.Extended"
                || name.StartsWith("System.", StringComparison.Ordinal), name);
        }
    }

    [Fact]
    public void WorkBench_browses_the_tree_and_edits_device_fields_together()
    {
        var path = AnyWorkbenchPackage();
        With(() =>
        {
            var model = Open();
            var app = _window.Add(path)!;
            var page = _window.Start(app)!;
            Settle();
            T Control<T>(string name) where T : FrameworkElement => Assert.IsAssignableFrom<T>(page.UI!.FindName(name));
            var tree = Control<TreeView>("Topology");
            var grid = Control<DataGrid>("Objects");
            var address = Control<TextBox>("Address");
            var apply = Control<Button>("ApplyName");
            Assert.Equal(4, tree.Items.Count);
            Assert.Equal(new[] { "Address", "Name", "Product", "Order number", "Application", "Room", "Description" },
                grid.Columns.Select(c => c.Header.ToString()));
            Control<TextBox>("Search").Text = "sw2";
            Assert.Equal(2, grid.Items.Count);
            ((TreeViewItem)tree.Items[2]).IsExpanded = true;
            Click(Control<Button>("Reload"));
            Settle();
            Assert.True(((TreeViewItem)tree.Items[2]).IsExpanded);
            var area = (TreeViewItem)((TreeViewItem)tree.Items[0]).Items[0];
            var line = (TreeViewItem)area.Items[0];
            line.IsExpanded = true;
            Settle();
            ((TreeViewItem)line.Items[1]).IsSelected = true;
            Settle();
            Assert.Equal("Number", grid.Columns[0].Header);
            Assert.Equal(2, grid.Items.Count);
            Assert.Equal("1.1.2", address.Text);
            var device = model.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == "1.1.2");
            var oldDescription = device.Description;
            Control<TextBox>("Editor").Text = "New device";
            Control<TextBox>("Description").Text = "New description";
            address.Text = "1.1.1";
            Click(apply);
            Settle();
            Assert.Contains("already in use", Control<TextBlock>("Status").Text);
            Assert.Equal("Two channels", device.Name);
            Assert.Equal(oldDescription, device.Description);
            address.Text = "8";
            Click(apply);
            Settle();
            Assert.Equal("1.1.8", device.IndividualAddressString);
            Assert.Equal("New device", device.Name);
            Assert.Equal("New description", device.Description);
            model.Project.UndoManager.Undo();
            Assert.Equal("1.1.2", device.IndividualAddressString);
            Assert.Equal("Two channels", device.Name);
            Assert.Equal(oldDescription, device.Description);
            _window.Close(app);
        });
    }

    // Use the packaged DLL. A project reference would test a different loading path.
    [Fact]
    public void WorkBench_edits_the_hosts_project()
    {
        var path = AnyWorkbenchPackage();
        With(() =>
        {
            var model = Open();
            var app = _window.Add(path)!;
            var page = _window.Start(app)!;
            Settle();
            Assert.False(page.HasFailed, string.Join(Environment.NewLine, Logged));
            Assert.Equal(app.AppId, page.App.App.AppId);
            Keep(_frame, "panel-for-ets");
            var help = File.ReadAllBytes(app.HelpFile!);
            Assert.Contains("WorkBench", System.Text.Encoding.UTF8.GetString(app.HelpFile!.EndsWith(".chm", StringComparison.Ordinal) ? new HelpFile(help).Read("/index.htm")! : help));
            T Control<T>(string name) where T : FrameworkElement => Assert.IsAssignableFrom<T>(page.UI!.FindName(name));
            var grid = Control<DataGrid>("Objects");
            var editor = Control<TextBox>("Editor");
            var tree = Control<TreeView>("Topology");
            var apply = Control<Button>("ApplyName");
            var search = Control<TextBox>("Search");
            Assert.Equal(2, grid.Items.Count);
            ((TreeViewItem)((TreeViewItem)tree.Items[0]).Items[0]).IsSelected = true;
            Assert.Equal(2, grid.Items.Count);
            Select("1.1  ");
            Assert.Equal(2, grid.Items.Count);
            search.Text = "channels";
            Assert.Single(grid.Items.Cast<object>());
            Select("1.1.2");
            Assert.Equal("", search.Text);
            Assert.Equal("Two channels", editor.Text);
            var device = model.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == "1.1.2");
            editor.Text = "New name";
            Click(apply);
            Settle();
            Assert.Equal("New name", device.Name);
            model.Project.UndoManager.Undo();
            Assert.Equal("Two channels", device.Name);
            editor.Text = "Stale edit";
            Click(apply);
            Settle();
            Assert.Equal("Two channels", device.Name);
            Assert.Contains("Refresh", Control<TextBlock>("Status").Text);
            model.Project.UndoManager.Redo();
            Assert.Equal("New name", device.Name);
            ((TreeViewItem)tree.Items[1]).IsSelected = true;
            Settle();
            Assert.Equal(3, grid.Items.Count);
            grid.SelectedIndex = 0;
            editor.Text = "New group name";
            Click(apply);
            Settle();
            Assert.Contains(model.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>(), g => g.Name == "New group name");
            _window.Close(app);
            Settle();
        });
    }
}
