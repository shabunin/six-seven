using System.Runtime.Serialization;
using Knx.Ets.Sdk.LoadControls;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Sdk.Reconstruction;
using SixSeven.Core;

namespace Knx.Ets.Sdk
{
    public sealed partial class Root
    {
        public IReconstructionSupport ReconstructionSupport => field ??= new Reconstructor();
    }
}

namespace Knx.Ets.Sdk.Reconstruction
{
    public partial class ReconstructionException
    {
        public ReconstructionException(ReconstructionExceptionReason reason) => Reason = reason;
        public ReconstructionException(ReconstructionExceptionReason reason, string message) : base(message) => Reason = reason;
        public ReconstructionException(ReconstructionExceptionReason reason, string message, Exception innerException) : base(message, innerException) => Reason = reason;
        public ReconstructionExceptionReason Reason { get; }
#pragma warning disable SYSLIB0051 // It is part of the SDK.
        public override void GetObjectData(SerializationInfo info, StreamingContext impl)
        {
            base.GetObjectData(info, impl);
            info.AddValue("Reason", (int)Reason);
        }
#pragma warning restore SYSLIB0051
    }

    /// <summary>Tells an app what a device of the project has in its memory. Plug-ins of manufacturers are programs for ETS itself and do not run here.</summary>
    internal sealed class Reconstructor : IReconstructionSupport
    {
        private static ReconstructionException NoPlugin(ApplicationProgram? program) =>
            new(ReconstructionExceptionReason.PluginDoesNotSupportReconstruction, $"There is no plug-in that could reconstruct devices with {program?.Name ?? "this program"}.");

        public ImageSegments ConstructDeviceImage(Device device, MaskVersion targetDeviceDescriptor, IAdditionalDeviceProperties additionalProperties, DeviceAccessType deviceAccessType, IReconstructionImpl impl)
        {
            ArgumentNullException.ThrowIfNull(device);
            DeviceImage image;
            try { image = new DeviceImage(device.Model.File, device.Xml); }
            catch (DownloadException e) { throw new ReconstructionException(ReconstructionExceptionReason.Generic, e.Message, e); }
            if (image.Model is not ("SystemB" or "BimM112" or "Bcu1" or "Bcu2")) throw new ReconstructionException(ReconstructionExceptionReason.Generic, $"The memory of devices with the mask version {image.Mask:X4} is not known yet.");
            var all = new ImageSegments();
            static ImageSegment Relative(ushort at, byte[] data, byte[]? mask = null) => new(new() { AddressSpace = ResourceAddressSpace.RelativeMemory, InterfaceObjectRef = at }, data, mask!);
            if (image.Model == "SystemB")
                for (ushort i = 1; i <= 3; i++)
                {
                    var table = image.Table(i);
                    // Newer devices have four bytes for each end of a link.
                    if (i == 2 && additionalProperties?.BigAssociationTableFormat == true) table = [.. table[..2], .. table[2..].Chunk(2).SelectMany(w => (byte[])[0, 0, .. w])];
                    all.Add(Relative(i, table));
                }
            foreach (var p in image.Parts.Where(p => !p.IsEmpty))
            {
                byte[] mask = [.. p.Known.Select(k => k ? byte.MaxValue : (byte)0)];
                all.Add(p.IsRelative ? Relative(p.Machine, [.. p.Data], mask) : new(new() { AddressSpace = ResourceAddressSpace.StandardMemory, StartAddressOrOffset = p.Address }, [.. p.Data], mask));
            }
            return all;
        }

        public ImageSegments ReadDeviceImageByPlugin(ApplicationProgram applicationProgram, MaskVersion targetDeviceDescriptor, IAdditionalDeviceProperties additionalProperties, DeviceAccessType deviceAccessType,
            DeviceManagement deviceManagement, IReconstructionImpl impl) => throw NoPlugin(applicationProgram);

        public void ReconstructDeviceByPlugin(Device device, MaskVersion targetDeviceDescriptor, IAdditionalDeviceProperties additionalProperties, DeviceAccessType deviceAccessType, ImageSegments imageRead,
            ReconstructDeviceOperation operation, IReconstructionImpl impl) => throw NoPlugin(device?.Hardware2Program?.ApplicationProgram);
    }
}
