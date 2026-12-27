using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

/// <summary>What a space is, in the words of ETS 6.</summary>
public enum SpaceType { Building = 0, Part = 1, Floor = 2, Stairway = 3, Room = 4, Corridor = 5, Cabinet = 6 }

[Doc("Building, floor, room, cabinet or other space.")]
internal sealed class SpaceApi(Scope scope, BuildingPart dom) : ApiObject<BuildingPart>(scope, dom)
{
    public override string ToString() => Path;

    [Doc("Type of the space.")]
    public SpaceType Type => (SpaceType)(int)Dom.Type;
    [Doc("Name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Number (any text).")]
    public string Number { get => Dom.Number; set => Change("number", Dom.Number, value ?? "", () => Dom.Number = value ?? ""); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("Completion status.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("Line for new devices in the space, or null.")]
    public LineApi? Line { get => (LineApi?)Scope.Of(Dom.CurrentLine); set => Change("line", Line?.Address, value?.Address, () => Dom.CurrentLine = value?.Dom!); }
    [Doc("Usage of the room, for example \"Kitchen\", or null. Only the usages defined by KNX are valid.")]
    public string? Usage
    {
        get => Dom.Usage?.Text;
        set
        {
            var usage = string.IsNullOrEmpty(value) ? null : Scope.Master.SpaceUsages.Of<SpaceUsage>().FirstOrDefault(u => u.Text.Equals(value, StringComparison.OrdinalIgnoreCase))
                ?? throw new ScriptMistake($"Unknown usage \"{value}\".{Near.Suggest(value, Scope.Master.SpaceUsages.Of<SpaceUsage>().Select(u => u.Text))}");
            Change("usage", Usage, usage?.Text, () => Dom.Usage = usage!);
        }
    }
    [Doc("Path of names, for example \"House/Ground floor/Kitchen\".")]
    public string Path => Dom.ParentBuildingPart is { } p ? $"{Scope.Of<SpaceApi>(p).Path}/{Dom.Name}" : Dom.Name;
    [Doc("Parent space, or null.")]
    public SpaceApi? Parent => (SpaceApi?)Scope.Of(Dom.ParentBuildingPart);
    [Doc("Spaces directly in this space.")]
    public SpaceApi[] Spaces => Scope.All<SpaceApi>(Dom.BuildingParts);
    [Doc("All spaces in this space, at all levels.")]
    public SpaceApi[] AllSpaces => [.. Spaces.SelectMany(s => s.AllSpaces.Prepend(s))];
    [Doc("Devices directly in this space.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Dom.Devices);
    [Doc("Devices in this space and in all spaces below it.")]
    public DeviceApi[] AllDevices => [.. AllSpaces.Prepend(this).SelectMany(s => s.Devices)];
    [Doc("Functions of the space, for example \"Ceiling light\" with its group addresses.")]
    public FunctionApi[] Functions => Scope.All<FunctionApi>(Dom.BuildingFunctions);

    [Doc("Adds a space in this space.")]
    public SpaceApi AddSpace(SpaceType type, string name) => Make(Scope, Dom.BuildingParts, type, name);

    internal static SpaceApi Make(Scope scope, BuildingPartCollection to, SpaceType type, string name)
    {
        var made = to.Add(Named(name), (BuildingPartType)(int)type).First();
        if (name.Length > 0 && made.Name != name) made.Name = name;
        var api = scope.Of<SpaceApi>(made);
        scope.Note(ChangeKind.Add, api.Label);
        return api;
    }

    [Doc("Assigns devices to this space. They are removed from their previous space.")]
    public void Put(DeviceApi[] devices) { foreach (var d in devices) d.Space = this; }

    [Doc("Adds a function. type is one of project.functionTypes, for example \"switchable light\", \"dimmable light\" or \"sun protection\"; without type, a custom function is added.")]
    public FunctionApi AddFunction(string name, string? type = null)
    {
        var known = type == null ? null : FunctionApi.TypeOf(Scope, type);
        var made = Dom.BuildingFunctions.Add([Named(name)]).First();
        if (known != null) made.FunctionType = known;
        var api = Scope.Of<FunctionApi>(made);
        Scope.Note(ChangeKind.Add, api.Label, $"in {Path}");
        return api;
    }

    [Doc("Moves the space with its contents to another space.")]
    public void MoveTo(SpaceApi space)
    {
        for (var s = space; s != null; s = s.Parent) if (s == this) throw new ScriptMistake($"{Label} cannot be moved into itself.");
        var label = Label;
        space.Dom.Move(Dom);
        Scope.Note(ChangeKind.Move, label, $"into {space.Path}");
    }

    [Doc("Removes the space with all spaces in it. The devices remain in the project.")]
    public void Remove() => Gone(() => (Dom.ParentBuildingPart?.BuildingParts ?? Dom.ParentInstallation.Buildings).Delete(Dom));
}

[Doc("Function of a room, for example a light or a blind, with its group addresses.")]
internal sealed class FunctionApi(Scope scope, BuildingFunction dom) : ApiObject<BuildingFunction>(scope, dom)
{
    public override string ToString() => Dom.Name;

    internal static FunctionType TypeOf(Scope scope, string text) => scope.Master.AllFunctionTypes.Of<FunctionType>().Where(t => t.Text.Equals(text, StringComparison.OrdinalIgnoreCase)).MinBy(t => t.Status)
        ?? throw new ScriptMistake(!scope.Master.AllFunctionTypes.Of<FunctionType>().Any() ? "Function types are not supported in this project (older ETS version). Omit the type." : $"Unknown function type \"{text}\".{Near.Suggest(text, scope.Master.AllFunctionTypes.Of<FunctionType>().Select(t => t.Text))} Available: {Near.Some(scope.Master.AllFunctionTypes.Of<FunctionType>().Select(t => t.Text), 30)}.");

    [Doc("Name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Number (any text).")]
    public string Number { get => Dom.Number; set => Change("number", Dom.Number, value ?? "", () => Dom.Number = value ?? ""); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("Completion status.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("Group for new addresses of the function, or null.")]
    public GroupApi? DefaultGroup { get => (GroupApi?)Scope.Of(Dom.DefaultGroupRange); set => Change("default group", DefaultGroup?.ToString(), value?.ToString(), () => Dom.DefaultGroupRange = value?.Dom!); }
    [Doc("Moves the function to another space.")]
    public void MoveTo(SpaceApi space)
    {
        if (space.Dom == Dom.ParentBuildingPart) return;
        var label = Label;
        space.Dom.Move([Dom]);
        Scope.Note(ChangeKind.Move, label, $"to {space.Path}");
    }
    [Doc("Function type, for example \"switchable light\", or null for a custom function.")]
    public string? Type { get => Dom.FunctionType?.Text; set { var type = TypeOf(Scope, value ?? ""); Change("type", Type, type.Text, () => Dom.FunctionType = type); } }
    [Doc("Space of the function.")]
    public SpaceApi? Space => (SpaceApi?)Scope.Of(Dom.ParentBuildingPart);
    [Doc("Group addresses of the function.")]
    public GroupAddressApi[] Addresses => Scope.All<GroupAddressApi>(Dom.GroupAddressRefs.Of<GroupAddressRef>().Select(r => r.GroupAddress).Where(g => g is not null));
    [Doc("Group addresses of the function with their roles.", Type = "{ role: string; address: GroupAddress }[]")]
    public Dictionary<string, object?>[] Roles => [.. Dom.GroupAddressRefs.Of<GroupAddressRef>().Where(r => r.GroupAddress is not null).Select(r => new Dictionary<string, object?> { ["role"] = r.Role, ["address"] = Scope.Of(r.GroupAddress) })];

    [Doc("Adds a group address. role is its role in the function, for example \"SwitchOnOff\" or \"InfoOnOff\".")]
    public void Link(GroupAddressApi address, string? role = null)
    {
        if (Dom.GroupAddressRefs.Of<GroupAddressRef>().Any(r => r.GroupAddress == address.Dom)) return;
        var made = Dom.Link([address.Dom]).First();
        if (role != null) made.Role = role;
        Scope.Note(ChangeKind.Link, Label, $"to {address}");
    }

    [Doc("Removes a group address from the function. The address remains in the project.")]
    public void Unlink(GroupAddressApi address)
    {
        if (Dom.GroupAddressRefs.Of<GroupAddressRef>().Where(r => r.GroupAddress == address.Dom).ToList() is not { Count: > 0 } all) return;
        Dom.Unlink(all);
        Scope.Note(ChangeKind.Unlink, Label, $"from {address}");
    }

    [Doc("Removes the function. Its group addresses remain in the project.")]
    public void Remove() => Gone(() => Dom.ParentBuildingPart.BuildingFunctions.Delete([Dom]));
}

[Doc("Trade: devices grouped by purpose, for example \"Heating\".")]
internal sealed class TradeApi(Scope scope, Trade dom) : ApiObject<Trade>(scope, dom)
{
    public override string ToString() => Path;
    [Doc("Name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Number (any text).")]
    public string Number { get => Dom.Number; set => Change("number", Dom.Number, value ?? "", () => Dom.Number = value ?? ""); }
    [Doc("Description.")]
    public string Description { get => Dom.Description; set => Change("description", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("Completion status.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("Moves the trade with its contents to another trade.")]
    public void MoveTo(TradeApi trade)
    {
        for (var up = trade.Dom; up is not null; up = up.ParentTrade) if (up == Dom) throw new ScriptMistake($"{Label} cannot be moved into itself.");
        var label = Label;
        trade.Dom.Move(Dom);
        Scope.Note(ChangeKind.Move, label, $"to {trade.Path}");
    }
    [Doc("Path of names, for example \"Climate/Heating\".")]
    public string Path => Dom.ParentTrade is { } p ? $"{Scope.Of<TradeApi>(p).Path}/{Dom.Name}" : Dom.Name;
    [Doc("Parent trade, or null.")]
    public TradeApi? Parent => (TradeApi?)Scope.Of(Dom.ParentTrade);
    [Doc("Trades directly in this trade.")]
    public TradeApi[] Trades => Scope.All<TradeApi>(Dom.Trades);
    [Doc("Devices in this trade.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Dom.Devices);

    [Doc("Adds a trade in this trade.")]
    public TradeApi AddTrade(string name) => Make(Scope, Dom.Trades, name);

    internal static TradeApi Make(Scope scope, TradeCollection to, string name)
    {
        var made = to.Add(Named(name)).First();
        if (name.Length > 0 && made.Name != name) made.Name = name;
        var api = scope.Of<TradeApi>(made);
        scope.Note(ChangeKind.Add, api.Label);
        return api;
    }

    [Doc("Assigns devices to this trade. They are removed from their previous trade.")]
    public void Put(DeviceApi[] devices) { foreach (var d in devices) d.Trade = this; }
    [Doc("Removes the trade with all trades in it. The devices remain in the project.")]
    public void Remove() => Gone(() => (Dom.ParentTrade?.Trades ?? Dom.ParentInstallation.Trades).Delete(Dom));
}

[Doc("To-do item of the project.")]
internal sealed class TodoApi(Scope scope, ToDoItem dom) : ApiObject<ToDoItem>(scope, dom)
{
    public override string ToString() => Dom.Description;
    [Doc("Text of the item.")]
    public string Text { get => Dom.Description; set => Change("text", Dom.Description, value ?? "", () => Dom.Description = value ?? ""); }
    [Doc("True if the item is done.")]
    public bool Done { get => Dom.CurrentStatus == ToDoItemStatus.Accomplished; set => Change("done", Done, value, () => Dom.CurrentStatus = value ? ToDoItemStatus.Accomplished : ToDoItemStatus.Open); }
    [Doc("Removes the item.")]
    public void Remove() => Gone(() => Dom.ParentCollection.Delete(Dom));
}
