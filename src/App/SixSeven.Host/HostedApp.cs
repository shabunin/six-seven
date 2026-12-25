using System.AddIn;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using Knx.Ets.Common.Resources;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;

namespace SixSeven.Host;

/// <summary>An app that was loaded for a project: it gets from here what ETS would give it.</summary>
internal sealed class HostedApp : IInitializationContext, IHostNotification, IRunningApp, IDisposable
{
    // Vendor tasks can report progress from worker threads. Keep shell callbacks on the creating dispatcher.
    private readonly System.Windows.Threading.Dispatcher _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private readonly Model _model;
    private readonly Settings _settings;
    private readonly Func<Window?> _owner;
    private readonly Dictionary<string, ToolbarItem> _items = [];
    private bool _isDisposed, _initialized;
    /// <summary>The settings as this copy has got them, or has saved them last: for the computer, and for the user.</summary>
    private readonly string?[] _known = new string?[2];

    public HostedApp(AppPackage package, Model model, Settings settings, Func<Window?> owner)
    {
        (Package, _model, _settings, _owner) = (package, model, settings, owner);
        DialogService = new DialogService(owner, package.Name);
        // Legacy panels use these keys as the base for their own WPF styles.
        if (Application.Current?.Resources is { } resources)
        {
            if (!resources.Contains(typeof(Image))) resources[typeof(Image)] = new Style(typeof(Image));
            if (!resources.Contains("DefaultButton")) resources["DefaultButton"] = new Style(typeof(Button));
        }
        foreach (var b in package.Buttons.SelectMany(b => b.Menu.Prepend(b)).Where(b => b.Id.Length > 0)) _items.TryAdd(b.Id, new ToolbarItem(b.Text));
        Configuration = settings.Load(package.AppId, false)!;
        UserConfiguration = settings.Load(package.AppId, true)!;
        Know();
        App = Guard(() => Create(package));
    }

    public AppPackage Package { get; }
    public IEts4AddIn App { get; }

    private IEts4AddIn Create(AppPackage package)
    {
        OldFramework.Prepare(package);
        if (!OperatingSystem.IsWindows())
        {
            // Some apps check the font list before they try to launch the Windows installer.
            foreach (var file in Directory.EnumerateFiles(package.Folder, "*", SearchOption.AllDirectories)
                .Where(Portable.Fonts.FontSet.IsFont))
            {
                try
                {
                    Portable.Fonts.FontSet.RegisterFile(file);
                    Log.Write("Fonts", "INFO", $"Loaded {Path.GetFileName(file)} for this process.");
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    Log.Write("Fonts", "WARN", $"Could not load {Path.GetFileName(file)}: {e.Message}");
                }
            }
        }
        var profile = _settings.Profile(package.AppId);
        var context = package.IsForDevices ? package.Context(profile) : new AppLoadContext(package, profile);
        // So its threads belong there too, whatever they show or start.
        if (Portable.Windows.Desktop.Current is var desktop && desktop != Portable.Windows.Desktop.Main) context.Desktop = desktop;
        var assembly = context.LoadFromAssemblyPath(package.Assembly);
        if (package.IsForDevices) context.LoadPanelDependencies();
        Type?[] types;
        try { types = assembly.GetTypes(); }
        // Some types need something that is missing here: the others may still do.
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types;
            foreach (var why in e.LoaderExceptions.OfType<Exception>().Select(Log.Explain).Distinct()) Log.Write(package.Name, "WARN", why);
        }
        var apps = types.OfType<Type>().Where(t => typeof(IEts4AddIn).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }).ToList();
        var type = apps.Find(t => t.GetCustomAttribute<AddInAttribute>() != null) ?? apps.FirstOrDefault() ?? throw new InvalidDataException($"There is no class with an app in {Path.GetFileName(package.Assembly)}.");
        return (IEts4AddIn)Activator.CreateInstance(type)!;
    }

    /// <summary>Work for the app: its data in the project are those of its own name.</summary>
    public T Guard<T>(Func<T> work)
    {
        var before = _model.CurrentApp;
        _model.CurrentApp = Package.AppId;
        try { return work(); }
        finally { _model.CurrentApp = before; }
    }

    /// <summary>The same, but what goes wrong is written into the log, and the program goes on.</summary>
    public T? Try<T>(string what, Func<T> work)
    {
        try { return Guard(work); }
        catch (Exception e)
        {
            Log.Write(Package.Name, "ERROR", $"{what}: {Log.Explain(e)}\n{e}");
            return default;
        }
    }

    public void Try(string what, Action work) => Try(what, () => { work(); return true; });

    public void Start() => Guard(() =>
    {
        App.Initialize(this);
        _initialized = true;
        // A DCA can create its first configuration during initialization. Make that
        // document available when the panel reads its language through the context.
        if (Package.IsForDevices)
        {
            Configuration ??= Try("Configuration", () => App.Configuration)!;
            UserConfiguration ??= Try("UserConfiguration", () => App.UserConfiguration)!;
            Know();
        }
        return true;
    });
    public FrameworkElement? GetUI() => Guard(App.GetAddInUI);
    // There are apps that can do nothing with any other kind of list.
    public FrameworkElement? GetUI(IReadOnlyList<Device> devices) => Guard(() => (App as IDeviceConfigurationAddIn)?.GetDcaUi(devices.ToList()));
    public bool IsFor(Device d) => d.Hardware2Program?.ApplicationProgram is { } p && Package.SupportsProgram(p.Id);
    public void Click(string id) => Try("ToolbarItemClick " + id, () => App.ToolbarItemClick(id));
    public void Select(IReadOnlyList<DomObject> selected) => Try("Ets4SelectionChanged", () => App.Ets4SelectionChanged(selected.ToList()));

    /// <summary>Asks the app before its panel goes away.</summary>
    public bool MayClose => App is not IEts5ClosableAddin c || Try("OnPanelClosing", () => (bool?)c.OnPanelClosing()) != false;

    public void Configure() => Try("ShowConfigurationDialog", () =>
    {
        var wanted = App is IEditAddInConfiguration edit ? edit.ShowConfigurationDialog(Configuration, UserConfiguration, DialogService) : App.ShowConfigurationDialog(Configuration, UserConfiguration);
        if (wanted) KeepSettings();
    });

    /// <summary>
    /// Saves the settings that are not as they were. The app may be open a second time, and that copy may have saved newer ones since.
    /// When both have changed something, those of the copy that closes last are kept.
    /// </summary>
    private void KeepSettings()
    {
        if (Try("Configuration", () => App.Configuration) is { } machine) Keep(false, Configuration = machine);
        if (Try("UserConfiguration", () => App.UserConfiguration) is { } user) Keep(true, UserConfiguration = user);
        void Keep(bool isUser, XmlDocument now)
        {
            if (TextOf(now) == _known[isUser ? 1 : 0] && _settings.Has(Package.AppId, isUser)) return;
            _settings.Save(Package.AppId, isUser, now);
            _known[isUser ? 1 : 0] = TextOf(now);
        }
    }

    // An app may change the document that it was given, so it is the text that is kept.
    private void Know() { _known[0] ??= TextOf(Configuration); _known[1] ??= TextOf(UserConfiguration); }
    private static string? TextOf(XmlDocument? settings) => settings?.DocumentElement?.OuterXml;

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        // A short-lived project event instance has never read the user's settings.
        // Saving its defaults here would overwrite the last panel's configuration.
        if (_initialized) KeepSettings();
        Try("Dispose", App.Dispose);
    }

    // ------------------------------------------------------------ what the app sees

    public Project Project => _model.Project;
    public XmlDocument Configuration { get; private set; }
    public XmlDocument UserConfiguration { get; private set; }
    public IDialogService DialogService { get; }
    public IHostNotification HostNotification => this;
    public IEtsResources Resources { get; } = EtsResources.Here;

    /// <summary>The panel beside the app changes, when the app says what is selected in it.</summary>
    public event Action<FrameworkElement?>? SidebarChanged;
    public event Action<IReadOnlyList<object>>? SelectionReported;
    public event Action<double>? WidthSuggested;
    public event Action<string>? StatusChanged;

    public ToolbarItem Item(string id) => _items[id];
    IAddInToolbarItem IHostNotification.GetToolbarItem(string id) => _items.TryGetValue(id, out var i) ? i : throw new KeyNotFoundException($"The manifest has no button {id}.");
    void IHostNotification.SelectionChanged(IEnumerable<object> selectedObjects)
    {
        var selected = selectedObjects?.ToList() ?? [];
        OnDispatcher(() =>
        {
            SelectionReported?.Invoke(selected);
            SidebarChanged?.Invoke(Try("GetSidebarControl", () => App.GetSidebarControl(selected)) ?? (App is IEts4AddInV2 v2 ? Try("GetSidebarProperties", () => v2.GetSidebarProperties(selected)) : null));
        });
    }

    private void OnDispatcher(Action notify)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => { if (!_isDisposed) notify(); });
            return;
        }
        if (!_isDisposed) notify();
    }

    void IHostNotification.SetStatusbarText(string a, string b) =>
        OnDispatcher(() => StatusChanged?.Invoke(string.Join("  ", new[] { a, b }.Where(t => !string.IsNullOrEmpty(t)))));
    void IHostNotification.SuggestContentSelectorWidth(double width) => OnDispatcher(() => WidthSuggested?.Invoke(width));

    public Action<string, string, Window?>? HelpRequested { get; set; }

    public void ShowAppHelp()
    {
        if (Package.HelpFile is not { } file) { DialogService.ShowMessageBox("The app has no help.", Package.Name, MessageBoxButton.OK, MessageBoxImage.Information, ModalScope.Panel); return; }
        if (file.EndsWith(".chm", StringComparison.OrdinalIgnoreCase) && HelpRequested != null)
            try { HelpRequested(file, $"Help: {Package.Name}", _owner()); return; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                DialogService.ShowMessageBox($"The help cannot be read.\n{file}\n{e.Message}", Package.Name, MessageBoxButton.OK, MessageBoxImage.Warning, ModalScope.Panel);
                return;
            }
        // Without a desktop there is nothing to open it with.
        if (Desktop.IsThere) try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); return; } catch (System.ComponentModel.Win32Exception) { }
        DialogService.ShowMessageBox($"The help is in the file\n{file}", Package.Name, MessageBoxButton.OK, MessageBoxImage.Information, ModalScope.Panel);
    }
}

/// <summary>The state of a button or of an entry in a menu, as an app sees and changes it.</summary>
public sealed class ToolbarItem(string text) : Observable, IAddInToolbarButton, IAddInToolbarToggleButton, IAddInToolbarMenuItem
{
    private string _text = text, _toolTip = text;
    private bool _isEnabled = true, _isVisible = true, _isChecked;
    public string Text { get => _text; set => Set(ref _text, value); }
    public string ToolTip { get => _toolTip; set => Set(ref _toolTip, value); }
    public bool IsEnabled { get => _isEnabled; set => Set(ref _isEnabled, value); }
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }
    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
}

internal sealed class DialogService(Func<Window?> owner, string title) : IDialogService
{
    public MessageBoxResult ShowMessageBox(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon, ModalScope scope) =>
        owner() is { } w ? MessageBox.Show(w, messageBoxText, caption, button, icon) : MessageBox.Show(messageBoxText, caption, button, icon);

    public bool? ShowModal(CommonDialog dialog, ModalScope scope) => owner() is { } w ? dialog.ShowDialog(w) : dialog.ShowDialog();

    public bool? ShowModal(Control dialog, ModalScope scope)
    {
        if (dialog is Window own)
        {
            own.Owner ??= owner();
            return own.ShowDialog();
        }
        var modal = dialog as IModalDialog ?? dialog.DataContext as IModalDialog ?? throw new ArgumentException("A modal dialog or its DataContext has to implement IModalDialog.", nameof(dialog));
        var window = new Window { Content = dialog, Title = title, Owner = owner(), SizeToContent = SizeToContent.WidthAndHeight, UseLayoutRounding = true, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        void End(object? sender, EventArgs e) => window.Close();
        modal.EndDialog += End;
        try { window.ShowDialog(); }
        finally
        {
            modal.EndDialog -= End;
            window.Content = null;
        }
        return modal.Result;
    }
}

/// <summary>Where the settings of the apps are kept: one file for each, and one more for what is the same for all users.</summary>
public sealed class Settings(string? folder = null)
{
    private readonly string _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "apps");
    /// <summary>The folder with all of them.</summary>
    public string Folder => _folder;
    internal string Profile(string appId) => Path.ChangeExtension(FileOf(appId, false), ".profile");
    private string FileOf(string appId, bool user) => Path.Combine(_folder, string.Concat(appId.Split(Path.GetInvalidFileNameChars())) + (user ? ".user.xml" : ".xml"));

    internal bool Has(string appId, bool user) => File.Exists(FileOf(appId, user));

    /// <summary>The settings of one app once more in another folder. What the app saves there does not change these.</summary>
    public Settings Copy(string appId, string to)
    {
        var other = new Settings(to);
        Directory.CreateDirectory(to);
        foreach (var user in new[] { false, true }) if (Has(appId, user)) File.Copy(FileOf(appId, user), other.FileOf(appId, user), true);
        if (Directory.Exists(Profile(appId)))
        {
            Directory.CreateDirectory(other.Profile(appId));
            foreach (var file in Directory.EnumerateFiles(Profile(appId), "*.xml")) File.Copy(file, Path.Combine(other.Profile(appId), Path.GetFileName(file)), true);
        }
        return other;
    }

    /// <summary>Null, as with ETS, when the app has saved nothing yet.</summary>
    public XmlDocument? Load(string appId, bool user)
    {
        var file = FileOf(appId, user);
        if (!File.Exists(file)) return null;
        var d = new XmlDocument { XmlResolver = null };
        try { d.Load(file); return d; }
        catch (XmlException e) { Log.Write(appId, "WARN", $"The settings in {file} cannot be read: {e.Message}"); return null; }
    }

    public void Save(string appId, bool user, XmlDocument d)
    {
        if (d.DocumentElement == null) return;
        Directory.CreateDirectory(_folder);
        d.Save(FileOf(appId, user));
    }
}
