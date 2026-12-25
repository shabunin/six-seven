namespace Portable;

/// <summary>The color of the system that marks what is chosen, with its lighter and darker shades, as the Fluent theme asks for them.</summary>
public static class Accent
{
    // Those of Windows as it comes: the lightest first, the color itself in the middle, then the darkest, then its opposite.
    private static readonly uint[] Usual = [0xFF99EBFF, 0xFF4CC2FF, 0xFF0091F8, 0xFF0078D4, 0xFF0067C0, 0xFF003E92, 0xFF001A68, 0xFFF7630C];
    private static uint[]? _palette;

    /// <summary>The color as ARGB.</summary>
    /// <param name="type">As Windows counts them: 0 the background, 1 the text, 2 to 4 darker, 5 the accent, 6 to 8 lighter, 9 the opposite.</param>
    public static uint Of(int type)
    {
        var palette = Look.Now.Accent is { } own ? Shades(own) : _palette ??= Palette();
        return type switch
        {
            0 => IsLight ? 0xFFFFFFFF : 0xFF000000,
            1 => IsLight ? 0xFF000000 : 0xFFFFFFFF,
            >= 2 and <= 8 => palette[8 - type],
            _ => palette[7],
        };
    }

    /// <summary>Whether programs have light windows.</summary>
    public static bool IsLight => Look.Now.IsLight ?? !Look.IsSystemDark;

    /// <summary>The shades of a color, from the lightest to the darkest, and its opposite.</summary>
    private static uint[] Shades(uint color)
    {
        uint Mix(uint with, double part)
        {
            uint One(int at) => (uint)Math.Round((color >> at & 255) * (1 - part) + (with >> at & 255) * part) << at;
            return 0xFF000000 | One(16) | One(8) | One(0);
        }
        return [Mix(0xFFFFFF, .6), Mix(0xFFFFFF, .4), Mix(0xFFFFFF, .2), color, Mix(0, .16), Mix(0, .36), Mix(0, .56), ~color | 0xFF000000];
    }

    private static uint[] Palette()
    {
        // Four bytes for each: red, green, blue and one that is not used.
        if (!OperatingSystem.IsWindows() || Read(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette") is not byte[] { Length: >= 32 } b) return Usual;
        return [.. Enumerable.Range(0, 8).Select(i => 0xFF000000u | (uint)b[i * 4] << 16 | (uint)b[i * 4 + 1] << 8 | b[i * 4 + 2])];
    }

    private static object? Read(string key, string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { using var k = Registry.CurrentUser.OpenSubKey(key); return k?.GetValue(name); }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return null; }
    }
}
