using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SixSeven.Core;

/// <summary>
/// Older programs have their calculations in VBScript. They use little of it: assignments, conditions, loops and a few
/// functions. This writes them anew in JavaScript. Names are the same in capital and small letters, so all come out small.
/// </summary>
internal sealed partial class BasicScript
{
    /// <summary>What the language brings itself; rounding goes to the even number.</summary>
    public const string Functions = """
        function $n(a) { return a === true ? -1 : a === false || a === undefined || a === null ? 0 : Number(a); }
        function $and(a, b) { return typeof a === 'boolean' && typeof b === 'boolean' ? a && b : $n(a) & $n(b); }
        function $or(a, b) { return typeof a === 'boolean' && typeof b === 'boolean' ? a || b : $n(a) | $n(b); }
        function $xor(a, b) { return typeof a === 'boolean' && typeof b === 'boolean' ? a !== b : $n(a) ^ $n(b); }
        function $not(a) { return typeof a === 'boolean' ? !a : ~$n(a); }
        function $add(a, b) { return typeof a === 'string' && typeof b === 'string' ? a + b : $n(a) + $n(b); }
        function cint(a) { a = $n(a); var f = Math.floor(a), r = a - f; return r < 0.5 ? f : r > 0.5 ? f + 1 : f % 2 === 0 ? f : f + 1; }
        function clng(a) { return cint(a); }
        function cbyte(a) { return cint(a); }
        function cdbl(a) { return $n(a); }
        function csng(a) { return $n(a); }
        function cbool(a) { return $n(a) !== 0; }
        function cstr(a) { return String(a); }
        function int(a) { return Math.floor($n(a)); }
        function fix(a) { return Math.trunc($n(a)); }
        function abs(a) { return Math.abs($n(a)); }
        function sgn(a) { return Math.sign($n(a)); }
        function sqr(a) { return Math.sqrt($n(a)); }
        function exp(a) { return Math.exp($n(a)); }
        function log(a) { return Math.log($n(a)); }
        function round(a, d) { var f = Math.pow(10, d || 0); return cint($n(a) * f) / f; }
        function hex(a) { return ($n(a) >>> 0).toString(16).toUpperCase(); }
        function len(a) { return String(a).length; }
        function left(a, n) { return String(a).substr(0, n); }
        function right(a, n) { a = String(a); return n >= a.length ? a : a.substr(a.length - n); }
        function mid(a, s, n) { return n === undefined ? String(a).substr(s - 1) : String(a).substr(s - 1, n); }
        """;

    private static readonly HashSet<string> Known = [.. FunctionNames().Matches(Functions).Select(m => m.Groups[1].Value)];

    [GeneratedRegex(@"function (\w+)\(")] private static partial Regex FunctionNames();
    [GeneratedRegex("""(?<space>[ \t\r]+|_[ \t]*\r?\n|'[^\n]*|\bRem\b[^\n]*)|(?<end>[\n:])|(?<hex>&[hH][0-9a-fA-F]+&?)|(?<number>\d+\.?\d*(?:[eE][+-]?\d+)?|\.\d+)|(?<text>"(?:[^"]|"")*")|(?<name>[A-Za-z]\w*)|(?<sign><>|<=|>=|=<|=>|[-+*/\\^&=<>(),])""")] private static partial Regex Tokens();

    private readonly List<(string Kind, string Text)> _tokens = [];
    private readonly StringBuilder _out = new();
    private int _at;

    /// <exception cref="FormatException">There is something in it that is not understood.</exception>
    public static string ToJavaScript(string text)
    {
        var s = new BasicScript();
        var next = 0;
        foreach (Match m in Tokens().Matches(text))
        {
            if (m.Index != next) throw new FormatException($"“{text[next]}” is not understood.");
            next = m.Index + m.Length;
            var kind = m.Groups.Values.First(g => g.Success && g.Name != "0").Name;
            if (kind != "space") s._tokens.Add((kind, kind == "name" ? m.Value.ToLowerInvariant() : m.Value));
        }
        if (next != text.Length) throw new FormatException($"“{text[next]}” is not understood.");
        s.Block();
        if (s._at < s._tokens.Count) throw new FormatException($"“{s.Now}” is not expected.");
        return s._out.ToString();
    }

    private string Now => _at < _tokens.Count ? _tokens[_at].Text : "";
    private string Kind => _at < _tokens.Count ? _tokens[_at].Kind : "end";
    private string Ahead => _at + 1 < _tokens.Count ? _tokens[_at + 1].Text : "";
    private bool Take(string text) { if (Now != text || Kind == "text") return false; _at++; return true; }
    private void Need(string text) { if (!Take(text)) throw new FormatException($"“{text}” is expected instead of “{Now.Trim()}”."); }
    private string Name() => Kind == "name" ? _tokens[_at++].Text : throw new FormatException($"A name is expected instead of “{Now.Trim()}”.");

    // ------------------------------------------------------------ statements

    private void Block()
    {
        while (true)
        {
            while (Kind == "end" && _at < _tokens.Count) _at++;
            if (_at >= _tokens.Count || Now is "wend" or "loop" or "next" or "else" or "elseif" or "end") return;
            Statement();
        }
    }

    private void Statement()
    {
        if (Take("dim")) { do _out.Append("var ").Append(Name()).Append(";\n"); while (Take(",")); }
        else if (Take("if")) If();
        else if (Take("while")) { _out.Append("while (").Append(Expression()).Append(") {\n"); Block(); Need("wend"); _out.Append("}\n"); }
        else if (Take("do"))
        {
            string? Condition() => Take("while") ? Expression() : Take("until") ? $"!({Expression()})" : null;
            _out.Append("while (true) {\n");
            if (Condition() is { } before) _out.Append($"if (!({before})) break;\n");
            Block();
            Need("loop");
            if (Condition() is { } after) _out.Append($"if (!({after})) break;\n");
            _out.Append("}\n");
        }
        else if (Take("for"))
        {
            var name = Name();
            Need("=");
            var from = Expression();
            Need("to");
            var to = Expression();
            var step = Take("step") ? Expression() : "1";
            _out.Append($"for ({name} = {from}; ({step}) >= 0 ? {name} <= {to} : {name} >= {to}; {name} += {step}) {{\n");
            Block();
            Need("next");
            if (Kind == "name") _at++;
            _out.Append("}\n");
        }
        else if (Take("exit")) { _at++; _out.Append("break;\n"); }
        // What goes wrong is told, whatever the script wants.
        else if (Take("on")) while (Kind != "end") _at++;
        else { var name = Name(); Need("="); _out.Append(name).Append(" = ").Append(Expression()).Append(";\n"); }
    }

    private void If()
    {
        _out.Append("if (").Append(Expression()).Append(") {\n");
        Need("then");
        if (Kind != "end")
        {
            // All in one line; some write an End If there too.
            void Line() { do { if (Kind != "end") Statement(); } while (Now == ":" && _at++ >= 0); }
            Line();
            if (Take("else")) { _out.Append("} else {\n"); Line(); }
            if (Now == "end" && Ahead == "if") _at += 2;
            _out.Append("}\n");
            return;
        }
        Block();
        if (Take("elseif")) { _out.Append("} else "); If(); return; }
        if (Take("else")) { _out.Append("} else {\n"); Block(); }
        Need("end");
        Need("if");
        _out.Append("}\n");
    }

    // ------------------------------------------------------------ expressions, what binds least first

    private string Expression()
    {
        var a = Or();
        while (Take("xor")) a = $"$xor({a}, {Or()})";
        return a;
    }

    private string Or() { var a = And(); while (Take("or")) a = $"$or({a}, {And()})"; return a; }
    private string And() { var a = Not(); while (Take("and")) a = $"$and({a}, {Not()})"; return a; }
    private string Not() => Take("not") ? $"$not({Not()})" : Comparison();

    private string Comparison()
    {
        var a = Joined();
        while (Kind == "sign" && Now is "=" or "<>" or "<" or ">" or "<=" or ">=" or "=<" or "=>")
        {
            var sign = _tokens[_at++].Text switch { "=" => "==", "<>" => "!=", "=<" => "<=", "=>" => ">=", var s => s };
            a = $"({a} {sign} {Joined()})";
        }
        return a;
    }

    private string Joined() { var a = Sum(); while (Take("&")) a = $"(String({a}) + String({Sum()}))"; return a; }

    private string Sum()
    {
        var a = Rest();
        while (Kind == "sign" && Now is "+" or "-") a = _tokens[_at++].Text == "+" ? $"$add({a}, {Rest()})" : $"({a} - {Rest()})";
        return a;
    }

    private string Rest() { var a = Whole(); while (Take("mod")) a = $"(cint({a}) % cint({Whole()}))"; return a; }
    private string Whole() { var a = Product(); while (Take("\\")) a = $"Math.trunc(cint({a}) / cint({Product()}))"; return a; }

    private string Product()
    {
        var a = Signed();
        while (Kind == "sign" && Now is "*" or "/") a = $"({a} {_tokens[_at++].Text} {Signed()})";
        return a;
    }

    private string Signed() => Take("-") ? $"(-{Signed()})" : Take("+") ? Signed() : Power();
    private string Power() { var a = Atom(); while (Take("^")) a = $"Math.pow({a}, {(Take("-") ? "-" : "")}{Atom()})"; return a; }

    private string Atom()
    {
        var (kind, text) = _at < _tokens.Count ? _tokens[_at++] : ("end", "");
        switch (kind)
        {
            case "number": return text.TrimEnd('.');
            case "hex": return long.Parse(text[2..].TrimEnd('&'), NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            case "text": return "\"" + text[1..^1].Replace("\\", "\\\\").Replace("\"\"", "\\\"") + "\"";
            case "name" when text is "true" or "false": return text;
            case "name" when text is "empty" or "null" or "nothing": return "null";
            case "name":
                if (Now != "(") return text;
                if (!Known.Contains(text)) throw new FormatException($"The function {text} is not known.");
                _at++;
                var all = new List<string>();
                while (Now != ")") { all.Add(Expression()); if (!Take(",")) break; }
                Need(")");
                return $"{text}({string.Join(", ", all)})";
            case "sign" when text == "(": var e = Expression(); Need(")"); return $"({e})";
            default: throw new FormatException($"“{text.Trim()}” is not expected.");
        }
    }
}
