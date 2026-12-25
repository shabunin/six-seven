using System.Globalization;
using System.Text.RegularExpressions;
using SixSeven.Core;

namespace SixSeven.Host;

internal enum PanelVerb { Press, Double, Menu, Set, Open, Close, Drag, Key, Wait, WaitFor, WaitUntilGone, Ask, Select, Leave }

/// <summary>What is meant: something with a number or a name, and perhaps something in it. "31/Name" is the cell of a row.</summary>
internal sealed record PanelTarget(int Id, string Name, string Part)
{
    public override string ToString() => $"{(Id > 0 ? $"{Id}" : $"\"{Name}\"")}{(Part.Length > 0 ? $"/{Part}" : "")}";
}

/// <summary>One thing that an agent does in an app, as it writes it: "press 12", "set 13 = Office".</summary>
internal sealed partial record PanelAction(PanelVerb Verb, string Text)
{
    public PanelTarget Target { get; init; } = new(0, "", "");
    public PanelTarget To { get; init; } = new(0, "", "");
    /// <summary>What is set, asked, waited for or selected, or which key is pressed.</summary>
    public string Value { get; init; } = "";
    public TimeSpan Time { get; init; }

    private const string Forms = "press, double or menu 12 | set 13 = value | open or close 12 | drag 5 to 9 | key Enter | wait 10 | wait for \"text\" | wait until \"text\" is gone | ask what the user should do | select 1.1.20. "
        + "A name in quotes can stand for a number, and 31/Name is what stands in row 31 under Name";
    /// <summary>As long as somebody waits for something who has not said how long.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMinutes(2), MostPatience = TimeSpan.FromMinutes(30);

    /// <exception cref="ValueException">Nobody can tell what is meant.</exception>
    public static PanelAction Of(string text)
    {
        text = text.Trim();
        var (verb, rest) = text.IndexOf(' ', StringComparison.Ordinal) is > 0 and var i ? (text[..i].ToLowerInvariant(), text[(i + 1)..].Trim()) : (text.ToLowerInvariant(), "");
        ValueException Wrong(string why) => new($"\"{text}\" cannot be done: {why}. Possible is: {Forms}.");
        PanelTarget Target(string what) => TargetOf(what) ?? throw Wrong($"{(what.Length == 0 ? "it does not say what" : $"{what} is neither a number nor a name in quotes")}");
        switch (verb)
        {
            case "press" or "click": return new(PanelVerb.Press, text) { Target = Target(rest) };
            case "double": return new(PanelVerb.Double, text) { Target = Target(rest) };
            case "menu": return new(PanelVerb.Menu, text) { Target = Target(rest) };
            case "open": return new(PanelVerb.Open, text) { Target = Target(rest) };
            case "close": return new(PanelVerb.Close, text) { Target = Target(rest) };
            case "set":
                if (Setting().Match(rest) is not { Success: true } set)
                {
                    if (rest.IndexOf('=', StringComparison.Ordinal) is >= 0 and var to) Target(rest[..to].Trim());
                    throw Wrong("a \"=\" with the new value is missing");
                }
                var value = set.Groups["value"].Value;
                if (value is ['"', .., '"'] && value.Length > 1) value = value[1..^1];
                return new(PanelVerb.Set, text) { Target = Target(set.Groups["target"].Value.Trim()), Value = value.Replace("\\n", "\n", StringComparison.Ordinal) };
            case "drag":
                if (Dragging().Match(rest) is not { Success: true } drag) throw Wrong("it does not say where to");
                return new(PanelVerb.Drag, text) { Target = Target(drag.Groups["from"].Value.Trim()), To = Target(drag.Groups["to"].Value.Trim()) };
            case "key": return new(PanelVerb.Key, text) { Value = rest.Length > 0 ? rest : throw Wrong("it does not say which key") };
            case "ask": return new(PanelVerb.Ask, text) { Value = rest.Length > 0 ? rest : throw Wrong("it does not say what the user should do") };
            case "select": return new(PanelVerb.Select, text) { Value = rest };
            case "leave" when rest.Length == 0: return new(PanelVerb.Leave, text);
            case "wait":
                if (Waiting().Match(rest) is { Success: true } wait)
                    return new(wait.Groups["gone"].Success ? PanelVerb.WaitUntilGone : PanelVerb.WaitFor, text) { Value = wait.Groups["text"].Value, Time = Seconds(wait.Groups["time"].Value) ?? Patience };
                return new(PanelVerb.Wait, text) { Time = Seconds(rest) ?? throw Wrong("it does not say how many seconds, or for which text in quotes") };
            default: throw Wrong($"{verb} is nothing that can be done");
        }
        static TimeSpan? Seconds(string t) => double.TryParse(t.TrimEnd('s', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= 0 ? TimeSpan.FromSeconds(Math.Min(s, MostPatience.TotalSeconds)) : null;
    }

    private static PanelTarget? TargetOf(string text)
    {
        if (Targeting().Match(text) is not { Success: true } m) return null;
        var part = m.Groups["part"].Value.Trim();
        if (part is ['"', .., '"'] && part.Length > 1) part = part[1..^1];
        return new(int.TryParse(m.Groups["id"].Value, out var id) ? id : 0, m.Groups["name"].Value, part);
    }

    private const string One = "(\\d+|\"[^\"]*\")(\\s*/\\s*(\"[^\"]*\"|[^=\"]+?))?";
    [GeneratedRegex("^((?<id>\\d+)|\"(?<name>[^\"]+)\")(\\s*/\\s*(?<part>.+))?$", RegexOptions.ExplicitCapture)] private static partial Regex Targeting();
    [GeneratedRegex("^(?<target>" + One + ")\\s*=\\s?(?<value>.*)$", RegexOptions.ExplicitCapture | RegexOptions.Singleline)] private static partial Regex Setting();
    [GeneratedRegex("^(?<from>" + One + ")\\s+(to|on|onto|into)\\s+(?<to>" + One + ")$", RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase)] private static partial Regex Dragging();
    [GeneratedRegex("^(for|until)\\s+\"(?<text>[^\"]+)\"(?<gone>\\s+is\\s+gone)?(\\s+(for\\s+)?(?<time>[\\d.]+\\s*s?))?$", RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase)] private static partial Regex Waiting();
}
