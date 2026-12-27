using SkiaSharp;

namespace Portable.Windows;

/// <summary>What gives the windows a place on a real screen. Without one everything works as well, only nobody sees it.</summary>
public abstract class Host
{
    /// <summary>That of the desktop of this thread. The one that is given here is for the program.</summary>
    public static Host Current { get => Desktop.Current.Host; set => Desktop.Main.Host = value; }

    public abstract HostWindow Create(Window window);
    /// <summary>Whether its windows have numbers that the functions of the system take. Then they are made at once, and not when they are first shown.</summary>
    public virtual bool GivesHandles => false;
    /// <summary>Whether a window of the system can be seen inside one of these, as the one of Internet Explorer.</summary>
    public virtual bool ShowsOthers => false;
    /// <summary>Whether this thread is the one the host gets its events on.</summary>
    public virtual bool Serves(MessageQueue queue) => false;
    /// <summary>Runs the events of the host until the queue has work or the time is over, -1 for as long as it takes.</summary>
    public virtual void Wait(MessageQueue queue, int most) { }
    public virtual void Wake(MessageQueue queue) { }

    public virtual IReadOnlyList<Screen> Screens { get; } = [new(1, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1)];
    /// <summary>Left, top, right and bottom of the frame that the host draws around a window with a title.</summary>
    public virtual Box FrameOf(int style, int exStyle)
    {
        var s = Screen.Primary.Scale;
        var edge = (int)Math.Round(8 * s);
        return new(edge, (int)Math.Round(31 * s), edge, edge);
    }
    /// <summary>The place that a window gets that asks for this one.</summary>
    public virtual Box PlaceOf(Window window, Box wanted) => wanted;
    /// <summary>The point where the user writes now, in the window that has the keyboard. None when nothing is written.</summary>
    public virtual void ShowCaret(Window? window, int x, int y) { }
    /// <summary>How many pictures a second are worth drawing.</summary>
    public virtual int FrameRate => 60;
    public virtual void CaptureMouse(Window? window) { }
    public virtual void ShowCursor(Cursor cursor) { }
    /// <summary>Whether the user has set the system to dark windows.</summary>
    public virtual bool IsDark => false;
    /// <summary>Told when the user changes that. It may come from any thread.</summary>
    public event Action? LookChanged;
    protected void TellLookChanged() => LookChanged?.Invoke();
    public virtual uint Accent => 0xFF0078D7;
    public virtual void Beep() { }
    /// <summary>Opens a file or an address with the program that is there for it.</summary>
    public virtual void Open(string what) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();
    /// <summary>A box with a message. The kind and the answer are those of Windows. Null when the host has none of its own.</summary>
    public virtual int? Ask(Window? owner, string text, string title, int kind) => null;
    /// <summary>The same box made of the controls above, for hosts that have none.</summary>
    public static Func<Window?, string, string, int, int>? AskAbove { get; set; }
    /// <summary>The same for files: a window made of the controls above.</summary>
    public static Func<Window?, Pick, string[]?>? PickAbove { get; set; }
    /// <summary>Lets the user choose files or a folder with what the system has for it. Null when there is nothing, none when the user changed their mind.</summary>
    public virtual string[]? Pick(Window? owner, Pick what) => null;

    /// <summary>What the key Enter would answer.</summary>
    public static int DefaultAnswer(int kind)
    {
        int[] answers = (kind & 15) switch { 1 => [1, 2], 2 => [3, 4, 5], 3 => [6, 7, 2], 4 => [6, 7], 5 => [4, 2], 6 => [2, 10, 11], _ => [1] };
        return answers[Math.Min(kind >> 8 & 15, answers.Length - 1)];
    }
}

/// <summary>The real window behind one of ours. All measures are in points of the screen.</summary>
public abstract class HostWindow
{
    public virtual nint Handle => 0;
    public abstract void SetBounds(Box bounds);
    public abstract void Show(bool activate);
    public abstract void Hide();
    public abstract void Close();
    public abstract void Draw(SKPicture content);
    /// <summary>The same for a host whose screen is made of cells: see <see cref="Cells"/>.</summary>
    public virtual void Draw(CellSheet content) { }
    public virtual void Activate() { }
    public virtual void SetOwner(Window? owner) { }
    public virtual void SetTopmost(bool on) { }
    public virtual void ToFront() { }
    public virtual void ToBack() { }
    /// <summary>0 as usual, 1 as an icon, 2 over the whole screen.</summary>
    public virtual void SetState(int state) { }
    public virtual void UpdateStyle() { }
    public virtual void UpdateText() { }
    public virtual void DragMove() { }
    /// <summary>1 left, 2 right, 3 top, 4 and 5 its corners, 6 bottom, 7 and 8 its corners.</summary>
    public virtual void DragSize(int edge) { }
    public virtual void SetIcon(SKImage? icon) { }
    public virtual void SetRegion(Region? region) { }
}

/// <summary>What is to be chosen. The filters are names with their patterns.</summary>
public sealed record Pick(string Title, bool Save = false, bool Folder = false, bool Many = false, string? Start = null, string? Name = null, string? Extension = null, (string Name, string[] Patterns)[]? Filters = null, int Filter = 0, bool AskBeforeReplacing = true)
{
    /// <summary>The only place it may be in. Without one it may be anywhere.</summary>
    public Reach? Within { get; init; }
}

/// <summary>A folder that somebody is kept to, and whether a file or a folder is in it.</summary>
public sealed record Reach(string Folder, Func<string, bool> Has);

/// <summary>Keeps the pictures of the windows and shows them to nobody but the tests.</summary>
public sealed class HiddenHost : Host
{
    public sealed class Hidden(Window window) : HostWindow
    {
        public override nint Handle { get; } = Stub.Make();
        public Window Window { get; } = window;
        public SKPicture? Picture { get; private set; }
        public bool IsShown { get; private set; }
        public override void SetBounds(Box bounds) { }
        public override void Show(bool activate) => IsShown = true;
        public override void Hide() => IsShown = false;
        public override void Close()
        {
            IsShown = false;
            Stub.Drop(Handle);
        }
        public override void Draw(SKPicture content) => Picture = content;
    }

    public override HostWindow Create(Window window) => new Hidden(window);

    public override bool GivesHandles => Stub.IsPossible;

    /// <summary>Answers questions, where there is nobody to ask.</summary>
    public static Func<string, int?>? Answer { get; set; }
    /// <summary>Lets questions come up in a window, as where a user sees them. Somebody has to click there then.</summary>
    public static bool ShowsQuestions { get; set; }
    public override int? Ask(Window? owner, string text, string title, int kind) => ShowsQuestions ? null : Answer?.Invoke(text) ?? DefaultAnswer(kind);
    /// <summary>Chooses files in the place of a user.</summary>
    public static Func<Pick, string[]?>? Picker { get; set; }
    public override string[]? Pick(Window? owner, Pick what) => Picker?.Invoke(what) ?? [];
}

public sealed record Screen(nint Handle, Box Bounds, Box Work, double Scale)
{
    public static Screen Primary => FirstOf(Host.Current);
    /// <summary>That of the user. What a program asks for once and keeps for all its windows is of this one.</summary>
    public static Screen OfProgram => FirstOf(Desktop.Main.Host);
    private static Screen FirstOf(Host host) => host.Screens is { Count: > 0 } all ? all[0] : new(1, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1);

    /// <summary>The screen that has the most of it, or the one that is next to it.</summary>
    public static Screen Of(Box b)
    {
        var (best, most) = (Primary, long.MinValue);
        foreach (var s in Host.Current.Screens)
        {
            var (w, h) = (Math.Min(b.Right, s.Bounds.Right) - Math.Max(b.Left, s.Bounds.Left), Math.Min(b.Bottom, s.Bounds.Bottom) - Math.Max(b.Top, s.Bounds.Top));
            var fit = w >= 0 && h >= 0 ? (long)Math.Max(w, 1) * Math.Max(h, 1) : -(long)(Math.Max(0, -w) + Math.Max(0, -h));
            if (fit > most) (best, most) = (s, fit);
        }
        return best;
    }
    public static Screen? Find(nint handle) => Host.Current.Screens.FirstOrDefault(s => s.Handle == handle);
}

/// <summary>A pointer for the mouse, one of the known ones or one with a picture of its own.</summary>
public sealed class Cursor : IDisposable
{
    public const int Arrow = 32512;
    private static readonly Dictionary<int, nint> Known = [];

    public int Id { get; init; }
    public SKImage? Picture { get; init; }
    public int HotX { get; init; }
    public int HotY { get; init; }

    public static nint Now { get => Desktop.Current.Cursor; private set => Desktop.Current.Cursor = value; }

    public static nint Load(int id)
    {
        lock (Known)
        {
            if (!Known.TryGetValue(id, out var h)) Known[id] = h = Handles.Add(new Cursor { Id = id });
            Handles.AddRef(h);
            return h;
        }
    }
    public static nint Set(int id) => Set(Load(id));
    public static nint Set(nint handle)
    {
        var old = Now;
        if (old == handle) return old;
        Now = handle;
        Host.Current.ShowCursor(Handles.Find<Cursor>(handle) ?? new());
        return old;
    }
    public static int Show(bool on) => Desktop.Current.CursorShown += on ? 1 : -1;
    public void Dispose() => Picture?.Dispose();
}

/// <summary>Sizes and times as a Windows of today has them.</summary>
public static class Metrics
{
    public const int DoubleClickTime = 500, CaretBlinkTime = 530;

    // Of the sizes below those that are heights.
    private static readonly HashSet<int> Heights = [1, 3, 4, 6, 8, 9, 10, 12, 14, 15, 17, 20, 29, 31, 33, 35, 37, 39, 46, 48, 50, 51, 53, 55, 58, 60, 62, 69, 72, 77, 79];

    public static int Get(int what)
    {
        var n = Measure(what);
        if (Cells.On)
        {
            // The program takes every point for 8 units, and a cell is twice as high.
            if (what is 19 or 41 or 42 or 43 or 22 or 23 or 56 or 75 or 80 or 81 or 83 or 84 or 91 or 92) return n;
            if (what is 0 or 16 or 59 or 61 or 76 or 78) return n;
            if (what is 1 or 17 or 60 or 62 or 77 or 79) return 2 * n;
            if (what is 2 or 3 or 9 or 10 or 20 or 21) return what is 3 or 9 or 20 ? 2 : 1;
            // Two clicks on one cell are a double click. WPF wants them to be nearer to each other than this.
            if (what is 36 or 37) return 1;
            return Heights.Contains(what) ? 2 * (int)Math.Round(n / (double)Cells.Height) : (int)Math.Round(n / (double)Cells.Width);
        }
        // What is a size of a thing grows with the screen, what is one of the screen itself has grown already.
        return what is 0 or 1 or 16 or 17 or 19 or 43 or 22 or 23 or (>= 40 and <= 44) or 56 or 75 or (>= 59 and <= 63) or (>= 76) ? n : (int)Math.Round(n * Screen.Primary.Scale);
    }

    private static int Measure(int what)
    {
        var s = Screen.OfProgram;
        var all = Desktop.Main.Host.Screens;
        switch (what)
        {
            case 0: return s.Bounds.Width;
            case 1: return s.Bounds.Height;
            case 2 or 3 or 9 or 10 or 20 or 21: return 17;
            case 4: return 23;
            case 5 or 6 or 7 or 8: return what < 7 ? 1 : 3;
            case 11 or 12 or 13 or 14: return 32;
            case 15: return 20;
            case 16: return s.Work.Width;
            case 17: return s.Work.Height - 23;
            case 19 or 43: return what == 19 ? 1 : 3;
            case 28: return 136;
            case 29: return 39;
            case 30 or 31: return what == 30 ? 36 : 22;
            case 32 or 33: return 4;
            case 34: return 136;
            case 35: return 39;
            case 36 or 37 or 68 or 69: return 4;
            case 38 or 39: return 75;
            case 45 or 46: return 2;
            case 47 or 48: return what == 47 ? 160 : 28;
            case 49 or 50: return 16;
            case 51: return 23;
            case 52 or 53: return 22;
            case 54 or 55: return 19;
            case 57 or 58: return what == 57 ? 160 : 28;
            case 59: return s.Work.Width + 16;
            case 60: return s.Work.Height + 16;
            case 61: return s.Work.Width + 16;
            case 62: return s.Work.Height + 16;
            case 71 or 72: return 15;
            case 75: return 1;
            case 76: return all.Min(static x => x.Bounds.Left);
            case 77: return all.Min(static x => x.Bounds.Top);
            case 78: return all.Max(static x => x.Bounds.Right) - all.Min(static x => x.Bounds.Left);
            case 79: return all.Max(static x => x.Bounds.Bottom) - all.Min(static x => x.Bounds.Top);
            case 80: return all.Count;
            case 81: return 1;
            case 83 or 84: return 1;
            case 91: return 1;
            case 92: return 4;
            default: return 0;
        }
    }

    /// <summary>Red lowest, as Windows keeps its colours.</summary>
    public static int Color(int what) => Look.Now.Colours.TryGetValue(what, out var own) ? own : UsualColor(what);

    /// <summary>The same for a Windows that was just installed, whatever the look is now.</summary>
    public static int UsualColor(int what) => what switch
    {
        0 => 0xC8C8C8, 1 => 0x000000, 2 => 0xD1B499, 3 => 0xDBCDBF, 4 => 0xF0F0F0, 5 => 0xFFFFFF, 6 => 0x646464, 7 => 0x000000, 8 => 0x000000, 9 => 0x000000,
        10 => 0xB4B4B4, 11 => 0xFCF7F4, 12 => 0xABABAB, 13 => 0xD77800, 14 => 0xFFFFFF, 15 => 0xF0F0F0, 16 => 0xA0A0A0, 17 => 0x6D6D6D, 18 => 0x000000, 19 => 0x000000,
        20 => 0xFFFFFF, 21 => 0x696969, 22 => 0xE3E3E3, 23 => 0x000000, 24 => 0xE1FFFF, 26 => 0xCC6600, 27 => 0xEAD1B9, 28 => 0xF2E4D7, 29 => 0xD77800, 30 => 0xF0F0F0,
        _ => 0,
    };
}
