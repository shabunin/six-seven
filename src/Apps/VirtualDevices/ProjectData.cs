using System.IO;
using System.Text.Json;
using SixSeven.Core;

namespace VirtualDevices;

/// <summary>What the window is like the next time that somebody opens the project.</summary>
internal sealed record ViewSettings
{
    public bool IsByRoom { get; init; } = true;
    /// <summary>What is linked with nothing is shown too.</summary>
    public bool HasOthers { get; init; }
    /// <summary>Programming buttons are pressed without anybody.</summary>
    public bool IsAutomatic { get; init; }
    /// <summary>Lamps and blinds are 10 times faster.</summary>
    public bool IsFast { get; init; }
}

/// <summary>
/// What the app keeps in the project: its settings, and a copy of what is loaded into the devices. It is where the SDK has the data of all
/// apps (Project.AddinData). Writing it makes no step that can be undone.
/// </summary>
internal static class ProjectData
{
    private const string Settings = "Settings", Devices = "Devices";

    /// <summary>The settings; those of a new project when there are none, or when nobody can read them.</summary>
    public static ViewSettings SettingsIn(KnxProject file)
    {
        try { return Read(file, Settings) is { } data ? JsonSerializer.Deserialize<ViewSettings>(data) ?? new() : new(); }
        catch (JsonException) { return new(); }
    }

    public static void Keep(KnxProject file, ViewSettings settings) { if (settings != SettingsIn(file)) Write(file, Settings, JsonSerializer.SerializeToUtf8Bytes(settings)); }

    /// <summary>What was loaded into the devices when the project was saved, see <see cref="DeviceStore.Pack"/>.</summary>
    public static byte[]? DevicesIn(KnxProject file) => Read(file, Devices);

    /// <param name="all">Null when nothing is known of any device.</param>
    public static void KeepDevices(KnxProject file, byte[]? all) => Write(file, Devices, all);

    private static byte[]? Read(KnxProject file, string name)
    {
        try { return AppData.Find(file, App.Id, name) is { } data ? Convert.FromBase64String(data.Value) : null; }
        catch (FormatException) { return null; }
    }

    private static void Write(KnxProject file, string name, byte[]? data)
    {
        var (known, text) = (AppData.Find(file, App.Id, name), data == null ? null : Convert.ToBase64String(data));
        // In a session there can be somebody who may only look.
        if (known?.Value == text || file.Forbidden != null) return;
        file.History.Quietly(() =>
        {
            if (text == null) AppData.Remove(known!);
            else if (known != null) known.Value = text;
            else AppData.Add(file, App.Id, name, text);
        });
    }
}
