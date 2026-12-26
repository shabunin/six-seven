using System.Xml.Linq;
using Knx.Ets.Sdk;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Scripting.Tests;

/// <summary>A small project with a script engine beside it.</summary>
internal sealed class Desk : IDisposable
{
    public Model Model { get; }
    public string Folder { get; } = Directory.CreateTempSubdirectory("scripts-").FullName;
    public ScriptLibrary Library { get; }
    public ScriptRunner Runner { get; }

    /// <summary>The sample, with more of the types that every real project has.</summary>
    /// <param name="program">Another program for its devices than that of the sample.</param>
    public static Model Open(string? program = null)
    {
        var file = KnxProject.Open(Sample.Zip(body: program));
        var types = file.Master.Descendants(file.Ns + "DatapointTypes").Single();
        void Add(int main, int sub, string name, string text, int bits, string format)
        {
            var type = types.Elements().FirstOrDefault(t => (string?)t.Attribute("Number") == $"{main}");
            if (type == null) types.Add(type = new(file.Ns + "DatapointType", new XAttribute("Id", $"DPT-{main}"), new XAttribute("Number", main), new XAttribute("Name", $"{main}.xxx"), new XAttribute("Text", name), new XAttribute("SizeInBit", bits), new XElement(file.Ns + "DatapointSubtypes")));
            type.Element(file.Ns + "DatapointSubtypes")!.Add(new XElement(file.Ns + "DatapointSubtype", new XAttribute("Id", $"DPST-{main}-{sub}"), new XAttribute("Number", sub), new XAttribute("Name", name), new XAttribute("Text", text),
                new XElement(file.Ns + "Format", XElement.Parse(format.Replace("/>", $" xmlns=\"{file.Ns}\" />")))));
        }
        Add(1, 7, "DPT_Step", "step", 1, "<Bit Id='F-7' Cleared='Decrease' Set='Increase' />");
        Add(1, 11, "DPT_State", "state", 1, "<Bit Id='F-11' Cleared='Inactive' Set='Active' />");
        Add(9, 1, "DPT_Value_Temp", "temperature (°C)", 16, "<Float Id='F-9' Width='16' Unit='°C' />");
        Add(16, 0, "DPT_String_ASCII", "Character String (ASCII)", 112, "<String Id='F-16' Width='112' Encoding='us-ascii' />");
        file.Master.Descendants(file.Ns + "FunctionTypes").Single().Add(new XElement(file.Ns + "FunctionType", new XAttribute("Id", "FT-2"), new XAttribute("Number", 2), new XAttribute("Text", "sun protection")));
        return new(file) { Language = new("en-US") };
    }

    /// <param name="program">Another program for the devices than that of the sample.</param>
    public Desk(string? program = null)
    {
        Model = Open(program);
        Library = new(Folder);
        Runner = new(Model.Project, Library);
    }

    public ScriptResult Run(string code, ScriptMode mode = ScriptMode.Apply, params (string Name, object? Value)[] parameters) =>
        Runner.Run(new(code) { Mode = mode, Parameters = parameters.ToDictionary(p => p.Name, p => p.Value) });

    /// <summary>The value of a script that has to go well.</summary>
    public string? Value(string code)
    {
        var r = Run(code);
        Assert.True(r.IsOk, $"{r.Error}\n{r.Error?.Excerpt}");
        return r.Value;
    }

    /// <summary>What a script that has to fail says.</summary>
    public string Error(string code)
    {
        var r = Run(code);
        Assert.False(r.IsOk, $"It went well: {r.Value}");
        return r.Error!.Message;
    }

    /// <summary>All of the project as text.</summary>
    public string Text => Model.File.Data.ToString() + Model.File.Information;

    public void Dispose()
    {
        Model.File.Dispose();
        Directory.Delete(Folder, true);
    }
}
