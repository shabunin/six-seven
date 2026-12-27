using System.Collections;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Network;

// The steps of a download, as an app puts them together for a device.
namespace Knx.Ets.Sdk.LoadControls
{
    public abstract partial class LoadControl
    {
        internal LoadControl() { }
        public override string ToString() => $"{GetType().Name} {string.Join(", ", GetType().GetProperties().Where(p => !p.Name.StartsWith("InitializedBy", StringComparison.Ordinal))
            .Select(p => (p.Name, Value: p.GetValue(this))).Select(p => $"{p.Name}={(p.Value is byte[] b ? Convert.ToHexString(b) : p.Value)}"))}".TrimEnd();

        private protected static LdCtrlMemAddrSpace Space(ResourceAddressSpace of) => of switch
        {
            ResourceAddressSpace.StandardMemory => LdCtrlMemAddrSpace.Standard,
            ResourceAddressSpace.UserMemory => LdCtrlMemAddrSpace.User,
            ResourceAddressSpace.LCSlaveMemory => LdCtrlMemAddrSpace.LCSlave,
            ResourceAddressSpace.LCFilterMemory => LdCtrlMemAddrSpace.LCFilter,
            _ => throw new ArgumentOutOfRangeException(nameof(of), of, $"Address space {of} is not supported by load controls."),
        };
    }

    public partial class LoadControls
    {
        private readonly List<LoadControl> _all = [];
        private List<LoadControl> Changeable => IsReadOnly ? throw new NotSupportedException("The load controls are read-only.") : _all;

        public int Count => _all.Count;
        public bool IsReadOnly { get; private init; }
        public LoadControl this[int index] { get => _all[index]; set => Changeable[index] = value; }
        public void Add(LoadControl loadControl) => Changeable.Add(loadControl ?? throw new ArgumentNullException(nameof(loadControl)));
        public void Clear() => Changeable.Clear();
        public bool Contains(LoadControl loadControl) => _all.Contains(loadControl);
        public void CopyTo(LoadControl[] array, int arrayIndex) => _all.CopyTo(array, arrayIndex);
        public IEnumerator<LoadControl> GetEnumerator() => _all.GetEnumerator();
        public int IndexOf(LoadControl item) => _all.IndexOf(item);
        public void Insert(int index, LoadControl item) => Changeable.Insert(index, item ?? throw new ArgumentNullException(nameof(item)));
        public bool Remove(LoadControl loadControl) => Changeable.Remove(loadControl);
        public void RemoveAt(int index) => Changeable.RemoveAt(index);

        /// <summary>The same steps, which the one who gets them cannot change.</summary>
        public static LoadControls ReadOnly(LoadControls loadControls)
        {
            var to = new LoadControls { IsReadOnly = true };
            to._all.AddRange(loadControls._all);
            return to;
        }

        public override string ToString() => string.Join(Environment.NewLine, _all);
        public void WriteAsInfoLog(Logger logger) { foreach (var c in _all) logger.Info(c); }
    }

    public sealed partial class AbsSegment
    {
        public AbsSegment(byte lsmIndex, ushort startAddress, ushort size, byte access, byte memoryType, byte segmentType, byte segmentFlags) => (LsmIndex, Address, Size, Access, MemoryType, SegmentType, SegmentFlags, InitializedByLsmIndex) = (lsmIndex, startAddress, size, access, memoryType, segmentType, segmentFlags, true);
        public AbsSegment(ushort objectType, byte occurrence, ushort startAddress, ushort size, byte access, byte memoryType, byte segmentType, byte segmentFlags) => (ObjectType, OccurrenceIndex, Address, Size, Access, MemoryType, SegmentType, SegmentFlags, InitializedByObjectType) = (objectType, occurrence, startAddress, size, access, memoryType, segmentType, segmentFlags, true);
        public byte Access { get; }
        public ushort Address { get; }
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public byte MemoryType { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public byte SegmentFlags { get; }
        public byte SegmentType { get; }
        public ushort Size { get; }
    }

    public sealed partial class CompareMem
    {
        public CompareMem(ResourceAddressSpace addressSpace, uint address, uint size, byte[] inlineData) => (AddressSpace, Address, Size, InlineData) = (Space(addressSpace), address, size, inlineData ?? throw new ArgumentNullException(nameof(inlineData)));
        public CompareMem(uint address, uint size, byte[] inlineData) => (Address, Size, InlineData) = (address, size, inlineData ?? throw new ArgumentNullException(nameof(inlineData)));
        public uint Address { get; }
        public LdCtrlMemAddrSpace AddressSpace { get; }
        public byte[] InlineData { get; } = [];
        public uint Size { get; }
    }

    public sealed partial class CompareProp
    {
        public CompareProp(byte objectIndex, byte propId, byte[] inlineData) => (ObjectIndex, PropertyIdentifier, InlineData, InitializedByObjectIndex, StartElement, Count) = (objectIndex, propId, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true, 1, 1);
        public CompareProp(byte objectIndex, byte propId, ushort startElement, ushort count, byte[] inlineData) => (ObjectIndex, PropertyIdentifier, StartElement, Count, InlineData, InitializedByObjectIndex) = (objectIndex, propId, startElement, count, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true);
        public CompareProp(ushort objectType, byte occurrence, byte propId, byte[] inlineData) => (ObjectType, OccurrenceIndex, PropertyIdentifier, InlineData, InitializedByObjectType, StartElement, Count) = (objectType, occurrence, propId, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true, 1, 1);
        public CompareProp(ushort objectType, byte occurrence, byte propId, ushort startElement, ushort count, byte[] inlineData) => (ObjectType, OccurrenceIndex, PropertyIdentifier, StartElement, Count, InlineData, InitializedByObjectType) = (objectType, occurrence, propId, startElement, count, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true);
        public ushort Count { get; }
        public bool InitializedByObjectIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte[] InlineData { get; } = [];
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort PropertyIdentifier { get; }
        public ushort StartElement { get; }
    }

    public sealed partial class CompareRelMem
    {
        public CompareRelMem(byte objectIndex, uint offset, uint size, byte[] inlineData) => (ObjectIndex, Offset, Size, InlineData) = (objectIndex, offset, size, inlineData ?? throw new ArgumentNullException(nameof(inlineData)));
        public CompareRelMem(ushort objectType, byte occurrence, uint offset, uint size, byte[] inlineData) => (ObjectType, OccurrenceIndex, Offset, Size, InlineData) = (objectType, occurrence, offset, size, inlineData ?? throw new ArgumentNullException(nameof(inlineData)));
        public byte[] InlineData { get; } = [];
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public uint Offset { get; }
        public uint Size { get; }
    }

    public sealed partial class DeclarePropDesc
    {
        public DeclarePropDesc(byte objectIndex, byte propId, PropType propType, ushort maxElements, byte readAccess, byte writeAccess, bool writable) => (ObjectIndex, PropertyIdentifier, PropertyType, MaxElements, ReadAccess, WriteAccess, Writable, InitializedByObjectIndex) = (objectIndex, propId, propType, maxElements, readAccess, writeAccess, writable, true);
        public DeclarePropDesc(ushort objectType, byte occurrence, byte propId, PropType propType, ushort maxElements, byte readAccess, byte writeAccess, bool writable) => (ObjectType, OccurrenceIndex, PropertyIdentifier, PropertyType, MaxElements, ReadAccess, WriteAccess, Writable, InitializedByObjectType) = (objectType, occurrence, propId, propType, maxElements, readAccess, writeAccess, writable, true);
        public bool InitializedByObjectIndex { get; }
        public bool InitializedByObjectType { get; }
        public ushort MaxElements { get; }
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort PropertyIdentifier { get; }
        public PropType PropertyType { get; }
        public byte ReadAccess { get; }
        public bool Writable { get; }
        public byte WriteAccess { get; }
    }

    public sealed partial class Delay
    {
        public Delay(TimeSpan time) => MilliSeconds = checked((ushort)time.TotalMilliseconds);
        public Delay(ushort milliSeconds) => MilliSeconds = milliSeconds;
        public ushort MilliSeconds { get; }
    }

    public sealed partial class InvokeFunctionProp
    {
        public InvokeFunctionProp(byte objIndex, byte propId) => (ObjectIndex, PropertyIdentifier, InitializedByObjectIndex) = (objIndex, propId, true);
        public InvokeFunctionProp(byte objIndex, byte propId, byte[] inlineData) => (ObjectIndex, PropertyIdentifier, InlineData, InitializedByObjectIndex) = (objIndex, propId, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true);
        public InvokeFunctionProp(ushort objectType, byte occurrence, byte propId) => (ObjectType, OccurrenceIndex, PropertyIdentifier, InitializedByObjectType) = (objectType, occurrence, propId, true);
        public InvokeFunctionProp(ushort objectType, byte occurrence, byte propId, byte[] inlineData) => (ObjectType, OccurrenceIndex, PropertyIdentifier, InlineData, InitializedByObjectType) = (objectType, occurrence, propId, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true);
        public bool InitializedByObjectIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte[] InlineData { get; } = [];
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort PropertyIdentifier { get; }
    }

    public sealed partial class Load
    {
        public Load(byte lsmIndex) => (LsmIndex, InitializedByLsmIndex) = (lsmIndex, true);
        public Load(ushort objectType, byte occurrence) => (ObjectType, OccurrenceIndex, InitializedByObjectType) = (objectType, occurrence, true);
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
    }

    public sealed partial class LoadCompleted
    {
        public LoadCompleted(byte lsmIndex) => (LsmIndex, InitializedByLsmIndex) = (lsmIndex, true);
        public LoadCompleted(ushort objectType, byte occurrence) => (ObjectType, OccurrenceIndex, InitializedByObjectType) = (objectType, occurrence, true);
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
    }

    public sealed partial class LoadImageMem
    {
        public LoadImageMem(ResourceAddressSpace addressSpace, uint address, uint size) => (AddressSpace, Address, Size) = (Space(addressSpace), address, size);
        public LoadImageMem(uint address, uint size) => (Address, Size) = (address, size);
        public uint Address { get; }
        public LdCtrlMemAddrSpace AddressSpace { get; }
        public uint Size { get; }
    }

    public sealed partial class LoadImageProp
    {
        public LoadImageProp(byte objectIndex, byte propId) => (ObjectIndex, PropertyIdentifier, InitializedByObjectIndex, StartElement, Count) = (objectIndex, propId, true, 1, 1);
        public LoadImageProp(byte objectIndex, byte propId, ushort startElement, ushort count) => (ObjectIndex, PropertyIdentifier, StartElement, Count, InitializedByObjectIndex) = (objectIndex, propId, startElement, count, true);
        public LoadImageProp(ushort objectType, byte occurrence, byte propId) => (ObjectType, OccurrenceIndex, PropertyIdentifier, InitializedByObjectType, StartElement, Count) = (objectType, occurrence, propId, true, 1, 1);
        public LoadImageProp(ushort objectType, byte occurrence, byte propId, ushort startElement, ushort count) => (ObjectType, OccurrenceIndex, PropertyIdentifier, StartElement, Count, InitializedByObjectType) = (objectType, occurrence, propId, startElement, count, true);
        public ushort Count { get; }
        public bool InitializedByObjectIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort PropertyIdentifier { get; }
        public ushort StartElement { get; }
    }

    public sealed partial class LoadImageRelMem
    {
        public LoadImageRelMem(byte objectIndex, uint offset, uint size) => (ObjectIndex, Offset, Size) = (objectIndex, offset, size);
        public LoadImageRelMem(ushort objectType, byte occurrence, uint offset, uint size) => (ObjectType, OccurrenceIndex, Offset, Size) = (objectType, occurrence, offset, size);
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public uint Offset { get; }
        public uint Size { get; }
    }

    public sealed partial class MapError
    {
        public MapError(byte ldCtrlFilter, uint originalError, uint mappedError) => (LdCtrlFilter, OriginalError, MappedError) = (ldCtrlFilter, originalError, mappedError);
        public MapError(uint originalError, uint mappedError) => (OriginalError, MappedError) = (originalError, mappedError);
        public byte LdCtrlFilter { get; }
        public uint MappedError { get; }
        public uint OriginalError { get; }
    }

    public sealed partial class MaxLength
    {
        public MaxLength(byte lsmIndex, uint size) => (LsmIndex, Size, InitializedByLsmIndex) = (lsmIndex, size, true);
        public MaxLength(ushort objectType, byte occurrence, uint size) => (ObjectType, OccurrenceIndex, Size, InitializedByObjectType) = (objectType, occurrence, size, true);
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public uint Size { get; }
    }

    public sealed partial class ProgressText
    {
        public ProgressText(uint textId) => TextId = textId;
        public uint TextId { get; }
    }

    public partial class ReadFunctionProp
    {
        public ReadFunctionProp(byte objIndex, byte propId) => (ObjectIndex, PropertyIdentifier, InitializedByObjectIndex) = (objIndex, propId, true);
        public ReadFunctionProp(ushort objectType, byte occurrence, byte propId) => (ObjectType, OccurrenceIndex, PropertyIdentifier, InitializedByObjectType) = (objectType, occurrence, propId, true);
        public bool InitializedByObjectIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort PropertyIdentifier { get; }
    }

    public sealed partial class RelSegment
    {
        public RelSegment(byte lsmIndex, uint size, byte mode, byte fill) => (LsmIndex, Size, Mode, Fill, InitializedByLsmIndex) = (lsmIndex, size, mode, fill, true);
        public RelSegment(ushort objectType, byte occurrence, uint size, byte mode, byte fill) => (ObjectType, OccurrenceIndex, Size, Mode, Fill, InitializedByObjectType) = (objectType, occurrence, size, mode, fill, true);
        public byte Fill { get; }
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public byte Mode { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public uint Size { get; }
    }

    public sealed partial class SetControlVariable
    {
        public SetControlVariable(LdCtrlControlVariable name, bool value) => (Name, Value) = (name, value);
        public LdCtrlControlVariable Name { get; }
        public bool Value { get; }
    }

    public sealed partial class TaskCtrl1
    {
        public TaskCtrl1(byte lsmIndex, ushort address, byte count) => (LsmIndex, Address, Count, InitializedByLsmIndex) = (lsmIndex, address, count, true);
        public TaskCtrl1(ushort objectType, byte occurrence, ushort address, byte count) => (ObjectType, OccurrenceIndex, Address, Count, InitializedByObjectType) = (objectType, occurrence, address, count, true);
        public ushort Address { get; }
        public byte Count { get; }
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
    }

    public sealed partial class TaskCtrl2
    {
        public TaskCtrl2(byte lsmIndex, ushort callback, ushort address, ushort seg0, ushort seg1) => (LsmIndex, Callback, Address, Seg0, Seg1, InitializedByLsmIndex) = (lsmIndex, callback, address, seg0, seg1, true);
        public TaskCtrl2(ushort objectType, byte occurrence, ushort callback, ushort address, ushort seg0, ushort seg1) => (ObjectType, OccurrenceIndex, Callback, Address, Seg0, Seg1, InitializedByObjectType) = (objectType, occurrence, callback, address, seg0, seg1, true);
        public ushort Address { get; }
        public ushort Callback { get; }
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort Seg0 { get; }
        public ushort Seg1 { get; }
    }

    public sealed partial class TaskPtr
    {
        public TaskPtr(byte lsmIndex, ushort initPtr, ushort savePtr, ushort serialPtr) => (LsmIndex, InitPtr, SavePtr, SerialPtr, InitializedByLsmIndex) = (lsmIndex, initPtr, savePtr, serialPtr, true);
        public TaskPtr(ushort objectType, byte occurrence, ushort initPtr, ushort savePtr, ushort serialPtr) => (ObjectType, OccurrenceIndex, InitPtr, SavePtr, SerialPtr, InitializedByObjectType) = (objectType, occurrence, initPtr, savePtr, serialPtr, true);
        public ushort InitPtr { get; }
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort SavePtr { get; }
        public ushort SerialPtr { get; }
    }

    public sealed partial class TaskSegment
    {
        public TaskSegment(byte lsmIndex, ushort entry, byte peiType, ushort knxManufacturerId, ushort applicationNumber, byte applicationVersion) => (LsmIndex, Entry, PeiType, KnxManufacturerId, ApplicationNumber, ApplicationVersion, InitializedByLsmIndex) = (lsmIndex, entry, peiType, knxManufacturerId, applicationNumber, applicationVersion, true);
        public TaskSegment(ushort objectType, byte occurrence, ushort entry, byte peiType, ushort knxManufacturerId, ushort applicationNumber, byte applicationVersion) => (ObjectType, OccurrenceIndex, Entry, PeiType, KnxManufacturerId, ApplicationNumber, ApplicationVersion, InitializedByObjectType) = (objectType, occurrence, entry, peiType, knxManufacturerId, applicationNumber, applicationVersion, true);
        public ushort ApplicationNumber { get; }
        public byte ApplicationVersion { get; }
        public ushort Entry { get; }
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public ushort KnxManufacturerId { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public byte PeiType { get; }
    }

    public sealed partial class Unload
    {
        public Unload(byte lsmIndex) => (LsmIndex, InitializedByLsmIndex) = (lsmIndex, true);
        public Unload(ushort objectType, byte occurrence) => (ObjectType, OccurrenceIndex, InitializedByObjectType) = (objectType, occurrence, true);
        public bool InitializedByLsmIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte LsmIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
    }

    public sealed partial class WriteMem
    {
        public WriteMem(ResourceAddressSpace addressSpace, uint address, uint size, bool verify, byte[] inlineData) => (AddressSpace, Address, Size, Verify, InlineData) = (Space(addressSpace), address, size, verify, inlineData ?? throw new ArgumentNullException(nameof(inlineData)));
        public uint Address { get; }
        public LdCtrlMemAddrSpace AddressSpace { get; }
        public byte[] InlineData { get; } = [];
        public uint Size { get; }
        public bool Verify { get; }
    }

    public sealed partial class WriteProp
    {
        public WriteProp(byte objIndex, byte propId, bool verify, byte[] inlineData) => (ObjectIndex, PropertyIdentifier, Verify, InlineData, InitializedByObjectIndex, StartElement, Count) = (objIndex, propId, verify, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true, 1, 1);
        public WriteProp(byte objIndex, byte propId, ushort startElement, ushort count, bool verify, byte[] inlineData) => (ObjectIndex, PropertyIdentifier, StartElement, Count, Verify, InlineData, InitializedByObjectIndex) = (objIndex, propId, startElement, count, verify, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true);
        public WriteProp(ushort objectType, byte occurrence, byte propId, bool verify, byte[] inlineData) => (ObjectType, OccurrenceIndex, PropertyIdentifier, Verify, InlineData, InitializedByObjectType, StartElement, Count) = (objectType, occurrence, propId, verify, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true, 1, 1);
        public WriteProp(ushort objectType, byte occurrence, byte propId, ushort startElement, ushort count, bool verify, byte[] inlineData) => (ObjectType, OccurrenceIndex, PropertyIdentifier, StartElement, Count, Verify, InlineData, InitializedByObjectType) = (objectType, occurrence, propId, startElement, count, verify, inlineData ?? throw new ArgumentNullException(nameof(inlineData)), true);
        public ushort Count { get; }
        public bool InitializedByObjectIndex { get; }
        public bool InitializedByObjectType { get; }
        public byte[] InlineData { get; } = [];
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public ushort PropertyIdentifier { get; }
        public ushort StartElement { get; }
        public bool Verify { get; }
    }

    public sealed partial class WriteRelMem
    {
        public WriteRelMem(byte objectIndex, uint offset, uint size, bool verify, byte[] inlineData) => (ObjectIndex, Offset, Size, Verify, InlineData) = (objectIndex, offset, size, verify, inlineData ?? throw new ArgumentNullException(nameof(inlineData)));
        public WriteRelMem(ushort objectType, byte occurrence, uint offset, uint size, bool verify, byte[] inlineData) => (ObjectType, OccurrenceIndex, Offset, Size, Verify, InlineData) = (objectType, occurrence, offset, size, verify, inlineData ?? throw new ArgumentNullException(nameof(inlineData)));
        public byte[] InlineData { get; } = [];
        public byte ObjectIndex { get; }
        public ushort ObjectType { get; }
        public ushort OccurrenceIndex { get; }
        public uint Offset { get; }
        public uint Size { get; }
        public bool Verify { get; }
    }
}
