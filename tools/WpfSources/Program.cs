using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Makes the list of the files that one assembly of WPF is compiled from. The sources of Microsoft stay as they were
// cloned. What has to be different here is done on the way to the compiler:
//   * the small changes that are written down in the folder with the edits,
//   * every call into a library of Windows, which goes to a method of ours with the same name.
// What we have no method for throws where it is called, and says which function was missed.

var options = new Dictionary<string, string>();
for (var i = 0; i + 1 < args.Length; i += 2) options[args[i].TrimStart('-')] = args[i + 1].Trim('"');
string Option(string name) => options.GetValueOrDefault(name) ?? "";

var root = Path.GetFullPath(Option("root"));
Dictionary<string, string>? names = null;
var project = Named(Path.Combine(root, Option("project").Replace('\\', '/')));
var home = Path.GetDirectoryName(project)!;
var into = Path.GetFullPath(Option("out"));
var edits = Path.GetFullPath(Option("edits"));
var defines = Option("defines").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var name = Option("name");
Directory.CreateDirectory(into);

var dropped = File.Exists(Path.Combine(edits, "drop.txt"))
    ? File.ReadAllLines(Path.Combine(edits, "drop.txt")).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
var known = Ours(Option("natives").Split(';', StringSplitOptions.RemoveEmptyEntries));
var missing = new SortedSet<string>();
var failed = false;

var list = new List<string>();
foreach (var file in Option("list") == "none" ? [] : Sources(project).Distinct(StringComparer.OrdinalIgnoreCase))
{
    var path = Path.GetRelativePath(root, file).Replace('\\', '/');
    if (dropped.Contains(path) || dropped.Contains(name + ":" + path)) continue;
    if (!File.Exists(file)) continue; // The list names a few that are gone.
    var text = File.ReadAllText(file).Replace("\r\n", "\n");
    var now = AsOnWindows(Natives(Edited(text, path), path));
    if (ReferenceEquals(now, text) || now == text) { list.Add(file); continue; }
    list.Add(Put(path, now));
}
if (Resources() is { } made) list.Add(made);
Pack();
Keep(Path.Combine(into, "sources.txt"), string.Join('\n', list) + "\n");
Keep(Path.Combine(into, "missing.txt"), string.Join('\n', missing) + "\n");
return failed ? 1 : 0;

void Say(string line) => Console.WriteLine(line);

// What .NET answers in another way on other systems. Only Windows has apartments of threads: our class tells what there is elsewhere.
// Texts keep the line ends that the apps know.
string AsOnWindows(string text)
{
    if (text.Contains("ApartmentState("))
        text = Regex.Replace(Regex.Replace(text, @"([\w.]+)\.GetApartmentState\(\)", "global::Portable.Apartment.Of($1)"), @"(\w+)\.SetApartmentState\(", "global::Portable.Apartment.Set($1, ");
    return text.Contains("Environment.NewLine") ? Regex.Replace(text, @"(?<![\w.])Environment\.NewLine\b", "\"\\r\\n\"") : text;
}

void Keep(string path, string text)
{
    // What is the same stays as old as it is, and the compiler has nothing to do.
    if (File.Exists(path) && File.ReadAllText(path) == text) return;
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, text);
}

// Microsoft builds on Windows only, and the project files write "MS/Internal" for a folder that is "MS/internal". Elsewhere these are two.
string Named(string path)
{
    path = Path.GetFullPath(path);
    if (OperatingSystem.IsWindows() || Path.Exists(path)) return path;
    names ??= new[] { root, Path.GetFullPath(Option("edits")) }.SelectMany(static d => Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories)).DistinctBy(static f => f, StringComparer.OrdinalIgnoreCase).ToDictionary(static f => f, StringComparer.OrdinalIgnoreCase);
    return names.GetValueOrDefault(path) ?? path;
}

string Put(string path, string text)
{
    var to = Path.Combine(into, path);
    Keep(to, text);
    return to;
}

// --- the list in the project file of Microsoft

IEnumerable<string> Sources(string csproj)
{
    var doc = XDocument.Load(csproj);
    var all = new List<string>();
    var standard = !doc.Descendants().Any(e => e.Name.LocalName is "EnableDefaultCompileItems" or "EnableDefaultItems" && e.Value.Trim() == "false");
    if (standard)
        all.AddRange(Directory.EnumerateFiles(home, "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetRelativePath(home, f).Replace('\\', '/').Split('/')[0] is not ("ref" or "obj" or "bin" or "tests")));
    foreach (var e in doc.Descendants().Where(e => e.Name.LocalName == "Compile"))
    {
        if (e.Attribute("Include") is { } add) foreach (var p in add.Value.Split(';')) all.AddRange(Expand(p));
        if (e.Attribute("Remove") is { } take) foreach (var p in take.Value.Split(';')) { var gone = Expand(p).ToHashSet(StringComparer.OrdinalIgnoreCase); all.RemoveAll(gone.Contains); }
    }
    return all;
}

IEnumerable<string> Expand(string pattern)
{
    pattern = pattern.Trim().Replace("$(WpfCommonDir)", root + "/Common/").Replace("$(WpfSharedDir)", root + "/Shared/").Replace("$(WpfSourceDir)", root + "/")
        .Replace("$(MSBuildThisFileDirectory)", home + "/").Replace("$(WpfGraphicsDir)", root + "/WpfGfx/").Replace('\\', '/');
    pattern = Regex.Replace(pattern, "(?<!^)/{2,}", "/");
    if (pattern.Contains("$(") || pattern.Length == 0) { if (pattern.Length > 0) Say($"warning WS002: {pattern} is not understood"); return []; }
    var full = Path.IsPathRooted(pattern) ? pattern : home + "/" + pattern;
    if (!full.Contains('*')) return [Named(full)];
    var dir = full[..full.IndexOf('*')];
    dir = dir[..dir.LastIndexOf('/')];
    var rest = full[dir.Length..];
    dir = Named(dir);
    if (!Directory.Exists(dir)) return [];
    var rule = new Regex("^" + Regex.Escape(Path.GetFullPath(dir).Replace('\\', '/') + rest).Replace(@"\*\*/", "(.*/)?").Replace(@"\*", "[^/]*") + "$", RegexOptions.IgnoreCase);
    return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => rule.IsMatch(Path.GetFullPath(f).Replace('\\', '/'))).Select(Path.GetFullPath).Order();
}

// --- our changes: blocks of what is there and what it becomes

string Edited(string text, string path)
{
    foreach (var own in new[] { "", name + "/" })
    {
        var file = Named(Path.Combine(edits, own + path + ".edit"));
        if (!File.Exists(file)) continue;
        var all = File.ReadAllText(file).Replace("\r\n", "\n");
        foreach (Match m in Regex.Matches(all, @"^<{7}[^\n]*\n(.*?)^={7}\n(.*?)^>{7}[^\n]*$", RegexOptions.Singleline | RegexOptions.Multiline))
        {
            var (old, now) = (m.Groups[1].Value, m.Groups[2].Value);
            var at = text.IndexOf(old, StringComparison.Ordinal);
            var line = all.AsSpan(0, m.Index).Count('\n') + 1;
            if (at < 0) { Say($"{file}({line}): error WS010: what is to be changed is not in {path}"); failed = true; continue; }
            if (text.IndexOf(old, at + 1, StringComparison.Ordinal) >= 0) { Say($"{file}({line}): error WS011: what is to be changed is in {path} more than once"); failed = true; continue; }
            text = text[..at] + now + text[(at + old.Length)..];
        }
    }
    return text;
}

// --- the calls into Windows

Dictionary<(string, int), string> Ours(string[] files)
{
    // By library, name and number of parameters. What comes first in the list of folders wins.
    var found = new Dictionary<(string, int), string>();
    foreach (var f in files.SelectMany(f => Directory.Exists(f) ? Directory.EnumerateFiles(f, "*.cs", SearchOption.AllDirectories) : File.Exists(f) ? [f] : []))
        foreach (var m in CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            if (m.Parent is ClassDeclarationSyntax c && m.Modifiers.Any(SyntaxKind.StaticKeyword) && !m.Modifiers.Any(SyntaxKind.PrivateKeyword))
                found.TryAdd(((c.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString().EndsWith(".Standard") == true ? "Standard/" : "") + c.Identifier.Text + "." + m.Identifier.Text, m.ParameterList.Parameters.Count), (c.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name + "." + c.Identifier.Text + "." + m.Identifier.Text).TrimStart('.'));
    return found;
}

string Natives(string text, string path)
{
    if (!text.Contains("extern") && !text.Contains("LibraryImport")) return text;
    var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: defines));
    var changes = new List<(int From, int To, string Text)>();
    foreach (var m in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
    {
        var import = m.AttributeLists.SelectMany(l => l.Attributes).FirstOrDefault(a => a.Name.ToString().Split('.')[^1] is "DllImport" or "DllImportAttribute" or "LibraryImport");
        if (import?.ArgumentList == null) continue;
        var dll = Library(import.ArgumentList.Arguments[0].Expression.ToString());
        var entry = import.ArgumentList.Arguments.FirstOrDefault(a => a.NameEquals?.Name.Identifier.Text == "EntryPoint")?.Expression is LiteralExpressionSyntax s ? s.Token.ValueText : m.Identifier.Text;
        if (entry.StartsWith('#')) entry = m.Identifier.Text;
        // The attribute goes: what is left is a method as any other.
        foreach (var l in m.AttributeLists)
        {
            if (!l.Attributes.Contains(import)) continue;
            if (l.Attributes.Count == 1) changes.Add((l.SpanStart, l.Span.End, ""));
            else { var i = l.Attributes.IndexOf(import); changes.Add(i + 1 < l.Attributes.Count ? (import.SpanStart, l.Attributes[i + 1].SpanStart, "") : (l.Attributes[i - 1].Span.End, import.Span.End, "")); }
        }
        foreach (var l in m.AttributeLists.Where(l => l.Target?.Identifier.Text == "return")) changes.Add((l.SpanStart, l.Span.End, ""));
        foreach (var word in m.Modifiers.Where(t => t.IsKind(SyntaxKind.ExternKeyword) || t.IsKind(SyntaxKind.PartialKeyword))) changes.Add((word.SpanStart, word.FullSpan.End, ""));
        foreach (var p in m.ParameterList.Parameters) foreach (var l in p.AttributeLists.Where(l => !l.ToString().Contains("Optional"))) changes.Add((l.SpanStart, l.Span.End, ""));
        var full = dll + "." + entry;
        var given = m.ParameterList.Parameters;
        string call;
        // The windows' chrome has a set of types of its own, and so has the namespace with the functions for them.
        if (known.TryGetValue(((path.Contains("/Standard/") ? "Standard/" : "") + full, given.Count), out var method))
            call = $"global::{method}({string.Join(", ", given.Select(p => (p.Modifiers.FirstOrDefault(t => t.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword or SyntaxKind.InKeyword) is { RawKind: not 0 } k ? k.Text + " " : "") + p.Identifier.Text))})";
        else
        {
            missing.Add($"{full}\t{m.ReturnType} ({string.Join(", ", given.Select(p => string.Join(' ', p.Modifiers.Select(t => t.Text).Append(p.Type!.ToString()).Append(p.Identifier.Text))))})\t{path}");
            call = $"throw global::Portable.Missing.Call(\"{dll}\", \"{entry}\")";
        }
        // Callers ask for the last error afterwards, and there must not be one that something else has left.
        if (!call.StartsWith("throw") && m.ReturnType.ToString() != "void" && m.ReturnType is not PointerTypeSyntax && import.ArgumentList.Arguments.Any(a => a.NameEquals?.Name.Identifier.Text == "SetLastError" && a.Expression.ToString() == "true"))
            call = $"global::Portable.Missing.NoError({call})";
        changes.Add((m.SemicolonToken.SpanStart, m.SemicolonToken.Span.End, " => " + call + ";"));
    }
    if (changes.Count == 0) return text;
    var b = new StringBuilder(text);
    foreach (var (from, to, with) in changes.OrderByDescending(c => c.From)) b.Remove(from, to - from).Insert(from, with);
    return b.ToString();
}

static string Library(string expression)
{
    var n = expression.Trim('"', '@').Split('\\')[^1];
    n = n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".drv", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n.Split('.')[^1];
    n = Regex.Replace(n, "[^A-Za-z0-9]", "");
    return n.ToLowerInvariant() switch
    {
        "user32" => "User32", "kernel32" => "Kernel32", "gdi32" => "Gdi32", "milcore" => "MilCore", "wpfgfx" => "MilCore", "windowscodecs" => "WindowsCodecs", "windowscodecsext" => "WindowsCodecs",
        "presentationnative" or "presentationnativedll" => "PresentationNative", "shell32" => "Shell32", "ole32" => "Ole32", "uxtheme" => "UxTheme", "dwmapi" => "DwmApi", "advapi32" => "Advapi32",
        var x => char.ToUpperInvariant(x[0]) + x[1..],
    };
}

// --- the files that lie in the assembly, under the names by which WPF looks for them

void Pack()
{
    var to = Path.Combine(into, name + ".g.resources");
    var files = XDocument.Load(project).Descendants().Where(e => e.Name.LocalName == "Resource" && e.Attribute("Include") != null)
        .SelectMany(e => e.Attribute("Include")!.Value.Split(';').SelectMany(Expand).Select(f => (File: f, Link: e.Elements().FirstOrDefault(x => x.Name.LocalName == "Link")?.Value ?? e.Attribute("Link")?.Value)))
        .Where(f => File.Exists(f.File)).Select(f => (f.File, Key: (f.Link ?? Path.GetRelativePath(home, f.File)).Replace('\\', '/').ToLowerInvariant())).DistinctBy(f => f.Key).OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
    if (Option("packed").Length > 0 && Directory.Exists(Option("packed")))
        files.AddRange(Directory.EnumerateFiles(Option("packed"), "*", SearchOption.AllDirectories).Select(f => (f, Path.GetRelativePath(Option("packed"), f).Replace('\\', '/').ToLowerInvariant())));
    // With markup in the assembly, the tasks of the SDK write this file, and the pictures with it.
    if (files.Count == 0 || Option("packed") == "none") { File.Delete(to); return; }
    if (File.Exists(to) && files.All(f => File.GetLastWriteTimeUtc(f.File) < File.GetLastWriteTimeUtc(to)) && File.GetLastWriteTimeUtc(project) < File.GetLastWriteTimeUtc(to)) return;
    using var writer = new System.Resources.ResourceWriter(to);
    foreach (var (file, key) in files) writer.AddResource(key, new MemoryStream(File.ReadAllBytes(file)), closeAfterWrite: true);
}

// --- the texts of the messages

string? Resources()
{
    if (Option("resx").Length == 0) return null;
    var resx = Path.Combine(home, Option("resx"));
    var dot = Option("sr").LastIndexOf('.');
    var (space, type) = (Option("sr")[..dot], Option("sr")[(dot + 1)..]);
    var b = new StringBuilder($"#nullable disable\nnamespace {space}\n{{\n    internal static partial class {type}\n    {{\n        private static global::System.Resources.ResourceManager s_resourceManager;\n"
        + $"        internal static global::System.Resources.ResourceManager ResourceManager => s_resourceManager ??= new(\"{Option("manifest")}\", typeof({type}).Assembly);\n");
    foreach (var d in XDocument.Load(resx).Root!.Elements("data"))
    {
        var key = d.Attribute("name")!.Value;
        if (Regex.IsMatch(key, @"^[A-Za-z_]\w*$")) b.Append($"        internal static string @{key} => GetResourceString(\"{key}\");\n");
    }
    return Put("SR.Strings.cs", b.Append("    }\n}\n").ToString());
}
