using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>Public services of a trusted shell. The launcher owns the runtime.</summary>
public interface IShellServices : IProjectService, IApplicationService, ISelectionService,
    IBusService, ISessionService, IDisposable
{
    Settings Settings { get; }
    Func<Window?> Owner { get; set; }
    void SetCallbacks(IShellCallbacks? callbacks);
    /// <summary>Services for another window that shows the same project: with apps of its own, and with the same bus. Attach the project to them.</summary>
    IShellServices Beside();
    /// <summary>Another window has the project too. It stays open when it is closed here.</summary>
    bool IsShared { get; }
    /// <summary>The user works in this window now: what apps want from the program is for this one.</summary>
    void ComeToFront();
}

public interface IBusService
{
    BusStation Bus { get; }
}

public interface ISessionService
{
    SessionStore Sessions { get; }
}

public interface IProjectService
{
    Project? Project { get; }
    ProjectWorkspace? Workspace { get; }
    void Open(string file, string? password = null);
    void Attach(ProjectWorkspace workspace);
    void Save(string file);
    bool CanCloseProject();
    bool CloseProject();
    bool CloseProject(Func<bool> confirm);
    event Action? ProjectOpened;
    event Action? ProjectClosed;
}

public interface IApplicationService
{
    IReadOnlyList<AppPackage> Packages { get; }
    AppPackage Load(string path);
    IEnumerable<AppPackage> ForDevice(Device device);
    IRunningApp Start(AppPackage package);
    IRunningApp Start(AppPackage package, Action<IRunningApp> subscribe);
    void Activate(AppPackage? package);
    bool Close(AppPackage package);
    event Action<AppPackage>? Registered;
}

public interface ISelectionService
{
    IReadOnlyList<DomObject> Selection { get; }
    void Select(IEnumerable<DomObject> objects);
    event Action? SelectionChanged;
}

/// <summary>Optional navigation, catalog and bus callbacks supplied by a shell.</summary>
public interface IShellCallbacks
{
    bool Navigate(DomObject target);
    IEnumerable<ProjectWorkspace> Others { get; }
    IReadOnlyList<CatalogEntry> Library { get; }
    ProjectWorkspace Products(string file);
    bool AddProducts(IReadOnlyList<string> files);
    IBusStation? Bus { get; }
    void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from,
        Action<OnlineOperationState, string?> state, Action<uint> percent);
    void CancelOperations();
    void ShowTelegrams(string path, bool isReused, bool isReplaced);
}

internal sealed class ShellCallbacks(IShellCallbacks shell) : IHost
{
    public bool Navigate(DomObject target) => shell.Navigate(target);
    public IEnumerable<Model> Others => shell.Others.Select(w => w.Model);
    public IReadOnlyList<CatalogEntry> Library => shell.Library;
    public Model Products(string file) => shell.Products(file).Model;
    public bool AddProducts(IReadOnlyList<string> files) => shell.AddProducts(files);
    public IBusStation? Bus => shell.Bus;
    public void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from,
        Action<OnlineOperationState, string?> state, Action<uint> percent) =>
        shell.Operate(device, type, isWithGroups, task, from, state, percent);
    public void CancelOperations() => shell.CancelOperations();
    public void ShowTelegrams(string path, bool isReused, bool isReplaced) => shell.ShowTelegrams(path, isReused, isReplaced);
}

/// <summary>A shell view of a project or a product catalog. Attach transfers project ownership to the runtime.</summary>
public sealed class ProjectWorkspace
{
    private static readonly ConditionalWeakTable<Model, ProjectWorkspace> Views = new();
    internal Model Model { get; }
    internal static ProjectWorkspace Of(Model model) => Views.GetValue(model, m => new ProjectWorkspace(m));
    private ProjectWorkspace(Model model) => Model = model;
    public ProjectWorkspace(KnxProject file) : this(new Model(file)) => Views.Add(Model, this);
    public int Version => Model.Version;
    public XNamespace Ns => Model.Ns;
    public XElement Copy(XElement source, XElement installation, (string Old, string New)? renamed = null) =>
        Model.Copy(source, installation, renamed);
    /// <summary>Takes out of a device what was loaded into it, its serial number and its key, for it is another device now.</summary>
    public void Forget(XElement device) => Model.Forget(device);
    public XElement Container(XElement parent, string path) => Model.Container(parent, path);
    public KnxProject File => Model.File;
    public Root Root => Model.Root;
    public Project Project => Model.Project;
    public CultureInfo Language { get => Model.Language; set => Model.Language = value; }
    public DomObject? Find(string? id) => Model.Find(id);
    public T Wrap<T>(XElement element) where T : DomObject => Model.Wrap<T>(element);
    public DomObject? Wrap(XElement? element) => Model.Wrap(element);
    public IReadOnlyList<ComObjectInstanceRef> LinksTo(string id) => Model.LinksTo(id);
    public void Remove(IEnumerable<XElement> nodes) => Model.Remove(nodes);
    public void Edit(string name, Action edit) => Model.Edit(name, edit);
    public T Edit<T>(string name, Func<T> edit) => Model.Edit(name, edit);

    /// <summary>The programming button of this device is to be pressed now. Null when nobody waits for a button any more: the SDK has nothing that tells this.</summary>
    public event Action<Device?>? ButtonWanted;
    internal void Want(Device? device) => ButtonWanted?.Invoke(device);
}

/// <summary>Local project operations for trusted shells. These do not change the ETS SDK contracts.</summary>
public static class ShellProjectExtensions
{
    public static ProjectWorkspace Workspace(this DomObject item) => ProjectWorkspace.Of(item.Model);
    public static XElement Element(this DomObject item) => item.Xml;
    /// <summary>Whether it is still in the project. It may have been deleted together with what it was in.</summary>
    public static bool IsInProject(this DomObject item) => (item is ComObjectInstanceRef { Parent: { } device } ? device : item).Xml.Document != null;
    public static string? Read(this DomObject item, string path) => item.Read(path);
    public static void Set(this DomObject item, string path, object? value) => item.Set(path, value);
    public static void Edit(this DomObject item, string description, Action edit) => item.Edit(description, edit);
    /// <summary>Puts the links of a group object into another order. The first one is the one that it sends to.</summary>
    public static void ArrangeLinks(this ComObjectInstanceRef item, IReadOnlyList<GroupAddress> order) => item.Arrange(order);
    public static T Edit<T>(this DomObject item, string description, Func<T> edit) => item.Edit(description, edit);
    public static T Up<T>(this DomObject item) where T : class => item.Up<T>();
    public static void Touched(this DomObject item, string property) => item.Touched(property);
    public static void Begin(this Device device) => device.Begin();
    /// <summary>Tells the apps that the programming button of this device is to be pressed. They hear of it whoever has begun the operation.</summary>
    /// <param name="connection">The name of the connection to the bus.</param>
    public static void AskForButton(this Device device, OnlineOperationType type, string connection)
    {
        device.Workspace().Want(device);
        device.Model.Project.Tell(device, new OnlineOperationProgModeEventArgs { Device = device, OperationType = type, BusConnectionInfo = connection });
    }
    /// <summary>The button of this device was pressed, or somebody has given up.</summary>
    public static void WaitNoMore(this Device device) => device.Workspace().Want(null);
    public static XElement Container(this DomCollectionBase items) => items.Container();
    public static IEnumerable<T> Of<T>(this DomCollectionBase items) => items.OfType<T>();
    public static IReadOnlyDictionary<ushort, GroupAddress> GroupAddressesByNumber(this Installation installation) =>
        installation.ByAddress;
    /// <summary>Adds a group address with a number that is known to be free. Looking for a free one takes the longer the more there are.</summary>
    public static GroupAddress AddAt(this GroupRange range, string name, ushort address) =>
        range.GroupAddresses.AddAt(name.Length > 0 ? name : range.GroupAddresses.Unique("New group address"), address);
    public static IEnumerable<Device> DevicesBelow(this DomObject item) =>
        XmlNames.Select(item.Xml, "/DeviceInstance").Select(item.Model.Wrap<Device>);
    public static string ReferenceId(this ParameterInstanceRef parameter) => parameter.RefId;
    public static string ReferenceId(this ComObjectInstanceRef obj) => obj.RefId;
    public static string FormattedValue(this ParameterInstanceRef parameter) => parameter.DisplayValue;
    public static DomObject? ContainerOwner(this DomCollectionBase items) => items.Owner;
    public static Segment FirstSegment(this Line line) => line.MainSegment;
    public static string FormatAddress(this GroupAddressValue value, Knx.Ets.Common.Types.Enumerations.GroupAddressStyle style) =>
        value.ToString(style);
}
