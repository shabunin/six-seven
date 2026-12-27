using System.Globalization;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

/// <summary>Reads values from the bus as the datapoint types of the project describe them.</summary>
internal sealed class ValueReader(Scope scope)
{
    private BusValues? _values;

    public Scope Scope => scope;
    public GroupAddressApi? GroupAt(ushort n) => scope.Addresses.TryGetValue(n, out var g) ? scope.Of<GroupAddressApi>(g) : null;
    public DeviceApi? DeviceAt(ushort n) => scope.Devices.TryGetValue(KnxAddress.Individual(n), out var d) ? scope.Of<DeviceApi>(d) : null;

    /// <summary>The type of the values of an address: its own, or that of the first object that is linked to it.</summary>
    public string? TypeOf(GroupAddressApi? g) => g == null ? null : scope.FindType(g.Dpt ?? g.Objects.Select(o => o.Dpt).FirstOrDefault(t => t != null) ?? "-")?.Id;

    public T Read<T>(Func<BusValues, T> what)
    {
        // Scripts write numbers and dates in one way, whatever language the program speaks.
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { return what(_values ??= Inside.Values(scope.Dom)); }
        finally { CultureInfo.CurrentCulture = before; }
    }

    public (object? Value, string Text) ValueOf(Telegram t) => t.Value is not { } bytes ? (null, "") : TypeOf(GroupAt(t.Destination)) is var type
        ? Read(v => (v.Plain(type, bytes, t.IsShortValue), v.Text(type, bytes, t.IsShortValue))) : default;
}

/// <summary>What devices are asked, by scripts and by those who work without one.</summary>
internal static class BusQuestions
{
    /// <summary>The connection, when telegrams can be sent over it.</summary>
    /// <exception cref="ScriptMistake">There is none, or it only listens.</exception>
    public static BusLink Sending(IBusStation? station) => station is not { Info.IsOn: true, Link: { } link } ? throw new ScriptMistake("There is no connection to the bus. The program has to be connected first.")
        : station.Info.IsBusMonitor ? throw new ScriptMistake("The connection is a bus monitor, which only listens: nothing can be sent or asked over it. It has to be connected without the bus monitor.")
        : station.Info.ListensOnly ? throw new ScriptMistake("The user has set the program to only listen to the bus: nothing can be sent or asked. Only the user can change that, with Listen only in the menu Bus.") : link;

    /// <summary>All addresses of a line that is written as "1.1".</summary>
    public static IReadOnlyList<ushort> Line(string text) => ProjectApi.Parts(text) is [>= 0 and <= 15 and var a, >= 0 and <= 15 and var b] ? BusNetwork.Line(a, b)
        : throw new ScriptMistake($"\"{text}\" is no address of a line. Write it as \"1.1\", or give a list of addresses.");

    public static ushort Device(string text) => KnxAddress.TryIndividual(text, out var a) ? a : throw new ScriptMistake($"\"{text}\" is no individual address. Write it as \"1.1.5\".");

    /// <summary>Asks a device something, with the tool key of the project when the device has it.</summary>
    /// <param name="key">The key of the project for what its devices keep closed.</param>
    public static async Task<T> With<T>(BusLink link, ushort address, uint? key, Func<BusDevice, CancellationToken, Task<T>> what, CancellationToken cancel)
    {
        await using var d = await link.Reach(address, cancel);
        if (key is { } k) await d.Authorize(k, cancel);
        return await what(d, cancel);
    }

    /// <summary>Whether somebody else loads or reads devices now: asking in between would disturb it.</summary>
    public static void NotNow(IBusStation? station) { if (station?.Work is { } work) throw new ScriptMistake($"{work}"); }
}
