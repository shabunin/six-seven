namespace SixSeven.Scripting.Tests;

/// <summary>Stopping in a script, looking around, and the console.</summary>
public sealed class DebugTests : IDisposable
{
    private readonly Desk _desk = new();
    public void Dispose() => _desk.Dispose();

    private const string Code = """
        const limit = 3;
        function twice(n) {
          const made = n * 2;
          return made;
        }

        let sum = 0;
        for (let i = 1; i <= limit; i++) {
          sum += twice(i);
        }
        log(sum);
        """;

    private ScriptResult Debug(string code, Func<ScriptPause, ScriptStep> paused, params ScriptBreak[] breaks) => Debug(code, new ScriptDebug(paused) { Breaks = breaks });
    private ScriptResult Debug(string code, ScriptDebug debug, CancellationToken stop = default) => _desk.Runner.Run(new(code) { Debug = debug, Cancellation = stop });

    [Fact]
    public void Stops_at_lines_and_shows_what_is_there()
    {
        var seen = new List<string>();
        var r = Debug(Code, p =>
        {
            Assert.Equal((PauseReason.Break, 4), (p.Reason, p.Line));
            Assert.Equal(["twice", "the script"], p.Frames.Select(f => f.Name));
            Assert.Equal(9, p.Frames[1].Line);
            var scopes = p.Scopes();
            Assert.Equal(["Local", "Script"], scopes.Select(s => s.Name));
            Assert.Equal("Script", scopes[^1].Name);
            Assert.Contains(scopes[^1].Variables, v => v is { Name: "limit", Text: "3", Kind: ValueKind.Number });
            seen.Add(string.Join(", ", scopes.SkipLast(1).SelectMany(s => s.Variables)) + " | " + p.Evaluate("sum + made"));
            return ScriptStep.Continue;
        }, new ScriptBreak(4));
        Assert.True(r.IsOk, $"{r.Error}");
        Assert.Equal(["12"], r.Lines.Select(l => l.Text));
        Assert.Equal(["made: 2, n: 1 | 2", "made: 4, n: 2 | 6", "made: 6, n: 3 | 12"], seen.Select(s => string.Join(", ", s.Split(" | ")[0].Split(", ").Order()) + " | " + s.Split(" | ")[1]));
    }

    [Fact]
    public void Goes_step_by_step()
    {
        var lines = new List<int>();
        var steps = new Queue<ScriptStep>([ScriptStep.Over, ScriptStep.Over, ScriptStep.Over, ScriptStep.Into, ScriptStep.Out, ScriptStep.Continue]);
        var r = Debug(Code, new ScriptDebug(p => { lines.Add(p.Line); return steps.Count > 0 ? steps.Dequeue() : ScriptStep.Continue; }) { IsStepping = true }, TestContext.Current.CancellationToken);
        Assert.True(r.IsOk, $"{r.Error}");
        Assert.Equal([1, 7, 8, 9, 3, 8], lines);
    }

    [Theory]
    [InlineData("i === 2", null, 1, "12")]
    [InlineData(null, "`i is ${i}`", 0, "line 9: i is 1|line 9: i is 2|line 9: i is 3|12")]
    [InlineData("i > 2", "i", 0, "line 9: 3|12")]
    [InlineData("nothing.at.all", null, 0, "Breakpoint expression at line 9 failed: ReferenceError: nothing is not defined|12")]
    [InlineData("i ===", null, 0, "Breakpoint expression at line 9 is not valid: Unexpected token ';'|12")]
    public void Asks_and_tells_at_a_line(string? condition, string? message, int stops, string log)
    {
        var count = 0;
        var r = Debug(Code, _ => { count++; return ScriptStep.Continue; }, new ScriptBreak(9, null, condition, message));
        Assert.True(r.IsOk, $"{r.Error}");
        Assert.Equal(stops, count);
        Assert.Equal(log, string.Join('|', r.Lines.Select(l => l.Text)));
    }

    [Fact]
    public void Stops_where_the_script_says_so_and_in_scripts_that_it_imports()
    {
        _desk.Library.Save("tools", "export const half = n => {\n  const h = n / 2;\n  return h;\n};", false);
        var at = new List<string>();
        var r = Debug("import { half } from \"tools\";\ndebugger;\nlog(half(4));", p => { at.Add($"{p.File}:{p.Line}:{p.Reason}"); return ScriptStep.Continue; }, new ScriptBreak(3, "tools"));
        Assert.True(r.IsOk, $"{r.Error}");
        Assert.Equal([":2:Statement", "tools:3:Break"], at);
    }

    [Fact]
    public void Looks_into_objects_and_changes_variables()
    {
        var r = Debug("const d = project.device('1.1.1');\nlet x = { a: [1, 2], b: { c: 'x\\ny' }, all: project.addresses };\nlog(x.a.length);", p =>
        {
            var d = p.Evaluate("d");
            Assert.StartsWith("Device 1.1.1", d.Text);
            Assert.Contains(d.Members(), m => m is { Name: "address", Text: "\"1.1.1\"" });
            Assert.DoesNotContain(d.Members(), m => m.Kind == ValueKind.Error);
            var x = p.Evaluate("x").Members();
            Assert.Equal(["a: [1, 2]", "b: { c: \"x\\ny\" }"], x.Take(2).Select(m => m.ToString()));
            Assert.Equal(["0: 1", "1: 2"], x[0].Members().Select(m => m.ToString()));
            Assert.Equal((ValueKind.Error, "ReferenceError: y is not defined"), (p.Evaluate("y").Kind, p.Evaluate("y").Text));
            Assert.Equal("Evaluation timeout.", p.Evaluate("while (true);").Text);
            Assert.Equal("Device has no nam. Did you mean name?", p.Evaluate("d.nam").Text);
            p.Evaluate("x = { a: [1, 2, 3, 4] }");
            return ScriptStep.Continue;
        }, new ScriptBreak(3));
        Assert.True(r.IsOk, $"{r.Error}");
        Assert.Equal("4", r.Lines.Single().Text);
        // While somebody looks around the script does not get older.
        Assert.True(r.Elapsed < TimeSpan.FromSeconds(1), $"{r.Elapsed}");
    }

    [Fact]
    public void Can_be_stopped_for_good_while_it_waits()
    {
        using var stop = new CancellationTokenSource();
        var before = _desk.Text;
        var r = Debug("project.addGroup('9', 'New');\nlog(1);\nlog(2);", new ScriptDebug(_ => { stop.Cancel(); return ScriptStep.Continue; }) { Breaks = [new(3)] }, stop.Token);
        Assert.Equal(ScriptErrorKind.Stopped, r.Error?.Kind);
        Assert.Equal(["1"], r.Lines.Select(l => l.Text));
        Assert.Equal(before, _desk.Text);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 3)]
    [InlineData(5, 7)]
    [InlineData(6, 7)]
    [InlineData(11, 11)]
    [InlineData(12, null)]
    public void Finds_a_line_that_does_something(int line, int? found) => Assert.Equal(found, ScriptRunner.BreakLine(Code, line));

    // ------------------------------------------------------------ the console

    [Fact]
    public void The_console_remembers()
    {
        var c = new ScriptConsole(_desk.Model.Project, _desk.Library);
        ScriptResult Run(string line) => c.Run(new(line));
        Assert.Null(Run("const a = 20").Value);
        Assert.Equal("42", Run("a * 2 + 2").Value);
        Assert.Equal("43", Run("_ + 1").Value);
        Assert.Null(Run("const a = 1; let b = 2").Error);
        Assert.Equal("3", Run("a + b").Value);
        Assert.Equal("{ x: 1 }", Run("{ x: 1 }").Value);
        Run("function f(n) { return n + a }");
        Assert.Equal("6", Run("f(5)").Value);
        Assert.Equal("Device has no nam. Did you mean name?", Run("project.device('1.1.1').nam").Error?.Message);
        Assert.Equal("6", Run("f(5)").Value);
        Assert.Equal(ScriptErrorKind.Syntax, Run("1 +").Error?.Kind);
        Assert.StartsWith("Device 1.1.1", Run("project.device('1.1.1')").Object?.Text);
        Assert.Contains("const a = 20\n", c.Before);
    }

    [Fact]
    public void The_console_can_be_cleared_from_a_line_and_from_a_script()
    {
        var cleared = 0;
        var c = new ScriptConsole(_desk.Model.Project, _desk.Library);
        var r = c.Run(new("console.clear()") { Cleared = () => cleared++ });
        Assert.Null(r.Error);
        Assert.Null(r.Value);
        Assert.Equal(1, cleared);
        r = new ScriptRunner(_desk.Model.Project).Run(new("console.log('before'); console.clear(); console.warn('after')") { Cleared = () => cleared++ });
        Assert.Null(r.Error);
        Assert.Equal(2, cleared);
        Assert.Contains(r.Lines, o => o.Text == "after");
    }

    [Fact]
    public void Each_line_of_the_console_is_a_step_that_can_be_undone()
    {
        var c = new ScriptConsole(_desk.Model.Project, _desk.Library);
        var before = _desk.Text;
        var undo = _desk.Model.Project.UndoManager;
        var r = c.Run(new("const g = project.addGroup('9', 'Nine')"));
        Assert.True(r.IsApplied);
        Assert.Equal(1, r.ChangeCount);
        Assert.Equal("Console: const g = project.addGroup('9', 'Nine')", undo.UndoMarkers.First().Description);
        r = c.Run(new("project.group('9').name"));
        Assert.Equal(("Nine", 0, 1), (r.Value, r.ChangeCount, undo.UndoMarkers.Count()));
        undo.Undo();
        Assert.Equal(before, _desk.Text);
        Assert.NotNull(c.Run(new("project.group('9')")).Error);
        // A line that fails leaves nothing behind.
        Assert.NotNull(c.Run(new("project.addGroup('9', 'Nine'); fail('no')")).Error);
        Assert.Equal(before, _desk.Text);
    }

    [Fact]
    public void Limits_hold_in_the_console_too()
    {
        var c = new ScriptConsole(_desk.Model.Project);
        var limits = new ScriptLimits { Time = TimeSpan.FromMilliseconds(300) };
        Assert.Equal(ScriptErrorKind.Limit, c.Run(new("while (true);") { Limits = limits }).Error?.Kind);
        Assert.Equal("2", c.Run(new("1 + 1") { Limits = limits }).Value);
    }
}
