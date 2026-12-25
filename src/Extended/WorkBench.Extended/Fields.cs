using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WorkBench.Extended;

/// <summary>A field for text that tells what belongs there as long as it is empty.</summary>
public class HintBox : TextBox
{
    static HintBox() => DefaultStyleKeyProperty.OverrideMetadata(typeof(HintBox), new FrameworkPropertyMetadata(typeof(HintBox)));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(nameof(Hint), typeof(string), typeof(HintBox), new PropertyMetadata(""));
    public string Hint { get => (string)GetValue(HintProperty); set => SetValue(HintProperty, value); }
}

/// <summary>A box for a search: the same with a lens before the text.</summary>
[TemplatePart(Name = "PART_Lens", Type = typeof(Glyph))]
public class SearchBox : HintBox
{
    private Glyph? _lens;

    static SearchBox() => DefaultStyleKeyProperty.OverrideMetadata(typeof(SearchBox), new FrameworkPropertyMetadata(typeof(SearchBox)));

    public SearchBox() => Looks.Keep(this, static s => ((SearchBox)s).Dress());

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _lens = GetTemplateChild("PART_Lens") as Glyph;
        Dress();
    }

    /// <summary>In some themes the lens is as pale as the hint, and in the others it is an icon like all.</summary>
    private void Dress()
    {
        if (_lens == null) return;
        if (Looks.Named("Lens") is SolidColorBrush { Color.A: > 0 }) Glyph.SetLook(_lens, GlyphLook.Lens); else Glyph.EndLook(_lens, GlyphLook.Lens);
    }
}

/// <summary>A whole number with two small buttons that make it larger and smaller. The arrow keys and the wheel do that too.</summary>
public class NumberBox : DockPanel
{
    private readonly TextBox _text = new() { TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(2, 1, 4, 1) };
    private readonly Relief _frame = new() { BorderThickness = default };
    private readonly RepeatButton _more = new() { Focusable = false, Padding = new(0) }, _less = new() { Focusable = false, Padding = new(0) };

    public NumberBox()
    {
        SizeExtension.Set(this, WidthProperty, 84);
        SizeExtension.Set(this, HeightProperty, 24);
        _more.Click += (_, _) => Step(1);
        _less.Click += (_, _) => Step(-1);
        _frame.Child = new UniformGrid { Rows = 2, Children = { _more, _less } };
        SetDock(_frame, Dock.Right);
        Children.Add(_frame);
        Dress();
        Looks.Keep(this, static n => ((NumberBox)n).Dress());
        Children.Add(_text);
        Write();
        _text.TextChanged += (_, _) =>
        {
            if (IsNumber) SetCurrentValue(ValueProperty, Read());
            if (IsNumber) _text.ClearValue(Control.ForegroundProperty); else _text.SetResourceReference(Control.ForegroundProperty, Looks.Key("Error"));
        };
        _text.LostKeyboardFocus += (_, _) => { if (!IsNumber) Write(); };
        _text.PreviewKeyDown += (_, e) => { if (e.Key is Key.Up or Key.Down) { Step(e.Key == Key.Up ? 1 : -1); e.Handled = true; } };
        _text.PreviewMouseWheel += (_, e) => { if (_text.IsKeyboardFocused) { Step(Math.Sign(e.Delta)); e.Handled = true; } };
    }

    public NumberBox(int least, int most, int value) : this() => (Least, Most, Value) = (least, most, value);

    private static readonly PropertyChangedCallback Limited = (o, _) => o.CoerceValue(ValueProperty);
    public static readonly DependencyProperty LeastProperty = DependencyProperty.Register(nameof(Least), typeof(int), typeof(NumberBox), new PropertyMetadata(0, Limited));
    public static readonly DependencyProperty MostProperty = DependencyProperty.Register(nameof(Most), typeof(int), typeof(NumberBox), new PropertyMetadata(int.MaxValue, Limited));
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(int), typeof(NumberBox), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
        (o, _) =>
        {
            var box = (NumberBox)o;
            if (!box.IsNumber || box.Read() != box.Value) box.Write();
            box.Changed?.Invoke(box.Value);
        },
        (o, value) => Math.Max(((NumberBox)o).Least, Math.Min(((NumberBox)o).Most, (int)value))));

    public int Least { get => (int)GetValue(LeastProperty); set => SetValue(LeastProperty, value); }
    public int Most { get => (int)GetValue(MostProperty); set => SetValue(MostProperty, value); }
    public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public event Action<int>? Changed;

    /// <summary>The part of it that is written in.</summary>
    public TextBox Box => _text;
    /// <summary>What is written is a number that can be.</summary>
    public bool IsNumber => int.TryParse(_text.Text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.CurrentCulture, out var n) && n >= Least && n <= Most;

    private int Read() => int.Parse(_text.Text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.CurrentCulture);
    private void Write() => _text.Text = Value.ToString(CultureInfo.CurrentCulture);
    private void Step(int by) { SetCurrentValue(ValueProperty, Value + by); Write(); _text.SelectAll(); }

    /// <summary>The arrows stand in two buttons one above the other, or in one that is round at both ends and stands a little away from the field.</summary>
    private void Dress()
    {
        var isOne = Looks.Named("HasStepper") is true;
        _frame.Width = isOne ? 13 : 18;
        _frame.Margin = new(isOne ? 3 : 0, 0, 0, 0);
        _frame.BorderThickness = new(isOne ? 1 : 0);
        _frame.CornerRadius = new(isOne ? 6.5 : 0);
        _frame.CutsCorners = isOne;
        if (isOne)
        {
            _frame.SetResourceReference(Relief.BackgroundProperty, Looks.Key("Button"));
            _frame.SetResourceReference(Relief.BorderBrushProperty, Looks.Key("ButtonEdge"));
        }
        else
        {
            _frame.ClearValue(Relief.BackgroundProperty);
            _frame.ClearValue(Relief.BorderBrushProperty);
        }
        void Arrow(RepeatButton button, string shape)
        {
            var arrow = new Path { Data = Geometry.Parse(shape), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            arrow.SetResourceReference(isOne ? Shape.FillProperty : Shape.StrokeProperty, Looks.Key(isOne ? "OpenerInk" : "Dim"));
            button.Content = arrow;
            if (isOne) button.SetResourceReference(StyleProperty, new ComponentResourceKey(typeof(Looks), "StepButton")); else button.ClearValue(StyleProperty);
        }
        Arrow(_more, isOne ? "M0,4 L2.5,0 L5,4 Z" : "M0,4 L4,0 L8,4");
        Arrow(_less, isOne ? "M0,0 L2.5,4 L5,0 Z" : "M0,0 L4,4 L8,0");
        (_more.BorderThickness, _less.BorderThickness) = (new(1), new(1, 0, 1, 1));
    }
}
