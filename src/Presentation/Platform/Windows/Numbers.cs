namespace Portable.Windows;

// The numbers Windows has for its messages, styles and commands, as far as they are used here.

public static class WM
{
    public const int Create = 1, Destroy = 2, Move = 3, Size = 5, Activate = 6, SetFocus = 7, KillFocus = 8, Enable = 0xA, SetText = 0xC, GetTextLength = 0xE, Paint = 0xF, Close = 0x10, Quit = 0x12, QueryOpen = 0x13, EraseBackground = 0x14,
        ShowWindow = 0x18, ActivateApp = 0x1C, CancelMode = 0x1F, SetCursor = 0x20, MouseActivate = 0x21, GetMinMaxInfo = 0x24, WindowPosChanging = 0x46, WindowPosChanged = 0x47, ContextMenu = 0x7B,
        NcCreate = 0x81, NcDestroy = 0x82, NcCalcSize = 0x83, NcHitTest = 0x84, NcActivate = 0x86,
        NcMouseMove = 0xA0, NcLeftDown = 0xA1, NcLeftUp = 0xA2, NcLeftTwice = 0xA3, NcRightDown = 0xA4, NcRightUp = 0xA5,
        KeyDown = 0x100, KeyUp = 0x101, Char = 0x102, SysKeyDown = 0x104, SysKeyUp = 0x105, SysChar = 0x106, SysCommand = 0x112, Timer = 0x113,
        MouseMove = 0x200, LeftDown = 0x201, RightDown = 0x204, MiddleDown = 0x207, MouseWheel = 0x20A, XDown = 0x20B, MouseHWheel = 0x20E, CaptureChanged = 0x215, MouseLeave = 0x2A3,
        // One of our own: text from the host.
        HostText = 0xBFF0;
}

public static class WS
{
    public const int Child = 0x40000000, Minimize = 0x20000000, Visible = 0x10000000, Disabled = 0x08000000, Maximize = 0x01000000, Caption = 0x00C00000, SystemMenu = 0x00080000, SizeBox = 0x00040000, MinimizeBox = 0x00020000, MaximizeBox = 0x00010000,
        Topmost = 8, Transparent = 0x20, ToolWindow = 0x80, AppWindow = 0x40000, Layered = 0x80000, NoActivate = 0x8000000;
}

public static class SWP
{
    public const int NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10, FrameChanged = 0x20, ShowWindow = 0x40, HideWindow = 0x80, NoSendChanging = 0x400, StateChanged = 0x8000;
}

public static class SW
{
    public const int Hide = 0, ShowNormal = 1, ShowMinimized = 2, ShowMaximized = 3, ShowNoActivate = 4, Show = 5, Minimize = 6, ShowMinNoActive = 7, ShowNA = 8, Restore = 9, ShowDefault = 10, ForceMinimize = 11;
}

public static class SC
{
    public const int Size = 0xF000, Move = 0xF010, Minimize = 0xF020, Maximize = 0xF030, Close = 0xF060, Restore = 0xF120;
}
