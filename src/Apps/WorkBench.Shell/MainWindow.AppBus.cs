using System.Windows;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

// What apps want the program to do with devices. They may ask from any thread; one thing is done after the other.
public sealed partial class ProjectView
{
    /// <summary>Something that is to be done with a device.</summary>
    /// <param name="Task">What is to be loaded, when it is that.</param>
    /// <param name="From">The address that the device has now, when it gets another.</param>
    private sealed record Operation(Device Device, OnlineOperationType Type)
    {
        public DeviceTask? Task { get; init; }
        public ushort? From { get; init; }
        public bool IsWithGroups { get; init; }
        /// <summary>For a master reset: who has answered at the address of each device that is reset in the same round, or why that is not known.</summary>
        public Dictionary<Device, (DeviceIdentity? Who, string? Error)>? Round { get; init; }
        public Action<OnlineOperationState, string?>? State { get; init; }
        public Action<uint>? Percent { get; init; }
        public CancellationTokenSource Over { get; } = new();
        public JobLine? Line { get; set; }
        public BusLink? Connection { get; set; }
        public ushort? Destination { get; set; }
        /// <summary>Where the result is shown, when the device is compared.</summary>
        public CompareWindow? Compared { get; set; }
        /// <summary>Finds the device by its serial number, when it waits for the button of it.</summary>
        public Action? UseSerial { get; set; }
        // An app that fails when it is told something must not stop the others.
        public void Tell(OnlineOperationState state, string? error = null) => ProjectView.Tell(() => State?.Invoke(state, error));
    }

    private (Window Window, BusView View)? _shown;

    IBusStation? IShellCallbacks.Bus => Bus;

    void IShellCallbacks.Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent) =>
        Dispatcher.BeginInvoke(() => Begin(new(device, type) { Task = task, From = from, IsWithGroups = isWithGroups, State = state, Percent = percent }));

    void IShellCallbacks.CancelOperations() => Dispatcher.BeginInvoke(() =>
    {
        foreach (var o in _operations.ToList()) Stop(o.Line!);
        if (_operating is { } now) Stop(now);
    });

    private static void Tell(Action what)
    {
        try { what(); } catch (Exception e) when (e is not OutOfMemoryException) { Log.Write("App", "ERROR", $"{e}"); }
    }

    // A queued operation must never follow an edited address or a replacement connection.
    private void ValidateTarget(Operation operation)
    {
        if (_model == null || operation.Device.Workspace() != _model || operation.Device.Element().Document == null)
            throw new BusException("The selected device is no longer in this project.");
        if (operation.Destination != operation.Device.IndividualAddress)
            throw new BusException("The device address changed while waiting. Check it again.");
        if (Bus.Info is { IsOn: true, ListensOnly: true }) throw BusInfo.OnlyListening();
        if (operation.Connection == null || Bus.Link != operation.Connection || !Bus.Info.CanSend)
            throw new BusException("The connection changed or cannot send requests. Check the bus again.");
    }

    private async void RunOperations()
    {
        var together = _together;
        together.Operator = this;
        while (_operations.Count > 0 && together == _together)
        {
            var o = _operations[0];
            _operations.RemoveAt(0);
            _operating = o;
            o.Line!.IsRunning = true;
            o.Tell(OnlineOperationState.Running);
            IDisposable? turn = null;
            try
            {
                ValidateTarget(o);
                // Someone else in the session, or an agent, may work with devices just now.
                if (o.Task != null || o.Type == OnlineOperationType.ResetDevice) turn = await Bus.Begin(DeedOf(o), $"{o.Line.What} {o.Line.Address}", o.Over.Token);
                var text = o.Task is { } task ? await Run(o, task) : o.Type == OnlineOperationType.ResetDevice ? await Restart(o) : await Inform(o);
                End(o, OnlineOperationState.Finished, text);
            }
            catch (OperationCanceledException) { End(o, OnlineOperationState.Canceled, "Stopped"); }
            catch (Exception e) when (e is BusException or DownloadException or ValueException) { End(o, OnlineOperationState.Failed, e.Message, e.Message); }
            catch (Exception e) when (e is not OutOfMemoryException) { Log.Write("Bus", "ERROR", $"{e}"); End(o, OnlineOperationState.Failed, e.Message, e.Message); }
            finally { turn?.Dispose(); }
        }
        (together.Operating, together.Operator) = (null, null);
        if (together.Operations.Count == 0) together.WantsSerials = false;
        // This window was closed in the meantime. Another one that has the project goes on.
        else together.Views[0].RunOperations();
        UpdatePageTabs();
    }

    private static BusDeed DeedOf(Operation o) => o.Task is { } task ? DeviceJob.DeedOf(task) : BusDeed.Reset;

    /// <summary>Shows what a device tells of itself, as an app wants it.</summary>
    private async Task<string> Inform(Operation o)
    {
        if (DeviceInfo((ushort)(o.Device.IndividualAddress ?? throw new BusException("The device has no address.")), o.IsWithGroups) is not { } window) throw new BusException("There is no project.");
        // How much a device will tell is not known before; it is about this many things.
        const int about = 20;
        var told = 0;
        window.Told += () => Dispatcher.BeginInvoke(() => Tell(() => o.Percent?.Invoke((uint)Math.Min(99, ++told * 100 / about))));
        using var stop = o.Over.Token.Register(() => Dispatcher.BeginInvoke(window.Close));
        return await window.Ended is { } error ? throw new BusException(error) : "";
    }

    private async Task<string> Restart(Operation o)
    {
        var link = Bus.Link ?? throw new BusException("There is no connection to the bus.");
        var address = (ushort)(o.Device.IndividualAddress ?? throw new BusException("The device has no address."));
        if (o.Round != null) return await Reset(o, link, address);
        await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
        await d.Restart(o.Over.Token);
        return "It starts again";
    }

    void IShellCallbacks.ShowTelegrams(string path, bool isReused, bool isReplaced) => Dispatcher.Invoke(() =>
    {
        if (isReused && _shown is { } shown)
        {
            if (isReplaced) shown.Window.Content = shown.View = RecordView();
            shown.View.ShowRecord(BusRecord.Load(path), _model);
            shown.Window.Title = Path.GetFileName(path);
            shown.Window.Activate();
            _shown = shown;
            return;
        }
        var window = ShowTelegrams(path);
        _shown = (window, (BusView)window.Content);
        window.Closed += (_, _) => { if (_shown?.Window == window) _shown = null; };
    });
}
