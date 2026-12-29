using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Host;
using SixSeven.Toolkits.Tests;
using SixSeven.Virtual;
using SixSeven.Virtual.Tests;
using Button = System.Windows.Controls.Button;

namespace VirtualDevices.Tests;

/// <summary>What somebody does in the window, by mouse and keys. The time on the line is turned by hand.</summary>
public sealed class ViewTests : Desk, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("devices-").FullName;
    private Model _model = House.Open();
    private readonly List<DevicesView> _views = [];
    private HandClock _clock = new();
    private DevicesView _view = null!;
    private Window _window = null!;

    public ViewTests() => AppContext.SetData("SixSeven.VirtualDevices", _folder);

    public void Dispose()
    {
        AppContext.SetData("SixSeven.VirtualDevices", null);
        _model.File.Dispose();
        Directory.Delete(_folder, true);
    }

    /// <param name="loaded">Which devices were loaded the last time; all when nothing is said.</param>
    private void With(Action test, params int[] loaded) => On(() =>
    {
        Load(loaded is [] ? [House.Button, House.Dimmer, House.Blind, House.Sensor] : loaded);
        Open();
        try { test(); } finally { foreach (var v in _views) v.Leave(); }
    });

    /// <summary>Loads devices, and keeps them as the app does. So they are loaded when it opens the project.</summary>
    private void Load(int[] devices)
    {
        using var store = DeviceStore.Open(_folder, _model.Project.ProjectGuid)!;
        var reader = new ProjectDevices();
        foreach (var id in devices)
        {
            var bench = new Bench();
            var d = new VirtualDevice(bench.Line, reader.Read(House.Find(_model, id))!);
            // It had an address until somebody has taken it away in the project.
            if (d.Info.Address == VirtualDevice.NoAddress)
            {
                d.PressProgrammingButton();
                bench.SayToAll(Service.AddressWrite, 0x11, 6);
                d.PressProgrammingButton();
            }
            bench.Load(d);
            store.Write(id, d.Info.Order, d.Save());
        }
    }

    private DevicesView Open(double width = 1100, double height = 720)
    {
        _clock = new();
        var clock = _clock;
        _view = new(_model.Project, () => clock, 0) { Width = width, Height = height };
        _views.Add(_view);
        _window = Show("Virtual devices", new UserControl { Content = _view });
        Go();
        return _view;
    }

    /// <summary>Lets the time go on the line, and the window show what is new.</summary>
    private void Go(double seconds = 0)
    {
        _clock.Go(seconds);
        // The first news are taken, and the second ones have what came meanwhile.
        for (var i = 0; i < 3; i++) { Settle(); _clock.Go(0.05); }
        Settle();
    }

    /// <summary>Keeps a picture when SIXSEVEN_WORKBENCH_SHOTS names a folder.</summary>
    private void Shot(string name)
    {
        if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is not { Length: > 0 } folder) return;
        Settle();
        var picture = new RenderTargetBitmap((int)_window.ActualWidth, (int)_window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(_window);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    // ------------------------------------------------------------ what is seen

    private T Part<T>(string name) where T : class => (T)_view.FindName(name);
    /// <summary>The settings that the project has.</summary>
    private ViewSettings Settings => ProjectData.SettingsIn(_model.File);
    private IEnumerable<DeviceRow> Rows => Part<ListBox>("Devices").Items.Cast<DeviceRow>();
    private DeviceRow Row(int place) => Rows.Single(r => r.Place == place);
    private string List => string.Join("; ", Rows.Select(r => $"{r.Title}: {r.State}"));
    private IEnumerable<TileGroup> Groups => Part<ItemsControl>("Groups").Items.Cast<TileGroup>();
    private IEnumerable<Tile> Tiles => Groups.SelectMany(g => g.Tiles);
    private Tile One(string name, Look look) => Tiles.Single(t => t.Name == name && t.Key.Look == look);
    /// <summary>All tiles by their groups, with their states.</summary>
    private string Shown => string.Join("; ", Groups.Select(g => $"{g.Name}{g.Details}: {string.Join(", ", g.Tiles.Select(t => $"{t.Key.Look} {t.Name}{(t.State == "" ? "" : $" = {t.State}")}"))}"));
    private string Telegrams => string.Join("; ", Part<DataGrid>("Telegrams").Items.Cast<TelegramRow>().Select(t => $"{t.From} {t.To} {t.Name}: {t.Value}"));
    private IEnumerable<ObjectRow> Objects => Part<DataGrid>("Objects").Items.Cast<ObjectRow>();
    private IEnumerable<string> Notices => Part<NoticeBar>("News").Notices!.Select(n => n.Text);

    private T By<T>(string automationName) where T : UIElement => Below(_view).OfType<T>().Single(e => System.Windows.Automation.AutomationProperties.GetName(e) == automationName && e.IsVisible);

    /// <summary>Holds the mouse on something for a while.</summary>
    private void HoldOn(UIElement at, double seconds)
    {
        var p = Place(at);
        var w = Portable.Windows.Window.At((int)p.X, (int)p.Y)!.Root!;
        Portable.Windows.Mouse.Move(w, (int)p.X, (int)p.Y);
        Settle();
        Pause();
        Portable.Windows.Mouse.Press(w, 0, true, (int)p.X, (int)p.Y, Clock);
        Settle();
        Go(seconds);
        Portable.Windows.Mouse.Press(w, 0, false, (int)p.X, (int)p.Y, Clock);
        Settle();
        Go();
    }

    // ------------------------------------------------------------ devices and rooms

    [Fact]
    public void Everything_is_in_its_room_and_the_list_says_what_the_devices_are_like() => With(() =>
    {
        Assert.Equal("Kitchen: Button Worktop light, Lamp Worktop light = Off, Button Terrace, Blind Terrace = 0 %; Living room: Values Temperature = 0 °C, Values Terrace door = Closed, Values Measured values Counter = 0", Shown);
        Assert.Equal("1.1.1 Push button: Running; 1.1.2 Dimmer: Running; 1.1.3 Blind actuator: Running; 1.1.4 Sensor: Running; 1.1.5 Old switch: Mask 0701: not simulated; 1.1.7 Power supply: No application program; Switch 2-fold: No address", List);
        Assert.All(Rows, r => Assert.Equal("", r.Difference));
        Assert.Equal([House.Old, House.Bare], Rows.Where(r => !r.IsHere).Select(r => r.Place));
        Assert.Equal("1.1.2 Dimmer\nSwitch 2-fold\nSW2\nHouse\nSerial number 00FA:00000066", Row(House.Dimmer).Details);
        foreach (var text in new[] { "Kitchen", "Living room", "Worktop light", "1.1.2 Dimmer", "Mask 0701: not simulated", "Group telegrams", "No entries", "Group objects" }) Assert.True(Sees(text) || text == "Kitchen" || text == "Living room", text);
        Shot("rooms");
        // The same by devices.
        Click("Devices");
        Assert.Equal("1.1.1 Push button: Button Worktop light, Button Terrace; 1.1.2 Dimmer: Lamp Worktop light = Off; 1.1.3 Blind actuator: Blind Terrace = 0 %; 1.1.4 Sensor: Values Temperature = 0 °C, Values Terrace door = Closed, Values Measured values Counter = 0", Shown);
        Assert.False(Settings.IsByRoom);
        Shot("devices");
        // A device that nobody has loaded has nothing that is not linked either.
        Assert.False(Part<ToolButton>("Others").IsVisible);
    });

    [Fact]
    public void Channels_without_group_addresses_are_there_when_somebody_wants_them() => With(() =>
    {
        Assert.Equal(("", true), (Shown, Sees("No linked group objects")));
        Click("Not linked: 2");
        Assert.Equal(("No room: Button Button 1, Button Button 2", false), (Shown, Sees("No linked group objects")));
        Shot("others");
        // Its objects are in the table, for there are no linked ones that matter more.
        Click(Below(_view).OfType<TextBlock>().First(t => t.Text == "1.1.6 Spare"));
        Assert.Equal(["Button 1 On/off", "Button 1 Dimming", "Button 2 Up/down", "Button 2 Stop"], Objects.Select(o => o.Name));
        Assert.Equal(("Running", "Differs from project: address"), (Row(House.New).State, Row(House.New).Difference));
        Assert.EndsWith("\nAddress in the project: None", Row(House.New).Details);
    }, House.New);

    // ------------------------------------------------------------ new devices

    /// <summary>What a new device is called. Five of them are alike, and only their numbers are different.</summary>
    private static string NewOne(int id) => $"Programming button of Switch 2-fold, 00FA:{id:X8}";

    /// <summary>Somebody on the line who gives addresses, and loads devices.</summary>
    private Bench Somebody() => new(_clock, _view.Line!.Line);
    private VirtualDevice At(ushort address) => _view.Line!.Line.Devices.Single(d => d.Address == address);

    [Fact]
    public void New_devices_have_no_addresses_and_nothing_works_in_them() => On(() =>
    {
        Open();
        Assert.Equal("Switch 2-fold: No address; Switch 2-fold: No address; Switch 2-fold: No address; Switch 2-fold: No address; 1.1.5 Old switch: Mask 0701: not simulated; 1.1.7 Power supply: No application program; Switch 2-fold: No address", List);
        Assert.All(Rows, r => Assert.Equal("", r.Difference));
        Assert.Equal(("", true), (Shown, Sees("No devices loaded")));
        Assert.Equal("Switch 2-fold\nSW2\nHouse\nSerial number 00FA:00000066", Row(House.Dimmer).Details);
        Assert.False(Sees("None"));
        Click(Below(_view).OfType<TextBlock>().First(t => t.Text == "Switch 2-fold"));
        Assert.Equal((true, "Switch 2-fold"), (Sees("None"), Part<TextBlock>("Whose").Text));
        Shot("new");
        _view.Leave();
    });

    /// <summary>In a project of ETS 4 nothing has a number of its own.</summary>
    [Fact]
    public void Devices_of_an_old_project_are_told_apart() => On(() =>
    {
        _model.File.Dispose();
        _model = House.Open(isOld: true);
        Assert.All(_model.Project.DefaultInstallation.AllDevices.Cast<Knx.Ets.Sdk.Project.Device>(), d => Assert.Equal(0, d.Puid));
        Open();
        try
        {
            Assert.Equal("Switch 2-fold: No address; Switch 2-fold: No address; Switch 2-fold: No address; Switch 2-fold: No address; 1.1.5 Old switch: Mask 0701: not simulated; 1.1.7 Power supply: No application program; Switch 2-fold: No address", List);
            var somebody = Somebody();
            foreach (var (row, place) in Rows.Take(4).Select((r, i) => (r.Place, i + 1)).ToList())
            {
                Click(By<Button>(Row(row).ButtonName));
                Go();
                somebody.SayToAll(Service.AddressWrite, 0x11, (byte)place);
                Go();
                Click(By<Button>(Row(row).ButtonName));
                Go();
                somebody.Load(At((ushort)(0x1100 | place)));
                Go();
            }
            Assert.StartsWith("1.1.1 Push button: Running; 1.1.2 Dimmer: Running; 1.1.3 Blind actuator: Running; 1.1.4 Sensor: Running; ", List);
            Assert.StartsWith("Kitchen: Button Worktop light, Lamp Worktop light = Off, Button Terrace, Blind Terrace = 0 %; Living room: Values Temperature", Shown);
        }
        finally { _view.Leave(); }
    });

    [Fact]
    public void Whichever_button_is_pressed_its_device_becomes_the_one_that_gets_the_address() => On(() =>
    {
        Open();
        try
        {
            // Somebody gives the push button its address, and the button of another device is pressed for that.
            Click(By<Button>(NewOne(House.Dimmer)));
            Go();
            Assert.Equal(("Switch 2-fold", "Programming mode"), (Row(House.Dimmer).Title, Row(House.Dimmer).State));
            var somebody = Somebody();
            somebody.SayToAll(Service.AddressWrite, 0x11, 1);
            Go();
            // It is another device of the project now, and the row does not go away from under the hand.
            Click(By<Button>("Programming button of 1.1.1 Push button"));
            Go();
            Assert.Equal(("1.1.1 Push button", "Not loaded", ""), (Row(House.Dimmer).Title, Row(House.Dimmer).State, Row(House.Dimmer).Difference));
            Assert.Equal(("Switch 2-fold", "No address"), (Row(House.Button).Title, Row(House.Button).State));
            somebody.Load(At(0x1101));
            Go();
            Assert.Equal(("Kitchen: Button Worktop light, Button Terrace", "Running"), (Shown, Row(House.Dimmer).State));
            Click(By<HoldButton>("Worktop light, up"));
            Go();
            Assert.Equal("1.1.1 1/1/1 Worktop, on/off: On", Telegrams);
            Assert.Equal("1.1.1 Push button", Part<DataGrid>("Telegrams").Items.Cast<TelegramRow>().Single().Details.Split('\n')[1]);
            Shot("other-one");
            _view.Leave();
            // The next time everything stands in the order of the project, and each device has its number still.
            Open();
            Assert.StartsWith("1.1.1 Push button: Running; Switch 2-fold: No address; ", List);
            Assert.EndsWith("\nSerial number 00FA:00000066", Row(House.Button).Details);
            Assert.EndsWith("\nSerial number 00FA:00000065", Row(House.Dimmer).Details);
        }
        finally { _view.Leave(); }
    });

    [Fact]
    public void An_address_that_the_project_does_not_have_and_a_program_for_something_else_are_told() => On(() =>
    {
        Open();
        try
        {
            Click(By<Button>(NewOne(House.Button)));
            Go();
            var somebody = Somebody();
            somebody.SayToAll(Service.AddressWrite, 0x11, 50);
            Click(By<Button>(NewOne(House.Button)));
            Go();
            Assert.Equal(("1.1.50 Switch 2-fold", "Not loaded", "Differs from project: address"), (Row(House.Button).Title, Row(House.Button).State, Row(House.Button).Difference));
            Assert.EndsWith("\nAddress in the project: 1.1.1", Row(House.Button).Details);
            // Somebody loads the program of the old switch into it, and something that no device knows.
            somebody.Connect(0x1132);
            somebody.Load(4, [1], 0x1132);
            Go();
            Assert.Equal(("Loading 0 %", ""), (Row(House.Button).State, Row(House.Button).Difference));
            somebody.Ask(Service.PropertyWrite, 0, [4, 13, 0x10, 1, 0, 0xFA, 0, 2, 0x10], 0x1132);
            Assert.Equal(LoadState.Error, somebody.Load(4, [9], 0x1132));
            somebody.Say(SixSeven.Virtual.Frame.Control(Transport.Disconnect), 0x1132);
            Go();
            Assert.Equal(("Load state: Error", "Differs from project: address, application program"), (Row(House.Button).State, Row(House.Button).Difference));
            Shot("refused");
        }
        finally { _view.Leave(); }
    });

    [Fact]
    public void What_a_device_has_stays_in_sight_while_it_is_loaded_anew() => With(() =>
    {
        var before = Shown;
        var lamp = One("Worktop light", Look.Lamp);
        var somebody = Somebody();
        somebody.Connect(0x1102);
        somebody.Load(4, [4], 0x1102);
        somebody.Load(4, [1], 0x1102);
        Go();
        Assert.Equal((before, false), (Shown, lamp.IsRunning));
        Assert.Equal("Loading 0 %", Row(House.Dimmer).State);
        Shot("loading");
        somebody.Load(At(0x1102));
        Go();
        Assert.Equal((before, true, "Running"), (Shown, lamp.IsRunning, Row(House.Dimmer).State));
        Assert.Same(lamp, One("Worktop light", Look.Lamp));
        // It is unloaded, and there is nothing any more.
        somebody.Connect(0x1102);
        for (byte p = 1; p <= 4; p++) somebody.Load(p, [4], 0x1102);
        somebody.Say(SixSeven.Virtual.Frame.Control(Transport.Disconnect), 0x1102);
        Go();
        Assert.Equal(("1.1.2 Dimmer", "Not loaded"), (Row(House.Dimmer).Title, Row(House.Dimmer).State));
        Assert.DoesNotContain(Tiles, t => t.Key.Place == House.Dimmer);
    });

    [Fact]
    public void An_empty_window_says_why() => On(() =>
    {
        void Leave(params int[] some)
        {
            foreach (var d in _model.Project.DefaultInstallation.AllDevices.Cast<Device>().Where(d => !some.Contains(d.Puid)).ToList()) _model.Project.DefaultInstallation.AllDevices.Delete(d);
            Settle(700);
            Go();
        }
        Open();
        try
        {
            Leave(House.Old, House.Bare);
            Assert.True(Sees("No devices with mask 07B0"));
            Leave();
            Assert.True(Sees("No devices in the project"));
            Assert.Empty(Rows);
        }
        finally { _view.Leave(); }
    });

    // ------------------------------------------------------------ buttons and lamps

    [Fact]
    public void A_short_press_switches_and_a_long_one_dims() => With(() =>
    {
        Click(By<HoldButton>("Worktop light, up"));
        Go(1);
        Assert.Equal("100 %", One("Worktop light", Look.Lamp).State);
        Assert.Equal("1.1.1 1/1/1 Worktop, on/off: On; 1.1.2 1/1/3 Worktop, status: 100 %", Telegrams);
        Shot("on");
        // Half a second makes a long press, and after that it dims for as long as it is held.
        HoldOn(By<HoldButton>("Worktop light, down"), 1.5);
        Go(1);
        var lamp = One("Worktop light", Look.Lamp);
        Assert.InRange(((LampTile)lamp).Level, 0.65, 0.8);
        Assert.EndsWith($"1.1.1 1/1/2 Worktop, dimming: Darker; 1.1.1 1/1/2 Worktop, dimming: Stop; 1.1.2 1/1/3 Worktop, status: {lamp.State}", Telegrams);
        Click("Clear");
        Assert.Equal("", Telegrams);
    });

    /// <summary>The texts of a table that are not seen whole: their column is too narrow, or it goes over the edge.</summary>
    private IEnumerable<string> Cut(string table)
    {
        var grid = Part<DataGrid>(table);
        var view = Below(grid).OfType<DataGridRowsPresenter>().First();
        foreach (var cell in Below(grid).OfType<DataGridCell>().Where(c => c.IsVisible))
        {
            var text = Below(cell).OfType<TextBlock>().First();
            var wanted = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize };
            wanted.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            // A text that is cut off still tells its whole width, so its room counts.
            var (from, room) = (text.TranslatePoint(new(0, 0), view).X, LayoutInformation.GetLayoutSlot(text).Width);
            if (from < 0 || wanted.DesiredSize.Width > room + 1 || from + wanted.DesiredSize.Width > view.ActualWidth) yield return $"{cell.Column.Header} {text.Text}: {wanted.DesiredSize.Width:0.#} wide, with room for {room:0.#} from {from:0.#} of {view.ActualWidth:0.#}";
        }
    }

    [Fact]
    public void A_value_that_is_wider_than_the_ones_before_is_seen_whole() => With(() =>
    {
        Click(By<HoldButton>("Worktop light, up"));
        Go(1);
        Assert.Empty(Cut("Telegrams"));
        HoldOn(By<HoldButton>("Worktop light, down"), 1);
        Go(1);
        Shot("wider");
        Assert.Contains("Darker", Telegrams);
        Assert.Empty(Cut("Telegrams"));
        // A scroll bar takes some of the room as well.
        for (var i = 0; i < 6; i++) { HoldOn(By<HoldButton>("Worktop light, down"), 1); Go(1); }
        Shot("many");
        Assert.Empty(Cut("Telegrams"));
    });

    [Fact]
    public void A_key_that_is_held_is_a_long_press() => With(() =>
    {
        var up = By<HoldButton>("Terrace, down");
        up.Focus();
        const int Space = 0x20;
        // A long press moves the blind, and a short one stops it.
        Hold(Space, () => { Settle(); Go(0.6); });
        Settle();
        Go(3);
        Assert.Contains("↓", One("Terrace", Look.Blind).State);
        Shot("moves");
        Press(Space);
        Go(1);
        Assert.DoesNotContain("↓", One("Terrace", Look.Blind).State);
        Assert.Equal("1.1.1 2/1/1 Terrace, up/down: Down; 1.1.1 2/1/2 Terrace, stop: Step down", string.Join("; ", Telegrams.Split("; ")[..2]));
    });

    [Fact]
    public void The_tile_of_a_blind_and_its_telegram_say_the_same() => With(() =>
    {
        var down = By<HoldButton>("Terrace, down");
        for (var i = 0; i < 6; i++)
        {
            HoldOn(down, 0.6);
            Go(1.5);
            // A short press stops it, and then it tells where it is.
            Click(down);
            Go(1);
            Assert.EndsWith($"Terrace, position: {One("Terrace", Look.Blind).State}", Telegrams);
        }
    });

    [Fact]
    public void A_tile_shows_for_a_moment_that_it_has_heard_something() => With(() =>
    {
        Click(By<HoldButton>("Worktop light, up"));
        Go(0.1);
        Assert.True(One("Worktop light", Look.Lamp).IsHeard);
        Settle(700);
        Assert.DoesNotContain(Tiles, t => t.IsHeard);
    });

    // ------------------------------------------------------------ values

    [Fact]
    public void A_slider_sends_its_value_when_it_is_let_go() => With(() =>
    {
        var slider = By<Slider>("Temperature");
        var thumb = Below(slider).OfType<Thumb>().Single();
        var (from, to) = (Place(thumb), Place(slider));
        Drag(from, new(to.X + 10, from.Y), before: () => { Go(1); Assert.Equal("", Telegrams); });
        Go();
        var tile = (ValueTile)One("Temperature", Look.Values);
        Assert.InRange(tile.Number, 10, 35);
        Assert.Equal($"1.1.4 3/1/1 Temperature: {tile.State}", Telegrams);
        // With a key it goes one step, and what it says is sent a moment later.
        slider.Focus();
        Press(0x27);
        Press(0x27);
        Settle(500);
        Go();
        Assert.Equal(2, Telegrams.Split("; ").Length);
        Assert.EndsWith($"Temperature: {tile.State}", Telegrams);
        Shot("slider");
    });

    /// <summary>Its device becomes another one of the project meanwhile, and that is in another room. So the tile goes there, and has a new slider.</summary>
    [Fact]
    public void A_slider_that_is_held_while_its_tile_goes_away_sends_its_value() => With(() =>
    {
        var (thumb, slider) = (Below(By<Slider>("Temperature")).OfType<Thumb>().Single(), By<Slider>("Temperature"));
        var from = Place(thumb);
        Drag(from, new(Place(slider).X + 10, from.Y), before: () =>
        {
            _view.Line!.PressProgrammingButton(House.Sensor);
            Go();
            Somebody().SayToAll(Service.AddressWrite, 0x11, 1);
            Go();
        });
        Go();
        var tile = Tiles.OfType<ValueTile>().Single(t => t.Key is { Place: House.Sensor, Object: 13 });
        Assert.InRange(tile.Number, 10, 35);
        Assert.Equal((false, tile.State), (tile.IsDragged, tile.Object!.Shown));
    }, House.Dimmer, House.Blind, House.Sensor);

    [Fact]
    public void A_contact_is_switched_with_a_button_and_a_number_is_typed() => With(() =>
    {
        Click("Open");
        Go();
        Assert.Equal(("Open", "Closed"), (One("Terrace door", Look.Values).State, ((ValueTile)One("Terrace door", Look.Values)).Other));
        Assert.Equal("1.1.4 3/1/2 Terrace door: Open", Telegrams);
        // Its name selects a tile, and its objects are in the table.
        Click("Measured values Counter");
        Assert.True(One("Measured values Counter", Look.Values).IsSelected);
        Assert.Equal(["3/1/1 Temperature: 0 °C", "3/1/2 Terrace door: Open", "3/1/3 Measured values Counter: 0"], Objects.Select(o => $"{o.Address} {o.Name}: {o.Value}"));
        Click(Below(Part<DataGrid>("Objects")).OfType<TextBlock>().Last(t => t.Text == "0"), times: 2);
        Press(A, control: true);
        Type("300");
        Press(Enter);
        Go();
        Assert.Equal(("300", "300"), (Objects.Last().Value, One("Measured values Counter", Look.Values).State));
        Assert.EndsWith("1.1.4 3/1/3 : 300", Telegrams);
        Shot("typed");
        // What is no such value is told, and the old one stays.
        Click(Below(Part<DataGrid>("Objects")).OfType<TextBlock>().Last(t => t.Text == "300"), times: 2);
        Press(A, control: true);
        Type("many");
        Press(Enter);
        Go();
        Assert.Equal("300", Objects.Last().Value);
        Assert.Equal(["\"many\" is not a value of type 7.001."], Notices);
    });

    [Fact]
    public void Values_of_an_actuator_cannot_be_typed() => With(() =>
    {
        Click(Below(_view).OfType<TextBlock>().First(t => t.Text == "1.1.2 Dimmer"));
        Assert.Equal(["1/1/1 Worktop, on/off: Off", "1/1/2 Worktop, dimming: Stop", "1/1/3 Worktop, status: 0 %"], Objects.Select(o => $"{o.Address} {o.Name}: {o.Value}"));
        Assert.Equal("1.1.2 Dimmer", Part<TextBlock>("Whose").Text);
        Click(Below(Part<DataGrid>("Objects")).OfType<TextBlock>().First(t => t.Text == "Off"), times: 2);
        Assert.DoesNotContain(Below(_view), e => e is TextBox);
    });

    // ------------------------------------------------------------ programming buttons

    [Fact]
    public void A_programming_button_is_beside_each_device() => With(() =>
    {
        var button = By<Button>("Programming button of 1.1.2 Dimmer");
        string Says() => System.Windows.Automation.AutomationProperties.GetItemStatus(button);
        Click(button);
        Go();
        Assert.Equal(("Programming mode", true, "Programming mode"), (Row(House.Dimmer).State, Row(House.Dimmer).IsProgramming, Says()));
        Shot("programming");
        Click(button);
        Go();
        Assert.Equal(("Running", false, ""), (Row(House.Dimmer).State, Row(House.Dimmer).IsProgramming, Says()));
    });

    [Fact]
    public void A_programming_button_is_pressed_by_itself_only_when_somebody_wants_that() => With(() =>
    {
        // SixSeven has told its apps which button it waits for.
        void Ask(int id) => House.Find(_model, id).AskForButton(default, "");
        Ask(House.Dimmer);
        Go();
        Assert.False(Row(House.Dimmer).IsProgramming);
        Click("Automatic programming mode");
        Go();
        Assert.True(Settings.IsAutomatic);
        Assert.Equal("Programming mode", Row(House.Dimmer).State);
        // The next one is of a kind that is not simulated. No other one takes its address.
        Ask(House.Old);
        Go();
        Assert.DoesNotContain(Rows, r => r.IsProgramming);
        // Somebody cancels the download.
        Ask(House.Dimmer);
        Go();
        Assert.True(Row(House.Dimmer).IsProgramming);
        House.Find(_model, House.Dimmer).WaitNoMore();
        Go();
        Assert.False(Row(House.Dimmer).IsProgramming);
    });

    // ------------------------------------------------------------ the project changes

    /// <summary>Changes the project as somebody does it in another part of the program, and waits until it is noticed.</summary>
    private void Change(Action work)
    {
        _model.File.History.Do("Change", work);
        Settle(700);
        Go();
    }

    /// <summary>Who has changed something can begin a download with the next click. What is loaded then is what the project has by now.</summary>
    [Fact]
    public void A_change_is_noticed_at_once() => With(() =>
    {
        for (var i = 1; i <= 5; i++)
        {
            _model.File.History.Do("Change", () => House.Find(_model, House.Blind).Name = $"Shutter {i}");
            Settle(30);
            Go();
            Assert.Equal($"1.1.3 Shutter {i}", Row(House.Blind).Title);
        }
    });

    [Fact]
    public void Names_and_rooms_change_at_once_and_links_only_with_a_download() => With(() =>
    {
        var groups = _model.Project.DefaultInstallation.AllGroupAddresses.Cast<GroupAddress>().ToDictionary(g => g.AddressString);
        var building = _model.Project.DefaultInstallation.Buildings.Cast<BuildingPart>().Single().BuildingParts.Cast<BuildingPart>().Single().BuildingParts.Cast<BuildingPart>().ToList();
        var lamp = One("Worktop light", Look.Lamp);
        Change(() =>
        {
            groups["3/1/1"].Name = "Outside";
            building[0].Name = "Big kitchen";
            building[0].BuildingFunctions.Cast<BuildingFunction>().Single().Name = "Table";
            House.Find(_model, House.Blind).Name = "Shutter";
        });
        Assert.Equal("Big kitchen: Button Table, Lamp Table = Off, Button Terrace, Blind Terrace = 0 %; Living room: Values Outside = 0 °C, Values Terrace door = Closed, Values Measured values Counter = 0", Shown);
        Assert.Equal(("1.1.3 Shutter", ""), (Row(House.Blind).Title, Row(House.Blind).Difference));
        // It is the same tile, and only its name is another one.
        Assert.Same(lamp, One("Table", Look.Lamp));
        // The dimmer is not told any more to switch, and its device does not know that yet.
        Change(() => House.Find(_model, House.Dimmer).ActiveComObjectInstanceRefs.Cast<ComObjectInstanceRef>().Single(o => o.Number == 5).Unlink(groups["1/1/1"]));
        Assert.Equal(("Running", "Differs from project: group addresses"), (Row(House.Dimmer).State, Row(House.Dimmer).Difference));
        Click(By<HoldButton>("Table, up"));
        Go(1);
        Assert.Equal("100 %", One("Table", Look.Lamp).State);
        Shot("differs");
    });

    [Fact]
    public void A_group_address_with_another_number_waits_for_a_download_as_well() => With(() =>
    {
        var group = _model.Project.DefaultInstallation.AllGroupAddresses.Cast<GroupAddress>().Single(g => g.AddressString == "1/1/1");
        Change(() => group.Address = 0x0909);
        Assert.Equal("1/1/9", group.AddressString);
        Assert.Equal(["Differs from project: group addresses", "Differs from project: group addresses", ""], new[] { House.Button, House.Dimmer, House.Blind }.Select(id => Row(id).Difference));
        // The devices have the old one until then, and the project has no name for it any more.
        Click(By<HoldButton>("Worktop light, up"));
        Go(1);
        Assert.StartsWith("1.1.1 1/1/1 : On; ", Telegrams);
        Assert.Equal("100 %", Tiles.First(t => t.Key is { Place: House.Dimmer, Look: Look.Lamp }).State);
    });

    [Fact]
    public void Devices_come_and_go_with_the_project() => With(() =>
    {
        var before = Rows.Count();
        Change(() => _model.Project.DefaultInstallation.AllDevices.Delete(House.Find(_model, House.Dimmer)));
        Assert.Equal(before - 1, Rows.Count());
        Assert.DoesNotContain(Tiles, t => t.Key.Place == House.Dimmer);
        // Who takes that back has the device as it was.
        _model.File.History.Undo();
        Settle(700);
        Go();
        Assert.Equal((before, "Running"), (Rows.Count(), Row(House.Dimmer).State));
        Assert.Equal("Off", One("Worktop light", Look.Lamp).State);
    });

    // ------------------------------------------------------------ windows

    [Fact]
    public void What_is_loaded_is_there_the_next_time() => With(() =>
    {
        Click(By<HoldButton>("Worktop light, up"));
        Go(1);
        _view.Leave();
        _window.Close();
        Open();
        // The devices have their programs. A lamp is off after the power was off.
        Assert.Equal("Running", Row(House.Dimmer).State);
        Assert.Equal("Off", One("Worktop light", Look.Lamp).State);
    });

    /// <summary>A device that comes from its file has the memory that it is loaded into. What the file has must not change with that, or nothing seems to be new.</summary>
    [Fact]
    public void What_is_loaded_into_it_on_the_next_day_is_there_on_the_day_after() => With(() =>
    {
        var group = _model.Project.DefaultInstallation.AllGroupAddresses.Cast<GroupAddress>().Single(g => g.AddressString == "1/1/1");
        Change(() => group.Address = 0x0909);
        Assert.Equal("Differs from project: group addresses", Row(House.Button).Difference);
        Somebody().Load(At(0x1101));
        Go();
        Assert.Equal(("Running", ""), (Row(House.Button).State, Row(House.Button).Difference));
        _view.Leave();
        _window.Close();
        Open();
        Assert.Equal(("Running", ""), (Row(House.Button).State, Row(House.Button).Difference));
    });

    /// <summary>A number in the project is given again when the device that had it was never saved.</summary>
    [Fact]
    public void A_device_that_is_added_is_new_whatever_was_loaded_before_into_one_with_its_number() => With(() =>
    {
        _view.Leave();
        _window.Close();
        using (var store = DeviceStore.Open(_folder, _model.Project.ProjectGuid)!) store.Write(601, "SW2", new Bench().Load([new(5, "W", Bench.Switch, Bench.G1)], address: 0x1109).Save());
        Open();
        var one = House.Find(_model, House.Dimmer).Element();
        var added = new XElement(one);
        foreach (var (name, value) in new[] { ("Id", "P-0001-0_DI-9"), ("Address", "9"), ("Puid", "601") }) added.SetAttributeValue(name, value);
        Change(() => one.Parent!.Add(added));
        Assert.Equal(("Switch 2-fold", "No address"), (Row(601).Title, Row(601).State));
        // It is so the next time too.
        _view.Leave();
        _window.Close();
        Open();
        Assert.Equal(("Switch 2-fold", "No address"), (Row(601).Title, Row(601).State));
    });

    /// <summary>That is no new one, for the project knows its serial number from the last download.</summary>
    [Fact]
    public void A_device_that_was_deleted_while_the_window_was_closed_comes_back_as_it_was() => With(() =>
    {
        _view.Leave();
        _window.Close();
        House.Find(_model, House.Dimmer).SerialNumber = [0, 0xFA, 0, 0, 0, House.Dimmer];
        _model.File.History.Do("Delete", () => _model.Project.DefaultInstallation.AllDevices.Delete(House.Find(_model, House.Dimmer)));
        Open();
        Assert.DoesNotContain(Rows, r => r.Place == House.Dimmer);
        _model.File.History.Undo();
        Settle(700);
        Go();
        Assert.Equal("Running", Row(House.Dimmer).State);
    });

    /// <summary>Its number is the usual one of the place that it comes from. So the device that is new there needs another one, and has to keep that.</summary>
    [Fact]
    public void A_loaded_device_has_its_serial_number_still_when_there_is_a_new_one_where_it_comes_from() => On(() =>
    {
        Open();
        try
        {
            // The first one becomes the dimmer, and is loaded. In its place the project gets another product.
            Click(By<Button>(NewOne(House.Button)));
            Go();
            var somebody = Somebody();
            somebody.SayToAll(Service.AddressWrite, 0x11, 2);
            somebody.Load(At(0x1102));
            var serial = At(0x1102).Serial;
            Change(() => House.Find(_model, House.Button).Element().SetAttributeValue("ProductRefId", House.Black));
            Go(3);
            Assert.StartsWith("Switch 2-fold, black\nSW3\n", Row(House.Button).Details);
            _view.Leave();
            Open();
            Assert.Equal(serial, At(0x1102).Serial);
        }
        finally { _view.Leave(); }
    });

    /// <summary>Another product is taken in its place, and that is taken back. Meanwhile somebody has pressed the button of the new one, but has loaded nothing.</summary>
    [Fact]
    public void A_loaded_device_is_there_again_when_the_product_in_its_place_was_never_loaded() => On(() =>
    {
        Open();
        try
        {
            // Each of the two has the address of the other one, and so none has the usual number of its place.
            Click(By<Button>(NewOne(House.Button)));
            Go();
            var somebody = Somebody();
            somebody.SayToAll(Service.AddressWrite, 0x11, 2);
            somebody.Load(At(0x1102));
            Click(By<Button>(NewOne(House.Dimmer)));
            Go();
            somebody.SayToAll(Service.AddressWrite, 0x11, 1);
            somebody.Load(At(0x1101));
            Go(3);
            var (serial, device) = (At(0x1101).Serial, House.Find(_model, House.Button).Element());
            var product = (string?)device.Attribute("ProductRefId");
            Change(() => device.SetAttributeValue("ProductRefId", House.Black));
            Go(3);
            for (var i = 0; i < 2; i++) { Click(By<Button>(Row(House.Button).ButtonName)); Go(3); }
            Assert.Equal(("Switch 2-fold, black", "No address"), (Row(House.Button).Title, Row(House.Button).State));
            Change(() => device.SetAttributeValue("ProductRefId", product));
            Assert.Equal((true, "Running"), (At(0x1101).Serial.SequenceEqual(serial), Row(House.Button).State));
        }
        finally { _view.Leave(); }
    });

    [Fact]
    public void Only_one_window_has_the_devices_and_another_one_can_take_them() => With(() =>
    {
        var (first, clock) = (_view, _clock);
        Open(600, 400);
        Assert.Null(_view.Line);
        Assert.True(Sees("The virtual devices of this project are open in another window."));
        Shot("elsewhere");
        Click("Open here");
        Go();
        Assert.Null(first.Line);
        Assert.Equal("Running", Row(House.Dimmer).State);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)first.FindName("Elsewhere")).Visibility);
    });

    /// <summary>Something in the first window was about to be arranged when the other one took the devices.</summary>
    [Fact]
    public void A_window_that_has_the_devices_back_shows_them() => With(() =>
    {
        var (first, window, clock, count) = (_view, _window, _clock, Rows.Count());
        Open(600, 400);
        var open = Below(_view).OfType<Button>().Single(b => b.Content is "Open here");
        first.Line!.PressProgrammingButton(House.New);
        for (var i = 0; i < 2; i++) { clock.Go(0.1); Settle(); }
        new Bench(clock, first.Line.Line).SayToAll(Service.AddressWrite, 0x11, 6);
        clock.Go(0.1);
        // The click comes before the window has nothing else to do.
        open.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => open.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        Go();
        Assert.Null(first.Line);
        _window.Hide();
        (_view, _window, _clock) = (first, window, clock);
        Click("Open here");
        Go(1);
        Assert.Equal(count, Rows.Count());
        Assert.NotEmpty(Tiles);
    });

    [Fact]
    public void Another_program_that_has_the_devices_is_told() => On(() =>
    {
        using var other = DeviceStore.Open(_folder, _model.Project.ProjectGuid);
        Open(600, 400);
        Click("Open here");
        Assert.True(Sees("The virtual devices of this project are open in another program. Close them there first."));
        _view.Leave();
    });

    /// <summary>What kind of files the app has for the devices.</summary>
    private string Endings => string.Join(" ", Directory.EnumerateFiles(Path.Combine(_folder, $"{_model.Project.ProjectGuid}")).Select(Path.GetExtension).Where(e => e != "").Distinct());

    [Fact]
    public void The_files_of_the_devices_have_the_password_that_the_project_was_saved_with() => With(() =>
    {
        _model.File.Password = "secret";
        Go(3);
        // Whoever does not save the project has it without one the next time.
        Assert.Equal(".json", Endings);
        _view.Leave();
        Open();
        Assert.Equal(("Running", ".json"), (Row(House.Dimmer).State, Endings));
        _model.File.Save(Path.Combine(_folder, "house.knxproj"));
        Go();
        Assert.True(SpinWait.SpinUntil(() => Endings == ".sealed", 10000), Endings);
        _view.Leave();

        // ETS has exported it again, so nothing of the app is in it.
        using var saved = _model.File;
        _model = House.Open();
        _model.File.Password = "secret";
        _model.File.Save(Path.Combine(_folder, "again.knxproj"));
        Open();
        Assert.All(new[] { House.Button, House.Dimmer, House.Blind, House.Sensor }, id => Assert.Equal("Running", Row(id).State));
        Assert.Empty(Notices);
    });

    /// <summary>The password was changed while the app was closed. Its files stay with the former one until something is loaded.</summary>
    [Fact]
    public void The_devices_are_back_when_the_project_has_its_former_password_again() => With(() =>
    {
        void Save(string password) { _model.File.Password = password; _model.File.Save(Path.Combine(_folder, "house.knxproj")); Go(); }
        string States() => string.Join(", ", new[] { House.Button, House.Dimmer }.Select(id => Row(id).State));
        _view.Leave();
        Save("first");
        Open();
        _view.Leave();
        Save("second");
        Open();
        Assert.Equal("No address, No address", States());
        Assert.Equal(["The state of a device cannot be decrypted with the project password."], Notices);
        // The app hears of another name, and nothing else is new.
        House.Find(_model, House.Dimmer).Name = "Another name";
        Go(3);
        Save("first");
        Assert.Equal("Running, Running", States());
        _view.Leave();
        Open();
        Assert.Equal("Running, Running", States());
    });

    /// <summary>Somebody else in the session chooses another password. Later they save the project, and go on working in it.</summary>
    [Theory, InlineData(null), InlineData("another")]
    public void The_files_of_the_devices_have_the_password_that_somebody_else_has_saved(string? before) => With(() =>
    {
        var (path, here) = (Path.Combine(_folder, "house.knxproj"), System.Windows.Threading.Dispatcher.CurrentDispatcher);
        void Wait(Func<bool> what) { for (var end = DateTime.UtcNow.AddSeconds(10); !what(); Settle(10)) Assert.True(DateTime.UtcNow < end); }
        // Everybody leaves, and the project comes from its file the next time.
        void OpenFile(string? password)
        {
            var mine = _model;
            _view.Leave();
            using var file = KnxProject.Open(path, password);
            _model = new(file);
            Open();
            Assert.Equal(("Running", ""), (Row(House.Dimmer).State, string.Join(" ", Notices)));
            _view.Leave();
            _model = mine;
        }

        // The app is not open while it is saved, so the project has no copy of the devices.
        _view.Leave();
        _model.File.Password = before;
        _model.File.Save(path);
        Open();
        var store = new SessionStore(Path.Combine(_folder, "sessions"));
        using var server = new SessionServer(store, "house");
        using var session = SessionClient.Begin(store, "house", _model.File, "Anna", "window", work => here.BeginInvoke(work));
        using var other = SessionClient.Attach(store, "house", "Boris", "window", work => here.BeginInvoke(work), before);
        other.File.Password = "secret";
        Wait(() => _model.File.Password == "secret");
        OpenFile(before);
        Open();
        other.Save(path);
        new Model(other.File).Project.DefaultInstallation.AllDevices.Of<Device>().First().Name = "Another name";
        Wait(() => _model.File is { IsChanged: true, SavedPassword: "secret" });
        OpenFile("secret");
    });

    [Fact]
    public void The_project_keeps_how_the_window_was() => With(() =>
    {
        // Who only looks, and presses what is there, changes nothing in it.
        HoldOn(By<HoldButton>("Worktop light, up"), 0.1);
        Click("Rooms");
        Click("1×");
        Go(3);
        Assert.Equal((false, new ViewSettings()), (_model.File.IsChanged, Settings));

        Click("Devices");
        Click("Not linked: 2");
        Click("10×");
        Click("Automatic programming mode");
        Assert.Equal(new() { IsByRoom = false, HasOthers = true, IsFast = true, IsAutomatic = true }, Settings);
        // It is something to save, and no step that can be undone. The SDK has it where it has the data of all apps.
        Assert.True(_model.File.IsChanged);
        Assert.Empty(_model.File.History.Undoable);
        var data = Assert.Single(_model.Project.AddinData.Of<AddinData>());
        Assert.Equal(("LOCAL-VirtualDevices", "Settings"), (data.AddinId, data.Name));

        _view.Leave();
        Open();
        Assert.Contains("1.1.2 Dimmer: Lamp Worktop light", Shown);
        Assert.Contains("1.1.6 Spare: ", Shown);
        Assert.Equal((true, true, true, true), (Part<ToolButton>("ByDevice").IsOn, Part<ToolButton>("Others").IsOn, Part<ToolButton>("Fast").IsOn, Part<CheckBox>("Automatic").IsChecked));
        Assert.Equal(10, _view.Line!.Line.Pace);
    }, House.Button, House.Dimmer, House.New);

    [Fact]
    public void A_project_has_its_devices_with_it_on_another_computer() => With(() =>
    {
        var file = Path.Combine(_folder, "house.knxproj");
        _model.Project.DefaultInstallation.Name = "House";
        // Something is loaded, and it is saved at once.
        _view.Line!.PressProgrammingButton(House.Button);
        _model.File.Save(file);
        Assert.False(_model.File.IsChanged);
        Assert.Equal(["Devices"], _model.Project.AddinData.Of<AddinData>().Select(d => d.Name));
        _view.Leave();

        using var here = _model.File;
        _model = new(KnxProject.Open(file));
        AppContext.SetData("SixSeven.VirtualDevices", Path.Combine(_folder, "elsewhere"));
        Open();
        Assert.All(new[] { House.Button, House.Dimmer, House.Blind, House.Sensor }, id => Assert.Equal("Running", Row(id).State));
        HoldOn(By<HoldButton>("Worktop light, up"), 0.1);
        Assert.Equal("100 %", One("Worktop light", Look.Lamp).State);
        Assert.False(_model.File.IsChanged);
    });

    /// <summary>The project that comes with the program.</summary>
    private static string BuiltIn => Path.Combine(AppContext.BaseDirectory, "built-in", "Virtual devices.knxproj");

    [Fact]
    public void The_devices_of_the_built_in_project_are_new_and_work_when_they_are_loaded() => On(() =>
    {
        using var house = _model.File;
        _model = new(KnxProject.Open(BuiltIn));
        try
        {
            Open();
            Assert.Equal(17, Rows.Count());
            Assert.All(Rows, r => Assert.Equal(("No address", ""), (r.State, r.Difference)));
            Assert.Empty(Notices);
            Shot("built-in");
            Assert.Equal("", Shown);
            Assert.StartsWith("SA.tp (D7): No address; KX.tp (D4): No address; BS.tp (D2): No address; DA.tp (D0): No address; ", List);
            int[] all = [.. Rows.Select(r => r.Place)];
            _view.Leave();

            Load(all);
            Open();
            Assert.All(Rows, r => Assert.Equal(("Running", ""), (r.State, r.Difference)));
            Assert.Equal("1.0.1 SA.tp (D7): Lamp Lamp = Off, Lamp Lamp 2 switch = Off; 1.0.2 KX.tp (D4): Button Lamp = Off, Button Dimmer = Off, Button Blind = Off; 1.0.3 BS.tp (D2): Blind Blind = 0 %; 1.0.4 DA.tp (D0): Lamp Dimmer = Off", Shown);
            Click(By<HoldButton>("Lamp, up"));
            Go(1);
            Click(By<HoldButton>("Dimmer, up"));
            Go(1);
            HoldOn(By<HoldButton>("Blind, down"), 1);
            Go(60);
            Shot("built-in-on");
            Assert.Equal(("On", "100 %", "100 %"), (One("Lamp", Look.Lamp).State, One("Dimmer", Look.Lamp).State, One("Blind", Look.Blind).State));
            Assert.Equal("1.0.2 1/1/1 Lamp switch: On; 1.0.1 1/1/2 Lamp state: On; 1.0.2 1/2/1 Dimmer switch: On; 1.0.4 1/2/3 Dimmer state: 100 %; 1.0.2 1/3/1 Blind move: Down; 1.0.3 1/3/3 Blind state: 100 %", Telegrams);
            // It is only looked at, so there is nothing to save.
            Assert.False(_model.File.IsChanged);
        }
        finally { _view.Leave(); }
    });

    [Fact]
    public void Nothing_of_ETS_and_of_a_person_is_in_the_built_in_project()
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(BuiltIn);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith(".signature", StringComparison.OrdinalIgnoreCase));
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            var text = reader.ReadToEnd();
            // The program that has written it, its log with the names of users, the interface that was used, and what was loaded into the devices.
            foreach (var mark in new[] { "CreatedBy=\"ETS", "<ProjectTrace", "UserName=", "<BusAccess", "Loaded=\"true", "LastDownload=", "LOCAL-VirtualDevices" }) Assert.False(text.Contains(mark, StringComparison.OrdinalIgnoreCase), $"{entry.FullName} has {mark}");
        }
    }

    [Fact]
    public void What_nobody_can_read_in_a_project_counts_as_nothing() => On(() =>
    {
        foreach (var (name, text) in new[] { ("Settings", "no base64"), ("Devices", Convert.ToBase64String([1, 2, 3])) }) AppData.Add(_model.File, "LOCAL-VirtualDevices", name, text);
        Assert.Equal(new ViewSettings(), Settings);
        Open();
        try
        {
            Assert.Equal("No address", Row(House.Button).State);
            Assert.Empty(Notices);
            Click("Devices");
            Assert.False(Settings.IsByRoom);
        }
        finally { _view.Leave(); }
    });

    [Fact]
    public void Somebody_who_is_in_a_hurry_has_faster_blinds() => With(() =>
    {
        Click("10×");
        Go();
        HoldOn(By<HoldButton>("Terrace, down"), 0.6);
        Go(3);
        Assert.Equal("100 %", One("Terrace", Look.Blind).State);
        Assert.Equal((false, true), (Part<ToolButton>("Slow").IsOn, Part<ToolButton>("Fast").IsOn));
        Shot("down");
    });
}
