using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using SixSeven.Host;
using Portable.Windows;
using Pick = Portable.Windows.Pick;
using Window = System.Windows.Window;

namespace SixSeven.TryApps;

/// <summary>How much is pressed.</summary>
internal enum Depth { Pages, Toolbar, All }

/// <summary>The part that runs in the process of one app: opens it in a window that is in memory only, and looks at all its tabs.</summary>
internal sealed partial class OneApp
{
    private const int MaxWindows = 20, MaxActs = 300;
    private int MaxPictures => _tour != null ? 60 : 16;
    private readonly Result _result;
    private readonly string _app, _folder, _name;
    private readonly string? _project;
    private readonly Depth _press;
    private readonly Tour? _tour;
    // The windows on top when something was pressed that has not come back yet.
    private readonly Stack<Window?> _pressed = [];
    private readonly Queue<Action> _steps = [];
    private readonly HashSet<Window> _seen = [];
    private MainWindow _window = null!;
    private AppPackage? _package;
    private AppPage? _page;
    private int _quiet, _windows;
    private bool _busy;
    private Func<bool>? _ready;
    private long _readyAt;
    private readonly bool _hasBus;
    private Lab? _lab;

    private OneApp(string app, string? project, string folder, Depth press, bool hasBus, ProductFixture? fixture)
    {
        _hasBus = hasBus;
        _name = Path.GetFileNameWithoutExtension(app);
        _result = new Result { File = Path.GetFileName(app), Fixture = fixture };
        if (press == Depth.All) _tour = new Tour(() => _page is { HasFailed: false } ? _page.UI : null, Picture, _result.Say);
        (_app, _project, _folder, _press) = (app, project, folder, press);
    }

    public static int Run(string app, string? project, string folder, string work, Depth press, bool hasBus, ProductFixture? fixture, bool benchmark, ReadRequest? read = null)
    {
        var run = new OneApp(app, project, folder, press, hasBus, fixture);
        if (benchmark)
        {
            if (project != null || fixture == null || hasBus || press != Depth.Pages) return 2;
            run._result.Check = new() { ProcessId = Environment.ProcessId };
            run._read = read;
        }
        return run.Run(work);
    }

    private int Run(string work)
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture ??= System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture ??= System.Globalization.CultureInfo.CurrentCulture;
        AppDomain.CurrentDomain.FirstChanceException += Happened;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Note("error", x, WhereOf(new StackTrace(x))); Keep(); };
        Log.Written += l =>
        {
            if (l.Level == "GAP") _result.Add(new("sdk", l.Text, ""));
            else if (l.Level == "ERROR") _result.Add(new("error", FirstLine(l.Text), ""));
            else if (l.Source is "Fonts" or "Translation") _result.Say(l.Text);
        };
        var application = new Application();
        application.DispatcherUnhandledException += (_, e) => { e.Handled = true; Note("error", e.Exception, WhereOf(new StackTrace(e.Exception))); };

        // What an app keeps goes where nobody misses it.
        var rest = Path.Combine(work, "files", _name);
        WindowsPaths.TestProfile = Path.Combine(work, "profile");
        HiddenHost.Answer = text =>
        {
            _result.Say($"says: {FirstLine(text.ReplaceLineEndings(" "))}");
            // Decline the optional reset so an import changes only the test field.
            if ((_result.Check?.Field == "ParameterBytes / Number" && IsCsvPanel || _result.Check?.Field == Modbus) &&
                text.Contains("Should the parameters be set to default before importing", StringComparison.Ordinal))
                return (int)MessageBoxResult.No;
            return null;
        };
        // Whoever presses all buttons presses "Print" too: that must never reach a printer.
        Portable.Printing.Printers.Source = static () => [new Portable.Printing.PdfPrinter()];
        if (_tour != null) HiddenHost.Picker = what => Files(what, Directory.CreateDirectory(Path.Combine(rest, "written")).FullName);
        var runtime = new EngineeringRuntime(new Settings(Path.Combine(rest, "settings")), Path.Combine(rest, "app"));
        _window = (MainWindow)Program.Shell.CreateWindow(runtime);
        _window.Width = 1400;
        _window.Height = 900;
        _window.Loaded += (_, _) => Begin();
        application.Run(_window);
        Keep();
        // Threads that an app has left behind do not matter.
        Environment.Exit(0);
        return 0;
    }

    /// <summary>What a user would choose: a new file to write to, and to read from one that the app has written itself, or the project.</summary>
    private string[]? Files(Pick what, string folder)
    {
        var patterns = (what.Filters ?? []).SelectMany(f => f.Patterns).ToList();
        string? chosen;
        if (what.Folder) chosen = folder;
        else if (what.Save)
        {
            var end = what.Filters is { Length: > 0 } all ? Path.GetExtension(all[Math.Clamp(what.Filter - 1, 0, all.Length - 1)].Patterns.FirstOrDefault() ?? "") : "";
            if (end.Contains('*', StringComparison.Ordinal) || end.Length == 0) end = string.IsNullOrEmpty(what.Extension) ? ".txt" : "." + what.Extension.TrimStart('.');
            chosen = Path.Combine(folder, $"{_tour!.Acts} {(string.IsNullOrEmpty(what.Name) ? "file" : Path.GetFileNameWithoutExtension(what.Name))}{end}");
        }
        else
        {
            var there = Directory.GetFiles(folder).OrderByDescending(File.GetLastWriteTimeUtc).Concat(_project != null ? [_project] : []).ToList();
            chosen = patterns.Count == 0 ? there.FirstOrDefault() : patterns.SelectMany(p => there.Where(f => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, Path.GetFileName(f)))).FirstOrDefault();
        }
        _result.Say($"asks for a {(what.Folder ? "folder" : what.Save ? "file to write" : "file to read")} \"{what.Title}\" ({string.Join(' ', patterns)}): {(chosen != null ? Path.GetFileName(chosen) : "there is none")}");
        return chosen != null ? [chosen] : null;
    }

    private void Begin()
    {
        _steps.Enqueue(() =>
        {
            if ((_package = _window.Add(_app)) == null) return;
            _result.Title = _package.ToString();
            _result.Stage = Stages.Package;
        });
        _steps.Enqueue(() =>
        {
            if (_package == null) return;
            if (_read != null)
            {
                if (!_window.Open(Path.Combine(_folder, "device.knxproj")) || _window.Model == null) return;
                _initial = ProjectSnapshot.Take(_window.Model);
                _result.Check!.Fingerprint = _initial.Fingerprint();
            }
            else if (_result.Fixture is { } product)
            {
                var test = product.Create(_package, _result.Check == null ? null : _result.File);
                if (_result.Check != null) _initial = ProjectSnapshot.Take(test);
                if (product.LinkGroups) _result.LinkedGroups = test.Project.DefaultInstallation.AllGroupAddresses.Count;
                _window.Show(ProjectWorkspace.Of(test));
            }
            else if (_project != null) { if (!_window.Open(_project)) return; }
            else _window.Show(ProjectWorkspace.Of(SampleFor(_package.Programs.FirstOrDefault())));
            _result.Stage = Stages.Project;
            if (!_hasBus || _window.Model is not { } model) return;
            _lab = new(model.Project);
            _window.Bus.Open(_lab.Way);
        });
        if (_hasBus) _steps.Enqueue(() =>
        {
            SpinWait.SpinUntil(() => _window.Bus.Info.State != SixSeven.Bus.BusState.Connecting, 5000);
            if (_window.Bus.Info is { IsOn: false } no) _result.Add(new("error", $"there is no bus: {no.Error ?? $"{no.State}"}", ""));
        });
        // A step of its own: the tree has to be there.
        _steps.Enqueue(() =>
        {
            if (_result.Stage != Stages.Project || _package is not { IsForDevices: true }) return;
            // An app for devices opens when one of its devices is selected.
            if (Find(_window.Tree.Items.Cast<ProjectNode>()) is { } device) device.IsSelected = true;
            else _result.Add(new("error", "the project has no device that this app is for", ""));
        });
        _steps.Enqueue(() =>
        {
            if (_package == null || _result.Stage != Stages.Project) return;
            _page = _window.Start(_package);
            if (_page?.App != null) _result.Stage = Stages.Made;
        });
        var loading = new Stopwatch();
        _steps.Enqueue(CheckPanel);
        void CheckPanel()
        {
            if (_page is { HasFailed: false, UI: { } ui } && _result.Stage == Stages.Made)
            {
                _result.Texts = Count(ui);
                // A DCA can return a splash screen while loading its device data.
                // Some panels load their translations and device data on a worker thread.
                bool web = _result.Texts == 0 && PanelControls.Browser(ui);
                bool loadingCatalog = WaitingForControls(ui);
                if ((_result.Texts == 0 && !web || loadingCatalog) && _result.Fixture != null &&
                    loading.Elapsed < TimeSpan.FromSeconds(loadingCatalog ? CatalogTimeout : 15))
                {
                    if (!loading.IsRunning) { loading.Start(); Picture(" loading"); }
                    _steps.Enqueue(CheckPanel);
                    return;
                }
                if (!_page.IsShown || !ui.IsVisible || !_window.IsAncestorOf(ui) || ui.ActualWidth <= 0 || ui.ActualHeight <= 0)
                    _result.Add(new("error", "The app returned a panel that is not visible.", ""));
                else if (_result.Texts == 0 && !web && (_result.Fixture != null || _result.HasError))
                    _result.Add(new("error", "Could not verify the panel. No text rendered. Check the screenshot.", ""));
                else _result.Stage = Stages.Open;
            }
            else if (_page is { HasFailed: false, UI: null } && _result.Stage == Stages.Made)
                _result.Add(new("error", "The app returned no panel.", ""));
            Picture("");
            if (_read != null) { ReadPanel(_read); return; }
            if (_result.Check is { } check) { Benchmark(check); return; }
            if (_page?.UI != null && _tour == null) LookInto(_page.UI, "");
            if (_press != Depth.Pages && _page is { App: { } app } && _package != null)
                foreach (var b in _package.Buttons.SelectMany(b => b.Menu.Prepend(b)).Where(b => b.Id.Length > 0))
                {
                    _steps.Enqueue(() => app.Click(b.Id));
                    _steps.Enqueue(() => Picture(" " + b.Text));
                }
            if (_tour != null) { Keep(); _touring = true; return; }
            End();
        }
        if (IsCsvPanel && _result.Check != null)
        {
            // Keep the preview transfer moving even when the dispatcher is waiting
            // for a message from another thread. Never queue more than one tick.
            var queue = MessageQueue.Current;
            int pending = 0;
            _pulse = new Timer(_ =>
            {
                if (Interlocked.Exchange(ref pending, 1) != 0) return;
                queue.Later(() =>
                {
                    Interlocked.Exchange(ref pending, 0);
                    var previous = SynchronizationContext.Current;
                    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_window.Dispatcher));
                    try { Tick(); }
                    catch (Exception e)
                    {
                        _ready = null;
                        Note("error", e, WhereOf(new StackTrace(e)));
                        Keep();
                    }
                    finally { SynchronizationContext.SetSynchronizationContext(previous); }
                });
            }, null, 90, 90);
        }
        else
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(_result.Check != null ? 65 : 100) };
            timer.Tick += (_, _) => Tick();
            timer.Start();
        }
        Keep();
    }

    private Timer? _pulse;
    private bool _touring;

    private void End()
    {
        _steps.Enqueue(() => { if (_package != null) _window.Close(_package); });
        _steps.Enqueue(() => { if (_result.Stage == Stages.Open) _result.Stage = Stages.Done; Keep(); Environment.Exit(0); });
    }

    private void Walk()
    {
        // Something that was pressed comes back only when its window is closed. Until then that window is gone through.
        if (_pressed.TryPeek(out var before) && before == _tour!.Top || _quiet++ < 3) return;
        _quiet = 0;
        if (_result.Now is { } last) _tour!.Look(last);
        if (_tour!.Acts >= MaxActs || _tour.Next() is not { } next)
        {
            (_result.Acts, _result.Hidden) = (_tour.Acts, _tour.Hidden);
            _touring = false;
            _result.Now = null;
            End();
            return;
        }
        (_result.Now, _result.Acts, _result.Hidden) = (next.Label, _tour.Acts, _tour.Hidden);
        Keep();
        _window.Dispatcher.BeginInvoke(() =>
        {
            _pressed.Push(_tour.Top);
            try { next.Act(); }
            catch (Exception e) { Note("error", e, WhereOf(new StackTrace(e))); }
            finally { _pressed.Pop(); _quiet = 0; }
        });
    }

    private void Tick()
    {
        if (_touring && _steps.Count == 0) { Walk(); return; }
        // A window that the app waits for: it is looked at, and goes away again.
        if (Application.Current.Windows.Cast<Window>().LastOrDefault(w => w.IsVisible && w != _window && !_seen.Contains(w)) is { } other)
        {
            if (_quiet++ < 5) return;
            _quiet = 0;
            if (++_windows > MaxWindows) { _result.Add(new("error", "there is no end to the windows it opens", "")); Keep(); Environment.Exit(1); }
            _result.Say($"{other.Title}: {string.Join(" | ", Texts(other).Take(12))}");
            var target = _read?.Step == ReaderStep.EditAgain ? _result.Check?.Revision : _read == null ? _result.Check : null;
            if (target is { Field: "New communication object / Name", Before: null } add &&
                _result.File == "DcaByMeKnx.etsapp" && other.Title == "New Communication Object" &&
                PanelControls.Fields(other).SingleOrDefault(f => f.Key == "TextBox tbName Name #1") is { } name &&
                PanelControls.Tree(other).OfType<Button>().SingleOrDefault(b => Texts(b).Contains("OK") && b.IsEnabled) is { } ok)
            {
                add.Before = name.Value;
                PanelControls.Change(name);
                Picture(" new object", other);
                ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(ok)).Invoke();
                return;
            }
            Picture($" window {_windows}", other);
            Keep();
            // One that nobody waits for, such as a note in the corner, may stay.
            if (System.Windows.Interop.ComponentDispatcher.IsThreadModal) other.Close();
            else _seen.Add(other);
            return;
        }
        // A step may open a window, and then comes back only when that is closed.
        if (_busy || _quiet++ < (_result.Check != null && _result.Stage != Stages.Made ? 3 : 8)) return;
        if (_ready != null && Environment.TickCount64 < _readyAt && !_ready()) return;
        _ready = null;
        _quiet = 0;
        if (!_steps.TryDequeue(out var step)) return;
        _busy = true;
        void Perform()
        {
            try { step(); }
            catch (Exception e) { Note("error", e, WhereOf(new StackTrace(e))); }
            finally { _busy = false; _quiet = 0; Keep(); }
        }
        if (_pulse != null) Perform();
        else _window.Dispatcher.BeginInvoke(Perform);
    }

    /// <summary>Shows the pages that are not seen at first: those of each set of tabs.</summary>
    private void LookInto(UIElement e, string path)
    {
        foreach (var tabs in Outermost(e))
        {
            var first = tabs.SelectedIndex;
            for (var i = 0; i < tabs.Items.Count && _steps.Count < MaxPictures; i++)
            {
                var (at, name) = (i, $"{path} tab {i + 1}");
                if (at != first) _steps.Enqueue(() => tabs.SelectedIndex = at);
                _steps.Enqueue(() =>
                {
                    if (at != first) Picture(name);
                    if (tabs.SelectedItem is TabItem { Content: UIElement inside } && path.Length < 12) LookInto(inside, name);
                });
            }
        }
    }

    private static IEnumerable<TabControl> Outermost(UIElement e) => e is TabControl t ? [t] : Children(e).SelectMany(Outermost);

    private static IEnumerable<UIElement> Children(UIElement e)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(e); i++) if (VisualTreeHelper.GetChild(e, i) is UIElement { Visibility: Visibility.Visible } c) yield return c;
    }

    private ProjectNode? Find(IEnumerable<ProjectNode> all)
    {
        foreach (var n in all)
        {
            if (n.Target is Knx.Ets.Sdk.Project.Device { Hardware2Program.ApplicationProgram: { } p } && _package!.SupportsProgram(p.Id)) return n;
            if (Find(n.Children) is not { } found) continue;
            n.IsExpanded = true;
            return found;
        }
        return null;
    }

    private static IEnumerable<string> Texts(UIElement e) => Children(e).SelectMany(Texts)
        .Prepend(e switch { TextBlock t => new TextRange(t.ContentStart, t.ContentEnd).Text, TextBox b => b.Text, _ => "" }).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim());

    private static int Count(UIElement e) => Texts(e).Count();

    /// <summary>A made-up project. For an app that sets up devices it has devices with the program of that app.</summary>
    private static Knx.Ets.Sdk.Model SampleFor(string? program)
    {
        if (program?.Split("_A-") is not [var maker, var rest] || rest.Split('-') is not { Length: >= 3 }) return Sdk.Tests.Sample.Open();
        return Sdk.Tests.Sample.Open(rest, maker);
    }

    private void Picture(string what, Window? window = null)
    {
        if (_result.Pictures.Count >= MaxPictures) return;
        var file = string.Concat($"{_name}{what}".Split([.. Path.GetInvalidFileNameChars(), .. "\"<>:|?*\\/"])) + ".png";
        try
        {
            if (Eyes.Draw(window ?? _window) is not { } png) return;
            File.WriteAllBytes(Path.Combine(_folder, file), png);
            _result.Pictures.Add(file);
        }
        catch (Exception e) { Note("error", e, "the picture"); }
    }

    private void Keep() => _result.Write(Path.Combine(_folder, _name + ".json"));

    // ------------------------------------------------------------ what goes wrong

    [ThreadStatic] private static bool _noting;

    /// <summary>Called for each exception, before anyone has the chance to catch it.</summary>
    private void Happened(object? sender, FirstChanceExceptionEventArgs e)
    {
        if (_noting) return;
        _noting = true;
        try
        {
            var kind = KindOf(e.Exception);
            if (kind is "sdk" or "nothing") return; // The log has the first.
            var where = WhereOf(new StackTrace(false));
            // To look closer at one of them: SIXSEVEN_STACKS=WindowsCreateString writes where it comes from to stacks.txt.
            if (Environment.GetEnvironmentVariable("SIXSEVEN_STACKS") is { Length: > 0 } part && e.Exception.Message.Contains(part, StringComparison.Ordinal)) File.AppendAllText(Path.Combine(_folder, "stacks.txt"), $"{e.Exception.Message}\n{new StackTrace(false)}\n");
            if (where.Length > 0 || kind != "caught") Note(kind, e.Exception, where);
        }
        catch (Exception) { /* Nothing may go wrong here. */ }
        finally { _noting = false; }
    }

    private static string KindOf(Exception e) => e switch
    {
        TypeLoadException or MissingMemberException or DllNotFoundException or BadImageFormatException or InvalidProgramException => "missing",
        // .NET looks for both, and goes on without them.
        FileNotFoundException { FileName: { } f } when f.Contains(".resources", StringComparison.Ordinal) || f.Contains(".XmlSerializers", StringComparison.Ordinal) => "nothing",
        FileNotFoundException { FileName: { } f } when f.Contains("Culture=", StringComparison.Ordinal) => "missing",
        FileLoadException => "missing",
        PlatformNotSupportedException => "platform",
        NotImplementedException when e.Message.Contains("ETS SDK", StringComparison.Ordinal) => "sdk",
        System.Windows.Markup.XamlParseException => "missing",
        _ => "caught",
    };

    private void Note(string kind, Exception e, string where)
    {
        while (e is TargetInvocationException or TypeInitializationException && e.InnerException is { } inner) e = inner;
        if (KindOf(e) is var known && known != "caught") kind = known;
        _result.Add(new(kind, $"{e.GetType().Name}: {FirstLine(e.Message)}", where));
    }

    private static string FirstLine(string text) => text.Split('\n')[0].Trim().Replace('\t', ' ') is { Length: > 300 } t ? t[..300] + "â€¦" : text.Split('\n')[0].Trim().Replace('\t', ' ');

    private static string WhereOf(StackTrace trace)
    {
        foreach (var f in trace.GetFrames())
            if (f.GetMethod() is { DeclaringType: { } t } m && AssemblyLoadContext.GetLoadContext(t.Assembly) is { } c && c.GetType().Name == "AppLoadContext")
                return $"{t.FullName}.{m.Name}";
        return "";
    }
}
