using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Path = System.IO.Path;

namespace SixSeven.Host.Tests;

// The themes: each opens all windows, can be read, and comes and goes while the windows are open.
public sealed partial class WindowTests
{
    public static TheoryData<string, string> EveryTheme()
    {
        var all = new TheoryData<string, string>();
        foreach (var skin in Skin.All)
            foreach (var shade in new[] { "", Taste.Dark }) all.Add(skin.Id, shade);
        return all;
    }

    /// <summary>What cannot be frozen belongs to the thread that asked for it first, and is of no use for the others. Windows of agents have threads of their own.</summary>
    [Fact]
    public void Nothing_in_a_theme_is_good_for_one_thread_only() => On(() =>
    {
        static IEnumerable<string> Tied(ResourceDictionary all) => all.MergedDictionaries.SelectMany(Tied).Concat(all.Keys.Cast<object>()
            .Where(k => all[k] is System.Windows.Threading.DispatcherObject and not (Style or FrameworkTemplate or Freezable { CanFreeze: true }) && ReferenceEquals(all[k], all[k])).Select(k => $"{k}"));
        foreach (var theme in new[] { "Workbench", "Terminal", "Aero2" })
            Assert.Empty(Tied(new() { Source = new($"/PresentationFramework.{theme};component/Themes/{theme}.NormalColor.xaml", UriKind.Relative) }));
    });

    private void Prefer(params (string Name, string Value)[] all)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "settings")).FullName;
        File.WriteAllText(Path.Combine(folder, "workbench.json"), JsonSerializer.Serialize(all.ToDictionary(a => a.Name, a => a.Value)));
    }

    /// <summary>What text cannot be read, and what names nobody knows.</summary>
    private sealed class Reader : TraceListener
    {
        private readonly HashSet<string> _found = [];
        public string Where { get; set; } = "";
        public IReadOnlyCollection<string> Found => _found;
        public string[] Known { get; init; } = [];

        public override void Write(string? message) { }
        // A style of the window is asked for before the element stands in it, and is found later. The names of the theme have to be there at once.
        public override void WriteLine(string? message) { if (message?.Contains("Resource not found", StringComparison.Ordinal) == true && !Known.Any(k => message.Contains($"'{k}'", StringComparison.Ordinal))) _found.Add($"{Where}: {message[..Math.Min(message.Length, 160)]}"); }

        public void Read(Visual top, string where)
        {
            Where = where;
            foreach (var t in Below(top).OfType<TextBlock>())
            {
                if (!t.IsVisible || !t.IsEnabled || t.ActualWidth < 1 || string.IsNullOrWhiteSpace(t.Text) || t.Foreground is not SolidColorBrush ink || ink.Color.A == 0 || IsScrolledAway(t)) continue;
                // Letters lose their feet where the room is lower than a line of them.
                if (System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(t) is { Bounds: { Height: > 0 } room } && room.Height < t.FontSize * 1.15) _found.Add($"{where}: \"{t.Text}\" has a height of {room.Height:0.#} for letters of {t.FontSize} in {Owner(t)}");
                if (IsFaded(t)) continue;
                var on = GroundOf(t, top).ToArray();
                if (on.Length == 0) continue;
                var least = on.Min(g => Skin.Contrast(ink.Color, g));
                if (least < Skin.Readable) _found.Add($"{where}: \"{t.Text[..Math.Min(t.Text.Length, 30)]}\" {Theme.Write(ink.Color)} on {string.Join("/", on.Select(Theme.Write))} = {least:0.0} in {Owner(t)}");
            }
            // Of an icon one colour at least has to stand out from the ground.
            foreach (var g in Below(top).OfType<Glyph>())
            {
                if (!g.IsVisible || !g.IsEnabled || g.ActualWidth < 1 || g.Child is not Image { Source: DrawingImage { Drawing: DrawingGroup lines } } || IsScrolledAway(g) || IsFaded(g)) continue;
                var inks = lines.Children.OfType<GeometryDrawing>().Select(l => l.Pen?.Brush).OfType<SolidColorBrush>().Select(b => b.Color).Distinct().ToArray();
                var on = GroundOf(g, top).ToArray();
                if (inks.Length == 0 || on.Length == 0) continue;
                var best = inks.Max(i => on.Min(o => Skin.Contrast(i, o)));
                if (best < (TableGrid.Around<ToolButton>(g) is { IsOn: true } or { IsPressed: true } ? 2 : Skin.Visible)) _found.Add($"{where}: the icon {typeof(Icons).GetProperties().FirstOrDefault(p => p.GetValue(null) == g.Source)?.Name ?? "of an app"} {string.Join("/", inks.Select(Theme.Write))} on {string.Join("/", on.Select(Theme.Write))} = {best:0.0} in {Owner(g)}");
            }
        }

        /// <summary>Faded things are off, and nobody has to read them.</summary>
        private static bool IsFaded(DependencyObject what)
        {
            var clear = 1.0;
            for (DependencyObject? up = what; up is Visual; up = VisualTreeHelper.GetParent(up)) clear *= (up as UIElement)?.Opacity ?? 1;
            return clear < 0.95;
        }

        /// <summary>Whether nothing of a text is seen, because its list shows other rows now.</summary>
        private static bool IsScrolledAway(FrameworkElement t)
        {
            for (var up = VisualTreeHelper.GetParent(t); up != null; up = VisualTreeHelper.GetParent(up))
                if (up is ScrollContentPresenter p && Rect.Intersect(new(p.RenderSize), new(t.TranslatePoint(default, p), t.RenderSize)) is var seen && (seen.IsEmpty || seen.Width < 1 || seen.Height < 1)) return true;
            return false;
        }

        private static string Owner(DependencyObject t)
        {
            var names = new List<string>();
            for (var up = VisualTreeHelper.GetParent(t); up != null && names.Count < 3; up = VisualTreeHelper.GetParent(up)) if (up is Control c) names.Add(c.GetType().Name + (c.Name.Length > 0 ? "." + c.Name : ""));
            return string.Join(" < ", names);
        }

        private static Brush? Fill(DependencyObject o) => o switch
        {
            Border b => b.Background, Relief r => r.Background, Panel p => p.Background, Shape s => s.Fill, _ => null
        };

        /// <summary>The colours of what lies right under the middle of a text. A gradient has several.</summary>
        private static IEnumerable<Color> GroundOf(FrameworkElement t, Visual top)
        {
            var over = new List<Color>();
            var middle = new Point(t.ActualWidth / 2, t.ActualHeight / 2);
            IEnumerable<Color>? Take(DependencyObject o)
            {
                var all = Skin.Middle(Fill(o));
                if (all.Length == 0) return null;
                if (all.Length == 1 && all[0].A < 255) { if (all[0].A > 0) over.Add(all[0]); return null; }
                return all.Where(c => c.A > 128);
            }
            // What was drawn before it, and covers this point.
            IEnumerable<Color>? Under(DependencyObject o)
            {
                if (o is not FrameworkElement { IsVisible: true } e) return null;
                Point at;
                try { at = t.TranslatePoint(middle, e); } catch (InvalidOperationException) { return null; }
                var isIn = new Rect(e.RenderSize).Contains(at);
                // Rows can be wider than the list, and nothing of them is seen beside it.
                if (!isIn && (e is ScrollContentPresenter || e.ClipToBounds)) return null;
                for (var i = VisualTreeHelper.GetChildrenCount(o) - 1; i >= 0; i--) if (Under(VisualTreeHelper.GetChild(o, i)) is { } deeper) return deeper;
                return isIn ? Take(o) : null;
            }
            IEnumerable<Color> Mixed(IEnumerable<Color> ground) => ground.Select(g => Enumerable.Reverse(over).Aggregate(g, (below, c) => Skin.Mix(below, Color.FromRgb(c.R, c.G, c.B), c.A / 255.0)));
            DependencyObject from = t;
            for (var up = VisualTreeHelper.GetParent(t); up != null; from = up, up = VisualTreeHelper.GetParent(up))
            {
                var n = 0;
                while (n < VisualTreeHelper.GetChildrenCount(up) && VisualTreeHelper.GetChild(up, n) != from) n++;
                for (var i = n - 1; i >= 0; i--) if (Under(VisualTreeHelper.GetChild(up, i)) is { } beside) return Mixed(beside);
                if (Take(up) is { } own) return Mixed(own);
            }
            return top is Window { Background: SolidColorBrush w } ? Mixed([w.Color]) : [];
        }
    }

    private void Reading(string name, Action<Action<Visual, string>> walk)
    {
        var reader = new Reader { Known = [.. _window.Resources.Keys.OfType<string>(), .. _window.Resources.MergedDictionaries.SelectMany(d => d.Keys.OfType<string>())] };
        PresentationTraceSources.Refresh();
        PresentationTraceSources.ResourceDictionarySource.Switch.Level = SourceLevels.Warning;
        PresentationTraceSources.ResourceDictionarySource.Listeners.Add(reader);
        try { walk((what, where) => { Keep(what, $"{name}-{where}"); reader.Read(what, where); }); }
        finally { PresentationTraceSources.ResourceDictionarySource.Listeners.Remove(reader); }
        if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_READS") is { Length: > 0 } file) File.AppendAllLines(file, reader.Found.Select(f => $"{name} | {f}"));
        Assert.True(reader.Found.Count == 0, string.Join("\n", reader.Found.Take(40)));
    }

    private static string NameOf(string skin, string shade) => $"{(skin.Length == 0 ? "workbench" : skin)}{(shade.Length == 0 ? "" : "-" + shade)}";

    [Theory, MemberData(nameof(EveryTheme))]
    public void Every_theme_opens_the_main_window_with_all_its_panels(string skin, string shade)
    {
        Prefer(("Theme", skin), ("Shade", shade));
        With(() =>
        {
            Assert.Equal((skin, shade == Taste.Dark), (Theme.Skin.Id, Theme.IsDark));
            Reading(NameOf(skin, shade), WalkMain);
            Assert.DoesNotContain(Logged, l => l.StartsWith("ERROR", StringComparison.Ordinal));
        }, 240);
    }

    [Theory, MemberData(nameof(EveryTheme))]
    public void Every_theme_opens_all_other_windows(string skin, string shade)
    {
        Prefer(("Theme", skin), ("Shade", shade));
        With(() =>
        {
            Reading(NameOf(skin, shade), seen => WalkDialogs((what, name) =>
            {
                seen(what, name);
                if (what is not Window w) return;
                // A window that ends within a point has a dark line at its edge.
                Assert.Equal((Math.Round(w.ActualWidth), Math.Round(w.ActualHeight)), (w.ActualWidth, w.ActualHeight));
                // Nothing else tells where a list ends.
                if (w is DialogWindow) Assert.All(Below(w).OfType<ListView>().Where(l => l.IsVisible), l => Assert.Equal(new(1), l.BorderThickness));
            }));
            Assert.DoesNotContain(Logged, l => l.StartsWith("ERROR", StringComparison.Ordinal));
        }, 240);
    }

    /// <summary>The colours of all themes with all ready accents, and with some that nobody would offer.</summary>
    [Fact]
    public void Text_can_be_read_in_every_theme_with_every_accent()
    {
        Color[] odd = [Colors.White, Colors.Black, Colors.Yellow, Colors.Blue, Colors.Gray, Color.FromRgb(0x77, 0x77, 0x77), Colors.Lime];
        var bad = new List<string>();
        foreach (var skin in Skin.All)
            foreach (var isDark in new[] { false, true })
                foreach (var accent in Skin.Accents.Select(a => a.Color).Concat(odd).Cast<Color?>().Append(null))
                {
                    var all = skin.Colours(isDark, accent);
                    var seen = skin.SeenIn(all, isDark);
                    foreach (var (inks, grounds) in Skin.Reads)
                        foreach (var ink in inks)
                            foreach (var ground in grounds)
                                if (seen(ground).Min(g => Skin.Contrast(all[ink], g)) is var c && c < Skin.Readable) bad.Add($"{NameOf(skin.Id, isDark ? "dark" : "")} {accent}: {ink} on {ground} = {c:0.00}");
                    foreach (var (inks, grounds, least) in Skin.Sees)
                        foreach (var ink in inks)
                            foreach (var ground in grounds)
                                if ((ground != "PageTabOn" || !skin.IsTabStrong(all, isDark)) && seen(ground).Min(g => Skin.Contrast(all[ink], g)) is var c && c < least) bad.Add($"{NameOf(skin.Id, isDark ? "dark" : "")} {accent}: {ink} is not seen on {ground} = {c:0.00}");
                    // A line of the accent and the frames of fields have to be seen, not read.
                    if (Skin.Contrast(all["AccentLine"], all["Page"]) < 3) bad.Add($"{skin.Id} {accent}: the line of the accent");
                    // What the user has chosen for the telegrams.
                    foreach (var mark in new[] { "#F6B9AE", "#FAD7CD", "#FFF0A8", "#E2E2E2", "#D5EFC9", "#CFE4FA", "#E6D7F5", "#000080", "#FFFFFF" })
                        if (Skin.Contrast(all["Text"], Skin.Under((Color)ColorConverter.ConvertFromString(mark), all)) < Skin.Readable) bad.Add($"{skin.Id} {isDark}: a telegram on {mark}");
                }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(40)));
        foreach (var (_, color) in Skin.Accents) Assert.True(Skin.Contrast(Skin.On(color), color) >= Skin.Readable);
        Assert.Equal((Colors.White, Colors.Black), (Skin.On(Colors.Navy), Skin.On(Colors.Yellow)));
    }

    /// <summary>No theme is an exception: each has two sides and takes any accent. Beside its own one all is as it was mixed.</summary>
    [Fact]
    public void Every_theme_is_light_and_dark_and_takes_an_accent()
    {
        foreach (var skin in Skin.All)
        {
            Assert.True(Skin.Bright(skin.Colours(false)["Page"]) > 0.5 && Skin.Bright(skin.Colours(true)["Page"]) < 0.05, skin.Id);
            foreach (var isDark in new[] { false, true })
            {
                var own = skin.Colours(isDark);
                Assert.Equal(own, skin.Colours(isDark, skin.OwnAccent));
                Assert.NotEqual(own["AccentLine"], skin.Colours(isDark, Color.FromRgb(0x0B, 0x74, 0x78))["AccentLine"]);
            }
            (string Name, Color Color)[] choices = [.. skin.Choices];
            Assert.Equal(skin.OwnAccent, choices[0].Color);
            Assert.True(choices.Length >= Skin.Accents.Length && choices.DistinctBy(c => c.Color).Count() == choices.Length && choices.DistinctBy(c => c.Name).Count() == choices.Length, skin.Id);
        }
    }

    /// <summary>It was three themes once: blue, olive and silver.</summary>
    [Theory]
    [InlineData("harbour-blue", "", true)]
    [InlineData("harbour-olive", "#66753F", true)]
    [InlineData("harbour-silver", "#5F6080", false)]
    public void Harbour_is_one_theme_and_its_accent_makes_the_difference(string then, string accent, bool isWarm)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "then")).FullName;
        File.WriteAllText(Path.Combine(folder, "workbench.json"), $$"""{ "Theme": "{{then}}", "Shade": "dark", "Accent": "#C94D08" }""");
        var now = Preferences.Load(folder);
        Assert.Equal(("harbour", "dark", accent), (now.Theme, now.Shade, now.Accent));

        var skin = Skin.By("harbour");
        var (all, own) = (skin.Colours(false, Theme.Read(accent)), skin.Colours(false));
        // The beige becomes a cool grey beside silver only.
        Assert.Equal(isWarm, all["Panel"].R > all["Panel"].B);
        // The bar goes with the accent. The line on a tab, the button that closes and the ticks do not.
        Assert.Equal(accent.Length == 0, all["Top"] == own["Top"]);
        foreach (var name in new[] { "TabCap", "WinClose", "TickInk", "Tip" }) Assert.Equal(own[name], all[name]);
    }

    private static void Wear(string skin, string shade = "", string accent = "", string size = "")
    {
        var p = Preferences.Current;
        (p.Theme, p.Shade, p.Accent, p.TextSize) = (skin, shade, accent, size);
        p.Save();
        Settle();
    }

    [Fact]
    public void A_switch_keeps_all_that_is_open_chosen_and_typed() => With(() =>
    {
        Open();
        Select("1.1.2");
        var (_, page, app) = StartApp();
        var ended = Ended;
        var topology = _window.OpenPanel("Topology", Dock.Top);
        var groups = _window.OpenPanel("Group Addresses", Dock.Top);
        _window.FloatOrDock(groups);
        Settle();
        var window = groups.Floating!;
        // A panel that is closed now has to come back in the looks of then.
        var closed = _window.OpenPanel("Trades", Dock.Top);
        _window.RemovePanel(closed);
        Select("1.1.2");
        _window.FindRows.Focus();
        Type("Ch");
        Settle(300);
        var (panels, tables, rows) = (_window.WorkPanels.ToArray(), _window.Table.Columns.Count, _window.Table.Items.Count);
        var ground = ((SolidColorBrush)_frame.FindResource("Theme.Page")).Color;
        foreach (var skin in Skin.All)
            foreach (var shade in new[] { "", Taste.Dark })
            {
                Wear(skin.Id, shade, "#1F66B5", skin.Id.Length == 0 ? "large" : "");
                Assert.Equal((skin.Id, shade.Length > 0), (Theme.Skin.Id, Theme.IsDark));
                Assert.Equal(panels, _window.WorkPanels);
                Assert.True(window.IsVisible);
                Assert.Same(window, groups.Floating);
                Assert.True(page.IsShown);
                Assert.Equal(ended, Ended);
                Assert.Equal("Ch", _window.FindRows.Text);
                Assert.True(_window.FindRows.IsKeyboardFocusWithin);
                Assert.Equal((tables, rows), (_window.Table.Columns.Count, _window.Table.Items.Count));
                Assert.StartsWith("1.1.2", ((ProjectNode)_window.Tree.SelectedItem).Text);
                // All windows went along, the floating one too.
                var page_ = ((SolidColorBrush)window.FindResource("Theme.Page")).Color;
                Assert.Equal(Theme.Colours["Page"], page_);
                var reader = new Reader();
                reader.Read(_frame, "main");
                reader.Read(window, "floating");
                Assert.True(reader.Found.Count == 0, $"{NameOf(skin.Id, shade)}:\n" + string.Join("\n", reader.Found.Take(20)));
            }
        Assert.NotEqual(ground, ((SolidColorBrush)_frame.FindResource("Theme.Panel")).Color);
        Wear("");
        Assert.Equal(ground, ((SolidColorBrush)_frame.FindResource("Theme.Page")).Color);
        var again = _window.OpenPanel("Trades", Dock.Top);
        Settle();
        Assert.True(again.Body.IsVisible);
        Assert.DoesNotContain(Logged, l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }, 240);

    [Fact]
    public void A_switch_leaves_the_keyboard_in_the_table() => With(() =>
    {
        Open();
        Select("1.1.2");
        Click(Below(Below(_window.Table).OfType<DataGridRow>().ElementAt(1)).OfType<DataGridCell>().ElementAt(1));
        Settle();
        var chosen = Assert.Single(_window.Selection);
        Assert.IsAssignableFrom<ComObjectInstanceRef>(chosen);
        foreach (var skin in Skin.All)
        {
            Wear(skin.Id);
            Assert.True(_window.Table.IsKeyboardFocusWithin, $"{skin.Name}: the keyboard went to {Keyboard.FocusedElement}");
            Assert.Same(chosen, Assert.Single(_window.Selection));
            Assert.StartsWith("Group object", _window.PropertiesTitle.Text);
        }
        // The window for the settings has the keyboard while somebody tries the themes, and gives it back.
        InWindow<SettingsWindow>(() => new SettingsWindow(_frame, _window).ShowDialog(), settings =>
        {
            settings.Sections.SelectedIndex = 1;
            Settle();
            var themes = Below(settings).OfType<ListBox>().First(l => l.Name == "Themes");
            themes.Focus();
            foreach (var i in new[] { 0, 3, 5 })
            {
                themes.SelectedIndex = i;
                Settle();
                Assert.True(settings.IsKeyboardFocusWithin);
            }
            settings.Close();
        });
        Settle();
        Assert.True(_window.Table.IsKeyboardFocusWithin, $"The keyboard went to {Keyboard.FocusedElement}");
        Assert.Same(chosen, Assert.Single(_window.Selection));
    });

    [Theory, MemberData(nameof(EveryTheme))]
    public void Scripts_follows_the_theme_while_a_script_runs(string skin, string shade) => WithScripts((panel, editor) =>
    {
        Write(editor, "// Лампы\nconst g = project.addGroup(\"9\", \"Nine\");\nlog(\"after\");\n");
        ClickAt(editor.PointToScreen(new Point(200, 46)));
        Chord(F9Key);
        var ui = (FrameworkElement)panel.App!.UI!;
        var strip = (TextBlock)ui.FindName("StripText");
        var (during, changed) = ("", false);
        Exception? error = null;
        // While the script waits at the line, as when somebody opens the settings then.
        editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle, () =>
        {
            try
            {
                var (was, text) = (strip.Text, TextOf(editor));
                Wear(skin, shade);
                during = _window.Model!.File.Data.ToString();
                Assert.Equal((was, text), (strip.Text, TextOf(editor)));
                Assert.True(panel.IsOpen);
                Keep(_frame, $"{NameOf(skin, shade)}-scripts");
                var reader = new Reader();
                reader.Read(ui, "scripts");
                Assert.True(reader.Found.Count == 0, string.Join("\n", reader.Found.Take(20)));
                changed = true;
            }
            catch (Exception e) { error = e; }
            finally { Press(F5Key); }
        });
        Press(F5Key);
        Settle(300);
        Assert.Null(error);
        Assert.True(changed);
        Assert.Contains("Nine", during);
        // It went on to its end. It was only tried, so the project is as it was.
        Assert.DoesNotContain("stopped", strip.Text, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("1 change in ", strip.Text);
        Assert.DoesNotContain("Nine", _window.Model!.File.Data.ToString());
        // The search comes with the editor, and has to look like the rest.
        editor.Focus();
        Press('F', true);
        Settle(300);
        Write((FrameworkElement)System.Windows.Input.Keyboard.FocusedElement, "Nine");
        Settle();
        Keep(_frame, $"{NameOf(skin, shade)}-scripts-find");
        var box = Assert.IsAssignableFrom<TextBox>(System.Windows.Input.Keyboard.FocusedElement);
        Assert.Equal("Nine", box.Text);
        var search = new Reader();
        search.Read(ui, "search");
        Assert.True(search.Found.Count == 0, string.Join("\n", search.Found.Take(20)));
        Assert.True(Skin.Contrast(((SolidColorBrush)box.Foreground).Color, ((SolidColorBrush)box.Background).Color) >= Skin.Readable, $"{box.Foreground} on {box.Background}");
        // Its frame goes with the theme, also when that changes while it is open.
        DependencyObject panelOfSearch = box;
        while (panelOfSearch.GetType().Name != "SearchPanel") panelOfSearch = VisualTreeHelper.GetParent(panelOfSearch);
        Color Frame() => ((SolidColorBrush)((Border)VisualTreeHelper.GetChild(panelOfSearch, 0)).BorderBrush).Color;
        Color Edge() => ((SolidColorBrush)_frame.FindResource("Theme.Edge")).Color;
        Assert.Equal(Edge(), Frame());
        Wear(skin == "pearl" ? "ridge" : "pearl");
        Settle();
        Assert.Equal(Edge(), Frame());
    });

    [Fact]
    public void Work_on_the_bus_goes_on_while_the_theme_changes() => WithBus((bus, at) =>
    {
        var root = _window.Model!.Root;
        var states = new List<string>();
        _window.Model.Project.OnOnlineOperationsEvent += (_, e) => { if (e is OnlineOperationStateChangedEventArgs s) states.Add($"{s.State}"); };
        // One question is lost and asked once more, which takes some seconds.
        (bus.Devices[0].Hears, bus.Devices[0].Deaf) = (2, 1);
        root.ReadDeviceInfo(_window.Model.Project.DefaultInstallation.AllDevices.Of<Device>().OrderBy(d => d.Address).First(), false);
        Until(() => states.Contains("Running"));
        var lines = Telegrams.Lines.Count;
        foreach (var (skin, shade) in new[] { ("ridge", ""), ("pearl", Taste.Dark), ("", Taste.Dark) }) Wear(skin, shade);
        Until(() => states.Count == 3, 1500);
        Assert.Equal(["Waiting", "Running", "Finished"], states);
        Assert.True(_window.Bus.Info.IsOn);
        Assert.True(Telegrams.Lines.Count >= lines);
        foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w.Owner == _frame).ToList()) w.Close();
    });

    [Fact]
    public void The_choice_survives_a_restart_and_a_broken_file_gives_the_usual_looks()
    {
        // The settings stay in memory as long as the program runs. Those of another folder take their place.
        void Restart() => Preferences.Load(Path.Combine(_folder, "elsewhere"));
        With(() => Wear("pearl", Taste.Dark, "#0B7478", "small"));
        Restart();
        With(() =>
        {
            Assert.Equal(("pearl", true, 0.92), (Theme.Skin.Id, Theme.IsDark, Looks.Scale));
            Assert.Equal(Color.FromRgb(0x0B, 0x74, 0x78), Theme.Colours["Accent"]);
        });
        Restart();
        File.WriteAllText(Path.Combine(_folder, "settings", "workbench.json"), "{ \"Theme\": \"pearl\", ");
        With(() => Assert.Equal(("", false, 1.0, Skin.Orange), (Theme.Skin.Id, Theme.IsDark, Looks.Scale, Theme.Colours["Accent"])));
        // Names that nobody knows, and values that are none.
        Restart();
        Prefer(("Theme", "neon"), ("Shade", "pink"), ("Accent", "blue"), ("TextSize", "huge"));
        With(() => Assert.Equal(("", false, 1.0, Skin.Orange), (Theme.Skin.Id, Theme.IsDark, Looks.Scale, Theme.Colours["Accent"])));
    }

    [Fact]
    public void An_app_can_stay_light_alone() => With(() =>
    {
        Open();
        Wear("", Taste.Dark);
        var (app, page, _) = StartApp();
        static Color Of(FrameworkElement e, object name) => ((SolidColorBrush)e.FindResource(name)).Color;
        var dark = Theme.Colours["Page"];
        Assert.Equal(dark, Of(page.UI!, "Theme.Page"));
        Preferences.Current.LightApps.Add(app.AppId);
        Preferences.Current.Save();
        Settle();
        foreach (object name in new object[] { "Theme.Page", SystemColors.WindowBrushKey }) Assert.Equal(Colors.White, Of(page.UI!, name));
        Assert.Equal(dark, Of(_window, "Theme.Page"));
        var reader = new Reader();
        reader.Read(_frame, "light app");
        Assert.True(reader.Found.Count == 0, string.Join("\n", reader.Found.Take(20)));
        CaptureDemo(_frame, "app-light");
        // In a light theme there is nothing to do, and taken off the list it goes with the others.
        Wear("");
        Assert.Equal(Colors.White, Of(page.UI!, "Theme.Page"));
        Wear("", Taste.Dark);
        Assert.Equal(Colors.White, Of(page.UI!, "Theme.Page"));
        Preferences.Current.LightApps.Clear();
        Preferences.Current.Save();
        Settle();
        Assert.Equal(dark, Of(page.UI!, "Theme.Page"));
    });

    [Theory]
    [InlineData("small")]
    [InlineData("large")]
    public void Text_of_another_size_is_not_cut_off(string size)
    {
        Prefer(("TextSize", size));
        var cut = new List<string>();
        void Look(Visual top, string where)
        {
            Keep(top, $"{size}-{where}");
            foreach (var t in Below(top).OfType<TextBlock>())
            {
                if (!t.IsVisible || t.ActualWidth < 1 || t.Text.Length == 0 || System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(t) is not { Bounds: var room }) continue;
                DependencyObject up = t;
                while (up is not (null or System.Windows.Controls.Primitives.DataGridColumnHeader or TabItem)) up = VisualTreeHelper.GetParent(up);
                // A tab without a height is not there for the eyes.
                if (up is TabItem { Height: 0 }) continue;
                // The lines of some fonts are a little lower than that, and a line has a whole number of points.
                if (room.Height < Math.Floor(t.FontSize * Math.Min(1.15, t.FontFamily.LineSpacing))) cut.Add($"{where}: \"{t.Text}\" has a height of {room.Height:0.#} for letters of {t.FontSize}");
                // A heading of a table has to be read to its end.
                if (up is System.Windows.Controls.Primitives.DataGridColumnHeader && room.Width < t.DesiredSize.Width - t.Margin.Left - t.Margin.Right - 0.5) cut.Add($"{where}: the heading \"{t.Text}\" has a width of {room.Width:0.#}");
            }
        }
        With(() => { WalkMain(Look); }, 240);
        With(() => { WalkDialogs(Look); }, 240);
        Assert.True(cut.Count == 0, string.Join("\n", cut.Distinct().Take(40)));
    }

    [Fact]
    public void The_text_grows_while_the_windows_are_open() => With(() =>
    {
        Open();
        Select("1.1.2");
        var node = Below(_window.Tree).OfType<TextBlock>().First(t => t.Text.StartsWith("1.1.2", StringComparison.Ordinal));
        var (row, letters, head) = (Up<TreeViewItem>(node).ActualHeight, node.FontSize, _window.Table.Columns[1].ActualWidth);
        Wear("", size: "large");
        node = Below(_window.Tree).OfType<TextBlock>().First(t => t.Text.StartsWith("1.1.2", StringComparison.Ordinal));
        Assert.Equal((12, 15), (letters, node.FontSize));
        Assert.True(Up<TreeViewItem>(node).ActualHeight >= row * 1.15);
        Assert.True(_window.Table.Columns[1].ActualWidth > head);
        Wear("");
        node = Below(_window.Tree).OfType<TextBlock>().First(t => t.Text.StartsWith("1.1.2", StringComparison.Ordinal));
        Assert.Equal((letters, row), (node.FontSize, Up<TreeViewItem>(node).ActualHeight));

        static T Up<T>(DependencyObject of) where T : DependencyObject { while (of is not T) of = VisualTreeHelper.GetParent(of); return (T)of; }
    });

    /// <summary>Names in other alphabets have all their letters, with nothing cut off, in the interface and in code.</summary>
    [Theory, MemberData(nameof(EveryTheme))]
    public void Every_theme_shows_all_alphabets(string skin, string shade)
    {
        Prefer(("Theme", skin), ("Shade", shade));
        With(() =>
        {
            Assert.Equal((skin, shade == Taste.Dark), (Theme.Skin.Id, Theme.IsDark));
            string[] names = ["Küche Straße ÄÖÜß", "Кухня Ёжик Щётка", "Їжак Ґанок Єдність", "Łódź Źdźbło", "Čeština Řeřicha", "Ελληνικά Φως", "İstanbul Ğüş", "Tiếng Việt"];
            Open();
            var devices = _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().ToList();
            var groups = _window.Model.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().ToList();
            Reading(NameOf(skin, shade) + "-alphabets", see =>
            {
                for (var i = 0; i < names.Length; i += 2)
                {
                    (devices[0].Name, devices[1].Name, devices[0].Description) = (names[i], names[i + 1], names[i + 1]);
                    (groups[0].Name, groups[1].Name) = (names[i], names[i + 1]);
                    Select("1.1");
                    Settle();
                    foreach (var name in names[i..(i + 2)]) Assert.Contains(Below(_window.Table).OfType<TextBlock>(), t => t.IsVisible && t.Text == name);
                    see(_frame, $"{i}");
                    foreach (var t in Below(_frame).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Any(c => c > 127))) Assert.True(HasAllLetters(t), $"{t.Text} in {t.FontFamily.Source}");
                    // The same in the font for code.
                    var code = new TextBlock { Text = names[i] + names[i + 1] };
                    code.SetResourceReference(TextBlock.FontFamilyProperty, "Theme.CodeFont");
                    var window = new Window { Content = code, Width = 500, Height = 90 };
                    window.Show();
                    Settle();
                    var all = HasAllLetters(code);
                    window.Close();
                    Assert.True(all, $"{code.Text} in {code.FontFamily.Source}");
                }
            });
        });
    }

    /// <summary>A letter that no font has is drawn as an empty box, which is the first glyph of a font.</summary>
    private static bool HasAllLetters(Visual of)
    {
        static IEnumerable<GlyphRun> Runs(Drawing? d) => d switch { DrawingGroup g => g.Children.SelectMany(Runs), GlyphRunDrawing { GlyphRun: { } r } => [r], _ => [] };
        var runs = Runs(VisualTreeHelper.GetDrawing(of)).ToList();
        return runs.Count > 0 && runs.All(r => !r.GlyphIndices.Contains((ushort)0));
    }

    /// <summary>The rows of the tree do not ask WPF for the names of the theme. They have its colours all the same, and get the new ones.</summary>
    [Fact]
    public void The_rows_of_the_tree_follow_the_theme() => With(() =>
    {
        Open();
        Select("1.1");
        void Check()
        {
            Settle();
            Brush Of(string name) => (Brush)_window.FindResource("Theme." + name);
            var rows = Below(_window.Tree).OfType<TreeViewItem>().ToList();
            var chosen = Assert.Single(rows, r => r.IsSelected);
            Assert.Contains(((Border)chosen.Template.FindName("PART_Header", chosen)).Background, new[] { Of("Mark"), Of("MarkIdle") });
            Assert.All(rows, r => Assert.Equal(Of("Text"), r.Foreground));
            Assert.All(rows, r => Assert.True(((Border)r.Template.FindName("PART_Header", r)).ActualHeight >= (double)_window.FindResource("Theme.RowHeight")));
            // How many things a folder has found stands on a ground of its own.
            var folder = rows.First(r => r.DataContext is ProjectNode { Count: > 0 });
            var number = Below(folder).OfType<RowNote>().First(n => n.IsNumber);
            var ground = Assert.IsType<Border>(number.Child);
            Assert.Equal((Of("Track"), (CornerRadius)_window.FindResource("Theme.RadiusBadge")), (ground.Background, ground.CornerRadius));
            Assert.Equal((Of("TextSoft"), $"{((ProjectNode)folder.DataContext).Count}"), (((TextBlock)ground.Child).Foreground, ((TextBlock)ground.Child).Text));
            // An icon is drawn in the colours of the theme.
            var icon = Below(folder).OfType<Glyph>().Last();
            Assert.Equal(Icons.Seen(icon.Source!), ((Image)icon.Child).Source);
            Assert.Equal(Math.Round(15 * Looks.Scale), icon.ActualWidth);
        }
        Check();
        Wear("smooth", Taste.Dark);
        Check();
        Wear("ridge", size: "large");
        Check();
    });

    /// <summary>Addresses stand straight below each other. Some fonts have other digits for tables, and some put 11 closer together.</summary>
    [Theory, InlineData(""), InlineData("Adwaita Sans"), InlineData("Cantarell"), InlineData("Liberation Sans"), InlineData("Noto Sans")]
    public void Digits_of_a_table_have_one_width(string font)
    {
        Assert.SkipWhen(font.Length > 0 && !System.Windows.Media.Fonts.SystemFontFamilies.Any(f => f.Source == font), $"There is no {font} here.");
        With(() =>
        {
            Open();
            Preferences.Current.Font = font;
            Preferences.Current.Save();
            Settle();
            Select("1.1");
            var cell = Below(_window.Table).OfType<DataGridCell>().First(c => c.Column.Header is "Address");
            var text = Below(cell).OfType<TextBlock>().First();
            Assert.StartsWith(font, text.FontFamily.Source);
            double Wide(string t) { text.Text = t; text.Measure(new(999, 99)); return text.DesiredSize.Width; }
            var wide = "0123456789".Select(c => Math.Round(Wide(new(c, 9)), 1)).ToList();
            // The 7 for tables in Segoe UI Semibold is a little narrower than the other digits (536 to 555), and nothing can be done
            // about that. Which font of a list is taken depends on the system, so it is told.
            Assert.True(wide.Max() - wide.Min() <= wide.Max() * 0.04, $"{string.Join(" ", wide)} in {Taken(text)}, {System.Windows.Documents.Typography.GetNumeralAlignment(text)}, even by itself: {Theme.HasEvenDigits(text.FontFamily)}");
        });
    }

    private static string Taken(TextBlock text) =>
        new System.Windows.Media.Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch).TryGetGlyphTypeface(out var face) ? $"{face.FamilyNames.Values.First()} ({Path.GetFileName(face.FontUri.LocalPath)})" : text.FontFamily.Source;

    /// <summary>Bytes in hex have the font for code, also when it is changed.</summary>
    [Fact]
    public void Telegrams_have_the_font_for_code() => WithBus((bus, at) =>
    {
        HearSome(at);
        var text = Below(Telegrams.Telegrams).OfType<TextBlock>().First(t => t.Text == "$01 | On");
        Assert.StartsWith("Cascadia Code", text.FontFamily.Source);
        Preferences.Current.CodeFont = "Liberation Mono";
        Preferences.Current.Save();
        Settle();
        text = Below(Telegrams.Telegrams).OfType<TextBlock>().First(t => t.Text == "$01 | On");
        Assert.StartsWith("Liberation Mono", text.FontFamily.Source);
    });

    [Fact]
    public void The_theme_is_chosen_in_the_settings() => With(() =>
    {
        Open();
        var settings = new SettingsWindow(_frame, _window);
        settings.Show();
        settings.Sections.SelectedIndex = 1;
        Settle();
        T Named<T>(string name) where T : FrameworkElement => Below(settings).OfType<T>().First(e => e.Name == name);
        var themes = Named<ListBox>("Themes");
        themes.SelectedIndex = 2;
        Settle();
        Assert.Equal("pearl", Theme.Skin.Id);
        Click(Named<Button>("AccentTeal"));
        Settle();
        Assert.Equal(Color.FromRgb(0x0B, 0x74, 0x78), Theme.Colours["Accent"]);
        // A colour of the user's own, and one that is none.
        var own = Named<TextBox>("OwnAccent");
        Click(own);
        own.Text = "#12345";
        Press(EnterKey);
        Settle();
        Assert.True(Named<TextBlock>("WrongAccent").IsVisible);
        Assert.Equal(Color.FromRgb(0x0B, 0x74, 0x78), Theme.Colours["Accent"]);
        own.Text = "#123456";
        Press(EnterKey);
        Settle();
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), Theme.Colours["Accent"]);
        Assert.Contains("#123456", File.ReadAllText(Path.Combine(_folder, "settings", "workbench.json")));
        // It is of the user, and not of the project.
        Assert.False(_window.Model!.File.IsChanged);

        // The same can be chosen in every theme, and the own colour of each stands before the others.
        foreach (var skin in Skin.All)
        {
            themes = Named<ListBox>("Themes");
            themes.SelectedItem = themes.Items.OfType<ListBoxItem>().Single(i => (string)i.Tag == skin.Id);
            Settle();
            Assert.True(Named<ComboBox>("Shade").IsEnabled);
            var accents = Below(settings).OfType<Button>().Where(b => b.Name.StartsWith("Accent", StringComparison.Ordinal)).ToArray();
            Assert.Equal(skin.Choices.Count(), accents.Length);
            Click(accents[0]);
            Settle();
            Assert.Equal((skin.Id, skin.OwnAccent, ""), (Theme.Skin.Id, Theme.Colours["Accent"], Preferences.Current.Accent));
        }
        settings.Close();
    });
}
