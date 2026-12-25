using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace WorkBench.Extended
{
    /// <summary>
    /// The names of all colours that WorkBench, Scripts and the panel for ETS draw with, light and dark. Markup asks for
    /// them as {DynamicResource Theme.Name}, code with the constants. So they can change while a window is open.
    /// </summary>
    internal static class Palette
    {
        public const string Prefix = "Theme.";

        // What things stand on.
        public const string Page = Prefix + "Page", Row = Prefix + "Row", Panel = Prefix + "Panel", Soft = Prefix + "Soft", Track = Prefix + "Track", Field = Prefix + "Field", Desk = Prefix + "Desk", None = Prefix + "None";
        // Lines and frames, from the faintest to the strongest.
        public const string GridLine = Prefix + "GridLine", Line = Prefix + "Line", Edge = Prefix + "Edge", EdgeStrong = Prefix + "EdgeStrong", EdgeOver = Prefix + "EdgeOver";
        // Text, from the strongest to the faintest.
        public const string Text = Prefix + "Text", TextSoft = Prefix + "TextSoft", Dim = Prefix + "Dim", Faint = Prefix + "Faint", Off = Prefix + "Off";
        // The accent, and the tints of it.
        public const string Accent = Prefix + "Accent", AccentLine = Prefix + "AccentLine", AccentOver = Prefix + "AccentOver", AccentDown = Prefix + "AccentDown", AccentText = Prefix + "AccentText", AccentDeep = Prefix + "AccentDeep",
            AccentEdge = Prefix + "AccentEdge", OnAccent = Prefix + "OnAccent", Strip = Prefix + "Strip", Hover = Prefix + "Hover", Chosen = Prefix + "Chosen", ChosenIdle = Prefix + "ChosenIdle";
        // The bar at the top of the window.
        public const string Top = Prefix + "Top", TopNew = Prefix + "TopNew", TopDown = Prefix + "TopDown", OnTop = Prefix + "OnTop", OnTopSoft = Prefix + "OnTopSoft", TopTab = Prefix + "TopTab";
        // What went well, and what did not.
        public const string Error = Prefix + "Error", ErrorBack = Prefix + "ErrorBack", Good = Prefix + "Good", GoodBack = Prefix + "GoodBack", GoodEdge = Prefix + "GoodEdge", Warning = Prefix + "Warning",
            Note = Prefix + "Note", NoteEdge = Prefix + "NoteEdge", NoteText = Prefix + "NoteText", Own = Prefix + "Own", DotOff = Prefix + "DotOff", DotGood = Prefix + "DotGood", DotBad = Prefix + "DotBad";
        // The icons, and where a thing that is dragged would go.
        public const string IconInk = Prefix + "IconInk", IconAccent = Prefix + "IconAccent", IconBlue = Prefix + "IconBlue", IconSoft = Prefix + "IconSoft", Drop = Prefix + "Drop", DropBack = Prefix + "DropBack";
        // The elements of WPF, where the program draws them itself.
        public const string Button = Prefix + "Button", ButtonOver = Prefix + "ButtonOver", ButtonDown = Prefix + "ButtonDown", ButtonOff = Prefix + "ButtonOff", ButtonEdge = Prefix + "ButtonEdge", ButtonEdgeOver = Prefix + "ButtonEdgeOver",
            Popup = Prefix + "Popup", PopupEdge = Prefix + "PopupEdge", MenuOver = Prefix + "MenuOver", OnMenuOver = Prefix + "OnMenuOver", Head = Prefix + "Head", Tab = Prefix + "Tab", Focus = Prefix + "Focus";

        // The parts of the window. In the plain themes each of them has the colour of something above.
        public const string Bar = Prefix + "Bar", Tools = Prefix + "Tools", Strap = Prefix + "Strap", PanelHead = Prefix + "PanelHead", PanelHeadLine = Prefix + "PanelHeadLine", OnPanelHead = Prefix + "OnPanelHead", Side = Prefix + "Side", SideLine = Prefix + "SideLine", Form = Prefix + "Form", FormPage = Prefix + "FormPage", ListEdge = Prefix + "ListEdge", Back = Prefix + "Back", PanelBack = Prefix + "PanelBack", Sheet = Prefix + "Sheet",
            TabOn = Prefix + "TabOn", TabOver = Prefix + "TabOver", TopTabOver = Prefix + "TopTabOver", TabEdge = Prefix + "TabEdge", TabOnEdge = Prefix + "TabOnEdge", TopOver = Prefix + "TopOver", ToolOver = Prefix + "ToolOver", ToolDown = Prefix + "ToolDown", Mark = Prefix + "Mark", OnMark = Prefix + "OnMark", MarkIdle = Prefix + "MarkIdle",
            Chip = Prefix + "Chip", ChipEdge = Prefix + "ChipEdge", OnChip = Prefix + "OnChip";

        /// <summary>
        /// What a name has as long as the theme says nothing about it: the colour of another one. A theme with heads, tabs or buttons of
        /// its own gives them colours or whole ways of colours, and all windows have them then.
        /// </summary>
        private static readonly (string Name, string From)[] Follows =
        {
            // What is behind all of a window, what is between its panels, and the ground and the edge of a panel that lies there as a sheet.
            ("Back", "Page"), ("PanelBack", "Page"), ("Sheet", "Page"), ("SheetEdge", "None"),
            // The page with the projects, and the cards on it.
            ("Start", "Panel"), ("Card", "Page"), ("CardEdge", "Line"),
            // The windows that ask something, a page of fields within a window, the menu bar, the toolbar of the window, the ones within a panel, and the rows of fields below them.
            ("Form", "Page"), ("FormPage", "Form"), ("MenuBar", "Panel"), ("Bar", "Page"), ("BarLine", "Line"), ("Tools", "Panel"), ("ToolsLine", "Line"), ("Strap", "Row"), ("Status", "Soft"), ("StatusLine", "Line"),
            // The head of a panel, the heads of the parts of the sidebar, the trees beside a page, every second row of a table, and what is between two panels.
            ("PanelHead", "Panel"), ("PanelHeadLine", "Line"), ("OnPanelHead", "Text"), ("Rail", "Panel"), ("RailOver", "Hover"), ("RailLine", "Line"), ("OnRail", "Text"), ("Side", "Row"), ("SideLine", "Line"), ("RowOdd", "Row"),
            ("Splitter", "Line"), ("SplitterDot", "None"), ("SplitterLine", "None"), ("SplitterLineDot", "SplitterDot"), ("ListEdge", "EdgeStrong"), ("FieldEdge", "EdgeStrong"),
            // The buttons of a toolbar.
            ("Tool", "None"), ("ToolEdge", "None"), ("ToolOver", "Hover"), ("ToolOverEdge", "AccentEdge"), ("ToolDown", "Chosen"), ("ToolDownEdge", "AccentEdge"),
            // The button that Enter presses, and the one with an arrow at the end of a box to choose from.
            ("ButtonMain", "Button"), ("ButtonMainOver", "ButtonOver"), ("ButtonMainDown", "ButtonDown"), ("ButtonMainRest", "ButtonEdge"), ("ButtonMainEdge", "AccentLine"), ("OnButtonMain", "Text"),
            // The edge of a button that is off, and a ring inside of the edge: under the mouse, and in the button that Enter presses.
            ("ButtonOffEdge", "ButtonEdge"), ("ButtonInnerOver", "None"), ("ButtonInnerMain", "None"),
            ("Choice", "Field"), ("ChoiceOver", "ButtonOver"), ("ChoiceDown", "ButtonDown"), ("ChoiceEdge", "EdgeStrong"), ("Opener", "None"), ("OpenerOver", "Opener"), ("OpenerEdge", "None"), ("OpenerInk", "Dim"),
            // The arrow of such a box that one can also type in, for a theme where only that end is a button.
            ("EntryOpener", "Opener"), ("EntryOpenerOver", "OpenerOver"), ("EntryOpenerEdge", "OpenerEdge"),
            // The headings of columns.
            ("HeadOver", "ButtonOver"), ("HeadDown", "ButtonDown"), ("HeadLine", "Line"),
            // The tabs of pages: the strip that they stand on, the track around them, and a line of colour at their top.
            ("PageStrip", "Page"), ("PageStripLine", "Line"), ("TabTrack", "None"), ("TabTrackEdge", "None"), ("PageTab", "None"), ("PageTabEdge", "None"), ("PageTabOver", "Hover"), ("PageTabOn", "Page"), ("PageTabOnEdge", "AccentOver"),
            ("OnPageTab", "TextSoft"), ("OnPageTabOn", "Text"), ("TabCap", "None"),
            // The tabs and the buttons in the bar at the top.
            ("TabOn", "Page"), ("TabOver", "Hover"), ("TopTabOver", "TopDown"), ("TabEdge", "None"), ("TabOnEdge", "None"), ("TopOver", "TopNew"), ("TopLine", "Top"),
            ("WinButton", "None"), ("WinButtonOver", "TopOver"), ("WinButtonDown", "TopDown"), ("WinButtonEdge", "None"), ("OnWinButton", "OnTop"),
            ("WinClose", "WinButton"), ("WinCloseOver", "WinButtonOver"), ("WinCloseDown", "WinButtonDown"), ("WinCloseEdge", "WinButtonEdge"), ("OnWinClose", "OnWinButton"), ("OnWinCloseOver", "OnWinClose"),
            // A row that is chosen, where the keyboard is and where it is not, and the chips in the rows.
            ("Mark", "Chosen"), ("OnMark", "Text"), ("MarkIdle", "ChosenIdle"), ("MarkEdge", "None"), ("Chip", "Page"), ("ChipEdge", "Edge"), ("OnChip", "Text"),
            // Small letters on a ground of their own. They stay as they are in a chosen row.
            ("OnSoft", "Faint"), ("OnGoodBack", "Good"),
            // Small parts of the elements. What lies goes from left to right, and has the same colours the other way round.
            ("TickOff", "Field"), ("Tip", "Popup"), ("Fill", "AccentLine"), ("SliderFill", "None"), ("ThumbEdge", "None"), ("ScrollButtonEdge", "None"), ("ScrollLine", "None"), ("ThumbAcross", "Thumb"), ("ThumbOverAcross", "ThumbOver"), ("ScrollGroundAcross", "ScrollGround"), ("ScrollButtonAcross", "ScrollButton"),
            // The arrows of a scroll bar, their buttons under the mouse, and the small lines on the part that is dragged, each with its shadow.
            ("ScrollInk", "Dim"), ("ScrollInkOver", "Text"), ("ScrollButtonOver", "ScrollButton"), ("ThumbGrip", "None"), ("ThumbGripShade", "None"),
            // A box around things that belong together with its title, and the line that a slider goes along.
            ("Group", "None"), ("GroupEdge", "Edge"), ("OnGroup", "Text"), ("SliderTrack", "Track"), ("SliderEdge", "Edge"),
            // A bar that shows how far something is: its ground, the end of the part that is done, what cuts that part into pieces, and the stripes over it while nobody knows how far.
            ("Gauge", "Track"), ("GaugeEdge", "Edge"), ("FillEnd", "None"), ("FillCuts", "None"), ("Stripe", "None"),
            // The lens in a box for a search, where it does not have the colours of all icons.
            ("Lens", "None"),
            // Light and shadow, and the line around the button that Enter presses. The plain themes have none.
            ("Rim", "None"), ("Glow", "None"), ("Dip", "None"), ("Cast", "None"), ("FloatCast", "Cast"), ("ToolCast", "Cast"), ("Ring", "None"), ("BevelDark", "None"),
        };

        /// <summary>Gives a colour to each name that has none yet.</summary>
        public static void Follow(Dictionary<string, Color> all)
        {
            foreach (var (name, from) in Follows)
                if (!all.ContainsKey(name)) all[name] = all[from];
        }

        private static readonly (string Name, uint Light, uint Dark)[] Colours =
        {
            ("Page", 0xFFFFFF, 0x1E1F22), ("Row", 0xFAFAFA, 0x222327), ("Panel", 0xF6F6F6, 0x26282C), ("Soft", 0xF1F1F1, 0x34373D), ("Track", 0xE7E7E7, 0x3A3D43), ("Field", 0xFFFFFF, 0x2D2F34), ("Desk", 0xDCDCDC, 0x141517),
            ("GridLine", 0xF0F0F0, 0x2C2E33), ("Line", 0xE2E2E2, 0x3A3D43), ("Edge", 0xD0D0D0, 0x4A4E56), ("EdgeStrong", 0xB4B4B4, 0x5F646E), ("EdgeOver", 0x8C8C8C, 0x868C97),
            ("Text", 0x242424, 0xDADCE0), ("TextSoft", 0x454545, 0xC2C5CB), ("Dim", 0x626262, 0x9A9FA8), ("Faint", 0x7A7A7A, 0x9A9FA8), ("Off", 0x8A8A8A, 0x6F747D),
            ("Accent", 0xC94D08, 0xC94D08), ("AccentLine", 0xC94D08, 0xF0803C), ("AccentOver", 0xEA691A, 0xE0651C), ("AccentDown", 0xA33D00, 0xF6A06C), ("AccentText", 0xA53B00, 0xF29A5C), ("AccentDeep", 0x7A2C00, 0xF6B58A),
            ("AccentEdge", 0xF2C09C, 0x7A4A2C), ("OnAccent", 0xFFFFFF, 0xFFFFFF), ("Strip", 0xFFF6EE, 0x33291F), ("Hover", 0xFFF1E5, 0x34373D), ("Chosen", 0xFFE3CC, 0x4A3528), ("ChosenIdle", 0xF3E6DC, 0x3B332D),
            ("Top", 0xC94D08, 0x17181A), ("TopNew", 0xB64406, 0x26282C), ("TopDown", 0x9A3600, 0x34373D), ("OnTop", 0xFFFFFF, 0xDADCE0), ("OnTopSoft", 0xFFE2D0, 0x9A9FA8),
            ("Error", 0xB22222, 0xF28B82), ("ErrorBack", 0xFDECEA, 0x3F2422), ("Good", 0x167A3A, 0x6CC780), ("GoodBack", 0xE1F5E7, 0x22382A), ("GoodEdge", 0x7CC690, 0x3F7A50), ("Warning", 0x9A6700, 0xE3B341),
            ("Note", 0xFFF6E5, 0x3A3220), ("NoteEdge", 0xE8C98A, 0x6B5A33), ("NoteText", 0x6B3A12, 0xE8C79B), ("Own", 0x0000CD, 0x82AAFF),
            ("DotOff", 0x98ACB7, 0x6F747D), ("DotGood", 0x10806D, 0x4FB99F), ("DotBad", 0xCD4B31, 0xE5534B),
            ("IconInk", 0x394654, 0xB9C0CA), ("IconAccent", 0xCB4E04, 0xF0803C), ("IconBlue", 0x2466AB, 0x7DB2F0), ("IconSoft", 0x707070, 0x9A9FA8), ("Drop", 0x0E5EAC, 0x7DB2F0),
            // The elements of WPF, where the program draws them itself.
            ("Button", 0xEDEDED, 0x34373D), ("ButtonOver", 0xFFF1E5, 0x40444B), ("ButtonDown", 0xFFE3CC, 0x4A4F57), ("ButtonOff", 0xF1F1F1, 0x2A2C31), ("ButtonEdge", 0xB4B4B4, 0x5F646E), ("ButtonEdgeOver", 0xC94D08, 0x868C97),
            ("Popup", 0xFFFFFF, 0x2A2C31), ("PopupEdge", 0xD0D0D0, 0x4A4E56), ("MenuOver", 0xFFF1E5, 0x3F434B), ("OnMenuOver", 0x242424, 0xFFFFFF), ("Head", 0xFAFAFA, 0x26282C), ("Tab", 0xF1F1F1, 0x26282C), ("Focus", 0x242424, 0xDADCE0),
            ("TickInk", 0x242424, 0xFFFFFF), ("TickGround", 0xFFFFFF, 0xC94D08), ("TickEdge", 0x8C8C8C, 0xF0803C), ("ScrollGround", 0xF1F1F1, 0x222327), ("ScrollButton", 0xF1F1F1, 0x222327), ("Thumb", 0xC4C4C4, 0x4F545D), ("ThumbOver", 0x9A9A9A, 0x6B717B),
            ("BevelLight", 0xFFFFFF, 0x4A4E56), ("BevelShade", 0x8C8C8C, 0x101113), ("BevelFloor", 0xFFFFFF, 0x4A4E56),
            // The changes that a script would make, and the lines where it stands.
            ("Added", 0x1E7B34, 0x6CC780), ("Changed", 0x1F5FA8, 0x7DB2F0), ("Removed", 0xB3261E, 0xF28B82), ("Linked", 0x7A3E9D, 0xC79BE6), ("Dot", 0xD0342C, 0xE5534B),
            ("Here", 0xFFF0B3, 0x4B431F), ("Beside", 0x9A7440, 0xA9966B), ("Arrow", 0xFFC533, 0xFFD45C), ("ArrowEdge", 0x6E5200, 0x2A2100),
            // Code.
            ("Code", 0x24292F, 0xD6D9DE), ("Number", 0x9AA0A6, 0x5F656E), ("CodeRow", 0xFFF8F2, 0x26282D), ("Selection", 0xFFD9BC, 0x51402F),
            ("Keyword", 0x8B2FA8, 0xC792EA), ("String", 0x1E7B34, 0x9CCB85), ("Comment", 0x7A828B, 0x7C848F), ("Digits", 0x0B65C2, 0x7FB4F0), ("Ours", 0xB84405, 0xF29A5C), ("Call", 0x1F5FA8, 0x82AAFF),
        };

        /// <summary>All names with their colours, for a program that has no themes.</summary>
        public static Dictionary<string, Color> Of(bool isDark)
        {
            var all = Base(isDark);
            Follow(all);
            return all;
        }

        /// <summary>The colours alone that a theme starts from.</summary>
        public static Dictionary<string, Color> Base(bool isDark)
        {
            var all = new Dictionary<string, Color>();
            foreach (var (name, light, dark) in Colours)
            {
                var c = isDark ? dark : light;
                all[name] = Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
            }
            // What lies over something else and lets it through.
            all["DropBack"] = Color.FromArgb(56, 31, 134, 235);
            all["None"] = Colors.Transparent;
            all["TopTab"] = Color.FromArgb(0x24, 0, 0, 0);
            return all;
        }

        /// <summary>Puts the colours into a dictionary under their names: the brush as Theme.Name, the colour alone as Theme.Name.Color.</summary>
        public static void Put(ResourceDictionary to, Dictionary<string, Color> colours)
        {
            foreach (var one in colours)
            {
                var brush = new SolidColorBrush(one.Value);
                brush.Freeze();
                to[Prefix + one.Key] = brush;
                to[Prefix + one.Key + ".Color"] = one.Value;
            }
        }
    }
}
