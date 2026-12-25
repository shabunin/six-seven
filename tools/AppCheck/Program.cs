using System.IO.Compression;
using System.Reflection.Metadata;
using SixSeven.AppCheck;

// Tells what an ETS app needs that is not there. Only the references of its assemblies are read, the
// names of the types and members that it uses; nothing of the app is run, and its own code is not looked at.
//
// Of our own assemblies the code is read too, to tell the names behind which there is something from those that
// only pretend. Their metadata tell that they are ours, not their names: with a folder of another program as the host
// it stops before any code is read.
//
//   AppCheck [--all] [--main] [--list] [--by-member] [--sdk] [--references-only] [--json=file] [--markdown=file] [--find=pattern] [--host=folder] <app.etsapp | folder>...

var all = args.Contains("--all");             // also what comes from .NET, and not only from WPF and the SDK
var byMember = args.Contains("--by-member");  // one list for all apps, by how many need a thing
var verbose = args.Contains("--list");
var referencesOnly = args.Contains("--references-only"); // skip compiled markup and resources
var mainOnly = args.Contains("--main");       // not what the libraries need that an app brings along and that others have made
var sdkUse = args.Contains("--sdk");          // which members of the SDK are used, by how many apps
var json = args.FirstOrDefault(a => a.StartsWith("--json="))?[7..];        // everything, also what the libraries that came along need
var markdown = args.FirstOrDefault(a => a.StartsWith("--markdown="))?[11..]; // the same to read
var host = args.FirstOrDefault(a => a.StartsWith("--host="))?[7..];        // the program as it is handed out, with the packages that it brings
host ??= new[] { "debug", "release" }.Select(c => Path.Combine(AppContext.BaseDirectory, "..", "..", "SixSeven", c)).FirstOrDefault(Directory.Exists) ?? AppContext.BaseDirectory;
var find = args.FirstOrDefault(a => a.StartsWith("--find="))?[7..] is { } pattern ? new System.Text.RegularExpressions.Regex(pattern) : null; // names every use of something
var paths = args.Where(a => !a.StartsWith("--"))
    .SelectMany(a => Directory.Exists(a) ? Directory.GetFiles(a, "*.etsapp") : [a]).Order(StringComparer.OrdinalIgnoreCase).ToList();
if (paths.Count == 0)
{
    Console.Error.WriteLine("usage: AppCheck [--all] [--list] [--by-member] <app.etsapp | folder>...");
    return 2;
}

string[] ours = ["Knx.Ets.Common.Types", "Knx.Ets.Common.Resources", "Knx.Ets.Sdk", "Knx.Ets.Sdk.AddIns.AddInViews",
    "WindowsBase", "PresentationCore", "PresentationFramework", "System.Xaml", "System.AddIn", "System.AddIn.Contract",
    "System.Windows.Forms", "WindowsFormsIntegration", "ReachFramework", "System.Printing", "System.Management", "UIAutomationProvider", "UIAutomationTypes"];
var shipped = Directory.GetFiles(host, "*.dll").Select(f => Library.Open(File.ReadAllBytes(f))).OfType<Library>().ToList();
var own = shipped.Where(l => ours.Contains(l.Name)).ToList();
shipped = [.. shipped.Except(own)];
// The port is the code of Microsoft, and System.Management comes from there as it is: there is no need to look whether they only pretend.
Bodies bodies;
try { bodies = new([.. own.Where(l => l.Name.StartsWith("Knx.") || l.Name is "System.Windows.Forms" or "WindowsFormsIntegration" or "System.AddIn"), .. shipped.Where(l => l.Name.StartsWith("SixSeven"))]); }
catch (ForeignCodeException e)
{
    Console.Error.WriteLine($"{Path.GetFullPath(host)}: {e.Message}");
    return 2;
}
var report = new Report();
report.CountSdk(own.Where(l => l.Name.StartsWith("Knx.Ets")), bodies);
// What stands in for assemblies of .NET Framework: an app gets these, and not those of .NET.
var standIns = Directory.Exists(Path.Combine(host, "compat")) ? Directory.GetFiles(Path.Combine(host, "compat"), "*.dll").Select(f => Library.Open(File.ReadAllBytes(f))).OfType<Library>().ToList() : [];
var runtime = Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll").Select(f => Library.Open(File.ReadAllBytes(f))).OfType<Library>().ToList();

string[] others = ["WPFToolkit", "Xceed", "Newtonsoft", "Microsoft.", "System.", "SQLite", "NLog", "NSwag", "Pdf", "DocumentFormat", "ClosedXML", "LiveCharts",
    "GongSolutions", "Guifreaks", "EASendMail", "Ionic", "DotNetZip", "RestSharp", "NHunspell", "ThoughtWorks", "AvalonWizard", "CommandLineParser", "netstandard"];
var needs = new Dictionary<string, (HashSet<string> Apps, SortedSet<string> Libraries)>();
var used = new Dictionary<string, HashSet<string>>();
var missingLibraries = new Dictionary<string, HashSet<string>>();
foreach (var path in paths)
{
    var app = Path.GetFileNameWithoutExtension(path);
    var parts = new List<Library>();
    var native = new List<string>();
    using (var zip = ZipFile.OpenRead(path))
        foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            if (e.Name.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase)) continue;
            using var m = new MemoryStream();
            using (var s = e.Open()) s.CopyTo(m);
            if (Library.Open(m.ToArray()) is { } l) parts.Add(l); else native.Add(e.Name);
        }
    // A copy of something that is in .NET, or that we have, does not get loaded.
    parts.RemoveAll(p => own.Concat(shipped).Concat(standIns).Concat(runtime).Any(l => l.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)));
    var world = new World();
    world.Add(own);
    world.Add(standIns);
    world.Add(shipped);
    world.Add(runtime);
    world.Add(parts);
    var full = new Report.App { Name = app };
    full.Native.AddRange(native);
    if (find != null)
        foreach (var part in parts)
            foreach (var h in part.Reader.MemberReferences)
                if (part.Reader.GetMemberReference(h) is { Parent.Kind: HandleKind.TypeReference } m && Names.Of(part.Reader, (TypeReferenceHandle)m.Parent).Name + "." + part.Reader.GetString(m.Name) is var n && find.IsMatch(n))
                    Console.WriteLine($"{app}: {part.Name}: {n}{(m.GetKind() == MemberReferenceKind.Method ? " " + Signatures.Of(m.DecodeMethodSignature(Signatures.Writer, null)) : "")}");
    if (json != null || markdown != null) { Everything(full, parts, world); report.Apps.Add(full); }

    int types = 0, members = 0;
    var gaps = new SortedDictionary<string, (string How, SortedSet<string> Libraries)>(StringComparer.Ordinal);
    var lacks = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
    var sdk = new SortedSet<string>();
    foreach (var part in parts)
    {
        if (mainOnly && others.Any(o => part.Name.StartsWith(o))) continue;
        void Gap(string what, string how)
        {
            if (!gaps.TryGetValue(what, out var g)) gaps[what] = g = (how, []);
            g.Libraries.Add(part.Name);
        }

        if (!referencesOnly)
            foreach (var (what, how) in Markup.Missing(part)) Gap(what, how);

        var r = part.Reader;
        foreach (var h in r.AssemblyReferences)
        {
            var a = r.GetAssemblyReference(h);
            var n = r.GetString(a.Name);
            if (n.StartsWith("Knx.Ets")) sdk.Add($"{n} {a.Version}");
            if (world.Find(n) == null) lacks.Add(n);
        }

        bool Counts(string? assembly) => assembly != null && world.Find(assembly) is { } l && (own.Contains(l) || all && runtime.Contains(l));
        foreach (var h in r.TypeReferences)
        {
            var (name, assembly) = Names.Of(r, h);
            if (assembly == Names.InvalidScope) Gap("metadata: invalid type reference scope", "partial scan");
            if (!Counts(assembly)) continue;
            types++;
            if (world.FindType(assembly!, name) == null) Gap($"{assembly}: {name}", "type");
        }

        foreach (var h in r.MemberReferences)
        {
            var m = r.GetMemberReference(h);
            var parent = m.Parent.Kind == HandleKind.TypeSpecification ? World.GenericOf(part, (TypeSpecificationHandle)m.Parent) : m.Parent;
            if (parent.IsNil || parent.Kind != HandleKind.TypeReference) continue;
            var (type, assembly) = Names.Of(r, (TypeReferenceHandle)parent);
            if (!Counts(assembly)) continue;
            members++;
            var name = r.GetString(m.Name);
            if (sdkUse && assembly!.StartsWith("Knx.Ets"))
            {
                var key = type["Knx.Ets.".Length..] + "." + name;
                if (!used.TryGetValue(key, out var by)) used[key] = by = [];
                by.Add(app);
            }
            var field = m.GetKind() == MemberReferenceKind.Field;
            var signature = field ? m.DecodeFieldSignature(Signatures.Writer, null) : Signatures.Of(m.DecodeMethodSignature(Signatures.Writer, null));
            if (world.FindType(assembly!, type) is not { } t)
            {
                Gap($"{assembly}: {type}.{name} {signature}", "member of a missing type");
                continue;
            }
            var (fit, found, _) = world.FindMember(t.Library, t.Type, name, signature, field);
            if (fit == World.Fit.Exact) continue;
            Gap($"{assembly}: {type}.{name} {signature}", fit switch { World.Fit.Hidden => "not public", World.Fit.OtherSignature => "here it is " + found, _ => "member" });
        }
    }

    var ok = gaps.Count == 0 && lacks.Count == 0;
    Console.WriteLine($"{(ok ? "ok  " : "    ")}{app}: {types} types and {members} members used, {gaps.Count} missing"
        + (lacks.Count > 0 ? $"; libraries missing: {string.Join(", ", lacks)}" : "") + (native.Count > 0 ? $"; not .NET: {string.Join(", ", native)}" : ""));
    if (verbose) Console.WriteLine($"      SDK: {string.Join(", ", sdk)}");
    if (verbose) foreach (var (what, g) in gaps) Console.WriteLine($"      {what}   [{g.How}] for {string.Join(", ", g.Libraries)}");
    foreach (var (what, g) in gaps)
    {
        var key = $"{what}   [{g.How}]";
        if (!needs.TryGetValue(key, out var n)) needs[key] = n = ([], []);
        n.Apps.Add(app);
        n.Libraries.UnionWith(g.Libraries);
    }
    foreach (var l in lacks)
    {
        if (!missingLibraries.TryGetValue(l, out var s)) missingLibraries[l] = s = [];
        s.Add(app);
    }
    foreach (var p in parts) p.Dispose();
}

if (sdkUse)
{
    Console.WriteLine();
    foreach (var (what, by) in used.OrderByDescending(x => x.Value.Count).ThenBy(x => x.Key, StringComparer.Ordinal)) Console.WriteLine($"{by.Count,3}  {what}" + (by.Count < 4 ? "   for " + string.Join(", ", by) : ""));
}

if (byMember)
{
    Console.WriteLine();
    foreach (var (l, apps) in missingLibraries.OrderByDescending(x => x.Value.Count)) Console.WriteLine($"{apps.Count,3}  library {l}");
    foreach (var (what, n) in needs.OrderByDescending(x => x.Value.Apps.Count).ThenBy(x => x.Key, StringComparer.Ordinal)) Console.WriteLine($"{n.Apps.Count,3}  {what} for {string.Join(", ", n.Libraries)}");
}
if (json != null) report.Write(json);
if (markdown != null) Summary.Write(report, markdown);
return needs.Count == 0 && missingLibraries.Count == 0 ? 0 : 1;

// All names that the app and its libraries use from our assemblies, and those of .NET and of packages that are missing.
void Everything(Report.App app, List<Library> parts, World world)
{
    var seen = new Dictionary<(string, string, string), (string State, bool Own, SortedSet<string> Parts)>();
    foreach (var part in parts)
    {
        var isOwn = !others.Any(o => part.Name.StartsWith(o));
        app.Parts.Add(new(part.Name, part.Version.ToString(), Report.FrameworkOf(part), isOwn));
        foreach (var (l, f) in Report.ImportsOf(part).Distinct()) app.Imports.Add(new(l, f, isOwn, part.Name));
        void Use(string assembly, string type, string member, string state)
        {
            // What the parts of an app miss in each other is none of our business.
            if (state.StartsWith("No") && parts.Contains(world.Find(assembly)!)) return;
            var key = (assembly, type, member);
            var old = seen.GetValueOrDefault(key);
            (old.Parts ??= []).Add(part.Name);
            seen[key] = (state, old.Own || isOwn, old.Parts);
        }

        var r = part.Reader;
        foreach (var h in r.TypeReferences)
        {
            var (name, assembly) = Names.Of(r, h);
            if (assembly == null) continue;
            if (world.Find(assembly) is not { } l) Use(assembly, name, "", "NoLibrary");
            else if (world.FindType(assembly, name) == null) Use(assembly, name, "", "NoType");
            else if (own.Contains(l)) Use(assembly, name, "", "Type");
        }
        foreach (var h in r.MemberReferences)
        {
            var m = r.GetMemberReference(h);
            var parent = m.Parent.Kind == HandleKind.TypeSpecification ? World.GenericOf(part, (TypeSpecificationHandle)m.Parent) : m.Parent;
            if (parent.IsNil || parent.Kind != HandleKind.TypeReference) continue;
            var (type, assembly) = Names.Of(r, (TypeReferenceHandle)parent);
            if (assembly == null) continue;
            var name = r.GetString(m.Name);
            var field = m.GetKind() == MemberReferenceKind.Field;
            var signature = field ? m.DecodeFieldSignature(Signatures.Writer, null) : Signatures.Of(m.DecodeMethodSignature(Signatures.Writer, null));
            if (Report.ChangeOf(type, name, signature) is { } change) Use("changed", change, type[(type.LastIndexOf('.') + 1)..] + "." + name, "Changed");
            if (world.Find(assembly) == null) { Use(assembly, type, name, "NoLibrary"); continue; }
            if (world.FindType(assembly, type) is not { } t) { Use(assembly, type, name, "NoType"); continue; }
            var (fit, _, where) = world.FindMember(t.Library, t.Type, name, signature, field);
            if (fit != World.Fit.Exact) Use(assembly, type, name + " " + signature, "NoMember");
            else if (own.Contains(t.Library))
                Use(assembly, where!, name, (t.Library.Reader.GetTypeDefinition(t.Type).Attributes & System.Reflection.TypeAttributes.Interface) != 0 ? "Interface" : bodies.Of(where!, name, signature).ToString());
        }
        if (referencesOnly) continue;
        var (missing, used) = Markup.Names(part);
        foreach (var (what, _) in missing) Use("markup", what["markup: ".Length..], "", "NoMember");
        foreach (var (type, member) in used) Use("markup", type, member ?? "", member == null ? "Type" : bodies.OfMarkup(type, member).ToString());
    }
    foreach (var ((assembly, type, member), (state, isOwn, by)) in seen)
    {
        app.Counts[state] = app.Counts.GetValueOrDefault(state) + 1;
        if (state is not ("Code" or "Type" or "Interface") || assembly.StartsWith("Knx.Ets") || assembly == "markup" && state == "Type") app.Uses.Add(new(assembly, type, member, state, isOwn, string.Join(", ", by), world.HomeOf(assembly, type)));
    }
}
