using System.Text.Json;
using System.Windows;

namespace SixSeven.Host;

// Store normal bounds even if the user left a window maximized or minimized.
internal sealed record WindowPlacement(double Left, double Top, double Width, double Height, bool Maximized)
{
    internal static WindowPlacement? Of(Window window)
    {
        var b = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)
            : window.RestoreBounds;
        if (b.IsEmpty || !double.IsFinite(b.Left + b.Top + b.Width + b.Height) || b.Width <= 0 || b.Height <= 0) return null;
        return new(b.Left, b.Top, b.Width, b.Height, window.WindowState == WindowState.Maximized);
    }

    internal void Apply(Window window)
    {
        var area = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (area.Width <= 0 || area.Height <= 0 || !double.IsFinite(Left + Top + Width + Height) || Width <= 0 || Height <= 0) return;
        // An external display may have been disconnected between runs.
        if (!area.IntersectsWith(new Rect(Left, Top, Width, 28))) area = SystemParameters.WorkArea;
        var width = Math.Clamp(Width, window.MinWidth, Math.Max(window.MinWidth, area.Width));
        var height = Math.Clamp(Height, window.MinHeight, Math.Max(window.MinHeight, area.Height));
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.WindowState = WindowState.Normal;
        window.Width = width;
        window.Height = height;
        window.Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - width));
        window.Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - height));
        if (Maximized) window.WindowState = WindowState.Maximized;
    }

    internal static void Remember(Window window, string path, bool save)
    {
        try
        {
            if (!save)
            {
                if (File.Exists(path)) JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(path))?.Apply(window);
            }
            else if (Of(window) is { } position)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(position));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write("Workbench", "WARN", e.Message);
        }
    }
}
