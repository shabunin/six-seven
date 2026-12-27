using System.Windows;
using System.Windows.Input;

namespace VirtualDevices;

/// <summary>A button that can be held, as one on a wall. How long it is held is up to who hears of it.</summary>
public sealed class HoldButton : PushButton
{
    private bool _isHeld, _isByHand;

    public event EventHandler? Pushed;
    public event EventHandler? LetGo;

    private void Push()
    {
        if (_isHeld) return;
        IsPressed = _isHeld = true;
        Pushed?.Invoke(this, EventArgs.Empty);
    }

    private void Release()
    {
        if (!_isHeld) return;
        IsPressed = _isHeld = false;
        LetGo?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Push();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _isByHand = true;
        try { base.OnMouseLeftButtonUp(e); } finally { _isByHand = false; }
        Release();
    }

    // Something has come in between, such as another program.
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Release();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Space or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None) { base.OnKeyDown(e); return; }
        e.Handled = true;
        if (!e.IsRepeat) Push();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key is not (Key.Space or Key.Enter)) { base.OnKeyUp(e); return; }
        e.Handled = true;
        Release();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Release();
    }

    /// <summary>A person is heard above. This is a click of a program, such as a screen reader.</summary>
    protected override void OnClick()
    {
        base.OnClick();
        if (_isByHand) return;
        Push();
        Release();
    }
}
