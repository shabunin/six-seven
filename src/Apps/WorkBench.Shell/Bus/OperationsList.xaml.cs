using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host;

/// <summary>What is done with devices, as cards in the bar at the side: what goes on or waits, and what is over.</summary>
public partial class OperationsList : UserControl
{
    private readonly ObservableCollection<JobLine> _shown = [];
    private bool _isHistory, _isBusy;

    public OperationsList()
    {
        InitializeComponent();
        Cards.ItemsSource = _shown;
        _ = new QueueHand(this, Cards, () => Jobs) { Open = l => Open?.Invoke(l) };
        Show(null);
    }

    /// <summary>The list that has the operations; both show the same ones.</summary>
    internal JobList? Jobs { get; private set; }
    /// <summary>Shows what has come out of one.</summary>
    internal Action<JobLine>? Open { get; set; }
    /// <summary>The user wants a device to be found by its serial number, and maybe those after it too.</summary>
    internal Action<JobLine>? SerialWanted { get; set; }

    internal void Show(JobList? jobs)
    {
        if (jobs != Jobs)
        {
            if (Jobs != null) Jobs.Changed -= Fill;
            if (jobs != null) jobs.Changed += Fill;
            Jobs = jobs;
        }
        Fill();
    }

    private IReadOnlyList<JobLine> Lines => Jobs?.Lines ?? (IReadOnlyList<JobLine>)[];

    private void Fill()
    {
        var (active, over) = (Lines.Where(l => !l.IsOver).ToList(), Lines.Where(l => l.IsOver).Reverse().ToList());
        // What goes on is shown while it does, and how it ended after that. In between the user chooses.
        if (active.Count > 0 != _isBusy) (_isBusy, _isHistory) = (!_isBusy, _isBusy && over.Count > 0);
        // The same cards stay where they are, or a button would go away under the mouse.
        var wanted = _isHistory ? over : active;
        JobList.Fit(_shown, wanted);
        (ActiveButton.Content, HistoryButton.Content) = (active.Count == 0 ? "Active" : $"Active ({active.Count})", over.Count == 0 ? "History" : $"History ({over.Count})");
        foreach (var (b, isShown) in new[] { (ActiveButton, !_isHistory), (HistoryButton, _isHistory) }) b.IsOn = isShown;
        Empty.Text = wanted.Count > 0 ? "" : _isHistory ? "Nothing was done with devices yet." : "Nothing is done with devices now.";
        CancelAllButton.IsEnabled = active.Count > 0;
        ClearHistoryButton.IsEnabled = over.Count > 0;
    }

    private void ShowActive(object sender, RoutedEventArgs e) => SetHistory(false);
    private void ShowHistory(object sender, RoutedEventArgs e) => SetHistory(true);
    private void SetHistory(bool isHistory) { _isHistory = isHistory; Fill(); }

    private static JobLine? Of(object sender) => (sender as FrameworkElement)?.DataContext as JobLine;
    private void CancelOne(object sender, RoutedEventArgs e) { if (Of(sender) is { } line) Jobs?.Stop?.Invoke(line); }
    private void OpenOne(object sender, RoutedEventArgs e) { if (Of(sender) is { } line) Open?.Invoke(line); }
    private void CancelAll(object sender, RoutedEventArgs e) => Jobs?.StopThemAll();
    private void ClearHistory(object sender, RoutedEventArgs e) => Jobs?.ClearThoseOver();
    private void UseSerial(object sender, RoutedEventArgs e) { if (Of(sender) is { } line) SerialWanted?.Invoke(line); }
}
