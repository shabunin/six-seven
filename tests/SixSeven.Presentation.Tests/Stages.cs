using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Portable;
using SkiaSharp;
using Clipboard = System.Windows.Clipboard;
using Native = Portable.Windows.Window;

namespace SixSeven.Presentation.Tests;

/// <summary>Windows on a thread and a desktop of their own, that are shown as a picture in a page.</summary>
public class Stages
{
    /// <summary>A stage with one window that has all of it, and somebody who works there from outside, as the user does from their desk.</summary>
    private sealed class Play : IDisposable
    {
        public StageThread Thread { get; }
        public Portable.Windows.Stage Stage => Thread.Stage;
        public Window Window { get; private set; } = null!;
        public List<string> Failed { get; } = [];

        public Play(Func<UIElement> page, int width = 600, int height = 400)
        {
            Thread = new("Play", width, height);
            Thread.Failed += e => { lock (Failed) Failed.Add(e.Message); };
            Do(() =>
            {
                Window = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Content = page() };
                Window.Show();
            });
            Rest();
        }

        public void Do(Action what) => Thread.Dispatcher.Invoke(what);
        public T Get<T>(Func<T> what) => Thread.Dispatcher.Invoke(what);
        /// <summary>Until all is done that is on its way there.</summary>
        public void Rest() { for (var i = 0; i < 2; i++) Thread.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle); }

        public (int X, int Y) Place(UIElement e, double? x, double? y) => Get(() =>
        {
            var p = e.PointToScreen(new(x ?? e.RenderSize.Width / 2, y ?? e.RenderSize.Height / 2));
            return ((int)p.X, (int)p.Y);
        });
        public void Click(UIElement on, int button = 0, double? x = null, double? y = null)
        {
            var (px, py) = Place(on, x, y);
            Stage.MoveMouse(px, py);
            Rest();
            Stage.PressMouse(button, true, px, py);
            Rest();
            Stage.PressMouse(button, false, px, py);
            Rest();
        }
        public void Drag(UIElement from, UIElement to)
        {
            var ((ax, ay), (bx, by)) = (Place(from, null, null), Place(to, null, null));
            Stage.MoveMouse(ax, ay);
            Stage.PressMouse(0, true, ax, ay);
            // A slow program hears only of the last of many moves, and that one may be beyond the thing already.
            for (var i = 1; i <= 4; i++) { Stage.MoveMouse(ax + 2 * i, ay + i); Rest(); }
            for (var i = 1; i <= 8; i++) { Stage.MoveMouse(ax + (bx - ax) * i / 8, ay + (by - ay) * i / 8); Rest(); }
            Stage.PressMouse(0, false, bx, by);
            Rest();
        }
        public void Type(string text)
        {
            foreach (var c in text)
            {
                Stage.PressKey(char.ToUpperInvariant(c), true);
                Stage.Type(c.ToString());
                Stage.PressKey(char.ToUpperInvariant(c), false);
            }
            Rest();
        }

        /// <summary>The colour of a point of the picture, as soon as it is the wanted one. The picture follows a little later.</summary>
        public void Shows(Color wanted, int x, int y) => Until(() => At(x, y) == wanted, () => $"{At(x, y)} instead of {wanted} at {x}, {y}");
        public Color At(int x, int y)
        {
            var now = Stage.Picture.Now;
            using var b = new SKBitmap(1, 1);
            using var c = new SKCanvas(b);
            c.Translate(-x, -y);
            if (now.Drawn is { } p) c.DrawPicture(p);
            var got = b.GetPixel(0, 0);
            return Color.FromArgb(got.Alpha, got.Red, got.Green, got.Blue);
        }

        public void Dispose()
        {
            Thread.End();
            Until(() => Thread.Over.IsCompleted, static () => "The thread does not end.");
            Assert.Empty(Failed);
        }
    }

    /// <summary>A keyboard has a left and a right Ctrl, and WPF asks for these. Whoever only says Ctrl means one of them.</summary>
    [Fact]
    public void TheGeneralKeysAreThoseOnTheLeft()
    {
        TextBox text = null!;
        using var play = new Play(() => text = new TextBox { Text = "old one" });
        play.Click(text);
        foreach (var (key, side) in new[] { (0x10, Key.LeftShift), (0x11, Key.LeftCtrl), (0x12, Key.LeftAlt) })
        {
            play.Stage.PressKey(key, true);
            play.Rest();
            Assert.True(play.Get(() => Keyboard.IsKeyDown(side)), $"{side}");
            play.Stage.PressKey(key, false);
            play.Rest();
            Assert.False(play.Get(() => Keyboard.IsKeyDown(side)), $"{side}");
        }
        play.Click(text);
        play.Stage.PressKey(0x11, true);
        play.Stage.PressKey('A', true);
        play.Stage.PressKey('A', false);
        play.Stage.PressKey(0x11, false);
        play.Type("new");
        Assert.Equal("new", play.Get(() => text.Text));
    }

    private static void Until(Func<bool> done, Func<string>? why = null)
    {
        for (var i = 0; i < 300; i++)
        {
            if (done()) return;
            Thread.Sleep(10);
        }
        Assert.Fail(why?.Invoke() ?? "It does not come.");
    }

    [Fact]
    public void TheUserKeepsTheMouseAndTheKeyboard()
    {
        TextBox mine = null!, there = null!;
        Robot robot = null!;
        var lost = 0;
        Program.Do(() =>
        {
            mine = new TextBox { Text = "" };
            robot = new Robot(mine);
            robot.Click(mine).Type("ab");
            mine.LostKeyboardFocus += (_, _) => lost++;
            robot.Window.Deactivated += (_, _) => lost++;
        });
        var before = Portable.Windows.Mouse.Position;
        var pressed = 0;
        Button button = null!;
        using (var play = new Play(() => new StackPanel { Children = { (there = new TextBox { Height = 30 }), (button = new Button { Content = "Press", Height = 30 }) } }))
        {
            play.Do(() => button.Click += (_, _) => pressed++);
            play.Click(there);
            play.Type("xyz");
            // The user goes on at the same time.
            Program.Do(() => robot.Type("cd"));
            play.Stage.PressKey(0xA0, true);
            play.Rest();
            Program.Do(() => Assert.False(Keyboard.IsKeyDown(Key.LeftShift)));
            play.Stage.PressKey(0xA0, false);
            play.Click(button);
            Assert.Equal(("xyz", 1, true), (play.Get(() => there.Text), pressed, play.Get(() => button.IsKeyboardFocused && play.Window.IsActive)));
            Assert.NotEqual(before, play.Stage.MouseAt);
        }
        Program.Do(() =>
        {
            Assert.Equal(("abcd", 0, true), (mine.Text, lost, mine.IsKeyboardFocused && robot.Window.IsActive));
            robot.Dispose();
        });
        Assert.Equal(before, Portable.Windows.Mouse.Position);
    }

    [Fact]
    public void AStageHasAnApplicationOfItsOwn()
    {
        var program = Program.Get(() =>
        {
            Application.Current.Resources["Ground of all"] = Brushes.Gold;
            Application.Current.Resources[typeof(Slider)] = new Style(typeof(Slider)) { Setters = { new Setter(FrameworkElement.TagProperty, "dressed") } };
            return Application.Current;
        });
        Border ground = null!, own = null!;
        Slider slider = null!;
        using (var play = new Play(() =>
        {
            Application.Current.Resources["Of the app"] = Brushes.Navy;
            ground = new Border { Height = 100 };
            ground.SetResourceReference(Border.BackgroundProperty, "Ground of all");
            own = new Border { Height = 100 };
            own.SetResourceReference(Border.BackgroundProperty, "Of the app");
            return new StackPanel { Children = { ground, own, (slider = new Slider()) } };
        }))
        {
            play.Do(() =>
            {
                Assert.NotSame(program, Application.Current);
                Assert.Same(play.Window, Application.Current.MainWindow);
                Assert.Equal(play.Window, Assert.Single(Application.Current.Windows.Cast<Window>()));
                Assert.Same(Brushes.Gold, Application.Current.FindResource("Ground of all"));
                Assert.Null(Application.Current.TryFindResource("Nothing"));
                Assert.Equal("dressed", slider.Tag);
            });
            play.Shows(Colors.Gold, 10, 10);
            play.Shows(Colors.Navy, 10, 110);
            // The user takes another theme.
            Program.Do(() =>
            {
                Assert.Same(program, Application.Current);
                Assert.Null(Application.Current.TryFindResource("Of the app"));
                Application.Current.Resources["Ground of all"] = Brushes.Teal;
            });
            play.Shows(Colors.Teal, 10, 10);
            // What an app does to end its program ends only this.
            play.Thread.Application.Dispatcher.Invoke(() => Application.Current.Shutdown());
            Until(() => play.Thread.Over.IsCompleted);
        }
        Program.Do(() =>
        {
            Assert.Same(program, Application.Current);
            Application.Current.Resources.Remove("Ground of all");
            Application.Current.Resources.Remove(typeof(Slider));
            using var after = new Robot(new Button { Content = "Still here" });
            Assert.True(after.Window.IsVisible);
        });
    }

    /// <summary>Whoever looks on sees the mouse of an agent, but not before it has been anywhere.</summary>
    [Fact]
    public void TheMouseIsSeenOnceItHasMoved()
    {
        Border page = null!;
        using var play = new Play(() => page = new Border { Background = Brushes.White });
        bool IsAt(int x, int y) => Enumerable.Range(2, 8).Any(n => play.At(x + n / 2, y + n) != Colors.Gold);
        play.Stage.ShowsMouse = true;
        play.Do(() => page.Background = Brushes.Gold);
        play.Shows(Colors.Gold, 300, 200);
        Assert.False(IsAt(0, 0));
        play.Stage.MoveMouse(100, 100);
        Until(() => IsAt(100, 100), static () => "The mouse is not seen.");
        Assert.False(IsAt(0, 0));
    }

    [Fact]
    public void AllWindowsOfAStageAreOnePicture()
    {
        ComboBox box = null!;
        Window? over = null;
        using var play = new Play(() => new Grid { Background = Brushes.White, Children = { (box = new ComboBox
        {
            VerticalAlignment = VerticalAlignment.Top, Height = 30, Items = { new Rectangle { Fill = Brushes.Red, Height = 40, Width = 500 }, new Rectangle { Fill = Brushes.Blue, Height = 40, Width = 500 } },
        }) } });
        play.Shows(Colors.White, 100, 100);
        play.Click(box);
        play.Shows(Colors.Blue, 100, 95);
        play.Click(play.Get(() => (Rectangle)box.Items[1]));
        play.Shows(Colors.White, 100, 95);
        Assert.Equal(1, play.Get(() => box.SelectedIndex));

        // A dialog stands before the page, with a frame.
        play.Thread.Dispatcher.BeginInvoke(() =>
        {
            over = new Window { Title = "Lamp", Content = new Border { Background = Brushes.Lime }, Width = 300, Height = 200, Owner = play.Window, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            over.ShowDialog();
        });
        play.Shows(Colors.Lime, 300, 220);
        play.Shows(Colors.White, 20, 380);
        Assert.False(play.Get(() => new WindowInteropHelper(play.Window).Handle is var h && Native.Find(h)!.IsEnabled));
        // The mouse closes it by its sign.
        var place = play.Get(() => Native.Find(new WindowInteropHelper(over!).Handle)!.Bounds);
        play.Stage.PressMouse(0, true, place.Right - 10, place.Top + 10);
        play.Stage.PressMouse(0, false, place.Right - 10, place.Top + 10);
        play.Shows(Colors.White, 300, 220);

        // One that has no room makes everything smaller.
        play.Thread.Dispatcher.BeginInvoke(() =>
        {
            over = new Window { Title = "Large", Content = new Border { Background = Brushes.Lime }, Width = 800, Height = 600, Left = 0, Top = 0, Owner = play.Window };
            over.ShowDialog();
        });
        play.Shows(Colors.Lime, 520, 380);
        Assert.InRange(play.Stage.FromView(300, 200).X, 440, 460);
        play.Do(() => over!.Close());
        play.Shows(Colors.White, 520, 380);
        Assert.Equal((300, 200), play.Stage.FromView(300, 200));
    }

    [Fact]
    public void AMessageOnAStageKeepsNobodyElseWaiting()
    {
        var answers = new List<MessageBoxResult>();
        Button button = null!;
        using var play = new Play(() => button = new Button { Content = "Delete" });
        play.Do(() => button.Click += (_, _) => answers.Add(MessageBox.Show("Delete all lamps?", "Gateway", MessageBoxButton.YesNo)));
        var at = play.Get(() => button.PointToScreen(new(20, 20)));
        play.Stage.PressMouse(0, true, (int)at.X, (int)at.Y);
        play.Stage.PressMouse(0, false, (int)at.X, (int)at.Y);
        Until(() => play.Stage.Windows.Length == 2);
        Assert.Equal("Gateway", play.Stage.Windows[0].Text);
        // The program goes on, and its own windows can be used.
        Program.Do(() =>
        {
            var clicks = 0;
            var b = new Button { Content = "Go on" };
            b.Click += (_, _) => clicks++;
            using var robot = new Robot(b);
            robot.Click(b);
            Assert.Equal(1, clicks);
        });
        Assert.Empty(answers);
        var yes = play.Get(() => Robot.All<Button>(Application.Current.Windows.Cast<Window>().Single(w => w.Title == "Gateway")).First());
        play.Click(yes);
        Until(() => answers.Count > 0);
        Assert.Equal(MessageBoxResult.Yes, Assert.Single(answers));
    }

    /// <summary>
    /// Many programs say that they are at work in a window on another thread, and close it when they are ready. They wait for both, and that
    /// window takes the place of theirs meanwhile.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public void AWindowOnAnotherThreadIsShownAndClosedByAThreadThatWaits(bool isOnStage)
    {
        void Work()
        {
            using var ready = new ManualResetEventSlim();
            var (window, desktop) = ((Window?)null, Portable.Windows.Desktop.Current);
            var thread = new Thread(() =>
            {
                if (isOnStage) desktop.Take();
                window = new() { Width = 100, Height = 60, Content = "Starting" };
                window.Show();
                window.Activate();
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true };
            Apartment.Set(thread, ApartmentState.STA);
            thread.Start();
            Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            window!.Dispatcher.Invoke(window.Close);
            window.Dispatcher.InvokeShutdown();
            Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        }
        if (!isOnStage) { Program.Do(() => { using var r = new Robot(new Border()); Work(); }); return; }
        using var play = new Play(() => new Border());
        play.Do(Work);
        play.Rest();
        // The keyboard is where it was before.
        Assert.Equal(play.Stage.First, play.Stage.Active);
    }

    /// <summary>A window that comes to the front tells the one that was there before. When both do that at once, each waits for the other.</summary>
    [Fact]
    public async System.Threading.Tasks.Task TwoThreadsSendToEachOtherAtTheSameTime()
    {
        const int kind = 0x8123, times = 2000;
        using var a = new Play(() => new Border());
        using var b = new Play(() => new Border());
        var heard = new int[2];
        nint Listen(Play p, int which) => p.Get(() =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(p.Window)!;
            source.AddHook((nint _, int message, nint w, nint _, ref bool isDone) =>
            {
                if (message != kind) return 0;
                heard[which]++;
                isDone = true;
                return w + 1;
            });
            return source.Handle;
        });
        var (first, second) = (Listen(a, 0), Listen(b, 1));
        System.Threading.Tasks.Task<bool> Send(Play p, nint to) => p.Thread.Dispatcher.InvokeAsync(() =>
        {
            for (var i = 0; i < times; i++) if (Native.Find(to)!.Send(kind, i, 0) != i + 1) return false;
            return true;
        }).Task;
        var all = System.Threading.Tasks.Task.WhenAll(Send(a, second), Send(b, first));
        Until(() => all.IsCompleted);
        Assert.All(await all, Assert.True);
        Assert.Equal((times, times), (heard[0], heard[1]));
    }

    [Fact]
    public void AStageThatHangsKeepsNobodyElseWaiting()
    {
        using var go = new ManualResetEventSlim();
        TextBox box = null!;
        var view = Program.Get(() => new StackPanel());
        using (var play = new Play(() => box = new TextBox()))
        {
            Assert.Equal(TimeSpan.Zero, play.Thread.Silence);
            play.Rest();
            play.Thread.Dispatcher.BeginInvoke(() => go.Wait());
            Until(() => play.Thread.Silence > TimeSpan.FromMilliseconds(150));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Program.Do(() =>
            {
                view.Children.Add(new StageView(play.Stage) { Width = 300, Height = 200 });
                using var robot = new Robot(view);
                play.Stage.PressKey(0x41, true);
                robot.Move(view);
                view.Children.Clear();
            });
            Assert.True(clock.ElapsedMilliseconds < 2000, clock.Elapsed.ToString());
            go.Set();
            Until(() => play.Thread.Silence == TimeSpan.Zero);
            // Made smaller while it could not hear of it, but not so small that nobody could work in it.
            Until(() => play.Get(() => box.ActualWidth) == 600);
        }
    }

    /// <summary>In a low or narrow view all is smaller, and the window has all of the view just the same.</summary>
    [Theory, InlineData(900, 200, 1800, 400), InlineData(280, 500, 560, 1000), InlineData(900, 500, 900, 500), InlineData(3000, 100, 3000, 400), InlineData(2000, 100, 2400, 400)]
    public void AViewIsUsedAsAWhole(int width, int height, int windowWidth, int windowHeight)
    {
        using var play = new Play(() => new Border { Background = Brushes.Orange }, width, height);
        Until(() => play.Get(() => (play.Window.ActualWidth, play.Window.ActualHeight)) == (windowWidth, windowHeight));
        play.Shows(Colors.Orange, 2, 2);
        // Only a very long one has something left.
        if (windowWidth * height == windowHeight * width) play.Shows(Colors.Orange, width - 2, height - 2);
    }

    [Fact]
    public void TheUserLooksOnAndTakesAStageOver()
    {
        TextBox box = null!, own = null!;
        Border ground = null!;
        StageView view = null!;
        Robot robot = null!;
        using var play = new Play(() => new DockPanel { Children = { Docked(box = new TextBox { Height = 30 }), (ground = new Border { Background = Brushes.Orange }) } });
        static UIElement Docked(UIElement e) { DockPanel.SetDock(e, Dock.Top); return e; }
        Program.Do(() =>
        {
            view = new StageView(play.Stage);
            own = new TextBox { Height = 40 };
            robot = new Robot(new DockPanel { Children = { Docked(own), view } });
        });
        // What is drawn there is seen here, at once and when it changes.
        Until(() => Program.Get(() => robot.At(view, 50, 100)) == Colors.Orange);
        play.Do(() => ground.Background = Brushes.Purple);
        Until(() => Program.Get(() => robot.At(view, 50, 100)) == Colors.Purple);
        // The view is lower than that, so everything is a little smaller there.
        Assert.Equal((321, 400), (Program.Get(() => (int)view.ActualHeight), play.Get(() => (int)play.Window.ActualHeight)));

        // Only looking on, the mouse of the user does nothing there.
        Program.Do(() => robot.Click(own).Type("a").Click(view, 50, 15).Type("b"));
        play.Rest();
        Assert.Equal(("", "ab"), (play.Get(() => box.Text), Program.Get(() => own.Text)));

        Program.Do(() =>
        {
            view.IsForUser = true;
            robot.Click(view, 50, 15).Type("cd");
        });
        play.Rest();
        Assert.Equal(("cd", "ab"), (play.Get(() => box.Text), Program.Get(() => own.Text)));
        var keys = 0;
        Program.Do(() =>
        {
            robot.Window.KeyDown += (_, e) => { if (e.Key is Key.Back or Key.A) keys++; };
            robot.Key(Robot.Back);
            robot.Hold(Robot.Ctrl, r => r.Key('A'));
            robot.Type("e");
        });
        play.Rest();
        // Ctrl+A has selected there, and the program around it has heard nothing of these keys.
        Assert.Equal(("e", 0), (play.Get(() => box.Text), keys));
        Program.Do(() =>
        {
            view.IsForUser = false;
            robot.Dispose();
        });
    }

    [Fact]
    public void ThingsAreDraggedOnAStage()
    {
        Border from = null!, to = null!;
        var got = "";
        using var play = new Play(() =>
        {
            from = new Border { Background = Brushes.Red, Height = 60 };
            from.MouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragDrop.DoDragDrop(from, "lamp 5", DragDropEffects.Move); };
            to = new Border { Background = Brushes.Green, Height = 60, AllowDrop = true, Margin = new(0, 40, 0, 0) };
            to.Drop += (_, e) => got += e.Data.GetData(DataFormats.Text);
            return new StackPanel { Children = { from, to } };
        });
        play.Drag(from, to);
        Until(() => got.Length > 0);
        Assert.Equal("lamp 5", got);
    }

    /// <summary>Whoever presses twice at one place for two reasons does not mean a double click.</summary>
    [Fact]
    public void TwoPressesOnAStageAreADoubleClickOnlyWhenTheyBelongTogether()
    {
        var clicks = new List<int>();
        Border place = null!;
        using var play = new Play(() =>
        {
            place = new Border { Background = Brushes.White };
            place.MouseLeftButtonDown += (_, e) => clicks.Add(e.ClickCount);
            return place;
        });
        var (x, y) = play.Place(place, null, null);
        foreach (var isNew in new[] { true, false, true, true, false })
        {
            play.Stage.PressMouse(0, true, x, y, isNew);
            play.Stage.PressMouse(0, false, x, y);
        }
        play.Rest();
        play.Do(() => Assert.Equal([1, 2, 1, 1, 2], clicks));
    }

    [Fact]
    public void AMenuOnAStageIsUsed()
    {
        Border ground = null!;
        MenuItem remove = null!;
        var removed = 0;
        using var play = new Play(() =>
        {
            remove = new MenuItem { Header = "Remove" };
            remove.Click += (_, _) => removed++;
            return ground = new Border { Background = Brushes.White, ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "Blink" }, remove } } };
        });
        play.Click(ground, 1);
        Until(() => play.Get(() => ground.ContextMenu.IsOpen && remove.IsVisible));
        play.Click(remove);
        Assert.Equal((1, false), (removed, play.Get(() => ground.ContextMenu.IsOpen)));
    }

    [Fact]
    public void AStageHasAClipboardOfItsOwn()
    {
        TextBox a = null!, b = null!;
        Program.Do(() => Clipboard.SetText("of the user"));
        using var play = new Play(() => new StackPanel { Children = { (a = new TextBox { Text = "of the app" }), (b = new TextBox()) } });
        play.Do(() =>
        {
            Assert.False(Clipboard.ContainsText());
            a.SelectAll();
            a.Copy();
            b.Paste();
        });
        Assert.Equal("of the app", play.Get(() => b.Text));
        Assert.Equal("of the user", Program.Get(Clipboard.GetText));
        play.Stage.IsForUser = true;
        play.Do(() => b.Clear());
        play.Do(() => b.Paste());
        Assert.Equal("of the user", play.Get(() => b.Text));
    }

    [Fact]
    public void WhatReachesOutOfAStageIsToldAndNotDone()
    {
        var told = new List<string>();
        using var play = new Play(() => new Border());
        play.Stage.KeptBack += told.Add;
        play.Do(() =>
        {
            Assert.False(new Microsoft.Win32.OpenFileDialog { Title = "Import lamps" }.ShowDialog());
            Portable.Windows.Host.Current.Open("https://example.com/manual");
            Assert.Equal(["PDF file"], Portable.Printing.Printers.All.Select(static p => p.Name));
        });
        Assert.Equal(["ask for a file", "open https://example.com/manual"], told);
    }

    /// <summary>The player of the system is played by a script here, so nothing is heard.</summary>
    [Fact]
    public void ASoundIsHeardOnlyWhenTheUserIsThere()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("stage-").FullName;
        var (sound, heard, player) = (System.IO.Path.Combine(folder, "bell.wav"), System.IO.Path.Combine(folder, "heard"), System.IO.Path.Combine(folder, OperatingSystem.IsMacOS() ? "afplay" : "pw-play"));
        File.WriteAllText(sound, "");
        File.WriteAllText(player, $"#!/bin/sh\necho \"$1\" >> '{heard}'\n");
        File.SetUnixFileMode(player, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var before = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", folder + ":" + before);
            using var play = new Play(() => new Border());
            play.Do(() => new System.Media.SoundPlayer(sound).PlaySync());
            Assert.False(File.Exists(heard));
            play.Stage.IsForUser = true;
            play.Do(() => new System.Media.SoundPlayer(sound).PlaySync());
            Assert.Equal(sound, File.ReadAllText(heard).Trim());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", before);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void FilesOnAStageAreOnlyThoseOfOneFolder()
    {
        var folder = Directory.CreateTempSubdirectory("stage-").FullName;
        try
        {
            var mine = Directory.CreateDirectory(System.IO.Path.Combine(folder, "mine")).FullName;
            File.WriteAllText(System.IO.Path.Combine(mine, "one.lamps"), "1");
            File.WriteAllText(System.IO.Path.Combine(folder, "secret.lamps"), "2");
            Directory.CreateDirectory(System.IO.Path.Combine(mine, "more"));
            using var play = new Play(() => new Border());
            play.Stage.Files = new(mine, p => p == mine || p.StartsWith(mine + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal));
            var d = play.Get(() => new Microsoft.Win32.OpenFileDialog { Title = "Import lamps", InitialDirectory = folder, Filter = "Lamps|*.lamps" });
            bool? done = null;
            play.Thread.Dispatcher.BeginInvoke(() => done = d.ShowDialog());
            Until(() => play.Stage.Windows.Length == 2);
            Window Files() => Application.Current.Windows.Cast<Window>().Single(static w => w.GetType().Name == "FileWindow");
            T The<T>(Func<T, bool> which) where T : FrameworkElement => play.Get(() => Robot.All<T>(Files()).First(which));
            void Name(string text) => play.Do(() => Robot.All<TextBox>(Files()).Last(static t => t.IsVisible && t.Name.Length == 0).Text = text);
            string[] Shown() => play.Get(() => Robot.All<ListViewItem>(Files()).Select(static i => i.Content.ToString()!).ToArray());
            Assert.Equal(["more", "one.lamps"], Shown());
            // There is no way out of it, neither up nor by a name.
            play.Click(The<Button>(static b => b.Content is "_Up"));
            Assert.Equal(["more", "one.lamps"], Shown());
            Name("../secret.lamps");
            var open = The<Button>(static b => b.Content is "_Open");
            var at = play.Get(() => open.PointToScreen(new(10, 10)));
            play.Stage.PressMouse(0, true, (int)at.X, (int)at.Y);
            play.Stage.PressMouse(0, false, (int)at.X, (int)at.Y);
            Until(() => play.Stage.Windows.Length == 3);
            Assert.Null(done);
            Window Message() => Application.Current.Windows.Cast<Window>().Single(w => w != play.Window && w.GetType().Name != "FileWindow");
            Assert.Contains($"Only files in the folder {mine} can be selected.", play.Get(() => Robot.All<TextBlock>(Message()).Select(static t => t.Text).ToArray()));
            var ok = play.Get(() => Robot.All<Button>(Message()).First());
            play.Click(ok);
            Until(() => play.Stage.Windows.Length == 2);
            Name("one.lamps");
            play.Click(open);
            Until(() => done != null);
            Assert.Equal((true, System.IO.Path.Combine(mine, "one.lamps")), (done, play.Get(() => d.FileName)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AStageGetsTheLookOfTheProgram()
    {
        Border ground = null!;
        var before = Portable.Look.Now;
        using var play = new Play(() =>
        {
            ground = new Border();
            ground.SetResourceReference(Border.BackgroundProperty, SystemColors.WindowBrushKey);
            return ground;
        });
        play.Shows(Colors.White, 50, 50);
        try
        {
            Program.Do(() => Portable.Look.Set(before with { Colours = new Dictionary<int, int> { [5] = 0x201000 } }));
            play.Shows(Color.FromRgb(0, 0x10, 0x20), 50, 50);
        }
        finally { Program.Do(() => Portable.Look.Set(before)); }
        play.Shows(Colors.White, 50, 50);
    }

    [Fact]
    public void ManyWindowsOnTwoThreadsShareTheResourcesOfTheProgram()
    {
        // Each thread is the first one to need some of them.
        Program.Do(() => Application.Current.Resources.MergedDictionaries.Add((ResourceDictionary)Robot.Markup(
            "<ResourceDictionary>" + string.Concat(Enumerable.Range(0, 200).Select(i =>
                $"<SolidColorBrush x:Key='B{i}' Color='#FF{i:X2}8040'/><Style x:Key='S{i}' TargetType='Border'><Setter Property='Background' Value='{{StaticResource B{i}}}'/></Style>")) + "</ResourceDictionary>")));
        static UIElement Page(int first)
        {
            var all = new WrapPanel();
            for (var i = 0; i < 200; i++)
            {
                var b = new Border { Width = 10, Height = 10 };
                b.SetResourceReference(FrameworkElement.StyleProperty, "S" + (first + i * 7) % 200);
                all.Children.Add(b);
            }
            return all;
        }
        using var play = new Play(() => new Border());
        var there = play.Thread.Dispatcher.InvokeAsync(() => { for (var n = 0; n < 10; n++) { play.Window.Content = Page(n); play.Window.UpdateLayout(); } });
        Program.Do(() =>
        {
            using var robot = new Robot(new Border());
            for (var n = 0; n < 10; n++) { robot.Window.Content = Page(200 - n); robot.Window.UpdateLayout(); }
            Assert.All(Robot.All<Border>((Visual)robot.Window.Content), static b => Assert.IsType<SolidColorBrush>(b.Background));
        });
        Until(() => there.Status == DispatcherOperationStatus.Completed);
        play.Do(() => Assert.All(Robot.All<Border>((Visual)play.Window.Content), static b => Assert.IsType<SolidColorBrush>(b.Background)));
        Program.Do(() => Application.Current.Resources.MergedDictionaries.RemoveAt(Application.Current.Resources.MergedDictionaries.Count - 1));
    }
}
