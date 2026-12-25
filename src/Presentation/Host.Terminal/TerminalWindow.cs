using System.Text;
using SixSeven.Tui;
using SkiaSharp;
using Native = Portable.Windows.Window;

namespace Portable.Windows.On;

/// <summary>One window on the screen of a terminal, with the frame that a desktop would give it.</summary>
internal sealed class TerminalWindow(TerminalHost host, Native window) : HostWindow
{
    private volatile CellSheet? _content;
    private bool _wasShown;

    public Native Window { get; } = window;
    public override nint Handle { get; } = Stub.Make();

    /// <summary>A popup: without a frame, and the keyboard stays where it is.</summary>
    private bool IsPopup => (Window.ExStyle & (WS.NoActivate | WS.ToolWindow)) != 0 && (Window.Style & WS.Caption) != WS.Caption;

    public override void Draw(SKPicture content) { }
    public override void Draw(CellSheet content)
    {
        _content = content;
        host.Changed();
    }
    public override void SetBounds(Box bounds) => host.Changed();
    public override void Show(bool activate)
    {
        host.Add(this);
        if (_wasShown) return;
        _wasShown = true;
        // A window that needs nearly all of the screen gets all of it, and saves the lines around it.
        if (!Window.HasFrame || Window.Owner != null || (Window.Style & WS.MaximizeBox) == 0 || Window.IsMaximized) return;
        var all = Screen.Primary.Bounds;
        if (Window.Bounds.Width >= all.Width * 4 / 5 && Window.Bounds.Height >= all.Height * 4 / 5) Window.Queue.Later(() => { if (!Window.IsDestroyed && Window.IsVisible) Window.Show(SW.ShowMaximized); });
    }
    public override void Hide() => host.Remove(this);
    public override void Close()
    {
        host.Remove(this);
        Stub.Drop(Handle);
    }
    public override void Activate() { if (!IsPopup) host.Raise(this); }
    public override void ToFront() => host.Raise(this);
    public override void ToBack() => host.Lower(this);
    public override void SetTopmost(bool on) => host.Raise(this);
    public override void SetState(int state)
    {
        // There is no place for icons: the window comes back at once.
        if (state == 1) Window.Queue.Later(() => { if (!Window.IsDestroyed) Window.Show(SW.Restore); });
        host.Changed();
    }
    public override void UpdateStyle() => host.Changed();
    public override void UpdateText() => host.Changed();
    public override void DragMove() => host.BeginDrag(this, Title);
    public override void DragSize(int edge) => host.BeginDrag(this, edge switch { 1 => 1, 2 => 2, 3 => 4, 4 => 5, 5 => 6, 6 => 8, 7 => 9, _ => 10 });

    public void ScreenChanged()
    {
        var all = Screen.Primary.Bounds;
        Window.Queue.Later(() =>
        {
            if (Window.IsDestroyed) return;
            if (Window.IsMaximized) Window.HostState(2, all);
            else if (Window.HasFrame) Window.HostMoved(host.PlaceOf(Window, Window.Bounds));
        });
    }

    // The frame. Its edges are numbered by bits, so that a corner is two of them.

    public const int Left = 1, Right = 2, Top = 4, Bottom = 8, Title = 16, Grow = 32, CloseButton = 33;

    private bool HasClose => (Window.Style & WS.SystemMenu) != 0;
    private bool HasGrow => HasClose && (Window.Style & WS.MaximizeBox) != 0;

    /// <summary>What the mouse is on: 0 for the inside.</summary>
    public int PartAt(int x, int y)
    {
        if (!Window.HasFrame) return 0;
        var b = Window.Bounds;
        if (y == b.Top)
        {
            if (HasClose && x >= b.Right - 4 && x < b.Right - 1) return CloseButton;
            if (HasGrow && x >= b.Right - 7 && x < b.Right - 4) return Grow;
            return Title;
        }
        if (Window.IsMaximized) return 0;
        var edges = (x == b.Left ? Left : x == b.Right - 1 ? Right : 0) | (y == b.Bottom - 1 ? Bottom : 0);
        return edges == 0 ? 0 : (Window.Style & WS.SizeBox) != 0 ? edges : -1;
    }

    public void Drag(int edges, Box from, int x, int y, Box screen)
    {
        var b = edges == Title ? from.Move(x, y) : new Box(
            (edges & Left) != 0 ? Math.Min(from.Left + x, from.Right - 12) : from.Left, (edges & Top) != 0 ? Math.Min(from.Top + y, from.Bottom - 3) : from.Top,
            (edges & Right) != 0 ? Math.Max(from.Right + x, from.Left + 12) : from.Right, (edges & Bottom) != 0 ? Math.Max(from.Bottom + y, from.Top + 3) : from.Bottom);
        // The title has to stay where the mouse can take it.
        if (edges == Title) b = b.Move(Math.Clamp(b.Left, 4 - b.Width, screen.Width - 4) - b.Left, Math.Clamp(b.Top, 0, screen.Height - 1) - b.Top);
        Window.Queue.Later(() => { if (!Window.IsDestroyed) Window.HostMoved(b); });
    }

    public void Draw(CellSheet sheet, bool active)
    {
        var b = Window.Bounds;
        var (ground, ink, accent) = TerminalHost.Shade(active);
        if (!Window.HasFrame)
        {
            if (_content is { } inside) sheet.Put(inside, b.Left, b.Top, b);
            return;
        }
        if (_content is { } content) sheet.Put(content, Window.Origin.X, Window.Origin.Y, Window.IsMaximized ? b : new(b.Left + 1, b.Top + 1, b.Right - 1, b.Bottom - 1));

        void Put(int x, int y, int sign, SKColor c, CellLook look = 0)
        {
            if (!sheet.Bounds.Has(x, y)) return;
            sheet.Fill(x, y, ground);
            sheet.Write(x, y, sign, 1, c, look);
        }
        for (var x = b.Left; x < b.Right; x++) Put(x, b.Top, ' ', ink);
        if (!Window.IsMaximized)
        {
            var line = active ? accent : ink;
            for (var y = b.Top + 1; y < b.Bottom; y++)
                foreach (var x in new[] { b.Left, b.Right - 1 }) Edge(x, y, y == b.Bottom - 1 ? x == b.Left ? '└' : '┘' : '│');
            for (var x = b.Left + 1; x < b.Right - 1; x++) Edge(x, b.Bottom - 1, '─');
            void Edge(int x, int y, int sign)
            {
                if (!sheet.Bounds.Has(x, y)) return;
                // As the ground of the window itself, so that the line belongs to it. The one below does not change with what is above it.
                var near = y == b.Bottom - 1 ? b.Left + 1 : Math.Clamp(x, b.Left + 1, Math.Max(b.Left + 1, b.Right - 2));
                var below = Math.Clamp(y, b.Top + 1, Math.Max(b.Top + 1, b.Bottom - 2));
                if (sheet.Bounds.Has(near, below)) sheet.Fill(x, y, sheet[near, below].Ground.WithAlpha(255));
                sheet.Write(x, y, sign, 1, line);
            }
        }
        var buttons = (HasClose ? 3 : 0) + (HasGrow ? 3 : 0);
        var at = b.Left + 1;
        foreach (var r in Window.Text.EnumerateRunes())
        {
            var width = Ansi.RuneWidth(r);
            if (at + width > b.Right - 1 - buttons) break;
            if (width == 0 || !sheet.Bounds.Has(at, b.Top) || !sheet.Bounds.Has(at + width - 1, b.Top)) { at += width; continue; }
            sheet.Write(at, b.Top, r.Value, width, ink, active ? CellLook.Bold : 0);
            at += width;
        }
        if (HasGrow) Put(b.Right - 6, b.Top, Window.IsMaximized ? '▾' : '▴', ink);
        if (HasClose) Put(b.Right - 3, b.Top, '×', ink, CellLook.Bold);
    }
}
