using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>Finds devices and group addresses in the whole project.</summary>
public sealed partial class SearchView : UserControl
{
    internal const int Everything = 0, NeedsReview = 3, NeedsDownload = 4;

    private IReadOnlyList<SearchHit>? _all;
    private bool _isWaiting;

    public SearchView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) Fill(); };
    }

    /// <summary>All that can be found. It is asked for when somebody looks, and again after a change.</summary>
    internal Func<IReadOnlyList<SearchHit>>? Index { get; init; }
    /// <summary>The user wants to go to what was found.</summary>
    internal Action<SearchHit>? Visit { get; init; }
    /// <summary>Another line is chosen.</summary>
    internal Action? Chosen { get; init; }

    /// <summary>What the chosen line stands for.</summary>
    internal DomObject? Target => (Results.SelectedItem as SearchHit)?.Target;

    internal void Find(string text, int scope)
    {
        Scope.SelectedIndex = Math.Clamp(scope, 0, Scope.Items.Count - 1);
        Query.Text = text;
    }

    /// <summary>The project is another one now. Many changes that come one after the other are looked at once.</summary>
    internal void Renew()
    {
        _all = null;
        if (!IsVisible || _isWaiting) return;
        _isWaiting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _isWaiting = false; if (IsVisible) Fill(); });
    }

    private void Fill()
    {
        if (_all != null || Index == null) return;
        _all = Index();
        Filter();
    }

    private void Filter()
    {
        if (_all == null) return;
        var terms = Query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var previous = (Results.SelectedItem as SearchHit)?.Target;
        var matches = _all.Where(row => Scope.SelectedIndex switch
        {
            1 => row.Target is Device,
            2 => row.Target is GroupAddress,
            NeedsReview => row.Review,
            NeedsDownload => row.Pending,
            _ => true
        }).Where(row => terms.All(t => row.Terms.Contains(t, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        Results.ItemsSource = matches;
        Results.SelectedItem = matches.FirstOrDefault(row => row.Target == previous) ?? matches.FirstOrDefault();
        Found.Text = matches.Length == 0 ? "No matches. Try another scope or a shorter query." :
            $"{matches.Length} of {_all.Count} objects   /   {matches.Count(row => row.Review)} to review";
        VisitButton.IsEnabled = matches.Length > 0;
    }

    private void QueryChanged(object sender, TextChangedEventArgs e) => Filter();
    private void ScopeChanged(object sender, SelectionChangedEventArgs e) => Filter();

    private void ResultChosen(object sender, SelectionChangedEventArgs e)
    {
        VisitButton.IsEnabled = Results.SelectedItem != null;
        Chosen?.Invoke();
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            VisitClick(sender, e);
        }
        else if (e.Key == Key.Down && sender == Query && Results.SelectedItem != null)
        {
            e.Handled = true;
            Results.Focus();
            Results.CurrentItem = Results.SelectedItem;
        }
    }

    private void VisitRow(object sender, MouseButtonEventArgs e)
    {
        for (var v = e.OriginalSource as DependencyObject; v is Visual; v = VisualTreeHelper.GetParent(v))
            if (v is DataGridRow { Item: SearchHit hit }) { Visit?.Invoke(hit); return; }
    }

    private void VisitClick(object sender, RoutedEventArgs e) { if (Results.SelectedItem is SearchHit hit) Visit?.Invoke(hit); }
}
