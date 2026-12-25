using System.Reflection;
using System.Reflection.Emit;
using SixSeven.AppCheck;

namespace SixSeven.Sdk.Tests;

/// <summary>tools/AppCheck looks into the code of our own assemblies. It must not do that with those of others, whatever they are called.</summary>
public class ForeignCodeTests
{
    private static List<Library> In(string folder, string names = "") => [.. Directory.GetFiles(folder, names + "*.dll").Select(f => Library.Open(File.ReadAllBytes(f))).OfType<Library>()];

    [Fact]
    public void What_was_built_here_can_be_told_by_its_metadata()
    {
        var (here, runtime) = (AppContext.BaseDirectory, Path.GetDirectoryName(typeof(object).Assembly.Location)!);
        // A program that brings its runtime along has it in the same folder as our libraries.
        var isBeside = File.Exists(Path.Combine(runtime, "Knx.Ets.Sdk.dll"));
        Library[] ours = [.. In(here, "Knx."), .. In(here, "SixSeven.")], others = [.. In(here, "xunit"), .. In(runtime, isBeside ? "System.Private." : "")];
        Assert.Contains(ours, l => l.Name == "Knx.Ets.Sdk");
        Assert.All(ours, l => Assert.True(l.IsOurs, l.Name));
        Assert.Contains(others, l => l.Name == "System.Private.Xml.Linq");
        Assert.All(others, l => Assert.False(l.IsOurs, l.Name));
    }

    /// <summary>A folder of ETS has assemblies with the same names as ours. This one is made here in its place.</summary>
    [Theory, InlineData(null), InlineData("Copyright of somebody else")]
    public void The_code_of_others_is_not_read_under_the_name_of_ours(string? copyright)
    {
        var made = new PersistedAssemblyBuilder(new("Knx.Ets.Sdk") { Version = new(6, 3, 0, 0) }, typeof(object).Assembly);
        if (copyright != null) made.SetCustomAttribute(new(typeof(AssemblyCopyrightAttribute).GetConstructor([typeof(string)])!, [copyright]));
        var type = made.DefineDynamicModule("Knx.Ets.Sdk").DefineType("Knx.Ets.Sdk.Secret", TypeAttributes.Public);
        type.DefineMethod("Do", MethodAttributes.Public, typeof(void), []).GetILGenerator().Emit(OpCodes.Ret);
        type.CreateType();
        using var bytes = new MemoryStream();
        made.Save(bytes);

        var (ours, other) = (In(AppContext.BaseDirectory, "Knx.").Single(l => l.Name == "Knx.Ets.Sdk"), Library.Open(bytes.ToArray())!);
        Assert.Equal((ours.Name, ours.Version), (other.Name, other.Version));
        Assert.Equal("The code of Knx.Ets.Sdk is not read, for it was not built from this repository. Only a folder with a build of the program can be the host.",
            Assert.Throws<ForeignCodeException>(() => new Bodies([ours, other])).Message);
        // The names of its types and members may be read, and one of ours has all.
        Assert.True(other.TryType("Knx.Ets.Sdk.Secret", out var secret));
        var method = other.Reader.GetMethodDefinition(other.Reader.GetTypeDefinition(secret).GetMethods().First());
        Assert.Equal("Do", other.Reader.GetString(method.Name));
        Assert.Throws<ForeignCodeException>(() => other.Body(method.RelativeVirtualAddress));
        Assert.Equal(State.Code, new Bodies([ours]).Of("Knx.Ets.Sdk.Root", "Undo", null));
    }
}
