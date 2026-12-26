using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Takes what is found on the bus, line by line and from any thread.</summary>
internal interface IBusAnswers
{
    void Add(params string[] cells);
    /// <summary>Puts a line where it belongs by its address.</summary>
    void Insert(ushort address, params string[] cells);
    /// <summary>Tells how far it is.</summary>
    void Tell(string state);
}

/// <summary>Some work on the bus. What it gives back is said when it is over.</summary>
internal delegate Task<string> BusWork(IBusAnswers to, BusLink link, CancellationToken cancel);

/// <summary>A page that is at work with the bus for a while.</summary>
internal interface IWorkingPage
{
    bool IsBusy { get; }
    /// <summary>Is told when the work begins, and when it is over.</summary>
    Action? WorkChanged { get; set; }
}

/// <summary>Passes on how far something is, on the thread that says it.</summary>
internal sealed class Told(Action<string> tell) : IProgress<string> { public void Report(string value) => tell(value); }

/// <summary>A page of the diagnostics: what to ask above, the answers in a table, and below how far it is. Without a table the answers go elsewhere.</summary>
internal sealed class DiagnosticPage : DockPanel, IBusAnswers, IWorkingPage
{
    private readonly WrapPanel _bar = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressBar _progress = new() { Height = 3, BorderThickness = default, Ink = Palette.AccentOver, Background = Brushes.Transparent, Visibility = Visibility.Hidden };
    private readonly TextBlock _state = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly (string Header, double Width)[] _columns;
    private readonly List<Button> _starts = [];
    private readonly Button _stop;
    private readonly string _title;
    private Action? _first;
    private CancellationTokenSource? _now;

    /// <param name="columns">The headings of the answers, and their parts of the width.</param>
    public DiagnosticPage(string title, string hint, params (string Header, double Width)[] columns)
    {
        (_title, _columns, this.Ground) = (title, columns, Palette.FormPage);
        void Put(UIElement e, Dock where) { SetDock(e, where); Children.Add(e); }
        Put(new Band { Kind = BandKind.Tools, Padding = new(8, 3, 6, 3), Child = _bar }, Dock.Top);
        if (hint.Length > 0) Put(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Ink = Palette.Dim, Margin = new Thickness(8, 5, 8, 5) }, Dock.Top);
        Put(_progress, Dock.Top);

        _stop = Command("Stop", Icons.Stop, () => _now?.Cancel());
        _stop.IsEnabled = false;
        Grid = new TableGrid { SelectionMode = DataGridSelectionMode.Extended, ItemsSource = Lines };
        if (columns.Length == 0)
        {
            (_state.VerticalAlignment, _state.Margin) = (VerticalAlignment.Top, new Thickness(8, 5, 8, 5));
            Children.Add(_state);
            return;
        }
        var below = new DockPanel();
        foreach (var b in new[] { Command("Copy", null, () => { if (Lines.Count > 0) Clipboard.SetText(AsText); }), Command("Print…", Icons.Print, Print) }) { SetDock(b, Dock.Right); below.Children.Add(b); }
        below.Children.Add(_state);
        Put(new Band { Kind = BandKind.Status, Padding = new(8, 3, 6, 3), Child = below }, Dock.Bottom);

        for (var i = 0; i < columns.Length; i++)
            Grid.Columns.Add(new DataGridTextColumn { Header = columns[i].Header, Binding = new Binding($"[{i}]") { Mode = BindingMode.OneWay }, Width = new DataGridLength(columns[i].Width, DataGridLengthUnitType.Star) });
        Children.Add(Grid);
    }

    public DataGrid Grid { get; }
    public ObservableCollection<Pick> Lines { get; } = [];
    public string State => _state.Text;
    public bool IsBusy => _now != null;
    public Action? WorkChanged { get; set; }
    public string AsText => string.Join(Environment.NewLine, Lines.Select(l => string.Join("\t", _columns.Select((_, i) => l[i])).TrimEnd()).Prepend(_title));

    /// <summary>The way to the bus, null while there is none.</summary>
    public Func<BusLink?> Link { get; set; } = () => null;
    /// <summary>Brings up to date what can be chosen. The project may be another one, or have changed.</summary>
    public Action Refresh { get; set; } = () => { };

    // ------------------------------------------------------------ what can be asked

    /// <summary>Puts something to choose or to write in above the answers.</summary>
    public T Ask<T>(string label, T box) where T : FrameworkElement
    {
        if (label.Length > 0) _bar.Children.Add(new Label { Content = label, Target = box, Padding = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(0, 2, 10, 2);
        _bar.Children.Add(box);
        return box;
    }

    /// <summary>Adds a button that begins some work. What the work needs is read when it is pressed, and may be refused.</summary>
    /// <param name="keeps">True when what is in the table already stays there.</param>
    public Button Offer(string text, ImageSource? icon, Func<BusWork> work, bool keeps = false)
    {
        void Run() => Start(work, keeps);
        _first ??= Run;
        var b = Command(text, icon, Run);
        _starts.Add(b);
        _bar.Children.Add(b);
        return b;
    }

    /// <summary>The button that stops the work comes after those that begin it.</summary>
    public void OfferStop() => _bar.Children.Add(_stop);

    private static Button Command(string text, ImageSource? icon, Action run)
    {
        var b = new ToolButton { Content = text, Icon = icon, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 2, 0) };
        b.Click += (_, _) => run();
        return b;
    }

    // ------------------------------------------------------------ the work

    /// <summary>Does what the first of the buttons does, when nothing is going on.</summary>
    public void Begin() => _first?.Invoke();

    internal async void Start(Func<BusWork> work, bool keeps = false)
    {
        if (_now != null) return;
        BusWork what;
        try { what = work(); }
        catch (ValueException e) { Show(e.Message, true); return; }
        if (Link() is not { } link) { Show("There is no connection to the bus. Connect first.", true); return; }
        if (link.IsBusMonitor) { Show("The Bus Monitor has the interface, and nothing can be asked in that time. Stop it first.", true); return; }
        if (!keeps) Lines.Clear();
        using var stop = _now = new CancellationTokenSource();
        Busy(true);
        Show("", false);
        async Task<string> Whole()
        {
            try { return await Task.Run(() => what(this, link, stop.Token)); }
            // The last lines are still on their way here, and the end must not come before them.
            finally { await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Normal); }
        }
        try { Show(await Whole(), false); }
        catch (OperationCanceledException) { Show("Stopped", false); }
        catch (Exception e) when (e is BusException or ValueException) { Show(e.Message, true); }
        catch (Exception e) { Log.Write("Bus", "ERROR", $"{e}"); Show(e.Message, true); }
        finally { _now = null; Busy(false); }
    }

    /// <summary>Ends what is going on. The page is not needed any more, or the connection is another one.</summary>
    public void Cancel() => _now?.Cancel();

    private void Busy(bool isSo)
    {
        foreach (var b in _starts) b.IsEnabled = !isSo;
        _stop.IsEnabled = isSo;
        (_progress.IsIndeterminate, _progress.Visibility) = (isSo, isSo ? Visibility.Visible : Visibility.Hidden);
        WorkChanged?.Invoke();
    }

    private void Show(string text, bool isError)
    {
        _state.Text = text;
        _state.Ink = isError ? Palette.Error : SystemColors.ControlTextBrushKey;
    }

    // What comes after the work was stopped belongs to nothing.
    private void Later(Action what) { var of = _now; Dispatcher.BeginInvoke(() => { if (of != null && of == _now) what(); }); }

    public void Add(params string[] cells) => Later(() => Lines.Add(new(cells, cells)));
    public void Insert(ushort address, params string[] cells) => Later(() => Put(Lines, address, cells));
    public void Tell(string state) => Later(() => Show(state, false));

    internal static void Put(ObservableCollection<Pick> lines, ushort address, string[] cells)
    {
        var i = 0;
        while (i < lines.Count && lines[i].Of is ushort a && a < address) i++;
        if (i < lines.Count && lines[i].Of is ushort same && same == address) lines[i] = new(address, cells); else lines.Insert(i, new(address, cells));
    }

    private void Print()
    {
        if (Lines.Count == 0) return;
        var (lines, state) = (Lines.Select(l => _columns.Select((_, i) => l[i]).ToArray()).ToList(), State);
        new SheetsWindow(Window.GetWindow(this), _title, page =>
        {
            var s = new Sheets(page);
            s.Head(_title, 0);
            if (state.Length > 0) s.Text(state);
            s.Table([.. _columns.Select(c => c.Width)], [.. _columns.Select(c => c.Header)], lines);
            return s.Document;
        }).ShowDialog();
    }
}
