using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Project;

namespace GatewayApp;

#pragma warning disable CA1416 // System.Drawing works on every system through our own library.

/// <summary>
/// The older part of the app, made with Windows Forms: how fast each group of lamps goes on, and the color of the light at the gateway.
/// The app makes the cells of its table itself, draws the colors in their list, and has its signs in a list of pictures.
/// </summary>
internal sealed class GroupsWindow : Form
{
    private static readonly (string Name, Color Color)[] Lights = [("Green", Color.FromArgb(0, 204, 102)), ("Orange", Color.FromArgb(255, 153, 0)), ("Blue", Color.FromArgb(51, 102, 255))];
    private static readonly string[] Times = ["0 s", "2 s", "10 s", "30 s", "90 s"];

    private readonly Project _project;
    private readonly Device _device;
    private readonly ImageList _signs = new();
    private readonly DataGridView _groups = new();
    private readonly ComboBox _light = new();
    private readonly Label _said = new();
    private readonly Button _ok = new(), _cancel = new(), _help = new();

    public GroupsWindow(Project project, Device device)
    {
        (_project, _device) = (project, device);
        InitializeComponent();
        foreach (var light in Lights) _light.Items.Add(light.Name);
        _light.SelectedIndex = Array.FindIndex(Lights, l => l.Color.ToArgb() == ((Color)Setting("light").Value!).ToArgb());
        for (var g = 1; g <= 4; g++)
        {
            var row = new DataGridViewRow();
            row.CreateCells(_groups, $"Group {g}", "");
            var time = new DataGridViewComboBoxCell();
            time.Items.AddRange(Times);
            row.Cells[1] = time;
            row.Cells[2] = new DataGridViewButtonCell { Value = "Blink" };
            time.Value = $"{Setting("fade" + g).Value} s";
            _groups.Rows.Add(row);
        }
    }

    private void InitializeComponent()
    {
        var resources = new ComponentResourceManager(typeof(GroupsWindow));
        SuspendLayout();
        _signs.ImageStream = (ImageListStreamer)resources.GetObject("signs.ImageStream")!;
        _signs.TransparentColor = Color.Transparent;
        _signs.Images.SetKeyName(0, "plus.png");
        _signs.Images.SetKeyName(1, "minus.png");
        ((ISupportInitialize)_groups).BeginInit();
        _groups.AllowUserToAddRows = false;
        _groups.RowHeadersVisible = false;
        _groups.Bounds = new(12, 12, 320, 140);
        _groups.Columns.AddRange(
            new DataGridViewTextBoxColumn { HeaderText = "Group", ReadOnly = true, Width = 100 },
            new DataGridViewTextBoxColumn { HeaderText = "Fade time", Width = 110 },
            new DataGridViewTextBoxColumn { HeaderText = "", Width = 80 });
        _groups.CellClick += Blink;
        _groups.DataError += (_, e) => e.ThrowException = false;
        ((ISupportInitialize)_groups).EndInit();
        _light.Bounds = new(120, 164, 120, 21);
        _light.DrawMode = DrawMode.OwnerDrawFixed;
        _light.DropDownStyle = ComboBoxStyle.DropDownList;
        _light.DrawItem += DrawLight;
        _said.Bounds = new(12, 196, 320, 20);
        Put(_ok, "OK", 12, "plus.png", Take);
        Put(_cancel, "Cancel", 120, "minus.png", (_, _) => Close());
        Put(_help, "Help", 228, "", (_, _) => Help.ShowHelp(this, Path.Combine(Path.GetDirectoryName(typeof(GroupsWindow).Assembly.Location)!, "Help", "gateway.chm"), "more/second page.htm"));
        Controls.AddRange(_groups, new Label { Text = "Status light", Bounds = new(12, 167, 100, 20) }, _light, _said, _ok, _cancel, _help);
        (AcceptButton, CancelButton) = (_ok, _cancel);
        ClientSize = new(344, 264);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Text = "Groups";
        ResumeLayout(false);

        void Put(Button b, string text, int x, string sign, EventHandler pressed)
        {
            (b.Text, b.Bounds, b.ImageList, b.ImageKey, b.TextImageRelation) = (text, new(x, 224, 100, 28), _signs, sign, TextImageRelation.ImageBeforeText);
            b.Click += pressed;
        }
    }

    private ParameterInstanceRef Setting(string name) => _device.ParameterInstanceRefs.FindByName(name);

    private void DrawLight(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        e.DrawBackground();
        using (var light = new SolidBrush(Lights[e.Index].Color)) e.Graphics.FillRectangle(light, e.Bounds.X + 2, e.Bounds.Y + 2, 20, e.Bounds.Height - 4);
        using (var text = new SolidBrush(e.ForeColor)) e.Graphics.DrawString(Lights[e.Index].Name, e.Font!, text, e.Bounds.X + 26, e.Bounds.Y + 1);
        e.DrawFocusRectangle();
    }

    /// <summary>The button in a row makes the lamps of its group blink.</summary>
    private async void Blink(object? sender, DataGridViewCellEventArgs e)
    {
        if (e is not { ColumnIndex: 2, RowIndex: >= 0 }) return;
        try
        {
            await using var gateway = await ((Root)_device.Root).CreateDeviceManagementAsync(_device, false);
            await gateway.ConnectAsync(CancellationToken.None);
            var (code, _) = await gateway.InvokeFunctionPropertyAsync(5, 200, [0, 2, (byte)(e.RowIndex + 1)]);
            _said.Text = code == 0 ? $"Group {e.RowIndex + 1} blinks" : $"Group {e.RowIndex + 1} has no lamps";
        }
        catch (OnlineManagementException x) { _said.Text = $"The gateway does not answer: {x.Message}"; }
    }

    /// <summary>All of it is one step for whoever wants to undo it.</summary>
    private void Take(object? sender, EventArgs e)
    {
        using (var step = _project.UndoManager.OpenMarker("Groups of the gateway"))
        {
            for (var g = 1; g <= 4; g++) Setting("fade" + g).Value = byte.Parse(((string)_groups[1, g - 1].Value!).Split(' ')[0]);
            if (_light.SelectedIndex >= 0) Setting("light").Value = Lights[_light.SelectedIndex].Color;
            step.Commit();
        }
        DialogResult = DialogResult.OK;
    }
}
