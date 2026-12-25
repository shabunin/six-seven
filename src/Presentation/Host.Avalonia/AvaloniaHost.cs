using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkiaSharp;
using Native = Portable.Windows.Window;

namespace Portable.Windows.On;

/// <summary>
/// Gives our windows real ones of Avalonia. Avalonia has a thread of its own, the first one of the program, as macOS wants it; the
/// windows above live on theirs. The two only leave each other work to do, and neither waits for the other.
/// </summary>
public sealed class AvaloniaHost : Host
{
    private sealed class Nothing : Application;

    private static readonly Dispatcher Ui = Dispatcher.UIThread;
    private readonly List<AvaloniaWindow> _windows = [];
    /// <summary>Never shown: it knows the screens and the clipboard.</summary>
    private readonly global::Avalonia.Controls.Window _hidden = new();
    private volatile IReadOnlyList<Screen> _screens;

    internal static void Do(Action what) => Ui.Post(what, DispatcherPriority.Send);

    private AvaloniaHost()
    {
        _screens = Look();
        _hidden.Screens.Changed += (_, _) => _screens = Look();
        if (Application.Current?.PlatformSettings is { } settings)
        {
            void Read(global::Avalonia.Platform.PlatformColorValues all) => _isDark = all.ThemeVariant == global::Avalonia.Platform.PlatformThemeVariant.Dark;
            Read(settings.GetColorValues());
            settings.ColorValuesChanged += (_, all) => { var before = _isDark; Read(all); if (before != _isDark) TellLookChanged(); };
        }
        Clipboard.GetText = () => Wait(() => _hidden.Clipboard!.TryGetTextAsync());
        Clipboard.SetText = t => Wait(async () => { await _hidden.Clipboard!.SetTextAsync(OperatingSystem.IsWindows() ? t : t.Replace("\r\n", "\n")); return t; });
        Clipboard.GetFiles = () => Wait(async () => (await _hidden.Clipboard!.TryGetFilesAsync())?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray());
    }

    /// <summary>Shows the windows of the program, which runs on a thread of its own, until it is over.</summary>
    public static int Run(Func<int> program)
    {
        AppBuilder.Configure<Nothing>().UsePlatformDetect().SetupWithoutStarting();
        Current = new AvaloniaHost();
        var code = 0;
        Exception? failed = null;
        using var over = new CancellationTokenSource();
        var thread = new Thread(() =>
        {
            try { code = program(); }
            catch (Exception e) { failed = e; }
            finally { Do(over.Cancel); }
        }) { Name = "Program" };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Ui.MainLoop(over.Token);
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
        return code;
    }

    private Screen[] Look()
    {
        var n = 0;
        static Box Of(PixelRect r) => Box.Of(r.X, r.Y, r.Width, r.Height);
        return [.. _hidden.Screens.All.OrderByDescending(static s => s.IsPrimary).Select(s => new Screen(++n, Of(s.Bounds), Of(s.WorkingArea), s.Scaling))];
    }

    /// <summary>Asks the thread of Avalonia for something that takes a while. The windows above may go on with their messages.</summary>
    private static T? Wait<T>(Func<Task<T?>> ask, bool goOn = false)
    {
        var done = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(async () =>
        {
            try { done.SetResult(await ask()); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); done.SetResult(default); }
        });
        if (!goOn) return done.Task.GetAwaiter().GetResult();
        MessageQueue.Current.WaitFor(done.Task);
        return done.Task.Result;
    }

    public override IReadOnlyList<Screen> Screens => _screens is { Count: > 0 } s ? s : base.Screens;

    public override HostWindow Create(Native window)
    {
        var w = new AvaloniaWindow(this, window);
        Do(() => _windows.Add(w));
        return w;
    }
    public override bool GivesHandles => OperatingSystem.IsWindows();
    public override bool ShowsOthers => OperatingSystem.IsWindows();
    internal void Forget(AvaloniaWindow w) => _windows.Remove(w);
    internal bool IsOneActive => _windows.Exists(static w => w.IsActive);

    private Box? _frame;
    public override Box FrameOf(int style, int exStyle) => _frame ?? base.FrameOf(style, exStyle);
    /// <summary>A window with a frame shows how large one is here.</summary>
    internal void KnowFrame(Box frame)
    {
        if (frame == _frame) return;
        _frame = frame;
        foreach (var w in _windows) w.Framed();
    }

    // The mouse.

    private global::Avalonia.Input.Cursor _cursor = global::Avalonia.Input.Cursor.Default;
    internal global::Avalonia.Input.Cursor CursorNow => _cursor;

    public override void ShowCursor(Cursor cursor) => Do(() =>
    {
        _cursor = cursor.Picture is { } p ? new(Of(p), new(cursor.HotX, cursor.HotY)) : new(cursor.Id switch
        {
            0 => StandardCursorType.None,
            32513 => StandardCursorType.Ibeam,
            32514 => StandardCursorType.Wait,
            32515 => StandardCursorType.Cross,
            32516 => StandardCursorType.UpArrow,
            32642 => StandardCursorType.TopLeftCorner,
            32643 => StandardCursorType.TopRightCorner,
            32644 => StandardCursorType.SizeWestEast,
            32645 => StandardCursorType.SizeNorthSouth,
            32646 => StandardCursorType.SizeAll,
            32648 => StandardCursorType.No,
            32649 => StandardCursorType.Hand,
            32650 => StandardCursorType.AppStarting,
            32651 => StandardCursorType.Help,
            _ => StandardCursorType.Arrow,
        });
        foreach (var w in _windows) w.ShowCursor(_cursor);
    });

    internal static Bitmap Of(SKImage image)
    {
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var s = data.AsStream();
        return new(s);
    }

    // What the system has for the user.

    public override bool IsDark => _isDark;
    private volatile bool _isDark;

    public override string[]? Pick(Native? owner, Pick what)
    {
        // Nobody works with the owner meanwhile, but it is drawn.
        var off = owner?.Root is { IsEnabled: true } w ? w : null;
        off?.Enable(false);
        try { return Wait(() => PickThere(owner, what), true) ?? []; }
        finally
        {
            if (off is { IsDestroyed: false }) { off.Enable(true); off.Activate(); }
        }
    }

    private async Task<string[]?> PickThere(Native? owner, Pick what)
    {
        var top = (TopLevel?)_windows.Find(w => w.Window == owner?.Root)?.Real ?? _hidden;
        var storage = top.StorageProvider;
        var start = what.Start is { Length: > 0 } s ? await storage.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(s))) : null;
        FilePickerFileType[] types = [.. (what.Filters ?? []).Select(static f => new FilePickerFileType(f.Name) { Patterns = [.. f.Patterns.Select(static p => p == "*.*" ? "*" : p)] })];
        var first = what.Filter > 0 && what.Filter <= types.Length ? types[what.Filter - 1] : null;
        IEnumerable<IStorageItem> chosen;
        if (what.Folder) chosen = await storage.OpenFolderPickerAsync(new() { Title = what.Title, AllowMultiple = what.Many, SuggestedStartLocation = start });
        else if (what.Save)
            chosen = await storage.SaveFilePickerAsync(new() { Title = what.Title, SuggestedStartLocation = start, SuggestedFileName = what.Name, DefaultExtension = what.Extension, FileTypeChoices = types, SuggestedFileType = first, ShowOverwritePrompt = what.AskBeforeReplacing }) is { } f ? [f] : [];
        else chosen = await storage.OpenFilePickerAsync(new() { Title = what.Title, AllowMultiple = what.Many, SuggestedStartLocation = start, SuggestedFileName = what.Name, FileTypeFilter = types, SuggestedFileType = first });
        return [.. chosen.Select(static i => i.TryGetLocalPath()).OfType<string>()];
    }
}
