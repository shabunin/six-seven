namespace SixSeven.Core;

/// <summary>The values that the project has for the parameters of a device, by the full identifiers of the references, and what the modules of the device were made with.</summary>
public sealed class DeviceValues : Dictionary<string, string>
{
    public DeviceValues() : this([]) { }
    public DeviceValues(IEnumerable<KeyValuePair<string, string>> values) : this(values, []) { }
    internal DeviceValues(IEnumerable<KeyValuePair<string, string>> values, ModuleArguments noted) : base(values) => Arguments = Noted = noted;

    /// <summary>The arguments that the project has for the instances of modules.</summary>
    internal ModuleArguments Noted { get; }
    /// <summary>The same, with those of modules that have come into use and are not in the project yet. An evaluation works them out.</summary>
    internal IReadOnlyDictionary<string, string> Arguments { get; set; }

    internal DeviceValues Copy() => new(this, Noted) { Arguments = Arguments };
    /// <summary>Whether everything in it is the same as in another one.</summary>
    public bool IsSame(DeviceValues other) => Same(this, other) && Same(Noted, other.Noted);
    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) => a == b || a.Count == b.Count && a.All(v => b.TryGetValue(v.Key, out var other) && other == v.Value);
}

/// <summary>What the instances of modules were made with, by the identifiers that the arguments have there: MD-1_M-2_MI-1_A-3 is MD-1_A-3 of one instance.</summary>
internal sealed class ModuleArguments : Dictionary<string, string>
{
    /// <summary>The numbers that these have from each allocator, once somebody has asked.</summary>
    internal Dictionary<string, HashSet<long>>? Taken;
}
