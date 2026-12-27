using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text;

namespace SixSeven.Host;

/// <summary>What has to be switched on in .NET for apps that were made for .NET Framework.</summary>
internal static class OldFramework
{
    private const string BinaryFormatter = "System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization";

    static OldFramework() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>
    /// The part of .NET that reads resources looks at the switch once, long before an app comes. It is told yes here, and it alone:
    /// BinaryFormatter, which it needs for the pictures of Windows Forms, looks when it is first used, and is off until <see cref="Prepare"/>.
    /// </summary>
#pragma warning disable CA2255 // The tools all begin with this library. The program and its tests say it before anything else.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void AllowResources()
    {
        if (AppContext.TryGetSwitch(BinaryFormatter, out var on) && on) return;
        AppContext.SetSwitch(BinaryFormatter, true);
        RuntimeHelpers.RunClassConstructor(typeof(System.Resources.ResourceReader).TypeHandle);
        AppContext.SetSwitch(BinaryFormatter, false);
    }

    public static void Prepare(AppPackage package)
    {
        // Whoever reads somebody else's file with it may run somebody else's code. So only for an app that wants it.
        if (AppContext.TryGetSwitch(BinaryFormatter, out var on) && on) return;
        if (!Directory.EnumerateFiles(package.Folder, "*.dll", SearchOption.AllDirectories).Any(NeedsBinaryFormatter)) return;
        AppContext.SetSwitch(BinaryFormatter, true);
        Log.Write(package.Name, "INFO", "The app uses BinaryFormatter, which is not safe for untrusted files. BinaryFormatter is enabled.");
    }

    private static bool NeedsBinaryFormatter(string file)
    {
        try
        {
            using var pe = new PEReader(File.OpenRead(file));
            if (!pe.HasMetadata) return false;
            var r = pe.GetMetadataReader();
            return r.TypeReferences.Select(r.GetTypeReference).Any(t => r.StringComparer.Equals(t.Name, "BinaryFormatter") && r.StringComparer.Equals(t.Namespace, "System.Runtime.Serialization.Formatters.Binary"))
                || r.ManifestResources.Select(r.GetManifestResource).Any(q => q.Implementation.IsNil && r.GetString(q.Name).EndsWith(".resources", StringComparison.Ordinal) && HasObjects(pe, (int)q.Offset));
        }
        catch (Exception e) when (e is BadImageFormatException or IOException) { return false; }
    }

    /// <summary>Whether there is more than texts, numbers and bytes in some resources. Pictures of Windows Forms are written with BinaryFormatter there.</summary>
    private static bool HasObjects(PEReader pe, int offset)
    {
        if (pe.PEHeaders.CorHeader?.ResourcesDirectory is not { Size: > 0 } at) return false;
        var all = pe.GetSectionData(at.RelativeVirtualAddress);
        var r = all.GetReader(offset, all.Length - offset);
        r.ReadInt32(); // The length.
        if (r.ReadUInt32() != 0xBEEFCACE) return false;
        r.ReadInt32();
        var skip = r.ReadInt32();
        r.Offset += skip;
        if (r.ReadInt32() < 2) return true; // The oldest have a type for everything.
        r.ReadInt32(); // How many there are, and then how many types of objects.
        return r.ReadInt32() > 0;
    }
}
