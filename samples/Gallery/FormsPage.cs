using System.Drawing;
using System.Windows.Forms;

namespace Gallery;

/// <summary>A page as somebody wrote it long ago, with controls of Windows Forms.</summary>
public sealed class FormsPage : UserControl
{
    public FormsPage()
    {
        SuspendLayout();
        Size = new(720, 360);
        Padding = new(8);

        var tree = new TreeView { Dock = DockStyle.Fill };
        var house = tree.Nodes.Add("House");
        foreach (var floor in new[] { "Cellar", "Ground floor", "First floor" }) house.Nodes.Add(floor).Nodes.AddRange(new TreeNode("Light"), new TreeNode("Blinds"));
        house.ExpandAll();

        var rows = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
        rows.Columns.Add("Address", 90);
        rows.Columns.Add("Name", 170);
        foreach (var (address, name) in new[] { ("1.1.1", "Switch actuator"), ("1.1.2", "Push button"), ("1.1.3", "Weather station") }) rows.Items.Add(new ListViewItem([address, name]));
        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 60 };
        split.Panel1.Controls.Add(tree);
        split.Panel2.Controls.Add(rows);

        var fields = new GroupBox { Text = "Device", Dock = DockStyle.Right, Width = 260 };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string text, Control control)
        {
            table.Controls.Add(new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill });
            control.Dock = DockStyle.Fill;
            table.Controls.Add(control);
        }
        Row("Name", new TextBox { Text = "Push button" });
        var kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        kind.Items.AddRange("Switch", "Dim", "Scene");
        kind.SelectedIndex = 1;
        Row("Function", kind);
        Row("Delay", new NumericUpDown { Value = 5 });
        Row("Since", new DateTimePicker { Value = new(2026, 12, 16), Format = DateTimePickerFormat.Short });
        Row("Level", new TrackBar { Maximum = 10, Value = 4 });
        Row("", new CheckBox { Text = "&Enabled", Checked = true });
        fields.Controls.Add(table);

        var bar = new ProgressBar { Dock = DockStyle.Bottom, Height = 18, Value = 20 };
        var strip = new ToolStrip();
        strip.Items.Add("Further", null, (_, _) => bar.Increment(10));
        strip.Items.Add("About", null, (_, _) => MessageBox.Show(this, "Windows Forms, made of elements of WPF", "About"));
        Controls.AddRange(split, fields, strip, bar);
        ResumeLayout(false);
    }
}
