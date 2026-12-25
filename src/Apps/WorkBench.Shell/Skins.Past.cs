using System.Windows.Media;
using static SixSeven.Host.Grounds;

namespace SixSeven.Host;

// The themes that remember older programs. What was light only in its time has a dark side here that is made in the same way.
internal sealed partial record Skin
{
    /// <summary>The blue parts are dyed, and the greys stay grey whatever the accent is.</summary>
    private static Skin Droplet => new("droplet", "Droplet", "Grey bars, white lists and softly shining buttons from the time around 2013")
    {
        OwnAccent = DropletBlue, HasOwnButtons = true, HasStrongMark = true,
        Form = new(4, 3, 5, 5, 0, Scroll: 14, Arrow: 0, ScrollRadius: 4, ScrollGap: 3, Tick: 14, Slider: 8, Menu: 4, Badge: 8, Card: 6)
        {
            Cast = 1, ThinCast = 1, SheetCast = 9, Tool = 4, Search = 12, Row = 12, RowRoom = new(1, 0, 3, 0), OpenerSize = 18, RaisesTools = true, MenuSide = 0, Knob = (16, 16),
            Arrows = "M 0,4 L 2.5,0 L 5,4 Z M 0,7 L 2.5,11 L 5,7 Z", EntryArrow = "M 0,0 L 3.5,5 L 7,0 Z", PartsEntry = true, HasStepper = true, LensRoom = new(6, 0, -3, 0),
            Mark = ("M 0,6.4 L 3.5,10.6 L 10.3,0", 2.4, new(1.7, -3.3, -2.4, 2.3)), RaisesTicks = true, RadioSize = 15,
            Tabs = TabForm.Segment, HasTrackEdge = true, JoinsTabs = true, CentresTabs = true, SinksBoxes = true, HasStripes = true,
            Fold = FoldForm.Triangle, Splitter = 1, Window = WindowForm.Lights, HasGel = true
        },
        Light =
        [
            ("Page", 0xFFFFFF), ("Row", 0xF9F9F9), ("Panel", 0xF1F1F1), ("Soft", 0xEAEAEA), ("Track", 0xD8D8D9), ("Desk", 0xB8B8B9), ("GridLine", 0xF1F1F1), ("Line", 0xCFCFD0), ("Edge", 0xC2C2C3), ("EdgeStrong", 0xB4B5B5), ("EdgeOver", 0x909090),
            ("Text", 0x1A1A1A), ("TextSoft", 0x343434), ("Dim", 0x505050), ("Faint", 0x5A5A5A), ("Off", 0x949494), ("Back", 0xE8E8E8), ("PanelBack", 0xE4E4E4), ("Start", 0xE6E6E6), ("CardEdge", 0xBFBFC0), ("ListEdge", 0xBDBDBE), ("FieldEdge", 0xB4B4B4),
            ("Top", 0xDCDCDC), ("TopNew", 0xC9C9C9), ("TopDown", 0xB6B6B6), ("TopLine", 0x969696), ("TabOn", 0xD6D6D6), ("TabOver", 0xDEDEDE), ("TabOnEdge", 0x969696), ("TabEdge", 0x969696), ("TopTabOver", 0xBFBFBF),
            ("Bar", 0xC0C0C0), ("BarLine", 0x6C6C6C), ("MenuBar", 0xE4E4E4), ("Tools", 0xD5D5D5), ("ToolsLine", 0xA3A3A3), ("Strap", 0xEBEBEB), ("Status", 0xD9DDE3), ("StatusLine", 0xA9ACB2),
            ("PanelHead", 0xE4E4E4), ("PanelHeadLine", 0xA9A9A9), ("Rail", 0xD9D9D9), ("RailOver", 0xE6E6E6), ("RailLine", 0xA3A3A3), ("Side", 0xD9DDE5), ("SideLine", 0xAEB2B9), ("Form", 0xEDEDED), ("FormPage", 0xEDEDED), ("RowOdd", 0xF3F6FA), ("Splitter", 0x9C9C9C),
            ("Tool", 0xEDEDED), ("ToolEdge", 0x8F8F8F), ("ToolOver", 0xF9F9F9), ("ToolOverEdge", 0x787878), ("ToolDown", 0xA6A6A6), ("ToolDownEdge", 0x747474), ("Button", 0xF3F3F3), ("ButtonOver", 0xFAFAFA), ("ButtonDown", 0xB0D9FB), ("ButtonOff", 0xF1F1F1), ("ButtonEdge", 0xA6A6A6), ("ButtonEdgeOver", 0x868686),
            ("OnButtonMain", 0x0A0A0A), ("Choice", 0xF3F3F3), ("ChoiceDown", 0xDCDCDC), ("ChoiceEdge", 0xA6A6A6), ("OpenerInk", 0x4A4A4A), ("EntryOpener", 0xF3F3F3), ("EntryOpenerOver", 0xFAFAFA), ("EntryOpenerEdge", 0x9E9E9E), ("Head", 0xF6F6F6), ("HeadOver", 0xFDFDFD), ("HeadDown", 0xDADADB), ("HeadLine", 0xCACACB), ("Tab", 0xE6E6E6),
            ("PageStrip", 0xD5D5D5), ("PageStripLine", 0xA3A3A3), ("TabTrack", 0xF3F3F3), ("TabTrackEdge", 0x9C9C9C), ("PageTabOver", 0xFAFAFA), ("PageTabOn", 0x727272), ("PageTabOnEdge", 0x5D5D5D), ("OnPageTab", 0x1A1A1A), ("OnPageTabOn", 0xFFFFFF), ("MarkIdle", 0xD4D5D7),
            ("Group", 0xE5E5E5), ("GroupEdge", 0xC6C6C6), ("Popup", 0xECEFF3), ("PopupEdge", 0xB4B5B5), ("ScrollGround", 0xFAFAFA), ("ScrollButton", 0xFAFAFA), ("Thumb", 0xBCBCBD), ("ThumbOver", 0x88888A), ("SliderTrack", 0xC8C8C8), ("SliderEdge", 0x9A9A9A), ("Gauge", 0xD8D8D8), ("GaugeEdge", 0xA8A8A8), ("FillEnd", 0xA6B0BA), ("Tip", 0xFFFFE1),
            ("IconInk", 0x43464C), ("IconAccent", 0x3E5F8A), ("IconBlue", 0x3F6FA6), ("IconSoft", 0x5C5C5E), ("Lens", 0x7A7A7A)
        ],
        Dark =
        [
            ("Page", 0x1E1E1F), ("Row", 0x232324), ("Panel", 0x303031), ("Soft", 0x3B3B3C), ("Track", 0x48484A), ("Field", 0x232324), ("Desk", 0x121212), ("GridLine", 0x2A2A2B), ("Line", 0x3F3F41), ("Edge", 0x4C4C4E), ("EdgeStrong", 0x5C5C5E), ("EdgeOver", 0x868688),
            ("Text", 0xECECED), ("TextSoft", 0xD2D2D3), ("Dim", 0xB4B4B6), ("Faint", 0xACACAE), ("Off", 0x78787A), ("Back", 0x2A2A2B), ("PanelBack", 0x2C2C2D), ("Start", 0x28282A), ("Card", 0x323234), ("CardEdge", 0x161617), ("ListEdge", 0x141415), ("FieldEdge", 0x141415),
            ("Top", 0x3C3C3E), ("TopNew", 0x4A4A4C), ("TopDown", 0x58585A), ("TopLine", 0x0F0F10), ("TabOn", 0x474749), ("TabOver", 0x4E4E50), ("TabOnEdge", 0x0F0F10), ("TabEdge", 0x0F0F10), ("TopTabOver", 0x3C3C3E),
            ("Bar", 0x363638), ("BarLine", 0x0D0D0E), ("MenuBar", 0x303031), ("Tools", 0x343436), ("ToolsLine", 0x141415), ("Strap", 0x2C2C2D), ("Status", 0x2E3135), ("StatusLine", 0x121315),
            ("PanelHead", 0x3C3C3E), ("PanelHeadLine", 0x141415), ("Rail", 0x363638), ("RailOver", 0x434345), ("RailLine", 0x141415), ("Side", 0x292C31), ("SideLine", 0x121315), ("Form", 0x303031), ("FormPage", 0x303031), ("RowOdd", 0x24262A), ("Splitter", 0x0F0F10),
            ("Tool", 0x4A4A4C), ("ToolEdge", 0x131314), ("ToolOver", 0x575759), ("ToolOverEdge", 0x0A0A0B), ("ToolDown", 0x232324), ("ToolDownEdge", 0x0A0A0B), ("Button", 0x545456), ("ButtonOver", 0x5E5E60), ("ButtonDown", 0x285AA6), ("ButtonOff", 0x39393A), ("ButtonEdge", 0x121213), ("ButtonEdgeOver", 0x080809),
            ("OnButtonMain", 0xFFFFFF), ("Choice", 0x545456), ("ChoiceDown", 0x3C3C3E), ("ChoiceEdge", 0x121213), ("OpenerInk", 0xD8D8DA), ("EntryOpener", 0x545456), ("EntryOpenerOver", 0x5E5E60), ("EntryOpenerEdge", 0x121213), ("Head", 0x363638), ("HeadOver", 0x424244), ("HeadDown", 0x29292A), ("HeadLine", 0x18181A), ("Tab", 0x303031),
            ("PageStrip", 0x343436), ("PageStripLine", 0x141415), ("TabTrack", 0x4A4A4C), ("TabTrackEdge", 0x121213), ("PageTabOver", 0x5A5A5C), ("PageTabOn", 0x1F1F20), ("PageTabOnEdge", 0x0A0A0B), ("OnPageTab", 0xECECED), ("OnPageTabOn", 0xFFFFFF), ("MarkIdle", 0x46474A),
            ("Group", 0x2A2A2B), ("GroupEdge", 0x191919), ("Popup", 0x35373B), ("PopupEdge", 0x101112), ("ScrollGround", 0x222223), ("ScrollButton", 0x222223), ("Thumb", 0x6B6B6E), ("ThumbOver", 0x8E8E91), ("SliderTrack", 0x1E1E1F), ("SliderEdge", 0x0F0F10), ("Gauge", 0x1E1E1F), ("GaugeEdge", 0x0F0F10), ("FillEnd", 0x16202C), ("Tip", 0x46432E),
            ("IconInk", 0xC3C7CE), ("IconAccent", 0x8FB3E6), ("IconBlue", 0x8AB4EA), ("IconSoft", 0xA6A6AA), ("Lens", 0x9A9A9E)
        ],
        Paint = g =>
        {
            var accent = g["Accent"];
            Color Dye(Color c) => Dyed(c, DropletBlue, accent);
            g.Plain("Ring", Thin(accent, 0.4));
            var (mark, low) = (g["Mark"], g["OnAccent"] == Colors.White ? -0.08 : 0.08);
            g.Down("MenuOver", (0, Lit(accent, 0.2)), (0.26, accent), (1, Lit(accent, low)));
            g.Down("Mark", (0, Lit(mark, -0.16)), (0.05, Lit(mark, 0.1)), (0.22, mark), (0.78, mark), (0.95, Lit(mark, 0.06)), (1, Lit(mark, -0.14)));
            // The list itself is seen under its scroll bar.
            g.Plain("ScrollGround ScrollGroundAcross ScrollButton ScrollButtonAcross", Shade(0));
            if (g.IsDark)
            {
                // The same light on dark stuff: each thing shines at its top, and its edges are darker than all around it.
                const string grey = "747476@0 69696B@.24 5C5C5E@.49 525254@.5 545456@.8 58585A@.9 606062@1", deep = "6F9BD8@0 3B6CB8@.05 3163B0@.25 285AA6@.49 1D4D98@.5 2355A0@.6 2E62AE@.77 3D74BE@.87 5088CC@1";
                const string main = "7FA4D8@0 4F7EC6@.06 3F71BC@.22 3366B2@.49 2558A6@.5 2A60AE@.6 366FBA@.77 4C86C8@.92 6098D0@1";
                g.Down("Button Choice EntryOpener TabTrack TickOff Stripe", grey);
                g.Down("ButtonOver ChoiceOver EntryOpenerOver", "7A7A7C@0 6A6A6C@.3 636365@.49 595A5C@.5 5B5B5D@.9 656567@1");
                g.Down("ChoiceDown", "2E2E30@0 363638@.24 3A3A3C@.49 353537@.5 3E3E40@1");
                g.Down("ButtonEdge ChoiceEdge", "1C1C1D@0 141415@.15 121213@.85 0A0A0B@1");
                g.Down("ButtonMain", main, Dye);
                g.Down("ButtonMainOver", main, c => Lit(Dye(c), 0.05));
                g.Down("ButtonMainDown", main, c => Lit(Dye(c), -0.14));
                g.Down("ButtonMainRest ButtonMainEdge TickEdge", "101B2E 0A1322", Dye);
                g.Down("ButtonDown TickGround", deep, Dye);
                g.Plain("TickInk", Colors.White);
                g.Down("Top", "565658@0 565658@.03 474749@.03 303032@1");
                g.Down("TabOn", "525254 3E3E40");
                g.Down("Bar", "3E3E40 2F2F31");
                g.Down("TopTab", "29292B@0 313133@.12 2C2C2E@1");
                g.Down("TopTabOver", "343436@0 3E3E40@.12 383839@1");
                g.Down("TabOver", "5A5A5C 48484A");
                g.Down("PanelHead", "454547 363638");
                g.Down("Tools PageStrip", "3A3A3C 2E2E30");
                g.Down("Rail", "3F3F41 303032");
                g.Down("RailOver", "4C4C4E 3B3B3D");
                g.Down("Side", "2C3036 262A2F");
                g.Down("Status", "34373C 292C30");
                g.Down("Tool", "5C5C5E@0 545456@.15 4A4A4C@.5 424244@1");
                g.Down("ToolOver", "6A6A6C@0 626264@.15 575759@.5 4E4E50@1");
                g.Down("ToolDown", "1A1A1B@0 232324@.15 2A2A2B@1");
                g.Down("ToolEdge TabTrackEdge PageTabEdge", "1A1A1B@0 131314@.2 131314@.8 0B0B0C@1");
                g.Down("PageTabOn", "0E0E0F@0 161617@.06 1B1B1C@.14 1F1F20@.28 222223@.5 252526@.72 2A2A2B@.88 333334@1");
                g.Down("FieldEdge", "0B0B0C@0 141415@.12 141415@.88 2A2A2B@1");
                g.Dip("Group", 4.5, "1C1C1D@0 1E1E1F@.33 232324@.55 272728@.78 2A2A2B@1");
                g.Down("GroupEdge", "0F0F10@0 1A1A1B@.05 1E1E1F@.5 303032@1");
                g.Down("Head", "3E3E40 313133");
                g.Down("HeadOver", "4A4A4C 3E3E40");
                g.Down("Popup", "3A3C40 303236");
                g.Down("SliderTrack", "141415@0 1E1E1F@.5 232324@1");
                g.Down("SliderEdge", "0A0A0B 303032");
                g.Down("Gauge", "161617@0 1E1E1F@.5 252526@1");
                g.Down("GaugeEdge", "0A0A0B@0 121213@.2 121213@.8 2A2A2B@1");
                g.Down("Fill", "6E9CC8@0 4D86BE@.16 3F7CB8@.4 3579B4@.49 1C70B0@.5 2A7BB8@.62 4489BE@.75 5E9AC8@.88 76A8CC@1", Dye);
                g.Down("Chip", "4C4C4E 3E3E40");
                g.Plain("Cast", Shade(0.2));
                g.Plain("FloatCast", Shade(0.1));
                g.Plain("ToolCast", Light(0.09));
                g.Dip("Dip", 3.4, Shade(0.45));
                g.Plain("Ring", Thin(Lit(accent, 0.25), 0.5));
                return;
            }
            // Something round and smooth stands in a bright room: the light falls into its upper half, the lower one is darker and gets the light back from below.
            const string white = "FFFFFF@0 FFFFFF@.24 F3F3F3@.49 ECECEC@.5 EDEDED@.8 EEEEEE@.9 F3F3F3@1", bright = "FFFFFF@0 FFFFFF@.3 FBFBFB@.49 F6F6F6@.5 F7F7F7@.9 FBFBFB@1";
            const string blue = "D0DFF1@0 A1BEEA@.06 87B1E9@.22 69A2EA@.49 4592E9@.5 519AEC@.6 72B2ED@.77 9ECDEE@.92 B8D9EE@1", pale = "F4FFFF@0 D0E7FA@.05 C1DFFA@.25 A3D1FA@.49 87C5F9@.5 92CCFC@.6 AFE1FD@.77 C5EFFF@.87 DDFCFF@1";
            g.Down("Button Choice EntryOpener TabTrack TickOff Stripe", white);
            g.Down("ButtonOver ChoiceOver EntryOpenerOver", bright);
            g.Down("ChoiceDown", "E2E2E2@0 E4E4E4@.24 DADADA@.49 D3D3D3@.5 DADADA@1");
            g.Down("ButtonEdge ChoiceEdge", "ABABAB@0 A6A6A6@.15 A6A6A6@.85 969696@1");
            g.Down("ButtonMain", blue, Dye);
            g.Down("ButtonMainOver", blue, c => Lit(Dye(c), 0.16));
            g.Down("ButtonMainDown", blue, c => Lit(Dye(c), -0.08));
            g.Down("ButtonMainRest ButtonMainEdge", "8B8DA3@0 8789A0@.15 8789A0@.85 7D7F97@1", Dye);
            g.Down("ButtonDown TickGround", pale, Dye);
            g.Down("TickEdge", "65677E 6C6E83", Dye);
            g.Plain("TickInk", Dye(Of(0x001732)));
            // The bar with the tabs and the one below it are one piece: the tab that is seen goes over into what belongs to it.
            g.Down("Top", "F6F6F6@0 F6F6F6@.03 E8E8E8@.03 D0D0D0@1");
            g.Down("TabOn", "E2E2E2 CDCDCD");
            g.Down("Bar", "CDCDCD B2B2B2");
            g.Down("TopTab", "B4B4B4@0 BDBDBD@.12 B6B6B6@1");
            g.Down("TopTabOver", "BEBEBE@0 C8C8C8@.12 C2C2C2@1");
            g.Down("TabOver", "ECECEC DADADA");
            // So are the head of a panel and its toolbar.
            g.Down("PanelHead", "EFEFEF DEDEDE");
            g.Down("Tools PageStrip", "DEDEDE CBCBCB");
            g.Down("Rail", "E6E6E6 CECECE");
            g.Down("RailOver", "F2F2F2 DDDDDD");
            g.Down("Side", "E1E4EB D2D8E0");
            g.Down("Status", "E3E5E9 D0D4DA");
            g.Down("Tool", "FAFAFA@0 F5F5F5@.15 EDEDED@.5 E5E5E5@1");
            g.Down("ToolOver", "FFFFFF@0 FCFCFC@.15 F7F7F7@.5 F1F1F1@1");
            g.Down("ToolDown", "939393@0 A2A2A2@.15 ACACAC@1");
            g.Down("ToolEdge TabTrackEdge PageTabEdge", "A0A0A0@0 929292@.2 929292@.8 888888@1");
            // The tab that is seen lies deep and dark in the row of all tabs.
            g.Down("PageTabOn", "505050@0 5E5E5E@.06 686868@.14 6E6E6E@.28 727272@.5 767676@.72 7D7D7D@.88 8E8E8E@1");
            g.Down("FieldEdge", "A8A8A8@0 B4B4B4@.12 B4B4B4@.88 BDBDBD@1");
            g.Dip("Group", 4.5, "D4D4D4@0 D4D4D4@.33 D9D9D9@.55 E0E0E0@.78 E5E5E5@1");
            g.Down("GroupEdge", "A8A8A8@0 C2C2C2@.05 CCCCCC@.5 DADADA@1");
            g.Down("Head", "FDFDFD EFEFF0");
            g.Down("HeadOver", "FFFFFF F8F8F8");
            g.Down("Popup", "EFF1F4 E8ECF1");
            g.Down("SliderTrack", "BABABA@0 C8C8C8@.5 CBCBCB@1");
            g.Down("SliderEdge", "808080 BDBDBD");
            g.Down("Gauge", "D8D8D8@0 D8D8D8@.5 DEDEDE@1");
            g.Down("GaugeEdge", "989898@0 A8A8A8@.2 A8A8A8@.8 AEAEAE@1");
            g.Down("Fill", "D3E5F7@0 A8CBF5@.16 8FC5F6@.4 7EC5F7@.49 53B9F8@.5 66C3F7@.62 89CEF8@.75 A3D8F7@.88 BCE2F6@1", Dye);
            g.Down("Chip", "FFFFFF F1F1F1");
            g.Plain("Cast", Shade(0.06));
            g.Plain("FloatCast", Shade(0.035));
            // What stands on the grey bars has a thin light below it, as if it were cut into them.
            g.Plain("ToolCast", Light(0.45));
            g.Dip("Dip", 3.4, Shade(0.18));
        }
    };

    /// <summary>The blue that all the blue parts of Droplet were mixed for.</summary>
    private static Color DropletBlue => Of(0x3070D8);

    private static Skin Ridge => new("ridge", "Ridge", "Deep bevels on blue-grey, like the workstations of the nineties")
    {
        OwnAccent = Of(0x3E5C86), IsDyed = true, HasOwnButtons = true, HasStrongMark = true,
        Form = new(0, 0, 0, 0, 0, Bevel: 2, Scroll: 18, Arrow: 18, Tick: 14, Radio: ReliefForm.Diamond, Slider: 0, Menu: 2, Badge: 0, Card: 0) { Thin = 2, RaisesTools = true, HasWells = true, Tabs = TabForm.Sheet, Fold = FoldForm.Triangle, Window = WindowForm.Boxes },
        Light =
        [
            ("Page", 0xD5D8E2), ("Form", 0xB4B8C8), ("FormPage", 0xBFC3D1), ("Row", 0xCDD0DC), ("Panel", 0xB4B8C8), ("Soft", 0xBFC3D1), ("Track", 0xA3A7B8), ("Field", 0xDDE0E9), ("Desk", 0x7D8296), ("GridLine", 0xBFC3D1), ("Line", 0x9499AB), ("Edge", 0x868BA0), ("EdgeStrong", 0x6E7387), ("EdgeOver", 0x4C5164),
            ("Text", 0x0A0A12), ("TextSoft", 0x23252F), ("Dim", 0x33363F), ("Faint", 0x33363F), ("Off", 0x7A7F92), ("Top", 0x4E6488), ("TopNew", 0x475C80), ("TopDown", 0x37486A), ("Bar", 0xB4B8C8), ("TabOn", 0xB4B8C8), ("Tool", 0xB4B8C8), ("Strap", 0xBFC3D1),
            ("PageStrip", 0xB4B8C8), ("PageTab", 0xA3A7B8), ("PageTabOver", 0xAFB3C4), ("PageTabOn", 0xBFC3D1), ("Choice", 0xB4B8C8), ("Opener", 0xB4B8C8),
            ("Button", 0xB4B8C8), ("ButtonOver", 0xC0C4D2), ("ButtonDown", 0x9DA2B4), ("ButtonOff", 0xB4B8C8), ("ButtonEdge", 0x6E7387), ("ButtonEdgeOver", 0x4C5164), ("Popup", 0xB4B8C8), ("PopupEdge", 0x6E7387), ("Head", 0xB4B8C8), ("Tab", 0xA3A7B8),
            ("MenuOver", 0xC0C4D2), ("OnMenuOver", 0x0A0A12), ("ScrollGround", 0x9499AB), ("ScrollButton", 0xB4B8C8), ("Thumb", 0xB4B8C8), ("ThumbOver", 0xC0C4D2), ("BevelLight", 0xE8EAF1), ("BevelShade", 0x5A5F73), ("TickGround", 0x4E6488), ("TickInk", 0xFFFFFF),
            ("IconInk", 0x232A3A), ("IconAccent", 0x9A3A00), ("IconBlue", 0x123F7A), ("IconSoft", 0x3C4150), ("WinButton", 0xB4B8C8), ("WinButtonOver", 0xC0C4D2), ("WinButtonDown", 0x9DA2B4), ("OnWinButton", 0x0A0A12)
        ],
        Dark =
        [
            ("Page", 0x262933), ("Form", 0x3B3F4D), ("FormPage", 0x434757), ("Row", 0x2B2E39), ("Panel", 0x3B3F4D), ("Soft", 0x434757), ("Track", 0x2F323E), ("Field", 0x20232B), ("Desk", 0x15171D), ("GridLine", 0x343846), ("Line", 0x4C5163), ("Edge", 0x5A6074), ("EdgeStrong", 0x6E758C), ("EdgeOver", 0x929AB2),
            ("Text", 0xE8EAF1), ("TextSoft", 0xD3D6E1), ("Dim", 0xBEC3D1), ("Faint", 0xB6BBCB), ("Off", 0x7F869B), ("Top", 0x33435F), ("TopNew", 0x3D4F6E), ("TopDown", 0x26334A), ("Bar", 0x3B3F4D), ("TabOn", 0x3B3F4D), ("Tool", 0x3B3F4D), ("Strap", 0x434757),
            ("PageStrip", 0x3B3F4D), ("PageTab", 0x2F323E), ("PageTabOver", 0x363A47), ("PageTabOn", 0x434757), ("Choice", 0x3B3F4D), ("Opener", 0x3B3F4D),
            ("Button", 0x3B3F4D), ("ButtonOver", 0x464B5C), ("ButtonDown", 0x2F323E), ("ButtonOff", 0x3B3F4D), ("ButtonEdge", 0x6E758C), ("ButtonEdgeOver", 0x929AB2), ("Popup", 0x3B3F4D), ("PopupEdge", 0x15171D), ("Head", 0x3B3F4D), ("Tab", 0x2F323E),
            ("MenuOver", 0x4C5163), ("OnMenuOver", 0xFFFFFF), ("ScrollGround", 0x2B2E39), ("ScrollButton", 0x3B3F4D), ("Thumb", 0x3B3F4D), ("ThumbOver", 0x464B5C), ("BevelLight", 0x666D85), ("BevelShade", 0x1B1D26), ("TickGround", 0x5B7BAC), ("TickInk", 0xFFFFFF),
            ("IconInk", 0xC6CBDA), ("IconAccent", 0xF2A266), ("IconBlue", 0x90B6F0), ("IconSoft", 0xA8AEC0), ("WinButton", 0x3B3F4D), ("WinButtonOver", 0x464B5C), ("WinButtonDown", 0x2F323E), ("OnWinButton", 0xE8EAF1)
        ]
    };

    private static Skin Classic => new("classic", "Classic Grey", "Grey bevels and a navy bar")
    {
        OwnAccent = Of(0x0A246A), IsDyed = true, HasOwnButtons = true, HasStrongMark = true,
        Form = new(0, 0, 0, 0, 0, Bevel: 2, Scroll: 16, Arrow: 16, Tick: 13, Slider: 0, Menu: 2, Badge: 0, Card: 0) { Thin = 1, RaisesTools = true, SinksChoice = true, HasWells = true, Tabs = TabForm.Sheet, Fold = FoldForm.Box, Window = WindowForm.Boxes },
        Light =
        [
            ("Row", 0xF7F5F1), ("Panel", 0xD4D0C8), ("Form", 0xD4D0C8), ("Soft", 0xE4E1DB), ("Track", 0xC9C5BC), ("Desk", 0x808080), ("GridLine", 0xE4E1DB), ("Line", 0xB4B0A7), ("Edge", 0x9A968D), ("EdgeStrong", 0x808080), ("EdgeOver", 0x404040),
            ("Text", 0x000000), ("TextSoft", 0x202020), ("Dim", 0x404040), ("Top", 0x0A246A), ("TopNew", 0x1F3C8A), ("TopDown", 0x061640), ("Bar", 0xD4D0C8), ("TabOn", 0xD4D0C8), ("Strap", 0xD4D0C8), ("Status", 0xD4D0C8), ("Side", 0xFFFFFF),
            ("Tool", 0xD4D0C8), ("ToolOver", 0xDEDBD4), ("ToolDown", 0xC9C5BC), ("RailOver", 0xDEDBD4), ("PageStrip", 0xD4D0C8), ("PageTab", 0xD4D0C8), ("PageTabOver", 0xDEDBD4), ("PageTabOn", 0xD4D0C8), ("MarkIdle", 0xD4D0C8),
            ("Button", 0xD4D0C8), ("ButtonOver", 0xDEDBD4), ("ButtonDown", 0xC9C5BC), ("ButtonOff", 0xD4D0C8), ("ButtonEdge", 0x404040), ("ButtonEdgeOver", 0x404040), ("Opener", 0xD4D0C8), ("OpenerInk", 0x000000), ("Popup", 0xD4D0C8), ("PopupEdge", 0x404040),
            ("Head", 0xD4D0C8), ("Tab", 0xD4D0C8), ("ScrollGround", 0xEAE8E4), ("ScrollButton", 0xD4D0C8), ("Thumb", 0xD4D0C8), ("ThumbOver", 0xDEDBD4), ("TickGround", 0xFFFFFF), ("TickEdge", 0x808080), ("TickInk", 0x000000),
            ("BevelLight", 0xFFFFFF), ("BevelShade", 0x808080), ("BevelDark", 0x404040), ("BevelFloor", 0xFFFFFF), ("Rim", 0x000000), ("Tip", 0xFFFFE1), ("WinButton", 0xD4D0C8), ("WinButtonOver", 0xDEDBD4), ("WinButtonDown", 0xD4D0C8), ("OnWinButton", 0x000000)
        ],
        Dark =
        [
            ("Page", 0x1E1E1D), ("Row", 0x252523), ("Panel", 0x3E3D3A), ("Form", 0x3E3D3A), ("Soft", 0x4A4945), ("Track", 0x32312E), ("Field", 0x1E1E1D), ("Desk", 0x111110), ("GridLine", 0x2E2D2B), ("Line", 0x504E4A), ("Edge", 0x625F5A), ("EdgeStrong", 0x77746E), ("EdgeOver", 0x9C9991),
            ("Text", 0xF1F0ED), ("TextSoft", 0xDAD8D3), ("Dim", 0xC2C0B9), ("Faint", 0xBAB8B1), ("Off", 0x87857E), ("Top", 0x0A246A), ("TopNew", 0x1F3C8A), ("TopDown", 0x061640), ("Bar", 0x3E3D3A), ("TabOn", 0x3E3D3A), ("Strap", 0x3E3D3A), ("Status", 0x3E3D3A), ("Side", 0x1E1E1D),
            ("Tool", 0x3E3D3A), ("ToolOver", 0x4A4945), ("ToolDown", 0x32312E), ("RailOver", 0x4A4945), ("PageStrip", 0x3E3D3A), ("PageTab", 0x3E3D3A), ("PageTabOver", 0x4A4945), ("PageTabOn", 0x3E3D3A), ("MarkIdle", 0x4A4945),
            ("Button", 0x3E3D3A), ("ButtonOver", 0x4A4945), ("ButtonDown", 0x32312E), ("ButtonOff", 0x3E3D3A), ("ButtonEdge", 0x77746E), ("ButtonEdgeOver", 0x9C9991), ("Opener", 0x3E3D3A), ("OpenerInk", 0xF1F0ED), ("Popup", 0x3E3D3A), ("PopupEdge", 0x0C0C0B),
            ("Head", 0x3E3D3A), ("Tab", 0x3E3D3A), ("ScrollGround", 0x2E2D2B), ("ScrollButton", 0x3E3D3A), ("Thumb", 0x3E3D3A), ("ThumbOver", 0x4A4945), ("TickGround", 0x1E1E1D), ("TickEdge", 0x77746E), ("TickInk", 0xF1F0ED),
            ("BevelLight", 0x73706A), ("BevelShade", 0x232220), ("BevelDark", 0x0C0C0B), ("BevelFloor", 0x5E5C57), ("Rim", 0xC2C0B9), ("Tip", 0x4A4632), ("WinButton", 0x3E3D3A), ("WinButtonOver", 0x4A4945), ("WinButtonDown", 0x3E3D3A), ("OnWinButton", 0xF1F0ED)
        ],
        Paint = g =>
        {
            g.Across("Top", "0A246A 3A6EA5");
            g.Dots("ScrollGround ScrollGroundAcross", g["Panel"], g["Field"]);
        },
        System = [(2, "Top"), (3, "EdgeStrong"), (9, "OnTop"), (21, "BevelDark"), (22, "Panel")]
    };

    /// <summary>It was blue, olive and silver once, each in its own theme. Now the accent decides that.</summary>
    private static Skin Harbour => new("harbour", "Harbour", "Round tabs and bright buttons from the time around 2001")
    {
        OwnAccent = Of(0x316AC5), IsDyed = true, Cools = true, HasOwnButtons = true, HasStrongMark = true,
        Form = new(3, 1, 3, 0, 0, Scroll: 17, Arrow: 17, ScrollRadius: 2, Slider: 2, Menu: 2)
        {
            Tool = 2, Choice = 0, Opener = 2, OpenerRoom = new(1), OpenerSize = 17, SinksChoice = true, HasWells = true, HasThumbEdge = true, BendsArrows = true, InksTitles = true, MenuSide = 2, Knob = (11, 20),
            Tabs = TabForm.Sheet, Cap = 3, Fold = FoldForm.Box, Window = WindowForm.Gel
        },
        Light =
        [
            ("Row", 0xF9F8F3), ("Panel", 0xECE9D8), ("Soft", 0xE0DDCD), ("Track", 0xD0CDBE), ("Line", 0xD0CDBE), ("Edge", 0xB8B6A8), ("EdgeStrong", 0x7F9DB9), ("EdgeOver", 0x1C5180), ("GridLine", 0xF4F2E8), ("Off", 0x918F82), ("Top", 0x0A55D0), ("TopNew", 0x094DBB), ("TopDown", 0x073C92),
            ("Bar", 0xEEECE2), ("BarLine", 0xACA899), ("Tools", 0xF2F0E4), ("Side", 0xFFFFFF), ("Form", 0xECE9D8), ("FormPage", 0xFCFCFE), ("Strap", 0xF4F2E8), ("Status", 0xECE9D8), ("StatusLine", 0xACA899),
            ("PanelHead", 0xE4EAFC), ("OnPanelHead", 0x1A4FB0), ("PanelHeadLine", 0xD0CDBE), ("Rail", 0xE4EAFC), ("RailOver", 0xF4F6FD), ("OnRail", 0x1A4FB0),
            ("ToolOver", 0xC1D2EE), ("ToolOverEdge", 0x316AC5), ("ToolDown", 0x98B5E2), ("ToolDownEdge", 0x4B4B6F), ("PageStrip", 0xECE9D8), ("PageStripLine", 0x919B9C), ("PageTab", 0xF6F5F1), ("PageTabEdge", 0x919B9C), ("PageTabOver", 0xFFFFFF), ("PageTabOn", 0xFCFCFE), ("PageTabOnEdge", 0x919B9C), ("TabCap", 0xFFC73C),
            ("Head", 0xEFECDE), ("HeadOver", 0xFAF9F4), ("HeadDown", 0xDEDFD8), ("HeadLine", 0xC7C5B2), ("MarkIdle", 0xECE9D8), ("WinButton", 0x0A55D0), ("WinClose", 0xD4553C), ("WinButtonEdge", 0xFFFFFF), ("OnWinButton", 0xFFFFFF),
            ("Button", 0xF5F5F0), ("ButtonOver", 0xF5F5F0), ("ButtonDown", 0xE3E3DB), ("ButtonOff", 0xF5F4EA), ("ButtonEdge", 0x003C74), ("ButtonOffEdge", 0xC9C7BA), ("ButtonEdgeOver", 0x003C74), ("ButtonMainEdge", 0x003C74), ("ButtonInnerOver", 0xF8B73B), ("ButtonInnerMain", 0x89ADE4),
            ("Opener", 0xC6D4FB), ("OpenerOver", 0xCFE3FC), ("OpenerEdge", 0xB4C8F6), ("OpenerInk", 0x4D6185), ("PopupEdge", 0xACA899), ("Tip", 0xFFFFE1), ("TickOff", 0xF0F0ED), ("TickGround", 0xF0F0ED), ("TickEdge", 0x1C5180), ("TickInk", 0x21A121),
            ("ScrollGround", 0xF5F4EF), ("ScrollButton", 0xC6D4FB), ("ScrollButtonOver", 0xCFE3FC), ("ScrollButtonEdge", 0xB4C8F6), ("ScrollInk", 0x4D6185), ("ScrollInkOver", 0x4D6185), ("Thumb", 0xC5D5FC), ("ThumbOver", 0xD6E7FF), ("ThumbEdge", 0xB4C8F6), ("ThumbGrip", 0xEEF4FE), ("ThumbGripShade", 0x8CB0F8),
            ("SliderTrack", 0xF0EDE0), ("SliderEdge", 0xAEB1AF), ("Fill", 0x4FD651), ("FillCuts", 0xFFFFFF), ("Gauge", 0xFFFFFF), ("GaugeEdge", 0x8A8A86), ("GroupEdge", 0xD0D0BF), ("OnGroup", 0x0046D5)
        ],
        Dark =
        [
            ("Page", 0x20201E), ("Row", 0x272724), ("Panel", 0x3A3933), ("Soft", 0x46453E), ("Track", 0x2F2E2A), ("Field", 0x272725), ("Desk", 0x131312), ("GridLine", 0x2E2D2A), ("Line", 0x4B4A43), ("Edge", 0x5B5951), ("EdgeStrong", 0x66809C), ("EdgeOver", 0x86A3C2),
            ("Text", 0xEDECE7), ("TextSoft", 0xD3D1CA), ("Dim", 0xBBB9B0), ("Faint", 0xB3B1A8), ("Off", 0x827F77), ("Top", 0x0B3F92), ("TopNew", 0x0E4CAE), ("TopDown", 0x072C68),
            ("Bar", 0x403F38), ("BarLine", 0x191917), ("Tools", 0x3D3C36), ("Side", 0x20201E), ("Form", 0x3A3933), ("FormPage", 0x2B2A27), ("Strap", 0x35342F), ("Status", 0x3A3933), ("StatusLine", 0x191917),
            ("PanelHead", 0x2C3A59), ("OnPanelHead", 0xCFDDFF), ("PanelHeadLine", 0x191917), ("Rail", 0x2C3A59), ("RailOver", 0x3A4A70), ("RailLine", 0x191917), ("OnRail", 0xCFDDFF),
            ("ToolOver", 0x34486C), ("ToolOverEdge", 0x6F9AE0), ("ToolDown", 0x26385A), ("ToolDownEdge", 0x93B5EE), ("PageStrip", 0x3A3933), ("PageStripLine", 0x6B7375), ("PageTab", 0x3A3933), ("PageTabEdge", 0x6B7375), ("PageTabOver", 0x4B4A43), ("PageTabOn", 0x2B2A27), ("PageTabOnEdge", 0x6B7375), ("TabCap", 0xFFC73C),
            ("Head", 0x3F3E38), ("HeadOver", 0x4A4942), ("HeadDown", 0x2F2E2A), ("HeadLine", 0x24231F), ("MarkIdle", 0x4B4A43), ("WinButton", 0x0B3F92), ("WinClose", 0xD4553C), ("WinButtonEdge", 0xB9C8E6), ("OnWinButton", 0xFFFFFF),
            ("Button", 0x53524B), ("ButtonOver", 0x53524B), ("ButtonDown", 0x3B3A35), ("ButtonOff", 0x3F3E38), ("ButtonEdge", 0x86A3C2), ("ButtonOffEdge", 0x5B5951), ("ButtonEdgeOver", 0x86A3C2), ("ButtonMainEdge", 0x86A3C2), ("ButtonInnerOver", 0xF8B73B), ("ButtonInnerMain", 0x5E86CC),
            ("Opener", 0x41578A), ("OpenerOver", 0x51699F), ("OpenerEdge", 0x5E78AE), ("OpenerInk", 0xDCE6FB), ("Popup", 0x2C2B28), ("PopupEdge", 0x69675F), ("Tip", 0x47432C), ("TickOff", 0x2B2A27), ("TickGround", 0x2B2A27), ("TickEdge", 0x86A3C2), ("TickInk", 0x5FD65F),
            ("ScrollGround", 0x2A2926), ("ScrollButton", 0x41578A), ("ScrollButtonOver", 0x51699F), ("ScrollButtonEdge", 0x5E78AE), ("ScrollInk", 0xDCE6FB), ("ScrollInkOver", 0xFFFFFF), ("Thumb", 0x41578A), ("ThumbOver", 0x51699F), ("ThumbEdge", 0x5E78AE), ("ThumbGrip", 0x8FA9DE), ("ThumbGripShade", 0x2A3A5E),
            ("SliderTrack", 0x2B2A27), ("SliderEdge", 0x6B7375), ("Fill", 0x2FB832), ("FillCuts", 0x20201E), ("Gauge", 0x20201E), ("GaugeEdge", 0x6B7375), ("GroupEdge", 0x56554D), ("OnGroup", 0x9DBCFF)
        ],
        Paint = g =>
        {
            var (control, isDark) = (g["Panel"], g.IsDark);
            const string cap = "E68B2C@0 E68B2C@.34 FFC73C@.34 FFC73C@1", ring = "FFF0CF@0 FCD279@.03 F8B73B@.75 E59700@1";
            g.Down("TabCap", cap);
            g.Down("ButtonInnerOver", ring);
            Gems(g, Lit(g["Top"], isDark ? 0.18 : 0.12));
            g.Cuts("FillCuts", 8, 2, g["Gauge"]);
            if (isDark)
            {
                g.Down("Top", "3F7AD6@0 134FAE@.08 0B3F92@.4 0A3C8C@.7 0F49AA@.92 06245A@1");
                g.Down("TabOn", "5A5950 4A4942");
                g.Down("Bar", "4A4942@0 403F38@.5 34332E@.92 2A2925@1");
                g.Down("Tools", "46453E@0 3B3A34@.9 32312C@1");
                g.Down("Status", "2F2E2A@0 46453E@.14 3A3933@.4 3A3933@1");
                g.Down("Chip", "4F4E47 3F3E38");
                g.Across("PanelHead Rail", "3C4E78 27334F");
                g.Across("RailOver", "4A5E8E 334268");
                g.Down("Head", "4A4942@0 403F38@.84 2C2B27@1");
                g.Down("HeadOver", "55544C@0 4B4A43@.84 F9C24A@.86 E9A01C@1");
                g.Down("PageTab", "4A4942@0 34332E@1");
                g.Down("PageTabOver", "5A5950@0 45443D@1");
                g.Down("Button ButtonOver ButtonMain ButtonMainOver", "64635B@0 4F4E47@.9 434239@1");
                g.Down("ButtonDown ButtonMainDown", "34332E@0 3B3A35@.1 403F39@1");
                g.Down("ButtonInnerMain", "8FB0EA@0 6F95DA@.3 4F77C2@.97 3F63B0@1");
                g.Slant("TickOff TickGround", "232320 35342F");
                g.Down("ScrollButton ScrollButtonAcross Opener", "5A72A8@0 435A8F@.3 41578A@.6 394E7E@1");
                g.Down("ScrollButtonOver OpenerOver", "7A92C8@0 5C75AE@.25 4A629A@1");
                const string way = "24231F@0 24231F@.05 2A2926@.06 33322E@.94 24231F@.95", thumb = "4E659B@0 445B90@.65 3B5084@1", over = "6079B2@0 556DA6@.65 4A6198@1";
                g.Across("ScrollGround", way);
                g.Down("ScrollGroundAcross", way);
                g.Across("Thumb", thumb);
                g.Down("ThumbAcross", thumb);
                g.Across("ThumbOver", over);
                g.Down("ThumbOverAcross", over);
                g.Down("Fill", "5FBF61@0 27A32A@.5 4FB852@1");
            }
            else
            {
                g.Down("Top", "4A9BFF@0 1C66E6@.08 0A55D0@.4 0A50C8@.7 0E60EC@.92 083C9C@1");
                g.Down("TabOn", (0, Colors.White), (1, Lit(control, 0.72)));
                g.Down("Bar", "FAF9F5@0 F1EFE8@.5 DEDBCB@.92 C9C6B0@1");
                g.Down("Tools", (0, Lit(control, 0.65)), (0.9, Lit(control, 0.1)), (1, Lit(control, -0.06)));
                g.Down("Status", (0, Lit(control, -0.1)), (0.14, Lit(control, 0.55)), (0.4, control), (1, control));
                g.Down("Chip", (0, Colors.White), (1, Lit(control, 0.5)));
                g.Across("PanelHead Rail", "FFFFFF D2DCF9");
                g.Across("RailOver", "FFFFFF E4EAFC");
                g.Down("Head", "F2F1E6@0 EBEADB@.84 CBC7B8@1");
                g.Down("HeadOver", "FCFBF8@0 FAF9F4@.84 F9C24A@.86 E9A01C@1");
                g.Down("PageTab", "FFFFFF@0 ECEBE6@1");
                g.Down("PageTabOver", "FFFFFF@0 F7F6F2@1");
                g.Down("Button ButtonOver ButtonMain ButtonMainOver", "FFFFFF@0 F0F0EA@.9 DDDACF@1");
                g.Down("ButtonDown ButtonMainDown", "D6D5CB@0 E6E6E0@.1 E2E2DA@1");
                g.Down("ButtonInnerMain", "CEE7FF@0 BCD4F6@.3 89ADE4@.97 6982EE@1");
                g.Slant("TickOff TickGround", "DCDCD7 FFFFFF");
                g.Down("ScrollButton ScrollButtonAcross Opener", "E1EAFE@0 C3D3FD@.3 C3D3FD@.6 BBCDF9@1");
                g.Down("ScrollButtonOver OpenerOver", "FDFFFF@0 E2F3FD@.25 B9DAFB@1");
                const string way = "EEEDE5@0 EEEDE5@.05 F3F1EC@.06 FEFEFE@.94 EEEDE5@.95", thumb = "C9D8FC@0 C2D3FC@.65 B6CDFB@1", over = "DAE9FF@0 D4E6FF@.65 CAE0FF@1";
                g.Across("ScrollGround", way);
                g.Down("ScrollGroundAcross", way);
                g.Across("Thumb", thumb);
                g.Down("ThumbAcross", thumb);
                g.Across("ThumbOver", over);
                g.Down("ThumbOverAcross", over);
                g.Down("Fill", "ABEDAC@0 2ED331@.5 8EE790@1");
                g.Down("Gauge", "CFCFCB@0 F4F4F2@.25 FFFFFF@.6 F4F4F1@1");
            }
        },
        System = [(16, "BarLine"), (21, "Dim"), (22, "Tools")]
    };

    private static Skin Lagoon => new("lagoon", "Lagoon", "Glossy blue-grey")
    {
        OwnAccent = Of(0x335EA8), IsDyed = true, HasOwnButtons = true, HasStrongMark = true,
        Form = new(2, 1, 3, 0, 2, Scroll: 17, Arrow: 17, ScrollRadius: 1, Slider: 2, Menu: 2)
        {
            Tool = 2, Choice = 0, Opener = 1, OpenerRoom = new(1), OpenerSize = 17, SinksChoice = true, HasWells = true, HasThumbEdge = true, BendsArrows = true, InksTitles = true, MenuSide = 2, Knob = (11, 20),
            Tabs = TabForm.Sheet, Cap = 3, Fold = FoldForm.Box, Window = WindowForm.Gel
        },
        Light =
        [
            ("Row", 0xF6F5F8), ("Panel", 0xEBE9ED), ("Soft", 0xE0DEE4), ("Track", 0xD3D1D8), ("Line", 0xD0CED6), ("Edge", 0xB5B3BC), ("EdgeStrong", 0xA7A6AA), ("EdgeOver", 0x4A6E9E), ("Top", 0x3466B0), ("TopNew", 0x2E5C9F), ("TopDown", 0x1F4378), ("Head", 0xF7F6F9),
            ("Bar", 0xEFEDF2), ("BarLine", 0xB5B3BC), ("Tools", 0xF1F0F4), ("Side", 0xFFFFFF), ("Form", 0xEBE9ED), ("FormPage", 0xFCFCFE), ("PanelHead", 0xDFE6F3), ("OnPanelHead", 0x1F3F73), ("Rail", 0xDFE6F3), ("OnRail", 0x1F3F73), ("RailOver", 0xF0F4FB), ("RailLine", 0xB9C5DA),
            ("ToolOver", 0xC5D3EC), ("ToolOverEdge", 0x335EA8), ("ToolDown", 0x9DB6DF), ("ToolDownEdge", 0x1F4378), ("PageStrip", 0xEBE9ED), ("PageStripLine", 0x879BB3), ("PageTab", 0xDCE5F0), ("PageTabEdge", 0x879BB3), ("PageTabOver", 0xEDF2F8), ("PageTabOnEdge", 0x879BB3), ("TabCap", 0xFFC73C),
            ("HeadOver", 0xFFFFFF), ("HeadDown", 0xE0DEE4), ("MarkIdle", 0xE0DEE4), ("WinButton", 0x4F83CC), ("WinClose", 0xD4553C), ("WinButtonEdge", 0xFFFFFF), ("OnWinButton", 0xFFFFFF),
            ("Button", 0xD9E4F0), ("ButtonOver", 0xD9E4F0), ("ButtonDown", 0xC2D4E8), ("ButtonOff", 0xF1F0F4), ("ButtonEdge", 0x2B4F82), ("ButtonOffEdge", 0xC6C5C9), ("ButtonEdgeOver", 0x2B4F82), ("ButtonMainEdge", 0x2B4F82), ("ButtonInnerOver", 0xF8B73B), ("ButtonInnerMain", 0x89ADE4),
            ("Opener", 0xD6E2F1), ("OpenerOver", 0xE3F0FF), ("OpenerEdge", 0x8599B1), ("OpenerInk", 0x4A5568), ("PopupEdge", 0xA7A6AA), ("Tip", 0xFFFFE1), ("TickOff", 0xF0F1F4), ("TickGround", 0xF0F1F4), ("TickEdge", 0x1C5180), ("TickInk", 0x21A121),
            ("ScrollGround", 0xE9F2FF), ("ScrollButton", 0xD6E2F1), ("ScrollButtonOver", 0xE3F0FF), ("ScrollButtonEdge", 0x8599B1), ("ScrollInk", 0x4A5568), ("ScrollInkOver", 0x2B4F82), ("Thumb", 0xD6E2F1), ("ThumbOver", 0xE3F0FF), ("ThumbEdge", 0x8599B1), ("ThumbGrip", 0xFFFFFF), ("ThumbGripShade", 0x8397AF),
            ("SliderTrack", 0xE4E3E8), ("SliderEdge", 0xA7A6AA), ("Fill", 0x4CC552), ("Gauge", 0xFFFFFF), ("GaugeEdge", 0x8599B1), ("GroupEdge", 0xD6D5D9), ("OnGroup", 0x335EA8)
        ],
        Dark =
        [
            ("Page", 0x1C1B20), ("Row", 0x232228), ("Panel", 0x34333A), ("Soft", 0x403F47), ("Track", 0x2A2930), ("Field", 0x222127), ("Desk", 0x111014), ("GridLine", 0x2A2930), ("Line", 0x47464F), ("Edge", 0x5A5862), ("EdgeStrong", 0x6D6B76), ("EdgeOver", 0x8FA9D0),
            ("Text", 0xECEBF0), ("TextSoft", 0xD2D0D8), ("Dim", 0xB6B4BE), ("Faint", 0xADABB5), ("Off", 0x7D7B86), ("Top", 0x1F3F78), ("TopNew", 0x274D90), ("TopDown", 0x142D58), ("Head", 0x35343B),
            ("Bar", 0x39383F), ("BarLine", 0x17161A), ("Tools", 0x36353C), ("Side", 0x1C1B20), ("Form", 0x34333A), ("FormPage", 0x26252B), ("PanelHead", 0x2B3954), ("PanelHeadLine", 0x17161A), ("OnPanelHead", 0xCBD9F5), ("Rail", 0x2B3954), ("OnRail", 0xCBD9F5), ("RailOver", 0x394A6B), ("RailLine", 0x17161A),
            ("ToolOver", 0x35486E), ("ToolOverEdge", 0x6E93D6), ("ToolDown", 0x26365A), ("ToolDownEdge", 0x8CABE4), ("PageStrip", 0x34333A), ("PageStripLine", 0x66768C), ("PageTab", 0x2D3542), ("PageTabEdge", 0x56657A), ("PageTabOver", 0x3A4556), ("PageTabOn", 0x26252B), ("PageTabOnEdge", 0x66768C), ("TabCap", 0xFFC73C),
            ("HeadOver", 0x46454D), ("HeadDown", 0x2A2930), ("MarkIdle", 0x45444D), ("WinButton", 0x33589C), ("WinClose", 0xD4553C), ("WinButtonEdge", 0xB4C4E2), ("OnWinButton", 0xFFFFFF),
            ("Button", 0x475063), ("ButtonOver", 0x475063), ("ButtonDown", 0x2C3342), ("ButtonOff", 0x37363D), ("ButtonEdge", 0x7F98BE), ("ButtonOffEdge", 0x5A5862), ("ButtonEdgeOver", 0x7F98BE), ("ButtonMainEdge", 0x7F98BE), ("ButtonInnerOver", 0xF8B73B), ("ButtonInnerMain", 0x5E86CC),
            ("Opener", 0x46536A), ("OpenerOver", 0x56698A), ("OpenerEdge", 0x66768C), ("OpenerInk", 0xE2EAF8), ("Popup", 0x2A292F), ("PopupEdge", 0x6D6B76), ("Tip", 0x47432E), ("TickOff", 0x26252B), ("TickGround", 0x26252B), ("TickEdge", 0x7F98BE), ("TickInk", 0x5FD65F),
            ("ScrollGround", 0x26272E), ("ScrollButton", 0x46536A), ("ScrollButtonOver", 0x56698A), ("ScrollButtonEdge", 0x66768C), ("ScrollInk", 0xDCE4F2), ("ScrollInkOver", 0xFFFFFF), ("Thumb", 0x46536A), ("ThumbOver", 0x56698A), ("ThumbEdge", 0x66768C), ("ThumbGrip", 0x9AABC8), ("ThumbGripShade", 0x232A36),
            ("SliderTrack", 0x222127), ("SliderEdge", 0x6D6B76), ("Fill", 0x2FB23A), ("Gauge", 0x1C1B20), ("GaugeEdge", 0x66768C), ("GroupEdge", 0x504E58), ("OnGroup", 0xA3C0F5)
        ],
        Paint = g =>
        {
            g.Down("TabCap", "E68B2C@0 E68B2C@.34 FFC73C@.34 FFC73C@1");
            g.Down("ButtonInnerOver", "FFF0CF@0 FCD279@.03 F8B73B@.75 E59700@1");
            if (g.IsDark)
            {
                g.Down("Top", "5F83BE@0 2B4F8E@.08 234680@.48 183568@.5 1D3D74@.9 10264E@1");
                g.Down("TabOn", "53525B 47464F");
                g.Down("Bar", "47464F@0 3D3C44@.48 313037@.5 37363D@1");
                g.Down("Tools Status", "3E3D45@0 313037@1");
                g.Down("PanelHead Rail", "3E5074@0 324264@.48 243352@.5 2B3A5B@1");
                g.Down("RailOver", "4C628A@0 3D5078@.48 2F4168@.5 374A72@1");
                g.Down("Head", "43424A@0 3A3942@.48 2F2E35@.5 2F2E35@1");
                g.Down("HeadOver", "54535C@0 47464F@.84 F8BA3A@.86 F0A020@1");
                g.Down("PageTab", "3E485A@0 272E3A@1");
                g.Down("PageTabOver", "4E5B70@0 333C4A@1");
                g.Down("Chip", "47464F 38373E");
                g.Down("Button ButtonOver ButtonMain ButtonMainOver", "626D82@0 4C5669@.5 3E4759@.5 343D4D@1");
                g.Down("ButtonDown ButtonMainDown", "232936@0 2B3240@.5 333B4B@1");
                g.Down("ButtonInnerMain", "8FB0EA@0 6F95DA@.3 4F77C2@.97 3F63B0@1");
                g.Slant("TickOff TickGround", "201F25 32313A");
                g.Down("ScrollButton ScrollButtonAcross Opener", "5C6B86@0 3F4B60@.8 3F4B60@1");
                g.Down("ScrollButtonOver OpenerOver", "7488AC@0 4F617F@.8 4F617F@1");
                const string way = "1E1F25@0 1E1F25@.05 25262D@.06 2B2C34@.94 1E1F25@.95", thumb = "5C6B86@0 3F4B60@.8 3F4B60@1", over = "7488AC@0 4F617F@.8 4F617F@1";
                g.Across("ScrollGround", way);
                g.Down("ScrollGroundAcross", way);
                g.Across("Thumb", thumb);
                g.Down("ThumbAcross", thumb);
                g.Across("ThumbOver", over);
                g.Down("ThumbOverAcross", over);
                g.Down("Fill", "0E5A2E@0 0E5A2E@.1 4F9E57@.1 338F3A@.4 12A81F@.5 10B818@.9 0E5A2E@.9");
            }
            else
            {
                g.Down("Top", "83ACEA@0 3D70C0@.08 3466B0@.48 2A5AA4@.5 2F63B2@.9 1F4A8C@1");
                g.Down("TabOn", "FFFFFF F6F5F9");
                g.Down("Bar", "F9F8FB@0 F3F2F6@.48 E6E4EB@.5 EEECF2@1");
                g.Down("Tools Status", "FBFAFC@0 EEECF1@1");
                g.Down("PanelHead Rail", "FFFFFF@0 EAF0F9@.48 D8E2F2@.5 E3EAF6@1");
                g.Down("RailOver", "FFFFFF@0 F6F9FD@.48 E6EDF8@.5 F0F4FB@1");
                g.Down("Head", "FFFFFF@0 FFFFFF@.48 F1F0F4@.5 F1F0F4@1");
                g.Down("HeadOver", "FFFFFF@0 FFFFFF@.84 F8BA3A@.86 F0A020@1");
                g.Down("PageTab", "F7FAFD@0 C9D8E9@1");
                g.Down("PageTabOver", "FFFFFF@0 DCE7F3@1");
                g.Down("Chip", "FFFFFF F1F0F4");
                g.Down("Button ButtonOver ButtonMain ButtonMainOver", "FFFFFF@0 E3EBF3@.5 D0DCEB@.5 A6B8CF@1");
                g.Down("ButtonDown ButtonMainDown", "B4C8E0@0 C6DAF2@.5 F2F7FF@1");
                g.Down("ButtonInnerMain", "CEE7FF@0 BCD4F6@.3 89ADE4@.97 6982EE@1");
                g.Slant("TickOff TickGround", "DFE0E6 FFFFFF");
                g.Down("ScrollButton ScrollButtonAcross Opener", "FFFFFF@0 BDD1E9@.8 BDD1E9@1");
                g.Down("ScrollButtonOver OpenerOver", "FFFFFF@.2 CBE1FA@1");
                const string way = "D8E9FF@0 D8E9FF@.05 E4EFFF@.06 F9FBFF@.94 D8E9FF@.95", thumb = "FFFFFF@0 BDD1E9@.8 BDD1E9@1", over = "FFFFFF@.2 CBE1FA@1";
                g.Across("ScrollGround", way);
                g.Down("ScrollGroundAcross", way);
                g.Across("Thumb", thumb);
                g.Down("ThumbAcross", thumb);
                g.Across("ThumbOver", over);
                g.Down("ThumbOverAcross", over);
                g.Down("Fill", "16834E@0 16834E@.1 7CC383@.1 5EBF63@.4 18D927@.5 15E81E@.9 16834E@.9");
            }
            Gems(g, g.Suit(g.IsDark ? Of(0x2F56A0) : Of(0x3F76C4)));
        }
    };

    /// <summary>The buttons of a window that are small shiny squares: the one that closes is red, the others have the colour of the bar.</summary>
    private static void Gems(Grounds g, Color of)
    {
        static (double, Color)[] Gem(Color c) => [(0, Lit(c, 0.55)), (0.4, Lit(c, 0.18)), (1, Lit(c, -0.12))];
        var red = Of(0xD4482C);
        g.Slant("WinButton", Gem(of));
        g.Slant("WinButtonOver", Gem(Lit(of, 0.28)));
        g.Slant("WinButtonDown", (0, Lit(of, -0.3)), (1, of));
        g.Slant("WinClose", Gem(red));
        g.Slant("WinCloseOver", Gem(Lit(red, 0.25)));
        g.Slant("WinCloseDown", (0, Lit(red, -0.35)), (1, red));
    }

    private static Skin Glass => new("glass", "Glass", "Shiny buttons and a pale blue bar")
    {
        OwnAccent = Of(0x1C5FAE), IsDyed = true, HasOwnButtons = true,
        Form = new(3, 3, 3, 0, 2, Scroll: 17, Arrow: 17, ScrollRadius: 2, Slider: 3) { SheetCast = 5, HasWells = true, HasThumbEdge = true, Row = 3, RowRoom = new(1, 0, 1, 0), Tabs = TabForm.Sheet, Fold = FoldForm.Triangle, Window = WindowForm.Joined },
        Light =
        [
            ("Panel", 0xF0F3F8), ("Soft", 0xE4EAF3), ("Track", 0xD5DEEA), ("Line", 0xD6DEE8), ("Edge", 0xBCC7D6), ("EdgeStrong", 0xABADB3), ("EdgeOver", 0x5794BF), ("Top", 0xBFD3EA), ("TopNew", 0xCFE0F3), ("TopDown", 0x9DBCDF), ("Head", 0xFBFCFD),
            ("Bar", 0xE1EAF6), ("BarLine", 0xA0AFC3), ("Tools", 0xEAF1FA), ("Status", 0xF1F5FB), ("Side", 0xFFFFFF), ("Form", 0xF0F3F8), ("FormPage", 0xFFFFFF), ("PanelHead", 0xE6EEF8), ("PanelHeadLine", 0xB6C6DB), ("OnPanelHead", 0x1E395B), ("Rail", 0xE6EEF8), ("RailLine", 0xB6C6DB), ("OnRail", 0x1E395B), ("RailOver", 0xF1F7FD),
            ("ToolOver", 0xCDEBFB), ("ToolOverEdge", 0x3C7FB1), ("ToolDown", 0xAFDAF1), ("ToolDownEdge", 0x2C628B), ("HeadOver", 0xD0F2FF), ("HeadDown", 0xA5DEF8), ("HeadLine", 0xD9DFE8),
            ("PageStrip", 0xF0F3F8), ("PageStripLine", 0x8C8E94), ("PageTab", 0xE2E2E2), ("PageTabEdge", 0x8C8E94), ("PageTabOver", 0xC9EAFC), ("PageTabOnEdge", 0x8C8E94),
            ("Button", 0xE3E3E3), ("ButtonOver", 0xC9EAFC), ("ButtonDown", 0xAFDAF1), ("ButtonOff", 0xF4F4F4), ("ButtonEdge", 0x707070), ("ButtonEdgeOver", 0x3C7FB1), ("ButtonMainEdge", 0x3C7FB1), ("ChoiceEdge", 0x707070), ("Choice", 0xE3E3E3),
            ("Tab", 0xE2E2E2), ("MenuOver", 0xE1EEFD), ("Popup", 0xF6F8FB), ("PopupEdge", 0x979797), ("Mark", 0xD9EAFD), ("MarkEdge", 0x84ACDD), ("MarkIdle", 0xEBEBEB),
            ("ScrollGround", 0xF0F0F0), ("ScrollButton", 0xF0F0F0), ("Thumb", 0xD9DADC), ("ThumbOver", 0xBCE0F5), ("ThumbEdge", 0x979797),
            ("WinButton", 0xC9DAEE), ("WinClose", 0xC8523A), ("OnWinButton", 0x26384F), ("OnWinClose", 0xFFFFFF), ("WinButtonEdge", 0x5F7A99), ("WinCloseEdge", 0x6B2A20)
        ],
        Dark =
        [
            ("Page", 0x1C2026), ("Row", 0x21262D), ("Panel", 0x2A3038), ("Soft", 0x38404B), ("Track", 0x262C34), ("Field", 0x20252C), ("Desk", 0x0F1216), ("GridLine", 0x272D35), ("Line", 0x3D4652), ("Edge", 0x4D5866), ("EdgeStrong", 0x5F6B7B), ("EdgeOver", 0x6FAEDB),
            ("Text", 0xE9EDF2), ("TextSoft", 0xCDD4DE), ("Dim", 0xABB4C0), ("Faint", 0xA3ACB9), ("Off", 0x747E8B), ("Top", 0x2C3E56), ("TopNew", 0x3A506D), ("TopDown", 0x1E2C40), ("Head", 0x2C333C),
            ("Bar", 0x2C343F), ("BarLine", 0x11151A), ("Tools", 0x2B333D), ("Status", 0x272D35), ("Side", 0x1C2026), ("Form", 0x2A3038), ("FormPage", 0x1F242B), ("PanelHead", 0x2C3745), ("PanelHeadLine", 0x11151A), ("OnPanelHead", 0xD6E5F8), ("Rail", 0x2C3745), ("RailLine", 0x11151A), ("OnRail", 0xD6E5F8), ("RailOver", 0x37485C),
            ("ToolOver", 0x255A7E), ("ToolOverEdge", 0x6FB4E0), ("ToolDown", 0x173C54), ("ToolDownEdge", 0x5E9DC6), ("HeadOver", 0x2F5A78), ("HeadDown", 0x1F4058), ("HeadLine", 0x3D4652),
            ("PageStrip", 0x2A3038), ("PageStripLine", 0x5C6470), ("PageTab", 0x3A4048), ("PageTabEdge", 0x5C6470), ("PageTabOver", 0x255A7E), ("PageTabOnEdge", 0x5C6470),
            ("Button", 0x464C55), ("ButtonOver", 0x255A7E), ("ButtonDown", 0x173C54), ("ButtonOff", 0x2E343C), ("ButtonEdge", 0x0E1115), ("ButtonEdgeOver", 0x6FB4E0), ("ButtonMainEdge", 0x6FB4E0), ("ChoiceEdge", 0x0E1115), ("Choice", 0x464C55),
            ("Tab", 0x3A4048), ("MenuOver", 0x2E4B68), ("Popup", 0x242A32), ("PopupEdge", 0x59636F), ("Mark", 0x2F4E6E), ("MarkEdge", 0x5E8CC0), ("MarkIdle", 0x363C45),
            ("ScrollGround", 0x262B32), ("ScrollButton", 0x262B32), ("Thumb", 0x4A515B), ("ThumbOver", 0x3C7BA6), ("ThumbEdge", 0x0E1115),
            ("WinButton", 0x3C4E66), ("WinClose", 0xC8523A), ("OnWinButton", 0xEAF1FA), ("OnWinClose", 0xFFFFFF), ("WinButtonEdge", 0x0E1726), ("WinCloseEdge", 0x2A0D08)
        ],
        Paint = g =>
        {
            if (g.IsDark)
            {
                g.Down("Top", "5A7191@0 3D5270@.48 26374F@.5 2F4560@1");
                g.Plain("Glow", Light(0.13));
                g.Plain("Cast", Shade(0.12));
                g.Down("TabOn", "4A5666 3C4654");
                g.Down("Bar", "3C4654@0 333C48@.5 282F39@.5 2D3540@1");
                g.Down("Tools", "39424E@0 303843@.5 272E37@.5 2B323C@1");
                g.Down("Status", "303740@0 262C34@1");
                g.Down("PanelHead Rail", "43536A@0 35435A@.5 28344A@.5 2D3B50@1");
                g.Down("RailOver", "4F6580@0 415872@.5 30485F@.5 365068@1");
                g.Down("Head", "363E48@0 313841@.42 292F37@.42 292F37@1");
                g.Down("HeadOver", "3F7496@0 386A8B@.42 2A5674@.42 2C5B7B@1");
                g.Down("HeadDown", "24506C@0 214A64@.42 183A50@.42 1A3E56@1");
                g.Down("Button Choice PageTab Tab", "666C76@0 555B65@.5 434952@.5 3A4048@1");
                g.Down("ButtonOver ToolOver PageTabOver", "417598@0 2F6182@.5 1F4C69@.5 1D4661@1");
                g.Down("ButtonDown ToolDown", "1B4560@0 1A405A@.5 13344A@.5 15394F@1");
                g.Down("MenuOver", "355270@0 29445F@1");
                g.Down("Mark", "385878@0 2A4765@1");
                g.Down("MarkIdle", "3C434D@0 31373F@1");
                g.Across("ScrollGround", "1C2026@0 252A31@.2 272C33@1");
                g.Down("ScrollGroundAcross", "1C2026@0 252A31@.2 272C33@1");
                g.Across("Thumb", "5E6570@0 525963@.5 434A54@.5 3A414A@1");
                g.Down("ThumbAcross", "5E6570@0 525963@.5 434A54@.5 3A414A@1");
                g.Across("ThumbOver", "5A97BF@0 437FA8@.5 2B6389@.5 28597C@1");
                g.Down("ThumbOverAcross", "5A97BF@0 437FA8@.5 2B6389@.5 28597C@1");
                g.Down("Chip", "444C57 363D47");
                g.Down("WinButton", "5B7090@0 44587A@.48 2C3D56@.5 3A4D69@1");
                g.Down("WinButtonOver", "7FB0D6@0 5590BC@.48 2C6A98@.5 4A8CBC@1");
                g.Down("WinButtonDown", "2A4A66@0 1F3B55@.48 122A40@.5 1C3850@1");
                g.Down("WinClose", "D98A78@0 B85845@.48 8E2612@.5 B04A34@1");
                g.Down("WinCloseOver", "F9C3AF@0 EE8E72@.48 D23A1A@.5 F48E5E@1");
                g.Down("WinCloseDown", "99503F@0 7A3324@.48 5C1508@.5 80301C@1");
                return;
            }
            g.Down("Top", "E6F0FB@0 CBDDF2@.48 AECAE8@.5 C6DAF1@1");
            g.Plain("Glow", Light(0.75));
            g.Plain("Cast", Shade(0.045));
            g.Down("TabOn", "FFFFFF FDFEFF");
            g.Down("Bar", "FDFEFF@0 E9F1FA@.5 DCE6F4@.5 DEE9F7@1");
            g.Down("Tools", "FDFEFF@0 EDF3FB@.5 E4ECF7@.5 E6EEF8@1");
            g.Down("Status", "F7FAFD@0 E9EFF8@1");
            g.Down("PanelHead Rail", "FBFDFF@0 ECF3FB@.5 DFE9F6@.5 E5EDF8@1");
            g.Down("RailOver", "FFFFFF@0 F3F9FE@.5 E3F2FD@.5 E9F5FE@1");
            g.Down("Head", "FFFFFF@0 FFFFFF@.42 F5F7FA@.42 F5F7FA@1");
            g.Down("HeadOver", "E3F7FF@0 E3F7FF@.42 BDEDFF@.42 B7E7FB@1");
            g.Down("HeadDown", "BCE4F9@0 BCE4F9@.42 8DD6F7@.42 8AD1F5@1");
            g.Down("Button Choice PageTab Tab", "F2F2F2@0 EBEBEB@.5 DDDDDD@.5 CFCFCF@1");
            g.Down("ButtonOver ToolOver PageTabOver", "EAF6FD@0 D9F0FC@.5 BEE6FD@.5 A7D9F5@1");
            g.Down("ButtonDown ToolDown", "E5F4FC@0 C4E5F6@.5 98D1EF@.5 7FC3E6@1");
            g.Down("MenuOver", "F4F9FE@0 DDEBFC@1");
            g.Down("Mark", "EAF3FE@0 CDE3FC@1");
            g.Down("MarkIdle", "F6F6F6@0 E4E4E4@1");
            g.Across("ScrollGround", "E6E6E6@0 F0F0F0@.2 F1F1F1@1");
            g.Down("ScrollGroundAcross", "E6E6E6@0 F0F0F0@.2 F1F1F1@1");
            g.Across("Thumb", "F5F5F5@0 E9E9EB@.5 D9DADC@.5 C6C7CA@1");
            g.Down("ThumbAcross", "F5F5F5@0 E9E9EB@.5 D9DADC@.5 C6C7CA@1");
            g.Across("ThumbOver", "E3F4FC@0 D6EEFB@.5 A9DBF5@.5 A4D5EF@1");
            g.Down("ThumbOverAcross", "E3F4FC@0 D6EEFB@.5 A9DBF5@.5 A4D5EF@1");
            g.Down("Chip", "FFFFFF F0F5FB");
            g.Down("WinButton", "E9F1FA@0 D3E1F1@.48 B4C9E2@.5 CADBEF@1");
            g.Down("WinButtonOver", "F2FAFF@0 CDE9FB@.48 8FC9F0@.5 BDE4FA@1");
            g.Down("WinButtonDown", "C4DDF1@0 9FC4E4@.48 6FA5D2@.5 9DCBEB@1");
            g.Down("WinClose", "EBB5A6@0 D98069@.48 BC4228@.5 D6735A@1");
            g.Down("WinCloseOver", "F9C3AF@0 EE8E72@.48 D23A1A@.5 F48E5E@1");
            g.Down("WinCloseDown", "D99A8A@0 B85C46@.48 8E2410@.5 BB5A38@1");
        }
    };
}
