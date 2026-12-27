#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MS.Internal.PresentationFramework;
using Portable.Framework;

namespace MS.Internal.Printing;

/// <summary>What the dialog of WPF opens: here a window made of its own controls, on every system.</summary>
internal sealed class Win32PrintDialog
{
    internal PrintTicket? PrintTicket { get; set; }
    internal PrintQueue? PrintQueue { get; set; }
    internal uint MinPage { get; set; } = 1;
    internal uint MaxPage { get; set; } = 9999;
    internal PageRangeSelection PageRangeSelection { get; set; }
    internal PageRange PageRange { get; set; }
    internal bool PageRangeEnabled { get; set; }
    internal bool SelectedPagesEnabled { get; set; }
    internal bool CurrentPageEnabled { get; set; }

    public uint ShowDialog()
    {
        var w = new PrintWindow(this);
        if (Portable.Windows.Window.Active is { } owner)
        {
            new WindowInteropHelper(w).Owner = owner.Root.Handle;
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        return w.ShowDialog() == true ? NativeMethods.PD_RESULT_PRINT : NativeMethods.PD_RESULT_CANCEL;
    }
}

/// <summary>Asks which printer is to print, on what paper and how much of it.</summary>
internal sealed class PrintWindow : Window
{
    private sealed record Choice<T>(string Name, T What) { public override string ToString() => Name; }

    private readonly Win32PrintDialog _for;
    private readonly ComboBox _printers = new() { Name = "Printers" }, _papers = new() { Name = "Papers" }, _ways = new() { Name = "Orientation" }, _sides = new() { Name = "Sides" };
    private readonly TextBox _copies = new() { Name = "Copies", Padding = SystemWindow.FieldRoom, Width = 48, HorizontalAlignment = HorizontalAlignment.Left }, _range = new() { Name = "Range", Padding = SystemWindow.FieldRoom, Width = 96, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _collate = new() { Content = "Co_llate", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, _color = new() { Content = "_Color" };
    private readonly RadioButton _all = new() { Content = "_All pages" }, _current = new() { Content = "Curr_ent page" }, _selected = new() { Content = "_Selection" }, _some = new() { Content = "_Pages", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _about = new() { Opacity = Portable.Windows.Cells.On ? 1 : .8, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<string, PrintTicket> _tickets = [];

    internal PrintWindow(Win32PrintDialog dialog)
    {
        _for = dialog;
        SystemWindow.Dress(this);
        (Title, SizeToContent, Width, ResizeMode) = ("Print", SizeToContent.Height, 420, ResizeMode.NoResize);
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var table = new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
        void Line(string name, UIElement what, FrameworkElement? target = null)
        {
            var row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            if (name.Length > 0)
            {
                var label = new Label { Content = name, Target = target ?? what as FrameworkElement, Padding = new Thickness(0, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(label, row);
                table.Children.Add(label);
            }
            ((FrameworkElement)what).Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(what, row);
            Grid.SetColumn(what, 1);
            table.Children.Add(what);
        }
        static StackPanel Beside(params UIElement[] all)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var e in all) p.Children.Add(e);
            return p;
        }
        Line("Pri_nter", _printers);
        Line("", _about);
        Line("Pap_er", _papers);
        Line("_Orientation", _ways);
        Line("Cop_ies", Beside(_copies, _collate), _copies);
        Line("Si_des", _sides);
        Line("", _color);
        var which = new StackPanel { Children = { _all, _current, _selected, Beside(_some, _range) } };
        if (dialog.PageRangeEnabled || dialog.CurrentPageEnabled || dialog.SelectedPagesEnabled) Line("Pages", which, _all);

        var ok = SystemWindow.Button("_Print", isDefault: true);
        ok.Name = "Accept";
        ok.Click += (_, _) => Accept();
        var cancel = SystemWindow.Button("Cancel", isCancel: true);
        Content = new StackPanel
        {
            Margin = new Thickness(12),
            Children = { table, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { ok, cancel } } },
        };

        foreach (var name in new[] { "Portrait", "Landscape" }) _ways.Items.Add(name);
        (_current.Visibility, _selected.Visibility) = (Shown(dialog.CurrentPageEnabled), Shown(dialog.SelectedPagesEnabled));
        _some.Visibility = _range.Visibility = Shown(dialog.PageRangeEnabled);
        _range.Text = dialog.PageRange is { PageFrom: > 0, PageTo: > 0 } r ? r.ToString() : $"{dialog.MinPage}-{dialog.MaxPage}";
        _range.GotKeyboardFocus += (_, _) => _some.IsChecked = true;
        (dialog.PageRangeSelection switch
        {
            PageRangeSelection.UserPages when dialog.PageRangeEnabled => _some,
            PageRangeSelection.CurrentPage when dialog.CurrentPageEnabled => _current,
            PageRangeSelection.SelectedPages when dialog.SelectedPagesEnabled => _selected,
            _ => _all,
        }).IsChecked = true;

        foreach (var q in new LocalPrintServer().GetPrintQueues()) _printers.Items.Add(new Choice<PrintQueue>(q.FullName, q));
        var before = dialog.PrintQueue?.FullName ?? LocalPrintServer.GetDefaultPrintQueue().FullName;
        PrintQueue? last = null;
        _printers.SelectionChanged += (_, _) =>
        {
            if (Queue is not { } queue) return;
            if (last != null) _tickets[last.FullName] = Ticket(last);
            Show(last = queue);
        };
        _printers.SelectedItem = _printers.Items.Cast<Choice<PrintQueue>>().FirstOrDefault(p => p.Name == before) ?? _printers.Items[0];
    }

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;
    private PrintQueue? Queue => (_printers.SelectedItem as Choice<PrintQueue>)?.What;

    /// <summary>Puts into the window what this printer can do and what is asked of it.</summary>
    private void Show(PrintQueue queue)
    {
        var can = queue.GetPrintCapabilities();
        if (!_tickets.TryGetValue(queue.FullName, out var ticket))
            ticket = _for.PrintTicket is { } given ? queue.MergeAndValidatePrintTicket(queue.UserPrintTicket, given).ValidatedPrintTicket : queue.UserPrintTicket;
        _about.Text = string.Join(", ", new[] { queue.Comment, queue.Location }.Where(static t => t is { Length: > 0 }));
        _about.Visibility = Shown(_about.Text.Length > 0);

        _papers.Items.Clear();
        foreach (var size in can.PageMediaSizeCapability)
        {
            if (size is not { Width: > 0 and var w, Height: > 0 and var h }) continue;
            var name = Portable.Printing.Paper.Of(queue.Printer.Papers, Portable.Printing.Paper.FromUnits(w), Portable.Printing.Paper.FromUnits(h))?.Name ?? size.PageMediaSizeName?.ToString() ?? "";
            _papers.Items.Add(new Choice<PageMediaSize>(string.Create(CultureInfo.CurrentCulture, $"{name}  {w / 96 * 25.4:0} × {h / 96 * 25.4:0} mm"), size));
        }
        var now = ticket.PageMediaSize;
        _papers.SelectedItem = _papers.Items.Cast<Choice<PageMediaSize>>().FirstOrDefault(p => now?.PageMediaSizeName is { } n && n != PageMediaSizeName.Unknown ? p.What.PageMediaSizeName == n : Math.Abs((p.What.Width - now?.Width) ?? 99) < 4 && Math.Abs((p.What.Height - now?.Height) ?? 99) < 4) ?? (_papers.Items.Count > 0 ? _papers.Items[0] : null);
        _ways.SelectedIndex = ticket.PageOrientation is PageOrientation.Landscape or PageOrientation.ReverseLandscape ? 1 : 0;

        var copies = can.MaxCopyCount > 1;
        (_copies.Text, _copies.IsEnabled) = ((copies ? ticket.CopyCount ?? 1 : 1).ToString(CultureInfo.CurrentCulture), copies);
        (_collate.IsChecked, _collate.IsEnabled) = (ticket.Collation != Collation.Uncollated, copies);

        _sides.Items.Clear();
        foreach (var (name, what) in new[] { ("One-sided", Duplexing.OneSided), ("Two-sided, long edge", Duplexing.TwoSidedLongEdge), ("Two-sided, short edge", Duplexing.TwoSidedShortEdge) })
            if (what == Duplexing.OneSided || can.DuplexingCapability.Contains(what)) _sides.Items.Add(new Choice<Duplexing>(name, what));
        _sides.SelectedItem = _sides.Items.Cast<Choice<Duplexing>>().FirstOrDefault(s => s.What == ticket.Duplexing) ?? _sides.Items[0];
        _sides.IsEnabled = _sides.Items.Count > 1;
        _color.IsEnabled = can.OutputColorCapability.Contains(OutputColor.Color);
        _color.IsChecked = _color.IsEnabled && ticket.OutputColor is not (OutputColor.Monochrome or OutputColor.Grayscale);
    }

    private PrintTicket Ticket(PrintQueue queue)
    {
        // What the window does not show stays as it was.
        var t = (_tickets.GetValueOrDefault(queue.FullName) ?? _for.PrintTicket ?? queue.UserPrintTicket).Clone();
        if (_papers.SelectedItem is Choice<PageMediaSize> paper) t.PageMediaSize = paper.What;
        t.PageOrientation = _ways.SelectedIndex == 1 ? PageOrientation.Landscape : PageOrientation.Portrait;
        t.CopyCount = int.TryParse(_copies.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) && n > 0 ? n : 1;
        if (_collate.IsEnabled) t.Collation = _collate.IsChecked == true ? Collation.Collated : Collation.Uncollated;
        if (_sides.SelectedItem is Choice<Duplexing> sides && _sides.IsEnabled) t.Duplexing = sides.What;
        if (_color.IsEnabled) t.OutputColor = _color.IsChecked == true ? OutputColor.Color : OutputColor.Monochrome;
        return t;
    }

    /// <summary>Like "3", "2-5" or "4-".</summary>
    private PageRange? Range()
    {
        var parts = _range.Text.Split('-', StringSplitOptions.TrimEntries);
        int? Number(string text, uint other) => text.Length == 0 ? (int)other : int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out var n) ? n : null;
        if (parts.Length > 2 || _range.Text.Trim().Length == 0 || Number(parts[0], _for.MinPage) is not { } from) return null;
        var to = parts.Length == 1 ? from : Number(parts[1], _for.MaxPage);
        return from >= _for.MinPage && to >= from && to <= _for.MaxPage ? new PageRange(from, to.Value) : null;
    }

    private void Accept()
    {
        if (Queue is not { } queue) return;
        if (_some.IsChecked == true)
        {
            if (Range() is not { } range)
            {
                MessageBox.Show(this, $"Enter a page or a page range between {_for.MinPage} and {_for.MaxPage}, for example {_for.MinPage}-{_for.MaxPage}.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                _range.Focus();
                return;
            }
            _for.PageRange = range;
        }
        _for.PageRangeSelection = _some.IsChecked == true ? PageRangeSelection.UserPages : _current.IsChecked == true ? PageRangeSelection.CurrentPage : _selected.IsChecked == true ? PageRangeSelection.SelectedPages : PageRangeSelection.AllPages;
        (_for.PrintQueue, _for.PrintTicket) = (queue, Ticket(queue));
        DialogResult = true;
    }
}
