using System.Windows;
using System.Windows.Threading;
using SixSeven.Tui;
using Portable.Windows.On;

[assembly: AssemblyFixture(typeof(SixSeven.Terminal.Tests.Terminal))]

namespace SixSeven.Terminal.Tests;

/// <summary>A program of WPF that runs in a terminal which is only in memory. All tests share it, for a process can have one.</summary>
public sealed class Terminal : IDisposable
{
    public const int Columns = 80, Rows = 24;

    private readonly Thread _thread;
    public MemoryScreen Screen { get; } = new(Columns, Rows) { Patience = TimeSpan.FromMinutes(5) };
    public Dispatcher Program { get; private set; } = null!;

    public Terminal()
    {
        TerminalHost.Elsewhere = Screen;
        using var ready = new ManualResetEventSlim();
        _thread = new(() => TerminalHost.Run(() => Main(ready))) { IsBackground = true, Name = "Terminal" };
        _thread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(20)));
    }

    private int Main(ManualResetEventSlim ready)
    {
        Program = Dispatcher.CurrentDispatcher;
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        ready.Set();
        Dispatcher.Run();
        return 0;
    }

    public void Do(Action what) => Program.Invoke(what);
    /// <summary>Asks when all that is on its way there has been done. A menu, for example, goes from the screen before its click is heard.</summary>
    public T Get<T>(Func<T> what) => Program.Invoke(what, DispatcherPriority.Background);

    /// <summary>Shows what is made inside a window over the whole screen: its first row is that of the title.</summary>
    public Window Show(Func<object> make, int columns = Columns, int rows = Rows) => Get(() =>
    {
        var w = new Window { Title = "Test", Content = make(), Left = 0, Top = 0, Width = columns * 8, Height = rows * 16 };
        if (columns == Columns && rows == Rows) w.WindowState = WindowState.Maximized;
        w.Show();
        return w;
    });

    public void Close(Window w) => Do(w.Close);

    /// <summary>The screen as soon as it shows this; the terminal draws when it gets to it.</summary>
    public string[] Until(Func<string[], bool> isThere, string what, int seconds = 5)
    {
        string[] rows = [];
        for (var i = 0; i < seconds * 50; i++)
        {
            rows = Screen.Text.Split('\n');
            if (isThere(rows)) return rows;
            Thread.Sleep(20);
        }
        Assert.Fail($"{what} did not appear:\n{string.Join('\n', rows)}");
        return rows;
    }
    public string[] Until(string text) => Until(rows => rows.Any(r => r.Contains(text)), $"'{text}'");
    public string[] Gone(string text) => Until(rows => !rows.Any(r => r.Contains(text)), $"A screen without '{text}'");

    public (int X, int Y) Find(string text)
    {
        var rows = Until(text);
        var y = Array.FindIndex(rows, r => r.Contains(text));
        return (rows[y].IndexOf(text, StringComparison.Ordinal), y);
    }

    public void Click(string text, int right = 0)
    {
        var (x, y) = Find(text);
        Click(x + right, y);
    }
    public void Click(int x, int y, MouseButton button = MouseButton.Left)
    {
        Screen.Send(new MouseEvent(MouseKind.Move, x, y));
        Screen.Send(new MouseEvent(MouseKind.Down, x, y, button));
        Screen.Send(new MouseEvent(MouseKind.Up, x, y, button));
    }
    public void Press(Key key, KeyMods mods = KeyMods.None) => Screen.Send(new KeyEvent(key, "", mods));
    public void Type(string text) { foreach (var c in text) Screen.Send(new KeyEvent(Key.Char, c.ToString(), KeyMods.None)); }

    public void Dispose()
    {
        Program.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(10));
    }
}
