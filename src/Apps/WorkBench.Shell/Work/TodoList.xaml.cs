using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>Something that is still to be done in a project, or that is done.</summary>
public sealed class TodoLine(ToDoItem item)
{
    internal ToDoItem Item => item;
    public string Text => item.Description;
    public bool IsDone { get => item.CurrentStatus == ToDoItemStatus.Accomplished; set => item.CurrentStatus = value ? ToDoItemStatus.Accomplished : ToDoItemStatus.Open; }
}

/// <summary>The list of what is to be done in a project. It is kept in the project, so other KNX tools show it too.</summary>
public partial class TodoList : UserControl
{
    private ProjectWorkspace? _model;

    public TodoList() => InitializeComponent();

    internal void Show(ProjectWorkspace? model)
    {
        _model = model;
        var all = model?.Project.ToDoItems.Of<ToDoItem>().Select(i => new TodoLine(i)).ToList() ?? [];
        List.ItemsSource = all.Where(l => WithDone.IsChecked == true || !l.IsDone).OrderBy(l => l.IsDone).ToList();
        Empty.Text = List.Items.Count > 0 ? "" : all.Count > 0 ? "All is done." : "Write down what is still to be done in this project.";
        AddButton.IsEnabled = What.IsEnabled = model != null;
    }

    private void Renew(object sender, RoutedEventArgs e) => Show(_model);

    private void Add(object sender, RoutedEventArgs e)
    {
        var text = What.Text.Trim();
        if (_model is not { } m || text.Length == 0) return;
        m.Edit("Add to-do item", () => m.Project.ToDoItems.Add(text, "", ToDoItemStatus.Open));
        What.Clear();
        Show(m);
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (_model is not { } m || (sender as FrameworkElement)?.DataContext is not TodoLine line) return;
        m.Edit("Delete to-do item", () => m.Project.ToDoItems.Delete(line.Item));
        Show(m);
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Add(sender, e);
    }
}
