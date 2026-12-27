using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

internal static class Pictures
{
    public static Image? Of(string? file, double size = 16)
    {
        if (file == null) return null;
        try { return new Image { Source = new BitmapImage(new Uri(file)), Width = size, Height = size }; }
        // An app without its picture still works.
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException or InvalidDataException) { return null; }
    }
}

/// <summary>
/// An app: its buttons, its panel, and beside it what it shows for its own selection. An app for devices follows what is
/// selected, so it is a tab beside the parameters. All others are panels of their own. One that an agent works in is alone in a
/// window that the user sees in a panel.
/// </summary>
internal sealed class AppPage : IDisposable
{
    private readonly DockPanel _all = new();
    private readonly ToolRow _buttons = new();
    private readonly Band _bar = new() { Kind = BandKind.Tools, Padding = new(4, 2, 4, 2), Visibility = Visibility.Collapsed };
    /// <summary>Whether something lies in the bar over the app, and so is ours.</summary>
    internal bool IsInBar(DependencyObject thing) => thing is Visual v && _bar.IsAncestorOf(v);
    private readonly ContentControl _sidebar = new() { Width = 260, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    private ContentControl _ui = new();
    private readonly bool _isAlone;

    /// <param name="isAlone">It is the only thing in its window, and no part of a view of the project.</param>
    public AppPage(AppPackage package, bool isAlone = false)
    {
        (Package, _isAlone) = (package, isAlone);
        // On the header itself: a tooltip of the item would come up over the whole page as well.
        if (package.IsForDevices && !isAlone) Tab = new PageTab { Header = new TextBlock { Text = package.Name, ToolTip = package.ToString() }, Content = _all };
        _bar.Child = _buttons;
        DockPanel.SetDock(_bar, Dock.Top);
        DockPanel.SetDock(_sidebar, Dock.Right);
        _all.Children.Add(_bar);
        _all.Children.Add(_sidebar);
        _all.Children.Add(_ui);
        Shade();
        Looks.Changed += Reshade;
        (_settings = Preferences.Current).Changed += Shade;
    }

    private readonly Preferences _settings;
    private void Reshade(bool isResized) => Shade();
    // It is told on the thread of the program, and the app may have one of its own.
    private void Shade() { if (_all.CheckAccess()) LightApps.Put(_all, Package.AppId); else _all.Dispatcher.BeginInvoke(Shade); }

    public AppPackage Package { get; }
    /// <summary>Only for an app for devices.</summary>
    public PageTab? Tab { get; }
    /// <summary>Where it stands, if it has no tab.</summary>
    public ProjectView.WorkPanel? Panel { get; set; }
    /// <summary>What stands in the head of that panel: the settings and the help of the app. An app with a tab has them beside its own buttons.</summary>
    public StackPanel HeadButtons { get; } = new() { Orientation = Orientation.Horizontal };
    // Help that an app opens by itself, with Windows Forms, comes into the same window.
    static AppPage() => Portable.HelpOfApps.Show = (file, page, owner) =>
    {
        if (!file.EndsWith(".chm", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var window = Help.HelpWindow.Open(file, $"Help: {System.IO.Path.GetFileNameWithoutExtension(file)}", owner);
            if (page != null) window.Go(page);
            return true;
        }
        catch (System.IO.InvalidDataException) { return false; }
    };

    public FrameworkElement Content => _all;
    /// <summary>It has a place in the project, also when something else is in front of it.</summary>
    public bool IsOpen => Tab != null ? Tab.Parent != null : Panel?.IsOpen == true;
    public bool IsShown => Tab?.IsSelected ?? Panel?.Body.IsVisible == true;
    /// <summary>Null until the app was made, and when that went wrong.</summary>
    public IRunningApp App { get; private set; } = null!;
    public FrameworkElement? UI { get; private set; }
    public FrameworkElement? Sidebar => _sidebar.Content as FrameworkElement;
    /// <summary>For an app for devices: those that it shows.</summary>
    public IReadOnlyList<Device> Devices { get; set; } = [];
    /// <summary>It has its place, and the app in it is started next.</summary>
    public bool IsWaiting => App == null && !HasFailed;
    /// <summary>Whether there is a message where the panel of the app should be.</summary>
    public bool HasFailed { get; private set; }
    public event Action? Closed;

    public void Start(Func<Action<IRunningApp>, IRunningApp> make)
    {
        try
        {
            App = make(app =>
            {
                app.SidebarChanged += ShowSidebar;
                app.HelpRequested = (file, title, owner) => Help.HelpWindow.Open(file, title, owner);
            });
        }
        catch (Exception e) { ShowError(e); AddClose(); return; }
        foreach (var b in Package.Buttons) Add(b.Menu.Count > 0 ? MenuButton(b) : Button(b));
        if (Package.HasConfigurationDialog) Add("Settings…", Icons.Settings, App.Configure);
        if (Package.HelpFile != null) Add("Help", Icons.Help, App.ShowAppHelp);
        AddClose();
        if (!Package.IsForDevices) ShowUI(App.GetUI);
    }

    // A panel has a cross of its own.
    private void AddClose() { if (Tab != null) Add("Close", null, () => Closed?.Invoke()); }

    private void Add(string text, ImageSource? icon, Action work)
    {
        var hasOwnBar = Tab != null || _isAlone;
        var b = hasOwnBar ? new ToolButton { Content = text } : ProjectView.HeadButton(icon!, work, text.TrimEnd('…') + " of this app");
        if (!hasOwnBar) { HeadButtons.Children.Add(b); return; }
        b.Click += (_, _) => work();
        Add(b);
    }

    private void Add(Button b)
    {
        _buttons.Children.Add(b);
        _bar.Visibility = Visibility.Visible;
    }

    private static void Follow(FrameworkElement e, ToolbarItem state)
    {
        void Bind(DependencyProperty p, string path, IValueConverter? c = null) => BindingOperations.SetBinding(e, p, new Binding(path) { Source = state, Converter = c });
        Bind(UIElement.IsEnabledProperty, nameof(ToolbarItem.IsEnabled));
        Bind(UIElement.VisibilityProperty, nameof(ToolbarItem.IsVisible), new BooleanToVisibilityConverter());
        Bind(FrameworkElement.ToolTipProperty, nameof(ToolbarItem.ToolTip));
    }

    private static TextBlock TextOf(ToolbarItem state)
    {
        var t = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        BindingOperations.SetBinding(t, TextBlock.TextProperty, new Binding(nameof(ToolbarItem.Text)) { Source = state });
        return t;
    }

    private Button Button(AppButton b)
    {
        var state = App.Item(b.Id);
        var button = new ToolButton { Icon = Pictures.Of(b.Icon)?.Source, Content = TextOf(state) };
        Follow(button, state);
        button.Click += (_, _) => App.Click(b.Id);
        return button;
    }

    private Button MenuButton(AppButton b)
    {
        var menu = new ContextMenu();
        foreach (var entry in b.Menu)
        {
            var state = App.Item(entry.Id);
            var item = new MenuItem { Header = TextOf(state), Icon = Pictures.Of(entry.Icon) };
            Follow(item, state);
            BindingOperations.SetBinding(item, MenuItem.IsCheckedProperty, new Binding(nameof(ToolbarItem.IsChecked)) { Source = state, Mode = BindingMode.OneWay });
            item.Click += (_, _) => App.Click(entry.Id);
            menu.Items.Add(item);
        }
        var button = new ToolButton { Icon = Pictures.Of(b.Icon)?.Source, HasList = true, Content = b.Text.Replace("_", "__", StringComparison.Ordinal) };
        button.Click += (_, _) => { menu.PlacementTarget = button; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
        return button;
    }

    public void ShowUI(Func<FrameworkElement?> make)
    {
        try
        {
            var ui = make();
            if (ui != UI) TakeOut();
            _ui.Content = (UI = ui) ?? new TextBlock { Text = "The app has no panel.", Margin = new Thickness(8) };
        }
        catch (Exception e) { ShowError(e); }
    }

    /// <summary>
    /// Takes the panel of the app away. Its elements hear of that, and some apps make a mistake then. It is noted, and the panel goes
    /// all the same.
    /// </summary>
    private void TakeOut()
    {
        if (UI == null) return;
        var place = _ui;
        UI = null;
        Try(() => place.Content = null);
        // A mistake has stopped it half way, so its place goes too.
        Try(() => _all.Children.Remove(place));
        _all.Children.Add(_ui = new());
    }

    private void Try(Action work)
    {
        try { work(); }
        catch (Exception e) { Log.Write(Package.Name, "ERROR", $"Closing its panel: {Log.Explain(e)}\n{e}"); }
    }

    private void ShowError(Exception e)
    {
        HasFailed = true;
        TakeOut();
        Log.Write(Package.Name, "ERROR", e.ToString());
        _ui.Content = new TextBlock { Text = $"The app failed to load.\n\n{Log.Explain(e)}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8), Ink = Palette.Error };
    }

    private void ShowSidebar(FrameworkElement? e)
    {
        _sidebar.Content = e;
        _sidebar.Visibility = e == null ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Dispose()
    {
        Looks.Changed -= Reshade;
        _settings.Changed -= Shade;
        TakeOut();
        Try(() => _sidebar.Content = null);
        if (App != null) App.SidebarChanged -= ShowSidebar;
    }
}
