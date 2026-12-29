using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host.Tests;

// The button of the bus in the header: the interfaces that it lists, and the settings of the connections.
public sealed partial class WindowTests
{
    private static ContextMenu ListNow => Assert.Single(Roots().SelectMany(Below).OfType<ContextMenu>(), m => m.IsOpen);
    private static string WordOf(MenuItem i) => i.Header is TextBlock t ? t.Text : $"{i.Header}".Replace("_", "", StringComparison.Ordinal);

    /// <summary>The lines of the list that is open. Those that are on have a sign, and those that cannot be used are in brackets.</summary>
    private static string[] Offered => [.. ListNow.Items.Cast<FrameworkElement>().Select(i => i is not MenuItem m ? "-" : $"{(m.IsChecked ? "✓ " : "")}{(m.IsEnabled ? WordOf(m) : $"({WordOf(m)})")}")];

    private void ShowInterfaces() { Click(_window.BusQuick); Settle(300); }
    private static void TakeOffered(string line) { Click(ListNow.Items.OfType<MenuItem>().Single(i => WordOf(i) == line)); Settle(); }

    /// <summary>One that has answered.</summary>
    private static BusChoice Answers(string name, int port, bool isSecure = false) =>
        new(new(BusKind.Tunnel, name) { Host = "127.0.0.1", Port = port, IsTcp = isSecure }, name, $"127.0.0.1:{port}", "1.1.0", isSecure ? "Secure tunnels" : "Tunnels") { IsSecure = isSecure };

    private void Find(params BusChoice[] all) => _window.SearchInterfaces = (_, _) => Task.FromResult<IReadOnlyList<BusChoice>>(all);

    [Fact]
    public void The_button_of_the_bus_lists_the_interfaces() => WithBus((_, _) =>
    {
        Open();
        ShowInterfaces();
        Until(() => Offered.Contains("Lab"));
        Assert.Equal(["Lab", "-", "Listen only", "-", "Connection settings…"], Offered);
        CaptureMenu(ListNow, "connections-list");
        // It is a list to choose from, and takes nobody to the diagnostics.
        Assert.Empty(_window.WorkPanels);
        TakeOffered("Lab");
        Until(() => _window.BusQuick.Content is "Bus connected");
        Assert.True(_window.Bus.Info.IsOn);
        Assert.Empty(_window.WorkPanels);

        // Now it tells which one is used, and ends the connection.
        ShowInterfaces();
        Assert.Equal(["✓ Lab", "-", "Disconnect", "Listen only", "-", "Connection settings…"], Offered);
        TakeOffered("Disconnect");
        Until(() => _window.BusQuick.Content is "Bus offline");
        Assert.Equal(BusState.Off, _window.Bus.Info.State);

        // The one that is known is there at once, also when nothing answers any more.
        Find();
        ShowInterfaces();
        Assert.Equal(["Lab", "-", "Listen only", "-", "Connection settings…"], Offered);
        TakeOffered("Listen only");
        Assert.True(_window.Bus.Info.ListensOnly);
        ShowInterfaces();
        Assert.Contains("✓ Listen only", Offered);
        TakeOffered("Listen only");
        Assert.False(_window.Bus.Info.ListensOnly);
    }, isOpen: false);

    [Fact]
    public void The_interfaces_are_there_without_a_project_too() => WithBus((_, _) =>
    {
        ShowInterfaces();
        Until(() => Offered.Contains("Lab"));
        // The keyboard is in the list.
        for (var i = 0; i < 5 && !ListNow.Items.OfType<MenuItem>().First().IsKeyboardFocused; i++) Press(DownKey);
        Press(Enter);
        Until(() => _window.Bus.Info.IsOn);
    }, isOpen: false);

    [Fact]
    public void Another_interface_takes_the_place_of_the_one_before() => WithBus((bus, at) =>
    {
        using var other = new VirtualInterface(bus);
        Find(Answers("Lab", at.Port), Answers("Workshop", other.Port));
        ShowInterfaces();
        Until(() => Offered.Contains("Workshop"));
        // What is known stands before what has only answered.
        Assert.Equal(["✓ Lab", "-", "Workshop", "-", "Disconnect", "Listen only", "-", "Connection settings…"], Offered);
        TakeOffered("Workshop");
        Until(() => _window.Bus.Info is { IsOn: true, Way.Name: "Workshop" });
        // The first one was told, and can take somebody else.
        Until(() => at.IsClosed);
        ShowInterfaces();
        Assert.Equal(["✓ Workshop", "Lab", "-", "Disconnect", "Listen only", "-", "Connection settings…"], Offered);
        // The one that is used already is not connected anew.
        var was = _window.Bus.Link;
        TakeOffered("Workshop");
        Assert.Same(was, _window.Bus.Link);
    });

    [Fact]
    public void What_has_answered_is_listed_while_others_are_waited_for() => WithBus((_, at) =>
    {
        var over = new TaskCompletionSource<IReadOnlyList<BusChoice>>();
        Action<IReadOnlyList<BusChoice>>? tell = null;
        _window.SearchInterfaces = (soFar, _) => { tell = soFar; return over.Task; };
        ShowInterfaces();
        Assert.Equal(["(Searching for interfaces…)", "-", "Listen only", "-", "Connection settings…"], Offered);
        Until(() => tell != null);
        tell!([Answers("Lab", at.Port)]);
        Until(() => Offered.Contains("Lab"));
        Assert.Equal(["Lab", "(Searching for interfaces…)"], Offered.Take(2));
        over.SetResult([]);
        // It was somebody else's answer, or it has gone since.
        Until(() => Offered[0] == "(No interfaces found)");
        Assert.DoesNotContain("Lab", Offered);
    }, isOpen: false);

    [Fact]
    public void A_download_is_not_cut_off_without_a_question() => WithBus((bus, at) =>
    {
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        bus.Devices[0].IsProgramming = false;
        Select("1.1.2");
        Menu("Download", "Download _Individual Address");
        Until(() => Jobs.Contains("Press the programming button of device 1.1.2", StringComparison.Ordinal));
        ShowInterfaces();
        Assert.Contains("is not finished. If it is canceled", Answer(false, () => TakeOffered("Disconnect")));
        Assert.True(_window.Bus.Info.IsOn);
        Assert.Contains("is not finished. If it is canceled", Answer(false, () => Menu("Bus", "Dis_connect")));
        Assert.True(_window.Bus.Info.IsOn);
        // Somebody else in a session may be at work too.
        ShowInterfaces();
        Answer(true, () => TakeOffered("Disconnect"));
        Until(() => _window.Bus.Info.State == BusState.Off);
        Assert.EndsWith("Stopped", Jobs);
    });

    [Fact]
    public void Who_may_only_look_does_not_choose_the_interface() => InSession((_, other) =>
    {
        Find();
        Arrive(other, () => other.People.Any(p => p.Name == "Anna"));
        other.Allow(other.People.Single(p => p.Name == "Anna"), Right.Look);
        Until(() => _window.Session!.ForbiddenOnBus(BusDeed.Connect) != null);
        ShowInterfaces();
        Assert.Equal(["(No interfaces found)", "-", "(Listen only)", "-", "(Connection settings…)"], Offered);
        Assert.Equal("Read-only access to this session: only listening to the bus is possible.", ListNow.Items.OfType<MenuItem>().Last().ToolTip);
    });

    // ------------------------------------------------------------ the settings

    [Fact]
    public void Connections_are_set_up_under_names() => WithBus((_, at) =>
    {
        Find();
        ShowInterfaces();
        InWindow<ConnectWindow>(() => TakeOffered("Connection settings…"), w =>
        {
            Assert.Equal("Connections", w.Title);
            Click(w.NewButton);
            Click(w.SaveButton);
            Assert.Equal("Enter the address of the interface.", w.Error.Text);
            (w.Called.Text, w.Host.Text) = ("Workshop", $"127.0.0.1:{at.Port}");
            // It can be tried before anybody relies on it.
            Click(w.TestButton);
            Until(() => w.State.Text == "Workshop responds, individual address 1.1.250");
            Click(w.SaveButton);
            Settle();
            Assert.Equal("Workshop", ((BusChoice)w.Found.SelectedItem).Name);
            // Nothing else has this name.
            Click(w.NewButton);
            (w.Called.Text, w.Host.Text) = ("workshop", "10.0.0.7");
            Click(w.SaveButton);
            Assert.Equal("The name Workshop is already in use.", w.Error.Text);
            w.Called.Text = "Office";
            Click(w.SaveButton);
            CaptureDemo(w, "connections");
        });
        Assert.False(_window.Bus.Info.IsOn);

        ShowInterfaces();
        Assert.Equal(["Office", "Workshop"], Offered.Take(2));
        TakeOffered("Workshop");
        Until(() => Text.Contains("Workshop as 1.1.250", StringComparison.Ordinal));
        Assert.True(_window.Bus.Info.IsOn);

        // It gets another name, and stays the same one. The other one goes.
        InWindow<ConnectWindow>(() => { ShowInterfaces(); TakeOffered("Connection settings…"); }, w =>
        {
            Assert.Equal(["Workshop", "Office"], w.Found.Items.Cast<BusChoice>().Select(c => c.Name));
            Assert.Equal(("Workshop", $"127.0.0.1:{at.Port}"), (w.Called.Text, w.Host.Text));
            w.Called.Text = "Workshop, first floor";
            Click(w.SaveButton);
            w.Found.SelectedIndex = 1;
            Settle();
            Assert.Equal(("Office", "10.0.0.7"), (w.Called.Text, w.Host.Text));
            // Nothing brings its settings back.
            Assert.Equal("The connection Office, its settings and its password will be deleted.", Assert.Single(Answer(_ => false, () => Click(w.RemoveButton))));
            Assert.Equal(2, w.Found.Items.Count);
            Answer(_ => true, () => Click(w.RemoveButton));
            Settle();
            Assert.Equal(["Workshop, first floor"], w.Found.Items.Cast<BusChoice>().Select(c => c.Name));
        });
        ShowInterfaces();
        Assert.Equal(["✓ Workshop, first floor", "-"], Offered.Take(2));
    }, isOpen: false);

    /// <summary>The window is open for an interface that needs its password. When that is saved there, it does not stay in the list as it was before.</summary>
    [Fact]
    public void An_interface_that_is_saved_stands_in_the_list_once() => WithBus((_, _) =>
    {
        Find(Answers("Vault", 1, true));
        // First it has only answered. Then it is set up, and gets another name.
        foreach (var name in new[] { "Vault", "Safe" })
        {
            ShowInterfaces();
            Until(() => Offered.Contains("Vault"));
            InWindow<ConnectWindow>(() => TakeOffered("Vault"), w =>
            {
                w.Called.Text = name;
                Click(w.SaveButton);
                Settle();
                Assert.Equal([name], w.Found.Items.Cast<BusChoice>().Select(c => c.Name));
            });
        }
    }, isOpen: false);

    /// <summary>The window is open for an interface that does not answer just now. What is done with another connection there does not take it out of the list.</summary>
    [Fact]
    public void What_the_window_is_open_for_stays_in_the_list() => WithBus((_, _) =>
    {
        Find(Answers("Vault", 1, true));
        ShowInterfaces();
        Until(() => Offered.Contains("Vault"));
        Find();
        InWindow<ConnectWindow>(() => TakeOffered("Vault"), w =>
        {
            string[] Names() => [.. w.Found.Items.Cast<BusChoice>().Select(c => c.Name)];
            Until(() => !_window.Interfaces.IsSearching);
            Click(w.NewButton);
            (w.Called.Text, w.Host.Text) = ("Office", "10.0.0.7");
            Click(w.SaveButton);
            Assert.Equal(["Vault", "Office"], Names());
            Answer(true, () => Click(w.RemoveButton));
            Assert.Equal(["Vault"], Names());
        });
    }, isOpen: false);

    [Fact]
    public void What_is_wrong_with_a_connection_is_told_in_its_window() => WithBus((_, _) =>
    {
        InWindow<ConnectWindow>(() => Menu("Bus", "_Connect…"), w =>
        {
            Until(() => w.Found.Items.Count == 1);
            Click(w.NewButton);
            // Nobody listens there.
            w.Host.Text = "127.0.0.1:1";
            w.Kind.SelectedIndex = 1;
            // On some systems the answer is there at once, so the button may be free again right after the click.
            var states = new List<bool>();
            w.TestButton.IsEnabledChanged += (_, _) => states.Add(w.TestButton.IsEnabled);
            Click(w.TestButton);
            Until(() => states.Count == 2, 1000);
            Assert.Equal([false, true], states);
            Assert.Contains("127.0.0.1:1", w.Error.Text);
            w.User.Text = "200";
            Click(w.Ok);
            Assert.Equal("The tunnel user must be between 1 and 127.", w.Error.Text);
            // What another one needs is not asked for.
            w.Kind.SelectedIndex = 2;
            Settle();
            Assert.Equal((false, false, true), (w.User.IsEnabled, w.Password.IsEnabled, w.Backbone.IsEnabled));
            Click(w.Ok);
            Assert.Equal("127.0.0.1 is not a multicast address, e.g. 224.0.23.12.", w.Error.Text);
            // The usual group stands there by itself.
            Click(w.NewButton);
            w.Kind.SelectedIndex = 2;
            Assert.Equal("224.0.23.12", w.Host.Text);
            w.Kind.SelectedIndex = 0;
            Assert.Equal("", w.Host.Text);
        });
        Assert.False(_window.Bus.Info.IsOn);
    }, isOpen: false);

    [Fact]
    public void A_password_is_typed_only_once() => WithBus((bus, _) =>
    {
        using var safe = new VirtualInterface(bus, "secret");
        Find(Answers("Vault", safe.TcpPort, true));
        ShowInterfaces();
        Until(() => Offered.Contains("Vault"));
        // Whoever does not want it to be remembered types it each time.
        void Type(bool isKept, bool was) => InWindow<ConnectWindow>(() => TakeOffered("Vault"), w =>
        {
            Assert.Same(w.Password, Keyboard.FocusedElement);
            Assert.Equal((was, "Remember the password on th_is computer, in the memory of the test"), (w.Keep.IsChecked, w.Keep.Content));
            w.Password.Password = "secret";
            if (isKept != was) Click(w.Keep);
            Press(Enter);
        });
        void End()
        {
            Until(() => _window.Bus.Info.IsOn);
            // Neither the file gets it nor the others in a session.
            Assert.DoesNotContain("secret", File.ReadAllText(_window.WaysFile));
            Assert.Null(_window.Bus.Info.Way!.Password);
            _window.Bus.Close();
            Settle();
        }
        Type(false, true);
        End();
        Assert.Empty(_vault.Kept);
        ShowInterfaces();
        Type(true, false);
        End();
        Assert.Contains("secret", Assert.Single(_vault.Kept).Value);
        ShowInterfaces();
        TakeOffered("Vault");
        End();

        // Without the password it is asked for again.
        _vault.IsLocked = true;
        ShowInterfaces();
        InWindow<ConnectWindow>(() => TakeOffered("Vault"), w => Assert.Same(w.Password, Keyboard.FocusedElement));
        _vault.IsLocked = false;
        // Whoever removes the connection removes its password too.
        InWindow<ConnectWindow>(() => { ShowInterfaces(); TakeOffered("Connection settings…"); }, w =>
        {
            Assert.Equal("secret", w.Password.Password);
            Click(w.RemoveButton);
            Settle();
            // It answers all the same.
            Assert.Equal("Vault", Assert.Single(w.Found.Items.Cast<BusChoice>()).Name);
        });
        Assert.Empty(_vault.Kept);
        ShowInterfaces();
        InWindow<ConnectWindow>(() => TakeOffered("Vault"), w => Assert.Equal("", w.Password.Password));
    }, isOpen: false);

    /// <summary>A password may begin or end with a blank. Without that it is another one, and the interface refuses it.</summary>
    [Fact]
    public void A_password_keeps_its_blanks() => WithBus((bus, _) =>
    {
        using var safe = new VirtualInterface(bus, " secret ");
        Find(Answers("Vault", safe.TcpPort, true));
        ShowInterfaces();
        Until(() => Offered.Contains("Vault"));
        InWindow<ConnectWindow>(() => TakeOffered("Vault"), w =>
        {
            w.Password.Password = " secret ";
            Click(w.TestButton);
            Until(() => w.TestButton.IsEnabled, 1000);
            Assert.Equal(("Vault responds, individual address 1.1.250", ""), (w.State.Text, w.Error.Text));
            w.Code.Password = " code ";
            Click(w.SaveButton);
        });
        var kept = _window.Interfaces.Known.Whole(Assert.Single(_window.Interfaces.Known.All));
        Assert.Equal((" secret ", " code "), (kept.Password, kept.Code));

        // A key has none. They come along when it is pasted.
        var key = Convert.ToBase64String(new byte[16]);
        InWindow<ConnectWindow>(() => Menu("Bus", "_Connect…"), w =>
        {
            Click(w.NewButton);
            w.Kind.SelectedIndex = 2;
            (w.Called.Text, w.Backbone.Password) = ("Routers", $" {key} ");
            Click(w.SaveButton);
        });
        Assert.Equal(key, _window.Interfaces.Known.Whole(_window.Interfaces.Known.All.Single(c => c.Name == "Routers")).BackboneKey);
    }, isOpen: false);

    [Fact]
    public void What_is_set_up_stays_and_of_the_others_the_last_five()
    {
        var all = new Connections(Path.Combine(_folder, "ways.json"), _vault);
        string[] Names() => [.. all.All.Select(w => w.Name)];
        var home = all.Keep(ConnectWindow.WayTo("10.0.0.1") with { Name = "Home", User = 3 }, null, false);
        for (var i = 2; i < 9; i++) all.Use(ConnectWindow.WayTo($"10.0.0.{i}"));
        Assert.Equal(["10.0.0.8", "10.0.0.7", "10.0.0.6", "10.0.0.5", "10.0.0.4", "Home"], Names());
        // Whoever types the address means the one that is set up for it.
        all.Use(all.Meant(ConnectWindow.WayTo("10.0.0.1")));
        Assert.Equal(["Home", "10.0.0.8"], Names().Take(2));
        Assert.Equal(3, all.All[0].User);
        // There can be several for one interface, each for a tunnel of its own.
        all.Keep(home with { Name = "Home, second tunnel", User = 4 }, null, false);
        all.Use(all.All.Single(w => w.Name == "Home"));
        Assert.Equal(["Home", "Home, second tunnel", "10.0.0.8"], Names().Take(3));
        // What is set up takes the place of what was only used.
        all.Keep(ConnectWindow.WayTo("10.0.0.8") with { Name = "Office" }, all.All[2], false);
        Assert.Equal(["Home", "Home, second tunnel", "Office", "10.0.0.7"], Names().Take(4));
        Assert.Equal("The name Office is already in use.", Assert.Throws<ValueException>(() => all.Keep(home with { Name = "OFFICE" }, home, false)).Message);
        // It has a new name, and is still the same one.
        all.Keep(home with { Name = "Home, first tunnel" }, home, false);
        Assert.Equal(["Home, first tunnel", "Home, second tunnel", "Office", "10.0.0.7"], Names().Take(4));
        // A password goes with the connection that it belongs to, also when that is only pushed out by others.
        all.Use(all.Hide(ConnectWindow.WayTo("10.0.0.9") with { Password = "secret" }, true));
        Assert.Equal("secret", all.Whole(all.All[0]).Password);
        for (var i = 10; i < 15; i++) { Assert.Single(_vault.Kept); all.Use(ConnectWindow.WayTo($"10.0.0.{i}")); }
        Assert.Empty(_vault.Kept);
        Assert.Equal(3, all.All.Count(w => w.IsKept));
        // When the system does not give it for a moment, nobody can see it, and nobody has said that it should go.
        var safe = all.Keep(ConnectWindow.WayTo("10.0.0.20") with { Name = "Vault", Password = "secret" }, null, true).WithoutSecrets();
        _vault.IsLocked = true;
        Assert.Null(all.Whole(safe).Password);
        safe = all.Keep(safe with { Name = "Safe" }, safe, true);
        _vault.IsLocked = false;
        Assert.Equal("secret", all.Whole(all.All.Single(w => w.Name == "Safe")).Password);
        all.Keep(safe, safe, true);
        Assert.Empty(_vault.Kept);
    }

    /// <summary>Where it is plugged in is no name of it.</summary>
    [Fact]
    public async Task A_usb_interface_is_the_same_one_at_another_port()
    {
        BusChoice At(string port, string name = "Interface of the workshop") => BusChoice.Of(new UsbInterface(port, name, 0x0E77, 0x0104));
        var known = new Connections(Path.Combine(_folder, "ways.json"), _vault);
        BusChoice[] plugged = [At("left")];
        var all = new Interfaces(known, () => (_, _) => Task.FromResult<IReadOnlyList<BusChoice>>(plugged));
        await all.Search();
        known.Use(Assert.Single(all.Others).Way);
        Assert.Equal("Interface of the workshop", Assert.Single(all.Before).Name);
        Assert.Empty(all.Others);

        plugged = [At("right")];
        await all.Search();
        Assert.Equal("right", Assert.Single(all.All).Way.Path);
        known.Use(all.All[0].Way);
        Assert.Equal("right", Assert.Single(known.All).Path);

        // Also when it has a name from the user.
        known.Keep(known.All[0] with { Name = "My interface" }, known.All[0], false);
        plugged = [At("left"), At("behind", "Another one")];
        await all.Search();
        Assert.Equal([("My interface", "left"), ("Another one", "behind")], all.All.Select(c => (c.Name, c.Way.Path)));
        // Two of a kind are two.
        plugged = [At("left"), At("right")];
        await all.Search();
        Assert.Equal([("My interface", "right"), ("Interface of the workshop", "left")], all.All.Select(c => (c.Name, c.Way.Path)));
    }
}
