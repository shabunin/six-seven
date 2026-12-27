using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;

namespace SixSeven.Compat;

/// <summary>One key with its values and the keys in it.</summary>
internal sealed class Node
{
    public readonly SortedDictionary<string, Node> Keys = new(StringComparer.OrdinalIgnoreCase);
    public readonly SortedDictionary<string, (RegistryValueKind Kind, object Value)> Values = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Is gone when the program ends.</summary>
    public bool IsVolatile;
    public bool IsDeleted;

    public Node? Find(string path)
    {
        var n = this;
        foreach (var part in path.Split('\\', StringSplitOptions.RemoveEmptyEntries)) if (!n.Keys.TryGetValue(part, out n)) return null;
        return n;
    }

    public Node Make(string path, bool isVolatile = false)
    {
        var n = this;
        foreach (var part in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!n.Keys.TryGetValue(part, out var next)) n.Keys[part] = next = new() { IsVolatile = isVolatile };
            n = next;
        }
        return n;
    }
}

/// <summary>
/// The registry of a computer that has none: a file of the user. It is written after each change. Two programs at the same time
/// do not see each other's changes, and the later one wins.
/// </summary>
internal static class Store
{
    public static readonly Lock Lock = new();
    private static readonly Node Root = Load();
    private static string File => AppContext.GetData("SixSeven.Registry") as string
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "registry.json");

    public static Node Hive(string name) => name == "HKEY_CLASSES_ROOT" ? Root.Make("HKEY_LOCAL_MACHINE\\SOFTWARE\\Classes") : Root.Make(name);

    private static Node Load()
    {
        var root = new Node();
        try
        {
            if (System.IO.File.Exists(File))
            {
                using var text = JsonDocument.Parse(System.IO.File.ReadAllBytes(File));
                Read(text.RootElement, root);
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            // Somebody has been at it. It is kept, so that it can be mended.
            System.IO.File.Copy(File, File + ".broken", true);
            root = new();
        }
        // Programs look here for the version of .NET Framework. They get the abilities of 4.8. Only this one key is gone
        // when the program ends. The keys around it stay, and with them what apps keep for the whole computer.
        var net = root.Make("HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4").Make("Full", true);
        (net.Values["Release"], net.Values["Version"], net.Values["Install"]) = ((RegistryValueKind.DWord, 528040), (RegistryValueKind.String, "4.8.03752"), (RegistryValueKind.DWord, 1));
        return root;
    }

    private static void Read(JsonElement from, Node to)
    {
        if (from.TryGetProperty("values", out var values))
            foreach (var v in values.EnumerateObject())
            {
                var kind = Enum.Parse<RegistryValueKind>(v.Value[0].GetString()!);
                var x = v.Value[1];
                to.Values[v.Name] = (kind, kind switch
                {
                    RegistryValueKind.DWord => x.GetInt32(),
                    RegistryValueKind.QWord => x.GetInt64(),
                    RegistryValueKind.String or RegistryValueKind.ExpandString => x.GetString()!,
                    RegistryValueKind.MultiString => x.EnumerateArray().Select(s => s.GetString()!).ToArray(),
                    _ => x.GetBytesFromBase64(),
                });
            }
        if (from.TryGetProperty("keys", out var keys)) foreach (var k in keys.EnumerateObject()) Read(k.Value, to.Keys[k.Name] = new());
    }

    public static void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        var next = $"{File}.{Environment.ProcessId}";
        using (var f = System.IO.File.Create(next))
        using (var w = new Utf8JsonWriter(f, new() { Indented = true })) Write(w, Root);
        System.IO.File.Move(next, File, true);
    }

    private static void Write(Utf8JsonWriter w, Node n)
    {
        w.WriteStartObject();
        if (n.Values.Count > 0)
        {
            w.WriteStartObject("values");
            foreach (var (name, (kind, value)) in n.Values)
            {
                w.WriteStartArray(name);
                w.WriteStringValue(kind.ToString());
                switch (value)
                {
                    case int i: w.WriteNumberValue(i); break;
                    case long l: w.WriteNumberValue(l); break;
                    case string s: w.WriteStringValue(s); break;
                    case string[] all:
                        w.WriteStartArray();
                        foreach (var s in all) w.WriteStringValue(s);
                        w.WriteEndArray();
                        break;
                    case byte[] b: w.WriteBase64StringValue(b); break;
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        if (n.Keys.Values.Any(k => !k.IsVolatile || k.Keys.Count > 0))
        {
            w.WriteStartObject("keys");
            foreach (var (name, k) in n.Keys)
                if (!k.IsVolatile) { w.WritePropertyName(name); Write(w, k); }
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }
}
