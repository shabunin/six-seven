using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Portable.Framework;

/// <summary>What the windows have in common that a system usually has itself: those for messages, files and printers.</summary>
internal static class SystemWindow
{
    /// <summary>Gives a window the colours that the system has for such windows.</summary>
    internal static void Dress(Window window)
    {
        // Styles that an app has for all its windows are not for this one.
        window.Style = null;
        window.UseLayoutRounding = true;
        // A terminal has colours of its own in place of these two.
        if (Portable.Windows.Cells.On) { (window.Background, window.Foreground) = (Brushes.White, Brushes.Black); return; }
        window.SetResourceReference(Control.BackgroundProperty, SystemColors.ControlBrushKey);
        window.SetResourceReference(Control.ForegroundProperty, SystemColors.ControlTextBrushKey);
    }

    /// <summary>A button for the bottom of such a window.</summary>
    internal static Button Button(string name, bool isDefault = false, bool isCancel = false) => new()
    {
        Content = name, MinWidth = 80, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), IsDefault = isDefault, IsCancel = isCancel,
    };

    /// <summary>The room around the text of a field, so that it is as high as a button.</summary>
    internal static Thickness FieldRoom => new(3, 2, 3, 2);
}

/// <summary>The box with a message where the host has none of its own.</summary>
internal static class MessageWindow
{
    [ModuleInitializer]
    internal static void Offer() => Portable.Windows.Host.AskAbove = Ask;

    private static int Ask(Portable.Windows.Window owner, string text, string title, int kind)
    {
        // Work that goes on beside the windows says something too, such as that it is done. Its thread cannot have windows, or has to
        // be free of them for what comes next. So the message gets a thread of its own, and the work waits for the answer.
        var asking = Thread.CurrentThread;
        if (!asking.IsThreadPoolThread && Portable.Apartment.Of(asking) == ApartmentState.STA) return Show(owner, text, title, kind);
        var (desktop, answer) = (Portable.Windows.Desktop.Current, 0);
        Exception wrong = null;
        var thread = new Thread(() =>
        {
            if (desktop != Portable.Windows.Desktop.Main) desktop.Take();
            try { answer = Show(owner, text, title, kind); }
            catch (Exception e) { wrong = e; }
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }) { Name = "Message", IsBackground = true };
        Portable.Apartment.Set(thread, ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (wrong != null) ExceptionDispatchInfo.Throw(wrong);
        return answer;
    }

    private static int Show(Portable.Windows.Window owner, string text, string title, int kind)
    {
        (string Text, int Answer)[] buttons = (kind & 15) switch
        {
            1 => [("OK", 1), ("Cancel", 2)],
            2 => [("_Abort", 3), ("_Retry", 4), ("_Ignore", 5)],
            3 => [("_Yes", 6), ("_No", 7), ("Cancel", 2)],
            4 => [("_Yes", 6), ("_No", 7)],
            5 => [("_Retry", 4), ("Cancel", 2)],
            6 => [("Cancel", 2), ("_Try Again", 10), ("_Continue", 11)],
            _ => [("OK", 1)],
        };
        var answer = 0;
        var window = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner == null, MinWidth = 170, MaxWidth = 620,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            FlowDirection = (kind & 0x100000) != 0 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        SystemWindow.Dress(window);
        if (owner != null) new WindowInteropHelper(window).Owner = owner.Root.Handle;

        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = Portable.Windows.Cells.On ? new Thickness(16) : new Thickness(12, 10, 12, 10) };
        var first = Math.Min(kind >> 8 & 3, buttons.Length - 1);
        var escape = buttons.Length == 1 ? 0 : Array.FindIndex(buttons, static b => b.Answer == 2);
        for (var i = 0; i < buttons.Length; i++)
        {
            var (name, value) = buttons[i];
            var b = SystemWindow.Button(name, i == first, i == escape);
            b.Click += (_, _) => { answer = value; window.Close(); };
            if (i == first) window.Loaded += (_, _) => b.Focus();
            line.Children.Add(b);
        }
        var bottom = new Border { Child = line };
        // In a terminal the buttons stand on a ground of their own, as there is little room to keep them apart from the text.
        if (Portable.Windows.Cells.On) bottom.Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        Grid.SetRow(bottom, 1);

        var words = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 500 };
        var inside = new DockPanel { Margin = new Thickness(20, 22, 24, 22) };
        if (Sign(kind & 0xF0) is { } sign) inside.Children.Add(sign);
        inside.Children.Add(new ScrollViewer { Content = words, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 500, Focusable = false });
        // The text comes first, also for those who have it read to them.
        window.Content = new Grid { RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } }, Children = { inside, bottom } };

        // Without a way out the question has to be answered.
        window.Closing += (_, e) => { if (answer == 0 && escape < 0) e.Cancel = true; };
        window.ShowDialog();
        return answer != 0 ? answer : escape >= 0 ? buttons[escape].Answer : buttons[0].Answer;
    }

    private static UIElement Sign(int kind)
    {
        var (color, shape, sign) = kind switch
        {
            0x10 => ("#E81123", "M16,0 A16,16 0 1 1 15.99,0 Z", "M10,10 L22,22 M22,10 L10,22"),
            0x20 => ("#0078D7", "M16,0 A16,16 0 1 1 15.99,0 Z", "M11.5,12 C11.5,5.5 20.5,5.5 20.5,12 C20.5,16 16,15.5 16,20 M16,23.5 L16,25"),
            0x30 => ("#FFB900", "M16,1 L32,30 L0,30 Z", "M16,11 L16,21 M16,24.5 L16,26"),
            0x40 => ("#0078D7", "M16,0 A16,16 0 1 1 15.99,0 Z", "M16,14 L16,24.5 M16,8 L16,9.5"),
            _ => (null, null, null),
        };
        if (color == null) return null;
        if (Portable.Windows.Cells.On)
        {
            // Two or three cells are no place for a picture.
            var ground = (Brush)new BrushConverter().ConvertFromInvariantString(color);
            var t = new TextBlock { Text = kind switch { 0x10 => " × ", 0x20 => " ? ", 0x30 => " ! ", _ => " i " }, FontWeight = FontWeights.Bold, Background = ground, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(t, Dock.Left);
            return t;
        }
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing((Brush)new BrushConverter().ConvertFromInvariantString(color), null, Geometry.Parse(shape)));
        group.Children.Add(new GeometryDrawing(null, new Pen(kind == 0x30 ? Brushes.Black : Brushes.White, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse(sign)));
        var i = new Image { Source = new DrawingImage(group), Width = 32, Height = 32, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(i, Dock.Left);
        return i;
    }
}
