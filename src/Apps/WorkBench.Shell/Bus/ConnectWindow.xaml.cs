using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// The connections to the bus: those that are set up or were used, and the interfaces that answer now, with the settings of the one
/// that is chosen. From here one connects through it, too.
/// </summary>
internal sealed partial class ConnectWindow : DialogWindow
{
    private const int Port = 3671;
    /// <summary>The group in the network where all routers are, unless somebody has given them another one.</summary>
    private const string Routers = "224.0.23.12";
    private readonly CancellationTokenSource _over = new();
    private readonly ObservableCollection<BusChoice> _all = [];
    private readonly Interfaces _interfaces;
    private readonly BusInfo _now;
    private BusChoice? _first;
    /// <summary>The one whose settings are shown. Null for a new one.</summary>
    private BusChoice? _shown;
    private bool _isNew, _isFilling, _isTesting, _wasSearching;
    private int _latency = 2000;

    /// <param name="now">The connection that there is, if any.</param>
    /// <param name="listensOnly">Nothing is sent now.</param>
    /// <param name="first">The one that the user has chosen already. Only its password is asked for.</param>
    public ConnectWindow(Window? owner, Interfaces interfaces, BusInfo now, bool listensOnly = false, BusChoice? first = null)
    {
        (_interfaces, _now, _first) = (interfaces, now, first);
        InitializeComponent();
        Owner = owner;
        Listen.IsChecked = listensOnly;
        var vault = interfaces.Known.Vault;
        Keep.Visibility = vault.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
        Keep.Content = $"Remember the password on th_is computer, in {vault.Name}";
        Found.ItemsSource = _all;
        Fill();
        Choose(first != null ? _all.First(c => Interfaces.AreSame(c, first)) : now.Way is { } way && now.State != BusState.Off ? Interfaces.Of(_all, way) ?? _all.FirstOrDefault() : _all.FirstOrDefault());
        interfaces.Changed += ShowSearch;
        Closed += (_, _) => { interfaces.Changed -= ShowSearch; _over.Cancel(); };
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
    /// <summary>The interfaces are those of another computer, and from here nobody can try them.</summary>
    public bool IsElsewhere { get; init; }

    // ------------------------------------------------------------ the list

    private async void SearchAgain(object sender, RoutedEventArgs e)
    {
        var search = _interfaces.Search();
        // Somebody may have begun with that before this window was open.
        ShowSearch();
        await search;
    }

    private void ShowSearch()
    {
        Fill();
        // As long as nobody has begun with anything, the first one that answers is as good as any.
        if (_shown == null && !_isNew && _all.Count > 0 && Called.Text.Length == 0 && Host.Text.Length == 0) Choose(_all[0]);
        if (_interfaces.IsSearching || _wasSearching) State.Text = _interfaces.State ?? (_interfaces.Count == 0 ? Interfaces.None : $"{_interfaces.Count} found");
        (_wasSearching, Again.IsEnabled) = (_interfaces.IsSearching, !_interfaces.IsSearching);
        ShowFields();
    }

    /// <summary>Shows the list as it is now. What is chosen stays so, and what is typed already is left alone.</summary>
    private void Fill()
    {
        IReadOnlyList<BusChoice> all = _interfaces.All;
        if (_first is { } f && !all.Any(c => Interfaces.AreSame(c, f))) all = [f, .. all];
        _isFilling = true;
        for (var i = 0; i < all.Count; i++)
            if (i == _all.Count) _all.Add(all[i]);
            else if (Interfaces.AreSame(_all[i], all[i])) { if (_all[i] != all[i]) _all[i] = all[i]; }
            else _all.Insert(i, all[i]);
        while (_all.Count > all.Count) _all.RemoveAt(all.Count);
        if (_shown != null) Found.SelectedItem = _shown = _all.FirstOrDefault(c => Interfaces.AreSame(c, _shown)) ?? _shown;
        _isFilling = false;
    }

    private void Chosen(object sender, SelectionChangedEventArgs e) { if (!_isFilling && Found.SelectedItem is BusChoice c) Show(c); }

    /// <summary>Shows one of the list with its settings, or the empty form.</summary>
    private void Choose(BusChoice? c)
    {
        _isFilling = true;
        Found.SelectedItem = c;
        _isFilling = false;
        Show(c);
    }

    private void BeginNew(object sender, RoutedEventArgs e)
    {
        Choose(null);
        _isNew = true;
        Called.Focus();
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } c) return;
        if (c.Way.IsKept && MessageBox.Show(this, $"The connection {c.Name}, its settings and its password will be deleted.", $"Remove {c.Name}?", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var at = Found.SelectedIndex;
        _interfaces.Known.Remove(c.Way);
        if (_first is { } f && Interfaces.AreSame(f, c)) _first = null;
        _shown = null;
        Fill();
        // What answers is there all the same, and can be chosen.
        Choose(_all.FirstOrDefault(o => o.IsLike(c)) ?? _all.ElementAtOrDefault(Math.Min(Math.Max(at, 0), _all.Count - 1)));
        State.Text = $"{c.Name} removed";
    }

    // ------------------------------------------------------------ the settings

    private bool IsUsb => _shown?.Way.Kind == BusKind.Usb;
    private bool IsRouting => Kind.SelectedIndex == 2;
    private bool Remembers => Keep.Visibility == Visibility.Visible && Keep.IsChecked == true;

    private void Show(BusChoice? c)
    {
        (_shown, _isNew) = (c, false);
        var way = c == null ? new(BusKind.Tunnel, "") : _interfaces.Known.Whole(c.Way);
        Kind.SelectedIndex = way.Kind switch { BusKind.Usb => 3, BusKind.Routing => 2, _ => way.IsTcp ? 1 : 0 };
        Called.Text = c?.Name ?? "";
        Host.Text = way.Port == Port ? way.Host : $"{way.Host}:{way.Port}";
        User.Text = way.User.ToString(CultureInfo.InvariantCulture);
        (Password.Password, Code.Password, Backbone.Password) = (way.Password ?? "", way.Code ?? "", way.BackboneKey ?? "");
        // Whoever did not want that once does not want it the next time either.
        Keep.IsChecked = way.Secret != null || !way.WasSecure;
        _latency = way.LatencyTolerance;
        Error.Text = "";
        ShowFields();
    }

    private void ChangeKind(object sender, SelectionChangedEventArgs e)
    {
        if (!IsInitialized) return;
        // Hardly anybody has another group for the routers, and hardly anybody knows its number.
        if (IsRouting && Host.Text.Length == 0) Host.Text = Routers; else if (!IsRouting && Host.Text == Routers) Host.Text = "";
        ShowFields();
    }

    /// <summary>What has no meaning for an interface of this kind cannot be typed.</summary>
    private void ShowFields()
    {
        var isTunnel = !IsUsb && !IsRouting;
        Kind.IsEnabled = Host.IsEnabled = Keep.IsEnabled = !IsUsb;
        User.IsEnabled = Password.IsEnabled = Code.IsEnabled = isTunnel;
        Backbone.IsEnabled = IsRouting;
        RemoveButton.IsEnabled = _shown is { } c && _interfaces.Known.All.Any(w => Connections.AreSame(w, c.Way));
        var why = IsElsewhere ? "Not available: the interface belongs to another computer of the session."
            : _now is { State: not BusState.Off, Way: { } used } && _shown?.Way.IsLike(used) == true ? "This connection is active." : null;
        TestButton.IsEnabled = why == null && !_isTesting;
        TestButton.ToolTip = why ?? "Test the connection";
        Ok.IsEnabled = !_isTesting;
    }

    /// <summary>What the form says.</summary>
    private BusWay Read()
    {
        var (name, host, user) = (Called.Text.Trim(), Host.Text.Trim(), (byte)2);
        if (IsUsb) return Named(_shown!.Way);
        if (host.Length == 0) throw new ValueException("Enter the address of the interface.");
        if (User.IsEnabled && (!byte.TryParse(User.Text.Trim(), out user) || user is < 1 or > 127)) throw new ValueException("The tunnel user must be between 1 and 127.");
        var typed = WayTo(host) with { Kind = IsRouting ? BusKind.Routing : BusKind.Tunnel };
        if (IsRouting && (!IPAddress.TryParse(typed.Host, out var group) || group.GetAddressBytes()[0] is < 224 or > 239)) throw new ValueException($"{typed.Host} is not a multicast address, e.g. {Routers}.");
        var (password, code, key) = (Typed(Password), Typed(Code), Typed(Backbone, isKey: true));
        // Whoever types nothing but the address means the one that is known there.
        if (_shown == null && name.Length == 0 && Kind.SelectedIndex == 0 && user == 2 && password == null && _interfaces.Known.Meant(typed) is var known && known != typed) return _interfaces.Known.Whole(known);
        if (_shown is { Way: var way })
        {
            // What it has told of itself holds as long as it is still that one. At another address there is another one, and it has not told its name.
            if (way.IsLike(typed)) typed = way;
            else if (way.IsKept) typed = typed with { IsKept = true, Secret = way.Secret };
            else if (name == _shown.Name) name = "";
        }
        return Named(typed) with
        {
            IsTcp = Kind.SelectedIndex == 1, User = user, Password = password, Code = code, BackboneKey = key, LatencyTolerance = _latency,
            // Without a password it is worth a try, unless there is one that only cannot be read now.
            WasSecure = typed.Secret != null && Remembers,
        };

        // The blanks of a password belong to it. Around a key they only come along when it is pasted.
        static string? Typed(PasswordBox box, bool isKey = false) => box.IsEnabled && (isKey ? box.Password.Trim() : box.Password) is { Length: > 0 } text ? text : null;
        BusWay Named(BusWay way) => way with { Name = name.Length > 0 ? name : way.Kind switch { BusKind.Usb => way.Model, BusKind.Routing => $"Routing {way.Host}", _ => way.Host } };
    }

    /// <summary>The way to an interface at an address with or without a port.</summary>
    public static BusWay WayTo(string host)
    {
        var port = Port;
        if (host.LastIndexOf(':') is > 0 and var at && host.IndexOf(':') == at)
        {
            if (!int.TryParse(host[(at + 1)..], out port) || port is < 1 or > 65535) throw new ValueException($"{host[(at + 1)..]} is not a valid port.");
            host = host[..at];
        }
        return new(BusKind.Tunnel, host) { Host = host, Port = port };
    }

    /// <summary>Does something with what the form says, or tells what is wrong with that.</summary>
    private bool Try(Action<BusWay> work)
    {
        Error.Text = "";
        try { work(Read()); return true; }
        catch (ValueException x) { Error.Text = x.Message; return false; }
    }

    private void Save(object sender, RoutedEventArgs e) => Try(way =>
    {
        BusWay kept;
        try { kept = _interfaces.Known.Keep(way, _shown?.Way, Remembers); }
        catch (IOException x) { throw new ValueException($"The password cannot be saved: {x.Message}"); }
        // The window may be open for just this one. As it was before, it would stand in the list beside the saved one.
        if (_first is { } f && (f.Way.IsLike(kept) || _shown is { } s && Interfaces.AreSame(s, f))) _first = null;
        _shown = BusChoice.Before(kept);
        Fill();
        Called.Text = kept.Name;
        ShowFields();
        State.Text = $"{kept.Name} saved";
    });

    /// <summary>Connects for a moment, so that nobody has to rely on what was only typed.</summary>
    private async void Test(object sender, RoutedEventArgs e)
    {
        BusWay? way = null;
        if (!Try(w => way = w)) return;
        State.Text = $"Connecting to {way!.Name}…";
        _isTesting = true;
        ShowFields();
        try
        {
            await using var link = await Task.Run(() => way.Connect(_over.Token));
            // Among routers there is nobody who would answer.
            State.Text = way.Kind == BusKind.Routing ? $"Multicast {way.Host} available. The presence of a router is not verified" : $"{way.Name} responds, individual address {KnxAddress.Individual(link.Address)}";
        }
        catch (OperationCanceledException) { }
        catch (Exception x) when (x is BusException or SocketException) { (State.Text, Error.Text) = ("", x.Message); }
        _isTesting = false;
        ShowFields();
    }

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
        if (ring != null) Take(ring);
    }

    /// <summary>Takes the password of the interface and the key of the routers out of a keyring.</summary>
    internal void Take(Keyring ring)
    {
        LoadedKeyring = ring;
        // It may have those of several interfaces.
        var those = ring.Interfaces.Where(i => i.Password != null).ToList();
        if ((those.Find(i => KnxAddress.Individual(i.Host) == _shown?.Address) ?? those.FirstOrDefault()) is { } one)
        {
            User.Text = one.User.ToString(CultureInfo.InvariantCulture);
            Password.Password = one.Password ?? "";
            Code.Password = one.Authentication ?? "";
        }
        if (ring.Backbone is { } b)
        {
            Backbone.Password = Convert.ToBase64String(b.Key);
            _latency = b.Latency;
        }
        State.Text = $"Loaded keyring: {Workbench.Some(ring.GroupAddresses.Count, "group key")}, {Workbench.Some(ring.Devices.Count, "device")}";
        Error.Text = "";
    }

    // ------------------------------------------------------------ connecting

    private void AcceptByMouse(object sender, MouseButtonEventArgs e) { if ((e.OriginalSource as FrameworkElement)?.DataContext is BusChoice) Accept(sender, e); }

    internal void Accept(object sender, RoutedEventArgs e)
    {
        if (Try(way =>
        {
            // What is set up is as it stands here from now on. Whatever becomes of its password, one can connect with it now.
            try { Way = way.IsKept && _shown != null ? _interfaces.Known.Keep(way, _shown.Way, Remembers) : _shown == null && way.Secret != null ? way : _interfaces.Known.Hide(way, Remembers); }
            catch (IOException x) { Log.Write("Bus", "ERROR", $"The password cannot be saved: {x.Message}"); Way = way; }
        })) DialogResult = true;
    }
}
