using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SixSeven.Host;

/// <summary>One thing more that is to be known of an operation.</summary>
/// <param name="Value">Null when the name is a heading for those that follow.</param>
public sealed record JobDetail(string Name, string? Value = null)
{
    public bool IsHead => Value == null;
}

/// <summary>Something that is done with a device, that waits for it, or that was done.</summary>
public sealed class JobLine(string address, string name, string what) : Observable
{
    private string _state = "Waiting";
    private int _percent;
    private bool _isRunning, _isFailed, _isCanceled, _isOver, _waitsForButton, _isSerialPossible, _isOpen, _isHeld;
    private DateTime? _begun, _ended;
    private DeviceAnswer? _answer;

    public string Time { get; } = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public string Address => address;
    public string Name => name;
    public string What => what;
    public string State { get => _state; internal set => Set(ref _state, value); }
    public int Percent { get => _percent; internal set => Set(ref _percent, value); }
    public bool IsRunning { get => _isRunning; internal set { if (value) _begun ??= DateTime.Now; if (Set(ref _isRunning, value)) { Raise(nameof(Details)); Raise(nameof(IsWaiting)); } } }
    public bool IsFailed { get => _isFailed; internal set => Set(ref _isFailed, value); }
    /// <summary>It was stopped, or taken out before its turn. That is no failure.</summary>
    public bool IsCanceled { get => _isCanceled; internal set => Set(ref _isCanceled, value); }
    public bool IsOver { get => _isOver; internal set { if (value) _ended ??= DateTime.Now; if (Set(ref _isOver, value)) { Raise(nameof(Details)); Raise(nameof(IsWaiting)); } } }
    /// <summary>Its turn has not come yet.</summary>
    public bool IsWaiting => !_isRunning && !_isOver;
    /// <summary>The user drags it to another place in the queue.</summary>
    public bool IsHeld { get => _isHeld; internal set => Set(ref _isHeld, value); }
    /// <summary>Somebody has to press the programming button of the device.</summary>
    public bool WaitsForButton { get => _waitsForButton; internal set => Set(ref _waitsForButton, value); }
    /// <summary>It waits for the button, and the serial number would do as well.</summary>
    public bool IsSerialPossible { get => _isSerialPossible; internal set => Set(ref _isSerialPossible, value); }
    /// <summary>What is chosen for this device is for all that come after it.</summary>
    public bool IsForAll { get; set; }

    /// <summary>Through which interface it goes.</summary>
    internal string Connection { get; init; } = "";
    /// <summary>What the device has told of itself, when it was asked for that.</summary>
    internal DeviceAnswer? Answer { get => _answer; set { if (!Set(ref _answer, value)) return; Raise(nameof(HasResult)); Raise(nameof(Details)); } }
    /// <summary>There is a report of it that can be opened.</summary>
    public bool HasResult => _answer != null;
    /// <summary>The details are seen.</summary>
    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }

    /// <summary>All that is known of it, one under the other: what the device has told, through what, and when.</summary>
    public IReadOnlyList<JobDetail> Details
    {
        get
        {
            var all = new List<JobDetail>();
            foreach (var part in _answer?.Parts ?? []) all.AddRange([new(part.Head), .. part.Lines.Select(l => new JobDetail(l.Name, l.Value))]);
            if (_answer != null) all.Add(new("Operation"));
            if (Connection.Length > 0) all.Add(new("Connection", Connection));
            // One that was taken out before its turn has no beginning.
            if (_begun is { } from) all.Add(new("Start", from.ToString("G", CultureInfo.CurrentCulture)));
            if (_ended is { } to) all.Add(new("End", to.ToString("G", CultureInfo.CurrentCulture)));
            return all;
        }
    }
}

/// <summary>What is done with devices: one after the other, with how far it is and how it ended. The panel and the sidebar show the same list.</summary>
public sealed class JobList
{
    public JobList() => Lines.CollectionChanged += (_, _) => Changed?.Invoke();

    public ObservableCollection<JobLine> Lines { get; } = [];
    /// <summary>Ends one that waits or that is done now.</summary>
    internal Action<JobLine>? Stop { get; set; }
    /// <summary>Puts those that wait into another order.</summary>
    internal Action<IReadOnlyList<JobLine>>? Arrange { get; set; }
    /// <summary>What waits for its turn, the next one first.</summary>
    internal IReadOnlyList<JobLine> Waiting => [.. Lines.Where(l => l.IsWaiting)];
    /// <summary>Something has come, has begun, is over, or stands at another place.</summary>
    internal event Action? Changed;

    internal void Add(JobLine line)
    {
        line.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(JobLine.IsOver) or nameof(JobLine.IsRunning)) Changed?.Invoke(); };
        Lines.Add(line);
    }

    /// <summary>The lines of those that wait change places, until they stand as the queue does.</summary>
    internal void Follow(IReadOnlyList<JobLine> waiting)
    {
        var (next, moved) = (new Queue<JobLine>(waiting.Where(Lines.Contains)), waiting.ToHashSet());
        Fit(Lines, [.. Lines.Select(l => moved.Contains(l) ? next.Dequeue() : l)]);
    }

    /// <summary>Makes a list be as wanted in as few steps as it takes. So what stays keeps its row, its place on the screen and the keyboard.</summary>
    internal static void Fit(ObservableCollection<JobLine> lines, List<JobLine> wanted)
    {
        var keep = wanted.ToHashSet();
        for (var i = lines.Count - 1; i >= 0; i--) if (!keep.Contains(lines[i])) lines.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = lines.IndexOf(wanted[i]);
            if (at < 0) lines.Insert(i, wanted[i]);
            // This one goes down past others. That is one step, and not one for each of them.
            else if (at == i + 1) lines.Move(i, Math.Min(wanted.IndexOf(lines[i]), lines.Count - 1));
            else if (at != i) lines.Move(at, i);
        }
    }

    // The last one first, or the next would begin in between.
    internal void StopThemAll() { foreach (var l in Lines.Where(l => !l.IsOver).Reverse().ToList()) Stop?.Invoke(l); }
    internal void ClearThoseOver() { foreach (var l in Lines.Where(l => l.IsOver).ToList()) Lines.Remove(l); }
}

/// <summary>Shows the list of what is done with devices.</summary>
public partial class JobsView : UserControl
{
    private JobList? _jobs;

    public JobsView()
    {
        InitializeComponent();
        _ = new QueueHand(this, Jobs, () => _jobs) { Open = l => Open?.Invoke(l) };
    }

    /// <summary>Shows what has come out of one.</summary>
    internal Action<JobLine>? Open { get; init; }

    /// <param name="jobs">Null when nobody looks at it any more.</param>
    internal void Show(JobList? jobs)
    {
        if (_jobs != null) _jobs.Changed -= Check;
        _jobs = jobs;
        Jobs.ItemsSource = jobs?.Lines;
        if (jobs == null) return;
        jobs.Changed += Check;
        _count = 0;
        Check();
    }

    private IReadOnlyList<JobLine> Lines => _jobs?.Lines ?? (IReadOnlyList<JobLine>)[];
    private int _count;

    private void Check()
    {
        // The list hears of a new line after this one does.
        if (Lines.Count > _count) Dispatcher.BeginInvoke(() => { if (Lines.Count > 0) Jobs.ScrollIntoView(Lines[^1]); });
        _count = Lines.Count;
        var (waiting, done, failed, canceled) = (Lines.Count(l => !l.IsOver), Lines.Count(l => l is { IsOver: true, IsFailed: false, IsCanceled: false }), Lines.Count(l => l.IsFailed), Lines.Count(l => l.IsCanceled));
        AllButton.IsEnabled = waiting > 0;
        OneButton.IsEnabled = Wanted.Any();
        ClearButton.IsEnabled = done + failed + canceled > 0;
        OpenButton.IsEnabled = Result != null;
        About.Text = Lines.Count == 0 ? "No operations" : string.Join(", ", new[] { (waiting, "active"), (done, "finished"), (failed, "failed"), (canceled, "canceled") }.Where(c => c.Item1 > 0).Select(c => $"{c.Item1} {c.Item2}"));
    }

    private IEnumerable<JobLine> Wanted => Jobs.SelectedItems.OfType<JobLine>().Where(l => !l.IsOver) is var chosen && chosen.Any() ? chosen : Lines.Where(l => l.IsRunning);

    /// <summary>The one that is selected, when something has come out of it that can be opened.</summary>
    private JobLine? Result => Jobs.SelectedItems.Count == 1 && Jobs.SelectedItem is JobLine { HasResult: true } line ? line : null;

    private void Chosen(object sender, SelectionChangedEventArgs e) => Check();
    private void OpenOne(object sender, RoutedEventArgs e) { if (Result is { } line) Open?.Invoke(line); }
    private void Pressed(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left && (e.OriginalSource as FrameworkElement)?.DataContext is JobLine) OpenOne(sender, e); }
    private void StopOne(object sender, RoutedEventArgs e) { foreach (var l in Wanted.ToList()) _jobs?.Stop?.Invoke(l); }
    private void StopAll(object sender, RoutedEventArgs e) => _jobs?.StopThemAll();
    private void ClearOver(object sender, RoutedEventArgs e) => _jobs?.ClearThoseOver();
}
