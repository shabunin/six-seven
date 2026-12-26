using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

// Which interface the bus is reached through: the list below the button in the header, and the window with the settings.
public sealed partial class ProjectView
{
    private Interfaces? _interfaces;

    /// <summary>The interfaces that can be chosen. Each computer that a session is on has others.</summary>
    internal Interfaces Interfaces => _interfaces is { } all && all.Known.Path == WaysFile ? all : _interfaces = new(new(WaysFile, _passwords.Vault), () => InterfaceSearch);

    private static bool NeedsPassword(BusChoice c) => (c.IsSecure || c.Way.WasSecure) && c.Way.Secret == null;

    /// <summary>What there is to say of an interface besides its name and its place, or null.</summary>
    private string? NoteOf(BusChoice c) => NeedsPassword(c) ? "password…" : c.Tunnels > 0 && c.FreeTunnels == 0 && !IsUsed(c) ? "no free tunnel" : null;

    /// <summary>The connection goes through this one, or through one like it.</summary>
    private bool IsUsed(BusChoice c) => Bus.Info is { State: not BusState.Off, Way: { } way } && c.Way.IsLike(way);

    /// <summary>Lists the interfaces below the button that tells how it is with the bus. A click on one of them connects, also when another one is used now.</summary>
    private void ShowInterfaces(object sender, RoutedEventArgs e) => ShowInterfaces(BusQuick, PlacementMode.Bottom);

    /// <summary>The same list beside another button.</summary>
    private void ShowInterfaces(FrameworkElement button, PlacementMode where)
    {
        var all = Interfaces;
        var menu = new ContextMenu { PlacementTarget = button, Placement = where };
        var lines = new List<MenuItem>();
        var (apart, between, state) = (new Separator(), new Separator(), new MenuItem { IsEnabled = false });
        var ending = new List<Control>();
        FillMenu(menu.Items,
        [
            new("_Disconnect", _ => Disconnect()) { Lacks = _ => NoConnection },
            new("_Listen only", _ => ListenOnly(!Bus.Info.ListensOnly)) { IsOn = () => Bus.Info.ListensOnly, Lacks = _ => NoConnection },
            null,
            new("Connection _settings…", _ => AskToConnect()) { Icon = Icons.Settings, Lacks = _ => NoConnection },
        ]);
        Check(menu.Items, Here);
        ending.AddRange(menu.Items.Cast<Control>().Skip(Bus.Info.State == BusState.Off ? 1 : 0));

        MenuItem LineOf(BusChoice c, bool isUsed)
        {
            var line = lines.Find(l => l.Tag is BusChoice was && Interfaces.AreSame(was, c));
            if (line == null)
            {
                lines.Add(line = new());
                line.Click += (_, _) => Connect((BusChoice)line.Tag);
                ToolTipService.SetShowOnDisabled(line, true);
            }
            (line.Tag, line.IsChecked, line.IsEnabled) = (c, isUsed, NoConnection == null);
            // A sign in its name is no key for it.
            line.Header = new TextBlock { Text = c.Name };
            line.InputGestureText = Join(c.Where, NoteOf(c));
            line.ToolTip = NoConnection ?? (Join(c.Address, c.About) is { Length: > 0 } about ? about : null);
            return line;
        }
        // It stays open while the others answer, so what is there already stays where it is.
        void Fill()
        {
            var (before, others, info) = (all.Before, all.Others, Bus.Info);
            var used = info is { State: not BusState.Off, Way: { } way } ? Interfaces.Of([.. before, .. others], way) : null;
            // Somebody else in the session may have connected through one that nobody knows here.
            if (used == null && info is { State: not BusState.Off, Way: { } unknown }) before = [used = BusChoice.Before(unknown) with { About = "" }, .. before];
            if (all.State != null) state.Header = new TextBlock { Text = all.State };
            Control[] now =
            [
                .. before.Select(c => LineOf(c, c == used)),
                .. before.Count > 0 && others.Count > 0 ? new Control[] { apart } : [],
                .. others.Select(c => LineOf(c, c == used)),
                .. all.State != null ? new Control[] { state } : [],
                between, .. ending,
            ];
            for (var i = 0; i < now.Length; i++)
            {
                if (i < menu.Items.Count && menu.Items[i] == now[i]) continue;
                menu.Items.Remove(now[i]);
                menu.Items.Insert(i, now[i]);
            }
            while (menu.Items.Count > now.Length) menu.Items.RemoveAt(now.Length);
        }
        _ = all.Search();
        Fill();
        all.Changed += Fill;
        menu.Closed += (_, _) => all.Changed -= Fill;
        menu.IsOpen = true;
    }

    /// <summary>Connects through one of the interfaces. For its password it asks only when nobody keeps that.</summary>
    private void Connect(BusChoice c, bool isBusMonitor = false)
    {
        if (Bus.Info is { IsOn: true, Way: { } now } && c.Way.IsLike(now) && c.Name == now.Name) return;
        var way = Interfaces.Known.Whole(c.Way);
        if ((c.IsSecure || way.WasSecure) && !way.IsSecure) AskToConnect(c, isBusMonitor);
        else if (MayChangeConnection()) Connect(way with { IsBusMonitor = isBusMonitor });
    }

    /// <summary>Connects through the interface that was used last. When none is known yet, the user is asked for one.</summary>
    private void ConnectAgain(bool isBusMonitor)
    {
        if (NoConnection is { } why) Refuse(why);
        else if (Interfaces.Before is [var last, ..]) Connect(last, isBusMonitor);
        else AskToConnect(null, isBusMonitor);
    }

    private void Disconnect() { if (MayChangeConnection()) Bus.Close(); }

    /// <summary>Who works with devices needs the connection until that is over.</summary>
    /// <returns>False: the user wants it to go on.</returns>
    private bool MayChangeConnection()
    {
        if (!MayEndLoading()) return false;
        return _session?.Me is not { } me || Bus.Work is not { } work || work.Who == me.Name ||
            MessageBox.Show(Frame, $"{work.Who} is working with devices now: {work.What}. If the connection ends, that is cut off in the middle.", "End the connection?", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
    }

    private void AskToConnect() => AskToConnect(null);

    /// <summary>Opens the window with the connections and their settings.</summary>
    /// <param name="first">The interface that is wanted, when only its password is not known.</param>
    /// <param name="isBusMonitor">It is for the Bus Monitor, which has the interface alone.</param>
    private void AskToConnect(BusChoice? first, bool isBusMonitor = false)
    {
        var ask = new ConnectWindow(Frame, Interfaces, Bus.Info, Bus.Info.ListensOnly || Preferences.Current.ListenOnly, first) { IsElsewhere = _session is { Computer: not null } };
        if (ask.ShowDialog() != true || !MayChangeConnection() || !ListenOnly(ask.ListensOnly)) return;
        if (ask.LoadedKeyring is { } ring) Bus.Security.Add(ring);
        Connect(ask.Way! with { IsBusMonitor = isBusMonitor });
    }
}
