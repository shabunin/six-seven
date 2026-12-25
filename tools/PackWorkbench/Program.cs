using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SixSeven.Host.Tests;

// Run at the repository root. Private inputs stay outside the package.
const string name = "WorkBench";
const string source = "src/Apps/" + name;
const string output = "artifacts/apps";
const string local = "LOCAL-WorkBench";
var id = Environment.GetEnvironmentVariable("WorkbenchId") ?? local;
if (id != local && !Regex.IsMatch(id, @"^M[0-9A-Fa-f]{4}-A[0-9A-Fa-f]{4}$"))
    throw new ArgumentException("Expected a MyKNX App ID in the form Mxxxx-Axxxx.");
var key = Environment.GetEnvironmentVariable("WorkbenchKey");
if (string.IsNullOrEmpty(key))
{
    if (id != local) throw new ArgumentException("Set WorkbenchKey to your signing key for a registered build.");
    key = "artifacts/keys/Workbench.local.snk";
    Directory.CreateDirectory("artifacts/keys");
    if (!File.Exists(key))
    {
        using var rsa = new RSACryptoServiceProvider(2048) { PersistKeyInCsp = false };
        using var file = new FileStream(key, FileMode.CreateNew);
        file.Write(rsa.ExportCspBlob(true));
    }
}
if (!File.Exists(key)) throw new FileNotFoundException("Missing signing key.", key);
var build = new ProcessStartInfo("dotnet") { UseShellExecute = false };
foreach (var arg in new[] { "build", source, "-c", "Release", "-p:WorkbenchId=" + id, "-p:WorkbenchKey=" + Path.GetFullPath(key) })
    build.ArgumentList.Add(arg);
using var child = Process.Start(build)!;
child.WaitForExit();
if (child.ExitCode != 0) return child.ExitCode;

const string built = $"artifacts/bin/{name}/release/";
string[] assemblies = [name + ".dll", "WorkBench.Extended.dll"];
foreach (var dll in assemblies)
    if (AssemblyName.GetAssemblyName(built + dll).GetPublicKeyToken() is not { Length: > 0 })
        throw new InvalidDataException($"Expected {dll} to be signed.");
var manifest = XDocument.Load(source + "/AddInManifest.xml");
manifest.Root!.SetAttributeValue("AppId", id);
var help = HelpMaker.Make(new Dictionary<string, byte[]>
{
    ["index.htm"] = File.ReadAllBytes(source + "/index.htm"),
    ["contents.hhc"] = "<html><body><ul><li><object type=\"text/sitemap\"><param name=\"Name\" value=\"WorkBench\"><param name=\"Local\" value=\"index.htm\"></object></ul></body></html>"u8.ToArray()
}, "WorkBench", "index.htm", "contents.hhc", 0x409);
Directory.CreateDirectory(output);
var target = $"{output}/{name}{(id == local ? "" : "-" + id)}.etsapp";
using (var zip = new ZipArchive(File.Create(target + ".tmp"), ZipArchiveMode.Create))
{
    foreach (var dll in assemblies) zip.CreateEntryFromFile(built + dll, dll);
    zip.CreateEntryFromFile(source + "/Workbench.png", "Workbench.png");
    using (var stream = zip.CreateEntry("AddInManifest.xml").Open()) manifest.Save(stream);
    using (var stream = zip.CreateEntry("Help/Workbench.chm").Open()) stream.Write(help);
}
File.Move(target + ".tmp", target, true);
Console.WriteLine($"{target} ({id})");
return 0;
