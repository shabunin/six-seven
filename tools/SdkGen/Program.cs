using SixSeven.SdkGen;

// SdkGen extract <html folder of the unpacked CHM> <api.json>
// SdkGen generate <api.json> <src/Sdk>
switch (args)
{
    case ["extract", var html, var json]:
        var api = ChmExtractor.Extract(html);
        api.Save(json);
        Console.WriteLine($"{api.Types.Count} types, {api.Types.Sum(t => t.Members.Count)} members, {api.Types.Sum(t => t.EnumValues.Count)} enum values -> {json}");
        return 0;

    case ["generate", var json, var sdk]:
        var problems = 0;
        foreach (var r in SourceGenerator.Generate(ApiModel.Load(json), sdk))
        {
            Console.WriteLine($"{r.Assembly}: {r.Types} types, {r.Members} members, {r.Implemented} of them written by hand");
            foreach (var p in r.Problems) { Console.Error.WriteLine("  " + p); problems++; }
        }
        return problems == 0 ? 0 : 1;

    default:
        Console.Error.WriteLine("usage: SdkGen extract <html folder> <api.json> | SdkGen generate <api.json> <sdk folder>");
        return 2;
}
