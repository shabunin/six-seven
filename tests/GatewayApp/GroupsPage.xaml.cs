using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GatewayApp;

/// <summary>A list for each group. A lamp gets into another one by dragging it there, and in no other way.</summary>
public partial class GroupsPage : UserControl
{
    private readonly Line _line = null!;
    private Point? _pressed;

    public GroupsPage() => InitializeComponent();
    internal GroupsPage(Line line) : this()
    {
        _line = line;
        for (var g = 0; g <= 4; g++)
        {
            var list = new ListBox { Tag = g, AllowDrop = true, MinHeight = 120 };
            list.PreviewMouseLeftButtonDown += (_, e) => _pressed = e.GetPosition(this);
            list.PreviewMouseLeftButtonUp += (_, _) => _pressed = null;
            list.PreviewMouseMove += Take;
            list.DragOver += (_, e) => (e.Effects, e.Handled) = (e.Data.GetDataPresent(typeof(Lamp)) ? DragDropEffects.Move : DragDropEffects.None, true);
            list.Drop += Put;
            Groups.Children.Add(new HeaderedContentControl { Header = g == 0 ? "No group" : $"Group {g}", Content = list, Margin = new(4) });
        }
        line.Changed += Fill;
        Fill();
    }

    private void Fill()
    {
        foreach (var list in Groups.Children.Cast<HeaderedContentControl>().Select(c => (ListBox)c.Content))
            list.ItemsSource = _line.Lamps.Where(l => l.Group == (int)list.Tag).OrderBy(l => l.Number).ToList();
    }

    private void Take(object sender, MouseEventArgs e)
    {
        if (_pressed is not { } from || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - from).Length < 5 || ((ListBox)sender).SelectedItem is not Lamp lamp) return;
        _pressed = null;
        DragDrop.DoDragDrop((ListBox)sender, new DataObject(typeof(Lamp), lamp), DragDropEffects.Move);
    }

    private static void Put(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(Lamp)) is Lamp lamp) lamp.Group = (int)((ListBox)sender).Tag;
    }
}
