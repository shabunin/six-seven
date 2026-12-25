using System.ComponentModel;
using System.Drawing;

namespace System.Windows.Forms;

using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

// The small things that controls are told, with the numbers that compiled code has for them.

[Flags] public enum AnchorStyles { None = 0, Top = 1, Bottom = 2, Left = 4, Right = 8 }
public enum DockStyle { None = 0, Top = 1, Bottom = 2, Left = 3, Right = 4, Fill = 5 }
public enum AutoScaleMode { None = 0, Font = 1, Dpi = 2, Inherit = 3 }
public enum AutoSizeMode { GrowAndShrink = 0, GrowOnly = 1 }
public enum BorderStyle { None = 0, FixedSingle = 1, Fixed3D = 2 }
public enum CharacterCasing { Normal = 0, Upper = 1, Lower = 2 }
public enum CheckState { Unchecked = 0, Checked = 1, Indeterminate = 2 }
public enum CloseReason { None = 0, WindowsShutDown = 1, MdiFormClosing = 2, UserClosing = 3, TaskManagerClosing = 4, FormOwnerClosing = 5, ApplicationExitCall = 6 }
public enum ColumnHeaderStyle { None = 0, Nonclickable = 1, Clickable = 2 }
public enum ComboBoxStyle { Simple = 0, DropDown = 1, DropDownList = 2 }
public enum DateTimePickerFormat { Long = 1, Short = 2, Time = 4, Custom = 8 }
public enum FixedPanel { None = 0, Panel1 = 1, Panel2 = 2 }
public enum FlatStyle { Flat = 0, Popup = 1, Standard = 2, System = 3 }
public enum FlowDirection { LeftToRight = 0, TopDown = 1, RightToLeft = 2, BottomUp = 3 }
public enum FormBorderStyle { None = 0, FixedSingle = 1, Fixed3D = 2, FixedDialog = 3, Sizable = 4, FixedToolWindow = 5, SizableToolWindow = 6 }
public enum FormStartPosition { Manual = 0, CenterScreen = 1, WindowsDefaultLocation = 2, WindowsDefaultBounds = 3, CenterParent = 4 }
public enum FormWindowState { Normal = 0, Minimized = 1, Maximized = 2 }
public enum HorizontalAlignment { Left = 0, Right = 1, Center = 2 }
public enum ImageLayout { None = 0, Tile = 1, Center = 2, Stretch = 3, Zoom = 4 }
public enum Orientation { Horizontal = 0, Vertical = 1 }
public enum PictureBoxSizeMode { Normal = 0, StretchImage = 1, AutoSize = 2, CenterImage = 3, Zoom = 4 }
public enum ProgressBarStyle { Blocks = 0, Continuous = 1, Marquee = 2 }
public enum RightToLeft { No = 0, Yes = 1, Inherit = 2 }
public enum ScrollBars { None = 0, Horizontal = 1, Vertical = 2, Both = 3 }
public enum ScrollEventType { SmallDecrement = 0, SmallIncrement = 1, LargeDecrement = 2, LargeIncrement = 3, ThumbPosition = 4, ThumbTrack = 5, First = 6, Last = 7, EndScroll = 8 }
public enum ScrollOrientation { HorizontalScroll = 0, VerticalScroll = 1 }
public enum SelectionMode { None = 0, One = 1, MultiSimple = 2, MultiExtended = 3 }
public enum SizeType { AutoSize = 0, Absolute = 1, Percent = 2 }
public enum SortOrder { None = 0, Ascending = 1, Descending = 2 }
public enum TextImageRelation { Overlay = 0, ImageAboveText = 1, TextAboveImage = 2, ImageBeforeText = 4, TextBeforeImage = 8 }
public enum TickStyle { None = 0, TopLeft = 1, BottomRight = 2, Both = 3 }
public enum ToolStripGripStyle { Hidden = 0, Visible = 1 }
public enum ToolStripItemAlignment { Left = 0, Right = 1 }
public enum ToolStripItemDisplayStyle { None = 0, Text = 1, Image = 2, ImageAndText = 3 }
public enum TreeViewAction { Unknown = 0, ByKeyboard = 1, ByMouse = 2, Collapse = 3, Expand = 4 }
public enum View { LargeIcon = 0, Details = 1, SmallIcon = 2, List = 3, Tile = 4 }
public enum ImeMode { Inherit = -1, NoControl = 0, On = 1, Off = 2, Disable = 3, Hiragana = 4, Katakana = 5, KatakanaHalf = 6, AlphaFull = 7, Alpha = 8, HangulFull = 9, Hangul = 10, Close = 11, OnHalf = 12 }
public enum DrawMode { Normal = 0, OwnerDrawFixed = 1, OwnerDrawVariable = 2 }
public enum ColorDepth { Depth4Bit = 4, Depth8Bit = 8, Depth16Bit = 16, Depth24Bit = 24, Depth32Bit = 32 }
public enum HelpNavigator { Topic = -2147483647, TableOfContents = -2147483646, Index = -2147483645, Find = -2147483644, AssociateIndex = -2147483643, KeywordIndex = -2147483642, TopicId = -2147483641 }
public enum ErrorIconAlignment { TopLeft = 0, TopRight = 1, MiddleLeft = 2, MiddleRight = 3, BottomLeft = 4, BottomRight = 5 }
public enum ErrorBlinkStyle { BlinkIfDifferentError = 0, AlwaysBlink = 1, NeverBlink = 2 }
public enum MaskFormat { ExcludePromptAndLiterals = 0, IncludePrompt = 1, IncludeLiterals = 2, IncludePromptAndLiterals = 3 }
public enum InsertKeyMode { Default = 0, Insert = 1, Overwrite = 2 }
public enum StatusBarPanelAutoSize { None = 1, Spring = 2, Contents = 3 }
public enum StatusBarPanelBorderStyle { None = 1, Raised = 2, Sunken = 3 }
public enum StatusBarPanelStyle { Text = 1, OwnerDraw = 2 }
public enum TableLayoutPanelCellBorderStyle { None = 0, Single = 1, Inset = 2, InsetDouble = 3, Outset = 4, OutsetDouble = 5, OutsetPartial = 6 }
public enum ToolStripDropDownCloseReason { AppFocusChange = 0, AppClicked = 1, ItemClicked = 2, Keyboard = 3, CloseCalled = 4 }
public enum ButtonBorderStyle { None = 0, Dotted = 1, Dashed = 2, Solid = 3, Inset = 4, Outset = 5 }
[Flags] public enum BoundsSpecified { None = 0, X = 1, Y = 2, Location = 3, Width = 4, Height = 8, Size = 12, All = 15 }
[Flags]
public enum DrawItemState { None = 0, Selected = 1, Grayed = 2, Disabled = 4, Checked = 8, Focus = 16, Default = 32, HotLight = 64, Inactive = 128, NoAccelerator = 256, NoFocusRect = 512, ComboBoxEdit = 4096 }
[Flags]
public enum TextFormatFlags
{
    Default = 0, GlyphOverhangPadding = 0, Left = 0, Top = 0, HorizontalCenter = 1, Right = 2, VerticalCenter = 4, Bottom = 8, WordBreak = 0x10, SingleLine = 0x20, ExpandTabs = 0x40, NoClipping = 0x100, ExternalLeading = 0x200,
    NoPrefix = 0x800, Internal = 0x1000, TextBoxControl = 0x2000, PathEllipsis = 0x4000, EndEllipsis = 0x8000, ModifyString = 0x10000, RightToLeft = 0x20000, WordEllipsis = 0x40000, NoFullWidthCharacterBreak = 0x80000,
    HidePrefix = 0x100000, PrefixOnly = 0x200000, PreserveGraphicsClipping = 0x1000000, PreserveGraphicsTranslateTransform = 0x2000000, NoPadding = 0x10000000, LeftAndRightPadding = 0x20000000,
}
[Flags] public enum MouseButtons { None = 0, Left = 0x100000, Right = 0x200000, Middle = 0x400000, XButton1 = 0x800000, XButton2 = 0x1000000 }
[Flags] public enum DragDropEffects { None = 0, Copy = 1, Move = 2, Link = 4, Scroll = int.MinValue, All = Copy | Move | Scroll }
[Flags]
public enum ControlStyles
{
    ContainerControl = 1, UserPaint = 2, Opaque = 4, ResizeRedraw = 0x10, FixedWidth = 0x20, FixedHeight = 0x40, StandardClick = 0x100, Selectable = 0x200, UserMouse = 0x400,
    SupportsTransparentBackColor = 0x800, StandardDoubleClick = 0x1000, AllPaintingInWmPaint = 0x2000, CacheText = 0x4000, EnableNotifyMessage = 0x8000, DoubleBuffer = 0x10000,
    OptimizedDoubleBuffer = 0x20000, UseTextForAccessibility = 0x40000,
}

/// <summary>The keys, with the numbers that Windows has for them.</summary>
[Flags]
public enum Keys
{
    None = 0, LButton = 1, RButton = 2, Cancel = 3, MButton = 4, Back = 8, Tab = 9, LineFeed = 10, Clear = 12, Return = 13, Enter = 13, ShiftKey = 16, ControlKey = 17, Menu = 18, Pause = 19, Capital = 20, CapsLock = 20,
    Escape = 27, Space = 32, Prior = 33, PageUp = 33, Next = 34, PageDown = 34, End = 35, Home = 36, Left = 37, Up = 38, Right = 39, Down = 40, Select = 41, Print = 42, Execute = 43, Snapshot = 44, PrintScreen = 44,
    Insert = 45, Delete = 46, Help = 47, D0 = 48, D1, D2, D3, D4, D5, D6, D7, D8, D9, A = 65, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z, LWin = 91, RWin = 92, Apps = 93, Sleep = 95,
    NumPad0 = 96, NumPad1, NumPad2, NumPad3, NumPad4, NumPad5, NumPad6, NumPad7, NumPad8, NumPad9, Multiply = 106, Add = 107, Separator = 108, Subtract = 109, Decimal = 110, Divide = 111,
    F1 = 112, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12, F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24, NumLock = 144, Scroll = 145, LShiftKey = 160, RShiftKey = 161, LControlKey = 162, RControlKey = 163,
    LMenu = 164, RMenu = 165, OemSemicolon = 186, Oem1 = 186, Oemplus = 187, Oemcomma = 188, OemMinus = 189, OemPeriod = 190, OemQuestion = 191, Oem2 = 191, Oemtilde = 192, Oem3 = 192, OemOpenBrackets = 219, Oem4 = 219,
    OemPipe = 220, Oem5 = 220, OemCloseBrackets = 221, Oem6 = 221, OemQuotes = 222, Oem7 = 222, Oem8 = 223, OemBackslash = 226, Oem102 = 226, ProcessKey = 229, Packet = 231,
    KeyCode = 0xFFFF, Shift = 0x10000, Control = 0x20000, Alt = 0x40000, Modifiers = unchecked((int)0xFFFF0000),
}

[Serializable]
public struct Padding : IEquatable<Padding>
{
    // The resources of a form that can be translated keep such values under the names of these fields.
    private bool _all;
    private int _top, _left, _right, _bottom;

    public static readonly Padding Empty = new(0);
    public Padding(int all) : this(all, all, all, all) { }
    public Padding(int left, int top, int right, int bottom) => (_left, _top, _right, _bottom, _all) = (left, top, right, bottom, left == top && left == right && left == bottom);
    public int Left { readonly get => _left; set => this = new(value, _top, _right, _bottom); }
    public int Top { readonly get => _top; set => this = new(_left, value, _right, _bottom); }
    public int Right { readonly get => _right; set => this = new(_left, _top, value, _bottom); }
    public int Bottom { readonly get => _bottom; set => this = new(_left, _top, _right, value); }
    public int All { readonly get => _all ? _top : -1; set => this = new(value); }
    public readonly int Horizontal => Left + Right;
    public readonly int Vertical => Top + Bottom;
    public readonly Size Size => new(Horizontal, Vertical);
    public readonly bool Equals(Padding other) => (Left, Top, Right, Bottom) == (other.Left, other.Top, other.Right, other.Bottom);
    public override readonly bool Equals(object? other) => other is Padding p && Equals(p);
    public override readonly int GetHashCode() => (Left, Top, Right, Bottom).GetHashCode();
    public static bool operator ==(Padding a, Padding b) => a.Equals(b);
    public static bool operator !=(Padding a, Padding b) => !a.Equals(b);
    public static Padding Add(Padding a, Padding b) => a + b;
    public static Padding operator +(Padding a, Padding b) => new(a.Left + b.Left, a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom);
    public static Padding operator -(Padding a, Padding b) => new(a.Left - b.Left, a.Top - b.Top, a.Right - b.Right, a.Bottom - b.Bottom);
    public override readonly string ToString() => $"{{Left={Left},Top={Top},Right={Right},Bottom={Bottom}}}";
    internal readonly Thickness Thick => new(Left, Top, Right, Bottom);
}

/// <summary>A message of a window. None come here: no control has a window of its own.</summary>
public struct Message
{
    public IntPtr HWnd { get; set; }
    public int Msg { get; set; }
    public IntPtr WParam { get; set; }
    public IntPtr LParam { get; set; }
    public IntPtr Result { get; set; }
    public static Message Create(IntPtr hWnd, int msg, IntPtr wparam, IntPtr lparam) => new() { HWnd = hWnd, Msg = msg, WParam = wparam, LParam = lparam };
}

public interface IMessageFilter { bool PreFilterMessage(ref Message m); }

public class CreateParams
{
    public string? Caption { get; set; }
    public string? ClassName { get; set; }
    public int ClassStyle { get; set; }
    public int Style { get; set; }
    public int ExStyle { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public IntPtr Parent { get; set; }
    public object? Param { get; set; }
}

// What events tell.

public class MouseEventArgs(MouseButtons button, int clicks, int x, int y, int delta) : EventArgs
{
    public MouseButtons Button => button;
    public int Clicks => clicks;
    public int X => x;
    public int Y => y;
    public int Delta => delta;
    public Point Location => new(x, y);
}

public class HandledMouseEventArgs(MouseButtons button, int clicks, int x, int y, int delta, bool defaultHandledValue) : MouseEventArgs(button, clicks, x, y, delta)
{
    public HandledMouseEventArgs(MouseButtons button, int clicks, int x, int y, int delta) : this(button, clicks, x, y, delta, false) { }
    public bool Handled { get; set; } = defaultHandledValue;
}

public class KeyEventArgs(Keys keyData) : EventArgs
{
    private bool _suppress;
    public Keys KeyData => keyData;
    public Keys KeyCode => keyData & Keys.KeyCode;
    public int KeyValue => (int)KeyCode;
    public Keys Modifiers => keyData & Keys.Modifiers;
    public bool Alt => (keyData & Keys.Alt) != 0;
    public bool Control => (keyData & Keys.Control) != 0;
    public virtual bool Shift => (keyData & Keys.Shift) != 0;
    public bool Handled { get; set; }
    public bool SuppressKeyPress { get => _suppress; set => _suppress = Handled = value; }
}

public class KeyPressEventArgs(char keyChar) : EventArgs
{
    public char KeyChar { get; set; } = keyChar;
    public bool Handled { get; set; }
}

public class PreviewKeyDownEventArgs(Keys keyData) : EventArgs
{
    public Keys KeyData => keyData;
    public Keys KeyCode => keyData & Keys.KeyCode;
    public Keys Modifiers => keyData & Keys.Modifiers;
    public bool IsInputKey { get; set; }
}

public class PaintEventArgs(Graphics graphics, Rectangle clipRect) : EventArgs, IDisposable
{
    public Graphics Graphics => graphics;
    public Rectangle ClipRectangle => clipRect;
    public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
    protected virtual void Dispose(bool disposing) { }
}

public sealed class LayoutEventArgs(IComponent? affectedComponent, string? affectedProperty) : EventArgs
{
    public LayoutEventArgs(Control? affectedControl, string? affectedProperty) : this((IComponent?)affectedControl, affectedProperty) { }
    public IComponent? AffectedComponent => affectedComponent;
    public Control? AffectedControl => affectedComponent as Control;
    public string? AffectedProperty => affectedProperty;
}

public class ControlEventArgs(Control? control) : EventArgs { public Control? Control => control; }
public class FormClosingEventArgs(CloseReason closeReason, bool cancel) : CancelEventArgs(cancel) { public CloseReason CloseReason => closeReason; }
public class FormClosedEventArgs(CloseReason closeReason) : EventArgs { public CloseReason CloseReason => closeReason; }
public class LinkLabelLinkClickedEventArgs(MouseButtons button) : EventArgs { public MouseButtons Button => button; }
public class SplitterEventArgs(int x, int y, int splitX, int splitY) : EventArgs
{
    public int X => x;
    public int Y => y;
    public int SplitX { get; set; } = splitX;
    public int SplitY { get; set; } = splitY;
}
public class ScrollEventArgs(ScrollEventType type, int oldValue, int newValue, ScrollOrientation scroll) : EventArgs
{
    public ScrollEventArgs(ScrollEventType type, int newValue) : this(type, -1, newValue, ScrollOrientation.HorizontalScroll) { }
    public ScrollEventArgs(ScrollEventType type, int newValue, ScrollOrientation scroll) : this(type, -1, newValue, scroll) { }
    public ScrollEventArgs(ScrollEventType type, int oldValue, int newValue) : this(type, oldValue, newValue, ScrollOrientation.HorizontalScroll) { }
    public ScrollEventType Type => type;
    public int OldValue => oldValue;
    public int NewValue { get; set; } = newValue;
    public ScrollOrientation ScrollOrientation => scroll;
}
public class ItemCheckEventArgs(int index, CheckState newCheckValue, CheckState currentValue) : EventArgs
{
    public int Index => index;
    public CheckState NewValue { get; set; } = newCheckValue;
    public CheckState CurrentValue => currentValue;
}
public class TreeViewEventArgs(TreeNode? node, TreeViewAction action) : EventArgs
{
    public TreeViewEventArgs(TreeNode? node) : this(node, TreeViewAction.Unknown) { }
    public TreeNode? Node => node;
    public TreeViewAction Action => action;
}
public class TreeViewCancelEventArgs(TreeNode? node, bool cancel, TreeViewAction action) : CancelEventArgs(cancel)
{
    public TreeNode? Node => node;
    public TreeViewAction Action => action;
}
public class ToolStripDropDownClosedEventArgs(ToolStripDropDownCloseReason reason) : EventArgs { public ToolStripDropDownCloseReason CloseReason => reason; }
public class StatusBarPanelClickEventArgs(StatusBarPanel statusBarPanel, MouseButtons button, int clicks, int x, int y) : MouseEventArgs(button, clicks, x, y, 0) { public StatusBarPanel StatusBarPanel => statusBarPanel; }
public class ToolStripItemClickedEventArgs(ToolStripItem clickedItem) : EventArgs { public ToolStripItem ClickedItem => clickedItem; }

public delegate void MouseEventHandler(object? sender, MouseEventArgs e);
public delegate void KeyEventHandler(object? sender, KeyEventArgs e);
public delegate void KeyPressEventHandler(object? sender, KeyPressEventArgs e);
public delegate void PreviewKeyDownEventHandler(object? sender, PreviewKeyDownEventArgs e);
public delegate void PaintEventHandler(object? sender, PaintEventArgs e);
public delegate void LayoutEventHandler(object? sender, LayoutEventArgs e);
public delegate void ControlEventHandler(object? sender, ControlEventArgs e);
public delegate void FormClosingEventHandler(object? sender, FormClosingEventArgs e);
public delegate void FormClosedEventHandler(object? sender, FormClosedEventArgs e);
public delegate void LinkLabelLinkClickedEventHandler(object? sender, LinkLabelLinkClickedEventArgs e);
public delegate void SplitterEventHandler(object? sender, SplitterEventArgs e);
public delegate void ScrollEventHandler(object? sender, ScrollEventArgs e);
public delegate void ItemCheckEventHandler(object? sender, ItemCheckEventArgs e);
public delegate void TreeViewEventHandler(object? sender, TreeViewEventArgs e);
public delegate void TreeViewCancelEventHandler(object? sender, TreeViewCancelEventArgs e);
public delegate void ToolStripItemClickedEventHandler(object? sender, ToolStripItemClickedEventArgs e);
public delegate void ToolStripDropDownClosedEventHandler(object? sender, ToolStripDropDownClosedEventArgs e);
public delegate void StatusBarPanelClickEventHandler(object? sender, StatusBarPanelClickEventArgs e);
