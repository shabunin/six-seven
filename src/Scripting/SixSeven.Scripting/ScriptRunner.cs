using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;
using Jint.Native.Json;
using Jint.Runtime;
using Jint.Runtime.Debugger;
using Jint.Runtime.Interop;
using Jint.Runtime.Modules;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Api;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

/// <summary>
/// Runs scripts with a project. A script sees the objects of the project and nothing else: no files, no network, no other
/// programs. All that it changes is one step, which is taken back when it fails.
/// </summary>
/// <param name="library">The scripts of the user, which others may import. Those that are kept in the project are there in any case.</param>
public sealed partial class ScriptRunner(Project project, ScriptLibrary? library = null)
{
    /// <summary>The file of the project; null when it has none yet.</summary>
    public string? ProjectPath => Inside.PathOf(project);

    public ScriptResult Run(ScriptRequest request) => new Work(project, library, request).Do();

    private const string Step = "Script: ";
    /// <summary>The name of the script that has made a step of the project; the description of the step when it was no script.</summary>
    internal static string NameOf(string step)
    {
        // It was taken back, and then done again.
        if (step.StartsWith("Redo ", StringComparison.Ordinal)) step = step["Redo ".Length..];
        return step.StartsWith(Step, StringComparison.Ordinal) ? step[Step.Length..] : step;
    }

    /// <summary>Tells whether something can be read as JavaScript, without running it.</summary>
    public static ScriptError? Check(string code)
    {
        try
        {
            if (Work.IsModule(code)) Engine.PrepareModule(code); else Engine.PrepareScript(code, options: Work.Preparation);
            return null;
        }
        catch (Exception e) when (e is Acornima.ParseErrorException or JintException) { return Work.SyntaxError(e, code); }
    }

    /// <summary>The line at which the script stops when it shall stop at this one: it, or the next one that does something. Null when there is none.</summary>
    public static int? BreakLine(string code, int line) => BreakPlaces.In(code).Where(p => p.Line >= line).Select(p => (int?)p.Line).FirstOrDefault();

    /// <summary>One run from its beginning to its end, or a console with one line after the other.</summary>
    internal sealed partial class Work
    {
        private ScriptRequest _request;
        private readonly Scope _scope;
        private readonly Engine _engine;
        private readonly SavedScripts _scripts;
        private List<ScriptLine> _lines = [];
        private List<ScriptFile> _files = [];
        private readonly Stopwatch _time = new();
        /// <summary>How long it has waited for somebody who looks into it. That is not its own time.</summary>
        private TimeSpan _waited;
        /// <summary>When an expression that somebody looks at has to be done.</summary>
        private TimeSpan? _until;
        private long _letters;

        internal static readonly ScriptPreparationOptions Preparation = new() { ParsingOptions = new() { AllowReturnOutsideFunction = true } };

        public Work(Project project, ScriptLibrary? library, ScriptRequest request)
        {
            (_request, _scripts, _scope) = (request, new(project, library), new(project));
            _engine = new(o =>
            {
                o.Strict();
                o.Culture = CultureInfo.InvariantCulture;
                o.LimitRecursion(2000);
                o.RegexTimeoutInterval(TimeSpan.FromSeconds(5));
                o.MaxArraySize(10_000_000);
                o.Interop.Enabled = false;
                o.CatchClrExceptions(e => e is not ScriptStop);
                o.Constraint(new Guard(this));
                o.EnableModules(new Loader(this));
                // Looking after each step takes time, so it is only done for those who want to stop somewhere.
                o.Debugger.Enabled = request.Debug != null;
                o.Debugger.StatementHandling = DebuggerStatementHandling.Script;
            });
            Converter = new(_engine, _scope);
            if (request.Debug == null) return;
            _engine.Debugger.Break += Stopped;
            _engine.Debugger.Step += Stopped;
        }

        public Converter Converter { get; }
        public IReadOnlyList<ScriptChange> Changes => _scope.Changes;
        public bool IsTrial => _request.Mode == ScriptMode.Trial;
        public BusAccess Bus => _request.Bus;
        public string? WhyNoBus => _request.WhyNoBus;
        /// <summary>Tables need no straight columns.</summary>
        public bool IsShort => _request.IsShort;
        public ApiObject[] Selection => [.. _request.Selection.Select(_scope.Of).OfType<ApiObject>()];
        public JsValue Parameters { get; private set; } = JsValue.Undefined;

        // ------------------------------------------------------------ the log and the files

        public void Write(LineKind kind, JsValue[] values) => Write(kind, string.Join(' ', values.Select(Shown.Text)));

        public void Write(LineKind kind, string text)
        {
            if (_lines.Count > _request.Limits.Lines) return;
            var line = _lines.Count == _request.Limits.Lines ? new ScriptLine(LineKind.Warning, "The log is full: what follows is left out.") : new(kind, text);
            _lines.Add(line);
            _request.Written?.Invoke(line);
        }

        public void Clear()
        {
            _lines.Clear();
            _request.Cleared?.Invoke();
        }

        public void Save(string name, JsValue content)
        {
            // Where it goes is for the user to say.
            if (name.Trim().Length == 0 || name.AsSpan().IndexOfAny("/\\:*?\"<>|") >= 0 || name.Any(char.IsControl) || name.Trim('.', ' ').Length == 0) throw new ScriptMistake($"\"{name}\" is no name of a file. Give a name without a folder.");
            var text = content.IsString() ? content.AsString() : Json(content, true) ?? "";
            if ((_letters += text.Length) > _request.Limits.Files) throw new ScriptMistake("The files of the script are too large.");
            _files.RemoveAll(f => f.Name == name);
            _files.Add(new(name, text));
        }

        private string? Json(JsValue v, bool isIndented) => new JsonSerializer(_engine).Serialize(v, JsValue.Undefined, isIndented ? "  " : JsValue.Undefined) is var s && s.IsString() ? s.AsString() : null;

        // ------------------------------------------------------------ the run

        public ScriptResult Do()
        {
            _time.Start();
            try { return Once(Step + _request.Name, () => { Prepare(); return Evaluate(); }); }
            finally { _engine.Dispose(); }
        }

        /// <summary>One line of a console. The engine and its variables stay for the next one.</summary>
        public ScriptResult Line(ScriptRequest line)
        {
            var isFirst = _request.Code.Length == 0 && !_time.IsRunning;
            (_request, _lines, _files, _letters) = (line, [], [], 0);
            _time.Restart();
            _scope.Refresh();
            ScriptValue? value = null;
            var result = Once($"Console: {Near.Short(line.Code.ReplaceLineEndings(" "), 60)}", () =>
            {
                var values = new JsObject(_engine);
                foreach (var (name, given) in line.Parameters) values.FastSetDataProperty(name, Converter.ToJs(given));
                Parameters = values;
                Give(isFirst);
                var made = _engine.Evaluate(Entered(line.Code), Console, Preparation.ParsingOptions);
                if (made.IsPromise()) made = made.UnwrapIfPromise(line.Cancellation);
                if (!made.IsUndefined()) _engine.SetValue("_", made);
                value = ScriptValue.Of("", made, Converter);
                return made;
            });
            return result with { Object = value };
        }

        private ScriptResult Once(string name, Func<JsValue> run)
        {
            ScriptError? error = null;
            string? value = null, json = null;
            var marker = IsTrial ? _scope.Dom.UndoManager.OpenTrial(name) : _scope.Dom.UndoManager.OpenScript(name);
            var isDone = false;
            try
            {
                var made = run();
                if (!made.IsUndefined() && !made.IsNull() && !made.IsCallable()) (value, json) = (Shown.Text(made), Json(made, false));
                if (!IsTrial) { marker.Commit(); isDone = true; }
            }
            catch (Exception e) when (ErrorOf(e) is { } known) { error = known; }
            finally
            {
                // A script that has failed leaves nothing behind, and neither does a trial.
                if (!isDone) marker.Discard();
            }
            return new()
            {
                Mode = _request.Mode, Error = error, Lines = _lines, Files = _files, Value = value, Json = json,
                Changes = _scope.Changes, ChangeCount = _scope.ChangeCount, SentCount = _scope.SentCount, ToBus = _scope.ToBus, Elapsed = _time.Elapsed - _waited,
            };
        }

        private void Prepare()
        {
            var header = ScriptHeader.Read(_request.Code);
            try
            {
                foreach (var name in _request.Parameters.Keys)
                    if (header.Parameters.All(p => p.Name != name)) throw new ScriptMistake(header.Parameters.Count == 0 ? $"The script has no parameters, so it cannot take {name}. Its header has to name them with @param." : $"The script has no parameter {name}.{Near.Suggest(name, header.Parameters.Select(p => p.Name))}");
                var values = new JsObject(_engine);
                foreach (var p in header.Parameters) values.FastSetDataProperty(p.Name, Converter.ToJs(p.Read(_request.Parameters.GetValueOrDefault(p.Name))));
                Parameters = values;
            }
            catch (ScriptMistake e) { throw new ScriptStop(ScriptErrorKind.Parameters, e.Message); }

            Give(true);
            if (_request.Debug != null) SetBreaks(true);
        }

        private GlobalsApi? _globals;

        /// <summary>Gives the script what it can use without an object before it.</summary>
        /// <param name="isAll">The functions too, and not only what can be another than before.</param>
        private void Give(bool isAll)
        {
            _globals ??= new(_scope, this);
            foreach (var m in TypeScript.Globals.Members)
                if (m.Name == "console") continue;
                else if (m.Method == null) _engine.SetValue(m.Name, Converter.ToJs(m.Property!.GetValue(_globals)));
                else if (isAll) _engine.SetValue(m.Name, Converter.FunctionOf(m, _globals));
            // The functions of the app of 2021, for those who have scripts for it.
            if (!_hasOld && OldNames().IsMatch(_request.Code))
            {
                _hasOld = true;
                _engine.Execute(ScriptLibrary.Resource(Old + ".js"), Old);
            }
            if (!isAll) return;
            // An ordinary object, whose functions also work without it: list.forEach(console.log).
            var console = new JsObject(_engine);
            foreach (var m in ApiType.Of(typeof(ConsoleApi)).Members) console.FastSetDataProperty(m.Name, Converter.FunctionOf(m, _globals.Console));
            _engine.SetValue("console", console);
        }

        private bool _hasOld;

        [GeneratedRegex(@"(?<![\w$.])(?:setStrictMode|alert|clear|writeln|getMainGroups|getMiddleGroups|getGroupAddresses|getAllGroupAddresses|createMainGroup|removeMainGroup|createMiddleGroup|removeMiddleGroup|createGroupAddress|removeGroupAddress|getGroupAddressInfo|getAllDevices|getAreas|getLines|getDevices|getDeviceInfo|getDeviceParameters|setDeviceParameter|link|unlink)\s*\(")]
        private static partial Regex OldNames();
        [GeneratedRegex(@"^[ \t]*(?:import\s*(?:[\w$]+[\s,]|[{*""'])|export\s+(?:default|const|let|var|function|class|async)\b|export\s*[{*])", RegexOptions.Multiline)]
        private static partial Regex Modules();
        [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)] private static partial Regex Comments();
        internal static bool IsModule(string code) => Modules().IsMatch(Comments().Replace(code, ""));

        private JsValue Evaluate()
        {
            JsValue made;
            if (IsModule(_request.Code))
            {
                _engine.Modules.Add(Main, _request.Code);
                made = _engine.Modules.Import(Main).Get("default");
            }
            else made = _engine.Evaluate(_request.Code, Main, Preparation.ParsingOptions);
            return made.IsPromise() ? made.UnwrapIfPromise(_request.Cancellation) : made;
        }

        private const string Main = "script", Console = "console", Old = "ets5jint";

        /// <summary>The key of the saved script that a place is in; null for the one that is run.</summary>
        internal static string? FileOf(string? source) => source is null or Main or Console ? null : source;

        /// <summary>
        /// A line as somebody writes it into a console: { a: 1 } is an object there, and what was named once can be named
        /// again. All letters stay at their places, so that an error is told where it is.
        /// </summary>
        internal static string Entered(string line)
        {
            var parser = new Acornima.Parser(Preparation.ParsingOptions.AllowReturnOutsideFunction ? new Acornima.ParserOptions { AllowReturnOutsideFunction = true } : new());
            if (line.TrimStart().StartsWith('{'))
            {
                var whole = $"({line.TrimEnd().TrimEnd(';')})";
                try { parser.ParseScript(whole); return whole; }
                catch (Acornima.ParseErrorException) { }
            }
            try
            {
                var text = line.ToCharArray();
                foreach (var d in parser.ParseScript(line).Body.OfType<Acornima.Ast.VariableDeclaration>().Where(d => d.Kind is Acornima.Ast.VariableDeclarationKind.Const or Acornima.Ast.VariableDeclarationKind.Let))
                    (d.Kind == Acornima.Ast.VariableDeclarationKind.Const ? "var  " : "var").CopyTo(text.AsSpan(d.Start));
                return new(text);
            }
            // The engine tells it better.
            catch (Acornima.ParseErrorException) { return line; }
        }

        // ------------------------------------------------------------ stopping on the way

        private ScriptPause? _pause;
        private readonly HashSet<int> _told = [];

        private void SetBreaks(bool isFirst)
        {
            var debug = _request.Debug!;
            var places = new Dictionary<string, List<(int Line, int Column)>>();
            List<(int Line, int Column)> In(string? file) => places.TryGetValue(file ?? Main, out var known) ? known : places[file ?? Main] = BreakPlaces.In(file == null ? _request.Code : _scripts.At(file)?.Code ?? "");
            var all = _engine.Debugger.BreakPoints;
            all.Clear();
            if (isFirst)
            {
                _engine.SetValue(Say, new ClrFunction(_engine, Say, (_, a) => { Write(LineKind.Info, $"line {a[0]}: {Shown.Text(a[1])}"); return JsBoolean.False; }));
                _engine.SetValue(Bad, new ClrFunction(_engine, Bad, (_, a) =>
                {
                    if (_told.Add((int)a[0].AsNumber())) Write(LineKind.Warning, $"What was asked at line {a[0]} did not work: {Shown.Text(a[1])}");
                    return JsBoolean.False;
                }));
            }
            // Those with an expression come last: one place has one break.
            foreach (var b in debug.Breaks.OrderBy(b => b.Condition != null || b.Message != null))
            {
                if (In(b.File).FirstOrDefault(p => p.Line >= b.Line) is not { Line: > 0 } at) continue;
                string? asked = null;
                if (b.Condition != null || b.Message != null)
                {
                    asked = (b.Condition, b.Message) switch { ({ } c, null) => c, (null, { } m) => $"{Say}({at.Line}, ({m}))", var (c, m) => $"({c}) && {Say}({at.Line}, ({m}))" };
                    asked = $"(() => {{ try {{ return {asked}; }} catch (e) {{ return {Bad}({at.Line}, e); }} }})()";
                    try { new Acornima.Parser().ParseScript(asked); }
                    catch (Acornima.ParseErrorException e)
                    {
                        if (_told.Add(at.Line)) Write(LineKind.Warning, $"What was asked at line {at.Line} cannot be read: {e.Error?.Description ?? e.Message}");
                        continue;
                    }
                }
                all.Set(new(b.File ?? Main, at.Line, at.Column, asked));
            }
            if (isFirst && debug.IsStepping && In(null) is [var first, ..]) all.Set(new(Main, first.Line, first.Column, null));
        }
        private const string Say = "$say", Bad = "$bad";

        private StepMode Stopped(object sender, DebugInformation e)
        {
            // In what comes with the program there is nothing to see.
            if (FileOf(e.Location.SourceFile) is { } file && _scripts.At(file) == null) return StepMode.Out;
            // Nothing is done where a function is written, and a loop has many steps in one line: people go from line to line.
            var place = (e.Location.SourceFile, e.Location.Start.Line, e.CallStack.Count);
            if (e.PauseType == PauseType.Step && (place == _last.Place || e.CurrentNode is Acornima.Ast.FunctionDeclaration)) return _last.Step;
            var (from, before) = (_time.Elapsed, _waited);
            ScriptStep next;
            _pause = new(this, e);
            try { next = _request.Debug!.Pause(_pause); }
            finally { (_pause, _waited) = (null, before + _time.Elapsed - from); }
            if (_request.Cancellation.IsCancellationRequested) throw new ScriptStop(ScriptErrorKind.Stopped, "The script was stopped.");
            SetBreaks(false);
            var step = next switch { ScriptStep.Over => StepMode.Over, ScriptStep.Into => StepMode.Into, ScriptStep.Out => StepMode.Out, _ => StepMode.None };
            _last = (place, step);
            return step;
        }
        private ((string?, int, int) Place, StepMode Step) _last;

        /// <summary>The value of an expression at the place where the script has stopped.</summary>
        internal ScriptValue Look(string expression)
        {
            if (_pause == null) return ScriptValue.Error("", "The script is not at this place any more.");
            _until = _time.Elapsed + TimeSpan.FromSeconds(2);
            try { return ScriptValue.Of("", _engine.Debugger.Evaluate(Entered(expression), Preparation.ParsingOptions), Converter); }
            catch (Exception e) when (ErrorOf(e is DebugEvaluationException { InnerException: { } inner } ? inner : e) is { } known) { return ScriptValue.Error("", known.Message); }
            finally { _until = null; }
        }

        // ------------------------------------------------------------ waiting

        private TimeSpan _asleep;

        /// <summary>Waits for something that comes from elsewhere. The window stays alive, the script can be stopped, and the time is not its own.</summary>
        public T Wait<T>(Func<CancellationToken, Task<T>> what)
        {
            var from = _time.Elapsed;
            var rest = _request.Limits.Waiting - _asleep;
            if (rest <= TimeSpan.Zero) throw TooLong();
            using var over = CancellationTokenSource.CreateLinkedTokenSource(_request.Cancellation);
            over.CancelAfter(rest);
            // Not on this thread: its answers would wait for the window, and the window for them.
            var work = Task.Run(() => what(over.Token), CancellationToken.None);
            try
            {
                while (!((IAsyncResult)work).AsyncWaitHandle.WaitOne(15)) _request.Pulse?.Invoke();
                return work.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { throw _request.Cancellation.IsCancellationRequested ? new ScriptStop(ScriptErrorKind.Stopped, "The script was stopped.") : TooLong(); }
            catch (SixSeven.Bus.BusException e) { throw new ScriptMistake(e.Message.TrimEnd('.') + "."); }
            finally
            {
                var time = _time.Elapsed - from;
                (_waited, _asleep, _until) = (_waited + time, _asleep + time, _until + time);
            }
        }

        /// <summary>The script has to ask a person before it changes something on the bus.</summary>
        public bool HasToAsk => _request.Asking != null;
        private List<BusWish>? _allowed;

        /// <summary>Waits until a person has allowed something on the bus, when that is needed and they have not done it before.</summary>
        /// <param name="what">What it is, for them to read.</param>
        public void Ask(SixSeven.Bus.IBusStation station, BusWish wish, string what)
        {
            if (_request.Asking is not { } asking) return;
            _allowed ??= [.. asking.Allowed];
            if (_allowed.FindIndex(wish.Is) is >= 0 and var at) { _allowed.RemoveAt(at); return; }
            Wait(async c =>
            {
                try { await station.Ask(wish.Deed, what, [wish.Part], null, () => asking.IsWaiting?.Invoke(true), c); }
                finally { asking.IsWaiting?.Invoke(false); }
                return true;
            });
        }

        private ScriptStop TooLong() => new(ScriptErrorKind.Limit, $"The script was stopped, as it has waited for more than {_request.Limits.Waiting.TotalMinutes:0.#} minutes.");

        // ------------------------------------------------------------ errors

        private ScriptError? ErrorOf(Exception e) => e switch
        {
            ScriptStop s => new(s.Kind, s.Message),
            ScriptMistake m => new(ScriptErrorKind.Failed, m.Message),
            JavaScriptException j => Of(j.Error.IsObject() && j.Error.Get("name").ToString() == "SyntaxError" && _scope.ChangeCount == 0 && _lines.Count == 0 ? ScriptErrorKind.Syntax : ScriptErrorKind.Failed, MessageOf(j.Error, j.Message), j.Location),
            Acornima.ParseErrorException p => SyntaxError(p, _request.Code),
            PromiseRejectedException p => new(ScriptErrorKind.Failed, MessageOf(p.RejectedValue, p.Message)),
            RecursionDepthOverflowException => new(ScriptErrorKind.Limit, "The functions of the script call each other without an end."),
            OperationCanceledException or ExecutionCanceledException => new(ScriptErrorKind.Stopped, "The script was stopped."),
            RegexMatchTimeoutException => new(ScriptErrorKind.Limit, "A regular expression took too long."),
            InsufficientExecutionStackException => new(ScriptErrorKind.Limit, "The functions of the script lie too deep in each other."),
            JintException j => new(ScriptErrorKind.Failed, j.Message),
            _ => null,
        };

        private static string MessageOf(JsValue error, string otherwise)
        {
            if (!error.IsObject()) return error.IsUndefined() ? otherwise : Shown.Text(error);
            var (name, message) = (error.Get("name").ToString(), error.Get("message").ToString());
            // What our own functions say needs no name of an error before it.
            return name is "Error" or "undefined" ? message == "undefined" ? otherwise : message : $"{name}: {message}";
        }

        private ScriptError Of(ScriptErrorKind kind, string message, Acornima.SourceLocation at)
        {
            var file = FileOf(at.SourceFile);
            var code = file == null ? _request.Code : _scripts.At(file)?.Code ?? "";
            var (line, column) = (at.Start.Line, at.Start.Column);
            // The engine tells where the statement begins. When a name is wrong, that name is the better place.
            if (WrongName().Match(message) is { Success: true } wrong && line > 0 && code.Split('\n').ElementAtOrDefault(line - 1) is { } text && column < text.Length
                && Regex.Match(text[column..], $@"(?<![\w$]){Regex.Escape(wrong.Groups[1].Value + wrong.Groups[2].Value)}(?![\w$])") is { Success: true } found) column += found.Index;
            return new(kind, message, file, line, column + 1, Excerpt(code, line, column));
        }

        [GeneratedRegex(@"^\w+ has no ([\w$]+)\.|^ReferenceError: ([\w$]+) is not defined")] private static partial Regex WrongName();

        internal static ScriptError SyntaxError(Exception e, string code)
        {
            var p = e as Acornima.ParseErrorException ?? e.InnerException as Acornima.ParseErrorException;
            var (line, column) = p?.Error?.Position is { } at ? (at.Line, at.Column) : e is JavaScriptException j ? (j.Location.Start.Line, j.Location.Start.Column) : (0, 0);
            var message = p?.Error?.Description ?? e.Message;
            if (message.Contains("await", StringComparison.Ordinal)) message += " Nothing here has to be awaited: all functions are done when they return.";
            return new(ScriptErrorKind.Syntax, "SyntaxError: " + message, null, line, column + 1, Excerpt(code, line, column));
        }

        private static string Excerpt(string code, int line, int column)
        {
            var lines = code.Split('\n');
            if (line < 1 || line > lines.Length) return "";
            var text = lines[line - 1].TrimEnd('\r').Replace('\t', ' ');
            // A long line is cut around the place.
            var from = column > 100 ? column - 60 : 0;
            return $"{Near.Short(text[Math.Min(from, text.Length)..], 140)}\n{new string(' ', Math.Max(0, Math.Min(column, text.Length) - from))}^";
        }

        // ------------------------------------------------------------ limits

        /// <summary>Looks after a script while it runs.</summary>
        private sealed class Guard(Work run) : Constraint
        {
            private readonly long _memory = GC.GetTotalMemory(false);
            private TimeSpan _pulse, _look;

            public override void Reset() => (_pulse, _look) = (run._time.Elapsed, run._time.Elapsed);
            public override void Check()
            {
                var now = run._time.Elapsed;
                if (run._until is { } until)
                {
                    if (now > until) throw new ScriptStop(ScriptErrorKind.Limit, "This takes too long.");
                    return;
                }
                if (run._request.Cancellation.IsCancellationRequested) throw new ScriptStop(ScriptErrorKind.Stopped, "The script was stopped.");
                if (now - run._waited > run._request.Limits.Time) throw new ScriptStop(ScriptErrorKind.Limit, $"The script was stopped after {run._request.Limits.Time.TotalSeconds:0.#} seconds, which is as long as it may take. Is there a loop without an end?");
                if (now - _look > TimeSpan.FromMilliseconds(20))
                {
                    _look = now;
                    if (GC.GetTotalMemory(false) - _memory > run._request.Limits.Memory && GC.GetTotalMemory(true) - _memory > run._request.Limits.Memory)
                        throw new ScriptStop(ScriptErrorKind.Limit, $"The script was stopped, as it took more than {run._request.Limits.Memory >> 20} MB of memory.");
                }
                if (run._request.Pulse is { } pulse && now - _pulse > TimeSpan.FromMilliseconds(50))
                {
                    pulse();
                    _pulse = run._time.Elapsed;
                }
            }
        }

        /// <summary>Lets a script import saved ones by their names.</summary>
        private sealed class Loader(Work run) : ModuleLoader
        {
            public override ResolvedSpecifier Resolve(string? referencing, ModuleRequest request)
            {
                if (request.Specifier == Main) return new(request, Main, null, SpecifierType.Bare);
                var (scripts, asker) = (run._scripts, FileOf(referencing) is { } file ? run._scripts.At(file)?.Place : run._request.Place);
                if (scripts.Find(request.Specifier, asker) is { } found) return new(request, found.Key, null, SpecifierType.Bare);
                var (place, name) = SavedScripts.Read(request.Specifier);
                throw new ScriptMistake($"There is no saved script \"{request.Specifier}\" to import.{(place == null && scripts.At(ScriptPlace.Project, name) is { } other
                    ? $" The project has one. A global script has to say that it means that: \"{other.Key}\"." : Near.Suggest(name, scripts.All().Select(s => place == null ? s.Name : s.Key)))}");
            }

            protected override string LoadModuleContents(Engine engine, ResolvedSpecifier resolved) => run._scripts.At(resolved.Key)!.Code;
        }
    }
}

/// <summary>Ends a script. It cannot catch this.</summary>
internal sealed class ScriptStop(ScriptErrorKind kind, string message) : Exception(message)
{
    public ScriptErrorKind Kind { get; } = kind;
}
