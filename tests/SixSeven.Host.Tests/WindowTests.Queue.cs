using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

// What is done with devices is a queue, and its order is up to the user.
public partial class WindowTests
{

    /// <summary>The first thing waits for a button that nobody presses, and five others wait for their turn.</summary>
    /// <param name="work">Gets the names of those that have begun, in this order.</param>
    private void WithQueue(Action<List<string>> work) => WithBus((bus, at) =>
    {
        bus.Devices[0].IsProgramming = false;
        var begun = new List<string>();
        var devices = _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().OrderBy(d => d.Address).ToList();
        void Add(int device, OnlineOperationType type, DeviceTask? task = null) => ((IShellCallbacks)_window).Operate(devices[device], type, false, task, null, (_, _) => { }, _ => { });
        ((System.Collections.Specialized.INotifyCollectionChanged)_window.Jobs.Lines).CollectionChanged += (_, e) =>
        {
            if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add) return;
            foreach (JobLine l in e.NewItems!) l.PropertyChanged += (_, p) => { if (p.PropertyName == nameof(JobLine.IsRunning) && l.IsRunning) begun.Add(NameOf(l)); };
        };
        // There is room for all of them.
        _frame.Height = 1000;
        Click(_window.SidebarOpsBtn);
        Add(1, OnlineOperationType.LoadDevice, DeviceTask.Address);
        Add(0, OnlineOperationType.DeviceInfo);
        Add(0, OnlineOperationType.ResetDevice);
        Add(0, OnlineOperationType.CompareDevice, DeviceTask.Compare);
        Add(1, OnlineOperationType.DeviceInfo);
        Add(1, OnlineOperationType.ResetDevice);
        Until(() => _window.Jobs.Lines is [{ WaitsForButton: true }, _, _, _, _, _]);
        Settle();
        Assert.Equal("address 2, info 1, restart 1, compare 1, info 2, restart 2", Queue);
        work(begun);
    });

    private static string NameOf(JobLine l) => $"{l.What.Replace("Download individual ", "", StringComparison.Ordinal).Replace("Device info", "info", StringComparison.Ordinal).Split(' ')[0].ToLowerInvariant()} {l.Address[^1]}";
    private string Queue => string.Join(", ", _window.Jobs.Lines.Where(l => !l.IsOver).Select(NameOf));
    private JobLine InQueue(string name) => _window.Jobs.Lines.Single(l => !l.IsOver && NameOf(l) == name);

    private ItemsControl Cards => _window.SidebarOperations.Cards;
    private FrameworkElement CardOf(string name) => (FrameworkElement)Cards.ItemContainerGenerator.ContainerFromItem(InQueue(name));
    /// <summary>The upper edge of a card or a row: whoever is dropped here comes before it.</summary>
    private static Point Above(FrameworkElement e) => e.PointToScreen(new(e.ActualWidth / 2, 4));
    private static Point Under(FrameworkElement e) => e.PointToScreen(new(e.ActualWidth / 2, e.ActualHeight - 4));

    /// <summary>Lets the first one go, and waits for the rest.</summary>
    private void EndQueue()
    {
        _window.Jobs.Stop!(_window.Jobs.Lines.Single(l => l.IsRunning));
        Until(() => _window.Jobs.Lines.All(l => l.IsOver), 3000);
    }

    [Fact]
    public void What_waits_is_dragged_to_another_place_in_the_queue() => WithQueue(begun =>
    {
        CaptureDemo(_frame, "queue-before");
        Assert.Equal(6, Cards.Items.Count);
        Drag(Place(CardOf("restart 2")), Above(CardOf("info 1")));
        Assert.Equal("address 2, restart 2, info 1, restart 1, compare 1, info 2", Queue);
        // The cards show the same order.
        Assert.Equal(Queue, string.Join(", ", Cards.Items.OfType<JobLine>().Select(NameOf)));
        Drag(Place(CardOf("info 1")), Under(CardOf("compare 1")));
        Assert.Equal("address 2, restart 2, restart 1, compare 1, info 1, info 2", Queue);

        // Nothing gets before the one that is done now, and that one stays where it is.
        Drag(Place(CardOf("compare 1")), Above(CardOf("address 2")));
        Assert.Equal("address 2, compare 1, restart 2, restart 1, info 1, info 2", Queue);
        Drag(Place(CardOf("address 2")), Under(CardOf("restart 1")));
        Assert.Equal("address 2, compare 1, restart 2, restart 1, info 1, info 2", Queue);

        // With Escape it was not meant.
        Drag(Place(CardOf("info 2")), Above(CardOf("compare 1")), before: () =>
        {
            Assert.Equal("address 2, info 2, compare 1, restart 2, restart 1, info 1", Queue);
            CaptureDemo(_frame, "queue-dragged");
            Press(Escape);
        });
        Assert.Equal("address 2, compare 1, restart 2, restart 1, info 1, info 2", Queue);

        // And so they are done.
        EndQueue();
        Assert.Equal(["address 2", "compare 1", "restart 2", "restart 1", "info 1", "info 2"], begun);
    });

    /// <summary>There are more cards than fit. The list goes on while the mouse is held at its edge.</summary>
    [Fact]
    public void A_card_is_dragged_to_a_place_that_is_out_of_sight() => WithQueue(begun =>
    {
        _frame.Height = 700;
        Settle();
        Assert.False(Sees("Restart device") && Sees("Compare device"));
        var list = (FrameworkElement)VisualTreeHelper.GetParent(Cards);
        Drag(Place(CardOf("info 1")), Under(Around<ScrollViewer>(list)), before: () =>
        {
            for (var i = 0; i < 200 && !Queue.EndsWith("info 1", StringComparison.Ordinal); i++) Settle(20);
        });
        Assert.Equal("address 2, restart 1, compare 1, info 2, restart 2, info 1", Queue);
        EndQueue();
        Assert.Equal("info 1", begun[^1]);
    });

    private static T Around<T>(DependencyObject what) where T : DependencyObject
    {
        while (what is not T) what = VisualTreeHelper.GetParent(what);
        return (T)what;
    }

    [Fact]
    public void A_card_has_a_menu_for_its_place_in_the_queue() => WithQueue(begun =>
    {
        MenuItem Entry(string card, string text)
        {
            // A menu that closes is on the screen for a moment longer.
            Settle(400);
            Click(CardOf(card), button: 1);
            Settle();
            return Roots().SelectMany(Below).OfType<MenuItem>().Single(i => i.IsVisible && i.Role != MenuItemRole.TopLevelHeader && ((string)i.Header).Replace("_", "", StringComparison.Ordinal) == text);
        }
        var next = Entry("compare 1", "Move to Top");
        Settle(400);
        CaptureMenu((ContextMenu)next.Parent, "queue-menu");
        Click(next);
        Settle();
        Assert.Equal("address 2, compare 1, info 1, restart 1, info 2, restart 2", Queue);
        Assert.Equal((false, false), (Entry("compare 1", "Move to Top").IsEnabled, Entry("compare 1", "Move Up").IsEnabled));
        Click(Entry("compare 1", "Move Down"));
        Settle();
        Assert.Equal("address 2, info 1, compare 1, restart 1, info 2, restart 2", Queue);
        Click(Entry("info 1", "Move to Bottom"));
        Settle();
        Assert.Equal("address 2, compare 1, restart 1, info 2, restart 2, info 1", Queue);
        // One of them is not wanted any more. The others stay.
        Click(Entry("info 2", "Cancel"));
        Settle();
        Assert.Equal("address 2, compare 1, restart 1, restart 2, info 1", Queue);
        // What is done now has no other place.
        Assert.False(Entry("address 2", "Move to Bottom").IsEnabled);
        Press(Escape);
        Settle(400);

        // The keys do the same, and stay with the card.
        Below(CardOf("restart 2")).OfType<System.Windows.Controls.Primitives.ButtonBase>().First(b => b.IsVisible).Focus();
        Press(UpKey, true);
        Press(UpKey, true);
        Assert.Equal("address 2, restart 2, compare 1, restart 1, info 1", Queue);
        Press(DownKey, true);
        Assert.Equal("address 2, compare 1, restart 2, restart 1, info 1", Queue);
        Press(Delete);
        Assert.Equal("address 2, compare 1, restart 1, info 1", Queue);
        // Without Ctrl they go from card to card. The one that is done now is not ended by a key.
        Press(UpKey);
        Press(UpKey);
        Press(UpKey);
        Press(Delete);
        Assert.Equal("address 2, compare 1, restart 1, info 1", Queue);
        // The device itself was never meant.
        Assert.Equal(2, _window.Model!.Project.DefaultInstallation.AllDevices.Count);
        EndQueue();
        Assert.Equal(["address 2", "compare 1", "restart 1", "info 1"], begun);
    });

    /// <summary>The next one begins as soon as it can, and does not ask whether somebody holds it.</summary>
    [Fact]
    public void A_card_may_begin_while_it_is_dragged() => WithQueue(begun =>
    {
        var line = InQueue("info 2");
        Drag(Place(CardOf("info 2")), Above(CardOf("info 1")), before: () =>
        {
            Assert.Equal(("address 2, info 2, info 1, restart 1, compare 1, restart 2", true), (Queue, line.IsHeld));
            EndQueue();
        });
        Assert.False(line.IsHeld);
        Assert.Equal(["address 2", "info 2", "info 1", "restart 1", "compare 1", "restart 2"], begun);
    });

    /// <summary>There is one queue for all windows of a project, so another one can put into order what was begun here.</summary>
    [Fact]
    public void The_queue_is_put_into_order_from_another_window() => WithQueue(begun =>
    {
        var first = _window;
        _window.NewWorkTab();
        Settle();
        var second = Pull(_window.Work[1]).Current;
        _frame = second.Frame;
        _frame.Height = 1000;
        Click(second.SidebarOpsBtn);
        Settle();
        Assert.Same(second, _window);
        Drag(Place(CardOf("restart 2")), Above(CardOf("info 1")));
        Assert.Equal("address 2, restart 2, info 1, restart 1, compare 1, info 2", string.Join(", ", first.SidebarOperations.Cards.Items.Cast<JobLine>().Select(NameOf)));
        EndQueue();
        Assert.Equal(["address 2", "restart 2", "info 1", "restart 1", "compare 1", "info 2"], begun);
    });

    [Fact]
    public void Several_lines_of_the_queue_are_moved_together() => WithQueue(begun =>
    {
        Menu("View", "Pending O_perations");
        var view = _window.WorkPanels.Single(p => p.Jobs != null).Jobs!;
        ListViewItem Row(string name) => (ListViewItem)view.Jobs.ItemContainerGenerator.ContainerFromItem(InQueue(name));
        void Choose(params string[] names) { view.Jobs.SelectedItems.Clear(); foreach (var n in names) view.Jobs.SelectedItems.Add(InQueue(n)); Row(names[0]).Focus(); Settle(); }
        string Chosen() => string.Join(", ", view.Jobs.SelectedItems.OfType<JobLine>().OrderBy(_window.Jobs.Lines.IndexOf).Select(NameOf));

        Choose("compare 1", "restart 2");
        Press(UpKey, true);
        Assert.Equal(("address 2, info 1, compare 1, restart 1, restart 2, info 2", "compare 1, restart 2"), (Queue, Chosen()));
        Press(UpKey, true);
        Press(UpKey, true);
        // The first one has nothing before it any more, and the other has come up to it.
        Assert.Equal(("address 2, compare 1, restart 2, info 1, restart 1, info 2", "compare 1, restart 2"), (Queue, Chosen()));
        CaptureDemo(_frame, "queue-panel");
        Press(DownKey, true);
        Assert.Equal("address 2, info 1, compare 1, restart 2, restart 1, info 2", Queue);

        Drag(Place(Row("info 2")), Above(Row("compare 1")));
        Assert.Equal("address 2, info 1, info 2, compare 1, restart 2, restart 1", Queue);

        // Only those that are chosen are taken out.
        Choose("info 2", "restart 2");
        Press(Delete);
        Assert.Equal("address 2, info 1, compare 1, restart 1", Queue);
        Assert.Equal(["Not started", "Not started"], _window.Jobs.Lines.Where(l => l.IsOver).Select(l => l.State));
        EndQueue();
        Assert.Equal(["address 2", "info 1", "compare 1", "restart 1"], begun);
    });
}
