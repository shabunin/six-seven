using System.Windows.Threading;
using Knx.Ets.Sdk.Project;
using SixSeven.Host;
using static VirtualDevices.ProjectDevices;

namespace VirtualDevices;

/// <summary>What the project has for a device.</summary>
/// <param name="Address">Empty for one that has none.</param>
/// <param name="Name">What the project calls it. When nobody has named it, that is its product.</param>
/// <param name="Product">What stands on the device itself.</param>
internal sealed record ProjectDevice(int Id, string Address, string Name, string Product, string Order)
{
    /// <summary>It is not known yet what it is.</summary>
    public bool IsWaiting { get; init; }
    /// <summary>The name of its application program.</summary>
    public string Program { get; init; } = "";
    /// <summary>Set for one that cannot be simulated: its mask, or nothing when it has no program.</summary>
    public string? Mask { get; init; }
    /// <summary>Why the project does not tell what it is.</summary>
    public string? Error { get; init; }
    /// <summary>There can be such a device on the line.</summary>
    public bool IsPossible => Mask == null && Error == null;
}

/// <summary>
/// Follows a project, and tells the simulation of all that changes there. It works on the thread of the project. The program of a device
/// can take a while to read, so a few are read at a time, and only when the user does nothing.
/// </summary>
internal sealed class ProjectWatch : IDisposable
{
    private readonly Project _project;
    private readonly Simulation _line;
    private readonly int _port;
    /// <summary>After so long the user gets a turn.</summary>
    private static readonly TimeSpan Turn = TimeSpan.FromMilliseconds(50);
    private readonly ProjectDevices _reader = new();
    private readonly DispatcherTimer _timer;
    /// <summary>What the devices were like when they were read the last time.</summary>
    private readonly Dictionary<int, string> _stamps = [];
    private readonly Dictionary<int, (string? Mask, string? Error, string Program)> _known = [];
    /// <summary>All that were ever in the project since it is followed.</summary>
    private readonly HashSet<int> _seen = [];
    private readonly List<Device> _waiting = [];
    private int? _version;
    private bool _isReading, _isOver;

    /// <param name="port">Where others find the devices over the network.</param>
    public ProjectWatch(Project project, Simulation line, int port)
    {
        (_project, _line, _port) = (project, line, port);
        // Not everything that changes is a step that can be undone.
        _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(0.5) };
        _timer.Tick += (_, _) => Look();
        project.Workspace().File.History.Changed += LookSoon;
        project.OnOnlineOperationsEvent += Hear;
    }

    public ProjectNames Names { get; private set; } = ProjectNames.None;
    /// <summary>In the order of their addresses. The list is made when somebody asks for it, for the project can be large.</summary>
    public IReadOnlyList<ProjectDevice> Devices => _devices ??= List();
    private IReadOnlyList<ProjectDevice>? _devices;
    /// <summary>There are other names, rooms or devices now, or it is known what one of them is.</summary>
    public event Action? Changed;

    public void Start()
    {
        _line.Open(FreeAddresses(), _port);
        Look();
        _timer.Start();
    }

    private Installation Installation => _project.DefaultInstallation;

    /// <summary>What those who come over the network are called: the last free addresses of the line where the first device is.</summary>
    private IReadOnlyList<ushort> FreeAddresses()
    {
        var used = Installation.AllDevices.Cast<Device>().Select(d => d.IndividualAddress).OfType<ushort>().ToHashSet();
        var line = (used.Count > 0 ? used.Min() : 0x1100) & 0xFF00;
        return [.. Enumerable.Range(0, 256).Select(i => (ushort)(line | 255 - i)).Where(a => !used.Contains(a)).Take(4)];
    }

    // The program tells it on the thread of the project.
    private void Hear(object? sender, EventArgs e) { if (e is OnlineOperationProgModeEventArgs { Device: { } d }) _line.Expect(NumberOf(d)); }

    /// <summary>Whoever has changed something can load it with the next click, and the names here are to be those that belong to it.</summary>
    private void LookSoon() => _timer.Dispatcher.BeginInvoke(DispatcherPriority.Background, Look);

    /// <summary>Looks whether something has changed.</summary>
    private void Look()
    {
        var version = _project.Workspace().Version;
        if (_isOver || version == _version) return;
        var isFirst = _version == null;
        _version = version;
        Names = ProjectNames.Read(Installation);
        var all = Installation.AllDevices.Cast<Device>().ToList();
        foreach (var id in _stamps.Keys.Except(all.Select(NumberOf)).ToList())
        {
            _stamps.Remove(id);
            _known.Remove(id);
            _line.Remove(id);
        }
        foreach (var d in all)
        {
            // When a project is closed without being saved, the numbers of its new devices are given again. Only of one that was loaded the project knows the serial number.
            if (_seen.Add(NumberOf(d)) && !isFirst && d.SerialNumber == null) _line.Forget(NumberOf(d));
            var stamp = StampOf(d);
            if (_stamps.GetValueOrDefault(NumberOf(d)) == stamp) continue;
            _stamps[NumberOf(d)] = stamp;
            if (!_waiting.Contains(d)) _waiting.Add(d);
        }
        Tell();
        ReadLater();
    }

    /// <summary>It is another one when something has changed that the simulation has to know.</summary>
    private string StampOf(Device d)
    {
        // The program takes note of every change of the parameters, the links and the flags. Names of channels are only names.
        var e = d.Element();
        var channels = e.Elements().Where(c => c.Name.LocalName == "ChannelInstances").SelectMany(c => c.Elements()).Select(c => $"{c}");
        return string.Join('\n', new[] { "LastModified", "Name", "ProductRefId", "Hardware2ProgramRefId", "SerialNumber" }.Select(n => (string?)e.Attribute(n)).Append($"{d.IndividualAddress}").Append(_project.Workspace().Language.Name).Concat(channels));
    }

    private IReadOnlyList<ProjectDevice> List() => [.. Installation.AllDevices.Cast<Device>().OrderBy(d => d.IndividualAddress ?? int.MaxValue).Select(d =>
    {
        var isKnown = _known.TryGetValue(NumberOf(d), out var known);
        var (product, order) = (d.Product?.Text ?? "", d.Product?.OrderNumber ?? "");
        return new ProjectDevice(NumberOf(d), d.IndividualAddress is { } a ? SixSeven.Virtual.Address.Individual(a) : "", d.Name is { Length: > 0 } name ? name : product, product != "" ? product : order, order)
            { IsWaiting = !isKnown, Program = known.Program ?? "", Mask = known.Mask, Error = known.Error };
    })];

    private void Tell()
    {
        _devices = null;
        Changed?.Invoke();
    }

    private void ReadLater()
    {
        if (_isReading || _waiting.Count == 0) return;
        _isReading = true;
        _timer.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _isReading = false;
            for (var end = DateTime.UtcNow + Turn; !_isOver && _waiting.Count > 0 && DateTime.UtcNow < end;)
            {
                var d = _waiting[0];
                _waiting.RemoveAt(0);
                // It may be gone by now.
                if (d.IsInProject()) Read(d);
            }
            if (!_isOver) ReadLater();
        });
    }

    private void Read(Device d)
    {
        var before = _known.TryGetValue(NumberOf(d), out var known);
        var now = (Mask: (string?)null, Error: (string?)null, Program: "");
        try
        {
            now.Mask = ProjectDevices.Hindrance(d);
            now.Program = d.Hardware2Program?.ApplicationProgram?.Name ?? "";
            if (_reader.Read(d) is { } info) _line.Put(info); else _line.Remove(NumberOf(d));
        }
        // Product data can be broken in many ways, and all other devices are there still.
        catch (Exception e) { now.Error = e.Message; _line.Remove(NumberOf(d)); }
        _known[NumberOf(d)] = now;
        if (!before || known != now) Tell();
    }

    public void Dispose()
    {
        _isOver = true;
        _timer.Stop();
        _project.Workspace().File.History.Changed -= LookSoon;
        _project.OnOnlineOperationsEvent -= Hear;
    }
}
