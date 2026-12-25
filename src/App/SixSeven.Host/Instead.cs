using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;

namespace SixSeven.Host;

/// <summary>Marks what takes the place of a method of .NET. One that belongs to an object gets the object first.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class InsteadOfAttribute(Type type, bool ofObject = false) : Attribute
{
    public Type Type => type;
    public bool OfObject => ofObject;
    /// <summary>Stands for "new", and gives back what is made.</summary>
    public bool IsMade { get; init; }
    /// <summary>The name there, when it cannot have the same here.</summary>
    public string? Name { get; init; }
    /// <summary>The only library that it is replaced in. An app for .NET Framework may know the type from another one, where a class of ours stands in for it.</summary>
    public string? Library { get; init; }
}

/// <summary>
/// What apps call in place of methods that .NET has too, but that do something else there than in .NET Framework.
/// Nobody calls these by name: <see cref="Retarget"/> puts them into the unpacked apps.
/// </summary>
public static partial class Instead
{
    /// <summary>The Windows Fonts folder starts a modal installer, even in a windowless host.</summary>
    public static void CopyHere(object folder, object item, object options)
    {
        if (item is string path && Portable.Fonts.FontSet.IsFont(path))
        {
            var self = folder.GetType().InvokeMember("Self", BindingFlags.GetProperty, null, folder, null)!;
            var destination = self.GetType().InvokeMember("Path", BindingFlags.GetProperty, null, self, null) as string;
            if (string.Equals(destination, Environment.GetFolderPath(Environment.SpecialFolder.Fonts), StringComparison.OrdinalIgnoreCase))
            {
                Portable.Fonts.FontSet.RegisterFile(path);
                Log.Write("Fonts", "INFO", $"Loaded {Path.GetFileName(path)} for this process.");
                return;
            }
        }
        folder.GetType().InvokeMember("CopyHere", BindingFlags.InvokeMethod, null, folder, [item, options]);
    }

    // .NET loads these for the program as a whole. A library of the app would be there twice then, with types that do not fit each other.
    [InsteadOf(typeof(Assembly)), MethodImpl(MethodImplOptions.NoInlining)]
    public static Assembly LoadFrom(string assemblyFile) => From(Assembly.GetCallingAssembly(), assemblyFile);

    [InsteadOf(typeof(Assembly)), MethodImpl(MethodImplOptions.NoInlining)]
    public static Assembly UnsafeLoadFrom(string assemblyFile) => From(Assembly.GetCallingAssembly(), assemblyFile);

    [InsteadOf(typeof(Assembly)), MethodImpl(MethodImplOptions.NoInlining)]
    public static Assembly LoadFile(string path) => From(Assembly.GetCallingAssembly(), path);

    [InsteadOf(typeof(Assembly)), MethodImpl(MethodImplOptions.NoInlining)]
    public static Assembly Load(byte[] rawAssembly) => From(Assembly.GetCallingAssembly(), rawAssembly);

    [InsteadOf(typeof(AppDomain), true), MethodImpl(MethodImplOptions.NoInlining)]
    public static Assembly Load(AppDomain domain, byte[] rawAssembly) => From(Assembly.GetCallingAssembly(), rawAssembly);

    [InsteadOf(typeof(AppDomain), true), MethodImpl(MethodImplOptions.NoInlining)]
    public static Assembly Load(AppDomain domain, string assemblyString) => ContextOf(Assembly.GetCallingAssembly()).LoadFromAssemblyName(new AssemblyName(assemblyString));

    [InsteadOf(typeof(AppDomain), true), MethodImpl(MethodImplOptions.NoInlining)]
    public static Assembly Load(AppDomain domain, AssemblyName assemblyRef) => ContextOf(Assembly.GetCallingAssembly()).LoadFromAssemblyName(assemblyRef);

    /// <summary>Only Windows has apartments. Everywhere else a thread for windows is one like any other.</summary>
    [InsteadOf(typeof(Thread), true)]
    public static void SetApartmentState(Thread thread, ApartmentState state)
    {
        ArgumentNullException.ThrowIfNull(thread);
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(state);
    }

    /// <summary>In .NET Framework each domain had a file of settings. .NET has that of the program, the one System.Configuration reads.</summary>
    [InsteadOf(typeof(AppDomainSetup), true)]
    public static string get_ConfigurationFile(AppDomainSetup setup) =>
        AppContext.GetData("APP_CONFIG_FILE") as string ?? Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetEntryAssembly()?.GetName().Name}.dll.config");

    /// <summary>Folders below the program where .NET Framework looked for libraries too: there are none.</summary>
    [InsteadOf(typeof(AppDomainSetup), true)]
    public static string? get_PrivateBinPath(AppDomainSetup setup) => null;

    // Methods with spans in them came with .NET, like the operator that makes a span of a string. An old app that finds one by its name
    // takes it for one it knows, and cannot call it.
    [InsteadOf(typeof(Type), true)]
    public static MethodInfo? GetMethod(Type type, string name) => Old(type.GetMethod(name));

    [InsteadOf(typeof(Type), true)]
    public static MethodInfo? GetMethod(Type type, string name, BindingFlags bindingAttr) => Old(type.GetMethod(name, bindingAttr));

    [InsteadOf(typeof(Type), true)]
    public static MethodInfo? GetMethod(Type type, string name, Type[] types) => Old(type.GetMethod(name, types));

    [InsteadOf(typeof(Type), true)]
    public static MethodInfo? GetMethod(Type type, string name, BindingFlags bindingAttr, Binder? binder, Type[] types, ParameterModifier[]? modifiers) => Old(type.GetMethod(name, bindingAttr, binder, types, modifiers));

    private static MethodInfo? Old(MethodInfo? m) => m != null && (m.ReturnType.IsByRefLike || m.GetParameters().Any(p => p.ParameterType.IsByRefLike)) ? null : m;

    /// <summary>
    /// .NET Framework filled the whole buffer from streams that decrypt or unpack, unless they ended. Since .NET 6 they give what they have at hand,
    /// and old code that reads once gets a piece: a file of settings that ends in the middle of a word.
    /// </summary>
    [InsteadOf(typeof(Stream), true)]
    public static int Read(Stream stream, byte[] buffer, int offset, int count) =>
        stream is System.Security.Cryptography.CryptoStream or System.IO.Compression.DeflateStream or System.IO.Compression.GZipStream && buffer != null && (uint)offset <= (uint)buffer.Length && (uint)count <= (uint)(buffer.Length - offset)
            ? stream.ReadAtLeast(buffer.AsSpan(offset, count), count, false) : stream.Read(buffer!, offset, count);

    // Whoever asked for an algorithm without saying which one got the usual one. .NET refuses that. These are the ones that the documentation of .NET Framework names.
#pragma warning disable SYSLIB0021, SYSLIB0022
    [InsteadOf(typeof(HMAC), Name = "Create")] public static HMAC UsualHmac() => new HMACSHA1();
    [InsteadOf(typeof(KeyedHashAlgorithm), Name = "Create")] public static KeyedHashAlgorithm UsualKeyedHash() => new HMACSHA1();
    [InsteadOf(typeof(HashAlgorithm), Name = "Create")] public static HashAlgorithm UsualHash() => new SHA1CryptoServiceProvider();
    [InsteadOf(typeof(SymmetricAlgorithm), Name = "Create")] public static SymmetricAlgorithm UsualSymmetric() => new RijndaelManaged();
    [InsteadOf(typeof(AsymmetricAlgorithm), Name = "Create")] public static AsymmetricAlgorithm UsualAsymmetric() => new RSACryptoServiceProvider();
#pragma warning restore SYSLIB0021, SYSLIB0022

    [InsteadOf(typeof(Environment))]
    public static string GetFolderPath(Environment.SpecialFolder folder) => WindowsPaths.Folder(folder);

    // While an agent works with an app, nothing is opened on the screen of the user. The classes of .NET Framework do the same by themselves.
    private const string OfProcesses = "System.Diagnostics.Process";

    [InsteadOf(typeof(Process), Library = OfProcesses)]
    public static Process? Start(ProcessStartInfo startInfo) => IsKeptBack(startInfo) ? null : Process.Start(startInfo);

    [InsteadOf(typeof(Process), Library = OfProcesses)]
    public static Process? Start(string fileName) => Process.Start(WindowsPaths.Here(fileName)!);

    [InsteadOf(typeof(Process), true, Library = OfProcesses)]
    public static bool Start(Process process) => !IsKeptBack(process.StartInfo) && process.Start();

    private static bool IsKeptBack(ProcessStartInfo? start)
    {
        if (start is not { UseShellExecute: true } || Portable.Windows.Desktop.Apart is not { } stage) return false;
        stage.Open(start.FileName);
        return true;
    }

    // This host loads add-ins directly. Its domain has no ClickOnce activation manifest.
    [InsteadOf(typeof(AppDomain), true)]
    public static object? get_ActivationContext(AppDomain domain) => null;

    // Framework apps use Windows IDs, including when passing a zone to a converter.
    [InsteadOf(typeof(TimeZoneInfo), true)]
    public static string get_Id(TimeZoneInfo zone) =>
        !OperatingSystem.IsWindows() && ReferenceEquals(zone, TimeZoneInfo.Local)
            && TimeZoneInfo.TryConvertIanaIdToWindowsId(zone.Id, out var windows) ? windows : zone.Id;

    [InsteadOf(typeof(System.Windows.Markup.XamlReader)), MethodImpl(MethodImplOptions.NoInlining)]
    public static object Parse(string xaml)
    {
        // A missing translation can leave a resource key in place of a FlowDocument.
        // Keep the text visible until the control has a translation. Never parse it as markup.
        if (xaml is { Length: > 1 } && xaml[0] == '$' && !xaml.Contains('<')
            && new System.Diagnostics.StackFrame(1, false).GetMethod()?.DeclaringType is { } caller
            && typeof(System.Windows.Controls.RichTextBox).IsAssignableFrom(caller))
        {
            Log.Write("Translation", "WARN", "The translated document is unavailable. Showing its key as text.");
            return new System.Windows.Documents.FlowDocument(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(xaml)));
        }
        return System.Windows.Markup.XamlReader.Parse(xaml);
    }

    [InsteadOf(typeof(Environment))]
    public static string GetFolderPath(Environment.SpecialFolder folder, Environment.SpecialFolderOption option) => WindowsPaths.Folder(folder, option);

    private static AssemblyLoadContext ContextOf(Assembly asking) => AssemblyLoadContext.GetLoadContext(asking) ?? AssemblyLoadContext.Default;
    private static Assembly From(Assembly asking, string file) => ContextOf(asking) is AppLoadContext app ? app.From(Path.GetFullPath(WindowsPaths.Here(file)!)) : Assembly.LoadFrom(file);
    private static Assembly From(Assembly asking, byte[] raw) => ContextOf(asking).LoadFromStream(new MemoryStream(raw));
}
