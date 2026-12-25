namespace System.Windows.Forms;

public enum MessageBoxButtons { OK = 0, OKCancel = 1, AbortRetryIgnore = 2, YesNoCancel = 3, YesNo = 4, RetryCancel = 5, CancelTryContinue = 6 }
public enum MessageBoxDefaultButton { Button1 = 0, Button2 = 0x100, Button3 = 0x200, Button4 = 0x300 }
public enum MessageBoxIcon { None = 0, Hand = 16, Stop = 16, Error = 16, Question = 32, Exclamation = 48, Warning = 48, Asterisk = 64, Information = 64 }
[Flags] public enum MessageBoxOptions { ServiceNotification = 0x200000, DefaultDesktopOnly = 0x20000, RightAlign = 0x80000, RtlReading = 0x100000 }

public class MessageBox
{
    private MessageBox() { }

    public static DialogResult Show(string? text) => Show((IWin32Window?)null, text);
    public static DialogResult Show(string? text, string? caption) => Show((IWin32Window?)null, text, caption);
    public static DialogResult Show(string? text, string? caption, MessageBoxButtons buttons) => Show((IWin32Window?)null, text, caption, buttons);
    public static DialogResult Show(string? text, string? caption, MessageBoxButtons buttons, MessageBoxIcon icon) => Show((IWin32Window?)null, text, caption, buttons, icon);
    public static DialogResult Show(string? text, string? caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton) => Show((IWin32Window?)null, text, caption, buttons, icon, defaultButton);
    public static DialogResult Show(string? text, string? caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton, MessageBoxOptions options) => Show((IWin32Window?)null, text, caption, buttons, icon, defaultButton);
    public static DialogResult Show(IWin32Window? owner, string? text) => Show(owner, text, "");
    public static DialogResult Show(IWin32Window? owner, string? text, string? caption) => Show(owner, text, caption, MessageBoxButtons.OK);
    public static DialogResult Show(IWin32Window? owner, string? text, string? caption, MessageBoxButtons buttons) => Show(owner, text, caption, buttons, MessageBoxIcon.None);
    public static DialogResult Show(IWin32Window? owner, string? text, string? caption, MessageBoxButtons buttons, MessageBoxIcon icon) => Show(owner, text, caption, buttons, icon, MessageBoxDefaultButton.Button1);

    public static DialogResult Show(IWin32Window? owner, string? text, string? caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
    {
        DialogResult[] choices = buttons switch
        {
            MessageBoxButtons.OKCancel => [DialogResult.OK, DialogResult.Cancel],
            MessageBoxButtons.YesNoCancel => [DialogResult.Yes, DialogResult.No, DialogResult.Cancel],
            MessageBoxButtons.YesNo => [DialogResult.Yes, DialogResult.No],
            // WPF has no such buttons: what comes closest has another text.
            MessageBoxButtons.AbortRetryIgnore => [DialogResult.Abort, DialogResult.Retry, DialogResult.Ignore],
            MessageBoxButtons.RetryCancel => [DialogResult.Retry, DialogResult.Cancel],
            MessageBoxButtons.CancelTryContinue => [DialogResult.Cancel, DialogResult.Retry, DialogResult.Ignore],
            _ => [DialogResult.OK],
        };
        var at = Math.Min((int)defaultButton >> 8, choices.Length - 1);
        return CommonDialog.OnUi(() => Ask(text ?? "", caption ?? "", choices, choices[at], (System.Windows.MessageBoxImage)icon));
    }

    private static DialogResult Ask(string text, string caption, DialogResult[] choices, DialogResult first, System.Windows.MessageBoxImage icon)
    {
        var front = CommonDialog.Front;
        MessageBoxButton? plain = choices switch
        {
            [DialogResult.OK] => MessageBoxButton.OK,
            [DialogResult.OK, DialogResult.Cancel] => MessageBoxButton.OKCancel,
            [DialogResult.Yes, DialogResult.No] => MessageBoxButton.YesNo,
            [DialogResult.Yes, DialogResult.No, DialogResult.Cancel] => MessageBoxButton.YesNoCancel,
            _ => null,
        };
        // The results have the same numbers there.
        if (plain is { } b) return (DialogResult)System.Windows.MessageBox.Show(front, text, caption, b, icon, (MessageBoxResult)first);
        var answer = choices.Contains(DialogResult.Cancel) ? DialogResult.Cancel : choices[0];
        var window = new Window { Title = caption, Owner = front, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, MinWidth = 240, MaxWidth = 560 };
        var row = new Controls.StackPanel { Orientation = Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var c in choices)
        {
            var button = new Controls.Button { Content = "_" + (c == DialogResult.Retry && choices[0] == DialogResult.Cancel ? "Try again" : c == DialogResult.Ignore && choices[0] == DialogResult.Cancel ? "Continue" : c), IsDefault = c == first, IsCancel = c == DialogResult.Cancel, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
            button.Click += (_, _) => { answer = c; window.Close(); };
            row.Children.Add(button);
        }
        var all = new Controls.StackPanel { Margin = new Thickness(16) };
        all.Children.Add(new Controls.TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        all.Children.Add(row);
        window.Content = all;
        window.ShowDialog();
        return answer;
    }
}
