// What the SDK of ETS 4 and ETS 5 had and that of ETS 6 has no more. Apps made for those versions refer to
// it: names and signatures are those of their references, see tools/AppCheck.

using System.Collections;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.MasterData;

namespace Knx.Ets.Sdk.Project
{
    /// <summary>Group addresses that the coupler of a line lets through although no device of the line has them.</summary>
    public sealed partial class AdditionalGroupAddressCollection : DomObject, IEnumerable<ushort>
    {
        internal AdditionalGroupAddressCollection() { }
        private List<(System.Xml.Linq.XElement Element, ushort Address)> All =>
            [.. XmlNames.Select(Xml, "AdditionalGroupAddresses/GroupAddress").Select(e => (e, (ushort?)(int?)e.Attribute("Address") ?? 0))];
        public int Count => All.Count;
        public ushort this[int index] => All[index].Address;
        public Line Parent => (Line)Owner!;
        public void Add(ushort address) => Add([address]);
        public void Add(IEnumerable<ushort> addresses) => Edit("Line.AdditionalGroupAddresses", () =>
        {
            var to = Model.Container(Xml, "AdditionalGroupAddresses");
            foreach (var a in addresses.Except(this).ToList()) to.Add(new System.Xml.Linq.XElement(Model.Ns + "GroupAddress", new System.Xml.Linq.XAttribute("Address", a)));
        });
        public void Delete(ushort address) => Delete([address]);
        public void Delete(IEnumerable<ushort> addresses) => Edit("Line.AdditionalGroupAddresses", () =>
        {
            foreach (var a in All.Where(a => addresses.Contains(a.Address))) a.Element.Remove();
        });
        public IEnumerator<ushort> GetEnumerator() => All.Select(a => a.Address).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed partial class Line
    {
        public bool DomainAddressIsChecked { get => Get<bool>("DomainAddressIsChecked"); set => Set("DomainAddressIsChecked", value); }
    }

    // What these mean is known from their names only. An app loads that has them somewhere, and hears which one is missing when it asks.
    public sealed partial class Device
    {
        public bool IsSecurityUsed => throw SdkGap.Missing("Device.IsSecurityUsed");
        public string LoadedDeviceAuthenticationCode => throw SdkGap.Missing("Device.LoadedDeviceAuthenticationCode");
        public string LoadedDeviceManagementPassword => throw SdkGap.Missing("Device.LoadedDeviceManagementPassword");
        public byte? RoleAddress => throw SdkGap.Missing("Device.RoleAddress");
        public string RoleRefId => throw SdkGap.Missing("Device.RoleRefId");
    }
}

namespace Knx.Ets.Sdk
{
    public sealed partial class Root
    {
        // Here is no database that could be copied.
        public bool BackupDatabase() => throw SdkGap.Missing("Root.BackupDatabase");
        public bool BackupDatabase(string file) => throw SdkGap.Missing("Root.BackupDatabase");
        public bool BackupDatabase(FileInfo file) => throw SdkGap.Missing("Root.BackupDatabase");
    }
}

namespace Knx.Ets.Sdk.UndoRedo
{
    public sealed partial class UndoManager
    {
        /// <summary>Changes can always be undone here. It is not known what an app has to expect that turns this off.</summary>
        public bool Enabled { get => true; set { if (!value) throw SdkGap.Missing("UndoManager.Enabled = false"); } }
    }
}

namespace Knx.Ets.Sdk.Network
{
    public partial class DeviceDescriptor
    {
        public bool Has4ByteAssociationTableEntries => throw SdkGap.Missing("DeviceDescriptor.Has4ByteAssociationTableEntries");
    }
}

namespace Knx.Ets.Sdk.PlugIn
{
    // Plug-ins that take part in a download. No download asks them here, so only the names are there.
    public abstract class DownloadPluginBase
    {
        private protected DownloadPluginBase(Product.ApplicationProgram program, Project.Device? device) => (ApplicationProgram, Device, Logger) = (program, device!, new(GetType()));
        public Product.ApplicationProgram ApplicationProgram { get; }
        public Project.Device Device { get; }
        public Logger Logger { get; }
        public DownloadProcedure CreateStandardImage(Network.DeviceAccessType access, LoadDeviceOptions options) => throw SdkGap.Missing("DownloadPluginBase.CreateStandardImage");
    }

    public abstract class SinglePassDownloadPluginBase : DownloadPluginBase
    {
        protected SinglePassDownloadPluginBase(Project.Device device, object context) : base(device.Hardware2Program.ApplicationProgram, device) { }
        protected SinglePassDownloadPluginBase(Product.ApplicationProgram applicationProgram, object context) : base(applicationProgram, null) { }
    }

    /// <summary>Its values are not known.</summary>
    [Flags]
    public enum UiPlugInCapabilities { None = 0 }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class UiPlugInInfoAttribute(UiPlugInCapabilities capabilities) : Attribute
    {
        public UiPlugInCapabilities Capabilities { get; } = capabilities;
    }
}

namespace Knx.Ets.Sdk.Product
{
    public abstract partial class ParameterType
    {
        public string Plugin => Get<string>("Plugin");
    }

    public sealed partial class ComObjectRef
    {
        public string VisibleDescription => Get<string>("VisibleDescription");
    }

    public sealed partial class Baggage
    {
        public bool InstallOnImport => Get<bool>("InstallOnImport");
        public bool GroupAddress16BitEnabled => throw SdkGap.Missing("Baggage.GroupAddress16BitEnabled");
    }

    public sealed partial class Hardware
    {
        public bool RuntimeUnidirectional => Hardware2Programs.Of<Hardware2Program>().Any(p => p.RuntimeUnidirectional);
    }
}

namespace Knx.Ets.Sdk.LoadControls
{
    public sealed partial class LoadImageProp
    {
        public byte PropId => (byte)PropertyIdentifier;
    }
}

namespace Knx.Ets.Sdk.Properties
{
    // Notes for an analyzer of code, which ended up in the references of an app.
    [AttributeUsage(AttributeTargets.All)]
    public sealed class NotNullAttribute : Attribute;

    [AttributeUsage(AttributeTargets.All)]
    public sealed class StringFormatMethodAttribute(string formatParameterName) : Attribute
    {
        public string FormatParameterName { get; } = formatParameterName;
    }
}
