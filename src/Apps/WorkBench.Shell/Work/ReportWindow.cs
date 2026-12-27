using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>Shows the report of a project as it will be printed, with the chapters that are wanted.</summary>
internal sealed class ReportWindow : DialogWindow
{
    private readonly ProjectWorkspace _model;
    private readonly IReadOnlyList<Device> _selected;
    private readonly List<(CheckBox Box, Chapters Chapter)> _chapters = [];
    private readonly CheckBox _only;
    private readonly TextBlock _word = new() { Ink = Palette.Error, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private bool _isStale;

    public ReportWindow(Window? owner, ProjectWorkspace model, IReadOnlyList<Device> selected)
    {
        (_model, _selected) = (model, selected);
        (Title, Owner, Width, Height, WindowStartupLocation, ShowInTaskbar) = ("Print Project", owner, Looks.Grow(980), Looks.Grow(760), WindowStartupLocation.CenterOwner, false);

        var chapters = new StackPanel { MinWidth = 190, Margin = new Thickness(0, 0, 10, 0) };
        void Box(string text, Chapters chapter, bool on, double indent = 0)
        {
            var b = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(indent, 3, 0, 3) };
            b.Click += (_, _) => Renew();
            _chapters.Add((b, chapter));
            chapters.Children.Add(b);
        }
        chapters.Children.Add(new TextBlock { Text = "Chapters", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        Box("_Devices", Chapters.Devices, true);
        Box("_Buildings", Chapters.Buildings, true);
        Box("Group _addresses", Chapters.Addresses, true);
        Box("Group _objects of devices", Chapters.Objects, selected.Count > 0);
        Box("Pa_rameters of devices", Chapters.Parameters, selected.Count > 0);
        Box("Include _unchanged parameters", Chapters.AllParameters, false, 16);
        _only = new CheckBox { Content = selected.Count == 1 ? "Details of the _selected device only" : $"Details of the {selected.Count} _selected devices only", IsChecked = selected.Count > 0, Margin = new Thickness(0, 12, 0, 3), Visibility = selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed };
        _only.Click += (_, _) => Renew();
        chapters.Children.Add(_only);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button Add(string text, Action? work)
        {
            var b = new PushButton { Content = text, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0), IsCancel = work == null };
            if (work != null) b.Click += (_, _) => { _word.Text = ""; try { work(); } catch (Exception e) when (Printing.IsTrouble(e)) { _word.Text = e.Message; } };
            buttons.Children.Add(b);
            return b;
        }
        Add("_Print…", Print);
        Add("Save as P_DF…", Save);
        Add("_Close", null);
        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_word);

        var all = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(chapters, Dock.Left);
        all.Children.Add(bottom);
        all.Children.Add(chapters);
        all.Children.Add(View);
        Content = all;
        Renew();
    }

    public FlowDocumentPageViewer View { get; } = new() { Ground = Palette.Desk };

    private FlowDocument Make(Size page) =>
        Report.Of(_model, _chapters.Where(c => c.Box.IsChecked == true).Aggregate(Chapters.None, (all, c) => all | c.Chapter), page, _only.IsChecked == true ? _selected : null);

    /// <summary>Several clicks in a row are answered once.</summary>
    private void Renew()
    {
        if (_isStale) return;
        _isStale = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _isStale = false;
            Mouse.OverrideCursor = Cursors.Wait;
            try { View.Document = Make(Printing.Usual); }
            finally { Mouse.OverrideCursor = null; }
        });
    }

    private void Print() => _word.Text = Printing.Print(_model.Project.Name, Make);
    private void Save() => Printing.Save(_model.Project.Name, Make(Printing.Usual));
}
