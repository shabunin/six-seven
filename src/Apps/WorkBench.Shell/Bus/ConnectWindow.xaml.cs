using System.Collections.ObjectModel;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>The interfaces that can be found, and what one of them needs.</summary>
internal sealed partial class ConnectWindow : DialogWindow
{
    private readonly CancellationTokenSource _over = new();
    private readonly ObservableCollection<BusChoice> _all = [];
    private readonly IReadOnlyList<BusWay> _before;
    private readonly Func<CancellationToken, Task<IReadOnlyList<BusChoice>>> _search;

    /// <param name="before">What was used before, the last first.</param>
    /// <param name="search">How interfaces are found: here, or from the computer of the session. Tests have no network.</param>
    /// <param name="listensOnly">Nothing is sent now.</param>
    /// <param name="first">The one that the user has chosen already. Only its password is asked for.</param>
    public ConnectWindow(Window? owner, IReadOnlyList<BusWay> before, Func<CancellationToken, Task<IReadOnlyList<BusChoice>>> search, bool listensOnly = false, BusChoice? first = null)
    {
        (_before, _search) = (before, search);
        InitializeComponent();
        Owner = owner;
        Listen.IsChecked = listensOnly;
        Found.ItemsSource = _all;
        foreach (var w in before) _all.Add(BusChoice.Before(w));
        if (first != null)
        {
            if (_all.ToList().FindIndex(c => c.IsLike(first)) is >= 0 and var at) _all.RemoveAt(at);
            _all.Insert(0, first);
        }
        if (_all.Count > 0) Found.SelectedIndex = 0;
        Closed += (_, _) => _over.Cancel();
        Loaded += (_, _) =>
        {
            if (first == null) Found.Focus(); else (first.Way.Kind == BusKind.Routing ? Backbone : Password).Focus();
            SearchAgain(this, new());
        };
    }

    /// <summary>What was chosen, with its password.</summary>
    public BusWay? Way { get; private set; }
    /// <summary>Nothing is to be sent over it.</summary>
    public bool ListensOnly => Listen.IsChecked == true;
    /// <summary>A .knxkeys keyring loaded in this dialog, if the user chose one.</summary>
    public Keyring? LoadedKeyring { get; private set; }
    private int _latency = 2000;

    private async void SearchAgain(object sender, RoutedEventArgs e)
    {
        Again.IsEnabled = false;
        State.Text = "Looking for interfaces…";
        try
        {
            var found = await Task.Run(() => _search(_over.Token));
            foreach (var c in found)
            {
                // It takes the place of the one that is remembered, so that what is chosen stays so.
                var at = _all.ToList().FindIndex(x => x.IsLike(c));
                if (at < 0) { _all.Add(c); continue; }
                var isChosen = Found.SelectedIndex == at;
                _all[at] = c;
                if (isChosen) Found.SelectedIndex = at;
            }
            State.Text = found.Count == 0 ? "None has answered" : $"{found.Count} found";
            if (Found.SelectedItem == null && _all.Count > 0 && Host.Text.Length == 0) Found.SelectedIndex = 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception x) when (x is BusException or System.Net.Sockets.SocketException) { State.Text = x.Message; }
        Again.IsEnabled = true;
    }

    private void Chosen(object sender, SelectionChangedEventArgs e) { if (Found.SelectedItem != null) Host.Text = ""; }
    private void AcceptByMouse(object sender, MouseButtonEventArgs e) { if ((e.OriginalSource as FrameworkElement)?.DataContext is BusChoice) Accept(sender, e); }

    private void LoadKeyring(object sender, RoutedEventArgs e)
    {
        var ask = new Microsoft.Win32.OpenFileDialog { Filter = "KNX Keyring (*.knxkeys)|*.knxkeys|All files (*.*)|*.*" };
        if (ask.ShowDialog(this) != true) return;
        var secret = Form.Secret("Password");
        Keyring? ring = null;
        var form = new Form("Open keyring", "Open", [Form.Note($"Enter the password for {System.IO.Path.GetFileName(ask.FileName)}."), secret], () =>
        {
            ring = Keyring.Load(ask.FileName, secret.Value);
            return [];
        });
        new FormWindow(this, form).ShowDialog();
        if (ring == null) return;
        LoadedKeyring = ring;
        if (ring.Interfaces.FirstOrDefault(i => i.Password != null) is { } iface)
        {
            User.Text = iface.User.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Password.Password = iface.Password ?? "";
            Code.Password = iface.Authentication ?? "";
        }
        if (ring.Backbone is { } b)
        {
            Backbone.Password = Convert.ToBase64String(b.Key);
            _latency = b.Latency;
        }
        State.Text = $"Loaded keyring: {ring.GroupAddresses.Count} group keys, {ring.Devices.Count} devices";
        Error.Text = "";
    }

    internal void Accept(object sender, RoutedEventArgs e)
    {
        try { Way = Read(); }
        catch (ValueException x) { Error.Text = x.Message; return; }
        DialogResult = true;
    }

    private BusWay Read()
    {
        if (!byte.TryParse(User.Text.Trim(), out var user) || user is < 1 or > 127) throw new ValueException("The tunnel user is a number from 1 to 127.");
        var backbone = Backbone.Password.Trim();
        var isMonitor = BusMonitor.IsChecked == true;
        BusWay WithTunnel(BusWay w) => w with { User = user, Password = Password.Password.Length > 0 ? Password.Password : null, Code = Code.Password.Length > 0 ? Code.Password : null, IsBusMonitor = isMonitor };
        BusWay WithRouting(BusWay w) => isMonitor ? throw new ValueException("Bus monitor mode is only available over USB or IP tunnelling.") : w with { BackboneKey = backbone.Length > 0 ? backbone : null, LatencyTolerance = _latency, IsBusMonitor = false };
        if (Host.Text.Trim() is { Length: > 0 } host) return WithTunnel(WayTo(host));
        return Found.SelectedItem is BusChoice c
            ? c.Way.Kind == BusKind.Tunnel ? WithTunnel(c.Way) : c.Way.Kind == BusKind.Routing ? WithRouting(c.Way) : c.Way with { IsBusMonitor = isMonitor }
            : throw new ValueException("Choose an interface, or type where one is.");
    }

    /// <summary>The way to an interface at an address with or without a port.</summary>
    public static BusWay WayTo(string host)
    {
        var port = Port;
        if (host.LastIndexOf(':') is > 0 and var at && host.IndexOf(':') == at)
        {
            if (!int.TryParse(host[(at + 1)..], out port) || port is < 1 or > 65535) throw new ValueException($"{host[(at + 1)..]} is not a port.");
            host = host[..at];
        }
        return new(BusKind.Tunnel, host) { Host = host, Port = port };
    }
    private const int Port = 3671;

    // ------------------------------------------------------------ what is remembered

    public static IReadOnlyList<BusWay> Remembered(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<BusWay[]>(File.ReadAllText(file)) ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Keeps it for the next time, without the passwords.</summary>
    public static void Remember(string file, BusWay way)
    {
        way = way.WithoutSecrets();
        var before = Remembered(file).ToLookup(w => BusChoice.Before(w).IsLike(BusChoice.Before(way)));
        // Who types only the address does not take the name from it that it has told.
        if (way.Name == way.Host && before[true].FirstOrDefault() is { } known) way = way with { Name = known.Name };
        var all = before[false].Prepend(way).Take(5).ToArray();
        try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, JsonSerializer.Serialize(all)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Bus", "ERROR", e.Message); }
    }
}
