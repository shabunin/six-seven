using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace SixSeven.Host;

/// <summary>Puts a table into a grid: its columns, how their cells look, and the menu that chooses them.</summary>
internal static class GridColumns
{
    /// <summary>A text of several lines shows its first one, so that all rows are of the same height.</summary>
    private static readonly Style OneLine = new(typeof(TextBlock)) { Setters = { new Setter(FrameworkElement.MaxHeightProperty, Named.By(Letters.LineHeight)), new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis) } };
    private static readonly Style InHex = new(typeof(TextBlock), OneLine) { Setters = { new Setter(TextBlock.FontFamilyProperty, Named.By(Letters.CodeFont)) } };
    /// <summary>For signs: a tick is green, and a cross is red.</summary>
    internal static readonly Style InTheMiddle = MakeSign();

    private static Style MakeSign()
    {
        var style = new Style(typeof(TextBlock)) { Setters = { new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center), new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center) } };
        void When(string text, string name, bool isBold)
        {
            var trigger = new Trigger { Property = TextBlock.TextProperty, Value = text };
            trigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, Named.By(name)));
            if (isBold) trigger.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            style.Triggers.Add(trigger);
        }
        When("✓", Palette.Good, true);
        When("×", Palette.Error, true);
        When("–", Palette.Faint, false);
        return style;
    }

    /// <summary>What somebody else in the session has chosen has a frame in their colour.</summary>
    internal static readonly Style VisitedRow = MakeVisitedRow();
    private static Style MakeVisitedRow()
    {
        var visited = new DataTrigger { Binding = new Binding(nameof(Row.IsVisited)), Value = true };
        visited.Setters.Add(new Setter(Control.BorderBrushProperty, new Binding(nameof(Row.VisitColour))));
        visited.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        visited.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(nameof(Row.Visitors))));
        var style = new Style(typeof(DataGridRow), (Style)Application.Current.FindResource(Looks.Key("TableRow"))) { Triggers = { visited } };
        style.Seal();
        return style;
    }

    /// <summary>Gives the columns their widths for another font, size or bevel.</summary>
    internal static void Resize(DataGrid grid)
    {
        if (grid.Tag is not Column[] now) return;
        for (var i = 0; i < now.Length && i < grid.Columns.Count; i++)
        {
            var made = Make(now[i], false);
            if (made.Width.IsStar || made.Width.IsAuto) grid.Columns[i].MinWidth = made.MinWidth;
            else (grid.Columns[i].MinWidth, grid.Columns[i].Width) = (made.MinWidth, made.Width);
        }
    }

    /// <summary>Gives a grid the columns of a table, unless it has them already.</summary>
    /// <returns>Whether they are others than before.</returns>
    internal static bool Fill(DataGrid grid, ColumnSet table, bool canEdit)
    {
        var wanted = Preferences.Current.Shown(table);
        if (grid.Tag is Column[] now && now.SequenceEqual(wanted) && grid.Columns.Zip(wanted).All(c => c.First.IsReadOnly == !(canEdit && c.Second.CanEdit))) return false;
        grid.ItemsSource = null;
        grid.Columns.Clear();
        grid.Tag = wanted;
        foreach (var c in wanted) grid.Columns.Add(Make(c, canEdit && c.CanEdit));
        return true;
    }

    private static DataGridColumn Make(Column c, bool canEdit)
    {
        object header = c.Tip == null ? c.Header : new TextBlock { Text = c.Header, ToolTip = c.Tip };
        if (c.Look == ColumnLook.Shield) return new DataGridTemplateColumn
        {
            Header = new Glyph { Source = Icons.Shield, Width = 14, Height = 14, ToolTip = c.Tip }, IsReadOnly = true, Width = 30 + 2 * Looks.Size("BevelThin"), MinWidth = 30 + 2 * Looks.Size("BevelThin"),
            SortMemberPath = c.Property, CellTemplate = Shield
        };
        // The chips are the same in all rows, so the column is as wide as they are.
        if (c.Look == ColumnLook.Chips) return new DataGridTemplateColumn
        {
            Header = header, IsReadOnly = true, Width = DataGridLength.Auto, MinWidth = Looks.Grow(100), SortMemberPath = c.Order ?? c.Property,
            ClipboardContentBinding = new Binding(c.Property) { Mode = BindingMode.OneWay }, CellTemplate = Chips
        };
        // Where nothing can be changed the addresses are plain text.
        var column = c.Look == ColumnLook.Links && canEdit ? new LinksColumn() : new DataGridTextColumn { ElementStyle = c.Look switch { ColumnLook.Sign => InTheMiddle, ColumnLook.Code => InHex, _ => OneLine } };
        (column.Header, column.IsReadOnly, column.Binding) = (header, !canEdit, new Binding(c.Property) { Mode = canEdit ? BindingMode.TwoWay : BindingMode.OneWay });
        if (c.Order != null) column.SortMemberPath = c.Order;
        if (c.Look == ColumnLook.Sign)
        {
            // As wide as the heading needs, and no wider when the window is.
            var width = Math.Max(Looks.Grow(26) + 2 * Looks.Size("BevelThin"), TableGrid.RoomOf(c.Header) - 1);
            (column.MinWidth, column.Width) = (width, width);
            column.CellStyle = SignCell;
        }
        // Two group addresses have room side by side.
        else (column.MinWidth, column.Width) = (Math.Max(TableGrid.RoomOf(c.Sample ?? c.Header), Looks.Grow(c.Look == ColumnLook.Links ? 124 : c.Width < 0.7 ? 60 : 84)), new DataGridLength(c.Width, DataGridLengthUnitType.Star));
        return column;
    }

    /// <summary>The cells of the narrow columns have no room at the sides.</summary>
    private static readonly Style SignCell = new(typeof(DataGridCell), (Style)Application.Current.FindResource(Looks.Key("TableCell"))) { Setters = { new Setter(Control.PaddingProperty, new Thickness(0)) } };

    private static readonly DataTemplate Chips = MakeChips();
    private static DataTemplate MakeChips()
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var template = new DataTemplate { VisualTree = row };
        foreach (var (text, name, property) in DeviceRow.Parts)
        {
            var chip = new FrameworkElementFactory(typeof(Border), text);
            chip.SetResourceReference(Border.BackgroundProperty, Palette.Soft);
            chip.SetResourceReference(Border.BorderBrushProperty, Palette.Line);
            chip.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            chip.SetResourceReference(Border.CornerRadiusProperty, Letters.Small);
            chip.SetValue(Border.PaddingProperty, new Thickness(4, 1, 4, 1));
            chip.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 3, 0));
            chip.SetValue(FrameworkElement.ToolTipProperty, $"{name}: not loaded");
            var letters = new FrameworkElementFactory(typeof(TextBlock), text + "Text");
            letters.SetValue(TextBlock.TextProperty, text);
            letters.SetResourceReference(TextBlock.FontSizeProperty, Letters.CaptionSize);
            letters.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            letters.SetResourceReference(TextBlock.ForegroundProperty, Palette.Prefix + "OnSoft");
            chip.AppendChild(letters);
            row.AppendChild(chip);
            var loaded = new DataTrigger { Binding = new Binding(property) { Mode = BindingMode.OneWay }, Value = true };
            loaded.Setters.Add(new Setter(Border.BackgroundProperty, Named.By(Palette.GoodBack), text));
            loaded.Setters.Add(new Setter(Border.BorderBrushProperty, Named.By(Palette.GoodEdge), text));
            loaded.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, $"{name}: loaded", text));
            loaded.Setters.Add(new Setter(TextBlock.ForegroundProperty, Named.By(Palette.Prefix + "OnGoodBack"), text + "Text"));
            template.Triggers.Add(loaded);
        }
        return template;
    }

    private static readonly DataTemplate Shield = MakeShield();
    private static DataTemplate MakeShield()
    {
        var glyph = new FrameworkElementFactory(typeof(Glyph));
        glyph.SetValue(FrameworkElement.WidthProperty, 14.0);
        glyph.SetValue(FrameworkElement.HeightProperty, 14.0);
        glyph.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        var template = new DataTemplate { VisualTree = glyph };
        var secure = new DataTrigger { Binding = new Binding(nameof(Row.IsSecure)), Value = true };
        glyph.Name = "Mark";
        secure.Setters.Add(new Setter(Glyph.SourceProperty, Icons.Shield, "Mark"));
        template.Triggers.Add(secure);
        return template;
    }

    /// <summary>The rows stand under the headings of the things they are from, or in one row.</summary>
    public static void Group(DataGrid grid, bool isGrouped)
    {
        var groups = grid.Items.GroupDescriptions;
        if (groups == null || groups.Count > 0 == isGrouped) return;
        groups.Clear();
        if (isGrouped) groups.Add(new PropertyGroupDescription(nameof(Row.Group)));
    }

    /// <summary>What stands above a column: its name in the menu that chooses columns.</summary>
    private static string NameOf(Column c) => c.Look == ColumnLook.Shield ? c.Header : c.Tip != null && c.Header.Length <= 7 ? $"{c.Header}: {c.Tip}" : c.Header;

    /// <summary>Fills a menu with the columns of a table. A click shows or hides one, and the menu stays open.</summary>
    internal static void FillChooser(ItemCollection menu, ColumnSet table, Action changed)
    {
        menu.Clear();
        var shown = Preferences.Current.Shown(table);
        var items = new List<MenuItem>();
        foreach (var c in table.Columns)
        {
            var item = new MenuItem { Header = NameOf(c), IsCheckable = true, IsChecked = shown.Contains(c), StaysOpenOnClick = true };
            item.Click += (_, e) =>
            {
                e.Handled = true;
                Preferences.Current.Show(table, c, item.IsChecked);
                Renew();
                changed();
            };
            items.Add(item);
            menu.Add(item);
        }
        menu.Add(new Separator());
        var reset = new MenuItem { Header = "_Default columns", StaysOpenOnClick = true };
        reset.Click += (_, e) => { e.Handled = true; Preferences.Current.Reset(table); Renew(); changed(); };
        menu.Add(reset);

        // The last column cannot be hidden, so the marks are read again.
        void Renew()
        {
            var now = Preferences.Current.Shown(table);
            for (var i = 0; i < items.Count; i++) items[i].IsChecked = now.Contains(table.Columns[i]);
        }
    }

    /// <summary>The right button on a heading opens the list of the columns, and not the menu of the rows.</summary>
    internal static void ChooseColumnsAtHeadings(DataGrid grid, Func<ColumnSet?> table, Action changed) => grid.ContextMenuOpening += (_, e) =>
    {
        if (!IsHeading(e.OriginalSource) || table() is not { } t) return;
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = grid, Placement = PlacementMode.MousePoint };
        FillChooser(menu.Items, t, changed);
        menu.IsOpen = true;
    };

    private static bool IsHeading(object what) => TableGrid.Around<DataGridColumnHeader>(what) != null || TableGrid.Around<DataGridColumnHeadersPresenter>(what) != null;
}
