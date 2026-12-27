using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

// The steps of the quick menu in which the chosen things get something: a group address, a room, another line, another product.
public sealed partial class ProjectView
{
    /// <summary>Something was done with things that stay where they are seen. When they are not chosen any more, they are shown again.</summary>
    private void ShowStill(Chosen c, string text)
    {
        if (_isRefreshWanted) RefreshNow();
        if (OnProject && !c.Things.All(Selection.Contains)) ShowMade(c.Things);
        Word.Text = text;
    }

    // ------------------------------------------------------------ link

    /// <summary>The group address that was linked last, as long as it is there.</summary>
    private GroupAddress? LastLinked => _lastLinked is { } last && IsThere(last) ? last : null;

    private static string? OtherSizes(Chosen c) => c.Things.OfType<ComObjectInstanceRef>().Select(o => o.ObjectSize).Distinct().Count() > 1 ? "The group objects have different sizes" : null;

    /// <summary>Asks for the group address of group objects, or for the group objects of a group address.</summary>
    private QuickStep LinkStep(Chosen c) => c.Things is [GroupAddress to] ? ObjectsFor(to) : AddressesFor(c);

    private static bool IsLinked(ComObjectInstanceRef o, GroupAddress g) => o.Connectors.Of<Connector>().Any(l => l.GroupAddress == g);

    private QuickStep AddressesFor(Chosen c)
    {
        ComObjectInstanceRef[] objects = [.. c.Things.Cast<ComObjectInstanceRef>()];
        var (site, size) = (objects[0].Parent.Installation, objects[0].ObjectSize);
        // To find the size takes a look at the type, and there may be very many addresses with the same few of them.
        var sizes = new Dictionary<string, ObjectSize?>();
        ObjectSize? SizeOf(GroupAddress g) => g.Read("DatapointType") is not { Length: > 0 } type ? g.ObjectSize : sizes.TryGetValue(type, out var known) ? known : sizes[type] = g.ObjectSize;
        bool Fits(GroupAddress g) => SizeOf(g) is not { } own || own == size;
        void Link(GroupAddress g)
        {
            Workbench.Link(objects, [g]);
            _lastLinked = g;
            Word.Text = $"{c.Text} linked with {Chosen.NameOf(g)}";
        }
        QuickLine LineOf(GroupAddress g)
        {
            var line = LineTo(g, () => Try(() => { SetOverview(false); Link(g); }));
            line.Note = g.Connectors.Count switch { 0 => null, 1 => "1 object", var n => $"{n} objects" };
            if (objects.All(o => IsLinked(o, g))) line.Off = "Already linked";
            // This is allowed, as a scene and a value of one byte may well belong together. One should know it.
            else if (AddressPlan.Check(g, objects).Error != null) line.Details = Join("different data type", line.Details);
            return line;
        }
        return new($"Link {c.Text}", With(c.Things, () =>
        {
            var fitting = AllOf("Group addresses", Thing.GroupAddress, o => LineOf((GroupAddress)o), o => o is GroupAddress g && g.ParentInstallation == site && Fits(g));
            fitting.Does = "link";
            var other = AllOf("Different size", Thing.GroupAddress, o => new(TitleOf(o)) { Icon = Icons.Address, Off = $"{Workbench.NameOf(((GroupAddress)o).ObjectSize!.Value)} instead of {Workbench.NameOf(size)}" }, o => o is GroupAddress g && g.ParentInstallation == site && !Fits(g));
            (other.When, other.Weight) = (QuickWhen.Typed, 0.3);
            return [new("Suggested", Suggested().Select(LineOf)) { When = QuickWhen.Empty, Does = "link" }, new("New", New) { Does = "create and link", Weight = 0.5 }, fitting, other];
        })) { Hint = "Group address, or name of a new one", Help = "" };

        IReadOnlyList<GroupAddress> Suggested()
        {
            if (Words?[ShelfOf.GroupAddresses] is not { } all) return [];
            int[] those = [.. Enumerable.Range(0, all.Things.Count).Where(i => all.Things[i] is GroupAddress g && IsThere(g) && g.ParentInstallation == site && Fits(g) && !objects.All(o => IsLinked(o, g)))];
            return LinkIdeas.For(objects, [.. those.Select(i => (GroupAddress)all.Things[i])], [.. those.Select(i => all.Words[i])], LastLinked, RecentGroups.Of(_model!), 5);
        }
        // Its name is that of the object as long as nobody has a better one.
        IEnumerable<QuickLine> New(string text)
        {
            var (name, usual) = (text.Trim(), Workbench.NameFor(objects[0]));
            var words = name.Split(' ', 2);
            ushort? wanted = Refusal(() => Workbench.ReadGroupAddress(words[0])) == null && words[0].Contains('/') ? Workbench.ReadGroupAddress(words[0]) : null;
            if (wanted is { } a)
            {
                // The address itself is among those that were found.
                if (site.GroupAddressesByNumber().ContainsKey(a)) yield break;
                yield return Make(Workbench.Style(_model!.Project.GroupAddressStyle, a), words.Length > 1 ? words[1].Trim() : usual);
                yield break;
            }
            yield return Make(Workbench.NextFree(site, LastLinked), name.Length > 0 ? name : usual);
        }
        QuickLine Make(string address, string name) => new($"New group address {address} “{name}”", () => MakeAt(address, name))
        {
            Icon = Icons.Add, Off = address.Length > 0 ? null : LastLinked?.Parent is { } range ? $"No free address in {TitleOf(range)}" : "No free address",
            Next = () => new($"New “{name}”", With(c.Things, () =>
            {
                var groups = AllOf("Groups", Thing.MiddleGroup | Thing.GroupRange, o => { var free = Workbench.NextFree(site, null, (GroupRange)o); var line = LineTo(o, () => MakeAt(free, name)); (line.Note, line.Off) = (free, free.Length == 0 ? "No free address" : null); return line; }, o => ((GroupRange)o).Up<Installation>() == site);
                groups.Does = "create and link";
                return [groups];
            })) { Hint = "Group" },
        };
        void MakeAt(string address, string name) => Try(() =>
        {
            SetOverview(false);
            _model!.Edit("Link", () => Link(Workbench.GroupAddressOf(site, Workbench.ReadGroupAddress(address), name)));
        });
    }

    private QuickStep ObjectsFor(GroupAddress to) => new($"Link {Chosen.NameOf(to)}", With(to, () =>
    {
        var size = to.ObjectSize;
        var (things, words) = Shelved(Thing.GroupObject, o => o is ComObjectInstanceRef c && (size == null || c.ObjectSize == size) && c.Parent.Installation == to.ParentInstallation);
        return
        [
            new("Suggested", Suggested().Select(LineOf)) { When = QuickWhen.Empty, Does = "link" },
            new("Group objects", words, i => LineOf((ComObjectInstanceRef)things[i])) { Does = "link" },
        ];

        IEnumerable<ComObjectInstanceRef> Suggested()
        {
            if (Words?[ShelfOf.Devices] is not { } devices) return [];
            // Where a device is, is told by the words of the device.
            return LinkIdeas.For(to, [.. things.Select((o, i) => (Object: (ComObjectInstanceRef)o, words[i])).Where(o => !IsLinked(o.Object, to)).Select(o => (o.Object, o.Item2, devices.IndexOf(o.Object.Parent) is >= 0 and var at ? devices.Words[at] : null))], 5);
        }
        // Every device of a kind has the same objects, so its address comes first.
        QuickLine LineOf(ComObjectInstanceRef o)
        {
            var line = new QuickLine($"{o.Parent.IndividualAddressString}  {Chosen.NameOf(o)}", () => Try(() =>
            {
                SetOverview(false);
                Workbench.Link([o], [to]);
                Word.Text = $"{Chosen.NameOf(to)} linked with {Chosen.NameOf(o.Parent)}, {Chosen.NameOf(o)}";
            })) { Icon = Icons.Objects, Details = Join(ProjectTree.NameOf(o.Parent), o.Parent.Building is { } room ? ProjectWords.PlaceOf(room) : null, o.Description, o.Parent.Description), Note = Workbench.LinksOf(o) };
            if (IsLinked(o, to)) line.Off = "Already linked";
            else if (AddressPlan.Check(to, [o]).Error != null) line.Details = Join("different data type", line.Details);
            return line;
        }
    })) { Hint = "Group object or device", Help = "" };

    // ------------------------------------------------------------ rooms

    /// <summary>Asks for the room of devices.</summary>
    private QuickStep RoomStep(Chosen c)
    {
        Device[] devices = [.. c.Things.Cast<Device>()];
        void Put(BuildingPart? room, Func<BuildingPart>? make = null) => Try(() =>
        {
            SetOverview(false);
            _model!.Edit("Room", () => { room ??= make?.Invoke(); foreach (var d in devices) Workbench.SetRoom(d, room?.Id ?? ""); });
            if (room != null) UsedHere.Note(KeyOf(room));
            ShowStill(c, room == null ? $"{c.Text} removed from the room" : $"{c.Text} assigned to {Chosen.NameOf(room)}");
        });
        return new($"Put {The(c)} into", With(c.Things, () =>
        {
            BuildingPart?[] now = [.. devices.Select(d => d.Building).Distinct()];
            var present = now is [{ } one] ? one : null;
            var used = UsedHere.Last.Select(ThingOf).OfType<BuildingPart>().Where(b => b != present).Take(5).ToList();
            QuickLine LineOf(BuildingPart b)
            {
                var line = LineTo(b, () => Put(b));
                if (b == present) line.Note = "current";
                return line;
            }
            // Devices are rather in a room or a cabinet than in the building itself.
            var all = AllOf("Rooms and other building parts", Thing.BuildingPart, o => LineOf((BuildingPart)o), isLater: o => ((BuildingPart)o).BuildingParts.Count > 0);
            all.Does = "assign";
            // A new room is mostly beside the last one.
            var near = present ?? used.FirstOrDefault();
            var where = near?.ParentBuildingPart ?? near ?? (devices[0].Installation.Buildings.Of<BuildingPart>().ToList() is [var house] ? house : null);
            return
            [
                new("Recent", used.Select(LineOf)) { When = QuickWhen.Empty, Does = "assign" },
                all,
                new("New", t => t.Trim() is { Length: > 0 } name ? [NewRoom(name, where)] : []) { Weight = 0.5, Does = "create and assign" },
                new("No room", now.Any(b => b != null) ? [new QuickLine("Remove from the room", () => Put(null)) { Icon = Icons.Close }] : []) { Does = "remove" },
            ];
        })) { Hint = "Room, or name of a new room" };

        QuickLine NewRoom(string name, BuildingPart? where) => new($"New room “{name}”", () => Put(null, () => Room(name, where)))
        {
            Icon = Icons.Add, Details = where == null ? "without a building" : $"in {ProjectWords.PlaceOf(where)}",
            Next = () => new($"New room “{name}”", With(c.Things, () =>
            {
                var places = AllOf("Location", Thing.BuildingPart, o => LineTo(o, () => Put(null, () => Room(name, (BuildingPart)o))));
                places.Does = "create and assign";
                return [places];
            })) { Hint = "Building or floor" },
        };
        BuildingPart Room(string name, BuildingPart? where) => (where?.BuildingParts ?? devices[0].Installation.Buildings).Add(name, 1, BuildingPartType.Room).First();
    }

    // ------------------------------------------------------------ move

    /// <summary>What things of a kind can be moved into.</summary>
    private static Thing PlacesOf(Thing kind) => kind switch
    {
        Thing.Device => Thing.Line | Thing.Segment,
        Thing.Segment => Thing.Line,
        Thing.Line => Thing.Area,
        Thing.GroupAddress => Thing.MiddleGroup | Thing.GroupRange,
        Thing.MiddleGroup => Thing.MainGroup,
        Thing.GroupRange => Thing.GroupRange,
        Thing.BuildingPart or Thing.Function => Thing.BuildingPart,
        Thing.Trade => Thing.Trade,
        _ => Thing.None,
    };

    /// <summary>Things of one kind that can be somewhere else too. In a project without middle groups the main groups are all beside each other.</summary>
    private static bool CanMove(Chosen c) => c.Parts.Count == 1 && c.Things.All(t => t is not GroupRange { Type: GroupRange.GroupRangeType.TwoLevelMainGroup });

    /// <summary>What a thing is in now, or null when it is in nothing else.</summary>
    private static DomObject? PlaceOf(DomObject o) => o switch
    {
        Device d => d.Up<Line>() is { Segments.Count: 1 } line ? line : d.Up<Segment>(),
        Segment s => s.Parent,
        Line l => l.Parent,
        GroupAddress g => g.Parent,
        GroupRange r => r.ParentRange,
        BuildingPart b => b.ParentBuildingPart,
        BuildingFunction f => f.ParentBuildingPart,
        Trade t => t.ParentTrade,
        _ => null,
    };

    /// <summary>Asks where things go that are at a wrong place.</summary>
    private QuickStep MoveStep(Chosen c)
    {
        var inside = c.Things.SelectMany(t => t.Element().DescendantsAndSelf()).ToHashSet();
        // A device goes to one segment of a line, where there are several.
        bool Fits(DomObject to) => !inside.Contains(to.Element()) && !(c.Kinds == Thing.Device && to is Line { Segments.Count: > 1 })
            && c.Things.Any(t => PlaceOf(t) != to) && Workbench.InstallationOf(to, _model!) == Workbench.InstallationOf(c.Things[0], _model!) && Workbench.CanPaste(c.Things, to);
        void Move(object to, string where) => Try(() =>
        {
            SetOverview(false);
            Workbench.Paste([.. c.Things.Where(t => PlaceOf(t) != to as DomObject || to is Place)], to, true);
            if (to is DomObject o) UsedHere.Note(KeyOf(o));
            ShowMade(c.Things);
            Word.Text = $"{c.Text} moved to {where}";
        });
        return new($"Move {The(c)} to", With(c.Things, () =>
        {
            var places = PlacesOf(c.Kinds);
            QuickLine LineOf(DomObject to)
            {
                var line = LineTo(to, () => Move(to, Chosen.NameOf(to)));
                // One sees which address it gets there.
                if (c.Things is [Device d] && Workbench.Near<Line>(to) is { } on) line.Note = Workbench.AddressIn(on, d);
                else if (c.Things is [GroupAddress g] && to is GroupRange range) line.Note = Workbench.NextFree(g.ParentInstallation, null, range);
                if (c.Things.Count == 1 && line.Note is "" or null && c.Kinds is Thing.Device or Thing.GroupAddress) line.Off = "No free address";
                return line;
            }
            var used = UsedHere.Last.Select(ThingOf).OfType<DomObject>().Where(o => (Chosen.KindOf(o) & places) != Thing.None && Fits(o)).Take(5).ToList();
            var all = AllOf("Location", places, LineOf, Fits);
            all.Does = "move";
            // What is in another one of its kind can also stand by itself.
            var part = c.Kinds switch { Thing.BuildingPart => Part.Buildings, Thing.Trade => Part.Trades, Thing.GroupRange => Part.GroupAddresses, _ => (Part?)null };
            QuickLine[] top = part is { } p && c.Things.Any(t => PlaceOf(t) != null) ? [new("Top level", () => Move(new Place(Workbench.InstallationOf(c.Things[0], _model!), p), "the top level")) { Icon = Icons.Folder }] : [];
            return
            [
                new("Recent", used.Select(LineOf)) { When = QuickWhen.Empty, Does = "move" },
                all,
                new("Top", top) { Does = "move" },
                new("", all.Things.Count == 0 && top.Length == 0 ? [new QuickLine("No other destination") { IsText = true }] : []),
            ];
        })) { Hint = "Destination" };
    }

    // ------------------------------------------------------------ another product, another program

    /// <summary>Products, each with a line that does something with it. Without a program it could not take the place of a device that has one.</summary>
    private static QuickGroup Substitutes(string name, Products some, Func<CatalogEntry, QuickLine> line)
    {
        var fitting = some.Where(e => e.Program.Length > 0);
        return new(name, fitting.Words, i => line(fitting.All[i])) { Does = "replace" };
    }

    /// <summary>Asks what comes in the place of devices: a product, or a device with all its parameters.</summary>
    private QuickStep ReplaceStep(Chosen c)
    {
        Device[] devices = [.. c.Things.Cast<Device>()];
        return new($"Replace {The(c)} with", With(c.Things, () =>
        {
            ReadLibrary();
            var (offer, present) = (Offered, devices.Select(ProductOf).Distinct().ToList());
            QuickLine One(CatalogEntry e)
            {
                var line = LineOf(e, () => ReplaceBy(c, e, e.Name));
                if (!DeviceTemplate.Is(e) && present is [{ } only] && _model!.File.FindProduct(e.Id) is { } item && ProductOf(item) == only) line.Off = "Current product";
                return line;
            }
            var used = Substitutes("Used before", offer.Others.Only(_library.Used), One);
            used.When = QuickWhen.Empty;
            var others = AllOf("Devices of this project (with parameters)", Thing.Device, o => LineTo(o, () => ReplaceBy(c, o, Chosen.NameOf(o))), o => !devices.Contains(o) && ((Device)o).Hardware2Program?.ApplicationProgram != null);
            (others.Does, others.Weight) = ("replace", 0.8);
            return
            [
                Substitutes("In this project", offer.Own, One), used, Substitutes("Device templates", offer.Kept, One), Substitutes("Catalog", offer.Others, One), others,
                new("Products", MoreProducts) { When = offer.All.All.Count == 0 ? QuickWhen.Always : QuickWhen.Nothing },
            ];
        })) { Hint = "Replacement product" };
    }

    private static (string?, string?) ProductOf(Device d) => ((string?)d.Element().Attribute("ProductRefId"), (string?)d.Element().Attribute("Hardware2ProgramRefId"));
    private static (string?, string?) ProductOf(System.Xml.Linq.XElement item) => ((string?)item.Attribute("ProductRefId"), (string?)item.Attribute("Hardware2ProgramRefId"));

    /// <param name="by">The product or the device.</param>
    private void ReplaceBy(Chosen c, object by, string name)
    {
        var again = false;
        Try(() =>
        {
            SetOverview(false);
            var (m, devices) = (_model!, c.Things.Cast<Device>().ToList());
            using var replacement = Waiting(() => by switch
            {
                Device d => DeviceReplacement.By(m, devices, DeviceSource.Of(d)),
                CatalogEntry e when DeviceTemplate.Is(e) => DeviceReplacement.By(m, devices, DeviceSource.Open(e.File)),
                _ => DeviceReplacement.By(m, devices, (CatalogEntry)by),
            });
            IReadOnlyList<ProgramReport> reports;
            // Where the program stays, the links stay. Another one has other group objects, so that is looked at first.
            if (!replacement.IsClear)
            {
                var window = new ReplaceWindow(Frame, replacement, name);
                window.ShowDialog();
                (again, reports) = (window.WantsAnother, window.Reports);
                if (!window.IsDone) return;
            }
            else reports = Waiting(replacement.Do);
            if (by is CatalogEntry product && !DeviceTemplate.Is(product)) _library.NoteUse(product.Id);
            if (!IsKept(reports)) return;
            var lost = replacement.Lost.Count;
            ShowStill(c, $"{(devices.Count == 1 ? devices[0].IndividualAddressString : $"{devices.Count} devices")} replaced{(lost > 0 ? $", links of {lost} group {(lost == 1 ? "object" : "objects")} lost" : "")}. Download required.");
        });
        if (again) ShowStep(() => ReplaceStep(c));
    }

    /// <summary>Shows what has become of the parameters and the links, when something is lost or new. Without an OK all of it is as it was.</summary>
    private bool IsKept(IReadOnlyList<ProgramReport> reports)
    {
        if (reports.All(r => r.Lost.Count == 0 && r.Added.Count == 0)) return true;
        var history = _model!.File.History;
        var step = history.Undoable[^1];
        if (new FormWindow(Frame, Forms.Updated(reports)).ShowDialog() == true) return true;
        if (history.Undoable is [.., var last] && last == step) history.Undo();
        return false;
    }

    /// <summary>Asks for the version of the program that devices get.</summary>
    private QuickStep UpdateStep(Chosen c)
    {
        Device[] devices = [.. c.Things.Cast<Device>()];
        // The product databases have to be opened to find that, so it is not done with each letter.
        var known = (Library: (IReadOnlyList<CatalogEntry>?)null, Version: -1, All: (IReadOnlyList<ProgramChoice>)[]);
        var present = "";
        return new($"Update {The(c)} to", With(c.Things, () =>
        {
            ReadLibrary();
            if (known.Library != _library.Entries || known.Version != _model!.Version) known = (_library.Entries, _model!.Version, Waiting(() => new ProgramUpdate(_model).Choices(devices[0], _library.Entries)));
            present = VersionOf(devices[0]);
            QuickLine LineOf(ProgramChoice choice) => new($"{choice.Entry.Version}  {choice.Entry.Name}", () => UpdateBy(c, choice.Entry))
            {
                Icon = Icons.Device, Details = Join(choice.Entry.OrderNumber, choice.IsSameProduct ? null : "different product", choice.IsMeant ? $"replaces {present}" : null),
                Note = choice.Entry.File.Length == 0 ? "in this project" : "catalog",
            };
            if (known.All.Count > 0) return [new("Versions", known.All.Select(LineOf)) { Does = "update" }, new("Products", MoreProducts) { When = QuickWhen.Nothing }];
            return [new("", [new QuickLine($"No other version than {present} in the project or the catalog") { IsText = true }]), new("Products", MoreProducts)];
        })) { Hint = $"New version (current: {VersionOf(devices[0])})" };
        static string VersionOf(Device d) => d.Hardware2Program?.ApplicationProgram is { } p ? ProgramUpdate.Text(ProgramUpdate.VersionOf(p.Id).Version) : "";
    }

    private void UpdateBy(Chosen c, CatalogEntry to) => Try(() =>
    {
        SetOverview(false);
        var (m, devices) = (_model!, c.Things.Cast<Device>().ToList());
        var reports = Waiting(() => new ProgramUpdate(m).Do(devices, to));
        if (IsKept(reports)) ShowStill(c, $"{c.Text} updated to version {to.Version}{(reports.All(r => r.Lost.Count == 0) ? ", no data lost" : "")}. Download required.");
    });

    // ------------------------------------------------------------ a value for the bus

    /// <summary>Asks for the value that is written to a group address. Where there are several, for the address first.</summary>
    private QuickStep WriteStep(Chosen c) => GroupsIn(c) is [var one] ? ValueStep(one) : new($"Write to {c.Text}", With(c.Things, () =>
        [new("Group addresses", c.Things.SelectMany(GroupsIn).Where(g => g != null).Distinct().Select(g => LineTo(g, () => ValueStep(g.Address)))) { Does = "next" }])) { Hint = "Group address" };

    private QuickStep ValueStep(ushort address)
    {
        var names = Names;
        var (type, title) = (names.TypeOf(address), names.Title(address));
        var values = names.Values ?? BusNames.Raw;
        // What stands in a list is there with its name. Everything else is typed.
        var choices = values.Choices(type);
        return new($"Write to {title}", () =>
        [
            new("Value", choices.Select(v => new QuickLine(v, () => Write(v)) { Icon = Icons.Address })) { Does = "write", Most = 12 },
            new("Value", t => Typed(t.Trim())) { Does = "write" },
        ]) { Hint = names.NameOfType(type) is { Length: > 0 } name ? $"Value ({name})" : "Value", Help = "" };

        IEnumerable<QuickLine> Typed(string text)
        {
            if (text.Length == 0 || choices.Contains(text, StringComparer.CurrentCultureIgnoreCase)) return [];
            string? why = null, shown = null;
            try { shown = Read(text) is var (bytes, isShort) ? values.Text(type, bytes, isShort) : null; }
            catch (ValueException e) { why = e.Message; }
            // Of a list one may have typed only a part of a name so far.
            return why != null && choices.Any(v => v.Contains(text, StringComparison.CurrentCultureIgnoreCase)) ? [] : [new(shown ?? text, () => Write(text)) { Icon = Icons.Address, Off = why }];
        }
        (byte[] Value, bool IsShort) Read(string text)
        {
            var (value, isShort) = values.Value(type, text);
            return (value, isShort || value is [< 64] && values.IsShort(type) == true);
        }
        void Write(string text) => WithBus(async link =>
        {
            var (value, isShort) = Read(text);
            var t = Telegram.ToGroup(Service.GroupValueWrite, address, value, isShort);
            var isDone = await Task.Run(() => link.Send(t));
            TellOfGroup(isDone ? $"{title}: {names.Value(t, type)} (sent)" : $"{title}: {names.Value(t, type)} (not confirmed)");
        });
    }

    /// <summary>Asks for a group address of the project, for somebody who wants to do something with it.</summary>
    private QuickStep GroupStep(Action<ushort> take) => new("Group address", () =>
    {
        var all = AllOf("Group addresses", Thing.GroupAddress, o => LineTo(o, () => take(((GroupAddress)o).Address)), o => ((GroupAddress)o).ParentInstallation == _model!.Project.DefaultInstallation);
        all.Does = "select";
        return [all];
    }) { Hint = "Address or name" };

    // ------------------------------------------------------------ the bus, and sessions

    /// <summary>Asks for the interface to the bus. Those that were used before are there at once, and what answers in the network follows.</summary>
    private QuickStep ConnectStep()
    {
        var all = Interfaces;
        _ = Search();
        return new("Connect to", () =>
        [
            new("Interfaces", all.All.Select(LineOf)) { Does = "connect", Most = 12 },
            new("Address", t => TypedWay(t.Trim(), true)) { Does = "connect", Weight = 1.2 },
            // With nothing to choose yet the first that answers takes this place, and Enter is for that one.
            new("", all.State is not { } state ? [] : [new QuickLine(state) { Off = "" }]) { When = QuickWhen.Empty, Now = all.All.Count == 0 ? 0 : -1 },
            new("Address", t => TypedWay(t.Trim(), false)) { Does = "connect", When = QuickWhen.Nothing },
            new("More",
            [
                new QuickLine("Connection settings…", () => AskToConnect()) { Icon = Icons.Settings, Details = "names, passwords and keys", Also = "secure keyring other questions add remove test" },
                new QuickLine("Listen only", () => ListenOnly(!Bus.Info.ListensOnly)) { Icon = Icons.Monitor, Details = "sending is blocked", Note = Bus.Info.ListensOnly || Preferences.Current.ListenOnly ? "on" : "off" },
            ]) { Does = "run" },
        ]) { Hint = "Interface or IP address" };

        async Task Search()
        {
            all.Changed += ShowWords;
            try { await all.Search(); }
            finally { all.Changed -= ShowWords; }
        }
        QuickLine LineOf(BusChoice c) => new(c.Name, () => Connect(c)) { Icon = Icons.Bus, Details = Join(c.Where, c.Address, c.About), Also = c.Way.Kind.ToString(), Note = NoteOf(c) };
        // A number of the network is surely meant so. A name may be the beginning of anything.
        IEnumerable<QuickLine> TypedWay(string text, bool isNumber)
        {
            if (text.Length == 0 || text.Contains(' ') || isNumber != System.Net.IPAddress.TryParse(text.Split(':')[0], out _) || isNumber && text.Split('.').Length != 4) yield break;
            BusWay? way = null;
            var why = Refusal(() => way = ConnectWindow.WayTo(text));
            // It is among the others with its name, and there one also knows whether it wants a password.
            if (way != null && all.All.Any(c => c.Way.IsLike(way))) yield break;
            yield return new($"Interface at {text}", () => Connect(way!)) { Icon = Icons.Bus, Off = why };
        }
    }

    /// <summary>Asks for the session that this window goes to.</summary>
    private QuickStep AttachStep()
    {
        var all = Sessions.All();
        return new("Attach to", () =>
        [
            all.Count == 0 ? new("", [new QuickLine("No sessions") { IsText = true }]) { When = QuickWhen.Empty } : SessionLines(all),
            new("", text => TypedSession(text.Trim())) { Does = "attach" },
            new("", [new QuickLine("On another computer…") { Icon = Icons.Link, Details = "over ssh", Also = "remote", Next = ComputerStep }]),
        ]) { Hint = "Session" };
    }
}
