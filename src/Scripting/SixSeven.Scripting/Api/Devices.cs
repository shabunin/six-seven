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

[Doc("A device.")]
internal sealed class DeviceApi(Scope scope, Device dom) : ApiObject<Device>(scope, dom)
{
    public override string ToString() => $"{Address ?? "-"} {(Dom.Name.Length > 0 ? Dom.Name : Dom.Product?.Text)}".Trim();

    [Doc("The individual address: \"1.1.5\"; null when it has none. Setting it moves the device to that line.")]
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
    [Doc("The last part of the individual address, 0 to 255; null when it has none.")]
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
    [Doc("The name; many devices have none.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("It is locked against changes.")]
    public bool IsLocked { get => Dom.IsLockedForEditing; set => Change("locked", Dom.IsLockedForEditing, value, () => Dom.IsLockedForEditing = value); }
    [Doc("The notes for whoever installs it.")]
    public string InstallationHints { get => Dom.InstallationHints; set => Change("installation hints", Dom.InstallationHints, value ?? "", () => Dom.InstallationHints = value ?? ""); }

    [Doc("The name of the product.")]
    public string Product => Dom.Product?.Text ?? "";
    [Doc("The order number of the product.")]
    public string OrderNumber => Dom.Product?.OrderNumber ?? "";
    [Doc("The manufacturer.")]
    public string Manufacturer => Dom.Product?.Parent?.Parent?.Name ?? "";
    [Doc("The name of the application program.")]
    public string Program => Dom.Hardware2Program?.ApplicationProgram?.Name ?? "";
    [Doc("The version of the application program: \"1.2\".")]
    public string ProgramVersion => Dom.Hardware2Program?.ApplicationProgram is { } p ? $"{p.ApplicationVersion >> 4}.{p.ApplicationVersion & 15}" : "";
    [Doc("The serial number as 12 hexadecimal digits, or null when it is not known.")]
    public string? SerialNumber => Dom.SerialNumber is { Length: > 0 } s ? Convert.ToHexString(s) : null;
    [Doc("It is a line or area coupler.")]
    public bool IsCoupler => Dom.IsCoupler;
    [Doc("It works with KNX Data Secure.")]
    public bool IsSecure => Dom.IsSecureEnabled;
    [Doc("What it takes from the bus, in mA.")]
    public double BusCurrent => Dom.Product?.Parent?.BusCurrent ?? 0;

    [Doc("It is to be loaded with KNX Secure. The keys are made by the program and are not shown to scripts.")]
    public bool SecureCommissioning
    {
        get => Dom.DeviceSecurityMode;
        set
        {
            if (value && !IsSecure) throw new ScriptMistake($"{this} does not support KNX Secure.");
            Change("secure commissioning", Dom.DeviceSecurityMode, value, () => Dom.DeviceSecurityMode = value);
        }
    }
    [Doc("How many group addresses it can hold; 0 when that is not known.")]
    public int MaxAddresses => (int)Math.Min(Dom.MaxAddresses, int.MaxValue);
    [Doc("How many links of group objects it can hold; 0 when that is not known.")]
    public int MaxLinks => (int)Math.Min(Dom.MaxAssociations, int.MaxValue);
    [Doc("Its interfaces to the bus: the tunnels of an IP interface, or the USB connection.")]
    public InterfaceApi[] Interfaces => Scope.All<InterfaceApi>(Dom.BusInterfaces);
    [Doc("More individual addresses that it has, mostly for its tunnels: [\"1.1.250\"].")]
    public string[] ExtraAddresses => [.. Dom.AdditionalAddresses.Select(a => $"{a >> 12}.{a >> 8 & 15}.{a & 255}")];
    [Doc("Its settings for IP; null when it is no device for IP.", Type = "{ fixed: boolean; address: string; mask: string; gateway: string } | null")]
    public Dictionary<string, object?>? Ip => !HasIp ? null : new() { ["fixed"] = Dom.IpConfig.Assign == IpConfigAssignments.Fixed, ["address"] = Text(Dom.IpConfig.IpAddress), ["mask"] = Text(Dom.IpConfig.SubnetMask), ["gateway"] = Text(Dom.IpConfig.DefaultGateway) };
    private bool HasIp => Inside.HasIp(Dom);
    private static string Text(IPAddress? a) => a is null || a.Equals(IPAddress.None) ? "" : a.ToString();
    [Doc("Sets its address for IP. Without options it gets one by itself, from the router.")]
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

    [Doc("It has an address, and something of it was not loaded into it yet as it is now.")]
    public bool NeedsDownload => Dom.HasIndividualAddress && !(Dom.IndividualAddressLoaded && Dom.ApplicationProgramLoaded && Dom.ParametersLoaded && Dom.CommunicationPartLoaded && (Dom.MediumConfigLoaded || !HasIp));
    [Doc("Its individual address was loaded into it.")]
    public bool IsAddressLoaded => Dom.IndividualAddressLoaded;
    [Doc("Its program was loaded into it.")]
    public bool IsProgramLoaded => Dom.ApplicationProgramLoaded;
    [Doc("Its parameters were loaded into it as they are now.")]
    public bool AreParametersLoaded => Dom.ParametersLoaded;
    [Doc("Its links and flags were loaded into it as they are now.")]
    public bool AreGroupsLoaded => Dom.CommunicationPartLoaded;
    [Doc("When it was loaded last, or null.")]
    public DateTime LastDownload => Dom.LastDownload;
    [Doc("When it was changed last, or null.")]
    public DateTime LastModified => Dom.LastModified;

    [Doc("The line that it is in, or null.")]
    public LineApi? Line => (LineApi?)Scope.Of(Dom.Line);
    [Doc("The segment of the line that it is in, or null.")]
    public SegmentApi? Segment => Dom.Line == null ? null : (SegmentApi?)Scope.Of(Dom.Segment);
    [Doc("The room, cabinet or other space that it is in, or null. Set it to put the device there.")]
    public SpaceApi? Space
    {
        get => (SpaceApi?)Scope.Of(Dom.Building);
        set => Change("space", Space?.Path, value?.Path, () => { if (value == null) Dom.Building.Unlink(Dom); else value.Dom.Link(Dom); });
    }
    [Doc("The trade that it is in, or null. Set it to put the device there.")]
    public TradeApi? Trade
    {
        get => (TradeApi?)Scope.Of(Dom.Trade);
        set => Change("trade", Trade?.Path, value?.Path, () => { if (value == null) Dom.Trade.Unlink(Dom); else value.Dom.Link(Dom); });
    }

    // ------------------------------------------------------------ group objects

    [Doc("The group objects that its parameters turn on now.")]
    public GroupObjectApi[] Objects => Scope.All<GroupObjectApi>(Dom.ActiveComObjectInstanceRefs);
    [Doc("All group objects of its program, also those that its parameters hide.")]
    public GroupObjectApi[] AllObjects => Scope.All<GroupObjectApi>(Dom.ComObjectInstanceRefs);
    [Doc("The channels that are on, with their group objects.")]
    public ChannelApi[] Channels => Scope.All<ChannelApi>(Dom.ActiveChannelInstances);
    [Doc("All group addresses that its group objects are linked to.")]
    public GroupAddressApi[] Addresses => [.. Objects.SelectMany(o => o.Links).Distinct()];

    [Doc("A group object by its number, or by its name, text or function when only one has it.", Type = "GroupObject")]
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

    [Doc("The same, but null when there is none.", Type = "GroupObject | null")]
    public GroupObjectApi? FindObject([Accepts("number | string")] object number) =>
        number is long n ? Objects.FirstOrDefault(o => o.Number == n) : Called(Convert.ToString(number, CultureInfo.InvariantCulture)!).FirstOrDefault();

    private GroupObjectApi[] Called(string text)
    {
        bool Is(string t) => t.Equals(text, StringComparison.OrdinalIgnoreCase);
        return [.. Objects.Where(o => Is(o.Text) || Is(o.Function) || Is(o.Name) || Is(o.Description) || Is($"{o.Text} {o.Function}") || Is($"{o.Text} - {o.Function}"))];
    }

    // ------------------------------------------------------------ parameters

    [Doc("The parameters that can be set now.")]
    public ParameterApi[] Parameters => [.. Scope.All<ParameterApi>(Every(d => d.ActiveParameterInstanceRefs, m => m.ActiveParameterInstanceRefs)).Where(p => p.IsActive && p.IsVisible)];
    [Doc("All parameters of its program, also those that others hide.")]
    public ParameterApi[] AllParameters => Scope.All<ParameterApi>(Every(d => d.ParameterInstanceRefs, m => m.ParameterInstanceRefs));

    private IEnumerable<DomObject> Every(Func<Device, IEnumerable<ParameterInstanceRef>> own, Func<ModuleInstance, IEnumerable<ParameterInstanceRef>> inModule) =>
        own(Dom).Concat(Dom.ModuleInstances.Of<ModuleInstance>().SelectMany(inModule)).Distinct();

    [Doc("A parameter by its text, its internal name or its identifier.")]
    public ParameterApi Parameter(string name)
    {
        var found = Matching(name);
        if (found.Length == 0 && AllParameters.Any(p => p.Is(name))) throw new ScriptMistake($"Parameter \"{name}\" of {this} is not active with the current parameters.");
        if (found.Length > 1) throw new ScriptMistake($"{found.Length} parameters of {this} have the name \"{name}\". Specify the internal name or the identifier: {Near.Some(found.Select(p => $"{p.InternalName} ({p.Id}) = {p.Text}"))}.");
        return found.Length == 1 ? found[0] : throw new ScriptMistake($"{this} has no parameter \"{name}\".{Near.Suggest(name, Parameters.SelectMany(p => new[] { p.Name, p.InternalName }))}");
    }

    [Doc("The same, but null when there is none.")]
    public ParameterApi? FindParameter(string name) => Matching(name).FirstOrDefault();

    private ParameterApi[] Matching(string name)
    {
        var all = Parameters;
        // The identifier means one for sure, and the internal name is more exact than the text.
        return all.Where(p => p.Id == name).ToArray() is { Length: > 0 } byId ? byId : all.Where(p => p.InternalName == name).ToArray() is { Length: > 0 } byName ? byName : [.. all.Where(p => p.Is(name))];
    }

    [Doc("The value of a parameter.")]
    public object? Get(string name) => Parameter(name).Value;
    [Doc("Sets a parameter. A choice takes its text or its value.")]
    public void Set(string name, object value) => Parameter(name).Value = value;

    [Doc("Sets all parameters that differ back to the values that the manufacturer gave them, and tells how many those were.")]
    public int ResetParameters()
    {
        var count = 0;
        // One parameter may hide others, which are as they were then: so all are asked, and not only those that are seen.
        foreach (var p in AllParameters.Where(p => !p.IsDefault && p.CanBeSet)) { p.Reset(); count++; }
        return count;
    }
    [Doc("Takes over the parameters of another device with the same program, or with another version of it. The names of those that do not fit here are given back.")]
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

    [Doc("Moves it to a line. Without a number it keeps its own, or gets the first free one.")]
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

    [Doc("Takes it out of its line, to the devices without one.")]
    public void Unassign()
    {
        if (Dom.Line == null) return;
        var label = Label;
        Scope.Installation.UnassignedDevices.Move(Dom);
        Scope.DevicesChanged();
        Scope.Note(ChangeKind.Move, label, "out of its line");
    }

    [Doc("Copies it with its parameters. links: \"none\" (as it is without the option), \"keep\" for the same group addresses, or a group that gets new addresses for the copies.")]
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

    [Doc("Removes it from the project.")]
    public void Remove()
    {
        Gone(() => Scope.Installation.AllDevices.Delete(Dom));
        Scope.DevicesChanged();
    }
}

[Doc("Options for copies of a device.")]
internal sealed class CopyOptions : Options
{
    [Doc("How many copies.")] public int Count { get; set; } = 1;
    [Doc("The line for them.")] public LineApi? Line { get; set; }
    [Doc("The first number to try.")] public int? Number { get; set; }
    [Doc("What becomes of the links.", Type = "\"none\" | \"keep\" | Group | string")] public JsValue? Links { get; set; }
    [Doc("The name; several copies get numbers after it.")] public string? Name { get; set; }
    [Doc("The space for them.")] public SpaceApi? Space { get; set; }
}

[Doc("A fixed address for IP.")]
internal sealed class IpOptions : Options
{
    [Doc("The address: \"192.168.1.20\".")] public string? Address { get; set; }
    [Doc("The subnet mask: \"255.255.255.0\".")] public string? Mask { get; set; }
    [Doc("The gateway: \"192.168.1.1\".")] public string? Gateway { get; set; }
}

[Doc("An interface of a device to the bus, as a tunnel is one. Its password is not shown to scripts.")]
internal sealed class InterfaceApi(Scope scope, BusInterface dom) : ApiObject<BusInterface>(scope, dom)
{
    public override string ToString() => $"{Address ?? "-"} {Dom.Name}".Trim();
    [Doc("The device that it is of.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("The individual address that whoever uses it has on the bus, or null.")]
    public string? Address => Dom.IndividualAddress is { } a ? $"{a >> 12}.{a >> 8 & 15}.{a & 255}" : null;
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("It is used with KNX IP Secure.")]
    public bool IsSecure => Dom.IsSecureEnabled;
}

[Doc("Options for a new device.")]
internal sealed class DeviceOptions : Options
{
    [Doc("The last part of its address.")] public int? Number { get; set; }
    [Doc("Its name.")] public string? Name { get; set; }
    [Doc("Its description.")] public string? Description { get; set; }
    [Doc("The space for it.")] public SpaceApi? Space { get; set; }
}

[Doc("A channel of a device.")]
internal sealed class ChannelApi(Scope scope, ChannelInstance dom) : ApiObject<ChannelInstance>(scope, dom)
{
    public override string ToString() => Name;
    [Doc("The text of the channel.")]
    public string Name => Dom.Text;
    [Doc("The device that it is of.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("Its group objects.")]
    public GroupObjectApi[] Objects => Scope.All<GroupObjectApi>(Dom.ActiveComObjectInstances);
}

[Doc("A group object of a device. (In ETS 5 and before it was called communication object.)")]
internal sealed class GroupObjectApi(Scope scope, ComObjectInstanceRef dom) : ApiObject<ComObjectInstanceRef>(scope, dom)
{
    public override string ToString() => $"{Dom.Number}: {Dom.Text}{(Dom.FunctionText.Length > 0 ? $" - {Dom.FunctionText}" : "")}";
    internal override string Label => $"GroupObject {Device.Address ?? Device.ToString()} {this}";

    [Doc("The device that it is of.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("Its number.")]
    public int Number => (int)Dom.Number;
    [Doc("The name that its manufacturer gave it, mostly for internal use.")]
    public string Name => Dom.Name;
    [Doc("The text that users see: \"Channel A\".")]
    public string Text { get => Dom.Text; set => Change("text", Dom.Text, value ?? "", () => Dom.Text = value ?? ""); }
    [Doc("The function that users see: \"Switch\".")]
    public string Function { get => Dom.FunctionText; set => Change("function", Dom.FunctionText, value ?? "", () => Dom.FunctionText = value ?? ""); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The text of its channel, or null.")]
    public string? Channel => Dom.ChannelId is { Length: > 0 } id ? Dom.Parent.ActiveChannelInstances.Of<ChannelInstance>().FirstOrDefault(c => c.ActiveComObjectInstances.Contains(Dom))?.Text ?? id : null;
    [Doc("The size of its values: \"1 bit\", \"2 bytes\".")]
    public string Size => Scope.NameOf(Dom.ObjectSize);
    [Doc("How many bits a value has.")]
    public int Bits => Scope.BitsOf(Dom.ObjectSize);
    [Doc("The first of its datapoint types: \"1.001\", or null.")]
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
    [Doc("All of its datapoint types.")]
    public string[] Dpts => [.. ((System.Collections.IEnumerable)Dom.DatapointTypes).OfType<DomObject>().Select(Scope.NameOf).OfType<string>()];
    [Doc("The priority of its telegrams.")]
    public Priority Priority { get => Dom.Priority; set => Change("priority", Dom.Priority, value, () => Dom.Priority = value); }

    [Doc("The flags that are set, as letters: C communication, R read, W write, T transmit, U update, I read on init. Setting it sets all six.")]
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
    [Doc("The flag C: it takes part in the communication.")]
    public bool Communication { get => Dom.CommunicationFlag; set => Change("flag C", Dom.CommunicationFlag, value, () => Dom.CommunicationFlag = value); }
    [Doc("The flag R: it answers when others ask for its value.")]
    public bool Read { get => Dom.ReadFlag; set => Change("flag R", Dom.ReadFlag, value, () => Dom.ReadFlag = value); }
    [Doc("The flag W: others may write its value.")]
    public bool Write { get => Dom.WriteFlag; set => Change("flag W", Dom.WriteFlag, value, () => Dom.WriteFlag = value); }
    [Doc("The flag T: it sends its value when it changes.")]
    public bool Transmit { get => Dom.TransmitFlag; set => Change("flag T", Dom.TransmitFlag, value, () => Dom.TransmitFlag = value); }
    [Doc("The flag U: it takes in answers that others get.")]
    public bool Update { get => Dom.UpdateFlag; set => Change("flag U", Dom.UpdateFlag, value, () => Dom.UpdateFlag = value); }
    [Doc("The flag I: it asks for its value when the device starts.")]
    public bool ReadOnInit { get => Dom.ReadOnInitFlag; set => Change("flag I", Dom.ReadOnInitFlag, value, () => Dom.ReadOnInitFlag = value); }

    [Doc("The parameters of the device turn it on now.")]
    public bool IsActive => Dom.IsActive;
    [Doc("It is linked to some group address.")]
    public bool IsLinked => Dom.Connectors.Of<Connector>().Any();
    [Doc("The group addresses that it is linked to, the sending one first.")]
    public GroupAddressApi[] Links => Scope.All<GroupAddressApi>(Dom.Connectors.Of<Connector>().Select(c => c.GroupAddress).Where(g => g is not null));
    [Doc("The group address that it sends to, or null. Set it to another one of its links to change that.")]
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

    [Doc("Links it to group addresses. The first link of an object is the one it sends to; { sending: true } makes the new one that.")]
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

    [Doc("Takes away the links to these group addresses, or all links.")]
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

[Doc("A parameter of a device.")]
internal sealed class ParameterApi(Scope scope, ParameterInstanceRef dom) : ApiObject<ParameterInstanceRef>(scope, dom)
{
    public override string ToString() => $"{(Name.Length > 0 ? Name : InternalName)} = {Text}";
    internal override string Label => $"Parameter {Device.Address ?? Device.ToString()} {(Name.Length > 0 ? Name : InternalName)}";
    private ParameterType? Type => Dom.ParameterRef?.Parameter?.ParameterType;
    internal bool IsVisible => Dom.ParameterRef is { } r && r.Access != Access.None && r.Parameter?.Access != Access.None && Kind is not (ParameterKind.None or ParameterKind.Picture);
    internal bool CanBeSet => Kind is not (ParameterKind.None or ParameterKind.Picture);
    internal bool Is(string name) => name.Equals(Name, StringComparison.OrdinalIgnoreCase) || name.Equals(InternalName, StringComparison.OrdinalIgnoreCase) || name == Id;

    [Doc("The device that it is of.")]
    public DeviceApi Device => Scope.Of<DeviceApi>(Dom.Parent);
    [Doc("The text that users see: \"Switch-on delay\". Several parameters may have the same.")]
    public string Name => Dom.Name;
    [Doc("The name that its manufacturer gave it. This one is mostly unique in a device.")]
    public string InternalName => Dom.InternalName;
    [Doc("The value: a number or a text. For a choice it is the value of the choice; it may be set by its text too.", Type = "number | string")]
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
    [Doc("The value as users see it: the text of a choice, a number with its unit.")]
    public string Text => Type is ParameterTypeRestriction choice ? choice.Enumerations.Of<TypeRestrictionEnumeration>().FirstOrDefault(e => Convert.ToString(Dom.Value, CultureInfo.InvariantCulture) == e.Value.ToString(CultureInfo.InvariantCulture))?.Text ?? $"{Value}"
        : $"{Convert.ToString(Value, CultureInfo.InvariantCulture)} {Unit}".Trim();
    [Doc("The unit after the value: \"s\", \"%\".")]
    public string Unit => Dom.ParameterRef is { } r ? r.SuffixText is { Length: > 0 } own ? own : r.Parameter?.SuffixText ?? "" : "";
    [Doc("What it can be set to.")]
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
    [Doc("What a choice can be, or null.", Type = "{ value: number; text: string }[] | null")]
    public Dictionary<string, object?>[]? Choices => Type is ParameterTypeRestriction r ? [.. r.Enumerations.Of<TypeRestrictionEnumeration>().Select(e => new Dictionary<string, object?> { ["value"] = (int)e.Value, ["text"] = e.Text })] : null;
    [Doc("The lowest number, or null.")]
    public double? Min => Type switch { ParameterTypeNumber n => n.MinInclusive, ParameterTypeFloat f => f.MinInclusive, ParameterTypeTime t => t.MinInclusive, _ => null };
    [Doc("The highest number, or null.")]
    public double? Max => Type switch { ParameterTypeNumber n => n.MaxInclusive, ParameterTypeFloat f => f.MaxInclusive, ParameterTypeTime t => t.MaxInclusive, _ => null };
    [Doc("The value that the manufacturer gave it.", Type = "number | string | null")]
    public object? Default => Plain(Dom.ParameterRef?.DefaultValue);
    [Doc("It has the value that the manufacturer gave it.")]
    public bool IsDefault => Dom.IsDefault;
    [Doc("Users see it with the other parameters as they are now.")]
    public bool IsActive => Dom.IsShown;

    [Doc("Sets it back to the value that the manufacturer gave it.")]
    public void Reset() { if (!Dom.IsDefault && Default is { } value) Value = value; }
}
