using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace System.Media;

/// <summary>
/// Plays a file through Windows, or through the player that the system has; where there is none it stays silent. So it does while an
/// agent works in an app: nobody has pressed anything then who would expect a sound.
/// </summary>
internal static class Player
{
    private static Process? _now;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)] private static extern bool PlaySound(string? file, nint module, int how);
    [DllImport("user32.dll")] private static extern bool MessageBeep(int type);

    public static void Beep(int type)
    {
        if (OperatingSystem.IsWindows() && Portable.Windows.Desktop.Apart == null) MessageBeep(type);
    }

    public static void Play(string? file, bool wait, bool again)
    {
        if (Portable.Windows.Desktop.Apart != null) return;
        // A file name, and no sound of the system instead.
        if (OperatingSystem.IsWindows()) { PlaySound(file, 0, file == null ? 0 : 0x20002 | (wait ? 0 : 1) | (again ? 8 : 0)); return; }
        try { _now?.Kill(); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* It is over already. */ }
        _now = null;
        if (file == null) return;
        foreach (var player in OperatingSystem.IsMacOS() ? ["afplay"] : new[] { "pw-play", "paplay", "aplay" })
            try
            {
                _now = Process.Start(new ProcessStartInfo(player, [file]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
                if (_now == null) continue;
                var p = _now;
                if (wait) p.WaitForExit();
                else if (again) { p.EnableRaisingEvents = true; p.Exited += (_, _) => { if (_now == p) Play(file, false, true); }; }
                return;
            }
            catch (Win32Exception) { /* There is no such player, the next one. */ }
    }
}

public class SystemSound
{
    private readonly int _type;
    internal SystemSound(int type) => _type = type;
    public void Play() => Player.Beep(_type);
}

public static class SystemSounds
{
    public static SystemSound Asterisk { get; } = new(0x40);
    public static SystemSound Beep { get; } = new(0);
    public static SystemSound Exclamation { get; } = new(0x30);
    public static SystemSound Hand { get; } = new(0x10);
    public static SystemSound Question { get; } = new(0x20);
}

public class SoundPlayer : Component, ISerializable
{
    private string _location = "";
    private Stream? _stream;
    private string? _file;

    public SoundPlayer() { }
    public SoundPlayer(string soundLocation) => _location = soundLocation ?? "";
    public SoundPlayer(Stream? stream) => _stream = stream;
    protected SoundPlayer(SerializationInfo serializationInfo, StreamingContext context) => throw new PlatformNotSupportedException();

    public int LoadTimeout { get; set; } = 10000;
    public object? Tag { get; set; }
    public bool IsLoadCompleted => _file != null;

    public string SoundLocation
    {
        get => _location;
        set { if (_location == (value ?? "")) return; _location = value ?? ""; _stream = null; Forget(); OnSoundLocationChanged(EventArgs.Empty); }
    }
    public Stream? Stream
    {
        get => _stream;
        set { if (_stream == value) return; _stream = value; _location = ""; Forget(); OnStreamChanged(EventArgs.Empty); }
    }

    public event AsyncCompletedEventHandler? LoadCompleted;
    public event EventHandler? SoundLocationChanged;
    public event EventHandler? StreamChanged;

    public void Load()
    {
        if (_file != null) return;
        if (_stream != null)
        {
            var to = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():n}.wav");
            using (var f = File.Create(to)) _stream.CopyTo(f);
            _file = to;
        }
        else
        {
            var from = _location.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(_location).LocalPath : _location;
            _file = File.Exists(from) ? Path.GetFullPath(from) : throw new FileNotFoundException("There is no sound at this place.", _location);
        }
        OnLoadCompleted(new AsyncCompletedEventArgs(null, false, null));
    }

    public void LoadAsync() => Load();
    public void Play() { Load(); Player.Play(_file, false, false); }
    public void PlaySync() { Load(); Player.Play(_file, true, false); }
    public void PlayLooping() { Load(); Player.Play(_file, false, true); }
    public void Stop() => Player.Play(null, false, false);

    protected virtual void OnLoadCompleted(AsyncCompletedEventArgs e) => LoadCompleted?.Invoke(this, e);
    protected virtual void OnSoundLocationChanged(EventArgs e) => SoundLocationChanged?.Invoke(this, e);
    protected virtual void OnStreamChanged(EventArgs e) => StreamChanged?.Invoke(this, e);

    protected override void Dispose(bool disposing)
    {
        Forget();
        base.Dispose(disposing);
    }

    void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context) => throw new PlatformNotSupportedException();

    private void Forget()
    {
        var own = _file != null && _location.Length == 0 ? _file : null;
        _file = null;
        if (own != null) try { File.Delete(own); } catch (IOException) { /* It is being played; the system clears this folder. */ }
    }
}
