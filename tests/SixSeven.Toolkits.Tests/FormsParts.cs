using System.Drawing;
using System.IO;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Windows.Forms.Integration;
using F = System.Windows.Forms;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace SixSeven.Toolkits.Tests;

#pragma warning disable CA1416 // System.Drawing works on every system through our own library.

/// <summary>The smaller parts of Windows Forms that apps use. The values are those that Windows gives.</summary>
public class FormsParts : Desk
{
    private static IEnumerable<T> Parts<T>(Window w) => Below(w).OfType<T>();
    private static Window Page(F.Control c, int width = 400, int height = 200) => Show("Parts", new UserControl { Content = new WindowsFormsHost { Child = c }, Width = width, Height = height });
    private const string Signs = "SixSeven.Toolkits.Tests.Signs.";

    // .NET looks once whether it may read such lists. The program says so when it begins, and so do these tests.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Begin() => Host.OldFramework.AllowResources();
#pragma warning restore CA2255

    /// <summary>The color that is seen in an element at a place.</summary>
    private static Color At(Window w, UIElement e, double x, double y)
    {
        using var all = new Bitmap(new MemoryStream(Picture(w)!));
        var p = e.TranslatePoint(new(x, y), (UIElement)PresentationSource.FromVisual(w)!.RootVisual!);
        return Color.FromArgb(all.GetPixel((int)p.X, (int)p.Y).ToArgb());
    }
    /// <summary>The picture comes a little later than what is said.</summary>
    private static void Shows(Color color, Window w, UIElement e, double x, double y)
    {
        for (var i = 0; i < 50 && At(w, e, x, y).ToArgb() != color.ToArgb(); i++) Settle(20);
        Assert.Equal(color.ToArgb(), At(w, e, x, y).ToArgb());
    }

    /// <summary>The files were made by Windows Forms in Windows, out of five signs of our own.</summary>
    [Theory]
    [InlineData(8, 24)]
    [InlineData(24, 16)]
    [InlineData(32, 16)]
    public void AListOfPicturesIsReadFromResources(int depth, int side) => On(() =>
    {
        AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true); // As for an app that has such lists.
        var from = new ResourceManager($"{Signs}signs-{depth}-{side}", typeof(FormsParts).Assembly);
        var list = new F.ImageList { ImageStream = (F.ImageListStreamer)from.GetObject("signs.ImageStream")!, TransparentColor = Color.Transparent };
        Assert.Equal((5, new Size(side, side)), (list.Images.Count, list.ImageSize));
        using var all = new Bitmap(typeof(FormsParts).Assembly.GetManifestResourceStream($"{Signs}signs-{side}.png")!);
        var wrong = 0;
        for (var i = 0; i < 5; i++)
        {
            using var one = new Bitmap(list.Images[i]);
            for (var x = 0; x < side; x++)
                for (var y = 0; y < side; y++)
                    if (one.GetPixel(x, y) is var is1 && all.GetPixel(i * side + x, y) is var should && (is1.A, should.A) != (0, 0) && is1.ToArgb() != should.ToArgb()) wrong++;
        }
        Assert.Equal(0, wrong);
    });

    /// <summary>A form that can be translated has not only its words in the resources, but its places, sizes and margins too. The file was written by Windows Forms in Windows.</summary>
    [Fact]
    public void AFormTakesItsLooksFromResources() => On(() =>
    {
        AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true); // As for an app that has such a form.
        using var form = new WordsForm();
        Assert.Equal(("Words out of the resources", new Size(320, 200), F.FormStartPosition.CenterScreen, new F.Padding(3)), (form.Text, form.ClientSize, form.StartPosition, form.Padding));
        Assert.Equal(("Arial", 9.75f, System.Drawing.FontStyle.Bold | System.Drawing.FontStyle.Italic), (form.Font.OriginalFontName ?? form.Font.Name, form.Font.Size, form.Font.Style));
        Assert.Equal(new Size(16, 16), form.Icon!.Size);
        var b = form.Search;
        Assert.Equal(("Search the lamps", new Point(200, 160), new Size(110, 30), 7), (b.Text, b.Location, b.Size, b.TabIndex));
        Assert.Equal((F.AnchorStyles.Bottom | F.AnchorStyles.Right, F.FlatStyle.Flat, ContentAlignment.MiddleLeft), (b.Anchor, b.FlatStyle, b.ImageAlign));
        Assert.Equal((1, 2, 3, 4, -1), (b.Margin.Left, b.Margin.Top, b.Margin.Right, b.Margin.Bottom, b.Margin.All));
        Assert.Equal(new Size(16, 16), b.Image!.Size);
        Assert.Equal(("First connect the gateway.", F.DockStyle.Top, false, ContentAlignment.MiddleCenter), (form.Hint.Text, form.Hint.Dock, form.Hint.AutoSize, form.Hint.TextAlign));
        Assert.Equal(F.PictureBoxSizeMode.CenterImage, form.Sign.SizeMode);
    });

    private static F.Form Telling(string name, List<string> told, bool topLevel)
    {
        var f = new F.Form { Text = name, TopLevel = topLevel, ClientSize = new(200, 100), StartPosition = F.FormStartPosition.CenterScreen };
        f.Load += (_, _) => told.Add($"{name} load");
        f.Shown += (_, _) => told.Add($"{name} shown");
        f.VisibleChanged += (_, _) => told.Add($"{name} visible {f.Visible}");
        f.HandleCreated += (_, _) => told.Add($"{name} handle");
        f.FormClosing += (_, e) => told.Add($"{name} closing {e.CloseReason}");
        f.FormClosed += (_, e) => told.Add($"{name} closed {e.CloseReason}");
        f.Disposed += (_, _) => told.Add($"{name} disposed");
        return f;
    }

    /// <summary>Apps put a form into their page and count on it that it has loaded at once. What is told, and when, is as in Windows.</summary>
    [Fact]
    public void AFormStandsInAPageOrInAPanel() => On(() =>
    {
        List<string> told = [];
        string[] Told() { string[] t = [.. told]; told.Clear(); return t; }

        // In a page of WPF the host shows it.
        var page = Telling("page", told, false);
        var inIt = new F.Label { Text = "in the form", Dock = F.DockStyle.Fill };
        page.Controls.Add(inIt);
        Assert.Equal((false, false), (page.Visible, inIt.Visible));
        Assert.Equal("The child control cannot be a top-level form.", Assert.Throws<ArgumentException>(() => new WindowsFormsHost { Child = Telling("top", told, true) }).Message.Split(" (")[0]);
        var host = new WindowsFormsHost { Child = page };
        Assert.Equal(["page handle", "page load", "page visible True"], Told());
        Assert.Equal((true, true, false), (page.Visible, inIt.Visible, page.ControlBox));
        Show("Parts", new UserControl { Content = host, Width = 400, Height = 200 });
        Settle();
        Assert.Equal(["page shown"], Told());
        Assert.True(Sees("in the form"));
        page.Hide();
        Settle();
        Assert.Equal(["page visible False"], Told());
        Assert.False(Sees("in the form"));
        page.Show();
        Settle();
        Assert.Equal(["page visible True"], Told());
        page.Close();
        Settle();
        Assert.Equal(["page closing UserClosing", "page closed UserClosing", "page visible False", "page disposed"], Told());
        Assert.False(Sees("in the form"));

        // In a panel it waits until it is shown.
        var panel = new F.Panel();
        Page(panel);
        var a = Telling("a", told, false);
        panel.Controls.Add(a);
        a.Controls.Add(new F.Label { Text = "in the panel", Dock = F.DockStyle.Fill });
        Settle();
        Assert.Equal((false, false), (a.Visible, Sees("in the panel")));
        Assert.DoesNotContain("a load", Told());
        a.Show();
        Settle();
        Assert.Equal(["a load", "a visible True", "a shown"], Told());
        Assert.True(Sees("in the panel"));
        F.FormClosingEventHandler no = (_, e) => e.Cancel = true;
        a.FormClosing += no;
        a.Close();
        Assert.Equal((false, 1), (a.IsDisposed, panel.Controls.Count));
        a.FormClosing -= no;
        a.Close();
        Assert.Equal((true, 0), (a.IsDisposed, panel.Controls.Count));
        Assert.Throws<ArgumentException>(() => panel.Controls.Add(Telling("top", told, true)));
        Assert.Throws<InvalidOperationException>(() => Telling("e", told, false).ShowDialog());
        Assert.True(((Func<bool>)(() => { var b = new F.Button { Visible = false }; _ = new WindowsFormsHost { Child = b }; return b.Visible; }))());
        told.Clear();

        // With a window of its own.
        var w = Telling("w", told, true);
        var button = new F.Button();
        w.Controls.Add(button);
        Assert.Equal((false, false), (w.Visible, button.Visible));
        w.Show();
        Assert.Equal(["w handle", "w load", "w visible True"], Told());
        Assert.Equal((true, true), (w.Visible, button.Visible));
        Settle();
        Assert.Equal(["w shown"], Told());
        Assert.Throws<InvalidOperationException>(() => w.ShowDialog());
        w.Hide();
        w.Show();
        Settle();
        Assert.Equal(["w visible False", "w visible True"], Told());
        w.Close();
        Assert.Equal(["w closing UserClosing", "w closed UserClosing", "w disposed"], Told());
        Assert.Equal((false, true), (w.Visible, w.IsDisposed));
        Assert.Throws<ObjectDisposedException>(w.Show);
    });

    [Fact]
    public void APictureIsFoundByItsNumberOrItsName() => On(() =>
    {
        static Bitmap Of(Color c) { var b = new Bitmap(16, 16); using var g = Graphics.FromImage(b); g.Clear(c); return b; }
        var list = new F.ImageList();
        Assert.Equal((new Size(16, 16), F.ColorDepth.Depth8Bit, Color.Transparent), (list.ImageSize, list.ColorDepth, list.TransparentColor));
        list.Images.Add("Red", Of(Color.Red));
        list.Images.Add(Of(Color.Blue));
        list.Images.SetKeyName(1, "blue");
        Assert.Equal((0, 1, -1, null), (list.Images.IndexOfKey("red"), list.Images.IndexOfKey("BLUE"), list.Images.IndexOfKey("green"), list.Images["green"]));

        var button = new F.Button { ImageList = list, ImageKey = "blue", Size = new(60, 40) };
        Assert.Equal(("blue", -1), (button.ImageKey, button.ImageIndex));
        var w = Page(new F.Panel { Controls = { button } });
        var picture = Parts<System.Windows.Controls.Image>(w).Single();
        Shows(Color.Blue, w, picture, 8, 8);
        // The one that is said last counts.
        button.ImageIndex = 0;
        Settle();
        Assert.Equal("", button.ImageKey);
        Shows(Color.Red, w, Parts<System.Windows.Controls.Image>(w).Single(), 8, 8);
        list.TransparentColor = Color.Red;
        using (var none = new Bitmap(list.Images[0])) Assert.Equal(0, none.GetPixel(8, 8).A);
    });

    [Fact]
    public void AnAppDrawsTheThingsOfAList() => On(() =>
    {
        var box = new F.ComboBox { DrawMode = F.DrawMode.OwnerDrawFixed, DropDownStyle = F.ComboBoxStyle.DropDownList, Width = 120 };
        Assert.Equal((15, 21), (box.ItemHeight, box.Height));
        box.Items.AddRange("red", "blue", "green");
        var states = new HashSet<F.DrawItemState>();
        box.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            states.Add(e.State);
            e.DrawBackground();
            using var brush = new SolidBrush(Color.FromName((string)box.Items[e.Index]!));
            e.Graphics.FillRectangle(brush, new Rectangle(e.Bounds.X, e.Bounds.Y, 40, e.Bounds.Height));
            e.DrawFocusRectangle();
        };
        box.SelectedIndex = 1;
        var w = Page(new F.Panel { Controls = { box } });
        var shown = Parts<ComboBox>(w).Single();
        Shows(Color.Blue, w, shown, 20, 10);
        Assert.Contains(F.DrawItemState.ComboBoxEdit, states);
        // The list is drawn too, and the one that would be taken looks different.
        var chosen = 0;
        box.SelectedIndexChanged += (_, _) => chosen = box.SelectedIndex;
        Click(shown);
        Assert.True(box.DroppedDown);
        Press(Down);
        Assert.Contains(states, s => (s & F.DrawItemState.Selected) != 0 && (s & F.DrawItemState.ComboBoxEdit) == 0);
        Press(Enter);
        Assert.Equal((2, false), (chosen, box.DroppedDown));
        Shows(Color.Green, w, shown, 20, 10);
    });
    private const int Down = 40, Back = 8;

    [Fact]
    public void AMaskTakesOnlyWhatFits() => In("en-US", () =>
    {
        var plain = new F.MaskedTextBox();
        Assert.Equal(("", "", '_', false, F.MaskFormat.IncludeLiterals, F.InsertKeyMode.Default, true), (plain.Text, plain.Mask, plain.PromptChar, plain.BeepOnError, plain.TextMaskFormat, plain.InsertKeyMode, plain.MaskFull));
        var box = new F.MaskedTextBox("000.000") { Text = "12" };
        Assert.Equal(("12 .", false, false), (box.Text, box.MaskFull, box.MaskCompleted));
        box.Text = "192168";
        Assert.Equal(("192.168", true, true), (box.Text, box.MaskFull, box.MaskCompleted));

        box.Text = "";
        var refused = 0;
        box.MaskInputRejected += (_, _) => refused++;
        var w = Page(new F.Panel { Controls = { box } });
        var shown = Parts<TextBox>(w).Single();
        Assert.Equal("___.___", shown.Text);
        Click(shown);
        shown.CaretIndex = 0;
        Type("19x2168");
        Assert.Equal(("192.168", "192.168", 1), (box.Text, shown.Text, refused));
        Press(Back);
        Assert.Equal("192.16_", shown.Text);
        box.TextMaskFormat = F.MaskFormat.ExcludePromptAndLiterals;
        Assert.Equal("19216", box.Text);
    });

    [Fact]
    public void BarsShowHowFarItIs() => On(() =>
    {
        var bar = new F.StatusBar { Text = "Ready" };
        Assert.Equal((F.DockStyle.Bottom, new Size(100, 22), false), (bar.Dock, bar.Size, bar.ShowPanels));
        var one = bar.Panels.Add("first");
        bar.Panels.Add(new F.StatusBarPanel { Text = "second", AutoSize = F.StatusBarPanelAutoSize.Spring });
        Assert.Equal((100, 10, F.StatusBarPanelAutoSize.None, F.StatusBarPanelBorderStyle.Sunken, F.StatusBarPanelStyle.Text), (one.Width, one.MinWidth, one.AutoSize, one.BorderStyle, one.Style));

        var strip = new F.StatusStrip { Dock = F.DockStyle.Top };
        var progress = new F.ToolStripProgressBar();
        Assert.Equal((new Size(100, 15), 0, 100, 0), (progress.Size, progress.Minimum, progress.Maximum, progress.Value));
        var said = new List<string>();
        var split = new F.ToolStripSplitButton("Send");
        split.ButtonClick += (_, _) => said.Add("send");
        split.DropDownItems.Add("Send all").Click += (_, _) => said.Add("send all");
        var tools = new F.ToolStrip { Dock = F.DockStyle.Top };
        tools.Items.Add(split);
        strip.Items.Add(progress);
        progress.Value = 40;
        var w = Page(new F.Panel { Controls = { bar, strip, tools } });
        Assert.True(Sees("Ready"));
        Assert.False(Sees("first"));
        bar.ShowPanels = true;
        Settle();
        Assert.True(Sees("first"));
        Assert.True(Sees("second"));
        Assert.Equal((40, true), ((int)Parts<ProgressBar>(w).Single().Value, Parts<ProgressBar>(w).Single().IsVisible));
        Click("Send");
        Assert.Equal(["send"], said);
        Click("▾");
        Click("Send all");
        Assert.Equal(["send", "send all"], said);
    });

    [Fact]
    public void AWrongValueHasASignBesideIt() => On(() =>
    {
        var box = new F.TextBox { Bounds = new(20, 20, 100, 20) };
        var errors = new F.ErrorProvider();
        Assert.Equal((250, F.ErrorBlinkStyle.BlinkIfDifferentError, F.ErrorIconAlignment.MiddleRight, ""), (errors.BlinkRate, errors.BlinkStyle, errors.GetIconAlignment(box), errors.GetError(box)));
        var w = Page(new F.Panel { Controls = { box } });
        Assert.False(Sees("!"));
        errors.SetError(box, "Not a number");
        Settle();
        Assert.True(Sees("!"));
        var (sign, field) = (Find("!"), Place(Parts<TextBox>(w).Single()));
        Assert.Equal(50 + 8, sign.X - field.X, 1.0);
        errors.SetIconAlignment(box, F.ErrorIconAlignment.MiddleLeft);
        Settle();
        Assert.Equal(-50 - 8, Find("!").X - field.X, 1.0);
        errors.SetError(box, "");
        Settle();
        Assert.False(Sees("!"));
    });

    [Fact]
    public void ATableOfControlsHasLines() => On(() =>
    {
        var table = new F.TableLayoutPanel { Size = new(201, 51), ColumnCount = 2, RowCount = 1, CellBorderStyle = F.TableLayoutPanelCellBorderStyle.Single };
        table.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Percent, 50));
        table.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Percent, 50));
        F.Button[] b = [new() { Dock = F.DockStyle.Fill }, new() { Dock = F.DockStyle.Fill }];
        table.Controls.AddRange(b);
        Assert.Equal([new(4, 4, 93, 43), new Rectangle(104, 4, 93, 43)], b.Select(c => c.Bounds));
        var w = Page(new F.Panel { Controls = { table } });
        var at = Parts<FrameworkElement>(w).First(e => e.GetType().Name == "Face" && e is { ActualWidth: 201, ActualHeight: 51 });
        // There is a line between the two, and none beside it.
        Assert.NotEqual(At(w, at, 98, 25), At(w, at, 100, 25));
    });

    [Fact]
    public void HelpIsShownByTheProgram() => On(() =>
    {
        var asked = new List<string>();
        var was = Portable.HelpOfApps.Show;
        var file = Path.Combine(Path.GetTempPath(), $"help-{Guid.NewGuid():N}.chm");
        File.WriteAllText(file, "");
        try
        {
            Portable.HelpOfApps.Show = (f, page, _) => { asked.Add($"{(f == file ? "the file" : f)} {page ?? "-"}"); return true; };
            F.Help.ShowHelp(null, file);
            F.Help.ShowHelp(null, file, "page.htm");
            F.Help.ShowHelp(null, file, F.HelpNavigator.Topic, "other.htm");
            F.Help.ShowHelp(null, $"{file}::/first.htm");
            F.Help.ShowHelp(null, file, F.HelpNavigator.Index);
            Assert.Equal(["the file -", "the file page.htm", "the file other.htm", "the file /first.htm", "the file -"], asked);

            var said = new List<string>();
            Portable.Windows.HiddenHost.Answer = text => { said.Add(text); return null; };
            Page(new F.Panel());
            F.Help.ShowHelp(null, "missing.chm", "page.htm");
            Assert.Equal(["The help file does not exist.\nmissing.chm"], said);
            Assert.Equal(5, asked.Count);
        }
        finally { Portable.HelpOfApps.Show = was; Portable.Windows.HiddenHost.Answer = null; File.Delete(file); }
    });

    [Fact]
    public void AControlHearsTheMouseAsInWindows() => On(() =>
    {
        var said = new List<string>();
        var label = new F.Label { Text = "A label", AutoSize = false, Size = new(100, 40) };
        var button = new F.Button { Text = "A button", Bounds = new(0, 60, 100, 40) };
        foreach (var c in new F.Control[] { label, button })
        {
            c.Click += (_, _) => said.Add("click");
            c.DoubleClick += (_, _) => said.Add("double click");
            c.MouseDown += (_, e) => said.Add($"down {e.Button} {e.Clicks}");
            c.MouseClick += (_, e) => said.Add($"mouse click {e.Button}");
            c.MouseDoubleClick += (_, _) => said.Add("mouse double click");
            c.MouseUp += (_, _) => said.Add("up");
        }
        Page(new F.Panel { Controls = { label, button } });
        void Hears(string text, int times, int button, params string[] what) { said.Clear(); Pause(); ClickAt(Find(text), times, button); Assert.Equal(what, said); }
        Hears("A label", 1, 0, "down Left 1", "click", "mouse click Left", "up");
        Hears("A label", 1, 1, "down Right 1", "click", "mouse click Right", "up");
        Hears("A label", 2, 0, "down Left 1", "click", "mouse click Left", "up", "down Left 2", "double click", "mouse double click", "up");
        Hears("A button", 2, 0, "down Left 1", "click", "mouse click Left", "up", "down Left 1", "click", "mouse click Left", "up");
        Hears("A button", 1, 1, "down Right 1", "up");
    });

    [Fact]
    public void NamesOfFormatsAndDefaultsAreThoseOfWindows()
    {
        Assert.Equal(["Text", "UnicodeText", "FileDrop", "Rich Text Format", "System.String", "HTML Format", "Bitmap"],
            [F.DataFormats.Text, F.DataFormats.UnicodeText, F.DataFormats.FileDrop, F.DataFormats.Rtf, F.DataFormats.StringFormat, F.DataFormats.Html, F.DataFormats.Bitmap]);
        Assert.Equal(F.AutoSizeMode.GrowOnly, new F.Form().AutoSizeMode);
        var b = new F.Button();
        Assert.Equal((-1, "", Color.Empty, 1, F.ImeMode.Disable), (b.ImageIndex, b.ImageKey, b.FlatAppearance.BorderColor, b.FlatAppearance.BorderSize, b.ImeMode));
    }

    /// <summary>A table whose app draws in it, with a class of its own.</summary>
    private sealed class DrawnTable : F.DataGridView
    {
        public readonly List<string> Drawn = [];
        protected override void OnCellPainting(F.DataGridViewCellPaintingEventArgs e)
        {
            Drawn.Add($"{e.RowIndex}/{e.ColumnIndex}");
            if (e is { RowIndex: 0, ColumnIndex: 1 })
            {
                using var brush = new SolidBrush(Color.Lime);
                e.Graphics.FillRectangle(brush, e.CellBounds);
                e.Handled = true;
            }
            else if (e is { RowIndex: 1, ColumnIndex: 1 })
            {
                e.PaintBackground(e.CellBounds, false);
                using var brush = new SolidBrush(Color.Orange);
                e.Graphics.FillRectangle(brush, e.CellBounds.X, e.CellBounds.Y, 10, 10);
                e.PaintContent(e.CellBounds);
                e.Handled = true;
            }
            base.OnCellPainting(e);
        }
        protected override void OnPaint(F.PaintEventArgs e)
        {
            base.OnPaint(e);
            // Two headings under one, as apps do it.
            var (a, b) = (GetCellDisplayRectangle(0, -1, true), GetCellDisplayRectangle(1, -1, true));
            using var brush = new SolidBrush(Color.Aqua);
            e.Graphics.FillRectangle(brush, new Rectangle(a.X, a.Y, a.Width + b.Width, a.Height / 2));
        }
    }

    [Fact]
    public void AnAppDrawsInATable() => On(() =>
    {
        var g = new DrawnTable { AllowUserToAddRows = false, Size = new(300, 120) };
        g.Columns.Add("a", "A");
        g.Columns.Add("b", "B");
        g.Rows.Add("1", "2");
        g.Rows.Add("3", "4");
        var w = Page(new F.Panel { Controls = { g } });
        g.ClearSelection();
        Settle(50);
        Assert.Contains("0/1", g.Drawn);
        Assert.Contains("-1/0", g.Drawn);
        var face = Parts<FrameworkElement>(w).First(e => e.GetType().Name == "Face" && e is { ActualWidth: 300, ActualHeight: 120 });
        Color In(int column, int row, int x, int y) { var r = g.GetCellDisplayRectangle(column, row, false); return At(w, face, r.X + x, r.Y + y); }
        Assert.Equal(Color.Lime.ToArgb(), In(1, 0, 50, 10).ToArgb());
        Assert.Equal(Color.Orange.ToArgb(), In(1, 1, 3, 3).ToArgb());
        Assert.NotEqual(Color.Orange.ToArgb(), In(1, 1, 50, 10).ToArgb());
        Assert.Equal((Color.Aqua.ToArgb(), Color.Aqua.ToArgb()), (In(0, -1, 50, 4).ToArgb(), In(1, -1, 50, 4).ToArgb()));
        Assert.NotEqual(Color.Aqua.ToArgb(), In(1, -1, 50, 18).ToArgb());
    });
}

/// <summary>What Visual Studio writes for a form with <c>Localizable</c>.</summary>
internal sealed class WordsForm : F.Form
{
    internal readonly F.Button Search = new();
    internal readonly F.Label Hint = new();
    internal readonly F.PictureBox Sign = new();

    public WordsForm()
    {
        var resources = new System.ComponentModel.ComponentResourceManager(typeof(WordsForm));
        SuspendLayout();
        resources.ApplyResources(Search, "search");
        resources.ApplyResources(Hint, "hint");
        resources.ApplyResources(Sign, "sign");
        resources.ApplyResources(this, "$this");
        Controls.AddRange([Search, Hint, Sign]);
        ResumeLayout(false);
    }
}
