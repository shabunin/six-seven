using System.IO;
using System.Windows;
using Knx.Ets.Sdk;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Host;
using SixSeven.Sdk.Tests;

namespace SixSeven.Terminal.Tests;

/// <summary>The program in a terminal, with a project of Anna that is in a session. The sessions run in this process.</summary>
public abstract class InSession : IDisposable
{
    /// <summary>The name of her agent.</summary>
    protected const string Claude = "Claude (Anna)";

    protected readonly Terminal _terminal;
    protected readonly string _folder = Directory.CreateTempSubdirectory("six-terminal-").FullName;
    private readonly List<SessionServer> _servers = [];
    protected readonly MainWindow _frame;

    private protected InSession(Terminal terminal, Func<Model> open)
    {
        _terminal = terminal;
        terminal.Screen.Resize(120, 40);
        _frame = terminal.Get(() =>
        {
            // No test touches the passwords of the user.
            Passwords.Default = new NoPasswords();
            var frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache")) { WindowState = WindowState.Maximized };
            (frame.Current.Person, frame.Current.Ui, frame.Current.StartSession) = ("Anna", "terminal", Serve);
            frame.Show();
            frame.Current.Show(ProjectWorkspace.Of(open()));
            frame.Current.BeginSession("sample");
            return frame;
        });
        terminal.Until("Session sample: only you");
    }

    public virtual void Dispose()
    {
        _terminal.Do(() =>
        {
            foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w != _frame).ToList()) w.Close();
            _frame.Close();
        });
        // Something may still begin while others end.
        lock (_servers) foreach (var s in _servers) s.Dispose();
        _terminal.Screen.Resize(Terminal.Columns, Terminal.Rows);
        TestFolder.Delete(_folder);
    }

    private sealed class NoPasswords : IPasswordVault
    {
        public string Name => "the memory of the test";
        public bool IsAvailable => false;
        public string? Read(string key) => null;
        public void Write(string key, string label, string password) { }
        public void Delete(string key) { }
    }

    private protected void Serve(SessionStore store, string name) { lock (_servers) if (!store.IsRunning(name)) _servers.Add(new(store, name)); }

    private protected SessionStore Store => _terminal.Get(() => _frame.Current.Sessions);

    /// <summary>The bar with the menus is there only when somebody wants it.</summary>
    protected void Menu(string menu, string line)
    {
        _terminal.Click("≡");
        var (_, row) = _terminal.Find("File  Edit");
        _terminal.Click(_terminal.Screen.Text.Split('\n')[row].IndexOf(menu, StringComparison.Ordinal), row);
        _terminal.Click(line);
    }

    /// <summary>A button with the same name may be somewhere else too, so it is told which one is beside it.</summary>
    protected void Press(string button, string beside)
    {
        bool IsIt(string row) => row.IndexOf(button, StringComparison.Ordinal) is >= 0 and var at && row.IndexOf(beside, at + button.Length, StringComparison.Ordinal) > at;
        var rows = _terminal.Until(all => all.Any(IsIt), $"{button} beside {beside}");
        var y = Array.FindIndex(rows, IsIt);
        _terminal.Click(rows[y].IndexOf(button, StringComparison.Ordinal), y);
    }
}
