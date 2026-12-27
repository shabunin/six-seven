using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SixSeven.Core;
using SixSeven.Toolkits.Tests;
using Portable;
using WorkBench.Extended;

namespace SixSeven.Host.Tests;

/// <summary>What an agent gets to read of a page, and how its hand works there. Each page is made for one question.</summary>
public sealed class PanelTests : Desk
{
    /// <summary>A page on a desktop of its own, as an app of an agent has it.</summary>
    private sealed class Play : IDisposable
    {
        private readonly StageThread _thread;
        private readonly PanelIds _ids = new();
        private readonly PanelTelling _telling;
        private readonly PanelHand _hand;

        public Play(Func<UIElement> page, int width = 700, int height = 500)
        {
            _thread = new("Play", width, height);
            (_telling, _hand) = (new(_ids), new(_thread.Stage, _ids, Look));
            Do(() =>
            {
                Theme.TakeHere();
                Window = new() { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Content = page() };
                Window.Show();
            });
            Rest();
        }

        public Window Window { get; private set; } = null!;
        public Portable.Windows.Stage Stage => _thread.Stage;

        public void Do(Action what) => _thread.Dispatcher.Invoke(what);
        public T Get<T>(Func<T> what) => _thread.Dispatcher.Invoke(what);
        /// <summary>A menu slides open, and on a busy computer nothing of it can be seen for a moment.</summary>
        private void Rest()
        {
            for (var i = 0; i < 2 || i < 200 && Get(() => Look().Exists(p => p.IsPopup && p.Things.Count == 0)); i++)
            {
                _thread.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                if (i > 1) Thread.Sleep(10);
            }
        }

        private List<PanelPage> Look()
        {
            var pages = new List<PanelPage>();
            foreach (var w in Stage.Windows)
                if (w.IsEnabled && HwndSource.FromHwnd(w.Handle) is { } source && PanelReader.Read(source, _ids, Window) is { } page) pages.Add(page);
            return pages;
        }

        /// <summary>All that is there.</summary>
        public string All => Get(() => _telling.All(Look()));
        /// <summary>What has changed since it was told last.</summary>
        public string News { get { Rest(); return Get(() => _telling.Changes(Look())); } }

        /// <summary>One thing with all that it says.</summary>
        public string Whole(int id) => Get(() => PanelReader.Alone(_hand.Find(new(id, "", "")), _ids));
        /// <summary>The rows of a list from one of them on, also those that the page does not tell.</summary>
        public string Rows(int id, int from) => Get(() => string.Join('\n', PanelReader.Lines(PanelReader.Rows((ItemsControl)_hand.Find(new(id, "", "")).Element, from, _ids))));

        /// <summary>Does this one after the other, and tells what has changed.</summary>
        public string Act(params string[] actions)
        {
            var way = PanelHand.Way;
            PanelHand.Way = TimeSpan.Zero;
            try { foreach (var a in actions) _thread.Dispatcher.InvokeAsync(() => _hand.Do(PanelAction.Of(a), TestContext.Current.CancellationToken)).Task.Unwrap().GetAwaiter().GetResult(); }
            finally { PanelHand.Way = way; }
            return News;
        }

        public void Dispose()
        {
            _thread.End();
            _thread.Over.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
        }
    }

    private static void With(Func<UIElement> page, Action<Play> test, int width = 700, int height = 500) => On(() =>
    {
        Theme.Set(new());
        using var play = new Play(page, width, height);
        test(play);
    });

    /// <summary>Something that an app shows with an object of its own.</summary>
    private sealed record Lamp(string Name) { public override string ToString() => Name; }
    /// <summary>Two of these are never the same, also when they say the same.</summary>
    private sealed class Script(string name) { public override string ToString() => name; }

    // ------------------------------------------------------------ numbers

    /// <summary>Many apps fill a list anew after each change. A person does not notice, and an agent is not told of it either.</summary>
    [Fact]
    public void A_list_that_is_filled_anew_keeps_its_numbers()
    {
        ListBox list = null!;
        void Fill(params string[] names) => list.ItemsSource = names.Select(n => new Script(n)).ToList();
        With(() => { list = new(); Fill("One", "Two", "Three"); return list; }, play =>
        {
            var all = play.All;
            Assert.Equal("1 list, 3 rows\n2 row One\n3 row Two\n4 row Three", all);
            play.Do(() => Fill("One", "Two", "Three"));
            Assert.Equal("", play.News);
            Assert.Equal(all, play.All);

            // Only what is new or gone is told. The numbers of the others stay.
            play.Do(() => Fill("One", "Three", "Four"));
            Assert.Equal("5 row Four\nGone: 3", play.News);
            Assert.Equal("4 row Three (chosen)", play.Act("press 4"));

            // Two that say the same are two all the same.
            play.Do(() => Fill("One", "One", "Four"));
            Assert.Equal("6 row One\nGone: 4", play.News);
            play.Do(() => Fill("One", "One", "Four"));
            Assert.Equal("", play.News);
        });
    }

    /// <summary>The same with a page that is made anew: what looks the same and stands at the same place is the same.</summary>
    [Fact]
    public void A_page_that_is_made_anew_keeps_its_numbers()
    {
        ContentControl place = null!;
        var isLong = false;
        void Fill()
        {
            var page = new StackPanel { Children = { new TextBlock { Text = "Lamps of the gateway" }, new Button { Content = "Search" }, new CheckBox { Content = "Emergency lamps" } } };
            if (isLong) page.Children.Add(new Button { Content = "Stop" });
            place.Content = page;
        }
        With(() => { place = new(); Fill(); return place; }, play =>
        {
            var all = play.All;
            Assert.Equal("- Lamps of the gateway\n1 button \"Search\"\n2 check \"Emergency lamps\" (off)", all);
            play.Do(Fill);
            Assert.Equal("", play.News);
            play.Do(() => { isLong = true; Fill(); });
            Assert.Equal("3 button \"Stop\"", play.News);
            Assert.Equal("2 check \"Emergency lamps\" (on)", play.Act("set 2 = on"));

            // Two at once are never taken for each other.
            play.Do(() => ((StackPanel)place.Content).Children.Insert(2, new Button { Content = "Search" }));
            Assert.Equal("4 button \"Search\"", play.News);
        });
    }

    // ------------------------------------------------------------ names

    /// <summary>A name is what a person takes for it, and not any text that stands near.</summary>
    [Fact]
    public void A_name_belongs_to_what_it_names() => With(() =>
    {
        var left = new ListBox { Width = 260, ItemsSource = new[] { "None yet. They go with the project.", "Samples" } };
        DockPanel.SetDock(left, Dock.Left);
        var find = new SearchBox { Hint = "Find a script" };
        DockPanel.SetDock(find, Dock.Top);
        var sign = new DockPanel { Children = { new TextBlock { Text = "›" }, new TextBox { Name = "Input" } } };
        DockPanel.SetDock(sign, Dock.Top);
        return new DockPanel { Children = { left, find, sign, new TextBox { Name = "Notes", AcceptsReturn = true, Text = "One\nTwo" } } };
    }, play =>
    {
        var lines = play.All.Split('\n');
        // The hint tells what belongs there, and stays the name when something is written there.
        Assert.Contains("4 field \"Find a script\" = ", lines);
        Assert.Equal("4 field \"Find a script\" = blinds", play.Act("set \"Find a script\" = blinds"));
        // Neither a sign nor a row of the list beside it is a name. The one of the maker is better than none.
        Assert.Contains("5 field (Input) = ", lines);
        Assert.Contains("6 field (Notes) = One\\nTwo", lines);
    });

    /// <summary>Letters of a font for icons are no words. A tooltip says what such a button is for. Without one its sign tells it from the others.</summary>
    [Fact]
    public void An_icon_is_no_word() => With(() => new StackPanel
    {
        Children =
        {
            new Button { Content = "\ue90f" }, new Button { Content = "\ue90e", ToolTip = "Lights" }, new Button { Content = "\ue949 Blinds" }, new TextBlock { Text = "\ue950" },
            new ComboBox { Name = "Icon", ItemsSource = new[] { "\ue90f", "\ue90e" }, SelectedIndex = 0 },
        },
    }, play =>
    {
        Assert.Equal("1 button (sign E90F)\n2 button \"Lights\"\n3 button \"Blinds\"\n4 choice (Icon) = sign E90F (sign E90F | sign E90E)", play.All);
        Assert.Equal("4 choice (Icon) = sign E90E (sign E90F | sign E90E)", play.Act("set 4 = sign E90E"));
    });

    /// <summary>The items of a box may be keys, and people see the translations. Then these are told and chosen, and not the keys.</summary>
    [Fact]
    public void A_choice_has_the_words_that_are_seen() => With(() =>
    {
        var template = (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <TextBlock x:Name="T" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Text="Never" />
              <DataTemplate.Triggers><DataTrigger Binding="{Binding}" Value="$ON"><Setter TargetName="T" Property="Text" Value="When used" /></DataTrigger></DataTemplate.Triggers>
            </DataTemplate>
            """);
        return new ComboBox { Name = "Lock", ItemsSource = new[] { "$NEVER", "$ON" }, ItemTemplate = template, SelectedIndex = 0 };
    }, play =>
    {
        Assert.Equal("1 choice (Lock) = Never (2 choices)", play.All);
        Assert.Equal("1 choice (Lock) = When used (2 choices)", play.Act("set 1 = When used"));
        Assert.EndsWith("has no choice \"Always\". It has: Never | When used.", Assert.Throws<ValueException>(() => play.Act("set 1 = Always")).Message);
    });

    /// <summary>In many trees a line has a field in it. What that holds is not the name of the line, or it would be another line after each change.</summary>
    [Fact]
    public void A_line_of_a_tree_is_not_called_by_its_field()
    {
        static TreeViewItem Line(params UIElement[] parts)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var p in parts) line.Children.Add(p);
            return new() { Header = line };
        }
        // The empty one only keeps the others apart.
        With(() => new TreeView { Items = { Line(new TextBlock { Text = "Minutes" }, new UserControl { Content = new TextBox { Text = "30" } }), Line(new TextBlock()), Line(new TextBlock { Text = "Lights" }) } }, play =>
        {
            Assert.Equal("1 list, 3 rows\n2 branch \"Minutes\" | 3 field = 30\n4 branch \"Lights\"", play.All);
            Assert.Contains("2 branch \"Minutes\" | 3 field = 45", play.Act("set 3 = 45").Split('\n'));
            // The only field in the line is meant when the line is named.
            Assert.Contains("2 branch \"Minutes\" | 3 field = 60", play.Act("set \"Minutes\" = 60").Split('\n'));
            Assert.Equal("4 \"Lights\" is a branch. It has no value that can be set.", Assert.Throws<ValueException>(() => play.Act("set \"Lights\" = on")).Message);
        });
    }

    /// <summary>Some apps draw a frame around a line and all that is below it. Each line has its own words all the same.</summary>
    [Fact]
    public void Lines_of_a_tree_with_a_frame_around_them_are_told_one_by_one() => With(() =>
    {
        var style = (Style)System.Windows.Markup.XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="TreeViewItem">
              <Setter Property="IsExpanded" Value="True" />
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="TreeViewItem">
                    <GroupBox><StackPanel><ContentPresenter ContentSource="Header" /><ItemsPresenter Margin="12,0,0,0" /></StackPanel></GroupBox>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """);
        return new TreeView { Items = { new TreeViewItem { Style = style, Header = "Hall", Items = { new TreeViewItem { Style = style, Header = "Lamp" }, new TreeViewItem { Style = style, Header = "Blind" } } } } };
    }, play =>
    {
        Assert.Equal("1 list, 1 row\n2 branch \"Hall\" (open)\n  3 branch \"Lamp\"\n  4 branch \"Blind\"", play.All);
        Assert.Contains("4 branch \"Blind\" (chosen)", play.Act("press 4"));
    });

    /// <summary>What is cut short on the screen is short for an agent too. The row by itself is told with all of its words.</summary>
    [Fact]
    public void A_long_text_in_a_row_is_told_when_it_is_asked_for()
    {
        var words = string.Join(' ', Enumerable.Range(1, 60).Select(n => $"word{n}"));
        With(() => new ListBox { Items = { new ListBoxItem { Content = new TextBlock { Text = words, TextTrimming = TextTrimming.CharacterEllipsis } }, new ListBoxItem { Content = "Short" } } }, play =>
        {
            var lines = play.All.Split('\n');
            Assert.Equal(["1 list, 2 rows", "3 row Short"], [lines[0], lines[2]]);
            Assert.StartsWith("2 row word1 word2 ", lines[1]);
            Assert.InRange(lines[1].Length, 60, 100);
            Assert.EndsWith("…", lines[1]);
            Assert.EndsWith($"\n2 row {words}", play.Whole(2));
        });
    }

    /// <summary>
    /// What a field is called stands beside it or over its column, and so does whether it is for the user alone. A field
    /// that is asked for by its number is the same field: it has the same name, and says no more of a secret than the page.
    /// </summary>
    [Fact]
    public void What_is_for_the_user_alone_stays_so_when_it_is_read_by_itself()
    {
        var notes = string.Join(' ', Enumerable.Range(1, 80).Select(n => $"word{n}"));
        static DockPanel Line(string name, UIElement field) => new() { Children = { new TextBlock { Text = name, Width = 120 }, field } };
        With(() =>
        {
            var cell = (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Value, Mode=OneWay}" Width="140" /></DataTemplate>
                """);
            var gateways = new ListView
            {
                View = new GridView { Columns = { new GridViewColumn { Header = "Gateway", Width = 120, DisplayMemberBinding = new System.Windows.Data.Binding("Key") }, new GridViewColumn { Header = "Password", Width = 160, CellTemplate = cell } } },
                ItemsSource = new[] { new KeyValuePair<string, string>("Hall", "open sesame") },
            };
            return new StackPanel
            {
                Children =
                {
                    Line("Password:", new TextBox { Text = "open sesame" }), Line("Notes:", new TextBox { Text = notes }),
                    Line("Tool key:", new ComboBox { ItemsSource = new[] { "open sesame", "close sesame" }, SelectedIndex = 0 }), gateways,
                },
            };
        }, play =>
        {
            var lines = play.All.Split('\n');
            Assert.Equal("1 field \"Password\" (filled, only the user fills it in)", lines[0]);
            Assert.StartsWith("2 field \"Notes\" = word1 word2 ", lines[1]);
            Assert.EndsWith("letters)", lines[1]);
            Assert.Equal(["3 choice \"Tool key\" (filled, only the user fills it in)", "4 list, 1 row: Gateway | Password", "5 row Hall | 6 field (filled, only the user fills it in)"], lines[2..]);
            // By itself each says what the page says of it, and all of what was cut off.
            Assert.Equal(lines[0], play.Whole(1));
            Assert.Equal($"2 field \"Notes\" = {notes}", play.Whole(2));
            Assert.Equal(lines[2], play.Whole(3));
            Assert.Equal("6 field \"Password\" (filled, only the user fills it in)", play.Whole(6));
            Assert.Equal(string.Join('\n', lines[3..]), play.Whole(5));
        });
    }

    /// <summary>
    /// A window tells the first rows of a long list, and the others when they are asked for. A field in a row far down is
    /// the same field when it is read by itself: it keeps its number, and the head of its column says what it is.
    /// </summary>
    [Fact]
    public void A_field_far_down_in_a_list_is_the_same_by_itself() => With(() =>
    {
        var cell = (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Value, Mode=OneWay}" Width="140" /></DataTemplate>
            """);
        var gateways = new ListView
        {
            View = new GridView { Columns = { new GridViewColumn { Header = "Gateway", Width = 120, DisplayMemberBinding = new System.Windows.Data.Binding("Key") }, new GridViewColumn { Header = "Password", Width = 160, CellTemplate = cell } } },
            ItemsSource = Enumerable.Range(1, 40).Select(n => new KeyValuePair<string, string>($"Hall {n}", $"sesame {n}")).ToArray(),
        };
        // All rows are there at once, as in many apps.
        VirtualizingPanel.SetIsVirtualizing(gateways, false);
        return gateways;
    }, play =>
    {
        Assert.Equal(["1 list, 40 rows, 1 to 25 here: Gateway | Password", "2 row Hall 1 | 3 field (filled, only the user fills it in)"], play.All.Split('\n')[..2]);
        var last = play.Rows(1, 40);
        Assert.Equal("1 list, 40 rows, 40 to 40 here: Gateway | Password\n52 row Hall 40 | 53 field (filled, only the user fills it in)", last);
        Assert.Equal("53 field \"Password\" (filled, only the user fills it in)", play.Whole(53));
        Assert.Equal(last, play.Whole(52));
        Assert.StartsWith("Only the user can do that with ", Assert.Throws<ValueException>(() => play.Act("set 53 = open")).Message);
    });

    /// <summary>A line of a tree that is read by itself begins at the left edge, and has under it what the page has there.</summary>
    [Fact]
    public void A_line_of_a_tree_is_the_same_by_itself() => With(() => new TreeView
    {
        Items =
        {
            new TreeViewItem
            {
                Header = "Hall", IsExpanded = true,
                Items = { new TreeViewItem { Header = "Lamp", IsExpanded = true, Items = { new TreeViewItem { Header = "Dimmer" } } }, new TreeViewItem { Header = "Blind" } },
            },
        },
    }, play =>
    {
        Assert.Equal("1 list, 1 row\n2 branch \"Hall\" (open)\n  3 branch \"Lamp\" (open)\n    4 branch \"Dimmer\"\n  5 branch \"Blind\"", play.All);
        Assert.Equal("1 list, 1 row\n3 branch \"Lamp\" (open)\n  4 branch \"Dimmer\"", play.Whole(3));
        Assert.Equal("1 list, 1 row\n5 branch \"Blind\"", play.Whole(5));
    });

    /// <summary>A field is left after something was written there, for many apps take the value only then. The key that comes next is meant for it all the same.</summary>
    [Fact]
    public void A_key_after_a_value_goes_to_that_field()
    {
        var log = new List<string>();
        With(() =>
        {
            var name = new TextBox { Name = "Search" };
            name.LostKeyboardFocus += (_, _) => log.Add($"left with {name.Text}");
            name.KeyDown += (_, e) => { if (e.Key == Key.Enter) log.Add($"Enter with {name.Text}"); };
            var other = new Button { Content = "Clear" };
            other.Click += (_, _) => log.Add("Clear");
            return new StackPanel { Children = { name, other } };
        }, play =>
        {
            Assert.Equal("1 field (Search) = \n2 button \"Clear\"", play.All);
            Assert.Equal("1 field (Search) = lamp", play.Act("set 1 = lamp", "key Enter"));
            Assert.Equal(["left with lamp", "Enter with lamp"], log);
        });
    }

    // ------------------------------------------------------------ what lies beyond the edge

    /// <summary>Many pages hide a part of theirs by giving it no height. Nobody sees it, so nobody is told of it.</summary>
    [Fact]
    public void What_has_no_height_is_not_there()
    {
        RowDefinition row = null!;
        With(() =>
        {
            var hidden = new Border { BorderThickness = new(1), Child = new StackPanel { Children = { new TextBlock { Text = "Only later" }, new Button { Content = "Later" }, new ListBox { ItemsSource = new[] { "One" } } } } };
            Grid.SetRow(hidden, 1);
            return new Grid { RowDefinitions = { new(), (row = new() { Height = new(0) }) }, Children = { new Button { Content = "Now" }, hidden } };
        }, play =>
        {
            Assert.Equal("1 button \"Now\"", play.All);
            play.Do(() => row.Height = GridLength.Auto);
            Assert.Equal("2 button \"Later\"\n3 list \"Only later\", 1 row\n4 row One", play.News);
        });
    }

    /// <summary>What does not fit is cut off by something in the middle of the window, and not at its edge.</summary>
    [Fact]
    public void What_is_cut_off_gets_more_room() => With(() =>
    {
        var fields = new Grid();
        foreach (var name in new[] { "Number", "Frequency", "Comment" })
        {
            var field = new DockPanel { Children = { new TextBlock { Text = name, Width = 100, VerticalAlignment = VerticalAlignment.Center }, new TextBox { VerticalAlignment = VerticalAlignment.Center } } };
            Grid.SetRow(field, fields.RowDefinitions.Count);
            fields.RowDefinitions.Add(new() { Height = new(150) });
            fields.Children.Add(field);
        }
        var foot = new Button { Content = "Done", Height = 40 };
        DockPanel.SetDock(foot, Dock.Bottom);
        return new DockPanel { Children = { foot, new GroupBox { Header = "Code", Content = fields } } };
    }, play =>
    {
        Assert.Contains("field \"Comment\" = ", play.All);
        Assert.Contains("field \"Comment\" = Hall", play.Act("set \"Comment\" = Hall"));
        Assert.InRange(play.Get(() => play.Window.ActualHeight), 440, 560);
    }, 700, 400);

    /// <summary>An app may keep a popup open and show a message below it. The agent has to know what is in its way.</summary>
    [Fact]
    public void It_is_told_what_lies_over_something() => With(() =>
    {
        var button = new Button { Content = "Save", Width = 80, Height = 24, HorizontalAlignment = HorizontalAlignment.Left };
        var name = new DockPanel { Width = 280, HorizontalAlignment = HorizontalAlignment.Left, Children = { new TextBlock { Text = "Name", Width = 80 }, new TextBox() } };
        var popup = new Popup { StaysOpen = true, PlacementTarget = button, Placement = PlacementMode.Relative, Child = new Border { Width = 700, Height = 440, Background = Brushes.Orange, Child = new Button { Content = "Close", Height = 24, VerticalAlignment = VerticalAlignment.Bottom } } };
        button.Loaded += (_, _) => popup.IsOpen = true;
        button.Click += (_, _) => MessageBox.Show("All is saved.", "Saved");
        return new StackPanel { Children = { button, name, popup } };
    }, play =>
    {
        Assert.Contains("button \"Close\"", play.All);
        Assert.EndsWith(" \"Name\". A popup lies over it.", Assert.Throws<ValueException>(() => play.Act("set \"Name\" = Hall")).Message);
        // A button there still has the keys.
        Assert.Contains("Window \"Saved\", to be answered before the app goes on:", play.Act("press \"Save\""));
        Assert.Equal("Window \"Saved\" is closed.", play.Act("press \"OK\""));
    });

    /// <summary>A person makes a window larger when a part of it is cut off. The hand of an agent does the same.</summary>
    [Fact]
    public void What_lies_beyond_the_edge_is_reached()
    {
        var pressed = 0;
        With(() =>
        {
            var far = new Button { Content = "Far below", HorizontalAlignment = HorizontalAlignment.Left };
            far.Click += (_, _) => pressed++;
            return new StackPanel { Children = { new Border { Height = 700, Background = Brushes.Orange }, far } };
        }, play =>
        {
            Assert.Equal((700.0, 500.0), play.Get(() => (play.Window.ActualWidth, play.Window.ActualHeight)));
            Assert.Equal("1 button \"Far below\"", play.All);
            play.Act("press 1");
            Assert.Equal(1, pressed);
            // All of it is seen, only smaller: the view has the same shape.
            var (width, height) = play.Get(() => (play.Window.ActualWidth, play.Window.ActualHeight));
            Assert.InRange(height, 715, 760);
            Assert.Equal(700.0 / 500, width / height, 0.01);
            // It stays so, also when the view is another one.
            play.Stage.Resize(1000, 600);
            Assert.InRange(play.Get(() => play.Window.ActualHeight), 715, 760);
            play.Stage.Resize(1000, 900);
            play.Act("press 1");
            Assert.Equal((2, 900.0), (pressed, play.Get(() => play.Window.ActualHeight)));
        });
    }

    /// <summary>A window that is larger than the desktop is not cut off: the desktop grows with it.</summary>
    [Fact]
    public void A_large_window_has_all_the_room_that_it_needs() => With(() => new Button { Content = "More" }, play =>
    {
        Window large = null!;
        play.Do(() =>
        {
            var done = new Button { Content = "Done", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            large = new() { Title = "Large", Owner = play.Window, Width = 1100, Height = 820, ResizeMode = ResizeMode.NoResize, Content = new Grid { Children = { done } } };
            done.Click += (_, _) => large.Close();
            large.Show();
        });
        Assert.Contains("button \"Done\"", play.News);
        Assert.Equal((1100.0, 820.0), play.Get(() => (large.ActualWidth, large.ActualHeight)));
        Assert.Equal("Window \"Large\" is closed.", play.Act("press \"Done\""));
    });

    /// <summary>A menu that was closed fades out for a moment. Nobody is told that it is there.</summary>
    [Fact]
    public void A_menu_that_closes_is_not_told() => With(() => new Button { Content = "Lamps", ContextMenu = new() { Items = { new MenuItem { Header = "Blink" } } } }, play =>
    {
        Assert.Equal("1 button \"Lamps\"", play.All);
        Assert.Equal("Menu:\n2 menu \"Blink\"", play.Act("menu 1"));
        Assert.Equal("", play.Act("press 2"));
    });

    [Theory]
    [InlineData("set (Input) = 5", "(Input) is neither a number nor a name in quotes")]
    [InlineData("set 5", "a \"=\" with the new value is missing")]
    [InlineData("set = 5", "it does not say what")]
    public void What_is_wrong_with_an_action_is_told(string action, string why) => Assert.StartsWith($"\"{action}\" cannot be done: {why}. ", Assert.Throws<ValueException>(() => PanelAction.Of(action)).Message);
}
