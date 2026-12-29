using System.Windows.Controls.Primitives;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;
using SixSeven.Toolkits.Tests;
using SixSeven.TryApps;

namespace SixSeven.Host.Tests;

/// <summary>The window of the program, on a desktop in memory.</summary>
public sealed partial class WindowTests : Desk, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-host-").FullName;
    private readonly int _logged = Log.Lines.Count;
    private MainWindow _frame = null!;
    private ProjectView _window => _frame.Current;

    private readonly MemoryVault _vault = new();

    private void With(Action test, int seconds = 60) => On(() =>
    {
        // No test touches the passwords of the user.
        Passwords.Default = _vault;
        _frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
        _frame.Show();
        Settle();
        try { test(); }
        finally { LeaveAll(); }
    }, seconds);

    /// <summary>
    /// Closes windows as a user does who saves nothing. One that is only hidden stays alive with its project and goes on
    /// working for every line of the log, so each test after it would take a little longer.
    /// </summary>
    internal static void Leave(params MainWindow[] frames)
    {
        Portable.Windows.HiddenHost.Answer = text => text.StartsWith("Save the changes", StringComparison.Ordinal) ? 7 : 1;
        try { foreach (var frame in frames) frame.Close(); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        foreach (var frame in frames)
        {
            // An app may want its project to stay open.
            if (frame.IsVisible) frame.Hide();
            foreach (var tab in frame.Tabs) tab.Model?.File.Dispose();
        }
    }

    /// <summary>The same with all windows of the program. A tab that was pulled out is in one of its own.</summary>
    private void LeaveAll() => Leave([.. _frame.Desk.Windows.Prepend(_frame).Distinct()]);

    public void Dispose()
    {
        // The libraries of an app stay in use.
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private Model Open(string program = "0001-10-ABCD")
    {
        var m = Sample.Open(program);
        _window.Show(ProjectWorkspace.Of(m));
        Settle();
        return m;
    }

    private AppPackage App(string name = "app", string? program = null) => _window.Add(TestApps.Pack(_folder, name, TestApps.Manifest(program: program)))!;
    private IEnumerable<string> Logged => Log.Lines.Skip(_logged).Select(l => $"{l.Level} {l.Text}");

    /// <summary>All of a tree but what the search folders hold a second time.</summary>
    private static ProjectNode[] NodesOf(TreeView tree) => [.. tree.Items.Cast<ProjectNode>().Where(r => r.Key is not SearchFolders).SelectMany(r => r.All)];

    private void Select(string text)
    {
        Assert.True(_window.SelectNode(n => n.Text.StartsWith(text, StringComparison.Ordinal), reveal: false), $"There is no {text} in the tree.");
        Settle();
    }

    private void Press(string text)
    {
        Click(Below(_window).OfType<ButtonBase>().First(b => b.IsVisible && Below(b).OfType<TextBlock>().Any(t => t.Text == text)));
        Settle();
    }

    [Fact]
    public void Shows_the_project() => With(() =>
    {
        Open();
        Assert.Contains("Group addresses", Text);
        Assert.Contains("2 devices, 3 group addresses", Text);
        Select("1.1  ");
        Assert.Equal("Devices (2)", _window.TablePage.Header);
        Assert.Contains("Two channels", Text);
        Select("1.1.2");
        Assert.Equal("Group Objects (2)", _window.TablePage.Header);
        Assert.Contains("Channel B", Text);
    });

    [Fact]
    public void A_name_in_a_table_can_be_changed_and_taken_back() => With(() =>
    {
        var m = Open();
        var device = m.Project.DefaultInstallation.AllDevices.Of<Device>().First();
        Select("1.1  ");
        new DeviceRow(device).Name = "Kitchen switch";
        Settle();
        Assert.Contains("Kitchen switch", Text);
        Assert.Contains("Sample *", _window.Title);
        Assert.True(_window.UndoItem.IsEnabled);
        _window.UndoItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        Assert.Equal("", device.Name);
        Assert.DoesNotContain("Kitchen switch", Text);
        Assert.True(_window.RedoItem.IsEnabled);
    });

    [Fact]
    public void An_app_gets_the_project_the_selection_and_its_buttons() => With(() =>
    {
        Open();
        // The app has a panel above the tree, and a line of the tree can be chosen only where it is seen.
        _frame.Height = 1500;
        var page = _window.Start(App())!;
        Settle();
        Assert.Contains("Sample with 2 devices, start 1", Text);
        Select("1.1.2");
        Assert.Contains("selected: 1.1.2 Two channels", Text);
        Press("First");
        Assert.Contains("Pressed  First", Text);
        Assert.False(page.App.Item("Second").IsEnabled);
        Press("Object of its own");
        Assert.Contains("Beside a thing", Text);
    });

    [Fact]
    public void What_an_app_puts_into_the_project_carries_its_name() => With(() =>
    {
        var m = Open();
        _window.Start(App());
        Settle();
        Press("Note");
        var data = Assert.Single(m.Project.AddinData.Of<AddinData>());
        Assert.Equal("Note", data.Name);
        Assert.Equal("TEST-1", (string?)data.Xml.Attribute("AddinId"));
    });

    [Fact]
    public void Settings_are_kept_from_one_start_to_the_next() => With(() =>
    {
        Open();
        var app = App();
        var page = _window.Start(app)!;
        Settle();
        Assert.Null(Assert.IsType<HostedApp>(page.App).UserConfiguration);
        CloseApp(page);
        Assert.DoesNotContain("start 1", Text);
        _window.Start(app);
        Settle();
        Assert.Contains("start 2", Text);
    });

    [Fact]
    public void An_error_in_an_app_is_told_and_the_program_goes_on() => With(() =>
    {
        Open();
        _window.Start(App());
        Settle();
        Press("Fail");
        Assert.Contains(Logged, l => l.StartsWith("ERROR ToolbarItemClick Fail: The button is broken.", StringComparison.Ordinal));
        Press("First");
        Assert.Contains("Pressed  First", Text);
    });

    [Fact]
    public void Events_of_the_project_come_to_an_instance_of_their_own() => With(() =>
    {
        App();
        Open();
        // ETS does not initialize that instance.
        Assert.Equal(["INFO Opened Sample False", "INFO Dispose"], Logged);
        Assert.True(_window.CloseProject());
        Assert.Equal(["INFO Closing Sample False", "INFO Dispose"], Logged.Skip(2));
        Assert.Null(_window.Model);
        Assert.Equal("No project", _window.Status.Text);
    });

    [Fact]
    public void A_host_message_is_not_a_panel_returned_by_an_app() => With(() =>
    {
        using var page = new AppPage(App());
        var content = new TextBlock { Text = "Device panel" };
        page.ShowUI(() => content);
        Assert.Same(content, page.UI);
        page.ShowUI(() => null);
        Assert.Null(page.UI);
        page.ShowUI(() => throw new InvalidOperationException("Bad panel"));
        Assert.Null(page.UI);
        Assert.True(page.HasFailed);
    });

    private sealed class TranslatedBox : RichTextBox
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static object Read(string value) => Instead.Parse(value);
    }

    [Fact]
    public void A_rich_text_resource_key_is_text_until_the_translation_arrives() => With(() =>
    {
        var document = Assert.IsType<System.Windows.Documents.FlowDocument>(TranslatedBox.Read("$Label"));
        var text = new System.Windows.Documents.TextRange(document.ContentStart, document.ContentEnd);
        Assert.Equal("$Label", text.Text.Trim());
        Assert.IsType<TextBlock>(TranslatedBox.Read("""<TextBlock xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" />"""));
        Assert.Throws<System.Windows.Markup.XamlParseException>(() => TranslatedBox.Read("<broken"));
        Assert.Throws<System.Windows.Markup.XamlParseException>(() => Instead.Parse("$Label"));
    });

    [Fact]
    public void An_app_for_devices_opens_with_them() => With(() =>
    {
        App("dca", "M-00FA_A-1234-56-7890");
        Open("1234-56-7890");
        Select("1.1  ");
        Assert.DoesNotContain("Set up", Text);
        Select("1.1.1");
        Assert.Contains("Set up 1.1.1, configuration 1", Text);
        Select("1.1.2");
        Assert.Contains("Set up 1.1.2", Text);
    });

    [Fact]
    public void The_panel_probe_uses_visible_settings_and_leaves_sensitive_controls_alone() => With(() =>
    {
        var panel = new StackPanel();
        var name = new TextBox { Name = "RoomLabel", Text = "Office" };
        panel.Children.Add(new TextBox { Name = "UserName" });
        panel.Children.Add(new TextBox { Name = "ServerName" });
        panel.Children.Add(new TextBox { Name = "Description", IsReadOnly = true });
        panel.Children.Add(new TextBox { Name = "DeviceName", Visibility = Visibility.Collapsed });
        panel.Children.Add(new CheckBox { Content = "Accept licence terms" });
        panel.Children.Add(name);
        var window = new Window { Content = panel, Width = 400, Height = 300 };
        try
        {
            window.Show();
            Settle();
            var field = Assert.Single(PanelControls.Fields(panel), f => PanelControls.Safe(f, "Demo"));
            Assert.Same(name, field.Control);
            PanelControls.Change(field);
            Settle();
            Assert.Equal("Test", name.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void A_device_panel_can_edit_save_and_reopen_its_configuration() => With(() =>
    {
        var app = App("dca", "M-00FA_A-0001-10-ABCD");
        var model = Open();
        Select("1.1.1");
        Assert.Contains("Stored channels 1", Text);
        Press("Set two channels");
        Assert.Contains("Stored channels 2", Text);
        _window.Close(app);
        Settle();
        var path = Path.Combine(_folder, "sample.knxproj");
        model.File.Save(path);
        var original = _window.Model;
        // Opening an existing file selects its tab. Close it before testing a fresh read.
        Assert.True(_window.Open(path));
        Assert.Same(original, _window.Model);
        Assert.True(_window.CloseProject());
        Assert.Null(_window.Model);
        Assert.True(_window.Open(path));
        Settle();
        Assert.NotSame(original, _window.Model);
        Select("1.1.1");
        Assert.Contains("Stored channels 2", Text);
        var first = _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == "1.1.1");
        Assert.Equal(2, first.ActiveComObjectInstanceRefs.Count);
        Assert.Equal([2, 0, 1], first.BinaryDatas["Test panel"].Data);
    });

    [Fact]
    public void An_app_for_other_devices_stays_away() => With(() =>
    {
        App("dca", "M-00FA_A-1234-56-7890");
        Open();
        Select("1.1.1");
        Assert.DoesNotContain("Set up", Text);
    });

    [Fact]
    public void An_app_can_go_to_an_object() => With(() =>
    {
        var m = Open();
        m.Project.Root.NavigateToDevice(m.Project.DefaultInstallation.AllDevices.Of<Device>().Last());
        Settle();
        Assert.StartsWith("1.1.2", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text);
    });

    // ---------------------------------------------------------------- the workplace

    /// <summary>The windows of one kind that can be seen. One that a test before this one has left is only hidden.</summary>
    private static IEnumerable<T> OnScreen<T>() where T : Window => Application.Current.Windows.OfType<T>().Where(w => w.IsVisible);

    /// <summary>Does something that opens a window, and works in that window until it is closed.</summary>
    private static void InWindow<T>(Action open, Action<T> work, string? title = null) where T : Window
    {
        var was = false;
        WhileOpening(open, look =>
        {
            if (was) return;
            if (OnScreen<T>().FirstOrDefault(w => title == null || w.Title == title) is not { } w) { look(false); return; }
            was = true;
            try { work(w); }
            finally { w.Close(); }
        });
        Assert.True(was, $"No {typeof(T).Name} has opened.");
    }

    /// <summary>
    /// Opens something, and looks for its window as soon as nothing else is to be done. It may not be there yet: on a slow computer another
    /// one comes first and says what is waited for. So it is looked for until what opens it has come back.
    /// </summary>
    /// <param name="look">
    /// It gets a way to look once more: at once, or a little later. After a failure in it the windows that still come are closed, because nobody
    /// answers them. Otherwise the test would wait for ever, and the failure would not be told.
    /// </param>
    private static void WhileOpening(Action open, Action<Action<bool>> look)
    {
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var before = OnScreen<DialogWindow>().ToHashSet();
        var isOver = false;
        Exception? error = null;
        void Look()
        {
            if (isOver) return;
            if (error == null)
            {
                try { look(Again); return; }
                catch (Exception e) { error = e; }
            }
            // Windows from before belong to somebody else.
            OnScreen<DialogWindow>().LastOrDefault(w => !before.Contains(w))?.Close();
            Again(false);
        }
        void Again(bool isAtOnce)
        {
            if (isAtOnce) ui.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle, Look);
            else Task.Delay(20).ContinueWith(_ => Again(true), TaskScheduler.Default);
        }
        Again(true);
        try
        {
            open();
            Settle();
            // One that holds nobody up is still there.
            ui.Invoke(Look, System.Windows.Threading.DispatcherPriority.SystemIdle);
        }
        // Without the right answers it cannot do what it should.
        catch (Exception) when (error != null) { }
        finally { isOver = true; }
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }

    /// <summary>The same for windows that come one after the other.</summary>
    private static void InWindows<T>(Action open, params Action<T>[] works) where T : Window
    {
        var done = 0;
        WhileOpening(open, look =>
        {
            if (OnScreen<T>().FirstOrDefault() is not { } w) { look(false); return; }
            try
            {
                Assert.True(done < works.Length, $"Nobody has thought of {w.GetType().Name} \"{w.Title}\".");
                works[done++](w);
            }
            finally { w.Close(); }
            look(true);
        });
        Assert.Equal(works.Length, done);
    }

    private T LineOf<T>(string label) where T : FormLine => Below(_window).OfType<LinesView>().Where(v => v.IsVisible).SelectMany(v => v.Items.OfType<T>()).First(l => l.Label == label);
    private TextBox BoxOf(string label) => Below(_window).OfType<TextBox>().First(b => b.IsVisible && b.DataContext is TextLine l && l.Label == label);
    private void Page(string header) { Click(header); Settle(); }

    private void Write(TextBox box, string text)
    {
        Click(box);
        Press(A, true);
        Type(text);
    }

    [Fact]
    public void Parameters_are_set_on_their_pages() => With(() =>
    {
        var m = Open();
        var device = m.Project.DefaultInstallation.AllDevices.Of<Device>().First();
        Select("1.1.1");
        Assert.Equal("Group Objects (1)", _window.TablePage.Header);
        Page("rameters");
        Assert.Contains("General", Text);
        var channels = LineOf<ChoiceLine>("Channels");
        Assert.Equal("one", channels.Chosen!.Text);
        var box = Below(_window).OfType<ComboBox>().First(b => b.DataContext == channels);
        Click(box);
        Settle(300);
        Click("two");
        Settle(300);
        Assert.Equal(2, device.ActiveComObjectInstanceRefs.Count);
        Assert.Equal("Group Objects (2)", _window.TablePage.Header);
        Assert.Same(channels, LineOf<ChoiceLine>("Channels"));
        // The page that came with it.
        _window.Parameters.PageTree.Items.Cast<PageNode>().SelectMany(p => p.All).Single(p => p.Title == "B").IsSelected = true;
        Settle();
        Write(BoxOf("Delay"), "99");
        Press(Enter);
        Assert.Contains("0", LineOf<TextLine>("Delay").Error);
        Assert.Equal("5", LineOf<TextLine>("Delay").Text);
        Write(BoxOf("Delay"), "12");
        Press(Enter);
        Assert.True(LineOf<TextLine>("Delay").IsSpecial);
        Press('Z', true);
        Assert.Equal("12", LineOf<TextLine>("Delay").Text);
        _window.UndoItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        Assert.Equal("5", LineOf<TextLine>("Delay").Text);
        _window.UndoItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        Assert.Equal("Group Objects (1)", _window.TablePage.Header);
    });

    [Fact]
    public void What_the_manufacturer_says_stands_below_the_parameters() => With(() =>
    {
        const string P = "M-00FA_A-0001-10-ABCD";
        var file = SixSeven.Core.KnxProject.Open(Sample.Zip(body: Sample.Program
            .Replace("<ApplicationProgram ", "<ApplicationProgram ContextHelpFile=\"M-00FA_BG--Help.2Ezip\" ", StringComparison.Ordinal)
            .Replace("<ParameterBlock ", "<ParameterBlock HelpContext=\"Page\" ", StringComparison.Ordinal)
            .Replace($"<ParameterRefRef RefId=\"{P}_P-1_R-1\" />", $"""
                <ParameterRefRef RefId="{P}_P-1_R-1" HelpContext="Channels" />
                <ParameterBlock Id="{P}_PB-9" Name="g" Text="" Inline="true" Layout="Grid"><Rows><Row Id="{P}_PB-9_R-1" /></Rows><Columns><Column Id="{P}_PB-9_C-1" Width="85%" /><Column Id="{P}_PB-9_C-2" Width="10%" /><Column Id="{P}_PB-9_C-3" Width="5%" /></Columns>
                  <ParameterSeparator Id="{P}_PS-1" Text="How long it waits" Cell="1,1" /><ParameterRefRef RefId="{P}_P-2_R-2" Cell="1,2" /><ParameterSeparator Id="{P}_PS-2" Text="s" Cell="1,3" /></ParameterBlock>
                """, StringComparison.Ordinal)));
        file.Archive.Write("M-00FA/Baggages.xml", System.Text.Encoding.UTF8.GetBytes($"""<KNX xmlns="{Sample.Ns}"><ManufacturerData><Manufacturer RefId="M-00FA"><Baggages><Baggage TargetPath="" Name="Help.zip" Id="M-00FA_BG--Help.2Ezip" /></Baggages></Manufacturer></ManufacturerData></KNX>"""));
        var help = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(help, System.IO.Compression.ZipArchiveMode.Create, true))
            foreach (var (name, text) in new[] { ("Page", "#All of it\r\n* one\r\n* two"), ("Channels", "How *many* there are") })
                using (var w = new StreamWriter(zip.CreateEntry(name + ".txt").Open())) w.Write(text);
        file.Archive.Write("M-00FA/Baggages/Help.zip", help.ToArray());
        _window.Show(new ProjectWorkspace(file) { Language = new("en-US") });
        Settle();
        Select("1.1.1");
        Page("rameters");
        string Help() => new System.Windows.Documents.TextRange(_window.Parameters.HelpText.ContentStart, _window.Parameters.HelpText.ContentEnd).Text;
        Assert.Equal("All of it\r\n\u2022 one\r\n\u2022 two", Help());
        var box = Below(_window).OfType<ComboBox>().First(b => b.DataContext is ChoiceLine);
        box.Focus();
        Settle();
        Assert.Equal("Channels\r\nHow many there are", Help());
        // The columns are as wide as the program wants, and no line of the table is higher than one of text.
        var table = Below(_window).OfType<TableView>().Single();
        Assert.Equal(8.5, table.ColumnDefinitions[1].ActualWidth / table.ColumnDefinitions[2].ActualWidth, 0.2);
        Assert.InRange(table.ActualHeight, 15, 40);
        Select("1.1");
        Select("Trades");
    });

    [Fact]
    public void Properties_are_written_in_the_panel() => With(() =>
    {
        var m = Open();
        Assert.Equal("17", LineOf<TextLine>("Project number").Text);
        Assert.Equal("224.0.23.12", LineOf<TextLine>("Routing address").Text);
        Select("1.1.1");
        Assert.Equal("SW2", LineOf<TextLine>("Order number").Text);
        Write(BoxOf("Name"), "Pantry");
        Press(Enter);
        Assert.StartsWith("1.1.1  Pantry", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text);
        Write(BoxOf("Address"), "2");
        Press(Enter);
        Assert.Contains("1.1.2 is in use: Two channels.", Text);
        Press(0x73); // F4
        Assert.DoesNotContain("Order number", Text);
        Press(0x73);
        Assert.Contains("Order number", Text);
    });

    [Fact]
    public void Group_objects_are_linked_from_a_list() => With(() =>
    {
        var m = Open();
        Select("1.1.2");
        Click("Channel A");
        Assert.Equal("Channel A", LineOf<TextLine>("Name").Text);
        Press('L', true);
        Assert.Equal(["Group addresses:", "0/0/1  Kitchen", "0/0/2  Hall", "2/1/1  Everything off"], LinesOf(QuickNow).Select(l => l.TrimStart('*')).Where(l => !l.StartsWith("New", StringComparison.Ordinal)));
        Type("hall");
        Assert.Equal("0/0/2  Hall", ChosenOf(QuickNow));
        Press(Enter);
        Settle();
        Assert.False(QuickNow.IsOpen);
        var o = m.Project.DefaultInstallation.AllDevices.Of<Device>().Last().ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
        Assert.Equal("0/0/2", Workbench.LinksOf(o));
        Assert.Equal("0/0/2", LineOf<TextLine>("Group addresses").Text);
        // A new one is made and linked, with the next free number and the name of the object.
        Press('L', true);
        Assert.Equal("New group address 0/0/3 “Channel A, Switch”", ChosenOf(QuickNow));
        Press(Enter);
        Settle();
        Assert.Equal("0/0/2, 0/0/3", Workbench.LinksOf(o));
        // The row is still the selected one.
        Assert.Equal(o, Assert.Single(_window.Selection));
        Press(0x2E); // Delete
        Assert.Equal("", Workbench.LinksOf(o));
    });

    [Fact]
    public void The_mouse_tells_what_is_meant() => With(() =>
    {
        Open();
        Select("1.1.1  ");
        Assert.IsType<Device>(Assert.Single(_window.Selection));
        var row = Below(_window.Table).OfType<DataGridRow>().First();
        // The row is selected before the table has the keyboard, and the menu is for the row nevertheless.
        Click(Below(row).OfType<DataGridCell>().First(), button: 1);
        Settle();
        Assert.Equal(((Row)row.Item).Of, Assert.Single(_window.Selection));
        Assert.Equal("Group object", _window.PropertiesTitle.Text.Split(' ', 3) is [var a, var b, ..] ? $"{a} {b}" : "");
        Assert.True(_window.Table.ContextMenu.IsOpen);
        _window.Table.ContextMenu.IsOpen = false;
        Settle();
        Assert.Equal(((Row)row.Item).Of, Assert.Single(_window.Selection));
        Click(Below(_window.Tree).OfType<TextBlock>().First(b => b.Text.StartsWith("1.1.1  ", StringComparison.Ordinal)));
        Settle();
        Assert.IsType<Device>(Assert.Single(_window.Selection));
    });

    [Fact]
    public void Menus_add_copy_and_delete() => With(() =>
    {
        var m = Open();
        Select("Buildings");
        // The button that adds buildings has the word too.
        Click(Below(_window.Tree).OfType<TextBlock>().First(b => b.Text == "Buildings"));
        InWindow<FormWindow>(() => { Click(_window.AddList); Settle(300); Click("Building _part…"); }, w =>
        {
            w.Lines.Items.OfType<TextLine>().First(l => l.Label == "Name").Text = "Barn";
            w.Accept();
        });
        Assert.StartsWith("Barn", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text);
        Select("1.1.2");
        Click("1.1.2  Two channels");
        Press('C', true);
        Press('V', true);
        Assert.Equal(3, m.Project.DefaultInstallation.AllDevices.Count);
        Assert.StartsWith("1.1.3", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text);
        Press(0x2E);
        Assert.Equal(2, m.Project.DefaultInstallation.AllDevices.Count);
        // The one before is selected then.
        Assert.StartsWith("1.1.2", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text);
    });

    [Fact]
    public void Deleting_rows_goes_on_to_the_next_one() => With(() =>
    {
        var m = Open();
        m.Project.DefaultInstallation.GroupRanges.At<GroupRange>(0).GroupRanges.At<GroupRange>(0).GroupAddresses.Add("Lamp", 4);
        Settle(300);
        Select("0/0  ");
        var all = _window.Table.Items.Cast<Row>().Select(r => r.Of).ToList();
        Assert.True(all.Count >= 5);
        void Has(int row, DomObject what)
        {
            Settle();
            Assert.Equal((row, what), (_window.Table.SelectedIndex, Assert.Single(_window.Selection)));
            var cell = Assert.IsType<DataGridCell>(System.Windows.Input.Keyboard.FocusedElement);
            Assert.Same(((Row)_window.Table.Items[row]!).Of, ((Row)cell.DataContext).Of);
        }
        Click(Below(Below(_window.Table).OfType<DataGridRow>().ElementAt(1)).OfType<DataGridCell>().ElementAt(1));
        Has(1, all[1]);
        Press(0x2E);
        Has(1, all[2]);
        Press(0x28); // Down
        Has(2, all[3]);
        Press(0x2E);
        Has(2, all[4]);
        // From the last one it goes back.
        while (_window.Table.Items.Count > 3) { Press(0x2E); Settle(); }
        _window.Table.SelectedIndex = 2;
        Press(0x2E);
        Has(1, ((Row)_window.Table.Items[1]).Of);
        // The range in the tree is not meant, also when no row is left or chosen.
        Press(0x2E);
        Settle();
        Press(0x2E);
        Settle();
        Press(0x2E);
        Settle();
        Assert.Empty(_window.Table.Items);
        Press(0x2E);
        Settle();
        Assert.StartsWith("0/0", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text);
        // Each of them can be taken back.
        while (_window.Table.Items.Count < all.Count) { var before = _window.Table.Items.Count; Press('Z', true); Settle(); Assert.Equal(before + 1, _window.Table.Items.Count); }
    });

    [Fact]
    public void A_product_of_the_project_is_added_from_the_catalog() => With(() =>
    {
        var m = Open();
        Select("1.1  ");
        Press('K', true);
        Settle();
        Assert.Contains("Add to 1.1 Living", Text);
        Type("sw2");
        Assert.True(Catalog.AddButton.IsEnabled, Text);
        Click("Add to 1.1 Living");
        Assert.Equal(3, m.Project.DefaultInstallation.AllDevices.Count);
        Assert.Contains("Added 1.1.3 Switch 2-fold", Text);
        // The number of rows stands in a badge of its own, so the title is not one text.
        Assert.Equal("Devices (3)", _window.TablePage.Header);
        Click(_window.TablePage);
        Settle();
        Assert.Contains("1.1.3", Text);
    });

    // ---------------------------------------------------------------- sessions

    /// <summary>Someone else in the session, without a window.</summary>
    /// <param name="code">The invitation of an agent.</param>
    private SessionClient Join(string name, string person = "Boris", string ui = "terminal", string? code = null)
    {
        var c = SessionClient.Attach(_window.Sessions, name, person, ui, _ => { }, pass: code);
        Until(() => _window.Session!.People.Any(p => p.Number == c.Number));
        return c;
    }

    private static void Until(Func<bool> what, int most = 300)
    {
        // Once is enough: what another thread does may be different a moment later.
        var isSo = what();
        for (var i = 0; i < most && !isSo; i++) { Thread.Sleep(5); Settle(); isSo = what(); }
        Assert.True(isSo);
        Settle();
    }

    private readonly Lock _serverLock = new();
    private SessionServer? _server;
    /// <summary>Each draft has one of its own.</summary>
    private readonly List<SessionServer> _draftServers = [];
    private bool _isDown;

    /// <summary>The process of the session dies, and does not start again before it may.</summary>
    private void LoseSession()
    {
        lock (_serverLock) _isDown = true;
        _server!.Dispose();
        _server = null;
    }

    private void FindSession() { lock (_serverLock) _isDown = false; }

    private void Serve(SessionStore store, string name)
    {
        lock (_serverLock)
        {
            if (SessionStore.SessionOf(name) != null) { if (!store.IsRunning(name)) _draftServers.Add(new(store, name)); return; }
            if (_isDown) throw new IOException("It does not start.");
            _server ??= new(store, name);
        }
    }

    private void InSession(Action<Model, SessionClient> test) => With(() =>
    {
        _window.StartSession = Serve;
        _window.Person = "Anna";
        var m = Open();
        InWindow<FormWindow>(() => Menu("Session", "Start a session…"), w => { Assert.Contains("over ssh", Text); Press(Enter); });
        Assert.Equal("sample", _window.Session?.Name);
        Assert.Contains("Session sample: only you", Text);
        try { using var other = Join("sample"); test(m, other); }
        finally
        {
            foreach (var s in _draftServers) s.Dispose();
            _server?.Dispose();
        }
    });

    [Fact]
    public void Two_work_in_one_project() => InSession((m, other) =>
    {
        Assert.Contains("Session sample: Boris", Text);
        var theirs = new Model(other.File);
        Select("1.1.1");
        // What is being typed stays while the others work.
        var box = BoxOf("Name");
        Click(box);
        Press(A, true);
        Type("Half");
        theirs.Project.DefaultInstallation.AllDevices.Of<Device>().Last().Name = "Theirs";
        Until(() => Text.Contains("1.1.2  Theirs", StringComparison.Ordinal));
        Assert.Contains("Boris: ", Text);
        Assert.Equal("Half", box.Text);
        Press(Enter);
        other.Pump();
        Assert.Equal("Half", theirs.Project.DefaultInstallation.AllDevices.Of<Device>().First().Name);
        // Each sees where the others are.
        other.Look(theirs.Project.DefaultInstallation.AllDevices.Of<Device>().Last().Id, "1.1.2 Theirs");
        Until(() => NodesOf(_window.Tree).Any(n => n.People.Count > 0));
        Assert.Equal("Boris at 1.1.2  Theirs", string.Join(", ", NodesOf(_window.Tree).Where(n => n.People.Count > 0).Select(n => $"{n.People.Single().Name} at {n.Text}")));
        for (var i = 0; i < 100 && other.Others.FirstOrDefault()?.Where is null or ""; i++) { Thread.Sleep(5); other.Pump(); }
        Assert.Equal("1.1.1 Half", Assert.Single(other.Others).Where);
        Menu("Session", "Boris (terminal): 1.1.2 Theirs");
        Assert.StartsWith("1.1.2", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text, StringComparison.Ordinal);
    });

    [Fact]
    public void It_says_why_something_cannot_come_back() => InSession((m, other) =>
    {
        var file = other.File;
        var gone = m.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().First();
        m.File.History.Do("Delete", () => m.Remove([gone.Element()]));
        for (var i = 0; i < 100 && file.Find("GA-1") != null; i++) { Thread.Sleep(5); other.Pump(); }
        // Boris takes something over from another project, and it has the same identifier there.
        file.History.Do("Merge", () => file.Find("GR-2")!.Add(new System.Xml.Linq.XElement(file.Ns + "GroupAddress", new System.Xml.Linq.XAttribute("Id", "P-0001-0_GA-1"), new System.Xml.Linq.XAttribute("Address", 9), new System.Xml.Linq.XAttribute("Name", "From elsewhere"))));
        Until(() => Text.Contains("Boris: Merge", StringComparison.Ordinal));
        _window.UndoItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        Assert.Contains("identifier P-0001-0_GA-1", Assert.Single(_window.Notices).Text);
        Assert.Contains("identifier P-0001-0_GA-1", Text);
        Assert.Equal("From elsewhere", (string?)m.File.Find("GA-1")!.Attribute("Name"));
        Assert.True(_window.UndoItem.IsEnabled);
        Assert.False(_window.RedoItem.IsEnabled);
    });

    [Fact]
    public void A_session_is_left_and_found_again() => InSession((m, other) =>
    {
        m.Project.DefaultInstallation.AllDevices.Of<Device>().First().Name = "Left";
        // Nothing is asked: it is all in the session.
        Assert.True(_window.CloseProject());
        Assert.Contains("Detached from session sample. The session continues.", Text);
        Assert.Equal("sample", _window.LeftSession);
        var info = Assert.Single(_window.Sessions.All());
        Assert.Equal("running, not saved", MainWindow.StateOf(info));
        Menu("Session", "Attach to a session…");
        Settle();
        Assert.Equal(["Sessions:", "*sample", "On another computer…"], LinesOf(QuickNow));
        Assert.Contains("Boris", DetailsNow(QuickNow));
        Press(Enter);
        Settle();
        Select("1.1.1  Left");
        Assert.NotSame(m, _window.Model);
        Assert.True(_window.Model!.File.IsChanged);
        _window.EndSession();
        Settle();
        Assert.Empty(_window.Sessions.All());
        Assert.Contains("1.1.1  Left", Text);
        Assert.DoesNotContain("Session sample", Text);
        for (var i = 0; i < 100 && other.IsConnected; i++) { Thread.Sleep(5); other.Pump(); }
        Assert.False(other.IsConnected);
    });
}
