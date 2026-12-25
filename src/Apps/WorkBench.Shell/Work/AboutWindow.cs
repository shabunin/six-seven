using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SixSeven.Host;

/// <summary>What this program is, and the versions that somebody who helps wants to know.</summary>
internal sealed class AboutWindow : DialogWindow
{
    public AboutWindow(Window? owner)
    {
        (Title, Owner, Width, SizeToContent, ResizeMode, WindowStartupLocation, ShowInTaskbar) = ("About WorkBench", owner, Looks.Grow(460), SizeToContent.Height, ResizeMode.NoResize, WindowStartupLocation.CenterOwner, false);
        var copy = new PushButton { Content = "Copy", MinWidth = 90, ToolTip = "Copies the versions, for a message to somebody who helps" };
        copy.Click += (_, _) => Clipboard.SetText(Facts);
        var close = new PushButton { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 90, Margin = new(8, 0, 0, 0) };
        var all = new StackPanel { Margin = new(20, 14, 20, 14) };
        foreach (var part in Parts()) all.Children.Add(part);
        all.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 8, 0, 0), Children = { copy, close } });
        Content = all;
        Loaded += (_, _) => close.Focus();
    }

    /// <summary>The version, with the state of the sources that it was built from.</summary>
    internal static string Version
    {
        get
        {
            var whole = typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+') ?? [""];
            return whole is [var version, { Length: >= 7 } commit, ..] ? $"{version} ({commit[..7]})" : whole[0];
        }
    }

    internal static string Facts => $"WorkBench {Version}\n{RuntimeInformation.FrameworkDescription}\n{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})";

    /// <summary>What everybody has to know before they work with it. The README says the same.</summary>
    internal const string Warning = "This is a prototype for editing KNX projects and running .etsapp files. Do not use it for a real installation. " +
        "It does not sign projects, so a project that was changed here cannot be opened in ETS again.";

    /// <summary>What is told here and on the page of the settings.</summary>
    internal static UIElement[] Parts()
    {
        static TextBlock Say(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Ink = Palette.Dim, Margin = new(0, 2, 0, 8) };
        return
        [
            new Glyph { Source = Icons.Project, Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 6, 0, 6) },
            new TextBlock { Text = "WorkBench", Look = Letters.Heading, Margin = new(0, 8, 0, 6) },
            Say(Facts),
            Say("A workplace for KNX projects, and a part of SixSeven. It is not a product of KNX Association, and has none of its code."),
            Say(Warning),
            Say("KNX and ETS are trademarks of KNX Association."),
            Say("© 2026 Vladimir Shabunin. MIT License. The licences of the libraries in it lie beside the program."),
        ];
    }
}
