using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Host;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>
/// The window: the devices of the project, their lamps, blinds and buttons in the rooms, and what happens on the bus. It has the thread
/// of the project, and the devices have another one: see <see cref="Simulation"/>.
/// </summary>
public partial class DevicesView : UserControl
{
    public static ImageSource Up { get; } = Icons.Draw("M2.5,10.5 L8,5 L13.5,10.5", null, "▲");
    public static ImageSource Down { get; } = Icons.Draw("M2.5,5.5 L8,11 L13.5,5.5", null, "▼");

    private readonly Project _project;
    private readonly KnxProject _file;
    private ViewSettings _settings;
    private readonly NoticeList _notices = [];
    private readonly ObservableCollection<DeviceRow> _rows = [];
    private readonly ObservableCollection<TileGroup> _groups = [];
    private readonly ObservableCollection<TelegramRow> _telegrams = [];
    private readonly ObservableCollection<ObjectRow> _objects = [];
    private readonly Func<Clock> _clock;
    private readonly int _port;
    private Simulation? _line;
    private ProjectWatch? _watch;
    private int? _asked;

    /// <param name="clock">The time on the line. Tests turn it by hand.</param>
    internal DevicesView(Project project, Func<Clock>? clock = null, int port = IpInterface.UsualPort)
    {
        (_project, _file, _clock, _port, _mine) = (project, project.Workspace().File, clock ?? (() => new LiveClock()), port, $"VirtualDevices {project.ProjectGuid}");
        _settings = ProjectData.SettingsIn(_file);
        InitializeComponent();
        News.Notices = _notices;
        (Devices.ItemsSource, Groups.ItemsSource, Telegrams.ItemsSource, Objects.ItemsSource) = (_rows, _groups, _telegrams, _objects);
        _heard.Tick += (_, _) => FadeOut();
        _moved.Tick += (_, _) => SendMoved();
        (Automatic.IsChecked, _hasOthers) = (_settings.IsAutomatic, _settings.HasOthers);
        Begin();
    }

    /// <summary>Null while the devices are somewhere else.</summary>
    internal Simulation? Line => _line;

    // ------------------------------------------------------------ the line

    // Each window has a copy of this app with types of its own. What they share is what .NET has: under this name stands how to get the
    // devices from the window that has them.
    private readonly string _mine;
    private Action? _giveUp;

    /// <summary>Puts the devices of the project on a line, unless somebody else has them.</summary>
    private void Begin()
    {
        DeviceStore? store;
        var copy = ProjectData.DevicesIn(_file);
        // A project that was made by another program may have no number.
        try { store = _project.ProjectGuid == Guid.Empty ? DeviceStore.InMemory(copy) : DeviceStore.Open(DeviceStore.DefaultFolder, _project.ProjectGuid, copy); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            store = DeviceStore.InMemory(copy);
            Warn($"The state of the devices cannot be saved: {e.Message}", "store");
        }
        ShowWhere(store != null);
        if (store == null) return;
        Simulation line = null!;
        line = new(_clock(), store, news => Dispatcher.BeginInvoke(() =>
        {
            if (_line != line) return;
            Show(news);
            line.Next();
        }));
        line.Failed += text => Dispatcher.BeginInvoke(() => Warn(text, "failed"));
        _line = line;
        FollowPassword();
        line.SetAutomatic(_settings.IsAutomatic);
        line.SetPace(Pace);
        ShowPace(Pace);
        _watch = new(_project, line, _port);
        _watch.Changed += ShowProject;
        _file.Saving += KeepDevices;
        _file.Saved += FollowPassword;
        AppContext.SetData(_mine, _giveUp = () => Dispatcher.Invoke(() => { End(); ShowWhere(false); }));
        _watch.Start();
    }

    private void ShowWhere(bool isHere)
    {
        (Here.Visibility, Elsewhere.Visibility) = isHere ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        Where.Text = "The virtual devices of this project are open in another window.";
    }

    private void End()
    {
        if (_line == null) return;
        if (AppContext.GetData(_mine) == (object?)_giveUp) AppContext.SetData(_mine, null);
        _file.Saving -= KeepDevices;
        _file.Saved -= FollowPassword;
        _watch!.Dispose();
        _line.Dispose();
        (_line, _watch) = (null, null);
        _pictures.Clear();
        _tiles.Clear();
        _rows.Clear();
        _groups.Clear();
        _objects.Clear();
        _tile = null;
    }

    /// <summary>The panel is closed.</summary>
    internal void Leave()
    {
        _heard.Stop();
        _moved.Stop();
        End();
    }

    private void OpenHere(object sender, RoutedEventArgs e)
    {
        (AppContext.GetData(_mine) as Action)?.Invoke();
        Begin();
        if (_line == null) Where.Text = "The virtual devices of this project are open in another program. Close them there first.";
    }

    /// <summary>The project is being saved, and gets a copy of what is loaded.</summary>
    private void KeepDevices()
    {
        if (_line!.TryPack([.. _watch!.Devices.Select(d => (d.Id, d.Order))], out var all)) ProjectData.KeepDevices(_file, all);
    }

    /// <summary>The files of the devices have the password that the project has in its file, for with that one it is opened the next time.</summary>
    private void FollowPassword() => _line?.UsePassword(_file.SavedPassword);

    private void Warn(string text, string topic) => _notices.Tell(new(text) { Kind = NoticeKind.Warning, Topic = topic });

    // ------------------------------------------------------------ what is new

    /// <summary>The project has other names, rooms or devices.</summary>
    private void ShowProject()
    {
        if (_watch == null) return;
        var here = _watch.Devices.Where(d => d.Mask == null && d.Error == null).Select(d => d.Id).ToHashSet();
        foreach (var id in _pictures.Keys.Where(id => !here.Contains(id)).ToList()) _pictures.Remove(id);
        // Without rooms there is only one way to look at it.
        _isByRoom ??= _settings.IsByRoom && (_watch.Names.Places.Count > 0 || _watch.Names.Functions.Count > 0);
        ArrangeSoon();
    }

    private void Show(News news)
    {
        var isOther = false;
        foreach (var p in news.Devices)
        {
            // It may have been deleted while this was on its way.
            if (_watch!.Devices.FirstOrDefault(d => d.Id == p.Id) is not { Mask: null, Error: null }) continue;
            if (!_pictures.TryGetValue(p.Id, out var before) || !IsAlike(before, p)) isOther = true;
            _pictures[p.Id] = p;
        }
        Show(news.Line);
        if (isOther) ArrangeSoon();
        foreach (var p in news.Devices) Refresh(p);
        ShowObjects();
        Show(news.Telegrams);
    }

    private void Show(LinePicture line)
    {
        Interface.Text = line.Port is { } port ? $"127.0.0.1:{port}" : "";
        Clients.Text = line.Clients == 1 ? "1 client" : $"{line.Clients} clients";
        if (_port == IpInterface.UsualPort && line is { Port: { } other, IsFound: false }) Tell("port", $"Port {IpInterface.UsualPort} is already in use. The interface is at 127.0.0.1:{other}, and search does not find it.");
        ShowPace(line.Pace);
        _asked = line.Asked;
        Request.Visibility = line.IsAsked ? Visibility.Visible : Visibility.Collapsed;
        PressRequested.Visibility = _asked != null ? Visibility.Visible : Visibility.Collapsed;
        Requested.Text = $"Programming button requested{(_rows.FirstOrDefault(r => r.Id == _asked) is { } row ? $": {row.Title}" : "")}";
    }

    private readonly HashSet<string> _told = [];
    /// <summary>Says something once.</summary>
    private void Tell(string topic, string text) { if (_told.Add(topic)) Warn(text, topic); }

    private void Show(IReadOnlyList<Telegram> news)
    {
        if (news.Count == 0) return;
        var scroll = Below<ScrollViewer>(Telegrams);
        // Who has scrolled up reads something there.
        var isAtEnd = scroll == null || scroll.VerticalOffset >= scroll.ScrollableHeight - 1;
        foreach (var t in news) _telegrams.Add(TelegramRow.Of(t, _watch!.Names, a => _types.GetValueOrDefault(a), NameAt));
        while (_telegrams.Count > Simulation.MostTelegrams) _telegrams.RemoveAt(0);
        if (isAtEnd) Telegrams.ScrollIntoView(_telegrams[^1]);
    }

    private string NameAt(ushort address) => _watch!.Devices.FirstOrDefault(d => d.Address == Address.Individual(address))?.Name ?? "";

    private static T? Below<T>(DependencyObject at) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            if (VisualTreeHelper.GetChild(at, i) is var c && (c as T ?? Below<T>(c)) is { } found) return found;
        return null;
    }

    // ------------------------------------------------------------ what a person does

    private void Set(ViewSettings settings) => ProjectData.Keep(_file, _settings = settings);

    private double Pace => _settings.IsFast ? 10 : 1;
    private void ShowPace(double pace) => (Slow.IsOn, Fast.IsOn) = (pace == 1, pace != 1);

    private void SetPace(object sender, RoutedEventArgs e)
    {
        Set(_settings with { IsFast = sender == Fast });
        _line?.SetPace(Pace);
    }

    private void SetAutomatic(object sender, RoutedEventArgs e)
    {
        Set(_settings with { IsAutomatic = Automatic.IsChecked == true });
        _line?.SetAutomatic(_settings.IsAutomatic);
    }

    private void PressProgrammingButton(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is DeviceRow r) _line?.PressProgrammingButton(r.Id); }
    private void PressRequestedButton(object sender, RoutedEventArgs e) { if (_asked is { } id) _line?.PressProgrammingButton(id); }

    private void ClearTelegrams(object sender, RoutedEventArgs e) => _telegrams.Clear();

    // The tile can go while its button is held.
    private TileKey? _pushed;

    private void PushSide(object? sender, EventArgs e)
    {
        if (sender is not HoldButton { DataContext: ButtonTile t } side) return;
        _pushed = t.Key;
        _line?.Press(t.Key.Device, t.Key.Channel, (string)side.Tag == "Up");
    }

    private void LetSideGo(object? sender, EventArgs e)
    {
        if (_pushed is { } key) _line?.Release(key.Device, key.Channel);
        _pushed = null;
    }

    private void SwitchValue(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is ValueTile t) Send(t, t.Opposite); }

    private void Send(ValueTile t, byte[]? value) { if (value != null && t.Object is { } o) _line?.Set(t.Key.Device, t.Key.Channel, o.Number, value); }

    // ------------------------------------------------------------ sliders

    /// <summary>With the keys a slider goes from step to step. What it says is sent when it stands.</summary>
    private readonly DispatcherTimer _moved = new() { Interval = TimeSpan.FromSeconds(0.3) };
    private ValueTile? _slider;

    private void BeginDrag(object sender, DragStartedEventArgs e)
    {
        SendMoved();
        if (((FrameworkElement)sender).DataContext is ValueTile t) t.IsDragged = true;
    }

    private void EndDrag(object sender, DragCompletedEventArgs e) { if (((FrameworkElement)sender).DataContext is ValueTile t) SendMoved(t); }

    private void Moved(ValueTile t)
    {
        if (t.IsDragged && _slider != t) return;
        if (_slider != t) SendMoved();
        (_slider, t.IsDragged) = (t, true);
        _moved.Stop();
        _moved.Start();
    }

    private void SendMoved()
    {
        _moved.Stop();
        if (_slider is { } t) SendMoved(t);
        _slider = null;
    }

    private void SendMoved(ValueTile t)
    {
        t.IsDragged = false;
        if (t.Wanted is { } value && t.Object is { } o && !value.SequenceEqual(o.Value)) Send(t, value);
    }
}
