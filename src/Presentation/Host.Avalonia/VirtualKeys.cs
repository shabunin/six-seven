using Avalonia.Input;

namespace Portable.Windows.On;

/// <summary>The numbers Windows has for the keys.</summary>
internal static class VirtualKeys
{
    private static readonly bool Mac = OperatingSystem.IsMacOS();

    public static int Of(Key key) => key switch
    {
        >= Key.A and <= Key.Z => 0x41 + (key - Key.A),
        >= Key.D0 and <= Key.D9 => 0x30 + (key - Key.D0),
        >= Key.NumPad0 and <= Key.NumPad9 => 0x60 + (key - Key.NumPad0),
        >= Key.F1 and <= Key.F24 => 0x70 + (key - Key.F1),
        Key.Back => 0x08, Key.Tab => 0x09, Key.Clear => 0x0C, Key.Return => 0x0D, Key.Pause => 0x13, Key.CapsLock => 0x14, Key.Escape => 0x1B, Key.Space => 0x20,
        Key.PageUp => 0x21, Key.PageDown => 0x22, Key.End => 0x23, Key.Home => 0x24, Key.Left => 0x25, Key.Up => 0x26, Key.Right => 0x27, Key.Down => 0x28,
        Key.PrintScreen => 0x2C, Key.Insert => 0x2D, Key.Delete => 0x2E, Key.Help => 0x2F,
        // The programs know Ctrl where the Mac has Cmd.
        Key.LWin => Mac ? 0xA2 : 0x5B, Key.RWin => Mac ? 0xA3 : 0x5C, Key.Apps => 0x5D,
        Key.LeftShift => 0xA0, Key.RightShift => 0xA1, Key.LeftCtrl => 0xA2, Key.RightCtrl => 0xA3, Key.LeftAlt => 0xA4, Key.RightAlt => 0xA5,
        Key.Multiply => 0x6A, Key.Add => 0x6B, Key.Separator => 0x6C, Key.Subtract => 0x6D, Key.Decimal => 0x6E, Key.Divide => 0x6F, Key.NumLock => 0x90, Key.Scroll => 0x91,
        Key.OemSemicolon => 0xBA, Key.OemPlus => 0xBB, Key.OemComma => 0xBC, Key.OemMinus => 0xBD, Key.OemPeriod => 0xBE, Key.OemQuestion => 0xBF, Key.OemTilde => 0xC0,
        Key.OemOpenBrackets => 0xDB, Key.OemPipe => 0xDC, Key.OemCloseBrackets => 0xDD, Key.OemQuotes => 0xDE, Key.Oem8 => 0xDF, Key.OemBackslash => 0xE2,
        Key.BrowserBack => 0xA6, Key.BrowserForward => 0xA7,
        _ => 0,
    };
}
