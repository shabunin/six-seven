using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    // Only the small generated projects below may be used for screenshots.
    private static void CaptureDemo(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is not { Length: > 0 } dir) return;
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(dir).FullName, name + ".png"), Still(window));
    }

    /// <summary>The window when nothing in it moves any more.</summary>
    private static byte[] Still(Window window)
    {
        Settle();
        // A picture is the last frame that was drawn, and that comes a little later than the change. So it waits until two are the same.
        var picture = Picture(window)!;
        for (var i = 0; i < 12; i++)
        {
            Settle(120);
            var next = Picture(window)!;
            var isSame = next.AsSpan().SequenceEqual(picture);
            picture = next;
            if (isSame) break;
        }
        return picture;
    }

    private static void CaptureMenu(ContextMenu menu, string name)
    {
        if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is not { Length: > 0 } dir) return;
        Settle();
        if (Picture(menu) is { } picture) File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(dir).FullName, name + ".png"), picture);
    }

    [Fact]
    public void Dashboard_opens_a_working_copy_and_saves_it_separately() => With(() =>
    {
        Assert.True(_window.StartPage.IsSelected);
        CaptureDemo(_frame, "start");
        var original = Save("Example.knxproj");
        var first = File.ReadAllBytes(original);
        Assert.True(_window.Open(original));
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Single(_window.RecentFiles.Items);
        CardMenu(_window.RecentFiles, "Example", "Open a working copy");
        Assert.Null(_window.Model!.File.Path);
        Assert.Contains("Working copy", _window.ProjectState.Text);
        Assert.NotNull(_window.SaveConflict(original));
        Second.Name = "Office lights";
        Settle();
        Assert.True(_window.SaveQuick.IsEnabled);
        var copy = Path.Combine(_folder, "Copy.knxproj");
        Portable.Windows.HiddenHost.Picker = ask => ask.Save ? [copy] : null;
        try { Click(_window.SaveQuick); Settle(); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Equal(copy, _window.Model.File.Path);
        Assert.NotNull(_window.SaveConflict(original));
        Assert.False(_window.SaveQuick.IsEnabled);
        Assert.Equal(first, File.ReadAllBytes(original));
        Assert.True(_window.CloseProject());
        Assert.True(_window.Open(copy));
        Assert.Equal("Office lights", Second.Name);
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Equal(2, _window.RecentFiles.Items.Count);
        Click(_window.ForgetRecent);
        Assert.Empty(_window.RecentFiles.Items);
        Assert.True(File.Exists(original));
        Assert.True(File.Exists(copy));
    });

    /// <summary>Opens the menu of a project card with the right button and chooses one of its lines.</summary>
    private static void CardMenu(ItemsControl cards, string name, string item)
    {
        var card = Below(cards).OfType<FrameworkElement>().First(b => b.ContextMenu != null && b.DataContext is ProjectView.RecentProject p && p.Name == name);
        Click(card, button: 1);
        Settle(300);
        Assert.True(card.ContextMenu.IsOpen);
        CaptureMenu(card.ContextMenu, "menu-card");
        Click(card.ContextMenu.Items.OfType<MenuItem>().Single(i => i.Header.ToString()!.Replace("_", "") == item));
        Settle();
    }

    [Fact]
    public void A_project_card_shows_the_file_and_has_a_menu_for_it() => With(() =>
    {
        foreach (var name in new[] { "School", "Office north wing", "Villa" })
        {
            Assert.True(_window.Open(Save(name + ".knxproj")));
            Assert.True(_window.CloseProject());
            Settle();
        }
        var path = Path.Combine(_folder, "Villa.knxproj");
        Assert.Equal(["Villa", "Office north wing", "School"], _window.RecentFiles.Items.Cast<ProjectView.RecentProject>().Select(p => p.Name));
        var card = (ProjectView.RecentProject)_window.RecentFiles.Items[0];
        Assert.Contains("Modified: ", Text);
        Assert.Contains(_folder, Text);

        // Tags are kept with the path. The search finds the project by them.
        InWindow<FormWindow>(() => Click("Add tags"), w => { Type("north"); Press(Enter); });
        Assert.Equal("north", card.Tags);
        Assert.Contains("north", File.ReadAllText(Path.Combine(_folder, "settings", "project-tags.json")));
        CaptureDemo(_frame, "start-cards");
        _window.ProjectQuery.Text = "north";
        Settle();
        Assert.Equal(["Villa", "Office north wing"], _window.RecentFiles.Items.Cast<ProjectView.RecentProject>().Select(p => p.Name));
        _window.ProjectQuery.Text = "north villa";
        Settle();
        Assert.Same(card, Assert.Single(_window.RecentFiles.Items));
        _window.ProjectQuery.Text = "south";
        Settle();
        Assert.Empty(_window.RecentFiles.Items);
        Assert.Contains("No matching projects.", Text);
        _window.ProjectQuery.Text = "";
        Settle();

        // The menu of a card writes a copy of the file. It takes the card away, and the file stays.
        var export = Path.Combine(_folder, "Exported.knxproj");
        Portable.Windows.HiddenHost.Picker = ask => ask.Save ? [export] : null;
        try { CardMenu(_window.RecentFiles, "Villa", "Export…"); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(export));
        CardMenu(_window.RecentFiles, "Villa", "Remove from the list");
        Assert.Equal(2, _window.RecentFiles.Items.Count);
        Assert.True(File.Exists(path));

        // The tags come back with the project. A file that has gone says so on its card.
        Assert.True(_window.Open(path));
        Settle();
        Assert.Equal("north", ((ProjectView.RecentProject)_window.RecentFiles.Items[0]).Tags);

        // The overview over an open project has the same cards, and the projects that are open.
        Click(_window.BrandButton);
        Settle();
        Assert.Equal("Sample", Assert.IsType<ProjectView.OpenCard>(Assert.Single(_window.OpenProjects.Items)).Name);
        Assert.Equal(3, _window.OverviewRecent.Items.Count);
        _window.OverviewQuery.Text = "school";
        Settle();
        Assert.Single(_window.OverviewRecent.Items);
        CardMenu(_window.OverviewRecent, "School", "Open");
        Assert.Equal(2, _frame.Tabs.Count);
        Assert.EndsWith("School.knxproj", _window.Model!.File.Path);
        Assert.True(_frame.CloseTab(_window));
        Assert.True(_window.CloseProject());
        Settle();
        File.Delete(path);
        _window.ProjectQuery.Text = "villa";
        Settle();
        Assert.Single(_window.RecentFiles.Items);
        Assert.Contains("File not found", Text);
    });

    [Fact]
    public void Dashboard_detects_an_external_save_and_keeps_the_local_edit() => With(() =>
    {
        var path = Save("Project.knxproj");
        Assert.True(_window.Open(path));
        Assert.Null(_window.SaveConflict(path));
        Second.Name = "Local change";
        Settle();
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
        var external = File.ReadAllBytes(path);
        Assert.Contains("changed or removed", Answer(true, () => Click(_window.SaveQuick)));
        Assert.True(_window.Model!.File.IsChanged);
        Assert.Equal(external, File.ReadAllBytes(path));
        Assert.Null(_window.SaveConflict(Path.Combine(_folder, "Other.knxproj")));
        File.Delete(path);
        Assert.NotNull(_window.SaveConflict(path));
    });

    [Fact]
    public void Dashboard_finds_a_device_and_group_without_changing_the_project() => With(() =>
    {
        var model = Open();
        Assert.True(_window.TablePage.IsSelected);
        CaptureDemo(_frame, "project");
        Click(_window.SearchQuick);
        Settle();
        Assert.Equal(5, Search.Results.Items.Count);
        CaptureDemo(_frame, "search");
        Search.Query.Text = "SW2  channels";
        var hit = Assert.IsType<SearchHit>(Assert.Single(Search.Results.Items.Cast<object>()));
        Assert.Same(Second, hit.Target);
        Assert.Equal("1.1.2", hit.Address);
        Search.Query.Focus();
        Press(Enter);
        Settle();
        Assert.Same(Second, Assert.Single(_window.Selection));
        Assert.True(_window.TablePage.IsSelected);
        Click(_window.SearchQuick);
        Search.Query.Text = "0/0/1 kitchen";
        Search.Scope.SelectedIndex = 2;
        Assert.False(_window.CheckQuick.IsEnabled);
        Click(Search.VisitButton);
        Settle();
        Assert.Equal("Kitchen", Assert.IsType<GroupAddress>(Assert.Single(_window.Selection)).Name);
        Assert.False(model.File.IsChanged);
        Click(_window.SearchQuick);
        Search.Scope.SelectedIndex = 1;
        // A double click goes there too, also one on the letters. Once somebody has read a text, they are a thing of their own there.
        Search.Query.Text = "SW2";
        Settle();
        Assert.Contains("1.1.2", Text);
        ClickAt(Below(Search.Results).OfType<TextBlock>().First(t => t.Text == "1.1.2").PointToScreen(new Point(6, 6)), 2);
        Assert.Same(Second, Assert.Single(_window.Selection));
        Click(_window.SearchQuick);
        Search.Query.Text = "Renamed";
        Assert.Empty(Search.Results.Items);
        Second.Name = "Renamed";
        Settle();
        Assert.Single(Search.Results.Items);
        model.Project.UndoManager.Undo();
        Settle();
        Assert.Empty(Search.Results.Items);
        Assert.True(AnswerDiscard());
        // The panel goes with the project.
        Assert.Empty(_window.WorkPanels);

        bool AnswerDiscard()
        {
            var closed = false;
            Portable.Windows.HiddenHost.Answer = _ => 7;
            try { closed = _window.CloseProject(); }
            finally { Portable.Windows.HiddenHost.Answer = null; }
            return closed;
        }
    });

    [Fact]
    public void Dashboard_checks_duplicates_and_missing_addresses_in_a_project() => With(() =>
    {
        var model = Open();
        var second = Second;
        second.Element().SetAttributeValue("Address", "1");
        Assert.Equal(2, SearchHit.Index(model.Project).Count(r => r.State == "Duplicate address"));
        second.Element().Attribute("Address")!.Remove();
        Assert.Equal("No address", SearchHit.Index(model.Project).Single(r => r.Target == second).State);
        Settle();
        InWindow<DeviceReview>(() => Click(_window.CheckQuick), review =>
        {
            Assert.Equal(2, review.Rows.Length);
            Assert.Contains(review.Rows, row => row.Problem == "No address");
            Assert.False(review.Download.IsEnabled);
            Assert.False(review.Probe.IsEnabled);
            Assert.False(review.Compare.IsEnabled);
        });
    });

    [Fact]
    public void Dashboard_probes_devices_without_writing_or_starting_a_job() => WithBus((bus, _) =>
    {
        var wrong = new VirtualDevice(0x1102) { Mask = 0x0912 };
        bus.Devices.Add(wrong);
        Select("1.1  ");
        InWindow<DeviceReview>(() => Click(_window.CheckQuick), review =>
        {
            Assert.Equal(2, review.Rows.Length);
            Assert.False(review.Download.IsEnabled);
            Assert.True(review.Probe.IsEnabled);
            Click(review.Probe);
            Until(() => review.Rows[1].Result.StartsWith("Mask mismatch", StringComparison.Ordinal), 1000);
            Assert.True(review.Rows[0].Matched);
            Assert.Contains("0912", review.Report());
            Assert.False(review.Download.IsEnabled);
            CaptureDemo(review, "review");
            bus.Devices.Remove(wrong);
            Click(review.Probe);
            Until(() => review.Rows[1].Result == "No response", 1500);
            Assert.False(review.Download.IsEnabled);
            bus.Devices.Add(new VirtualDevice(0x1102));
            Click(review.Probe);
            Until(() => review.Download.IsEnabled, 1000);
            Assert.All(review.Rows, row => Assert.True(row.Matched));
            Second.Name = "Changed during review";
            Settle();
            Assert.False(review.Download.IsEnabled);
            Assert.Contains("changed", review.Summary.Text);
        });
        Assert.Empty(bus.Changes);
        Assert.Empty(_window.Jobs.Lines);
        Assert.All(bus.Devices, d => Assert.Equal(0, d.Restarts));
    });

    [Fact]
    public void Dashboard_disables_direct_download_in_search_and_invalidates_a_disconnected_review() => WithBus((bus, _) =>
    {
        Select("1.1.2");
        Click(_window.SearchQuick);
        Settle();
        Search.Query.Text = "1.1.1";
        Press('D', true);
        Settle();
        Assert.Empty(_window.Jobs.Lines);
        Assert.Empty(bus.All);
        InWindow<DeviceReview>(() => Click(_window.CheckQuick), review =>
        {
            Assert.Equal("1.1.1", Assert.Single(review.Rows).Address);
            Click(review.Probe);
            Until(() => review.Download.IsEnabled);
            _window.Bus.Close();
            Until(() => !review.Download.IsEnabled);
            Assert.False(review.Compare.IsEnabled);
            Assert.False(review.Probe.IsEnabled);
            Assert.Contains("changed", review.Summary.Text);
        });
        Assert.Empty(_window.Jobs.Lines);
    });

    [Fact]
    public void Dashboard_saves_a_protected_copy_and_preserves_unknown_files() => With(() =>
    {
        var path = Path.Combine(_folder, "Original.knxproj");
        var copy = Path.Combine(_folder, "Working.knxproj");
        using (var project = KnxProject.Open(SixSeven.Sdk.Tests.Sample.Zip()))
        {
            project.Archive.Write("Baggages/opaque.bin", [0, 3, 5, 255]);
            project.Password = "test-pass";
            project.Save(path);
        }
        var original = File.ReadAllBytes(path);
        InWindow<FormWindow>(() => Assert.True(_window.OpenCopy(path)), w => Answer(w, "test-pass"));
        Second.Name = "Edited";
        Settle();
        Portable.Windows.HiddenHost.Picker = ask => ask.Save ? [copy] : null;
        try { Click(_window.SaveQuick); Settle(); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Throws<PasswordException>(() => KnxProject.Open(copy));
        using var saved = KnxProject.Open(copy, "test-pass");
        Assert.Equal(new byte[] { 0, 3, 5, 255 }, saved.Archive.Read("Baggages/opaque.bin"));
        Assert.DoesNotContain("test-pass", File.ReadAllText(Path.Combine(_folder, "settings", "recent-projects.json")));
    });

    private string LargeFile()
    {
        var path = Path.Combine(_folder, "Large.knxproj");
        using (var project = KnxProject.Open(SixSeven.Sdk.Tests.Sample.Zip()))
        {
            var parent = project.Data.Descendants(project.Ns + "GroupRange").First(g => (string?)g.Attribute("Name") == "Switching");
            parent.SetAttributeValue("RangeEnd", "2047");
            var ns = project.Ns;
            for (int i = 4; i <= 2003; i++)
                parent.Add(new System.Xml.Linq.XElement(ns + "GroupAddress",
                    new System.Xml.Linq.XAttribute("Id", $"P-0001-0_GA-{i}"),
                    new System.Xml.Linq.XAttribute("Address", i),
                    new System.Xml.Linq.XAttribute("Name", $"Office circuit {i}"),
                    new System.Xml.Linq.XAttribute("Puid", i + 30)));
            project.Information.SetAttributeValue("LastUsedPuid", 2033);
            project.Save(path);
        }
        return path;
    }

    [Fact]
    public void Dashboard_opens_a_large_project_and_finds_an_unlinked_address() => With(() =>
    {
        var path = LargeFile();
        Assert.True(_window.OpenCopy(path));
        Settle();
        Click(_window.SearchQuick);
        Settle();
        Assert.Equal(2005, Search.Results.Items.Count);
        Search.Scope.SelectedIndex = 3;
        Search.Query.Text = "office 1998";
        var match = Assert.IsType<SearchHit>(Assert.Single(Search.Results.Items.Cast<object>()));
        Assert.Equal("No links", match.State);
        Click(Search.VisitButton);
        Settle();
        Assert.Equal("Office circuit 1998", Assert.IsType<GroupAddress>(Assert.Single(_window.Selection)).Name);
        Assert.False(_window.Model!.File.IsChanged);
    });

    [Fact]
    public void Dashboard_only_downloads_after_an_explicit_confirmation() => WithBus((bus, _) =>
    {
        var target = new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8);
        bus.Devices.Add(target);
        Select("1.1.2");
        void CheckAndRequest() => InWindow<DeviceReview>(() => Click(_window.CheckQuick), review =>
        {
            Assert.Equal("Full program", Assert.Single(review.Rows).Plan);
            Assert.False(review.Download.IsEnabled);
            Click(review.Probe);
            Until(() => review.Download.IsEnabled);
            Click(review.Download);
        });
        Assert.Contains("1.1.2 Two channels", Answer(false, CheckAndRequest));
        Assert.Empty(_window.Jobs.Lines);
        Assert.Empty(bus.Changes);
        Answer(true, CheckAndRequest);
        UntilOver(1);
        Assert.False(_window.Jobs.Lines[0].IsFailed, Jobs);
        Assert.True(Second.ApplicationProgramLoaded);
        Assert.Equal("0001", Convert.ToHexString(target.Loaded(1, 2)));
        // It is seen in the sidebar how it went, and nothing else is moved for that.
        Assert.True(_window.SidebarOperations.IsVisible);
        Assert.Empty(_window.WorkPanels);
        Assert.True(_window.TablePage.IsSelected);
    });

    [Fact]
    public void Dashboard_rejects_an_address_change_while_waiting_for_the_bus() => WithBus((bus, _) =>
    {
        bus.Devices[0].IsProgramming = false;
        var target = new VirtualDevice(0x1103).Empty(0, 0xFA, 5, 6, 7, 8);
        bus.Devices.Add(target);
        Select("1.1.2");
        Menu("Download", "Download _Individual Address");
        Menu("Download", "Download Applica_tion");
        Assert.Equal(2, _window.Jobs.Lines.Count);
        Assert.False(_window.Jobs.Lines[1].IsRunning);
        Workbench.SetAddress(Second, "1.1.3");
        _window.Jobs.Stop!(_window.Jobs.Lines[0]);
        UntilOver(2);
        Assert.Contains("address changed", _window.Jobs.Lines[1].State);
        Assert.Equal(0, target.Connections);
    });

    [Fact]
    public void Dashboard_searches_local_archives_in_memory()
    {
        var projects = Environment.GetEnvironmentVariable("SIXSEVEN_PROJECTS") is { Length: > 0 } dir
            ? Directory.GetFiles(dir, "*.knxproj") : [];
        Assert.SkipWhen(projects.Length == 0, "Set SIXSEVEN_PROJECTS to local, unprotected test archives.");
        With(() =>
        {
            foreach (var path in projects)
            {
                using var input = File.OpenRead(path);
                using var file = KnxProject.Open(input);
                _window.Show(new ProjectWorkspace(file));
                Settle();
                Click(_window.SearchQuick);
                Settle();
                var expected = _window.Model!.Project.Installations.Of<Installation>().Sum(i => i.AllDevices.Count + i.AllGroupAddresses.Count);
                Assert.Equal(expected, Search.Results.Items.Count);
                Assert.False(file.IsChanged);
                Assert.True(_window.CloseProject());
                Settle();
            }
        }, 240);
    }
}
