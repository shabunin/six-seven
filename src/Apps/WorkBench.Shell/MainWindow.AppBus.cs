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
    /// <param name="Device">Null when the project does not have it. Then it can only be asked what it is.</param>
    /// <param name="Task">What is to be loaded, when it is that.</param>
    /// <param name="From">The address that the device has now, when it gets another.</param>
    private sealed record Operation(Device? Device, OnlineOperationType Type)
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
        /// <summary>Where the device is on the bus.</summary>
        public ushort? Destination { get; set; }
        /// <summary>Nothing is changed in the device, nor in the project.</summary>
        public bool IsOnlyLooking => Type == OnlineOperationType.DeviceInfo;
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
        Dispatcher.BeginInvoke(() =>
        {
            Begin(new(device, type) { Task = task, From = from, IsWithGroups = isWithGroups, State = state, Percent = percent });
            // What the device tells is for the user, and it is found there.
            if (type == OnlineOperationType.DeviceInfo) ShowProgress();
        });

    void IShellCallbacks.CancelOperations() => Dispatcher.BeginInvoke(() =>
    {
        foreach (var o in _operations.ToList()) _together.Stop(o.Line!);
        if (_operating is { } now) Stop(now);
    });

    private static void Tell(Action what)
    {
        try { what(); } catch (Exception e) when (e is not OutOfMemoryException) { Log.Write("App", "ERROR", $"{e}"); }
    }

    // A queued operation must never follow an edited address or a replacement connection.
    private void ValidateTarget(Operation operation)
    {
        if (_model == null || operation.Device is { } device && (device.Workspace() != _model || device.Element().Document == null))
            throw new BusException("The selected device is no longer in this project.");
        if (operation.Device != null && operation.Destination != operation.Device.IndividualAddress)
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
                if (!o.IsOnlyLooking) turn = await Bus.Begin(DeedOf(o), $"{o.Line.What} {o.Line.Address}", o.Over.Token);
                var text = o.Task is { } task ? await RunOpened(o, task) : o.Type == OnlineOperationType.ResetDevice ? await Restart(o) : await Inform(o);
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

    private const string NoAddress = "The device has no address.";

    /// <summary>Has a device tell what it is.</summary>
    private async Task<string> Inform(Operation o)
    {
        var (link, line) = (Bus.Link ?? throw new BusException("There is no connection to the bus."), o.Line!);
        var read = DeviceWork(o.Destination ?? throw new BusException(NoAddress), o.IsWithGroups);
        // How much a device will tell is not known before; it is about this many things.
        const int about = 20;
        var told = 0;
        var progress = new Told(what => Dispatcher.BeginInvoke(() =>
        {
            if (line.IsOver || o.Over.IsCancellationRequested) return;
            (line.State, line.Percent) = ($"Reads: {what}", Math.Min(99, ++told * 100 / about));
            Tell(() => o.Percent?.Invoke((uint)line.Percent));
        }));
        line.Answer = await Task.Run(() => read(link, progress, o.Over.Token));
        return line.Answer.Groups is { Length: > 0 } groups ? groups : "Finished";
    }

    /// <summary>Opens what a device has told of itself.</summary>
    private void ShowAnswer(JobLine line)
    {
        if (line.Answer is { } answer) new SheetsWindow(Frame, answer.Title, answer.Document).Show();
    }

    private async Task<string> Restart(Operation o)
    {
        var link = Bus.Link ?? throw new BusException("There is no connection to the bus.");
        var address = o.Destination ?? throw new BusException(NoAddress);
        if (o.Round != null) return await Reset(o, link, address);
        await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
        await d.Restart(o.Over.Token);
        return "It starts again";
    }

    void IShellCallbacks.ShowTelegrams(string path, bool isReused, bool isReplaced) => Dispatcher.Invoke(() =>
    {
        if (isReused && _shown is { } shown)
        {
            if (isReplaced) { shown.View.Close(); shown.Window.Content = shown.View = RecordView(); }
            shown.View.ShowRecord(BusRecord.Read(path), _model);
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
