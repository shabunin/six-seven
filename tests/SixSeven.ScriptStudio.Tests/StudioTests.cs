using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using Knx.Ets.Sdk;
using SixSeven.Core;
using SixSeven.Scripting;
using SixSeven.Sdk.Tests;
using SixSeven.Toolkits.Tests;
using ScriptStudio;

namespace SixSeven.ScriptStudio.Tests;

/// <summary>What somebody does with the editor, by mouse and keys.</summary>
public sealed partial class StudioTests : Desk, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("studio-").FullName;
    private readonly Model _model = new(KnxProject.Open(Sample.Zip())) { Language = new("en-US") };
    private StudioView _view = null!;
    private Window _window = null!;
    private Button _outside = null!;
    private int _clicks;

    public void Dispose()
    {
        _model.File.Dispose();
        Directory.Delete(_folder, true);
    }

    private const string Code = "let sum = 0;\nfor (const n of [1, 2, 3]) {\n  sum += n;\n  log(sum);\n}\nproject.addGroup(\"9\", \"Nine\");\n";

    /// <summary>The editor with a script in it, and something else beside it in the same window.</summary>
    private void With(string code, Action test, double width = 1300, double height = 800) => On(() =>
    {
        Doubts.Listen();
        _view = new(_model.Project, new ScriptLibrary(_folder));
        _outside = new Button { Content = "Outside", Height = 30 };
        _outside.Click += (_, _) => _clicks++;
        var all = new DockPanel { Width = width, Height = height };
        DockPanel.SetDock(_outside, Dock.Top);
        all.Children.Add(_outside);
        all.Children.Add(_view);
        _window = Show("Studio", new UserControl { Content = all });
        Editor.Document.Text = code;
        Settle(450);
        test();
    });

    /// <summary>Keeps a picture when SIXSEVEN_WORKBENCH_SHOTS names a folder.</summary>
    private void Shot(string name)
    {
        if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is not { Length: > 0 } folder) return;
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)_window.ActualWidth, (int)_window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(_window);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(picture) } };
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    private T Part<T>(string name) where T : class => (T)_view.FindName(name);
    private TextEditor Editor => Part<TextEditor>("Editor");
    private string Strip => Part<TextBlock>("StripText").Text;
    private IEnumerable<string> Console => Part<ListBox>("ConsoleList").Items.Cast<ConsoleRow>().Select(r => $"{r.Kind}: {r.Text}");
    private string Project => _model.File.Data.ToString();
    private const int F5 = 0x74, F9 = 0x78, F10 = 0x79, F11 = 0x7A;

    /// <summary>
    /// Lets a script run, and does something each time it has stopped. The script goes on when the click or the key that lets
    /// it go has come to its end, so each part of what the user does is for itself.
    /// </summary>
    private void During(Action start, params Action[] whenStopped)
    {
        Exception? error = null;
        void Next(int i) => _view.Dispatcher.BeginInvoke(DispatcherPriority.SystemIdle, () =>
        {
            try { whenStopped[i](); }
            catch (Exception e) { error = e; }
            if (error != null || i == whenStopped.Length - 1) _view.End(); else Next(i + 1);
        });
        Next(0);
        start();
        Settle();
        if (error != null) throw new InvalidOperationException(error.Message, error);
    }

    /// <summary>A click beside the number of a line.</summary>
    private void ClickBeside(int line, int button = 0)
    {
        var view = Editor.TextArea.TextView;
        var top = view.GetVisualTopByDocumentLine(line) - view.VerticalOffset + 7;
        ClickAt(Editor.TextArea.PointToScreen(new Point(9, top)), 1, button);
    }

    [Fact]
    public void Tries_first_then_applies_and_takes_back() => With(Code, () =>
    {
        var before = Project;
        Click(Part<Button>("TryButton"));
        Assert.Contains("1 change in", Strip);
        Assert.Contains("not applied", Strip);
        Assert.Equal(before, Project);
        Assert.True(Sees("9 Nine"));
        Click(Part<Button>("ApplyThese"));
        Assert.Contains("1 change applied", Strip);
        Assert.NotEqual(before, Project);
        Click(Part<Button>("UndoButton"));
        Assert.Equal(before, Project);
        Assert.Contains("Info: 6", Console);
    });

    [Fact]
    public void Stops_steps_and_goes_on() => With(Code, () =>
    {
        ClickBeside(3);
        During(() => { Editor.Focus(); Press(F5); }, () =>
        {
            Assert.StartsWith("Stopped at line 3.", Strip);
            Assert.True(Sees("Step"), Text);
            Assert.False(Part<StackPanel>("RunCommands").IsVisible);
            Assert.Contains("n: 1", Text);
            Editor.Focus();
            Press(F10);
        }, () =>
        {
            Assert.StartsWith("Stopped at line 4.", Strip);
            Assert.Contains("sum: 1", Text);
            // The console sees the place.
            Part<TextEditor>("ConsoleInput").Text = "sum * 100 + n";
            Click(Part<PageTab>("ConsoleTab"));
            Click(Part<TextEditor>("ConsoleInput"));
            Press(Enter);
            Assert.Contains("Result: 101", Console);
            // The next round, by the button.
            Click(_view.Dispatcher.Invoke(() => Below(Part<StackPanel>("StepCommands")).OfType<Button>().First()));
        }, () =>
        {
            Assert.StartsWith("Stopped at line 3.", Strip);
            Assert.Contains("n: 2", Text);
            // Away with the break, and on to the end.
            ClickBeside(3);
            Editor.Focus();
            Press(F5);
        }, () => { });
        Assert.Contains("1 change in", Strip);
        Assert.Contains("Info: 6", Console);
        Assert.False(Editor.IsReadOnly);
    });

    private static void Chord(int key, params int[] held)
    {
        held.Reverse().Aggregate(() => Press(key), (inner, h) => () => Hold(h, inner))();
        Settle();
    }
    private const int Control = 0xA2, Shift = 0xA0, F3 = 0x72, F4 = 0x73, PageUp = 0x21, PageDown = 0x22;
    private string[] Saved => [.. Directory.GetFiles(_folder, "*.js").Select(f => Path.GetFileName(f)!).Order()];

    [Fact]
    public void Keys_save_one_script_or_all_of_them() => With("log(1);\n", () =>
    {
        Editor.Focus();
        Chord('N', Control);
        Assert.Equal(2, Part<PageTabs>("Tabs").Items.Count);
        Editor.Document.Text = "log(2);\n";
        Chord('S', Control);
        Assert.Single(Saved);
        // From one script to the other, and round.
        Chord(PageUp, Control);
        Assert.Equal("log(1);\n", Editor.Document.Text);
        Chord(PageUp, Control);
        Assert.Equal("log(2);\n", Editor.Document.Text);
        Editor.Document.Text = "log(3);\n";
        Chord('S', Control, Shift);
        Assert.Equal(["log(1);\n", "log(3);\n"], Saved.Select(f => File.ReadAllText(Path.Combine(_folder, f))).Order());
        // It is saved, so nobody is asked.
        Chord(F4, Control);
        Assert.Equal("log(1);\n", Editor.Document.Text);
        Assert.Single(Part<PageTabs>("Tabs").Items);
    });

    [Fact]
    public void Keys_find_a_text_and_a_script() => With(Code, () =>
    {
        Editor.Focus();
        Editor.Select(Code.IndexOf("sum", StringComparison.Ordinal), 3);
        Chord('F', Control);
        Settle(200);
        Shot("find");
        Assert.Equal("sum", Editor.SelectedText);
        var first = Editor.SelectionStart;
        Press(F3);
        Assert.Equal("sum", Editor.SelectedText);
        Assert.True(Editor.SelectionStart > first);
        Chord(F3, Shift);
        Assert.Equal(first, Editor.SelectionStart);
        Press(0x1B);
        Settle();
        Chord('O', Control);
        Assert.True(Part<TextBox>("LibraryFilter").IsKeyboardFocused);
        Assert.True(Part<TextBox>("LibraryFilter").IsVisible);
    });

    [Fact]
    public void Undo_in_the_text_goes_no_further() => With(Code, () =>
    {
        var above = 0;
        _window.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Z) above++; };
        Editor.Focus();
        for (var i = 0; i < 4; i++) Chord('Z', Control);
        Assert.Equal(0, above);
        Part<ListBox>("LibraryList").Focus();
        Chord('Z', Control);
        Assert.Equal(1, above);
    });

    [Fact]
    public void A_window_of_its_own_ends_with_the_main_window_and_not_before_the_script() => With(Code + "log(1);\n", () =>
    {
        // As a panel that floats: it belongs to the main window.
        ((DockPanel)_view.Parent).Children.Remove(_view);
        var own = new Window { Owner = _window, Content = _view, Width = 1100, Height = 700 };
        own.Show();
        Settle();
        ClickBeside(7);
        var before = Project;
        During(() => { Editor.Focus(); Press(F5); }, () => _window.Close());
        Assert.True(_window.IsVisible);
        Assert.True(own.IsVisible);
        Assert.Contains("The script was stopped.", Strip);
        Assert.Equal(before, Project);
        _window.Close();
        Assert.False(own.IsVisible);
    });

    [Fact]
    public void Lets_nobody_else_in_while_a_script_has_stopped() => With(Code + "log(1);\n", () =>
    {
        ClickBeside(7);
        var before = Project;
        During(() => { Editor.Focus(); Press(F5); }, () =>
        {
            Click(_outside);
            Assert.Equal(0, _clicks);
            Assert.Contains("Continue or stop it first.", Strip);
            // The window stays until the script has ended.
            _window.Close();
        });
        Assert.True(_window.IsVisible);
        Assert.Contains("The script was stopped.", Strip);
        Assert.Equal(before, Project);
        Click(_outside);
        Assert.Equal(1, _clicks);
    });

    [Fact]
    public void Asks_when_to_stop() => With(Code, () =>
    {
        ClickBeside(4, 1);
        Assert.True(Sees("Line 4"));
        Part<TextBox>("BreakWhen").Text = "n === 3";
        Click(Part<TextBox>("BreakWhen"));
        Press(Enter);
        During(() => { Editor.Focus(); Press(F5); }, () => Assert.Contains("sum: 6", Text));
        Assert.Equal(2, Console.Count(c => c.StartsWith("Info", StringComparison.Ordinal)));
    });

    [Fact]
    public void Offers_what_can_be_written() => With("", () =>
    {
        Click(Editor.TextArea);
        Type("project.dev");
        Assert.Contains("devices", Text);
        Press(0x28);
        Press(Enter);
        Assert.StartsWith("project.device", Editor.Text);
    });

    [Theory]
    [InlineData("log(\"hello\")")]
    [InlineData("log('hello')")]
    [InlineData("let a = \"x\";")]
    [InlineData("log(\"a\", \"b\");")]
    [InlineData("project.addSpace(\"\")")]
    [InlineData("log(...list)")]
    [InlineData("log([...list])")]
    [InlineData("let b=1;")]
    [InlineData("list.map(d=>d)")]
    [InlineData("list.map(d => d)")]
    [InlineData("f({c:1})")]
    [InlineData("function f(a,b)")]
    [InlineData("function f(a, b) { return a; }")]
    [InlineData("log(a+b)")]
    [InlineData("log(a, b)")]
    [InlineData("log(`a`)")]
    [InlineData("f(...l)")]
    [InlineData("let x=[...d];")]
    [InlineData("for(const x of [...p])log(x);")]
    [InlineData("log(\"\");")]
    [InlineData("log(csv.parse(\"a;b\"), \"x\")")]
    [InlineData("log(`a ${1}`);")]
    [InlineData("const f=(a,b)=>a+b;log(f(1,2));")]
    [InlineData("for(const d of project.devices){log(d.name);}")]
    [InlineData("project.devices.map(d=>d.na)")]
    [InlineData("bus.listen(10,t=>log(t));")]
    [InlineData("let o={n:1,e:2};log(o.n);")]
    [InlineData("try{}catch(e){log(e);}")]
    [InlineData("s=d;")]
    [InlineData("project.device(\"1.1.1\");")]
    [InlineData("project.addGroup(\"1/2/3\",\"d.e\");")]
    public void Leaves_what_was_typed(string code) => With("", () =>
    {
        Click(Editor.TextArea);
        Type(code);
        Assert.Equal(code, Editor.Text);
    });

    [Theory]
    [InlineData("project.addSpace(\"fl", "project.addSpace(\"floor")]
    [InlineData("project.devices.fil", "project.devices.filter")]
    public void Takes_a_name_from_the_list_when_asked(string code, string whole) => With("", () =>
    {
        Click(Editor.TextArea);
        foreach (var key in new[] { Enter, 9 })
        {
            Editor.Document.Text = "";
            Type(code);
            Press(key);
            Assert.Equal(whole, Editor.Text);
        }
    });

    [Fact]
    public void Begins_with_a_new_script_that_makes_room_for_others() => On(() =>
    {
        Doubts.Listen();
        _view = new(_model.Project, new ScriptLibrary(_folder));
        _window = Show("Studio", new UserControl { Content = _view, Width = 1300, Height = 800 });
        Settle(450);
        Assert.Contains("@name New script", Editor.Text);
        Assert.Contains("project.devices", Editor.Text);
        var tabs = Part<PageTabs>("Tabs");
        Assert.Single(tabs.Items);
        // Nobody has written in it, so it does not stay beside the one that is opened.
        Part<ListBox>("LibraryList").SelectedIndex = 0;
        Settle(450);
        Assert.Single(tabs.Items);
        Assert.DoesNotContain("@name New script", Editor.Text);
        Click(Part<Button>("NewButton"));
        Settle(450);
        Assert.Equal(2, tabs.Items.Count);
        // With something in it, it is work.
        Editor.Document.Insert(Editor.Document.TextLength, "log(1);\n");
        Part<ListBox>("LibraryList").SelectedIndex = 1;
        Settle(450);
        Assert.Equal(3, tabs.Items.Count);
    });

    [Fact]
    public void The_list_stands_at_the_line_that_is_written() => With("", () =>
    {
        Click(Part<PageTab>("ConsoleTab"));
        var input = Part<TextEditor>("ConsoleInput");
        Click(input.TextArea);
        Type("project.dev");
        Settle(300);
        var list = Assert.Single(Application.Current.Windows.OfType<ICSharpCode.AvalonEdit.CodeCompletion.CompletionWindow>());
        var line = input.PointToScreen(default).Y;
        // The console is at the bottom, so the list ends above its line, and does not begin at the top of the window.
        Assert.InRange(list.Top + list.ActualHeight, line - 40, line + 4);
        Press(27);
        Editor.Focus();
    });

    [Fact]
    public void Keeps_a_script() => With("", () =>
    {
        Click(Part<Button>("NewButton"));
        Editor.Document.Text = "/**\n * @name Mine\n * @param {number} floors=2 - How many\n */\nlog(params.floors * 2);\n";
        Settle(450);
        Assert.True(Sees("How many"));
        Editor.Focus();
        Press('S', true);
        Assert.Equal("Mine", Assert.Single(new ScriptLibrary(_folder).All(), s => !s.IsSample).Name);
        Assert.True(Sees("Global Scripts"));
        Press(F5);
        Assert.Contains("Info: 4", Console);
    });

    [Fact]
    public void The_console_works_by_itself() => With("", () =>
    {
        Click(Part<PageTab>("ConsoleTab"));
        var input = Part<TextEditor>("ConsoleInput");
        foreach (var line in new[] { "const a = 6", "a * 7", "project.addGroup('9', 'Nine').name" }) { input.Text = line; Click(input); Press(Enter); }
        Assert.Equal("", input.Text);
        Assert.Contains("Result: 42", Console);
        Assert.Contains("Result: \"Nine\"", Console);
        Assert.Contains("Change: add Group 9 Nine", Console);
        // Up brings the last lines back.
        Press(0x26);
        Press(0x26);
        Assert.Equal("a * 7", input.Text);
        Assert.True(Part<Button>("UndoButton").IsEnabled);
    });

    [Fact]
    public void Enter_runs_a_line_that_was_typed_as_a_whole() => With("", () =>
    {
        Click(Part<PageTab>("ConsoleTab"));
        var input = Part<TextEditor>("ConsoleInput");
        Click(input);
        // The list of names is open here, with the one that is written already.
        Type("project.devices.length");
        Press(Enter);
        Assert.Contains("Input: project.devices.length", Console);
        // Half a name is still finished by the list.
        Type("project.devi");
        Press(Enter);
        Assert.StartsWith("project.device", input.Text);
        Assert.Single(Console, l => l.StartsWith("Input"));
    });

    [Fact]
    public void Keys_work_after_a_click_on_a_button_that_goes_away() => With(Code, () =>
    {
        ClickBeside(3);
        During(() => Click(Part<Button>("TryButton")),
            () => { Assert.StartsWith("Stopped at line 3.", Strip); Press(F10); },
            () => { Assert.StartsWith("Stopped at line 4.", Strip); Click(Part<Button>("OverButton")); },
            () => { Assert.StartsWith("Stopped at line 2.", Strip); Press(F10); },
            () => Assert.StartsWith("Stopped at line 3.", Strip));
    });

    [Fact]
    public void Leaves_room_for_the_code_in_a_narrow_panel() => With(Code, () =>
    {
        double Width(string column) => Part<ColumnDefinition>(column).ActualWidth;
        Assert.True(Width("SideColumn") > 0 && Width("LibraryColumn") == 0);
        Click(Part<Button>("LibraryButton"));
        Settle();
        Assert.True(Width("SideColumn") == 0 && Width("LibraryColumn") > 0);
        Assert.True(Editor.ActualWidth > 400, $"{Editor.ActualWidth}");
        ClickBeside(3);
        During(() => { Editor.Focus(); Press(F5); }, () =>
        {
            // The variables are what one wants to see now, and no command lies on another one.
            Assert.True(Width("SideColumn") > 0 && Width("LibraryColumn") == 0);
            var stop = Part<Button>("StopButton");
            Assert.True(stop.TranslatePoint(new(stop.ActualWidth, 0), _view).X <= Part<StackPanel>("OtherCommands").TranslatePoint(new(0, 0), _view).X);
        });
    }, 750);

    [Fact]
    public void Tells_an_agent_the_way() => With("log(1)", () =>
    {
        Click(Part<Button>("Agent"));
        Settle();
        Assert.True(Part<System.Windows.Controls.Primitives.Popup>("AgentPopup").IsOpen);
        Assert.StartsWith("claude mcp add knx -- ", Part<TextBox>("AgentCommand").Text);
        Assert.EndsWith("mcp", Part<TextBox>("AgentCommand").Text);
        var settings = System.Text.Json.Nodes.JsonNode.Parse(Part<TextBox>("AgentSettings").Text)!["mcpServers"]!["knx"]!;
        Assert.Contains("SixSeven.Scripts", (string)settings["command"]!);
        Assert.Equal("mcp", string.Join(' ', settings["args"]!.AsArray()));
        Assert.Contains("Its changes are proposals, and it has no access to the bus.", Part<TextBlock>("AgentBus").Text);
        Part<System.Windows.Controls.Primitives.Popup>("AgentPopup").IsOpen = false;

        // The switch is for scripts here. What an agent may do on the bus is said in the session.
        Part<ComboBox>("BusMode").SelectedIndex = 1;
        Assert.Contains(Console, l => l.Contains("Bus access of scripts: Read"));
        Click(Part<Button>("Agent"));
        Settle();
        Assert.EndsWith("mcp", Part<TextBox>("AgentCommand").Text);
    });

    /// <summary>The switch is not only for the eye: with it off the bus is closed to scripts, and a try only reads.</summary>
    [Fact]
    public void The_switch_opens_the_bus() => With("bus.write('0/0/1', true)", () =>
    {
        Click(Part<Button>("TryButton"));
        Assert.Contains("has no access to the bus", Strip);
        Assert.False(Part<ListBox>("ChangeList").HasItems);
        Part<ComboBox>("BusMode").SelectedIndex = 2;
        // What a script reads goes to the bus in a try too.
        Assert.Contains(Console, l => l.EndsWith("Bus access of scripts: Write. Try only reads.", StringComparison.Ordinal));
        Click(Part<Button>("TryButton"));
        // It may write now, but there is no connection.
        Assert.Contains("No connection to the bus", Strip);
    });

    [Theory]
    [InlineData(1300, true, true)]
    [InlineData(860, false, true)]
    [InlineData(520, false, false)]
    public void Finds_room_in_narrow_panels(double width, bool hasLibrary, bool hasSide) => With(Code, () =>
    {
        Assert.Equal((hasLibrary, hasSide), (Part<ColumnDefinition>("LibraryColumn").ActualWidth > 0, Part<ColumnDefinition>("SideColumn").ActualWidth > 0));
        // No command lies over another one or out of the panel.
        var all = Below(Part<StackPanel>("MainCommands")).Concat(Below(Part<StackPanel>("OtherCommands"))).OfType<Button>().Where(b => b.IsVisible).Select(b => new Rect(b.TranslatePoint(default, _view), b.RenderSize)).ToList();
        Assert.All(all, r => Assert.True(r.Right <= width, $"{r}"));
        for (var i = 0; i < all.Count; i++) for (var j = 0; j < i; j++) { var both = Rect.Intersect(all[i], all[j]); Assert.True(both.IsEmpty || both.Width * both.Height < 1, $"{all[i]} and {all[j]}"); }
        Assert.True(Editor.ActualWidth >= 200);
    }, width);

    /// <summary>In a low panel nothing is pushed out below: the code keeps a few lines, and what comes of the script gets the rest.</summary>
    [Theory]
    [InlineData(800, 250)]
    [InlineData(330, 200)]
    public void Finds_room_in_low_panels(double height, double most) => With(Code, () =>
    {
        var (code, results) = (Part<RowDefinition>("EditorRow").ActualHeight, Part<RowDefinition>("ResultsRow").ActualHeight);
        Assert.InRange(code, 80, height);
        Assert.InRange(results, 60, most);
        var tabs = Part<TabControl>("Results");
        Assert.True(tabs.TranslatePoint(new(0, tabs.ActualHeight), _view).Y <= _view.ActualHeight + 0.5, "The results end below the panel");
    }, height: height);
}
