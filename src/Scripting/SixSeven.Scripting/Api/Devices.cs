using System.Globalization;
using System.Net;
using Jint.Native;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

[Doc("Device.")]
internal sealed class DeviceApi(Scope scope, Device dom) : ApiObject<Device>(scope, dom)
{
    public override string ToString() => $"{Address ?? "-"} {(Dom.Name.Length > 0 ? Dom.Name : Dom.Product?.Text)}".Trim();

    [Doc("Individual address, for example \"1.1.5\", or null. Setting it moves the device to that line.")]
    public string? Address
    {
        get => Dom.IndividualAddress == null ? null : Dom.IndividualAddressString;
        set
        {
            if (value == Address) return;
            if (value == null) { Number = null; return; }
            var (line, number) = ProjectApi.Parts(value) is [var a, var l, var n] ? ($"{a}.{l}", n) : throw new ScriptMistake($"\"{value}\" is not a valid individual address, for example \"1.1.5\".");
            if (Dom.Line is { } own && own.AddressString == line) Number = number; else MoveTo(Scope.Project.Line(line), number);
        }
    }
    [Doc("Last part of the individual address, 0 to 255, or null.")]
    public int? Number
    {
        get => Dom.Address;
        set
        {
            if (value is { } n) CheckNumber(Scope, Dom.Line, n, Dom);
            Change("number", (int?)Dom.Address, value, () => { Dom.Address = (ushort?)value; Scope.DevicesChanged(); });
        }
    }

    /// <summary>Makes sure that a device can have a number: they go from 0 to 255, and in a line each belongs to one device.</summary>
    /// <param name="but">The device that gets the number, which may have it already.</param>
    internal static void CheckNumber(Scope scope, Line? line, int number, Device? but = null)
    {
        if (number is < 0 or > 255) throw new ScriptMistake($"The device number must be between 0 and 255, not {number}.");
        if (line != null && scope.Devices.TryGetValue($"{line.AddressString}.{number}", out var taken) && taken != but) throw new ScriptMistake($"{line.AddressString}.{number} is in use: {scope.Of(taken)!.Label}.");
    }
    [Doc("Name. Often empty.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("Completion status.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("True if the device is locked against changes.")]
    public bool IsLocked { get => Dom.IsLockedForEditing; set => Change("locked", Dom.IsLockedForEditing, value, () => Dom.IsLockedForEditing = value); }
    [Doc("Installation notes.")]
    public string InstallationHints { get => Dom.InstallationHints; set => Change("installation hints", Dom.InstallationHints, value ?? "", () => Dom.InstallationHints = value ?? ""); }

    [Doc("Name of the product.")]
    public string Product => Dom.Product?.Text ?? "";
    [Doc("Order number of the product.")]
    public string OrderNumber => Dom.Product?.OrderNumber ?? "";
    [Doc("Manufacturer.")]
    public string Manufacturer => Dom.Product?.Parent?.Parent?.Name ?? "";
    [Doc("Name of the application program.")]
    public string Program => Dom.Hardware2Program?.ApplicationProgram?.Name ?? "";
    [Doc("Version of the application program, for example \"1.2\".")]
    public string ProgramVersion => Dom.Hardware2Program?.ApplicationProgram is { } p ? $"{p.ApplicationVersion >> 4}.{p.ApplicationVersion & 15}" : "";
    [Doc("Serial number (12 hexadecimal digits), or null if it is unknown.")]
    public string? SerialNumber => Dom.SerialNumber is { Length: > 0 } s ? Convert.ToHexString(s) : null;
    [Doc("True for a line or area coupler.")]
    public bool IsCoupler => Dom.IsCoupler;
    [Doc("True if the device supports KNX Data Secure.")]
    public bool IsSecure => Dom.IsSecureEnabled;
    [Doc("Bus current in mA.")]
    public double BusCurrent => Dom.Product?.Parent?.BusCurrent ?? 0;

    [Doc("True if secure commissioning is activated. The keys are created by the program and are not available to scripts.")]
    public bool SecureCommissioning
    {
        get => Dom.DeviceSecurityMode;
        set
        {
            if (value && !IsSecure) throw new ScriptMistake($"{this} does not support KNX Secure.");
            Change("secure commissioning", Dom.DeviceSecurityMode, value, () => Dom.DeviceSecurityMode = value);
        }
    }
    [Doc("Maximum number of group addresses, or 0 if it is unknown.")]
    public int MaxAddresses => (int)Math.Min(Dom.MaxAddresses, int.MaxValue);
    [Doc("Maximum number of links, or 0 if it is unknown.")]
    public int MaxLinks => (int)Math.Min(Dom.MaxAssociations, int.MaxValue);
    [Doc("Bus interfaces of the device: tunnels of an IP interface, or the USB connection.")]
    public InterfaceApi[] Interfaces => Scope.All<InterfaceApi>(Dom.BusInterfaces);
    [Doc("Additional individual addresses, usually for tunnels, for example [\"1.1.250\"].")]
    public string[] ExtraAddresses => [.. Dom.AdditionalAddresses.Select(a => $"{a >> 12}.{a >> 8 & 15}.{a & 255}")];
    [Doc("IP settings, or null for a device without IP.", Type = "{ fixed: boolean; address: string; mask: string; gateway: string } | null")]
    public Dictionary<string, object?>? Ip => !HasIp ? null : new() { ["fixed"] = Dom.IpConfig.Assign == IpConfigAssignments.Fixed, ["address"] = Text(Dom.IpConfig.IpAddress), ["mask"] = Text(Dom.IpConfig.SubnetMask), ["gateway"] = Text(Dom.IpConfig.DefaultGateway) };
    private bool HasIp => Inside.HasIp(Dom);
    private static string Text(IPAddress? a) => a is null || a.Equals(IPAddress.None) ? "" : a.ToString();
    [Doc("Sets a fixed IP address. Without options, the address is assigned automatically (DHCP).")]
    public void SetIp(IpOptions? options = null)
    {
        if (!HasIp) throw new ScriptMistake($"{this} is not an IP device.");
        IPAddress Of(string? text, string what, bool isNeeded) => text is { Length: > 0 } ? IPAddress.TryParse(text, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && text.Count(c => c == '.') == 3 ? a : throw new ScriptMistake($"\"{text}\" is not a valid {what}.")
            : isNeeded ? throw new ScriptMistake("A fixed IP address requires address and mask: { address: \"192.168.1.20\", mask: \"255.255.255.0\", gateway: \"192.168.1.1\" }.") : IPAddress.None;
        var now = options == null ? new IPConfig(IpConfigAssignments.Auto, IPAddress.None, IPAddress.None, IPAddress.None, Dom.IpConfig.MacAddress)
            : new(IpConfigAssignments.Fixed, Of(options.Address, "IP address", true), Of(options.Mask, "subnet mask", true), Of(options.Gateway, "gateway address", false), Dom.IpConfig.MacAddress);
        static string Show(IPConfig c) => c.Assign == IpConfigAssignments.Fixed ? $"{Text(c.IpAddress)} / {Text(c.SubnetMask)}, {Text(c.DefaultGateway)}" : "automatic";
        Change("IP address", Show(Dom.IpConfig), Show(now), () => Dom.IpConfig = now);
    }

    [Doc("True if the device has an address and its current configuration is not completely downloaded.")]
    public bool NeedsDownload => Dom.HasIndividualAddress && !(Dom.IndividualAddressLoaded && Dom.ApplicationProgramLoaded && Dom.ParametersLoaded && Dom.CommunicationPartLoaded && (Dom.MediumConfigLoaded || !HasIp));
    [Doc("True if the individual address has been downloaded.")]
    public bool IsAddressLoaded => Dom.IndividualAddressLoaded;
    [Doc("True if the application program has been downloaded.")]
    public bool IsProgramLoaded => Dom.ApplicationProgramLoaded;
    [Doc("True if the current parameters have been downloaded.")]
    public bool AreParametersLoaded => Dom.ParametersLoaded;
    [Doc("True if the current links and flags have been downloaded.")]
    public bool AreGroupsLoaded => Dom.CommunicationPartLoaded;
    [Doc("Time of the last download, or null.")]
    public DateTime LastDownload => Dom.LastDownload;
    [Doc("Time of the last change, or null.")]
    public DateTime LastModified => Dom.LastModified;

    [Doc("Line of the device, or null.")]
    public LineApi? Line => (LineApi?)Scope.Of(Dom.Line);
    [Doc("Segment of the device, or null.")]
    public SegmentApi? Segment => Dom.Line == null ? null : (SegmentApi?)Scope.Of(Dom.Segment);
    [Doc("Room, cabinet or other space of the device, or null. Set it to move the device.")]
    public SpaceApi? Space
    {
        get => (SpaceApi?)Scope.Of(Dom.Building);
        set => Change("space", Space?.Path, value?.Path, () => { if (value == null) Dom.Building.Unlink(Dom); else value.Dom.Link(Dom); });
    }
    [Doc("Trade of the device, or null. Set it to assign the device to a trade.")]
    public TradeApi? Trade
    {
        get => (TradeApi?)Scope.Of(Dom.Trade);
        set => Change("trade", Trade?.Path, value?.Path, () => { if (value == null) Dom.Trade.Unlink(Dom); else value.Dom.Link(Dom); });
    }

    // ------------------------------------------------------------ group objects

    [Doc("Group objects that are active with the current parameters.")]
    public GroupObjectApi[] Objects => Scope.All<GroupObjectApi>(Dom.ActiveComObjectInstanceRefs);
    [Doc("All group objects of the application program, including inactive ones.")]
    public GroupObjectApi[] AllObjects => Scope.All<GroupObjectApi>(Dom.ComObjectInstanceRefs);
    [Doc("Active channels with their group objects.")]
    public ChannelApi[] Channels => Scope.All<ChannelApi>(Dom.ActiveChannelInstances);
    [Doc("All group addresses linked to active group objects.")]
    public GroupAddressApi[] Addresses => [.. Objects.SelectMany(o => o.Links).Distinct()];

    [Doc("Active group object with this number, or with this name, text or function if it is unique.", Type = "GroupObject")]
    public GroupObjectApi Object([Accepts("number | string")] object number)
    {
        if (number is long n)
        {
            var known = Objects;
            return known.FirstOrDefault(o => o.Number == n) ?? throw new ScriptMistake(Dom.ComObjectInstanceRefs.Of<ComObjectInstanceRef>().Any(o => o.Number == n)
                ? $"Group object {n} of {this} is not active with the current parameters."
                : $"{this} has no group object {n}. Available: {Near.Some(known.Select(o => o.ToString()), 12)}.");
        }
        var text = Convert.ToString(number, CultureInfo.InvariantCulture)!;
        var found = Called(text);
        return Scope.Only(found, "group object", text, () => Objects.SelectMany(o => new[] { o.Text, o.Function, o.Name }), $" Available in {this}: {Near.Some(Objects.Select(o => o.ToString()), 12)}.");
    }

    [Doc("Active group object with this number, or the first one with this name, text or function; null if there is none.", Type = "GroupObject | null")]
    public GroupObjectApi? FindObject([Accepts("number | string")] object number) =>
        number is long n ? Objects.FirstOrDefault(o => o.Number == n) : Called(Convert.ToString(number, CultureInfo.InvariantCulture)!).FirstOrDefault();

    private GroupObjectApi[] Called(string text)
    {
        bool Is(string t) => t.Equals(text, StringComparison.OrdinalIgnoreCase);
        return [.. Objects.Where(o => Is(o.Text) || Is(o.Function) || Is(o.Name) || Is(o.Description) || Is($"{o.Text} {o.Function}") || Is($"{o.Text} - {o.Function}"))];
    }

    // ------------------------------------------------------------ parameters

    [Doc("Parameters that are visible with the current settings.")]
    public ParameterApi[] Parameters => [.. Scope.All<ParameterApi>(Every(d => d.ActiveParameterInstanceRefs, m => m.ActiveParameterInstanceRefs)).Where(p => p.IsActive && p.IsVisible)];
    [Doc("All parameters of the application program, including hidden ones.")]
    public ParameterApi[] AllParameters => Scope.All<ParameterApi>(Every(d => d.ParameterInstanceRefs, m => m.ParameterInstanceRefs));

    private IEnumerable<DomObject> Every(Func<Device, IEnumerable<ParameterInstanceRef>> own, Func<ModuleInstance, IEnumerable<ParameterInstanceRef>> inModule) =>
        own(Dom).Concat(Dom.ModuleInstances.Of<ModuleInstance>().SelectMany(inModule)).Distinct();

    [Doc("Parameter with this text, internal name or identifier, if it is unique.")]
    public ParameterApi Parameter(string name)
    {
        var found = Matching(name);
        if (found.Length == 0 && AllParameters.Any(p => p.Is(name))) throw new ScriptMistake($"Parameter \"{name}\" of {this} is not active with the current parameters.");
        if (found.Length > 1) throw new ScriptMistake($"{found.Length} parameters of {this} have the name \"{name}\". Specify the internal name or the identifier: {Near.Some(found.Select(p => $"{p.InternalName} ({p.Id}) = {p.Text}"))}.");
        return found.Length == 1 ? found[0] : throw new ScriptMistake($"{this} has no parameter \"{name}\".{Near.Suggest(name, Parameters.SelectMany(p => new[] { p.Name, p.InternalName }))}");
    }

    [Doc("First parameter with this text, internal name or identifier; null if there is none.")]
    public ParameterApi? FindParameter(string name) => Matching(name).FirstOrDefault();

    private ParameterApi[] Matching(string name)
    {
        var all = Parameters;
        // The identifier means one for sure, and the internal name is more exact than the text.
        return all.Where(p => p.Id == name).ToArray() is { Length: > 0 } byId ? byId : all.Where(p => p.InternalName == name).ToArray() is { Length: > 0 } byName ? byName : [.. all.Where(p => p.Is(name))];
    }

    [Doc("Value of a parameter.")]
    public object? Get(string name) => Parameter(name).Value;
    [Doc("Sets a parameter. For a choice, the text or the value of an entry.")]
    public void Set(string name, object value) => Parameter(name).Value = value;

    [Doc("Resets all parameters to their default values and returns the number of changed parameters.")]
    public int ResetParameters()
    {
        var count = 0;
        // One parameter may hide others, which are as they were then: so all are asked, and not only those that are seen.
        foreach (var p in AllParameters.Where(p => !p.IsDefault && p.CanBeSet)) { p.Reset(); count++; }
        return count;
    }
    [Doc("Copies the parameters of another device with the same application program or another version of it. Returns the internal names of the parameters that could not be copied.")]
    public string[] CopyParametersFrom(DeviceApi device)
    {
        if (device.Dom == Dom) return [];
        var (mine, theirs) = (Dom.Hardware2Program?.ApplicationProgram, device.Dom.Hardware2Program?.ApplicationProgram);
        if (mine is null || theirs is null || mine.ApplicationNumber != theirs.ApplicationNumber || mine.Manufacturer != theirs.Manufacturer)
            throw new ScriptMistake($"Different application programs: {device} has {device.Program}, {this} has {Program}. Parameters can only be copied between devices with the same application program.");
        // The identifiers of one program differ only in the number of the device, and those of another version in that of the program too.
        static string Key(ParameterApi p) => p.Id[p.Id.IndexOf("_P-", StringComparison.Ordinal) is var at and >= 0 ? at.. : ..] + "|" + p.InternalName;
        var (own, odd) = (AllParameters.ToLookup(Key), new List<string>());
        foreach (var p in device.AllParameters.Where(p => p.CanBeSet))
        {
            if (own[Key(p)].FirstOrDefault() is not { } here) { if (!p.IsDefault) odd.Add(p.InternalName); continue; }
            try { if (p.Value is { } value) here.Value = value; }
            catch (ScriptMistake) { odd.Add(p.InternalName); }
        }
        return [.. odd];
    }

    // ------------------------------------------------------------ moving, copying, removing

    [Doc("Moves the device to a line. Without a number, the current one is kept if it is free; otherwise the first free one is used.")]
    public void MoveTo(LineApi line, int? number = null)
    {
        var target = line.Dom;
        if (number is { } n) CheckNumber(Scope, target, n, Dom);
        var label = Label;
        if (Dom.Line != target) target.Link([Dom]);
        if (number is { } to) Dom.Address = (ushort)to;
        Scope.DevicesChanged();
        Scope.Note(ChangeKind.Move, label, $"to {Address}");
    }

    [Doc("Removes the device from its line. It remains in the project without a line.")]
    public void Unassign()
    {
        if (Dom.Line == null) return;
        var label = Label;
        Scope.Installation.UnassignedDevices.Move(Dom);
        Scope.DevicesChanged();
        Scope.Note(ChangeKind.Move, label, "out of its line");
    }

    [Doc("Copies the device with its parameters. links: \"none\" (default), \"keep\" for the same group addresses, or a group in which new addresses are created for the copies.")]
    public DeviceApi[] Copy(CopyOptions? options = null)
    {
        options ??= new();
        if (options.Count is < 1 or > 255) throw new ScriptMistake("count must be between 1 and 255.");
        var strategy = options.Links switch
        {
            null => GroupAddressStrategy.DontCopy(),
            Face { Target: GroupApi g } => GroupAddressStrategy.CreateNewThisRange(g.Dom, AddressAllocations.FirstFree),
            var l when l.ToString() == "keep" => GroupAddressStrategy.Keep(),
            var l when l.ToString() == "none" => GroupAddressStrategy.DontCopy(),
            var l => GroupAddressStrategy.CreateNewThisRange(Scope.Project.Group(l.ToString()).Dom, AddressAllocations.FirstFree),
        };
        var target = options.Line?.Dom ?? Dom.Line ?? throw new ScriptMistake($"{this} is not assigned to a line. Specify one: {{ line: \"1.1\" }}.");
        var made = Scope.Installation.AllDevices.Copy([Dom], target, (ushort)options.Count, strategy, options.Number == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(options.Number ?? 0)).ToList();
        Scope.DevicesChanged();
        Scope.AddressesChanged();
        var all = Scope.All<DeviceApi>(made);
        for (var i = 0; i < all.Length; i++)
        {
            if (options.Name is { } name) all[i].Dom.Name = Named(all.Length == 1 ? name : $"{name} {i + 1}");
            options.Space?.Dom.Link(all[i].Dom);
            Scope.Note(ChangeKind.Add, all[i].Label, $"copy of {this}");
        }
        return all;
    }

    [Doc("Removes the device from the project.")]
    public void Remove()
    {
        Gone(() => Scope.Installation.AllDevices.Delete(Dom));
        Scope.DevicesChanged();
    }
}

[Doc("Options for copies of a device.")]
internal sealed class CopyOptions : Options
{
    [Doc("Number of copies, 1 to 255. Default: 1.")] public int Count { get; set; } = 1;
    [Doc("Line for the copies. Default: the line of the device.")] public LineApi? Line { get; set; }
    [Doc("First number to try. Default: the first free one.")] public int? Number { get; set; }
    [Doc("Links of the copies: \"none\" (default), \"keep\", or a group for new addresses.", Type = "\"none\" | \"keep\" | Group | string")] public JsValue? Links { get; set; }
    [Doc("Name of the copies. Several copies are numbered.")] public string? Name { get; set; }
    [Doc("Space for the copies. Default: the space of the device.")] public SpaceApi? Space { get; set; }
}

[Doc("Fixed IP address.")]
internal sealed class IpOptions : Options
{
    [Doc("IP address, for example \"192.168.1.20\".")] public string? Address { get; set; }
    [Doc("Subnet mask, for example \"255.255.255.0\".")] public string? Mask { get; set; }
    [Doc("Default gateway, for example \"192.168.1.1\". Optional.")] public string? Gateway { get; set; }
}

[Doc("Bus interface of a device, for example a tunnel. Its password is not available to scripts.")]
internal sealed class InterfaceApi(Scope scope, BusInterface dom) : ApiObject<BusInterface>(scope, dom)
{
    public override string ToString() => $"{Address ?? "-"} {Dom.Name}".Trim();
    [Doc("Device of the interface.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("Individual address of the connection, or null.")]
    public string? Address => Dom.IndividualAddress is { } a ? $"{a >> 12}.{a >> 8 & 15}.{a & 255}" : null;
    [Doc("Name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("True if KNX IP Secure is used.")]
    public bool IsSecure => Dom.IsSecureEnabled;
}

[Doc("Options for a new device.")]
internal sealed class DeviceOptions : Options
{
    [Doc("Last part of the individual address. Default: the first free one.")] public int? Number { get; set; }
    [Doc("Name of the device.")] public string? Name { get; set; }
    [Doc("Description of the device.")] public string? Description { get; set; }
    [Doc("Space for the device.")] public SpaceApi? Space { get; set; }
}

[Doc("Channel of a device.")]
internal sealed class ChannelApi(Scope scope, ChannelInstance dom) : ApiObject<ChannelInstance>(scope, dom)
{
    public override string ToString() => Name;
    [Doc("Text of the channel.")]
    public string Name => Dom.Text;
    [Doc("Device of the channel.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("Active group objects of the channel.")]
    public GroupObjectApi[] Objects => Scope.All<GroupObjectApi>(Dom.ActiveComObjectInstances);
}

[Doc("Group object of a device (communication object in ETS 5 and earlier).")]
internal sealed class GroupObjectApi(Scope scope, ComObjectInstanceRef dom) : ApiObject<ComObjectInstanceRef>(scope, dom)
{
    public override string ToString() => $"{Dom.Number}: {Dom.Text}{(Dom.FunctionText.Length > 0 ? $" - {Dom.FunctionText}" : "")}";
    internal override string Label => $"GroupObject {Device.Address ?? Device.ToString()} {this}";

    [Doc("Device of the group object.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("Number.")]
    public int Number => (int)Dom.Number;
    [Doc("Name defined by the manufacturer, usually for internal use.")]
    public string Name => Dom.Name;
    [Doc("Displayed text, for example \"Channel A\".")]
    public string Text { get => Dom.Text; set => Change("text", Dom.Text, value ?? "", () => Dom.Text = value ?? ""); }
    [Doc("Displayed function, for example \"Switch\".")]
    public string Function { get => Dom.FunctionText; set => Change("function", Dom.FunctionText, value ?? "", () => Dom.FunctionText = value ?? ""); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Text of the channel, or null.")]
    public string? Channel => Dom.ChannelId is { Length: > 0 } id ? Dom.Parent.ActiveChannelInstances.Of<ChannelInstance>().FirstOrDefault(c => c.ActiveComObjectInstances.Contains(Dom))?.Text ?? id : null;
    [Doc("Size of the value, for example \"1 bit\" or \"2 bytes\".")]
    public string Size => Scope.NameOf(Dom.ObjectSize);
    [Doc("Size of the value in bits.")]
    public int Bits => Scope.BitsOf(Dom.ObjectSize);
    [Doc("First datapoint type, for example \"1.001\", or null.")]
    public string? Dpt
    {
        get => Dpts.FirstOrDefault();
        set
        {
            var type = string.IsNullOrEmpty(value) ? null : Scope.TypeOf(value);
            if (type != null && GroupAddressApi.SizeOf(type) != Dom.ObjectSize) throw new ScriptMistake($"Size mismatch: {Label} has {Size}, {value} has {Scope.NameOf(GroupAddressApi.SizeOf(type))}.");
            Change("type", string.Join(", ", Dpts), Scope.NameOf(type) ?? "", () =>
            {
                Dom.DatapointTypes.Clear();
                if (type is Knx.Ets.Sdk.MasterData.DatapointSubtype s) Dom.DatapointTypes.AddDatapointSubType(s);
                else if (type is Knx.Ets.Sdk.MasterData.DatapointType t) Dom.DatapointTypes.AddDatapointType(t);
            });
        }
    }
    [Doc("All datapoint types.")]
    public string[] Dpts => [.. ((System.Collections.IEnumerable)Dom.DatapointTypes).OfType<DomObject>().Select(Scope.NameOf).OfType<string>()];
    [Doc("Priority of the telegrams.")]
    public Priority Priority { get => Dom.Priority; set => Change("priority", Dom.Priority, value, () => Dom.Priority = value); }

    [Doc("Active flags as letters: C communication, R read, W write, T transmit, U update, I read on init. An assignment sets all six flags.")]
    public string Flags
    {
        get => string.Concat((Dom.CommunicationFlag ? "C" : "") + (Dom.ReadFlag ? "R" : "") + (Dom.WriteFlag ? "W" : "") + (Dom.TransmitFlag ? "T" : "") + (Dom.UpdateFlag ? "U" : "") + (Dom.ReadOnInitFlag ? "I" : ""));
        set
        {
            var all = (value ?? "").ToUpperInvariant();
            if (all.FirstOrDefault(c => !"CRWTUI- ".Contains(c, StringComparison.Ordinal)) is var odd and not '\0') throw new ScriptMistake($"Unknown flag {odd}. Valid flags: C, R, W, T, U, I.");
            (Communication, Read, Write, Transmit, Update, ReadOnInit) = (all.Contains('C'), all.Contains('R'), all.Contains('W'), all.Contains('T'), all.Contains('U'), all.Contains('I'));
        }
    }
    [Doc("Communication flag (C): the object takes part in the communication.")]
    public bool Communication { get => Dom.CommunicationFlag; set => Change("flag C", Dom.CommunicationFlag, value, () => Dom.CommunicationFlag = value); }
    [Doc("Read flag (R): the object responds to read requests.")]
    public bool Read { get => Dom.ReadFlag; set => Change("flag R", Dom.ReadFlag, value, () => Dom.ReadFlag = value); }
    [Doc("Write flag (W): the value can be written from the bus.")]
    public bool Write { get => Dom.WriteFlag; set => Change("flag W", Dom.WriteFlag, value, () => Dom.WriteFlag = value); }
    [Doc("Transmit flag (T): the value is sent when it changes.")]
    public bool Transmit { get => Dom.TransmitFlag; set => Change("flag T", Dom.TransmitFlag, value, () => Dom.TransmitFlag = value); }
    [Doc("Update flag (U): the value is updated by responses on the bus.")]
    public bool Update { get => Dom.UpdateFlag; set => Change("flag U", Dom.UpdateFlag, value, () => Dom.UpdateFlag = value); }
    [Doc("Read on init flag (I): the value is requested when the device starts.")]
    public bool ReadOnInit { get => Dom.ReadOnInitFlag; set => Change("flag I", Dom.ReadOnInitFlag, value, () => Dom.ReadOnInitFlag = value); }

    [Doc("True if the object is active with the current parameters.")]
    public bool IsActive => Dom.IsActive;
    [Doc("True if a group address is linked.")]
    public bool IsLinked => Dom.Connectors.Of<Connector>().Any();
    [Doc("Linked group addresses, the sending address first.")]
    public GroupAddressApi[] Links => Scope.All<GroupAddressApi>(Dom.Connectors.Of<Connector>().Select(c => c.GroupAddress).Where(g => g is not null));
    [Doc("Sending group address, or null. Set it to another linked address to change it.")]
    public GroupAddressApi? Sending
    {
        get => (GroupAddressApi?)Scope.Of(Dom.SendingConnector?.GroupAddress);
        set
        {
            if (value == null) throw new ScriptMistake("The sending address cannot be removed. Use unlink() to remove links.");
            var to = Dom.Connectors.Of<Connector>().FirstOrDefault(c => c.GroupAddress == value.Dom) ?? throw new ScriptMistake($"{Label} is not linked to {value}. Use link() first.");
            Change("sending address", Sending?.Address, value.Address, () => to.Send = true);
        }
    }

    [Doc("Links the object to group addresses. The first link is the sending address; { sending: true } makes the new one the sending address.")]
    public void Link(GroupAddressApi[] addresses, LinkOptions? options = null)
    {
        foreach (var a in addresses)
        {
            if (!Dom.Connectors.Of<Connector>().Any(c => c.GroupAddress == a.Dom))
            {
                if (a.Dom.ObjectSize is { } size && size != Dom.ObjectSize) throw new ScriptMistake($"Size mismatch: {Label} has {Size}, group address {a} has {Scope.NameOf(size)}. All objects of a group address must have the same size.");
                Dom.Link(a.Dom);
                Scope.Note(ChangeKind.Link, Label, $"to {a}");
            }
            if (options?.Sending == true) Sending = a;
        }
    }

    [Doc("Removes the links to these group addresses, or all links.")]
    public void Unlink(GroupAddressApi[]? addresses = null)
    {
        foreach (var a in addresses ?? Links)
        {
            if (!Dom.Connectors.Of<Connector>().Any(c => c.GroupAddress == a.Dom)) continue;
            Dom.Unlink(a.Dom);
            Scope.Note(ChangeKind.Unlink, Label, $"from {a}");
        }
    }
}

/// <summary>What a parameter can be set to.</summary>
public enum ParameterKind { Choice, Number, Time, Text, Color, Address, Date, Raw, Picture, None }

[Doc("Parameter of a device.")]
internal sealed class ParameterApi(Scope scope, ParameterInstanceRef dom) : ApiObject<ParameterInstanceRef>(scope, dom)
{
    public override string ToString() => $"{(Name.Length > 0 ? Name : InternalName)} = {Text}";
    internal override string Label => $"Parameter {Device.Address ?? Device.ToString()} {(Name.Length > 0 ? Name : InternalName)}";
    private ParameterType? Type => Dom.ParameterRef?.Parameter?.ParameterType;
    internal bool IsVisible => Dom.ParameterRef is { } r && r.Access != Access.None && r.Parameter?.Access != Access.None && Kind is not (ParameterKind.None or ParameterKind.Picture);
    internal bool CanBeSet => Kind is not (ParameterKind.None or ParameterKind.Picture);
    internal bool Is(string name) => name.Equals(Name, StringComparison.OrdinalIgnoreCase) || name.Equals(InternalName, StringComparison.OrdinalIgnoreCase) || name == Id;

    [Doc("Device of the parameter.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("Displayed text, for example \"Switch-on delay\". Several parameters can have the same text.")]
    public string Name => Dom.Name;
    [Doc("Internal name defined by the manufacturer, usually unique in a device.")]
    public string InternalName => Dom.InternalName;
    [Doc("Value: number or text. For a choice, the value of the selected entry; the text of an entry can also be assigned.", Type = "number | string")]
    public object? Value
    {
        get => Plain(Dom.Value);
        set
        {
            var given = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            if (Type is ParameterTypeRestriction choice)
            {
                var all = choice.Enumerations.Of<TypeRestrictionEnumeration>().ToList();
                var one = all.Find(e => e.Value.ToString(CultureInfo.InvariantCulture) == given) ?? all.Find(e => e.Text.Equals(given, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ScriptMistake($"\"{given}\" is not a valid value of {Label}. Valid values: {Near.Some(all.Select(e => $"{e.Value} \"{e.Text}\""), 20)}.");
                given = one.Value.ToString(CultureInfo.InvariantCulture);
            }
            var (label, before) = (Label, Text);
            if (Convert.ToString(Value, CultureInfo.InvariantCulture) == given) return;
            try { Dom.Value = Dom.Value switch { byte[] => Convert.FromHexString(given), string or System.Drawing.Color or null => given, var now => Convert.ChangeType(given, now.GetType(), CultureInfo.InvariantCulture) }; }
            catch (Exception e) when (e is FormatException or OverflowException) { throw new ScriptMistake($"{Show(given)} is not a valid value of {label}."); }
            catch (ArgumentException e) { throw new ScriptMistake($"{Show(given)} is not a valid value of {label}: {e.Message.Split(" (Parameter", 2)[0]}"); }
            Scope.Note(ChangeKind.Change, label, $"{before} → {Text}");
        }
    }
    // What a script can write down again.
    private static object? Plain(object? value) => value switch { byte[] raw => Convert.ToHexString(raw), System.Drawing.Color c => $"#{c.R:X2}{c.G:X2}{c.B:X2}", _ => value };
    [Doc("Displayed value: text of the selected entry, or number with unit.")]
    public string Text => Type is ParameterTypeRestriction choice ? choice.Enumerations.Of<TypeRestrictionEnumeration>().FirstOrDefault(e => Convert.ToString(Dom.Value, CultureInfo.InvariantCulture) == e.Value.ToString(CultureInfo.InvariantCulture))?.Text ?? $"{Value}"
        : $"{Convert.ToString(Value, CultureInfo.InvariantCulture)} {Unit}".Trim();
    [Doc("Unit, for example \"s\" or \"%\".")]
    public string Unit => Dom.ParameterRef is { } r ? r.SuffixText is { Length: > 0 } own ? own : r.Parameter?.SuffixText ?? "" : "";
    [Doc("Type of the value.")]
    public ParameterKind Kind => Type switch
    {
        ParameterTypeRestriction => ParameterKind.Choice,
        ParameterTypeNumber or ParameterTypeFloat => ParameterKind.Number,
        ParameterTypeTime => ParameterKind.Time,
        ParameterTypeText => ParameterKind.Text,
        ParameterTypeColor => ParameterKind.Color,
        ParameterTypeIPAddress => ParameterKind.Address,
        ParameterTypeDate => ParameterKind.Date,
        ParameterTypePicture => ParameterKind.Picture,
        ParameterTypeRaw => ParameterKind.Raw,
        _ => ParameterKind.None,
    };
    [Doc("Entries of a choice, or null.", Type = "{ value: number; text: string }[] | null")]
    public Dictionary<string, object?>[]? Choices => Type is ParameterTypeRestriction r ? [.. r.Enumerations.Of<TypeRestrictionEnumeration>().Select(e => new Dictionary<string, object?> { ["value"] = (int)e.Value, ["text"] = e.Text })] : null;
    [Doc("Minimum value, or null.")]
    public double? Min => Type switch { ParameterTypeNumber n => n.MinInclusive, ParameterTypeFloat f => f.MinInclusive, ParameterTypeTime t => t.MinInclusive, _ => null };
    [Doc("Maximum value, or null.")]
    public double? Max => Type switch { ParameterTypeNumber n => n.MaxInclusive, ParameterTypeFloat f => f.MaxInclusive, ParameterTypeTime t => t.MaxInclusive, _ => null };
    [Doc("Default value.", Type = "number | string | null")]
    public object? Default => Plain(Dom.ParameterRef?.DefaultValue);
    [Doc("True if the parameter has its default value.")]
    public bool IsDefault => Dom.IsDefault;
    [Doc("True if the parameter is visible with the current settings.")]
    public bool IsActive => Dom.IsShown;

    [Doc("Resets the parameter to its default value.")]
    public void Reset() { if (!Dom.IsDefault && Default is { } value) Value = value; }
}
