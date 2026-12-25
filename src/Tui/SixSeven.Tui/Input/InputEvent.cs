namespace SixSeven.Tui;

/// <summary>Something that the terminal tells of.</summary>
public abstract record InputEvent;

/// <summary>A key, or a character that was typed.</summary>
/// <param name="Text">
/// The character of <see cref="Key.Char"/>, as it was typed: "A" comes without
/// <see cref="KeyMods.Shift"/>. With Ctrl it is the small letter of the key. For the other keys it is "".
/// </param>
public sealed record KeyEvent(Key Key, string Text = "", KeyMods Mods = KeyMods.None) : InputEvent;

/// <summary>The mouse, at a cell counted from 0.</summary>
/// <param name="Button">The button that went down or up, or is held in a drag.</param>
/// <param name="WheelDelta">1 for up, away from the user, and -1 for down. The wheel to the left and to the right is the same with Shift.</param>
public sealed record MouseEvent(MouseKind Kind, int X, int Y, MouseButton Button = MouseButton.None, KeyMods Mods = KeyMods.None, int WheelDelta = 0) : InputEvent;

/// <summary>A text that was pasted, with \n at the end of its lines.</summary>
public sealed record PasteEvent(string Text) : InputEvent;

/// <summary>The terminal has this size now, or its screen was lost: the next frame is drawn whole.</summary>
public sealed record ResizeEvent(int Cols, int Rows) : InputEvent;

public enum Key
{
    /// <summary>A character: see <see cref="KeyEvent.Text"/>.</summary>
    Char,
    Enter,
    Escape,
    Tab,

    /// <summary>Tab with Shift, which is not told of again in the modifiers.</summary>
    BackTab,
    Backspace,
    Delete,
    Insert,
    Up,
    Down,
    Left,
    Right,
    Home,
    End,
    PageUp,
    PageDown,
    F1,
    F2,
    F3,
    F4,
    F5,
    F6,
    F7,
    F8,
    F9,
    F10,
    F11,
    F12,
}

[Flags]
public enum KeyMods
{
    None = 0,
    Shift = 1,
    Alt = 2,
    Ctrl = 4,
}

public enum MouseKind
{
    Down,
    Up,

    /// <summary>Moved with no button held: only with <see cref="Terminal.ReportMouseMotion"/>.</summary>
    Move,

    /// <summary>Moved with a button held.</summary>
    Drag,
    Wheel,
}

public enum MouseButton
{
    None,
    Left,
    Middle,
    Right,
    Back,
    Forward,
}
