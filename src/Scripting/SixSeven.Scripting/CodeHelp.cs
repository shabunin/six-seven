using System.Reflection;
using System.Text.RegularExpressions;
using Jint.Native;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

public enum SuggestionKind { Property, Function, Variable, Keyword, Value }

/// <summary>Something that can be written at a place in a script.</summary>
/// <param name="Signature">How it is written in TypeScript.</param>
/// <param name="Text">What it is for.</param>
public sealed record Suggestion(string Name, SuggestionKind Kind, string Signature = "", string Text = "");

/// <summary>
/// Helps those who write a script: what can stand behind a dot, and what a name means. It finds out what most expressions
/// are by reading the code in front of them. It is no compiler: where it does not know, it says nothing.
/// </summary>
public static partial class CodeHelp
{
    /// <summary>What an expression is: an object of the project, a text, or a list of these. Clr is null when it is only known that it is a list.</summary>
    private sealed record Kind(Type? Clr, bool IsList = false)
    {
        public Kind Element => this with { IsList = false };
        public static Kind? Of(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            if (t.IsArray) return Of(t.GetElementType()!) is { IsList: false } one ? one with { IsList = true } : new(null, true);
            return t == typeof(void) || t == typeof(object) || t == typeof(JsValue) || typeof(System.Collections.IDictionary).IsAssignableFrom(t) ? null : new(t.IsEnum ? typeof(string) : t);
        }
    }

    // What JavaScript has for lists and texts, as far as it is of use here.
    private static readonly (string Name, string Signature, string Text, Func<Kind, Kind?> Gives)[] OfLists =
    [
        ("length", "readonly length: number", "Number of elements.", _ => new(typeof(double))),
        ("map", "map(callback: (item, index) => any): any[]", "List of the results of the callback for all elements.", _ => new(null, true)),
        ("filter", "filter(condition: (item, index) => boolean): item[]", "Elements that meet the condition.", l => l),
        ("find", "find(condition: (item, index) => boolean): item | undefined", "First element that meets the condition.", l => l.Element),
        ("forEach", "forEach(callback: (item, index) => void): void", "Calls the callback for each element.", _ => null),
        ("some", "some(condition: (item) => boolean): boolean", "True if at least one element meets the condition.", _ => new(typeof(bool))),
        ("every", "every(condition: (item) => boolean): boolean", "True if all elements meet the condition.", _ => new(typeof(bool))),
        ("flatMap", "flatMap(callback: (item) => any[]): any[]", "Joins the lists that the callback returns for the elements.", _ => new(null, true)),
        ("reduce", "reduce(callback: (result, item) => any, start: any): any", "Combines all elements into one value.", _ => null),
        ("toSorted", "toSorted(compare: (a, b) => number): item[]", "Sorted copy of the list.", l => l),
        ("slice", "slice(start?: number, end?: number): item[]", "Elements from start up to, but not including, end.", l => l),
        ("at", "at(index: number): item | undefined", "Element at the index. -1 is the last element.", l => l.Element),
        ("includes", "includes(item): boolean", "True if the list contains the element.", _ => new(typeof(bool))),
        ("indexOf", "indexOf(item): number", "Index of the element, or -1.", _ => new(typeof(double))),
        ("join", "join(separator: string): string", "Text of all elements with the separator between them.", _ => new(typeof(string))),
        ("push", "push(...items): number", "Appends elements to the list.", _ => new(typeof(double))),
        ("concat", "concat(...lists): any[]", "New list with the elements of the other lists appended.", l => l),
    ];

    private static readonly (string Name, string Signature, string Text, Func<Kind, Kind?> Gives)[] OfTexts =
    [
        ("length", "readonly length: number", "Number of characters.", _ => new(typeof(double))),
        ("includes", "includes(part: string): boolean", "True if the text contains the part.", _ => new(typeof(bool))),
        ("startsWith", "startsWith(part: string): boolean", "True if the text starts with the part.", _ => new(typeof(bool))),
        ("endsWith", "endsWith(part: string): boolean", "True if the text ends with the part.", _ => new(typeof(bool))),
        ("split", "split(separator: string | RegExp): string[]", "Splits the text at the separator.", _ => new(typeof(string), true)),
        ("trim", "trim(): string", "Text without white space at the start and the end.", t => t),
        ("toLowerCase", "toLowerCase(): string", "Text in lower case.", t => t),
        ("toUpperCase", "toUpperCase(): string", "Text in upper case.", t => t),
        ("replace", "replace(pattern: string | RegExp, replacement: string): string", "Replaces the first match, or all matches of a RegExp with the flag g.", t => t),
        ("replaceAll", "replaceAll(pattern: string, replacement: string): string", "Replaces all matches.", t => t),
        ("match", "match(pattern: RegExp): string[] | null", "Matches of the pattern, or null.", _ => new(typeof(string), true)),
        ("padStart", "padStart(length: number, fill?: string): string", "Fills the text at the start up to the length.", t => t),
        ("slice", "slice(start: number, end?: number): string", "Characters from start up to, but not including, end.", t => t),
    ];

    private static readonly string[] Words = ["const", "let", "function", "return", "if", "else", "for", "of", "in", "while", "break", "continue", "switch", "case", "try", "catch", "throw", "new", "class", "import", "export", "true", "false", "null", "undefined", "typeof"];

    // ------------------------------------------------------------ what can be written here

    /// <summary>What can be written at a place. The last letters before it may be the beginning of a name already.</summary>
    /// <param name="start">Where that name begins.</param>
    public static IReadOnlyList<Suggestion> At(string code, int offset, out int start)
    {
        start = offset;
        while (start > 0 && IsLetter(code[start - 1])) start--;
        if (IsInTextOrComment(code, start)) return InText(code, start, ref start);
        if (Dot(code, start) is { } dot) return KindBefore(code, dot, 0) is { } kind ? MembersOf(kind) : [];
        if (start < offset && char.IsDigit(code[start])) return [];
        if (OptionsAt(code, start) is { } options) return [.. options.Members.Select(m => new Suggestion(m.Name, SuggestionKind.Property, m.Signature, m.Text))];
        var at = start;
        return
        [
            .. Variables(code, at).Select(v => new Suggestion(v, SuggestionKind.Variable, KindOf(code, at, v, 0) is { } k ? $"{v}: {Name(k)}" : "")),
            .. TypeScript.Globals.Members.Select(Of),
            .. Words.Select(w => new Suggestion(w, SuggestionKind.Keyword)),
        ];
    }

    private static IReadOnlyList<Suggestion> MembersOf(Kind k) => k switch
    {
        { IsList: true } => [.. OfLists.Select(m => new Suggestion(m.Name, m.Signature.Contains('(') ? SuggestionKind.Function : SuggestionKind.Property, m.Signature, m.Text))],
        { Clr: { } t } when t == typeof(string) => [.. OfTexts.Select(m => new Suggestion(m.Name, m.Signature.Contains('(') ? SuggestionKind.Function : SuggestionKind.Property, m.Signature, m.Text))],
        { Clr: { } t } => [.. ApiType.Of(t).Members.Select(Of)],
        _ => [],
    };

    private static Suggestion Of(ApiMember m) => new(m.Name, m.IsMethod ? SuggestionKind.Function : SuggestionKind.Property, m.Signature, m.Text);
    private static string Name(Kind k) => (k.Clr == null ? "any" : k.Clr == typeof(string) ? "string" : k.Clr == typeof(bool) ? "boolean" : k.Clr.IsPrimitive ? "number" : ApiType.NameOf(k.Clr)) + (k.IsList ? "[]" : "");

    /// <summary>What the name at a place means, or null.</summary>
    public static Suggestion? About(string code, int offset)
    {
        var (from, to) = (offset, offset);
        while (from > 0 && IsLetter(code[from - 1])) from--;
        while (to < code.Length && IsLetter(code[to])) to++;
        if (from == to || IsInTextOrComment(code, from)) return null;
        var name = code[from..to];
        if (Dot(code, from) is { } dot) return KindBefore(code, dot, 0) is { } kind ? MembersOf(kind).FirstOrDefault(m => m.Name == name) : null;
        if (TypeScript.Globals.Find(name) is { } g) return Of(g);
        // Where it is given its name, what it is comes behind it.
        var line = code.IndexOf('\n', to) is >= 0 and var end ? end : code.Length;
        return Variables(code, to).Contains(name) && (KindOf(code, from, name, 0) ?? KindOf(code, line, name, 0)) is { } k ? new(name, SuggestionKind.Variable, $"{name}: {Name(k)}") : null;
    }

    /// <summary>In the brackets of a function: which one it is, and which of its parameters is written now.</summary>
    public static (Suggestion Function, int Parameter)? Call(string code, int offset)
    {
        var (depth, commas) = (0, 0);
        for (var i = offset - 1; i >= 0 && offset - i < 2000; i--)
        {
            if (IsInTextOrComment(code, i)) continue;
            var c = code[i];
            if (c is ')' or ']' or '}') depth++;
            else if (c is '[' or '{') { if (--depth < 0) { (depth, commas) = (0, 0); } }
            else if (c == ',' && depth == 0) commas++;
            else if (c == ';' && depth == 0) return null;
            else if (c == '(' && --depth < 0) return i > 0 && IsLetter(code[i - 1]) && About(code, i) is { Kind: SuggestionKind.Function } f ? (f, commas) : null;
        }
        return null;
    }

    /// <summary>In a text that has to be one of some: those.</summary>
    private static IReadOnlyList<Suggestion> InText(string code, int at, ref int start)
    {
        var from = at;
        while (from > 0 && code[from - 1] is not ('"' or '\'' or '`' or '\n')) from--;
        if (from == 0 || code[from - 1] is not ('"' or '\'')) return [];
        if (Params().Match(code[..from]) is not { Success: false }) return [];
        var before = code[..(from - 1)].TrimEnd();
        string? types = null;
        if (before.EndsWith('(') || before.EndsWith(',')) types = Call(code, from - 1) is var (f, n) && Parts(f.Signature).ElementAtOrDefault(n) is { } p ? p : null;
        else if (before.EndsWith('=') && About(code, Math.Max(0, before.TrimEnd('=', ' ', '!').Length)) is { } m) types = m.Signature;
        if (types == null || Choices().Matches(types) is not { Count: > 1 } all) return [];
        start = from;
        return [.. all.Select(c => new Suggestion(c.Groups[1].Value, SuggestionKind.Value))];
    }

    private static IEnumerable<string> Parts(string signature) => signature.Split('(', 2) is [_, var rest] ? rest.Split(')')[0].Split(", ") : [];

    [GeneratedRegex("\"([^\"]*)\"")] private static partial Regex Choices();
    [GeneratedRegex(@"@param[^\n]*$")] private static partial Regex Params();

    /// <summary>The options that a function takes, when the place is in { } within its brackets.</summary>
    private static ApiType? OptionsAt(string code, int at)
    {
        var before = code[..at].TrimEnd();
        if (!before.EndsWith('{') && !before.EndsWith(',')) return null;
        var depth = 0;
        for (var i = before.Length - 1; i > 0; i--)
        {
            if (code[i] is ')' or ']' or '}') depth++;
            else if (code[i] is '(' or '[') { if (--depth < 0) return null; }
            else if (code[i] == '{' && --depth < 0)
                return code[..i].TrimEnd() is { Length: > 1 } head && head[^1] is ',' or '(' && MemberBefore(code, i, out var n) is { Method: { } m } && m.GetParameters().ElementAtOrDefault(n)?.ParameterType is { } t && typeof(Options).IsAssignableFrom(t) ? ApiType.Of(t) : null;
        }
        return null;
    }

    private static ApiMember? MemberBefore(string code, int at, out int parameter)
    {
        (var depth, parameter) = (0, 0);
        for (var i = at - 1; i > 0; i--)
        {
            if (IsInTextOrComment(code, i)) continue;
            if (code[i] is ')' or ']' or '}') depth++;
            else if (code[i] is '[' or '{') { if (--depth < 0) return null; }
            else if (code[i] == ',' && depth == 0) parameter++;
            else if (code[i] == '(' && --depth < 0)
            {
                var from = i;
                while (from > 0 && IsLetter(code[from - 1])) from--;
                return from < i && Dot(code, from) is { } dot && KindBefore(code, dot, 0) is { IsList: false, Clr: { } t } && typeof(Api.ApiObject).IsAssignableFrom(t) ? ApiType.Of(t).Find(code[from..i]) : null;
            }
        }
        return null;
    }

    // ------------------------------------------------------------ reading the code

    private static bool IsLetter(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    /// <summary>The dot before a name, also ?. ; blanks and a new line may be between.</summary>
    private static int? Dot(string code, int at)
    {
        var i = at - 1;
        while (i >= 0 && char.IsWhiteSpace(code[i])) i--;
        if (i < 0 || code[i] != '.' || i > 0 && code[i - 1] == '.') return null;
        return i > 0 && code[i - 1] == '?' ? i - 1 : i;
    }

    private static bool IsInTextOrComment(string code, int at)
    {
        // From the beginning, as only then it is known which mark opens and which closes.
        var templates = new Stack<int>();
        var braces = 0;
        for (var i = 0; i < at; i++)
        {
            var c = code[i];
            if (c == '/' && i + 1 < code.Length && code[i + 1] == '/')
            {
                i = code.IndexOf('\n', i);
                if (i < 0 || i >= at) return true;
            }
            else if (c == '/' && i + 1 < code.Length && code[i + 1] == '*')
            {
                i = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (i < 0 || i + 1 >= at) return true;
                i++;
            }
            else if (c is '"' or '\'')
            {
                for (i++; i < code.Length && code[i] != c && code[i] != '\n'; i++) if (code[i] == '\\') i++;
                if (i >= at) return true;
            }
            else if (c == '`' || c == '}' && templates.Count > 0 && templates.Peek() == braces)
            {
                if (c == '}') templates.Pop();
                for (i++; i < code.Length && code[i] != '`'; i++)
                {
                    if (code[i] == '\\') i++;
                    else if (code[i] == '$' && i + 1 < code.Length && code[i + 1] == '{') { i++; templates.Push(braces); break; }
                }
                if (i >= at) return true;
            }
            else if (c == '{') braces++;
            else if (c == '}') braces--;
        }
        return false;
    }

    /// <summary>The names that a script has given before a place.</summary>
    private static IEnumerable<string> Variables(string code, int at) =>
        Names().Matches(code[..at]).Concat(Lambdas().Matches(code[..at])).SelectMany(m => m.Groups["name"].Captures).Select(c => c.Value).Where(n => !Words.Contains(n)).Distinct().Reverse();

    [GeneratedRegex(@"\b(?:const|let|var|function|class)\s+(?:[\[{]\s*)?(?<name>[A-Za-z_$][\w$]*)(?:\s*:\s*[\w$]+)?(?:\s*,\s*(?<name>[A-Za-z_$][\w$]*)(?:\s*:\s*[\w$]+)?)*")] private static partial Regex Names();
    [GeneratedRegex(@"(?:\(\s*(?<name>[A-Za-z_$][\w$]*)(?:\s*,\s*(?<name>[A-Za-z_$][\w$]*))*\s*\)|(?<name>[A-Za-z_$][\w$]*))\s*=>")] private static partial Regex Lambdas();

    /// <summary>What the expression that ends at a place is.</summary>
    private static Kind? KindBefore(string code, int end, int depth)
    {
        if (depth > 12) return null;
        var (i, isDone) = (end, false);
        // Back over names, dots and brackets to where it begins.
        while (i > 0 && !isDone)
        {
            var c = code[i - 1];
            if (IsLetter(c)) { while (i > 0 && IsLetter(code[i - 1])) i--; if (Dot(code, i) is { } dot) i = dot; else isDone = true; }
            else if (c is ')' or ']')
            {
                if (Open(code, i - 1) is not { } open) return null;
                i = open;
                if (i > 0 && (IsLetter(code[i - 1]) || code[i - 1] is ')' or ']')) continue;
                isDone = true;
            }
            else if (c is '"' or '\'' or '`') return new(typeof(string));
            else if (char.IsWhiteSpace(c)) i--;
            else return null;
        }
        return KindOf(code[i..end].Trim(), code, i, depth);
    }

    private static int? Open(string code, int close)
    {
        var depth = 0;
        for (var i = close; i >= 0; i--)
        {
            if (code[i] is ')' or ']' or '}') { if (!IsInTextOrComment(code, i)) depth++; }
            else if (code[i] is '(' or '[' or '{' && !IsInTextOrComment(code, i) && --depth == 0) return i;
        }
        return null;
    }

    private static int Close(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] is '(' or '[' or '{') { if (!IsInTextOrComment(text, i)) depth++; }
            else if (text[i] is ')' or ']' or '}' && !IsInTextOrComment(text, i) && --depth == 0) return i;
        }
        return text.Length;
    }

    /// <summary>What an expression is: a name, and then more names, calls and places in lists.</summary>
    /// <param name="code">The script around it, for the names that it uses.</param>
    private static Kind? KindOf(string expression, string code, int at, int depth)
    {
        var i = 0;
        while (i < expression.Length && IsLetter(expression[i])) i++;
        Kind? now;
        if (i == 0)
        {
            if (expression.StartsWith('[')) (now, i) = (new(null, true), Math.Min(expression.Length, Close(expression, 0) + 1));
            else return expression is ['"' or '\'' or '`', ..] ? new(typeof(string)) : null;
        }
        else
        {
            var name = expression[..i];
            if (Variables(code, at).Contains(name)) now = KindOf(code, at, name, depth + 1);
            else if (TypeScript.Globals.Find(name) is { } g) now = GivenBy(g);
            else return null;
            // The brackets of a function of ours: its value is known already.
            if (i < expression.Length && expression[i] == '(') i = Close(expression, i) + 1;
        }
        while (i < expression.Length && now != null)
        {
            var c = expression[i];
            if (char.IsWhiteSpace(c) || c == '?') i++;
            else if (c == '[') { if (!now.IsList) return null; (now, i) = (now.Clr == null ? null : now.Element, Close(expression, i) + 1); }
            else if (c == '.')
            {
                i++;
                while (i < expression.Length && char.IsWhiteSpace(expression[i])) i++;
                var from = i;
                while (i < expression.Length && IsLetter(expression[i])) i++;
                var name = expression[from..i];
                var arguments = i < expression.Length && expression[i] == '(' ? expression[(i + 1)..Math.Min(expression.Length, i = Close(expression, i) + 1)].TrimEnd(')') : "";
                if (now.IsList || now.Clr == typeof(string))
                {
                    var known = (now.IsList ? OfLists : OfTexts).FirstOrDefault(m => m.Name == name);
                    now = name is "map" or "flatMap" && now.IsList ? Made(arguments, now.Element, name == "flatMap", depth) : known.Gives?.Invoke(now);
                    if (now is { Clr: null, IsList: false }) now = null;
                }
                else now = now.Clr is { } t && typeof(Api.ApiObject).IsAssignableFrom(t) && ApiType.Of(t).Find(name) is { } m ? GivenBy(m) : null;
            }
            else return null;
        }
        return now;
    }

    private static Kind? GivenBy(ApiMember m) => Kind.Of(m.Method?.ReturnType ?? m.Property!.PropertyType);

    /// <summary>What a list becomes by d => d.name.</summary>
    private static Kind Made(string lambda, Kind element, bool isFlat, int depth)
    {
        var unknown = new Kind(null, true);
        if (depth > 12 || element.Clr == null || lambda.Split("=>", 2) is not [var head, var body]) return unknown;
        var name = head.Trim(' ', '(', ')').Split(',')[0].Trim();
        body = body.Trim();
        if (!body.StartsWith(name + ".", StringComparison.Ordinal) && body != name) return unknown;
        // The name stands for one of the list: written so that it can be found again.
        var made = Follow(body[name.Length..], element, depth);
        return made == null ? unknown : isFlat ? made.IsList ? made : unknown : made.IsList ? unknown : made with { IsList = true };
    }

    private static Kind? Follow(string rest, Kind from, int depth)
    {
        if (rest.Length == 0) return from;
        foreach (var m in Steps().Matches(rest).Cast<Match>())
        {
            var name = m.Groups[1].Value;
            from = (from.IsList ? OfLists.FirstOrDefault(o => o.Name == name).Gives?.Invoke(from) : from.Clr == typeof(string) ? OfTexts.FirstOrDefault(o => o.Name == name).Gives?.Invoke(from)
                : from.Clr is { } t && typeof(Api.ApiObject).IsAssignableFrom(t) && ApiType.Of(t).Find(name) is { } known ? GivenBy(known) : null)!;
            if (from == null) return null;
        }
        return Steps().Replace(rest, "").Trim().Length == 0 ? from : null;
    }

    [GeneratedRegex(@"\??\.([\w$]+)(?:\([^()]*\))?")] private static partial Regex Steps();

    /// <summary>What a variable is: from where it was given its name last.</summary>
    private static Kind? KindOf(string code, int at, string name, int depth)
    {
        if (depth > 12) return null;
        var n = Regex.Escape(name);
        var before = code[..at];
        var found = Regex.Matches(before, $@"\b(?:const|let|var)\s+{n}\s*=\s*(?<value>[^\n;]+)|\bfor\s*\(\s*(?:const|let|var)\s+{n}\s+of\s+(?<all>[^\n]+)|\b(?:const|let|var)\s*\{{[^}}\n]*\b{n}\b[^}}\n]*\}}\s*=\s*(?<whole>[\w$]+)|(?:\b{n}|\(\s*{n}\s*(?:,[^()]*)?\))\s*=>", RegexOptions.None, TimeSpan.FromSeconds(1)).LastOrDefault();
        if (found == null) return null;
        if (found.Groups["value"] is { Success: true } value) return KindOf(Whole(value.Value), code, found.Index, depth + 1);
        if (found.Groups["all"] is { Success: true } all) return KindOf(Whole(all.Value), code, found.Index, depth + 1) is { IsList: true, Clr: not null } list ? list.Element : null;
        if (found.Groups["whole"] is { Success: true } whole) return KindOf($"{whole.Value}.{name}", code, found.Index, depth + 1);
        // d => …: it is one of the list before the function that this is given to.
        var i = found.Index;
        while (i > 0 && char.IsWhiteSpace(before[i - 1])) i--;
        if (i == 0 || before[i - 1] != '(') return null;
        var from = --i;
        while (from > 0 && IsLetter(before[from - 1])) from--;
        return from < i && Dot(before, from) is { } dot && KindBefore(before, dot, depth + 1) is { IsList: true, Clr: not null } of ? of.Element : null;
    }

    /// <summary>The expression at the beginning of a text, without what comes behind it.</summary>
    private static string Whole(string text)
    {
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is '(' or '[') i = Close(text, i) + 1;
            else if (IsLetter(c) || c == '.' || c == '?' && i + 1 < text.Length && text[i + 1] == '.' || i == 0) i++;
            else break;
        }
        return text[..Math.Min(i, text.Length)];
    }
}
