using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Controls.Ribbon;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;
using Xunit;

namespace SixSeven.Presentation.Tests;

/// <summary>The ribbon, and the small assemblies that the framework loads when it needs them.</summary>
public class Ribbons
{
    [Fact]
    public void ARibbonIsUsed() => Program.Do(() =>
    {
        var all = RibbonScene.Make();
        T Find<T>(string name) => (T)all.FindName(name);
        var said = "";
        Find<RibbonButton>("Cut").Click += (_, _) => said += "cut ";
        var paste = Find<RibbonSplitButton>("Paste");
        paste.Click += (_, e) => said += e.OriginalSource is RibbonMenuItem ? "" : "paste "; // What is clicked in its list goes up to it, too.
        ((RibbonMenuItem)paste.Items[0]!).Click += (_, _) => said += "text ";
        ((RibbonApplicationMenuItem)Find<RibbonApplicationMenu>("TheMenu").Items[0]!).Click += (_, _) => said += "open ";
        using var r = new Robot(all);
        Robot.Wait(300);

        r.Click(Find<RibbonButton>("Cut"));
        r.Click(paste, 10, 10);
        Assert.Equal("cut paste ", said);
        r.Click(paste, 18, 55);
        Assert.True(paste.IsDropDownOpen);
        Robot.Wait(300);
        r.Click((UIElement)paste.Items[0]!);
        Assert.False(paste.IsDropDownOpen);
        Assert.Equal("cut paste text ", said);

        var combo = Find<RibbonComboBox>("Combo");
        r.Click(Robot.All<ToggleButton>(combo).First(b => b.IsVisible));
        Assert.True(combo.IsDropDownOpen);
        Robot.Wait(300);
        var gallery = Find<RibbonGallery>("Fonts");
        r.Click(Robot.All<RibbonGalleryItem>(gallery).First(i => Equals(i.Content, "Third")));
        Assert.Equal("Third", gallery.SelectedValue);
        Assert.Equal("Third", combo.Text);

        var menu = Find<RibbonApplicationMenu>("TheMenu");
        r.Click(menu);
        Assert.True(menu.IsDropDownOpen);
        Robot.Wait(300);
        r.Click((UIElement)menu.Items[0]!);
        Assert.Equal("cut paste text open ", said);

        var ribbon = Find<Ribbon>("TheRibbon");
        r.Click(Robot.All<RibbonTabHeader>(ribbon).First(h => Equals(h.Content, "View")));
        Assert.Same(Find<RibbonTab>("ViewTab"), ribbon.SelectedItem);
        r.Wheel(ribbon, 120);
        Assert.Same(Find<RibbonTab>("Start"), ribbon.SelectedItem);
        r.DoubleClick(Robot.All<RibbonTabHeader>(ribbon).First(h => Equals(h.Content, "Start")), 10, 10);
        Assert.True(ribbon.IsMinimized);

        // Narrower and narrower: groups shrink, then become buttons, and nothing may break.
        ribbon.IsMinimized = false;
        for (var w = 880; w > 60; w -= 90) { all.Width = w; Robot.Wait(30); }
    });

    [Fact]
    public void KeysWorkInARibbon() => Program.Do(() =>
    {
        var all = RibbonScene.Make();
        var said = "";
        ((RibbonSplitButton)all.FindName("Paste")).Click += (_, _) => said += "paste ";
        using var r = new Robot(all);
        Robot.Wait(300);
        r.Key(Robot.Alt);
        Robot.Wait(300);
        r.Type("s");
        Robot.Wait(300);
        r.Type("v");
        Robot.Wait(300);
        Assert.True(said == "paste " || ((RibbonSplitButton)all.FindName("Paste")).IsDropDownOpen);
    });

    [Fact]
    public void AWindowHasARibbonInItsTitle() => Program.Do(() =>
    {
        var w = new RibbonWindow { Title = "With a ribbon", Width = 600, Height = 400, Content = new DockPanel { Children = { new Ribbon { Items = { new RibbonTab { Header = "One", Items = { new RibbonGroup { Header = "G", Items = { new RibbonButton { Label = "Go" } } } } } } } } } };
        DockPanel.SetDock(((DockPanel)w.Content).Children[0], Dock.Top);
        w.Show();
        Robot.Wait(300);
        Assert.Contains(Robot.All<TextBlock>(w).ToList(), t => t.Text == "Go");
        w.WindowState = WindowState.Maximized;
        Robot.Wait(100);
        w.WindowState = WindowState.Normal;
        Robot.Wait(100);
        w.Close();
    });

    [Fact]
    public void TablesAndXmlAreBound() => Program.Do(() =>
    {
        var table = new DataTable { Columns = { { "Name", typeof(string) }, { "Number", typeof(int) } } };
        table.Rows.Add("one", 1);
        table.Rows.Add("two", DBNull.Value);
        var grid = new DataGrid { ItemsSource = table.DefaultView, Height = 150 };

        var xml = new XmlDocument();
        xml.LoadXml("<all><a name='x'/><a name='y'/></all>");
        var nodes = new ListBox { DisplayMemberPath = "@name" };
        nodes.SetBinding(ItemsControl.ItemsSourceProperty, new Binding { Source = xml, XPath = "all/a" });
        nodes.ItemTemplate = null;

        var linq = new ListBox { DisplayMemberPath = "Attribute[name].Value" };
        var root = XElement.Parse("<all><a name='p'/><a name='q'/></all>");
        linq.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Elements[a]") { Source = root });

        dynamic bag = new System.Dynamic.ExpandoObject();
        bag.Word = "from a bag";
        var text = new TextBlock();
        text.SetBinding(TextBlock.TextProperty, new Binding("Word") { Source = bag });

        using var r = new Robot(new StackPanel { Children = { grid, nodes, linq, text } });
        Robot.Wait(200);
        Assert.Equal(3, grid.Items.Count);
        Assert.Contains(Robot.All<TextBlock>(grid).ToList(), t => t.Text == "two");
        Assert.Equal(2, nodes.Items.Count);
        Assert.Equal(["p", "q"], Robot.All<TextBlock>(linq).Select(t => t.Text));
        Assert.Equal("from a bag", text.Text);

        root.Add(new XElement("a", new XAttribute("name", "new")));
        table.Rows[0]["Name"] = "changed";
        bag.Word = "another";
        Robot.Wait(200);
        Assert.Equal(3, linq.Items.Count);
        Assert.Contains(Robot.All<TextBlock>(grid).ToList(), t => t.Text == "changed");
        Assert.Equal("another", text.Text);

        // A view of rows sorts by itself, and gives null where the table has nothing.
        grid.Items.SortDescriptions.Add(new("Name", System.ComponentModel.ListSortDirection.Descending));
        Assert.Equal("two", ((DataRowView)grid.Items[0]!)["Name"]);
    });

    [Fact]
    public void ThingsCanBeSaidLater() => Program.Do(() =>
    {
        // The methods of 3.5, which a library may still ask for by this name.
        var done = false;
        DispatcherExtensions.BeginInvoke(Dispatcher.CurrentDispatcher, () => done = true, DispatcherPriority.Background);
        Robot.Wait(100);
        Assert.True(done);
    });
}
