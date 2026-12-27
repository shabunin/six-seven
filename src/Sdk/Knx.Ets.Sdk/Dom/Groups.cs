// Group addresses and their ranges.

using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk.MasterData;

namespace Knx.Ets.Sdk.Project
{
    /// <summary>Picks free addresses.</summary>
    internal static class Free
    {
        /// <param name="start">Where to begin with StartWith, and how far to go from the source with WithOffset.</param>
        public static int Next(ICollection<int> used, int min, int max, AddressAllocations how, int start = 0, int? source = null)
        {
            var all = Enumerable.Range(min, Math.Max(0, max - min + 1));
            IEnumerable<int> wanted = how switch
            {
                AddressAllocations.Append => Enumerable.Range(Math.Max(min, used.DefaultIfEmpty(min - 1).Max() + 1), 1),
                AddressAllocations.StartWith => all.Where(n => n >= start),
                AddressAllocations.WithOffset when source is { } s => [s + start],
                AddressAllocations.LastFree => all.Reverse(),
                _ => all,
            };
            var found = wanted.Where(n => n >= min && n <= max && !used.Contains(n)).Select(n => (int?)n).FirstOrDefault();
            if (found == null && how == AddressAllocations.Append) return Next(used, min, max, AddressAllocations.FirstFree);
            return found ?? throw new ValidationResultException { Text = $"No free address between {min} and {max}." };
        }
    }

    public sealed partial class GroupAddress
    {
        private GroupAddressStyle Style => Model.Project.GroupAddressStyle;
        internal override IEnumerable<string> Dependents(string attribute) => attribute switch
        {
            "Address" => ["AddressValue", "AddressString", "SubGroupAddress"],
            "DatapointType" => ["DatapointTypeObject", "ObjectSize"],
            _ => [],
        };
        public override string ToString() => $"{AddressString} {Name}";

        public ushort Address
        {
            get => Get<ushort>("Address");
            set
            {
                if (value == Address) return;
                if (value == 0 || Parent is { } range && (value < range.RangeStart || value > range.RangeEnd))
                    throw new ValueOutOfRangeException { Text = $"Group address {new GroupAddressValue(value).ToString(Style)} is outside of its group range.", MinValue = (ushort)Math.Max(1, (int)(Parent?.RangeStart ?? 1)), MaxValue = (ushort)(Parent?.RangeEnd ?? 65535) };
                if (ParentInstallation.ByAddress.ContainsKey(value)) throw new ValueNotUniqueException { Text = $"Group address {new GroupAddressValue(value).ToString(Style)} is already in use." };
                Edit("GroupAddress.Address", () =>
                {
                    Set("Address", value);
                    Renumbered([this]);
                });
            }
        }

        /// <summary>The devices that are linked with some group addresses have their numbers in the memory, and have to be loaded anew.</summary>
        internal static void Renumbered(IEnumerable<GroupAddress> all)
        {
            foreach (var o in all.SelectMany(g => g.Model.LinksTo(g.Id)).DistinctBy(o => o.Parent).ToList()) o.Touched("Links");
        }

        public GroupAddressValue AddressValue { get => new(Address); set => Address = value.Address; }
        public string AddressString => AddressValue.ToString(Style);
        public ushort SubGroupAddress => Style == GroupAddressStyle.ThreeLevel ? AddressValue.ThreeLevelSubGroupAddress : Style == GroupAddressStyle.TwoLevel ? AddressValue.TwoLevelSubGroupAddress : Address;
        public GroupRange GroupRange => Parent;

        /// <summary>A datapoint type, a subtype, or nothing.</summary>
        public DomObject DatapointTypeObject { get => Read("DatapointType")?.Split(' ')[0] is { Length: > 0 } id ? Model.Find(id)! : null!; set => Set("DatapointType", value?.Id); }
        public RefDatapointTypeCollection DatapointType => Make<RefGroupAddressDatapointTypeCollection>("DatapointType", () => Product.ComObjectBase.Datapoints(this));
        public ObjectSize? ObjectSize => DatapointTypeObject switch
        {
            DatapointType t => t.ObjectSize,
            DatapointSubtype s => s.Parent.ObjectSize,
            _ => Connectors.Of<Connector>().FirstOrDefault()?.Parent.ObjectSize,
        };

        public RefConnectorCollection Connectors => Make<RefConnectorCollection>("All", () => Model.LinksTo(Id).Select(o => o.To(Id)));
        public bool IsConnected => Model.IsLinked(Id);
        public bool Unfiltered { get => Get<bool>("Unfiltered"); set => Set("Unfiltered", value); }

        public Connector Link(ComObjectInstanceRef comObjectInstanceRef) => comObjectInstanceRef.Link(this);
        public IEnumerable<Connector> Link(IEnumerable<ComObjectInstanceRef> comObjectInstanceRefs) => Edit("GroupAddress.Link", () => comObjectInstanceRefs.Select(o => o.Link(this)).ToList());
        public void Unlink(ComObjectInstanceRef comObjectInstanceRef) => comObjectInstanceRef.Unlink(this);
        public void Unlink(IEnumerable<ComObjectInstanceRef> comObjectInstanceRefs) => Edit("GroupAddress.Unlink", () => { foreach (var o in comObjectInstanceRefs.ToList()) o.Unlink(this); });
    }

    public sealed partial class GroupRange
    {
        public static int MaxMainGroups => 32;
        public static int MaxMiddleGroupsInMainGroup => 8;
        internal override IEnumerable<string> Dependents(string attribute) => attribute == "RangeStart" ? ["Address"] : [];
        public override string ToString() => $"{Address} {Name}".Trim();
        public bool Unfiltered { get => Get<bool>("Unfiltered"); set => Set("Unfiltered", value); }

        public GroupRangeType Type => Model.Project.GroupAddressStyle switch
        {
            GroupAddressStyle.ThreeLevel => ParentRange == null ? GroupRangeType.ThreeLevelMainGroup : GroupRangeType.ThreeLevelMiddleGroup,
            GroupAddressStyle.TwoLevel => GroupRangeType.TwoLevelMainGroup,
            _ => GroupRangeType.Free,
        };

        /// <summary>The number of a main or middle group.</summary>
        public ushort? Address
        {
            get => Type switch
            {
                GroupRangeType.ThreeLevelMainGroup or GroupRangeType.TwoLevelMainGroup => (ushort)(RangeStart >> 11),
                GroupRangeType.ThreeLevelMiddleGroup => (ushort)(RangeStart >> 8 & 7),
                _ => null,
            };
            set
            {
                if (value is not { } number || Address is not { } old || old == number) return;
                if (number >= (Type == GroupRangeType.ThreeLevelMiddleGroup ? MaxMiddleGroupsInMainGroup : MaxMainGroups)) throw new ValueOutOfRangeException { Text = $"The group number must be between 0 and {(Type == GroupRangeType.ThreeLevelMiddleGroup ? MaxMiddleGroupsInMainGroup : MaxMainGroups) - 1}, not {number}.", MinValue = (ushort)0, MaxValue = (ushort)((Type == GroupRangeType.ThreeLevelMiddleGroup ? MaxMiddleGroupsInMainGroup : MaxMainGroups) - 1) };
                var siblings = ((DomCollectionBase)ParentCollection).Of<GroupRange>();
                if (siblings.Any(r => r != this && r.Address == number)) throw new ValueNotUniqueException { Text = $"Group number {number} is already in use." };
                Edit("GroupRange.Address", () => Shift((number - old) * (Type == GroupRangeType.ThreeLevelMiddleGroup ? 256 : 2048)));
            }
        }

        /// <summary>Moves the range with all that is in it.</summary>
        internal void Shift(int by)
        {
            // A free range begins where it likes. A main or a middle group begins with a whole number of them.
            var isFree = Type == GroupRangeType.Free;
            foreach (var r in Xml.DescendantsAndSelf().Where(e => e.Name.LocalName == "GroupRange"))
            {
                // Nothing has the address 0, so the first range begins with 1.
                r.SetAttributeValue("RangeStart", isFree ? (int)r.Attribute("RangeStart")! + by : Math.Max(1, (int)r.Attribute("RangeStart")! / 256 * 256 + by));
                r.SetAttributeValue("RangeEnd", (int)r.Attribute("RangeEnd")! + by);
            }
            var all = Xml.Descendants().Where(e => e.Name.LocalName == "GroupAddress").Select(a => (Of: a, Now: (int)a.Attribute("Address")! + by)).ToList();
            foreach (var (a, now) in all) a.SetAttributeValue("Address", now != 0 ? now : Free.Next([.. all.Select(o => o.Now)], 1, (int)a.Parent!.Attribute("RangeEnd")!, AddressAllocations.FirstFree));
            if (by != 0) GroupAddress.Renumbered(AllGroupAddressesInRange.Of<GroupAddress>());
        }

        public RefGroupAddressCollection AllGroupAddressesInRange => Make<RefGroupAddressCollection>("All", () => XmlNames.Select(Xml, "/GroupAddress").Select(Model.Wrap<GroupAddress>));

        public void Move(GroupAddress sourceGroupAddress, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Move([sourceGroupAddress], addressAllocations, startAddressOrOffset);
        public void Move(IEnumerable<GroupAddress> sourceGroupAddresses, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Edit("GroupRange.Move", () =>
        {
            var (all, renumbered) = (sourceGroupAddresses.ToList(), new List<GroupAddress>());
            foreach (var g in all)
            {
                var address = GroupAddresses.Next(addressAllocations, startAddressOrOffset, g.Address);
                if (address != g.Address) renumbered.Add(g);
                g.Xml.Remove();
                Xml.Add(g.Xml);
                // Not before: the history does not see what happens to an element that is nowhere.
                g.Xml.SetAttributeValue("Address", address);
            }
            GroupAddress.Renumbered(renumbered);
        });
        public void Move(GroupRange sourceGroupRange, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Move([sourceGroupRange], addressAllocations, startAddressOrOffset);
        public void Move(IEnumerable<GroupRange> sourceGroupRanges, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => GroupRanges.Take(sourceGroupRanges, addressAllocations, startAddressOrOffset);
    }

    public sealed partial class GroupAddressCollection
    {
        private GroupRange Range => (GroupRange)Owner!;

        /// <param name="start">An address, or one counted from the beginning of the range.</param>
        internal int Next(AddressAllocations how, int start, int? source = null)
        {
            int min = Range.RangeStart, max = Range.RangeEnd, first = min / 256 * 256;
            return Free.Next(Range.ParentInstallation.Addresses, min, max, how, how == AddressAllocations.StartWith && start < first ? first + start : start, source);
        }

        public IEnumerable<GroupAddress> Add(ushort count) => Add("", count);
        public IEnumerable<GroupAddress> Add(string name, ushort count) => Add(name, count, AddressAllocations.FirstFree);
        public IEnumerable<GroupAddress> Add(string name, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Edit("GroupAddressCollection.Add", () =>
            Enumerable.Range(0, count).Select(_ => Append<GroupAddress>(Model.New("GroupAddress", "GA", InstallationXml,
                new XAttribute("Address", Next(addressAllocations, startAddressOrOffset)), new XAttribute("Name", Unique(string.IsNullOrEmpty(name) ? "New group address" : name, count > 1))))).ToList());

        /// <summary>Adds one at an address that is known to be free. Looking for a free one takes the longer the more there are.</summary>
        internal GroupAddress AddAt(string name, ushort address) => Edit("GroupAddressCollection.Add", () => Append<GroupAddress>(Model.New("GroupAddress", "GA", InstallationXml, new XAttribute("Address", address), new XAttribute("Name", name))));

        public IEnumerable<GroupAddress> Copy(IEnumerable<GroupAddress> sourceGroupAddresses, ushort copyCount) => Copy(sourceGroupAddresses, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<GroupAddress> Copy(IEnumerable<GroupAddress> sourceGroupAddresses, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Edit("GroupAddressCollection.Copy", () =>
            Enumerable.Range(1, copyCount).SelectMany(i => sourceGroupAddresses.ToList().Select(g =>
            {
                var address = Next(addressAllocations, addressAllocations == AddressAllocations.WithOffset ? startAddressOrOffset * i : startAddressOrOffset, g.Address);
                var copy = Model.Copy(g.Xml, InstallationXml);
                copy.SetAttributeValue("Address", address);
                return Append<GroupAddress>(copy);
            })).ToList());
    }

    public sealed partial class ReadOnlyGroupAddressCollection
    {
        public GroupAddress this[ushort address] => ((Installation)Owner!).ByAddress.TryGetValue(address, out var g) ? g : throw new ArgumentOutOfRangeException(nameof(address), address, "The group address does not exist.");
    }

    public sealed partial class GroupRangeCollection
    {
        // A main group holds 2048 addresses, a middle group 256.
        private int Width => Model.Project.GroupAddressStyle == GroupAddressStyle.Free ? 0 : Owner is GroupRange ? 256 : 2048;
        private int First => Owner is GroupRange r ? r.RangeStart / 256 * 256 : 0;

        private int Next(AddressAllocations how, int start, int? source = null) =>
            Free.Next([.. this.Of<GroupRange>().Select(r => (int)(r.Address ?? 0))], 0, (Owner is GroupRange ? GroupRange.MaxMiddleGroupsInMainGroup : GroupRange.MaxMainGroups) - 1, how, start, source);

        public IEnumerable<GroupRange> Add(ushort count) => Add("", count);
        public IEnumerable<GroupRange> Add(string name, ushort count) => Add(name, count, AddressAllocations.FirstFree, 0);
        public IEnumerable<GroupRange> Add(string name, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Add(name, count, addressAllocations, startAddressOrOffset, 500);

        public IEnumerable<GroupRange> Add(string name, ushort count, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0, ushort rangeWidth = 500) => Edit("GroupRangeCollection.Add", () =>
        {
            if (Width == 256 && ((GroupRange)Owner!).ParentRange != null || Width == 256 && Model.Project.GroupAddressStyle == GroupAddressStyle.TwoLevel) throw new ValidationResultException { Text = "This group cannot contain other groups." };
            return Enumerable.Range(0, count).Select(_ =>
            {
                int start, end;
                if (Width > 0)
                {
                    start = First + Next(addressAllocations, startAddressOrOffset) * Width;
                    end = start + Width - 1;
                }
                else
                {
                    // Free ranges may be anywhere, as long as they do not overlap.
                    var last = Owner is GroupRange o ? o.RangeEnd : ushort.MaxValue;
                    start = Owner is GroupRange p ? p.RangeStart : 1;
                    if (addressAllocations == AddressAllocations.StartWith) start = startAddressOrOffset;
                    foreach (var r in this.Of<GroupRange>().OrderBy(r => r.RangeStart)) if (start <= r.RangeEnd && start + rangeWidth > r.RangeStart) start = r.RangeEnd + 1;
                    end = start + rangeWidth - 1;
                    if (end > last) throw new ValidationResultException { Text = $"No free group address range of width {rangeWidth}." };
                }
                return Append<GroupRange>(Model.New("GroupRange", "GR", InstallationXml, new XAttribute("RangeStart", Math.Max(1, start)), new XAttribute("RangeEnd", end),
                    new XAttribute("Name", Unique(!string.IsNullOrEmpty(name) ? name : Width == 256 ? "New middle group" : Width == 2048 ? "New main group" : "New group range", count > 1))));
            }).ToList();
        });

        public IEnumerable<GroupRange> Copy(IEnumerable<GroupRange> sourceGroupRanges, ushort copyCount) => Copy(sourceGroupRanges, copyCount, AddressAllocations.FirstFree);
        public IEnumerable<GroupRange> Copy(IEnumerable<GroupRange> sourceGroupRanges, ushort copyCount, AddressAllocations addressAllocations, ushort startAddressOrOffset = 0) => Edit("GroupRangeCollection.Copy", () =>
            Enumerable.Range(1, copyCount).SelectMany(i => sourceGroupRanges.ToList().Select(r =>
                Place(Model.Copy(r.Xml, InstallationXml), r.Address, addressAllocations, addressAllocations == AddressAllocations.WithOffset ? startAddressOrOffset * i : startAddressOrOffset))).ToList());

        internal void Take(IEnumerable<GroupRange> ranges, AddressAllocations how, int start) => Edit("GroupRange.Move", () =>
        {
            foreach (var r in ranges.ToList())
            {
                // A main group stays one, and a middle group too: they are of another size.
                if (Owner is GroupRange o && o.Xml.AncestorsAndSelf().Contains(r.Xml) || Width > 0 && r.ParentRange == null != Owner is not GroupRange) throw new InvalidOperationException($"{r} cannot be moved there.");
                // Alone it would be a main group.
                var number = r.Address;
                r.Xml.Remove();
                Place(r.Xml, number, how, start);
            }
        });

        private GroupRange Place(XElement e, int? source, AddressAllocations how, int start)
        {
            int from, to;
            if (Width == 0)
            {
                // Free ranges may be anywhere, as long as they do not overlap. What is in one stays where it is in it.
                from = (int)e.Attribute("RangeStart")!;
                to = Room(e, (int)e.Attribute("RangeEnd")! - from, how, start, from);
            }
            else
            {
                from = (int)e.Attribute("RangeStart")! / Width * Width;
                to = First + Next(how, start, source) * Width;
            }
            var r = Append<GroupRange>(e);
            r.Shift(to - from);
            return r;
        }

        /// <summary>Where a free range finds room among the others here. It is chosen as a single address is, for as many addresses as the range has.</summary>
        /// <param name="but">The range itself, when it is here already.</param>
        /// <param name="width">How many addresses it has, less one.</param>
        /// <param name="start">Where to begin with StartWith, and how far to go from the source with WithOffset.</param>
        private int Room(XElement but, int width, AddressAllocations how, int start, int source)
        {
            var (least, most) = Owner is GroupRange o ? ((int)o.RangeStart, (int)o.RangeEnd) : (1, ushort.MaxValue);
            var taken = this.Of<GroupRange>().Where(r => r.Xml != but).Select(r => (First: (int)r.RangeStart, Last: (int)r.RangeEnd)).ToList();
            // A free range may hold addresses beside its ranges. An address is in the way as a range is, wherever it hangs.
            taken.AddRange(XmlNames.Select(InstallationXml, "GroupAddresses//GroupAddress").Select(a => (int)a.Attribute("Address")!)
                .Where(a => a >= least && a <= most && !taken.Exists(t => t.First <= a && a <= t.Last)).Select(a => (a, a)).ToList());
            bool Fits(int first) => first >= least && first + width <= most && !taken.Exists(t => t.First <= first + width && first <= t.Last);
            // The first room is at the very beginning, or behind one of the others.
            var behind = taken.Select(t => t.Last + 1).Prepend(least).Order().ToList();
            IEnumerable<int> wanted = how switch
            {
                AddressAllocations.Append => behind.TakeLast(1),
                AddressAllocations.StartWith => behind.Where(n => n > start).Prepend(start),
                AddressAllocations.WithOffset => [source + start],
                AddressAllocations.LastFree => taken.Select(t => t.First - 1 - width).Append(most - width).OrderDescending(),
                _ => behind,
            };
            var found = wanted.Where(Fits).Select(n => (int?)n).FirstOrDefault();
            if (found == null && how == AddressAllocations.Append) found = behind.Where(Fits).Select(n => (int?)n).FirstOrDefault();
            return found ?? throw new ValidationResultException { Text = $"No free group address range of width {width + 1}." };
        }
    }

    /// <summary>What copies of devices do with the group addresses of the originals.</summary>
    public partial class GroupAddressStrategy
    {
        internal bool KeepsLinks { get; private init; }
        internal GroupRange? Range { get; private init; }
        internal AddressAllocations Allocations { get; private init; }
        internal int Start { get; private init; }

        public static GroupAddressStrategy Keep() => new() { KeepsLinks = true };
        public static GroupAddressStrategy DontCopy() => new();
        public static GroupAddressStrategy CreateNewThisRange(GroupRange targetRange, AddressAllocations addressAllocations) => new() { Range = targetRange, Allocations = addressAllocations };
        public static GroupAddressStrategy CreateNewThisRange(GroupRange targetRange, AddressAllocations addressAllocations, int offset) => new() { Range = targetRange, Allocations = addressAllocations, Start = offset };
        public static GroupAddressStrategy CreateNewThisRange(GroupRange targetRange, AddressAllocations addressAllocations, ushort startValue) => new() { Range = targetRange, Allocations = addressAllocations, Start = startValue };

        /// <summary>Gives the devices in a copy their links: the same, none, or to copies of the group addresses.</summary>
        internal void Apply(Model model, XElement copy, Dictionary<string, GroupAddress> made)
        {
            if (KeepsLinks) return;
            foreach (var e in copy.DescendantsAndSelf().Where(e => e.Name.LocalName == "DeviceInstance").ToList())
                foreach (var o in XmlNames.Select(e, "ComObjectInstanceRefs/ComObjectInstanceRef").ToList())
                {
                    var links = model.Wrap<Device>(e).Object((string)o.Attribute("RefId")!);
                    var old = links.Links.Select(model.Find).OfType<GroupAddress>().ToList();
                    if (old.Count == 0) continue;
                    links.Unlink(old);
                    if (Range != null) links.Link(old.Select(g => made.TryGetValue(g.Id, out var copied) ? copied : made[g.Id] = Range.GroupAddresses.Copy([g], 1, Allocations, (ushort)Start).First()));
                }
        }
    }
}
