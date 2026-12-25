using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

/// <summary>What a space is, in the words of ETS 6.</summary>
public enum SpaceType { Building = 0, Part = 1, Floor = 2, Stairway = 3, Room = 4, Corridor = 5, Cabinet = 6 }

[Doc("A building, a floor, a room, a cabinet or another space.")]
internal sealed class SpaceApi(Scope scope, BuildingPart dom) : ApiObject<BuildingPart>(scope, dom)
{
    public override string ToString() => Path;

    [Doc("What it is.")]
    public SpaceType Type => (SpaceType)(int)Dom.Type;
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The number, which may be any text.")]
    public string Number { get => Dom.Number; set => Change("number", Dom.Number, value ?? "", () => Dom.Number = value ?? ""); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("The line that new devices in it are to be in, or null.")]
    public LineApi? Line { get => (LineApi?)Scope.Of(Dom.CurrentLine); set => Change("line", Line?.Address, value?.Address, () => Dom.CurrentLine = value?.Dom!); }
    [Doc("What the room is used for: \"Kitchen\". It has to be one of the texts that KNX has for this; null for none.")]
    public string? Usage
    {
        get => Dom.Usage?.Text;
        set
        {
            var usage = string.IsNullOrEmpty(value) ? null : Scope.Master.SpaceUsages.Of<SpaceUsage>().FirstOrDefault(u => u.Text.Equals(value, StringComparison.OrdinalIgnoreCase))
                ?? throw new ScriptMistake($"KNX has no usage \"{value}\".{Near.Suggest(value, Scope.Master.SpaceUsages.Of<SpaceUsage>().Select(u => u.Text))}");
            Change("usage", Usage, usage?.Text, () => Dom.Usage = usage!);
        }
    }
    [Doc("The names from the top: \"House/Ground floor/Kitchen\".")]
    public string Path => Dom.ParentBuildingPart is { } p ? $"{Scope.Of<SpaceApi>(p).Path}/{Dom.Name}" : Dom.Name;
    [Doc("The space around it, or null.")]
    public SpaceApi? Parent => (SpaceApi?)Scope.Of(Dom.ParentBuildingPart);
    [Doc("The spaces directly in it.")]
    public SpaceApi[] Spaces => Scope.All<SpaceApi>(Dom.BuildingParts);
    [Doc("All spaces in it, however deep.")]
    public SpaceApi[] AllSpaces => [.. Spaces.SelectMany(s => s.AllSpaces.Prepend(s))];
    [Doc("The devices directly in it.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Dom.Devices);
    [Doc("The devices in it and in all spaces in it.")]
    public DeviceApi[] AllDevices => [.. AllSpaces.Prepend(this).SelectMany(s => s.Devices)];
    [Doc("Its functions, as \"Ceiling light\" with its group addresses.")]
    public FunctionApi[] Functions => Scope.All<FunctionApi>(Dom.BuildingFunctions);

    [Doc("Adds a space into it.")]
    public SpaceApi AddSpace(SpaceType type, string name) => Make(Scope, Dom.BuildingParts, type, name);

    internal static SpaceApi Make(Scope scope, BuildingPartCollection to, SpaceType type, string name)
    {
        var made = to.Add(Named(name), (BuildingPartType)(int)type).First();
        if (name.Length > 0 && made.Name != name) made.Name = name;
        var api = scope.Of<SpaceApi>(made);
        scope.Note(ChangeKind.Add, api.Label);
        return api;
    }

    [Doc("Puts devices into it. They leave the space where they were.")]
    public void Put(DeviceApi[] devices) { foreach (var d in devices) d.Space = this; }

    [Doc("Adds a function. The type is one of the texts that KNX has: \"switchable light\", \"dimmable light\", \"sun protection\"…; none is a custom one.")]
    public FunctionApi AddFunction(string name, string? type = null)
    {
        var known = type == null ? null : FunctionApi.TypeOf(Scope, type);
        var made = Dom.BuildingFunctions.Add([Named(name)]).First();
        if (known != null) made.FunctionType = known;
        var api = Scope.Of<FunctionApi>(made);
        Scope.Note(ChangeKind.Add, api.Label, $"in {Path}");
        return api;
    }

    [Doc("Moves it with all that is in it into another space.")]
    public void MoveTo(SpaceApi space)
    {
        for (var s = space; s != null; s = s.Parent) if (s == this) throw new ScriptMistake($"{Label} cannot be moved into itself.");
        var label = Label;
        space.Dom.Move(Dom);
        Scope.Note(ChangeKind.Move, label, $"into {space.Path}");
    }

    [Doc("Removes it with all spaces in it. The devices stay in the project.")]
    public void Remove() => Gone(() => (Dom.ParentBuildingPart?.BuildingParts ?? Dom.ParentInstallation.Buildings).Delete(Dom));
}

[Doc("A function of a room: a light, a blind, with the group addresses for it.")]
internal sealed class FunctionApi(Scope scope, BuildingFunction dom) : ApiObject<BuildingFunction>(scope, dom)
{
    public override string ToString() => Dom.Name;

    internal static FunctionType TypeOf(Scope scope, string text) => scope.Master.AllFunctionTypes.Of<FunctionType>().Where(t => t.Text.Equals(text, StringComparison.OrdinalIgnoreCase)).MinBy(t => t.Status)
        ?? throw new ScriptMistake(!scope.Master.AllFunctionTypes.Of<FunctionType>().Any() ? "This project is from an older ETS and knows no types of functions. Leave the type out." : $"KNX has no type of function \"{text}\".{Near.Suggest(text, scope.Master.AllFunctionTypes.Of<FunctionType>().Select(t => t.Text))} It has {Near.Some(scope.Master.AllFunctionTypes.Of<FunctionType>().Select(t => t.Text), 30)}.");

    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The number, which may be any text.")]
    public string Number { get => Dom.Number; set => Change("number", Dom.Number, value ?? "", () => Dom.Number = value ?? ""); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("The group that new addresses of it are to be in, or null.")]
    public GroupApi? DefaultGroup { get => (GroupApi?)Scope.Of(Dom.DefaultGroupRange); set => Change("default group", DefaultGroup?.ToString(), value?.ToString(), () => Dom.DefaultGroupRange = value?.Dom!); }
    [Doc("Moves it to another space.")]
    public void MoveTo(SpaceApi space)
    {
        if (space.Dom == Dom.ParentBuildingPart) return;
        var label = Label;
        space.Dom.Move([Dom]);
        Scope.Note(ChangeKind.Move, label, $"to {space.Path}");
    }
    [Doc("The type: \"switchable light\", or null for a custom one.")]
    public string? Type { get => Dom.FunctionType?.Text; set { var type = TypeOf(Scope, value ?? ""); Change("type", Type, type.Text, () => Dom.FunctionType = type); } }
    [Doc("The space that it is in.")]
    public SpaceApi? Space => (SpaceApi?)Scope.Of(Dom.ParentBuildingPart);
    [Doc("Its group addresses.")]
    public GroupAddressApi[] Addresses => Scope.All<GroupAddressApi>(Dom.GroupAddressRefs.Of<GroupAddressRef>().Select(r => r.GroupAddress).Where(g => g is not null));
    [Doc("Its group addresses with their roles.", Type = "{ role: string; address: GroupAddress }[]")]
    public Dictionary<string, object?>[] Roles => [.. Dom.GroupAddressRefs.Of<GroupAddressRef>().Where(r => r.GroupAddress is not null).Select(r => new Dictionary<string, object?> { ["role"] = r.Role, ["address"] = Scope.Of(r.GroupAddress) })];

    [Doc("Adds a group address. The role says what it is in the function: \"SwitchOnOff\", \"InfoOnOff\".")]
    public void Link(GroupAddressApi address, string? role = null)
    {
        if (Dom.GroupAddressRefs.Of<GroupAddressRef>().Any(r => r.GroupAddress == address.Dom)) return;
        var made = Dom.Link([address.Dom]).First();
        if (role != null) made.Role = role;
        Scope.Note(ChangeKind.Link, Label, $"to {address}");
    }

    [Doc("Takes a group address out of it. The address stays in the project.")]
    public void Unlink(GroupAddressApi address)
    {
        if (Dom.GroupAddressRefs.Of<GroupAddressRef>().Where(r => r.GroupAddress == address.Dom).ToList() is not { Count: > 0 } all) return;
        Dom.Unlink(all);
        Scope.Note(ChangeKind.Unlink, Label, $"from {address}");
    }

    [Doc("Removes the function. Its group addresses stay in the project.")]
    public void Remove() => Gone(() => Dom.ParentBuildingPart.BuildingFunctions.Delete([Dom]));
}

[Doc("A trade: devices sorted by what they are for, as \"Heating\".")]
internal sealed class TradeApi(Scope scope, Trade dom) : ApiObject<Trade>(scope, dom)
{
    public override string ToString() => Path;
    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The number, which may be any text.")]
    public string Number { get => Dom.Number; set => Change("number", Dom.Number, value ?? "", () => Dom.Number = value ?? ""); }
    [Doc("The description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("Moves it with what is in it into another trade.")]
    public void MoveTo(TradeApi trade)
    {
        for (var up = trade.Dom; up is not null; up = up.ParentTrade) if (up == Dom) throw new ScriptMistake($"{Label} cannot be moved into itself.");
        var label = Label;
        trade.Dom.Move(Dom);
        Scope.Note(ChangeKind.Move, label, $"to {trade.Path}");
    }
    [Doc("The names from the top: \"Climate/Heating\".")]
    public string Path => Dom.ParentTrade is { } p ? $"{Scope.Of<TradeApi>(p).Path}/{Dom.Name}" : Dom.Name;
    [Doc("The trade around it, or null.")]
    public TradeApi? Parent => (TradeApi?)Scope.Of(Dom.ParentTrade);
    [Doc("The trades in it.")]
    public TradeApi[] Trades => Scope.All<TradeApi>(Dom.Trades);
    [Doc("The devices in it.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Dom.Devices);

    [Doc("Adds a trade into it.")]
    public TradeApi AddTrade(string name) => Make(Scope, Dom.Trades, name);

    internal static TradeApi Make(Scope scope, TradeCollection to, string name)
    {
        var made = to.Add(Named(name)).First();
        if (name.Length > 0 && made.Name != name) made.Name = name;
        var api = scope.Of<TradeApi>(made);
        scope.Note(ChangeKind.Add, api.Label);
        return api;
    }

    [Doc("Puts devices into it. They leave the trade where they were.")]
    public void Put(DeviceApi[] devices) { foreach (var d in devices) d.Trade = this; }
    [Doc("Removes it with all trades in it. The devices stay in the project.")]
    public void Remove() => Gone(() => (Dom.ParentTrade?.Trades ?? Dom.ParentInstallation.Trades).Delete(Dom));
}

[Doc("A note in the project about something that is to be done.")]
internal sealed class TodoApi(Scope scope, ToDoItem dom) : ApiObject<ToDoItem>(scope, dom)
{
    public override string ToString() => Dom.Description;
    [Doc("What is to be done.")]
    public string Text { get => Dom.Description; set => Change("text", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("It is done.")]
    public bool Done { get => Dom.CurrentStatus == ToDoItemStatus.Accomplished; set => Change("done", Done, value, () => Dom.CurrentStatus = value ? ToDoItemStatus.Accomplished : ToDoItemStatus.Open); }
    [Doc("Removes the note.")]
    public void Remove() => Gone(() => Dom.ParentCollection.Delete(Dom));
}
