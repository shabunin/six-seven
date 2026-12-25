namespace Portable;

/// <summary>The clipboard of the system. The windows know how to reach it; until there are some, the text stays here.</summary>
public static class Clipboard
{
    private static string? _text;

    public static Func<string?> GetText { get => Own is { } d ? () => d.Copied : field; set; } = () => _text;
    public static Action<string> SetText { get => Own is { } d ? t => d.Copied = t : field; set; } = t => _text = t;
    public static Func<string[]?> GetFiles { get => Own is null ? field : () => null; set; } = () => null;

    /// <summary>Whoever works on a stage has a clipboard for themselves there: the one of the system is for the user.</summary>
    public static Windows.Desktop? Own => Windows.Desktop.Apart?.Desktop;
}
