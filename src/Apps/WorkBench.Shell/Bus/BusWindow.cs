using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Shows what comes from the bus line by line, for as long as it takes. Closing it stops the work.</summary>
internal sealed class BusWindow : DialogWindow, IBusAnswers
{
    private readonly CancellationTokenSource _over = new();
    private readonly TaskCompletionSource<string?> _ended = new();
    private readonly (string Header, double Width)[] _columns;
    private readonly TextBlock _state = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button _close = new PushButton { IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0), Content = "Stop" };

    /// <param name="work">Is done apart from the window; it may say what it has found from there.</param>
    public BusWindow(Window owner, string title, double width, (string Header, double Width)[] columns, Func<BusWindow, CancellationToken, Task<string>> work)
    {
        (Title, Owner, Width, Height, WindowStartupLocation, ShowInTaskbar, _columns) = (title, owner, Looks.Grow(width), Looks.Grow(460), WindowStartupLocation.CenterOwner, false, columns);
        Resources.MergedDictionaries.Add(ListLooks.Lists);
        var panel = new DockPanel { Margin = new Thickness(8) };
        var below = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var copy = new PushButton { Content = "_Copy", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        copy.Click += (_, _) => Clipboard.SetText(AsText);
        _close.Click += (_, _) => Close();
        foreach (var b in new[] { _close, copy }) { DockPanel.SetDock(b, Dock.Right); below.Children.Add(b); }
        below.Children.Add(_state);
        DockPanel.SetDock(below, Dock.Bottom);
        panel.Children.Add(below);
        var view = new GridView();
        for (var i = 0; i < columns.Length; i++) view.Columns.Add(new GridViewColumn { Header = columns[i].Header, Width = Looks.Grow(columns[i].Width), DisplayMemberBinding = new Binding($"[{i}]") });
        panel.Children.Add(new ListView { View = view, ItemsSource = Lines, BorderThickness = new(1) });
        Content = panel;
        Closed += (_, _) => { _over.Cancel(); _ended.TrySetCanceled(); };
        Loaded += async (_, _) =>
        {
            string end;
            string? error = null;
            try { end = await Task.Run(() => work(this, _over.Token)); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is BusException or ValueException) { end = error = e.Message; }
            catch (Exception e) { Log.Write("Bus", "ERROR", $"{e}"); end = error = e.Message; }
            IsOver = true;
            _state.Text = end;
            _close.Content = "Close";
            _ended.TrySetResult(error);
        };
    }

    public ObservableCollection<Pick> Lines { get; } = [];
    public bool IsOver { get; private set; }
    /// <summary>Tells when the work is done: null, or why it could not be; it is canceled with the window.</summary>
    public Task<string?> Ended => _ended.Task;
    /// <summary>Raised with each thing that is told, on any thread.</summary>
    public event Action? Told;
    public string State => _state.Text;
    public string AsText => string.Join(Environment.NewLine, Lines.Select(l => string.Join("\t", _columns.Select((_, i) => l[i])).TrimEnd()).Prepend(Title));

    /// <summary>Adds a line, from any thread.</summary>
    public void Add(params string[] cells) => Dispatcher.BeginInvoke(() => Lines.Add(new(cells, cells)));
    public void Insert(ushort address, params string[] cells) => Dispatcher.BeginInvoke(() => DiagnosticPage.Put(Lines, address, cells));
    public void Tell(string state)
    {
        Told?.Invoke();
        Dispatcher.BeginInvoke(() => { if (!IsOver) _state.Text = state; });
    }
}
