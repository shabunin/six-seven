using System.Windows;
using System.Windows.Media;
using static SixSeven.Host.Grounds;

namespace SixSeven.Host;

internal sealed partial record Skin
{
    /// <summary>All themes, the usual one first.</summary>
    internal static readonly Skin[] All =
    [
        new("", "Workbench", "Flat and quiet, with a bar in the colour of your choice")
        {
            OwnAccent = Orange, HasBrightTop = true, FillsTicks = true, Form = new() { SheetCast = 5 },
            Paint = g => g.Plain("Cast", Shade(g.IsDark ? 0.16 : 0.035))
        },
        new("smooth", "Smooth", "Round corners and soft greys")
        {
            OwnAccent = Of(0x1F66B5), HasOwnButtons = true, FillsTicks = true,
            Form = new(4, 4, 5, 7, 4, Scroll: 13, Arrow: 0, ScrollRadius: 4, ScrollGap: 3, Tick: 14, Slider: 8, Menu: 4, Card: 7) { SheetCast = 8, Row = 4, RowRoom = new(4, 1, 4, 1) },
            Light = [("Page", 0xFFFFFF), ("Row", 0xFAFAFA), ("Panel", 0xF3F3F3), ("Soft", 0xEAEAEA), ("Top", 0xE9EBEF), ("TopNew", 0xDADDE3), ("TopDown", 0xCDD1D9),
                ("Button", 0xFBFBFB), ("ButtonOver", 0xF4F4F4), ("ButtonDown", 0xEAEAEA), ("ButtonOff", 0xF5F5F5), ("ButtonEdge", 0xD0D0D0), ("ButtonEdgeOver", 0xBDBDBD), ("Tab", 0xF3F3F3), ("ScrollGround", 0xFAFAFA), ("ScrollButton", 0xFAFAFA), ("WinCloseOver", 0xC42B1C), ("WinCloseDown", 0xB3261B), ("OnWinCloseOver", 0xFFFFFF)],
            Dark = [("Page", 0x202020), ("Row", 0x242424), ("Panel", 0x2A2A2A), ("Soft", 0x363636), ("Field", 0x2D2D2D), ("Popup", 0x2C2C2C), ("WinCloseOver", 0xC42B1C), ("WinCloseDown", 0xB3261B), ("OnWinCloseOver", 0xFFFFFF)],
            Paint = g =>
            {
                g.Plain("Cast", Shade(g.IsDark ? 0.13 : 0.028));
                g.Plain("ToolOverEdge ToolDownEdge", Colors.Transparent);
                // The lower edge of a button is a trace darker, as if it stood out a little.
                foreach (var edge in new[] { "ButtonEdge", "ChoiceEdge" }) g.Down(edge, (0, g[edge]), (0.88, g[edge]), (1, Lit(g[edge], g.IsDark ? -0.35 : -0.18)));
            }
        },
        new("pearl", "Pearl", "Light surfaces, round buttons and thin scroll bars")
        {
            OwnAccent = Of(0x1668D0), HasOwnButtons = true, HasStrongMark = true, FillsTicks = true, FillsButtons = true,
            Form = new(6, 5, 6, 8, 6, Scroll: 12, Arrow: 0, ScrollRadius: 4, ScrollGap: 2, Tick: 14, Slider: 9, Menu: 5, Card: 8) { Cast = 1, SheetCast = 9, Search = 7, Row = 5, RowRoom = new(6, 0, 6, 0), Opener = 4, OpenerRoom = new(2), OpensOver = true, Tabs = TabForm.Segment, Window = WindowForm.Lights },
            Light =
            [
                ("Page", 0xFFFFFF), ("Row", 0xF5F5F7), ("Panel", 0xECECEE), ("Soft", 0xE2E2E5), ("Track", 0xD9D9DD), ("Desk", 0xD2D2D7), ("Line", 0xDADADE), ("Edge", 0xCACACF), ("EdgeStrong", 0xC2C2C8), ("Text", 0x1D1D1F),
                ("Top", 0xE3E3E7), ("TopNew", 0xD5D5DA), ("TopDown", 0xC8C8CE), ("TabOn", 0xF6F6F8), ("Bar", 0xF6F6F8), ("Tools", 0xF3F3F6), ("Strap", 0xF8F8FA), ("Status", 0xF0F0F3), ("PanelHead", 0xF0F0F3), ("Rail", 0xF6F6F8), ("RailOver", 0xECECF0), ("Side", 0xF0F0F4), ("Form", 0xF0F0F3), ("FormPage", 0xF6F6F8),
                ("ToolOver", 0xE5E5EA), ("ToolDown", 0xD6D6DC), ("Button", 0xFFFFFF), ("ButtonOver", 0xF7F7F9), ("ButtonDown", 0xE3E3E7), ("ButtonEdge", 0xC6C6CC), ("ButtonEdgeOver", 0xB4B4BB),
                ("Head", 0xF5F5F7), ("Tab", 0xE2E2E5), ("PageStrip", 0xF6F6F8), ("TabTrack", 0xE4E4E9), ("PageTabOver", 0xD9D9DF), ("PageTabOn", 0xFFFFFF), ("PageTabOnEdge", 0xCACACF), ("MarkIdle", 0xDCDCE1),
                ("Popup", 0xF8F8FA), ("PopupEdge", 0xC2C2C8), ("ScrollGround", 0xF7F7F8), ("ScrollButton", 0xF7F7F8), ("Thumb", 0xB9B9BF), ("ThumbOver", 0x8E8E95)
            ],
            Dark =
            [
                ("Page", 0x1E1E20), ("Row", 0x242427), ("Panel", 0x2B2B2E), ("Soft", 0x38383C), ("Field", 0x2F2F33), ("Top", 0x323236), ("TopNew", 0x3E3E43), ("TopDown", 0x4B4B51), ("TabOn", 0x2A2A2D), ("Bar", 0x2A2A2D), ("Side", 0x28282B), ("Form", 0x2A2A2D), ("FormPage", 0x242427),
                ("ToolOver", 0x3C3C41), ("ToolDown", 0x4B4B51), ("RailOver", 0x38383C), ("Button", 0x55555B), ("ButtonOver", 0x606067), ("ButtonDown", 0x6E6E76), ("ButtonEdge", 0x66666D), ("PageStrip", 0x2A2A2D), ("TabTrack", 0x37373B), ("PageTabOver", 0x45454A),
                ("PageTabOn", 0x5E5E65), ("PageTabOnEdge", 0x6C6C74), ("MarkIdle", 0x46464B), ("Popup", 0x303034), ("PopupEdge", 0x55555B)
            ],
            Paint = g =>
            {
                g.Plain("Cast", Shade(g.IsDark ? 0.16 : 0.05));
                g.Plain("ToolOverEdge ToolDownEdge", Colors.Transparent);
                g.Down("ButtonEdge ButtonEdgeOver ChoiceEdge", (0, Lit(g["ButtonEdge"], g.IsDark ? 0.25 : 0.2)), (0.85, g["ButtonEdge"]), (1, Lit(g["ButtonEdge"], g.IsDark ? -0.2 : -0.15)));
                Bright(g, 0.14);
            }
        },
        new("crystal", "Crystal", "Sheets of glass that float over a soft light")
        {
            OwnAccent = Of(0x126CE8), HasOwnButtons = true, HasStrongMark = true, FillsTicks = true, FillsButtons = true,
            Form = new(12, 6, 12, 12, 8, Scroll: 12, Arrow: 0, ScrollRadius: 4, ScrollGap: 2, Tick: 15, Slider: 9, Menu: 6, Badge: 8, Card: 14)
            {
                Cast = 1.5, SheetCast = 12, Tool = 12, Search = 13, Row = 8, RowRoom = new(6, 1, 6, 1), Opener = 9, OpenerRoom = new(2), OpensOver = true, RaisesTools = true,
                Tabs = TabForm.Segment, Gap = 8, Panel = 14, PanelCast = 6, Window = WindowForm.Lights, FreesTabs = true
            },
            // Where the light shines through, these are the colours that one sees in the end.
            Light =
            [
                ("Page", 0xFFFFFF), ("Row", 0xF7F9FD), ("Panel", 0xEEF2F9), ("Soft", 0xE6EBF4), ("Track", 0xDCE3EE), ("Desk", 0xCDD6E4), ("GridLine", 0xEEF1F6), ("Line", 0xDDE3ED), ("Edge", 0xCBD4E1), ("EdgeStrong", 0xB7C2D3), ("EdgeOver", 0x8A99AD),
                ("Text", 0x171B22), ("TextSoft", 0x39414D), ("Dim", 0x545E6C), ("Faint", 0x5F6977), ("Off", 0x929CAA), ("Back", 0xE6EDF9), ("Sheet", 0xF4F7FC), ("Start", 0xE6EDF9), ("Card", 0xFAFBFE),
                ("Top", 0xE6EDF9), ("TopNew", 0xF1F5FB), ("TopDown", 0xFAFBFE), ("TabOn", 0xFCFDFF), ("Bar", 0xE6EDF9), ("MenuBar", 0xE6EDF9), ("Tools", 0xF4F7FC), ("Strap", 0xF4F7FC), ("Status", 0xE6EDF9), ("PanelHead", 0xF4F7FC), ("Rail", 0xF4F7FC), ("RailOver", 0xFFFFFF), ("Side", 0xF4F7FC), ("Form", 0xF0F4FB), ("FormPage", 0xF4F7FC),
                ("Tool", 0xFBFCFE), ("ToolOver", 0xFFFFFF), ("ToolDown", 0xD5E3F9), ("Button", 0xFCFDFF), ("ButtonOver", 0xFFFFFF), ("ButtonDown", 0xE2E8F2), ("ButtonOff", 0xF3F6FB), ("ButtonEdge", 0xC3CDDC), ("ButtonEdgeOver", 0xA9B6C9), ("Choice", 0xFCFDFF), ("ChoiceEdge", 0xC3CDDC),
                ("Head", 0xF7F9FD), ("HeadOver", 0xFFFFFF), ("HeadDown", 0xE6EBF4), ("Tab", 0xE6EBF4), ("PageStrip", 0xF4F7FC), ("TabTrack", 0xE5E9F0), ("PageTabOver", 0xF2F4F8), ("PageTabOn", 0xFFFFFF), ("PageTabOnEdge", 0xD5DCE7), ("MarkIdle", 0xE2E8F1),
                ("Popup", 0xFAFBFE), ("PopupEdge", 0xC9D2E0), ("ScrollGround", 0xF7F9FD), ("ScrollButton", 0xF7F9FD), ("Thumb", 0xBAC3D1), ("ThumbOver", 0x8D99AC), ("SplitterDot", 0x9AA6B8), ("Tip", 0xFAFBFE)
            ],
            Dark =
            [
                ("Page", 0x1B1D26), ("Row", 0x20232D), ("Panel", 0x272A36), ("Soft", 0x343847), ("Track", 0x3B4050), ("Field", 0x272A36), ("Desk", 0x101218), ("GridLine", 0x292C38), ("Line", 0x353A49), ("Edge", 0x474D5F), ("EdgeStrong", 0x5B6278), ("EdgeOver", 0x828BA4),
                ("Text", 0xE7EAF1), ("TextSoft", 0xCCD1DC), ("Dim", 0xA6ADBD), ("Faint", 0xA6ADBD), ("Off", 0x747C8E), ("Back", 0x1B1E29), ("Sheet", 0x2A2D39), ("Start", 0x1B1E29), ("Card", 0x2C2F3B),
                ("Top", 0x1B1E29), ("TopNew", 0x363A46), ("TopDown", 0x4B4F5B), ("TabOn", 0x494C58), ("Bar", 0x1B1E29), ("MenuBar", 0x1B1E29), ("Tools", 0x2A2D39), ("Strap", 0x2A2D39), ("Status", 0x1B1E29), ("PanelHead", 0x2A2D39), ("Rail", 0x2A2D39), ("RailOver", 0x3C3F4A), ("Side", 0x2A2D39), ("Form", 0x22252F), ("FormPage", 0x2A2D39),
                ("Tool", 0x3E414C), ("ToolOver", 0x535660), ("ToolDown", 0x646771), ("Button", 0x3D404A), ("ButtonOver", 0x4E515A), ("ButtonDown", 0x60626B), ("ButtonOff", 0x2B2E38), ("ButtonEdge", 0x4E515A), ("ButtonEdgeOver", 0x7B7E87), ("Choice", 0x3D404A), ("ChoiceEdge", 0x4E515A),
                ("Head", 0x232631), ("HeadOver", 0x343847), ("HeadDown", 0x40455A), ("Tab", 0x2A2D39), ("PageStrip", 0x2A2D39), ("TabTrack", 0x3B3E49), ("PageTabOver", 0x4A4D57), ("PageTabOn", 0x5E616B), ("PageTabOnEdge", 0x747780), ("MarkIdle", 0x3D404A),
                ("Popup", 0x2B2E3A), ("PopupEdge", 0x555B6E), ("ScrollGround", 0x20232D), ("ScrollButton", 0x20232D), ("Thumb", 0x5B606E), ("ThumbOver", 0x7E8494), ("SplitterDot", 0x747C8E), ("Tip", 0x2B2E3A)
            ],
            Paint = g =>
            {
                var (accent, isDark) = (g["Accent"], g.IsDark);
                Color White(double light, double dark) => Light(isDark ? dark : light);
                Color Thinly(double light, double dark) => isDark ? Light(dark) : Shade(light);
                // The light goes from one corner to the other, with a little of the chosen colour in it and of the one beside that.
                var night = Of(0x14161E);
                var (near, middle, far) = isDark ? (Mix(accent, night, 0.78), Of(0x1B1E29), Mix(Turned(accent, 50), night, 0.82)) : (Lit(accent, 0.74), Of(0xF0F4FB), Lit(Turned(accent, 50), 0.78));
                g.Slant("Back Start", (0, near), (0.45, middle), (1, far));
                g.Slant("Form", (0, Mix(near, middle, 0.5)), (0.5, middle), (1, Mix(far, middle, 0.5)));
                g.Plain("PanelBack Splitter Top TopLine Bar BarLine MenuBar Status StatusLine Side Rail PanelHead PageStrip Tools Strap FormPage ScrollGround ScrollGroundAcross ScrollButton ScrollButtonAcross", Colors.Transparent);
                g.Plain("Line PanelHeadLine PageStripLine ToolsLine RailLine SideLine SplitterLine", Thinly(0.075, 0.085));
                g.Plain("SplitterLineDot", Colors.Transparent);
                // The sheets: their upper edge catches the light.
                g.Plain("Sheet", White(0.6, 0.075));
                g.Slant("SheetEdge", (0, White(1, 0.36)), (0.5, White(0.55, 0.1)), (1, White(0.95, 0.24)));
                g.Plain("Card", White(0.72, 0.085));
                g.Slant("CardEdge", (0, White(1, 0.34)), (0.5, White(0.7, 0.12)), (1, White(1, 0.22)));
                g.Plain("RailOver", White(0.7, 0.09));
                g.Plain("Tool", White(0.66, 0.1));
                g.Down("ToolEdge", (0, White(1, 0.26)), (1, Thinly(0.09, 0.1)));
                g.Plain("ToolOver", White(1, 0.2));
                g.Plain("ToolOverEdge", isDark ? Light(0.34) : Thin(accent, 0.4));
                g.Plain("ToolDown", isDark ? Light(0.28) : Thin(accent, 0.18));
                g.Plain("ToolDownEdge", Thin(isDark ? Lit(accent, 0.4) : accent, 0.7));
                g.Down("ButtonEdge ChoiceEdge", (0, Thinly(0.13, 0.26)), (1, Thinly(0.24, 0.12)));
                g.Down("ButtonEdgeOver", (0, Thinly(0.24, 0.42)), (1, Thinly(0.36, 0.26)));
                g.Plain("TabTrack", Thinly(0.06, 0.08));
                g.Plain("PageTabOn", White(1, 0.18));
                g.Plain("PageTabOnEdge", Thinly(0.08, 0.28));
                g.Plain("PageTabOver", White(0.5, 0.08));
                g.Plain("TabOn", White(0.9, 0.2));
                g.Plain("TabOver", White(1, 0.28));
                g.Plain("TopTab", White(0.34, 0.06));
                g.Plain("TopTabOver", White(0.62, 0.14));
                g.Slant("TabOnEdge", (0, White(1, 0.46)), (0.5, White(0.8, 0.18)), (1, White(1, 0.3)));
                g.Plain("TabEdge", White(0.6, 0.12));
                g.Plain("TopOver TopNew WinButtonOver", White(0.55, 0.12));
                g.Plain("TopDown WinButtonDown", White(0.85, 0.22));
                g.Plain("Thumb ThumbAcross", Thinly(0.26, 0.27));
                g.Plain("ThumbOver ThumbOverAcross", Thinly(0.44, 0.44));
                g.Plain("Cast", Shade(isDark ? 0.15 : 0.035));
                g.Plain("Glow", White(0.95, 0.1));
                g.Plain("Ring", Thin(accent, 0.35));
                Bright(g, 0.14);
            }
        },
        // Those that remember older programs, each in its own place in the next file.
        Droplet, Ridge, Classic, Harbour, Lagoon, Glass
    ];

    /// <summary>The parts that are filled with the accent, brighter at the top. Where text stands they are no brighter than the accent itself.</summary>
    private static void Bright(Grounds g, double by)
    {
        var (accent, line, mark) = (g["Accent"], g["AccentLine"], g["Mark"]);
        // Away from the colour of the text.
        var low = g["OnAccent"] == Colors.White ? -by * 0.6 : by * 0.3;
        g.Down("ButtonMain Opener", (0, Lit(accent, by)), (0.28, accent), (1, Lit(accent, low)));
        g.Down("ButtonMainOver OpenerOver", (0, accent), (0.28, Lit(accent, low * 0.6)), (1, Lit(accent, low * 1.5)));
        g.Down("ButtonMainRest ButtonMainEdge", (0, line), (1, Lit(line, -0.2)));
        g.Down("Mark MenuOver", (0, Lit(mark, by * 0.5)), (0.28, mark), (1, Lit(mark, low * 0.5)));
    }
}
