#nullable enable
extern alias real;

using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Microsoft.CSharp;

/// <summary>Compiles C# while an app runs. .NET only writes code here and does not compile it: the compiler itself does.</summary>
public class CSharpCodeProvider : real::Microsoft.CSharp.CSharpCodeProvider
{
    public CSharpCodeProvider() { }
    public CSharpCodeProvider(IDictionary<string, string> providerOptions) : base(providerOptions) { }

    public override CompilerResults CompileAssemblyFromFile(CompilerParameters options, params string[] fileNames) =>
        Compile(options, [.. fileNames.Select(f => (File.ReadAllText(f), f))]);

    public override CompilerResults CompileAssemblyFromSource(CompilerParameters options, params string[] sources) => Compile(options, [.. sources.Select(s => (s, ""))]);

    private static CompilerResults Compile(CompilerParameters options, (string Text, string File)[] sources)
    {
        var asking = Asking();
        var name = options.OutputAssembly is { Length: > 0 } o ? Path.GetFileNameWithoutExtension(o) : "made-" + Guid.NewGuid().ToString("N")[..8];
        var kind = options.GenerateExecutable ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary;
        var made = CSharpCompilation.Create(name, sources.Select(s => CSharpSyntaxTree.ParseText(s.Text, path: s.File)), References(options, asking),
            new CSharpCompilationOptions(kind, mainTypeName: string.IsNullOrEmpty(options.MainClass) ? null : options.MainClass, optimizationLevel: options.IncludeDebugInformation ? OptimizationLevel.Debug : OptimizationLevel.Release));
        using var to = new MemoryStream();
        var emitted = made.Emit(to);
        var results = new CompilerResults(options.TempFiles) { NativeCompilerReturnValue = emitted.Success ? 0 : 1 };
        foreach (var d in emitted.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning))
        {
            var at = d.Location.GetLineSpan();
            results.Errors.Add(new CompilerError(at.Path ?? "", at.StartLinePosition.Line + 1, at.StartLinePosition.Character + 1, d.Id, d.GetMessage()) { IsWarning = d.Severity == DiagnosticSeverity.Warning });
            results.Output.Add(d.ToString());
        }
        if (!emitted.Success) return results;
        if (!options.GenerateInMemory)
        {
            results.PathToAssembly = options.OutputAssembly is { Length: > 0 } wanted ? wanted : Path.Combine(Path.GetTempPath(), name + (options.GenerateExecutable ? ".exe" : ".dll"));
            File.WriteAllBytes(results.PathToAssembly, to.ToArray());
        }
        to.Position = 0;
        // It belongs to the app: it may use what that has brought along.
        results.CompiledAssembly = asking.LoadFromStream(to);
        return results;
    }

    private static IEnumerable<MetadataReference> References(CompilerParameters options, AssemblyLoadContext asking)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator)) if (f.Length > 0) all.TryAdd(Path.GetFileName(f), f);
        foreach (var r in options.ReferencedAssemblies.Cast<string>())
        {
            // "System.dll" and the like are there already; others are said by their path, or lie beside the app.
            if (all.ContainsKey(Path.GetFileName(r))) continue;
            if ((File.Exists(r) ? Path.GetFullPath(r) : asking.Assemblies.FirstOrDefault(a => string.Equals(Path.GetFileName(a.Location), Path.GetFileName(r), StringComparison.OrdinalIgnoreCase))?.Location) is { Length: > 0 } f) all[Path.GetFileName(r)] = f;
        }
        foreach (var f in all.Values)
        {
            MetadataReference? m = null;
            try { m = MetadataReference.CreateFromFile(f); }
            catch (IOException) { }
            if (m != null) yield return m;
        }
    }

    /// <summary>Where the code that calls us was loaded.</summary>
    private static AssemblyLoadContext Asking()
    {
        var own = AssemblyLoadContext.GetLoadContext(typeof(CSharpCodeProvider).Assembly);
        foreach (var f in new StackTrace().GetFrames())
            if (f.GetMethod()?.DeclaringType?.Assembly is { } a && AssemblyLoadContext.GetLoadContext(a) is { } c && c != own && c != AssemblyLoadContext.Default) return c;
        return AssemblyLoadContext.Default;
    }
}
