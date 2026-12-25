using Microsoft.Win32;
using Real = Microsoft.Win32.Registry;

namespace Portable;

/// <summary>The registry of Windows, where there is one. Elsewhere there are no keys in it, and what is written goes nowhere.</summary>
public static class Registry
{
    private static bool Is => OperatingSystem.IsWindows();
#pragma warning disable CA1416
    public static RegistryKey LocalMachine { get; } = new(Is ? Real.LocalMachine : null, "HKEY_LOCAL_MACHINE");
    public static RegistryKey CurrentUser { get; } = new(Is ? Real.CurrentUser : null, "HKEY_CURRENT_USER");
    public static RegistryKey ClassesRoot { get; } = new(Is ? Real.ClassesRoot : null, "HKEY_CLASSES_ROOT");

    public static object? GetValue(string key, string? name, object? otherwise) => Is ? Real.GetValue(key, name, otherwise) : null;
}

public sealed class RegistryKey(Microsoft.Win32.RegistryKey? real, string name) : IDisposable
{
    public string Name => real?.Name ?? name;
    public int SubKeyCount => real?.SubKeyCount ?? 0;
    public int ValueCount => real?.ValueCount ?? 0;

    public static RegistryKey OpenBaseKey(RegistryHive hive, RegistryView view) =>
        new(OperatingSystem.IsWindows() ? Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view) : null, hive.ToString());

    private RegistryKey? Under(Func<Microsoft.Win32.RegistryKey, Microsoft.Win32.RegistryKey?> open, string under) => real != null && open(real) is { } k ? new(k, name + "\\" + under) : null;

    public RegistryKey? OpenSubKey(string key) => Under(k => k.OpenSubKey(key), key);
    public RegistryKey? OpenSubKey(string key, bool writable) => Under(k => k.OpenSubKey(key, writable), key);
    public RegistryKey? OpenSubKey(string key, RegistryKeyPermissionCheck check) => Under(k => k.OpenSubKey(key, check), key);
    public RegistryKey CreateSubKey(string key) => Under(k => k.CreateSubKey(key), key) ?? new(null, name + "\\" + key);
    public void DeleteSubKey(string key) => real?.DeleteSubKey(key);
    public void DeleteSubKeyTree(string key) => real?.DeleteSubKeyTree(key);

    public object? GetValue(string? value) => real?.GetValue(value);
    public object? GetValue(string? value, object? otherwise) => real == null ? otherwise : real.GetValue(value, otherwise);
    public RegistryValueKind GetValueKind(string? value) => real?.GetValueKind(value) ?? RegistryValueKind.None;
    public void SetValue(string? value, object to) => real?.SetValue(value, to);
    public string[] GetValueNames() => real?.GetValueNames() ?? [];
    public string[] GetSubKeyNames() => real?.GetSubKeyNames() ?? [];

    public void Flush() => real?.Flush();
    public void Close() => real?.Close();
    public void Dispose() => real?.Dispose();
    public override string ToString() => Name;
}
