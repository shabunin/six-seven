using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host;

/// <summary>Says that something takes a while, for as long as it does. Nothing else can be done meanwhile, but the user can give it up.</summary>
internal sealed class WaitWindow : DialogWindow
{
    /// <param name="what">What is waited for, in a few words.</param>
    /// <param name="done">The window goes when this is over, however it ends.</param>
    public WaitWindow(Window? owner, string what, Task done)
    {
        (Title, Owner, Width, SizeToContent, ResizeMode) = ("Please Wait", owner, Looks.Grow(400), SizeToContent.Height, ResizeMode.NoResize);
        (WindowStartupLocation, ShowInTaskbar) = (owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner, false);
        var all = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        all.Children.Add(new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap });
        all.Children.Add(new ProgressBar { IsIndeterminate = true, MinHeight = 14, Margin = new Thickness(0, 10, 0, 12) });
        all.Children.Add(new PushButton { Content = "Cancel", IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right });
        Content = all;
        Loaded += (_, _) => done.ContinueWith(_ => Dispatcher.BeginInvoke(Close), TaskScheduler.Default);
    }
}
