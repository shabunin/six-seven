using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host;

/// <summary>Something that is done with a device, that waits for it, or that was done.</summary>
public sealed class JobLine(string address, string name, string what) : Observable
{
    private string _state = "Waits";
    private int _percent;
    private bool _isRunning, _isFailed, _isOver, _waitsForButton, _isSerialPossible;

    public string Time { get; } = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public string Address => address;
    public string Name => name;
    public string What => what;
    public string State { get => _state; internal set => Set(ref _state, value); }
    public int Percent { get => _percent; internal set => Set(ref _percent, value); }
    public bool IsRunning { get => _isRunning; internal set => Set(ref _isRunning, value); }
    public bool IsFailed { get => _isFailed; internal set => Set(ref _isFailed, value); }
    public bool IsOver { get => _isOver; internal set => Set(ref _isOver, value); }
    /// <summary>Somebody has to press the programming button of the device.</summary>
    public bool WaitsForButton { get => _waitsForButton; internal set => Set(ref _waitsForButton, value); }
    /// <summary>It waits for the button, and the serial number would do as well.</summary>
    public bool IsSerialPossible { get => _isSerialPossible; internal set => Set(ref _isSerialPossible, value); }
    /// <summary>What is chosen for this device is for all that come after it.</summary>
    public bool IsForAll { get; set; }
}

/// <summary>What is loaded into devices: one after the other, with how far it is and how it ended. The panel and the sidebar show the same list.</summary>
public sealed class JobList
{
    public JobList() => Lines.CollectionChanged += (_, _) => Changed?.Invoke();

    public ObservableCollection<JobLine> Lines { get; } = [];
    /// <summary>Ends one that waits or that is done now.</summary>
    internal Action<JobLine>? Stop { get; set; }
    /// <summary>Something has come, has begun, or is over.</summary>
    internal event Action? Changed;

    internal void Add(JobLine line)
    {
        line.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(JobLine.IsOver) or nameof(JobLine.IsRunning)) Changed?.Invoke(); };
        Lines.Add(line);
    }

    // The last one first, or the next would begin in between.
    internal void StopThemAll() { foreach (var l in Lines.Where(l => !l.IsOver).Reverse().ToList()) Stop?.Invoke(l); }
    internal void ClearThoseOver() { foreach (var l in Lines.Where(l => l.IsOver).ToList()) Lines.Remove(l); }
}

/// <summary>Shows the list of what is loaded into devices.</summary>
public partial class JobsView : UserControl
{
    private JobList? _jobs;

    public JobsView() => InitializeComponent();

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
        var (waiting, done, failed) = (Lines.Count(l => !l.IsOver), Lines.Count(l => l.IsOver && !l.IsFailed), Lines.Count(l => l.IsFailed));
        AllButton.IsEnabled = waiting > 0;
        OneButton.IsEnabled = Wanted.Any();
        ClearButton.IsEnabled = done + failed > 0;
        About.Text = Lines.Count == 0 ? "Nothing is loaded now" : string.Join(", ", new[] { (waiting, "to do"), (done, "done"), (failed, "not done") }.Where(c => c.Item1 > 0).Select(c => $"{c.Item1} {c.Item2}"));
    }

    private IEnumerable<JobLine> Wanted => Jobs.SelectedItems.OfType<JobLine>().Where(l => !l.IsOver) is var chosen && chosen.Any() ? chosen : Lines.Where(l => l.IsRunning);

    private void Chosen(object sender, SelectionChangedEventArgs e) => Check();
    private void StopOne(object sender, RoutedEventArgs e) { foreach (var l in Wanted.ToList()) _jobs?.Stop?.Invoke(l); }
    private void StopAll(object sender, RoutedEventArgs e) => _jobs?.StopThemAll();
    private void ClearOver(object sender, RoutedEventArgs e) => _jobs?.ClearThoseOver();
}
