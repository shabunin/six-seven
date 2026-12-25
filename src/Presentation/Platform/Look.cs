using Portable.Windows;

namespace Portable;

/// <summary>
/// What WPF is told about the looks of the system: the theme, the colours, the font. On Windows the user sets them for all
/// programs, here the program does it for itself. What nobody has set is as on a Windows that was just installed.
/// </summary>
public sealed record Look
{
    /// <summary>The look of now.</summary>
    public static Look Now { get; private set; } = new();

    /// <summary>The theme of Windows, as its file is named: Aero, Luna or Royale. Empty for the classic look.</summary>
    public string Theme { get; init; } = "Aero";
    /// <summary>The colour of it, as Windows names it: NormalColor, HomeStead or Metallic.</summary>
    public string Colour { get; init; } = "NormalColor";
    /// <summary>An assembly with a theme for the elements of WPF itself, in place of the one of Windows, and the dictionary in it.</summary>
    public (string Assembly, string Dictionary)? Own { get; init; }
    /// <summary>System colours by their numbers of Windows, red lowest. One that is not here is the usual one.</summary>
    public IReadOnlyDictionary<int, int> Colours { get; init; } = new Dictionary<int, int>();
    /// <summary>The font of windows and menus, and its size at 96 points an inch.</summary>
    public string Font { get; init; } = "Segoe UI";
    public double FontSize { get; init; } = 12;
    /// <summary>Whether windows are light. Null for what the system says.</summary>
    public bool? IsLight { get; init; }
    /// <summary>The colour that marks what is chosen, as ARGB. Null for that of the system.</summary>
    public uint? Accent { get; init; }

    /// <summary>Whether the system wants dark windows.</summary>
    public static bool IsSystemDark => Host.Current.IsDark;

    private const int WM_SETTINGCHANGE = 0x001A, WM_THEMECHANGED = 0x031A, SPI_SETNONCLIENTMETRICS = 0x002A;

    /// <summary>Takes another look and tells all windows, as Windows does: those of this thread at once, all others when their thread comes to it.</summary>
    public static void Set(Look look)
    {
        var old = Now;
        Now = look;
        if (old == look) return;
        void Tell(int message, nint what)
        {
            foreach (var w in Windows.Window.Everyone.Where(static w => !w.IsDestroyed).OrderBy(static w => w.Queue != MessageQueue.Current).ToList())
                if (w.Queue == MessageQueue.Current) w.Send(message, what, 0);
                else w.Post(message, what, 0);
        }
        // The sizes of the font are read again only when it comes first.
        if ((old.Font, old.FontSize) != (look.Font, look.FontSize)) Tell(WM_SETTINGCHANGE, SPI_SETNONCLIENTMETRICS);
        Tell(WM_THEMECHANGED, 0);
    }
}
