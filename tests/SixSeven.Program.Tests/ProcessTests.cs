using System.Diagnostics;
using System.Text.Json;
using Knx.Ets.Sdk.Project;
using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;

namespace SixSeven.Program.Tests;

/// <summary>Sessions in the processes that the program has for them. These may end at any moment, and nothing is lost by that.</summary>
public sealed class ProcessTests : SeveralPeople
{
    private readonly List<Process> _processes = [];

    public ProcessTests()
    {
        // They go last, just before the folder.
        Keep(new Last(() => { foreach (var p in _processes) { p.Kill(); p.WaitForExit(); p.Dispose(); } }));
        _store!.Starter = Start;
    }

    private sealed class Last(Action what) : IDisposable { public void Dispose() => what(); }

    /// <summary>As the program does it, but the test knows the process then.</summary>
    private void Start(string name)
    {
        // Several may miss it at the same moment.
        lock (_processes)
        {
            if (_store.IsRunning(name)) return;
            _processes.Add(BuiltProgram.Start(BuiltProgram.How(BuiltProgram.Window, SessionStarter.Option, name, "--in", _store.Folder)));
            if (!SpinWait.SpinUntil(() => _store.IsRunning(name), TimeSpan.FromSeconds(30))) throw new IOException($"The process of {name} does not start.");
        }
    }

    /// <summary>The process can do nothing about that.</summary>
    private void Kill()
    {
        lock (_processes) { _processes[^1].Kill(); _processes[^1].WaitForExit(); }
    }

    /// <summary>More of them are run with the variable, as "1000-1099".</summary>
    public static TheoryData<int> Seeds => Environment.GetEnvironmentVariable("SIXSEVEN_SEEDS")?.Split('-') is [var a, var b] ? [.. Enumerable.Range(int.Parse(a), int.Parse(b) - int.Parse(a) + 1)] : [.. Enumerable.Range(1, 6)];

    [Theory, MemberData(nameof(Seeds))]
    public void Whatever_becomes_of_the_process_nothing_is_lost(int seed)
    {
        Someone[] all = [Begin(), Attach(), Attach("Clara"), Attach("Dora")];
        var whims = new Whims(seed);
        for (var n = 1; n <= 200; n++)
        {
            var s = all[whims.Next(all.Length)];
            s.Do(whims);
            if (whims.Next(4) == 0) s.Client.Pump();
            switch (whims.Next(30))
            {
                case 0: Kill(); break;
                case 1: s.Client.Cut(); break;
                case 2: s.Client.Save(At("house.knxproj")); break;
                // Whoever works alone for a while has more that waits.
                case 3: s.Client.Cut(); for (var i = 0; i < 5; i++) s.Do(whims); break;
            }
            if (n % 50 == 0) Same(all);
        }
        Kill();
        Same([.. all, Attach("Late")]);
    }

    [Fact]
    public async Task Scripts_work_in_a_session_while_others_do()
    {
        var (a, b) = (Begin(), Attach());
        File.WriteAllText(At("add.js"), """
            /** @param {string} name - What the addresses are called */
            for (const n of [1, 2, 3]) project.group('0/0').add(null, `${params.name} ${n}`);
            """);
        // Four are invited to change the project, and one comes by itself.
        Task<(int Code, string Output, string Errors)> Add(string name, params string[] more) =>
            BuiltProgram.Run(BuiltProgram.How(BuiltProgram.Scripts, ["run", At("add.js"), "--session", "house", "--sessions-in", _store.Folder, "--apply", "--param", $"name={name}", .. more]));
        var scripts = Enumerable.Range(1, 4).Select(n => Add($"Script {n}", "--invitation", a.Client.Invite(AgentLevel.ProjectOnly))).Append(Add("Script 5")).ToList();
        for (var n = 0; scripts.Exists(s => !s.IsCompleted); n++)
        {
            (n % 2 == 0 ? a : b).Device(n % 2).Name = $"Name {n}";
            a.Client.Pump();
            b.Client.Pump();
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        foreach (var (code, output, errors) in await Task.WhenAll(scripts)) Assert.True(code == 0, output + errors);
        Same(a, b);
        Assert.Equal(from n in Enumerable.Range(1, 4) from i in Enumerable.Range(1, 3) select $"Script {n} {i}", a.Groups.Where(g => g.StartsWith("Script", StringComparison.Ordinal)).Order());
        a.Wait(() => a.Client.Drafts is [{ State: DraftState.Ready }]);
        using var proposal = SessionClient.Look(_store, a.Client.Drafts[0], "Anna", "window", cancel: TestContext.Current.CancellationToken);
        Assert.Equal(3, new Someone(a.Client, new(proposal.Now)).Groups.Count(g => g.StartsWith("Script 5", StringComparison.Ordinal)));
        // The script has started the process of the proposal. It ends with the session.
        a.Client.End();
        a.Wait(() => !_store.IsRunning("house+1"));
    }

    // ------------------------------------------------------------ an agent

    /// <summary>The program for agents, spoken to as a client does it: each message is a line of JSON.</summary>
    private sealed class Agent : IDisposable
    {
        private readonly Process _process;
        private int _last;

        public Agent(params string[] arguments)
        {
            _process = Process.Start(BuiltProgram.How(BuiltProgram.Scripts, ["mcp", .. arguments]))!;
            _process.ErrorDataReceived += (_, _) => { };
            _process.BeginErrorReadLine();
            Ask("initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "claude-code", version = "1" } });
            Say(new { jsonrpc = "2.0", method = "notifications/initialized" });
        }

        private void Say(object message) { _process.StandardInput.WriteLine(JsonSerializer.Serialize(message)); _process.StandardInput.Flush(); }

        private JsonElement Ask(string method, object with)
        {
            var id = ++_last;
            Say(new { jsonrpc = "2.0", id, method, @params = with });
            while (_process.StandardOutput.ReadLine() is { } line)
                if (JsonDocument.Parse(line).RootElement is var m && m.TryGetProperty("id", out var its) && its.GetInt32() == id) return m.GetProperty("result");
            throw new IOException("The program for agents has ended.");
        }

        public string Do(string tool, object with)
        {
            var said = Ask("tools/call", new { name = tool, arguments = with });
            var text = said.GetProperty("content")[0].GetProperty("text").GetString()!;
            return said.TryGetProperty("isError", out var isBad) && isBad.GetBoolean() ? throw new InvalidOperationException(text) : text;
        }

        public void Dispose()
        {
            _process.StandardInput.Close();
            if (!_process.WaitForExit(TimeSpan.FromSeconds(20))) _process.Kill(true);
            _process.Dispose();
        }
    }

    /// <summary>Those that the program for agents has started here, and not this test.</summary>
    private void KillAll()
    {
        foreach (var p in Process.GetProcessesByName(BuiltProgram.Window))
            using (p) if (File.ReadAllText($"/proc/{p.Id}/cmdline").Contains(_store.Folder, StringComparison.Ordinal)) { p.Kill(); p.WaitForExit(); }
    }

    /// <summary>Nobody has a window open. The agent works all the same, and what it proposes is still there when the computer was switched off meanwhile.</summary>
    [Fact]
    public async Task An_agent_works_on_a_file_that_nobody_has_open()
    {
        var folder = Directory.CreateDirectory(At("projects")).FullName;
        var path = Path.Combine(folder, "house.knxproj");
        using (var file = Sample.Open().File) file.Save(path);
        var before = File.ReadAllBytes(path);
        using (var agent = new Agent("--folder", folder, "--sessions-in", _store.Folder))
        {
            Assert.Contains("You are Claude Code (no owner). Your level is “Minimal”", agent.Do("describe_project", new { }));
            Assert.Contains("This is in your proposal house+1, “Other names”", agent.Do("run_script", new { code = "project.device('1.1.1').name = 'Blinds'", mode = "apply", about = "Other names" }));
        }
        Assert.Equal(before, File.ReadAllBytes(path));
        if (OperatingSystem.IsLinux()) KillAll();
        var (code, output, errors) = await Run("--sessions");
        Assert.Equal((0, ""), (code, errors));
        Assert.Matches($"""^house: Sample, {(OperatingSystem.IsLinux() ? "stopped" : "running")}, in the background, 1 proposal waits, since .+\n  house\+1: proposal [“"]Other names[”"] of Claude Code \(no owner\), waits since .+\n$""", output);

        var a = Attach("Anna");
        a.Wait(() => a.Client.Drafts.Count == 1);
        using (var proposal = SessionClient.Look(_store, a.Client.Drafts[0], "Anna", "window", cancel: TestContext.Current.CancellationToken))
            Assert.Equal(("Blinds", ""), (new Someone(a.Client, new(proposal.Now)).Device(0).Name, a.Device(0).Name));
        a.Client.ThrowAway(a.Client.Drafts[0], "Not now.");
        a.Client.End();
        Assert.True(SpinWait.SpinUntil(() => _store.All().Count + _store.Drafts().Count == 0, TimeSpan.FromSeconds(20)));
    }

    /// <summary>The process has nothing more to do then, and nothing of the session stays on the disk.</summary>
    [Fact]
    public void The_process_ends_with_the_session()
    {
        var a = Begin();
        a.Device(0).Name = "From Anna";
        a.Client.End();
        Assert.True(_processes.Single().WaitForExit(TimeSpan.FromSeconds(20)));
        Assert.Equal(0, _processes[0].ExitCode);
        // How the program is found over ssh is for all sessions.
        Assert.Equal([BuiltProgram.Word], Directory.GetFiles(_store.Folder).Select(Path.GetFileName));
    }

    /// <summary>As it is when somebody uses the program: it starts the process itself, and hears why that does not work.</summary>
    [Fact]
    public void The_reason_is_told_when_a_process_does_not_start()
    {
        var a = Begin();
        Same(a);
        a.Client.Leave(TimeSpan.FromSeconds(20));
        Kill();
        var project = Directory.GetFiles(_store.Folder, "*.project").Single();
        File.Move(project, project + ".away");
        SessionStarter.Folder = BuiltProgram.Folder;
        try
        {
            _store.Starter = name => SessionStarter.Start(_store, name);
            var time = Stopwatch.StartNew();
            var e = Assert.Throws<IOException>(() => Attach());
            Assert.StartsWith("The session house does not start: ", e.Message);
            Assert.Contains(Path.GetFileName(project), e.Message);
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(15), $"It took {time.Elapsed}");
            // It is forgotten when the next one starts.
            File.Move(project + ".away", project);
            var b = Attach();
            Same(b);
            b.Client.End();
        }
        finally { SessionStarter.Folder = AppContext.BaseDirectory; }
        Assert.True(SpinWait.SpinUntil(() => !_store.IsRunning("house"), TimeSpan.FromSeconds(20)));
    }

    // ------------------------------------------------------------ the command line

    private Task<(int Code, string Output, string Errors)> Run(params string[] arguments) => BuiltProgram.Run(BuiltProgram.How(BuiltProgram.Window, [.. arguments, "--data", _folder]));

    [Fact]
    public async Task The_command_line_lists_the_sessions()
    {
        Assert.Equal((0, "There are no sessions.\n", ""), await Run("--sessions"));
        Assert.Equal((1, "", "There are no sessions.\n"), await Run("--attach"));
        var (a, b) = (Begin(), Attach());
        a.Client.BeginDraft("Blinds");
        b.Device(0).Name = "New";
        Same(a, b);
        var (code, output, errors) = await Run("--sessions");
        Assert.Equal((0, ""), (code, errors));
        // The console of Windows has no round quotes.
        Assert.Matches("""^house: Sample, running, not saved, 1 draft, since .+, with Anna \(window\), Boris \(console\)\n  house\+1: draft [“"]Blinds[”"] of Anna, at work since .+\n$""", output);
        Assert.Equal((1, "", "There is no session attic. See --sessions.\n"), await Run("--session", "attic"));
    }

    /// <summary>Whoever comes to this computer over ssh has to find the program, also when no session was begun yet.</summary>
    [Fact]
    public async Task The_program_leaves_word_of_where_it_is()
    {
        // It ends at once, as there is no such thing.
        Assert.Equal(2, (await Run("--ui", "nothing")).Code);
        Assert.Contains(BuiltProgram.Folder, File.ReadAllText(Path.Combine(_store.Folder, BuiltProgram.Word)));
    }

    // ------------------------------------------------------------ another computer

    /// <summary>
    /// All of the way to another computer but the network: instead of ssh there is a script that runs the command here, in another
    /// home folder. The computer with that is called "there".
    /// </summary>
    [Fact]
    public async Task A_session_on_another_computer_is_reached_over_ssh()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("What stands in for ssh here is a script for the shell."); return; }
        var (home, bin, path) = (Directory.CreateDirectory(At("home")).FullName, Directory.CreateDirectory(At("bin")).FullName, Environment.GetEnvironmentVariable("PATH"));
        var ssh = Path.Combine(bin, "ssh");
        File.WriteAllText(ssh, $"""
            #!/bin/sh
            while [ "$1" != "--" ]; do shift; done
            if [ "$2" != there ]; then echo "ssh: Could not resolve hostname $2: Name or service not known" >&2; exit 255; fi
            export HOME='{home}' CFFIXED_USER_HOME='{home}'
            unset XDG_CONFIG_HOME
            cd "$HOME" && exec /bin/sh -c "$3"
            """);
        File.SetUnixFileMode(ssh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("PATH", $"{bin}:{path}");
        try
        {
            Assert.StartsWith("The program was not found on there.", Assert.Throws<IOException>(() => _store.On("there", cancel: TestContext.Current.CancellationToken)).Message);
            Assert.StartsWith("nowhere was not found in the network.", Assert.Throws<IOException>(() => _store.On("nowhere", cancel: TestContext.Current.CancellationToken)).Message);
            // Somebody has used the program there once.
            var how = BuiltProgram.How(BuiltProgram.Window, "--ui", "nothing");
            how.Environment["HOME"] = home;
            // On macOS the folder for settings does not follow HOME. With this it does, and those of the user are left alone.
            how.Environment["CFFIXED_USER_HOME"] = home;
            how.Environment.Remove("XDG_CONFIG_HOME");
            await BuiltProgram.Run(how);
            Assert.Empty(_store.On("there", cancel: TestContext.Current.CancellationToken).Sessions);

            var model = Sample.Open();
            var a = new Someone(Keep(SessionClient.Begin(_store, "house@there", model.File, "Anna", "window", _ => { })), model);
            try
            {
                var b = new Someone(Keep(SessionClient.Attach(_store, "house@there", "Boris", "console", _ => { })));
                a.Device(0).Name = "From Anna";
                b.Client.Cut();
                b.Device(1).Name = "From Boris";
                Same(a, b);
                a.Client.SaveThere("kept", false, false);
                Assert.True(File.Exists(Path.Combine(home, "kept.knxproj")));
                Same(a, b);
                var (code, output, errors) = await Run("--sessions", "there");
                Assert.Equal((0, ""), (code, errors));
                Assert.Matches(@"^house@there: Sample, running, since .+, with Anna \(window\), Boris \(console\)\n$", output);
                Assert.Equal((1, "", "There is no session attic@there. See --sessions there.\n"), await Run("--session", "attic@there"));
            }
            finally { a.Client.End(); }
            Assert.True(SpinWait.SpinUntil(() => _store.On("there", cancel: TestContext.Current.CancellationToken).Sessions.Count == 0, TimeSpan.FromSeconds(20)));
        }
        finally { Environment.SetEnvironmentVariable("PATH", path); }
    }
}
