using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Sdk;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Some questions before something is done, and what is done with the answers.</summary>
internal sealed record Form(string Title, string Ok, IReadOnlyList<FormLine> Lines, Func<IReadOnlyList<DomObject>> Do)
{
    public static TextLine Text(string label, string value = "", string? hint = null, bool isLong = false) => new(label) { Label = label, Value = value, Hint = hint, IsLong = isLong };
    public static SecretLine Secret(string label, string? hint = null) => new(label) { Label = label, Hint = hint };
    public static TextLine Number(string label, int value, string? hint = null) => Text(label, $"{value}", hint);
    public static ChoiceLine Choice(string label, IReadOnlyList<Choice> choices, string? value = null) => new(label) { Label = label, Choices = choices, Value = value ?? choices[0].Value };
    public static CheckLine Check(string label, bool value) => new(label) { Label = label, Value = value ? "true" : "false" };
    public static NoteLine Note(string text) => new(text) { Label = text };

    public static int Read(TextLine line, int least, int most) => int.TryParse(line.Value.Trim(), out var n) && n >= least && n <= most ? n : throw new ValueException($"{line.Label} must be between {least} and {most}.");
}

/// <summary>Asks the questions of a form. It stays open for as long as something is wrong with the answers.</summary>
internal sealed class FormWindow : DialogWindow
{
    private readonly TextBlock _error = new() { Ink = Palette.Error, TextWrapping = TextWrapping.Wrap };

    public FormWindow(Window? owner, Form form)
    {
        (Title, Owner, Width, SizeToContent, WindowStartupLocation, ShowInTaskbar) = (form.Title, owner, Looks.Grow(520), SizeToContent.Height, WindowStartupLocation.CenterOwner, false);
        Form = form;
        var ok = new PushButton { Content = form.Ok, IsDefault = true, MinWidth = 90 };
        ok.Click += (_, _) => Accept();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(new PushButton { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) });
        var all = new DockPanel { Margin = new Thickness(8) };
        foreach (var bottom in new UIElement[] { buttons, _error }) { DockPanel.SetDock(bottom, Dock.Bottom); all.Children.Add(bottom); }
        // Words keep away from the questions before and after them.
        for (var i = 1; i < form.Lines.Count; i++)
        {
            if (form.Lines[i - 1] is NoteLine before && form.Lines[i] is ValueLine) before.Below = 6;
            if (form.Lines[i - 1] is ValueLine && form.Lines[i] is NoteLine after) after.Above = 6;
        }
        Lines = new LinesView { IsForm = true, ItemsSource = new ObservableCollection<FormLine>(form.Lines) };
        all.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 560, Content = Lines });
        Content = all;
        Loaded += (_, _) => Lines.FocusFirst();
    }

    public Form Form { get; }
    public LinesView Lines { get; }
    /// <summary>What was made.</summary>
    public IReadOnlyList<DomObject> Made { get; private set; } = [];

    internal void Accept()
    {
        // What was typed last counts too, although the field still has the keyboard.
        if (Keyboard.FocusedElement is TextBox box && IsAncestorOf(box)) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        try { Made = Form.Do(); }
        catch (Exception e) when (ValueLine.IsRefusal(e) || e is IOException or UnauthorizedAccessException or InvalidDataException) { _error.Text = e.Message; return; }
        // The user did not want to wait for it any longer, and may want to change something.
        catch (OperationCanceledException) { _error.Text = ""; return; }
        DialogResult = true;
    }
}

/// <summary>A row of a table that gets its columns only when it is made.</summary>
internal sealed class Pick(object item, params string[] cells)
{
    public object Of { get; } = item;
    public string this[int column] => cells[column];
}

