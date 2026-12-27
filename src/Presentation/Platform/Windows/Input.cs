namespace Portable.Windows;

public static class Keys
{
    /// <summary>As the program has heard of it so far: a key changes here when its message is taken. So Ctrl and C stay together however late the program gets to them.</summary>
    private static byte[] State => Desktop.Current.Heard;
    /// <summary>As the keys are right now.</summary>
    private static byte[] Real => Desktop.Current.Real;

    public static bool IsDown(int key) => (State[key & 255] & 0x80) != 0;
    public static bool IsReallyDown(int key) => (Real[key & 255] & 0x80) != 0;
    /// <summary>As Windows tells it: negative while the key is down, odd while it is switched on.</summary>
    public static short Get(int key)
    {
        var s = State[key & 255];
        return (short)((s & 0x80) != 0 ? 0xFF80 | s & 1 : s & 1);
    }

    /// <summary>The key changes now. Returns whether it was down before.</summary>
    internal static bool Press(int key, bool down) => Change(Real, key, down);
    /// <summary>The program hears of it: the key by its number, negative when it went up.</summary>
    internal static void Hear(int change) { if (change != 0) Change(State, Math.Abs(change), change > 0); }
    public static void Release(int key) { Change(Real, key, false); Change(State, key, false); }

    private static bool Change(byte[] state, int key, bool down)
    {
        key &= 255;
        bool IsDown(int k) => (state[k] & 0x80) != 0;
        var was = IsDown(key);
        if (down && !was) state[key] = (byte)((state[key] ^ 1) | 0x80);
        else if (!down) state[key] &= 1;
        // Both sides of a key make one key more.
        var (left, right, both) = key switch
        {
            0xA0 or 0xA1 => (0xA0, 0xA1, 0x10),
            0xA2 or 0xA3 => (0xA2, 0xA3, 0x11),
            0xA4 or 0xA5 => (0xA4, 0xA5, 0x12),
            _ => (0, 0, 0),
        };
        if (both != 0) state[both] = (byte)(IsDown(left) || IsDown(right) ? 0x80 : 0);
        return was;
    }
    public static void SetSwitch(int key, bool on)
    {
        foreach (var s in new[] { State, Real }) s[key & 255] = (byte)(s[key & 255] & 0x80 | (on ? 1 : 0));
    }
    public static void ReleaseAll() { for (var i = 0; i < State.Length; i++) { State[i] &= 1; Real[i] &= 1; } }

    /// <summary>The place of the key on the keyboard, as far as anybody asks. Bit 8 marks the keys that came later.</summary>
    public static int ScanOf(int key) => key switch
    {
        0x08 => 0x0E, 0x09 => 0x0F, 0x0D => 0x1C, 0x1B => 1, 0x20 => 0x39, 0x14 => 0x3A,
        0x10 or 0xA0 => 0x2A, 0xA1 => 0x36, 0x11 or 0xA2 => 0x1D, 0xA3 => 0x11D, 0x12 or 0xA4 => 0x38, 0xA5 => 0x138,
        0x21 => 0x149, 0x22 => 0x151, 0x23 => 0x14F, 0x24 => 0x147, 0x25 => 0x14B, 0x26 => 0x148, 0x27 => 0x14D, 0x28 => 0x150, 0x2D => 0x152, 0x2E => 0x153,
        0x5B => 0x15B, 0x5C => 0x15C, 0x5D => 0x15D,
        >= 0x31 and <= 0x39 => key - 0x31 + 2, 0x30 => 0x0B,
        >= 0x70 and <= 0x79 => key - 0x70 + 0x3B, 0x7A => 0x57, 0x7B => 0x58,
        >= 0x41 and <= 0x5A => new[] { 0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32, 0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C }[key - 0x41],
        >= 0x60 and <= 0x69 => new[] { 0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49 }[key - 0x60],
        0x6A => 0x37, 0x6B => 0x4E, 0x6D => 0x4A, 0x6E => 0x53, 0x6F => 0x135, 0x90 => 0x45, 0x91 => 0x46,
        0xBA => 0x27, 0xBB => 0x0D, 0xBC => 0x33, 0xBD => 0x0C, 0xBE => 0x34, 0xBF => 0x35, 0xC0 => 0x29, 0xDB => 0x1A, 0xDC => 0x2B, 0xDD => 0x1B, 0xDE => 0x28,
        _ => 0,
    };
    public static int OfScan(int scan)
    {
        for (var k = 1; k < 255; k++)
            if (ScanOf(k) == scan) return k;
        return 0;
    }
}

public static class Mouse
{
    /// <summary>On the screen.</summary>
    public static (int X, int Y) Position { get => Desktop.Current.MouseAt; private set => Desktop.Current.MouseAt = value; }
    public static Window? Captured { get => Desktop.Current.Captured; private set => Desktop.Current.Captured = value; }

    /// <summary>Somebody wants to know when the mouse leaves this window.</summary>
    public static void TellLeave(Window w, bool cancel) => Desktop.Current.LeaveFor = cancel ? null : w;

    public static Window? Capture(Window? w)
    {
        var old = Captured;
        if (old == w) return old;
        Captured = w;
        Host.Current.CaptureMouse(w);
        if (old is { IsDestroyed: false }) old.Tell(WM.CaptureChanged, 0, w?.Handle ?? 0);
        return old;
    }

    private static nint Held =>
        (Keys.IsReallyDown(1) ? 1 : 0) | (Keys.IsReallyDown(2) ? 2 : 0) | (Keys.IsReallyDown(0x10) ? 4 : 0) | (Keys.IsReallyDown(0x11) ? 8 : 0) | (Keys.IsReallyDown(4) ? 16 : 0) | (Keys.IsReallyDown(5) ? 32 : 0) | (Keys.IsReallyDown(6) ? 64 : 0);

    private static Window? Target(Window from, int x, int y) => Captured ?? (from.IsDestroyed ? null : Deepest(from, x, y));
    private static Window Deepest(Window w, int x, int y)
    {
        foreach (var c in w.Children)
            if (c.IsVisible && c.OnScreen.Has(x, y)) return Deepest(c, x, y);
        return w;
    }

    private static nint Inside(Window w, int x, int y)
    {
        var (ox, oy) = w.Origin;
        return Window.Pair(x - ox, y - oy);
    }

    /// <summary>The host saw the mouse at this point of the screen.</summary>
    public static void Move(Window from, int x, int y)
    {
        var desk = Desktop.Current;
        Position = (x, y);
        if (Target(from, x, y) is not { } w) return;
        if (desk.Over != w)
        {
            if (desk.Over != null && desk.LeaveFor == desk.Over) { desk.LeaveFor = null; desk.Over.Post(WM.MouseLeave, 0, 0); }
            desk.Over = w;
        }
        if (!w.IsEnabled) return;
        if (Captured == null)
        {
            var part = Part(w, x, y);
            w.Send(WM.SetCursor, w.Handle, Window.Pair(part, WM.MouseMove));
            if (part != 1)
            {
                // The mouse has left the inside, though it is still over the window.
                if (desk.LeaveFor == w) { desk.LeaveFor = null; w.Post(WM.MouseLeave, 0, 0); }
                w.Post(WM.NcMouseMove, part, Window.Pair(x, y));
                return;
            }
        }
        w.Post(WM.MouseMove, Held, Inside(w, x, y));
    }

    /// <summary>
    /// A window was moved while it has the mouse, so the mouse is at another place of it. Windows tells that by itself. WPF needs it: a
    /// window that goes with the mouse in equal steps finds it at the same place each time, and would take the next step for none.
    /// </summary>
    internal static void Carried(Window by)
    {
        if (Captured is not { IsEnabled: true } w || w != by && !w.IsWithin(by)) return;
        var (x, y) = Position;
        w.Post(WM.MouseMove, Held, Inside(w, x, y));
    }

    /// <summary>The part of the window at this point, 1 for the inside: a window without a frame of the host tells itself where its title and its edges are.</summary>
    private static int Part(Window w, int x, int y) => w.IsChild ? 1 : (int)w.Send(WM.NcHitTest, 0, Window.Pair(x, y)) is var part and > 1 ? part : 1;

    public static void Leave(Window from)
    {
        var desk = Desktop.Current;
        if (desk.Captured != null) return;
        if (desk.LeaveFor is { IsDestroyed: false } w && (w == from || w.IsWithin(from))) { desk.LeaveFor = null; w.Post(WM.MouseLeave, 0, 0); }
        desk.Over = null;
    }

    /// <summary>A button, 0 left, 1 right, 2 middle, 3 and 4 at the side.</summary>
    /// <param name="at">
    /// The <see cref="MessageQueue.Now"/> when it went down or up. A program that is busy hears of it later, and two quick presses are a
    /// double click all the same.
    /// </param>
    public static void Press(Window from, int button, bool down, int x, int y, int? at = null)
    {
        Position = (x, y);
        var key = button switch { 0 => 1, 1 => 2, 2 => 4, 3 => 5, _ => 6 };
        Keys.Press(key, down);
        if (!down) key = -key;
        if (Target(from, x, y) is not { IsEnabled: true } w) { Keys.Hear(key); return; }
        var kind = button switch { 0 => WM.LeftDown, 1 => WM.RightDown, 2 => WM.MiddleDown, _ => WM.XDown };
        if (!down) kind++;
        else
        {
            var now = at ?? MessageQueue.Now;
            var last = Desktop.Current.Click;
            var again = last.Button == button && last.W == w && now - last.Time <= Metrics.DoubleClickTime && Math.Abs(x - last.X) <= 2 && Math.Abs(y - last.Y) <= 2 && last.Count % 2 == 1;
            Desktop.Current.Click = (button, now, x, y, w, again ? last.Count + 1 : 1);
            if (again) kind += 2;
            if (Captured == null)
            {
                var answer = w.Send(WM.MouseActivate, w.Root.Handle, Window.Pair(1, kind));
                // 3 and 4 say that the window does not want to be the active one.
                if (answer is 2 or 4) { Keys.Hear(key); return; }
                if (answer is not 3 && Window.Active != w.Root && (w.Root.ExStyle & WS.NoActivate) == 0) w.Root.Activate();
            }
        }
        if (Captured == null && button < 2 && Part(w, x, y) is var part and not 1)
        {
            w.Post(kind - WM.LeftDown + WM.NcLeftDown, part, Window.Pair(x, y), key, at);
            return;
        }
        w.Post(kind, Held | (button >= 3 ? button - 2 << 16 : 0), Inside(w, x, y), key, at);
    }

    public static void Wheel(Window from, int by, bool sideways, int x, int y)
    {
        Position = (x, y);
        if (Target(from, x, y) is not { IsEnabled: true } w) return;
        w.Post(sideways ? WM.MouseHWheel : WM.MouseWheel, Held & 0xFFFF | by << 16, Window.Pair(x, y));
    }
}

public sealed unsafe partial class Window
{
    public static Window? Active { get => Desktop.Current.Active; private set => Desktop.Current.Active = value; }
    public static Window? Focused { get => Desktop.Current.Focused; private set => Desktop.Current.Focused = value; }

    /// <summary>Makes it the window the user works with.</summary>
    public bool Activate()
    {
        var root = Root;
        if (root.IsMessageOnly || root.IsDestroyed || !root.IsEnabled) return false;
        if (Active == root) return true;
        root.SetActive();
        root.Host?.Activate();
        return true;
    }

    /// <summary>The host tells which window the user works with now.</summary>
    public void HostActivated()
    {
        if (!IsEnabled)
        {
            // A window that waits for another brings that one to the front.
            var over = Standing.FirstOrDefault(w => w.Owner == this && w.IsVisible && w.IsEnabled);
            over?.Activate();
            return;
        }
        if (Active != this) SetActive();
    }
    public void HostDeactivated()
    {
        if (Active == this) Deactivate(null);
    }

    private void SetActive()
    {
        var old = Active;
        old?.Deactivate(this);
        Active = this;
        Raise();
        if (old == null) foreach (var w in Standing) if (w.Queue == Queue) w.Tell(WM.ActivateApp, 1, 0);
        if (IsDestroyed || Active != this) return;
        Tell(WM.NcActivate, 1, 0);
        Tell(WM.Activate, 1, old?.Handle ?? 0);
        if (Active == this && (Focused == null || Focused.Root != this)) Focus();
    }

    private void Deactivate(Window? next)
    {
        Active = null;
        Tell(WM.NcActivate, 0, next?.Handle ?? 0);
        Tell(WM.Activate, 0, next?.Handle ?? 0);
        if (next == null)
        {
            SetFocus(null);
            foreach (var w in Standing) if (w.Queue == Queue) w.Tell(WM.ActivateApp, 0, 0);
            if (Mouse.Captured != null) Mouse.Capture(null);
        }
    }

    /// <summary>Gives it the keyboard. Returns who had it.</summary>
    public Window? Focus()
    {
        if (IsDestroyed || !IsEnabled) return Focused;
        if (Active != Root && !Root.IsMessageOnly) Root.Activate();
        return SetFocus(this);
    }

    public static Window? SetFocus(Window? to)
    {
        var old = Focused;
        if (old == to) return old;
        Focused = to;
        if (old is { IsDestroyed: false }) old.Tell(WM.KillFocus, to?.Handle ?? 0, 0);
        if (Focused == to) to?.Tell(WM.SetFocus, old?.Handle ?? 0, 0);
        return old;
    }

    /// <summary>It goes away or cannot be used. Another one takes over what it had.</summary>
    private void Leave()
    {
        if (Mouse.Captured == this) Mouse.Capture(null);
        if (Focused == this) SetFocus(null);
        if (Active != this) return;
        // Among windows of other threads the system chooses. On a stage there is none, so it is the next one.
        var next = Owner is { IsVisible: true, IsEnabled: true, IsDestroyed: false } ? Owner : Standing.FirstOrDefault(w => w != this && w.IsVisible && w.IsEnabled && !w.IsMinimized && (w.Queue == Queue || Queue.Desktop != Desktop.Main) && (w.ExStyle & (WS.NoActivate | WS.ToolWindow)) == 0);
        if (next != null) next.Activate();
        else Deactivate(null);
    }

    public bool Enable(bool on)
    {
        var was = !IsEnabled;
        if (was != on) return was;
        Style = on ? Style & ~WS.Disabled : Style | WS.Disabled;
        if (!on)
        {
            if (Mouse.Captured is { } c && c.Root == this) Mouse.Capture(null);
            Send(WM.CancelMode, 0, 0);
            if (Focused == this) SetFocus(null);
        }
        Send(WM.Enable, on ? 1 : 0, 0);
        Host?.UpdateStyle();
        return was;
    }

    // The keyboard.

    /// <summary>A key went down or up. Goes to whoever has the keyboard.</summary>
    public static void Key(int key, bool down)
    {
        var was = Keys.Press(key, down);
        var change = down ? key : -key;
        var general = key switch { 0xA0 or 0xA1 => 0x10, 0xA2 or 0xA3 => 0x11, 0xA4 or 0xA5 => 0x12, _ => key };
        if ((Focused ?? Active) is not { } w) { Keys.Hear(change); return; }
        var scan = Keys.ScanOf(key);
        var alt = Keys.IsReallyDown(0x12);
        var l = 1 | (scan & 0xFF) << 16 | (scan & 0x100) << 16 | (alt ? 1 << 29 : 0) | (was ? 1 << 30 : 0) | (down ? 0 : 1 << 31);
        // Keys together with Alt are for the system first, and F10 is.
        var system = (alt && !Keys.IsReallyDown(0x11)) || general == 0x12 || key == 0x79;
        w.Post(system ? down ? WM.SysKeyDown : WM.SysKeyUp : down ? WM.KeyDown : WM.KeyUp, general, l, change);
    }

    /// <summary>Text from the host. It follows the key that made it, and is dropped when that key was used for something else.</summary>
    public static void Type(string text)
    {
        // With Alt alone a letter is a shortcut, and that the key has made already.
        if (Keys.IsReallyDown(0x12) && !Keys.IsReallyDown(0x11)) return;
        if ((Focused ?? Active) is { } w)
            foreach (var c in text)
                if (!char.IsControl(c)) w.Post(WM.HostText, c, 0);
    }
}
