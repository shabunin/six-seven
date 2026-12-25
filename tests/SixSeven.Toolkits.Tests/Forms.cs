using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms.Integration;
using F = System.Windows.Forms;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace SixSeven.Toolkits.Tests;

/// <summary>Controls of Windows Forms in a page of WPF: ours, which are made of elements of WPF.</summary>
public class Forms : Desk
{
    private sealed class Page : F.UserControl
    {
        public readonly F.Button Go = new() { Text = "&Go", Location = new(10, 10), Name = "go" };
        public readonly F.TextBox Field = new() { Location = new(10, 40), Size = new(120, 22) };
        public readonly F.CheckBox Check = new() { Text = "Check", Location = new(10, 70) };
        public readonly F.RadioButton One = new() { Text = "One", Location = new(10, 100), Checked = true }, Two = new() { Text = "Two", Location = new(120, 100) };
        public readonly F.ComboBox Box = new() { Location = new(150, 10), DropDownStyle = F.ComboBoxStyle.DropDownList };
        public readonly F.ListBox List = new() { Location = new(150, 40), Size = new(100, 60), SelectionMode = F.SelectionMode.MultiExtended };
        public readonly F.TreeView Tree = new() { Location = new(300, 10), Size = new(150, 120) };
        public readonly F.Panel Below = new() { Dock = F.DockStyle.Bottom, Height = 60, BackColor = System.Drawing.Color.LightYellow };
        public new readonly F.Label Right = new() { Text = "right", AutoSize = true, Anchor = F.AnchorStyles.Right | F.AnchorStyles.Top, Location = new(420, 4) };
        public readonly F.NumericUpDown Number = new() { Location = new(10, 10), Value = 5 };
        public int Loaded;

        public Page()
        {
            SuspendLayout();
            Box.Items.AddRange("x", "y", "z");
            List.Items.AddRange("a", "b", "c");
            Tree.Nodes.Add("Root").Nodes.Add("Leaf");
            Below.Controls.Add(Number);
            Controls.AddRange(Go, Field, Check, One, Two, Box, List, Tree, Right, Below);
            Size = new(460, 220);
            ResumeLayout(false);
            Load += (_, _) => Loaded++;
        }
    }

    private static IEnumerable<T> Parts<T>(Window w) => Below(w).OfType<T>();

    private static (Window Window, Page Page, WindowsFormsHost Host) Open()
    {
        var page = new Page();
        var host = new WindowsFormsHost { Child = page };
        return (Show("Forms", new UserControl { Content = host, Width = 500, Height = 260 }), page, host);
    }

    [Fact]
    public void ControlsAreUsedInAPageOfWpf() => On(() =>
    {
        var (w, p, _) = Open();
        Assert.Equal(1, p.Loaded);
        Assert.Equal(new Size(500, 260), p.Size);
        Assert.Equal(new Rectangle(0, 200, 500, 60), p.Below.Bounds);
        // What is seen has the sizes that the layout gave.
        Assert.Equal([], Parts<Grid>(w).Where(g => g.GetType().Name == "Face" && !double.IsNaN(g.Width) && (new System.Windows.Size(g.Width, g.Height) != g.RenderSize || System.Windows.Media.VisualTreeHelper.GetClip(g)?.Bounds.Size != g.RenderSize)).Select(g => $"{g.Width} {g.Height}: {g.RenderSize} {System.Windows.Media.VisualTreeHelper.GetClip(g)?.Bounds}"));
        Assert.Equal(460, p.Right.Left); // It keeps its distance from the right.

        var said = new List<string>();
        p.Go.Click += (_, _) => said.Add("click");
        p.Go.MouseDown += (_, e) => said.Add($"down {e.Button}");
        Click(Parts<Button>(w).First(b => Equals(b.Content, "_Go")));
        Assert.Equal(["down Left", "click"], said);

        p.Field.KeyPress += (_, e) => { if (e.KeyChar == '1') e.Handled = true; };
        p.Field.KeyDown += (_, e) => said.Add($"key {(int)e.KeyData}");
        // What was added last lies lowest, so it comes first in the tree.
        Click(Parts<TextBox>(w).Last());
        Assert.True(p.Field.Focused);
        Type("a1b");
        Press(Enter);
        Assert.Equal("ab", p.Field.Text);
        Assert.Contains("key 13", said);
        p.Field.Text = "set";
        Assert.Equal("set", Parts<TextBox>(w).Last().Text);

        Assert.True(Sees("right"));
        Assert.True(Sees("_Go"), Text);
        Assert.True(Sees("Check"), Text);
        Click(Parts<CheckBox>(w).First());
        Assert.True(p.Check.Checked);
        Click(Parts<RadioButton>(w).First());
        Assert.Equal((false, true), (p.One.Checked, p.Two.Checked));

        p.Box.SelectedIndexChanged += (_, _) => said.Add($"box {p.Box.SelectedItem}");
        Parts<ComboBox>(w).First().SelectedIndex = 1;
        Assert.Equal(("y", "box y"), (p.Box.Text, said[^1]));
        Click(Parts<ListBoxItem>(w).First(i => Equals(i.Content, "c")));
        Assert.Equal("c", p.List.SelectedItem);

        p.Tree.AfterSelect += (_, e) => said.Add(e.Node!.FullPath);
        p.Tree.SelectedNode = p.Tree.Nodes[0].Nodes[0];
        Settle();
        Assert.Equal("Root\\Leaf", said[^1]);
        Assert.True(p.Tree.Nodes[0].IsExpanded);
        Assert.True(Sees("Leaf"));

        Click(Parts<Button>(w).First(b => Equals(b.Content, "▲")));
        Assert.Equal(6, p.Number.Value);
        p.Number.Enabled = false;
        Settle();
        Assert.False(Parts<TextBox>(w).First().IsEnabled);
    });

    [Fact]
    public void ControlsAreLaidOut()
    {
        // This needs no window and no thread of WPF.
        var table = new F.TableLayoutPanel { Size = new(300, 100), ColumnCount = 2, RowCount = 2 };
        table.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Absolute, 100));
        table.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Percent, 100));
        table.RowStyles.Add(new F.RowStyle(F.SizeType.Percent, 50));
        table.RowStyles.Add(new F.RowStyle(F.SizeType.Percent, 50));
        F.Button[] b = [.. Enumerable.Range(0, 3).Select(_ => new F.Button { Dock = F.DockStyle.Fill })];
        table.Controls.Add(b[0], 1, 0);
        table.Controls.Add(b[1]);
        table.Controls.Add(b[2]);
        Assert.Equal([new(103, 3, 194, 44), new(3, 3, 94, 44), new(3, 53, 94, 44)], b.Select(c => c.Bounds));

        var flow = new F.FlowLayoutPanel { Size = new(100, 100) };
        for (var i = 0; i < 3; i++) flow.Controls.Add(new F.Button { Size = new(40, 20) });
        Assert.Equal([new(3, 3), new(49, 3), new Point(3, 29)], flow.Controls.Cast<F.Control>().Select(c => c.Location));

        var split = new F.SplitContainer { Size = new(200, 100), SplitterDistance = 60 };
        split.Width = 400;
        Assert.Equal((120, 276), (split.Panel1.Width, split.Panel2.Width));
        split.Panel1Collapsed = true;
        Assert.Equal(400, split.Panel2.Width);

        var panel = new F.Panel { Size = new(200, 100) };
        var edge = new F.TextBox { Bounds = new(10, 10, 100, 20), Anchor = F.AnchorStyles.Left | F.AnchorStyles.Right | F.AnchorStyles.Bottom };
        panel.Controls.Add(edge);
        panel.Size = new(260, 150);
        Assert.Equal(new Rectangle(10, 60, 160, 20), edge.Bounds);
    }

    private sealed record Thing(int Id, string Name);

    [Fact]
    public void ListsAndDrawingsAreShown() => On(() =>
    {
        var things = new BindingList<Thing> { new(1, "one"), new(2, "two") };
        var list = new F.ListBox { DataSource = things, DisplayMember = "Name", ValueMember = "Id", Dock = F.DockStyle.Left, Width = 100 };
        var rows = new F.ListView { View = F.View.Details, Dock = F.DockStyle.Left, Width = 200 };
        rows.Columns.Add("First", 80);
        rows.Columns.Add("Second", 80);
        rows.Items.Add(new F.ListViewItem(["r1", "r2"]));
        var drawn = new F.Panel { Dock = F.DockStyle.Fill };
        var painted = 0;
#pragma warning disable CA1416 // System.Drawing works on every system through our own library.
        drawn.Paint += (_, e) => { painted++; e.Graphics.FillRectangle(System.Drawing.Brushes.Red, 5, 5, 20, 20); };
#pragma warning restore CA1416
        var inner = new TextBlock { Text = "of WPF" };
        var back = new ElementHost { Child = inner, Dock = F.DockStyle.Bottom, Height = 30 };
        var tabs = new F.TabControl { Dock = F.DockStyle.Bottom, Height = 80 };
        tabs.TabPages.Add("First page");
        tabs.TabPages.Add("Second page");
        tabs.TabPages[1].Controls.Add(new F.Label { Text = "in the second" });
        var strip = new F.ToolStrip();
        var pressed = 0;
        strip.Items.Add(new F.ToolStripButton("Tool", null, (_, _) => pressed++));
        var all = new F.Panel { Size = new(500, 300) };
        all.Controls.AddRange(drawn, rows, list, back, tabs, strip);
        var w = Show("Lists", new UserControl { Content = new WindowsFormsHost { Child = all } });

        Assert.Equal(1, list.SelectedValue);
        things.Add(new(3, "three"));
        list.SelectedValue = 3;
        Settle();
        Assert.True(Sees("three"));
        Assert.Equal(things[2], list.SelectedItem);
        Assert.True(Sees("r2"));
        Assert.True(Sees("of WPF"));
        Assert.True(painted > 0);
        Assert.False(Sees("in the second"));
        Click(Parts<TabItem>(w).First(t => !t.IsSelected));
        Assert.Equal(1, tabs.SelectedIndex);
        Settle();
        Assert.True(Sees("in the second"));
        Click(Parts<System.Windows.Controls.Primitives.ToggleButton>(w).First(b => Equals(b.Content, "Tool")));
        Assert.Equal(1, pressed);
    });

    [Fact]
    public void AFormAsks() => On(() =>
    {
        var form = new F.Form { Text = "Asks", ClientSize = new(200, 80), StartPosition = F.FormStartPosition.CenterScreen };
        var ok = new F.Button { Text = "OK", DialogResult = F.DialogResult.OK, Location = new(10, 10) };
        form.Controls.Add(ok);
        form.AcceptButton = ok;
        var said = new List<string>();
        form.Load += (_, _) => said.Add("load");
        form.Shown += (_, _) => { said.Add("shown"); Assert.Equal(form, F.Application.OpenForms[0]); Press(Enter); };
        form.FormClosing += (_, e) => said.Add($"closing {e.CloseReason}");
        form.FormClosed += (_, _) => said.Add("closed");
        Assert.Equal(F.DialogResult.OK, form.ShowDialog());
        Assert.Equal(["load", "shown", "closing None", "closed"], said);

        // The next time it says all of it again. This time the click takes the answer back, and then the user closes the window.
        said.Clear();
        ok.Click += (_, _) => { said.Add($"click {form.DialogResult}"); form.DialogResult = F.DialogResult.None; form.BeginInvoke(form.Close); };
        Assert.Equal(F.DialogResult.Cancel, form.ShowDialog());
        Assert.Equal(["load", "shown", "click OK", "closing UserClosing", "closed"], said);

        // One that knows its answer while it loads is not shown.
        form.Load += (_, _) => form.DialogResult = F.DialogResult.Yes;
        said.Clear();
        Assert.Equal(F.DialogResult.Yes, form.ShowDialog());
        Assert.Equal(["load"], said);

        var ticks = 0;
        var timer = new F.Timer { Interval = 5 };
        timer.Tick += (_, _) => ticks++;
        timer.Start();
        Settle(200);
        timer.Stop();
        Assert.True(ticks > 1);
    });

    /// <summary>All windows of an app close, or none if one of them refuses. The program itself goes on.</summary>
    [Fact]
    public void AnAppEnds() => On(() =>
    {
        var (said, stays) = (new List<string>(), true);
        F.Form[] forms = [new() { Text = "One" }, new() { Text = "Two" }];
        foreach (var f in forms)
        {
            f.FormClosing += (_, e) => { said.Add($"{f.Text} {e.CloseReason}"); e.Cancel = stays && f == forms[1]; };
            f.FormClosed += (_, _) => said.Add($"{f.Text} closed");
            f.Show();
        }
        F.Application.Exit();
        Assert.Equal(["One ApplicationExitCall", "Two ApplicationExitCall"], said);
        Assert.Equal(2, F.Application.OpenForms.Count);
        (said, stays) = ([], false);
        F.Application.Exit();
        Assert.Equal(["One ApplicationExitCall", "Two ApplicationExitCall"], said[..2]);
        Assert.Equal(["One closed", "Two closed"], said[2..].Order());
        Assert.Empty(F.Application.OpenForms);
        Assert.False(System.Windows.Application.Current.Dispatcher.HasShutdownStarted);
    });

    [Fact]
    public void ATextInRtfIsRead() => On(() =>
    {
        var box = new F.RichTextBox { Rtf = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}\f0 One \b bold\b0  word\par Second \u1078?\par}" };
        Assert.Equal("One bold word\nSecond \u0436", box.Text.TrimEnd('\n'));
        var other = new F.RichTextBox { Text = "First\nSecond \u0436" };
        Assert.StartsWith(@"{\rtf1", other.Rtf);
        Assert.Equal("First\nSecond \u0436", new F.RichTextBox { Rtf = other.Rtf }.Text.TrimEnd('\n'));
    });
}
