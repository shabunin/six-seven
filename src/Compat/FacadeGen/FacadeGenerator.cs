using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Microsoft.CodeAnalysis;

namespace SixSeven.FacadeGen;

/// <summary>Writes what an assembly of ours passes on to .NET: all that the facade of .NET with the same name passes on, but for the types that are declared here.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class FacadeGenerator : IIncrementalGenerator
{
    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.ExpandNullable);

    private static readonly DiagnosticDescriptor Lost = new("NETFACADE1", "A type gets lost", "{0} is in a package that is not referred to: an app would not find it any more", "Facade", DiagnosticSeverity.Warning, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var real = context.AnalyzerConfigOptionsProvider.Select(static (o, _) => o.GlobalOptions.TryGetValue("build_property.FacadeOf", out var p) ? p : "");
        context.RegisterSourceOutput(context.CompilationProvider.Combine(real), static (c, x) => Write(c, x.Left, x.Right));
    }

    private static void Write(SourceProductionContext context, Compilation compilation, string file)
    {
        var files = file.Split(['|'], System.StringSplitOptions.RemoveEmptyEntries).Where(File.Exists).ToList();
        if (files.Count == 0) return;
        var forwards = new StringBuilder("#pragma warning disable\n");
        var rest = new StringBuilder("#pragma warning disable\nextern alias real;\n");
        foreach (var name in files.SelectMany(Passed).Distinct())
        {
            var all = compilation.GetTypesByMetadataName(name);
            var there = all.FirstOrDefault(t => !SymbolEqualityComparer.Default.Equals(t.ContainingAssembly, compilation.Assembly) && t.DeclaredAccessibility == Accessibility.Public);
            var own = all.FirstOrDefault(t => SymbolEqualityComparer.Default.Equals(t.ContainingAssembly, compilation.Assembly));
            // Tools of the compiler have some names of their own in there.
            if (there == null && (name.Contains(".AssemblyAttributesGoHere") || name.EndsWith(".SuppressMergeCheckAttribute"))) continue;
            // It is all ours.
            if (there == null && own != null) continue;
            if (there == null) { context.ReportDiagnostic(Diagnostic.Create(Lost, Location.None, name)); continue; }
            if (own == null) forwards.Append("[assembly: global::System.Runtime.CompilerServices.TypeForwardedTo(typeof(").Append((there.IsGenericType ? there.ConstructUnboundGenericType() : there).ToDisplayString(Full)).Append("))]\n");
            else if (own.IsStatic && there.IsStatic) Fill(rest, own, there);
        }
        context.AddSource("Forwards.g.cs", forwards.ToString());
        context.AddSource("Rest.g.cs", rest.ToString());
    }

    private static List<string> Passed(string file)
    {
        var names = new List<string>();
        using var pe = new PEReader(File.OpenRead(file));
        var r = pe.GetMetadataReader();
        foreach (var h in r.ExportedTypes)
        {
            var t = r.GetExportedType(h);
            if (t.Implementation.Kind != HandleKind.AssemblyReference) continue; // a type in another one comes along with that
            var ns = r.GetString(t.Namespace);
            names.Add((ns.Length > 0 ? ns + "." : "") + r.GetString(t.Name));
        }
        // A package has types itself.
        foreach (var h in r.TypeDefinitions)
        {
            var t = r.GetTypeDefinition(h);
            if ((t.Attributes & System.Reflection.TypeAttributes.VisibilityMask) != System.Reflection.TypeAttributes.Public) continue;
            var ns = r.GetString(t.Namespace);
            names.Add((ns.Length > 0 ? ns + "." : "") + r.GetString(t.Name));
        }
        return names;
    }

    /// <summary>The members of the real static class that ours does not have itself.</summary>
    private static void Fill(StringBuilder b, INamedTypeSymbol own, INamedTypeSymbol there)
    {
        var has = new HashSet<string>(own.GetMembers().Select(Signature));
        var real = "real::" + there.ToDisplayString(Full).Substring("global::".Length);
        b.Append($"namespace {own.ContainingNamespace.ToDisplayString()}\n{{\n    public static unsafe partial class {own.Name}\n    {{\n");
        foreach (var m in there.GetMembers().Where(m => m.DeclaredAccessibility == Accessibility.Public && !has.Contains(Signature(m))))
            switch (m)
            {
                case IFieldSymbol f:
                    b.Append($"        public static readonly {f.Type.ToDisplayString(Full)} {f.Name} = {real}.{f.Name};\n");
                    break;
                case IMethodSymbol { MethodKind: MethodKind.Ordinary } f:
                    var types = f.IsGenericMethod ? "<" + string.Join(", ", f.TypeParameters.Select(t => t.Name)) + ">" : "";
                    b.Append($"        public static {f.ReturnType.ToDisplayString(Full)} {f.Name}{types}({string.Join(", ", f.Parameters.Select(p => Kind(p.RefKind, false) + p.Type.ToDisplayString(Full) + " @" + p.Name))}){string.Concat(f.TypeParameters.Select(Limits))} => {real}.{f.Name}{types}({string.Join(", ", f.Parameters.Select(p => Kind(p.RefKind, true) + "@" + p.Name))});\n");
                    break;
            }
        b.Append("    }\n}\n");
    }

    private static string Signature(ISymbol m) => m is IMethodSymbol f ? $"{f.Name}`{f.Arity}({string.Join(",", f.Parameters.Select(p => p.RefKind == RefKind.None ? "" : "&") .Zip(f.Parameters, (r, p) => r + p.Type.ToDisplayString(Full)))})" : m.Name;

    private static string Kind(RefKind k, bool call) => k switch { RefKind.None => "", RefKind.Ref => "ref ", RefKind.Out => "out ", RefKind.In => "in ", _ => call ? "in " : "ref readonly " };

    private static string Limits(ITypeParameterSymbol t)
    {
        var all = new List<string>();
        if (t.HasUnmanagedTypeConstraint) all.Add("unmanaged");
        else if (t.HasValueTypeConstraint) all.Add("struct");
        else if (t.HasReferenceTypeConstraint) all.Add("class");
        all.AddRange(t.ConstraintTypes.Select(c => c.ToDisplayString(Full)));
        if (t.HasConstructorConstraint) all.Add("new()");
        return all.Count == 0 ? "" : $" where {t.Name} : {string.Join(", ", all)}";
    }
}
