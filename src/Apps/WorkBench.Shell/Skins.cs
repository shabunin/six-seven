using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SixSeven.Core;
using Portable;

namespace SixSeven.Host;

/// <summary>What the user can say about the looks of the program.</summary>
internal sealed record Taste(string Skin = "", string Shade = "", string Accent = "", string Font = "", string CodeFont = "", string TextSize = "")
{
    internal const string Light = "", Dark = "dark", AsSystem = "system";
    internal static readonly Choice[] Shades = [new(Light, "Light"), new(Dark, "Dark"), new(AsSystem, "As the system")];
    internal static readonly Choice[] Sizes = [new("small", "Small"), new("", "Normal"), new("large", "Large")];
    internal double Scale => TextSize switch { "small" => 0.92, "large" => 1.25, _ => 1 };
}

/// <summary>
/// A theme of the program: the colours for all that is drawn, and the shapes. Each of them can be light and dark, and goes with any
/// colour that the user wants to stand out. The names are our own, and all of it is drawn here.
/// </summary>
internal sealed partial record Skin(string Id, string Name, string About)
{
    /// <summary>The colour that stands out as long as the user takes no other one.</summary>
    public Color OwnAccent { get; init; } = Orange;
    /// <summary>The whole theme was mixed around its own accent: all that is near this colour goes with the one that the user takes.</summary>
    private bool IsDyed { get; init; }
    /// <summary>The beige of the theme becomes a cool grey beside an accent that is nearly grey itself.</summary>
    private bool Cools { get; init; }

    // What differs from the usual palette, light and dark.
    private (string Name, uint Color)[] Light { get; init; } = [];
    private (string Name, uint Color)[] Dark { get; init; } = [];
    /// <summary>The bar at the top is as bright as the accent.</summary>
    private bool HasBrightTop { get; init; }
    /// <summary>A chosen row has the accent itself, and its text one colour. Other themes have a tint of the accent there.</summary>
    private bool HasStrongMark { get; init; }
    /// <summary>What is ticked is filled with the accent.</summary>
    private bool FillsTicks { get; init; }
    /// <summary>The button that Enter presses is filled with the accent, and so is the arrow of a box to choose from.</summary>
    private bool FillsButtons { get; init; }
    /// <summary>The colours of the buttons under the mouse belong to the theme. They are tints of the accent otherwise.</summary>
    private bool HasOwnButtons { get; init; }
    /// <summary>Puts what is more than a plain colour: grounds from one colour to another, light and shadow.</summary>
    private Action<Grounds>? Paint { get; init; }
    private Shape Form { get; init; } = new();
    /// <summary>System colours by their numbers of Windows that have another name here than in the other themes.</summary>
    private (int What, string Name)[] System { get; init; } = [];

    /// <summary>How the tabs of pages look: a line below the one that is seen, sheets that stand on the page, or the parts of one long button.</summary>
    private enum TabForm { Line, Sheet, Segment }

    /// <summary>The shapes: how round, how deep, how thick.</summary>
    private sealed record Shape(double Radius = 0, double Small = 2, double Tab = 4, double Popup = 0, double Field = 3, double Bevel = 0, double Scroll = 17, double Arrow = 17, double ScrollRadius = 0, double ScrollGap = 0,
        double Tick = 13, ReliefForm Radio = ReliefForm.Round, double Slider = 2, double Menu = 2, double Badge = 8, double Card = 4)
    {
        /// <summary>The bevel of bars, heads and the buttons on them.</summary>
        public double Thin { get; init; }
        /// <summary>How far the shadow goes around a button, and around what lies over the window.</summary>
        public double Cast { get; init; }
        public double SheetCast { get; init; }
        /// <summary>The same for the buttons of a toolbar, which stand close together. As for all where nothing is said.</summary>
        public double? ThinCast { get; init; }
        /// <summary>How round a box to choose from is. As a button where nothing is said.</summary>
        public double? Choice { get; init; }
        /// <summary>How round a button of a toolbar is, a box for a search, a chosen row and the arrow of a box to choose from. As the small things where nothing is said.</summary>
        public double? Tool { get; init; }
        public double? Search { get; init; }
        public double Row { get; init; }
        public double? Opener { get; init; }
        /// <summary>The room around a chosen row of a tree, and around the arrow of a box to choose from.</summary>
        public Thickness RowRoom { get; init; }
        public Thickness OpenerRoom { get; init; }
        /// <summary>That arrow points up and down, for the list opens over the box.</summary>
        public bool OpensOver { get; init; }
        /// <summary>The buttons of a toolbar are raised also when nobody points at them.</summary>
        public bool RaisesTools { get; init; }
        /// <summary>A box to choose from lies deep like a field, with a raised arrow in it.</summary>
        public bool SinksChoice { get; init; }
        /// <summary>Lists, trees and tables have a frame.</summary>
        public bool HasWells { get; init; }
        /// <summary>The part of a scroll bar that is dragged has an edge.</summary>
        public bool HasThumbEdge { get; init; }
        public TabForm Tabs { get; init; }
        /// <summary>How high the line of colour is at the top of the tab that is seen.</summary>
        public double Cap { get; init; }
        /// <summary>The room between the panels, which are sheets with round corners then.</summary>
        public double Gap { get; init; }
        public double Panel { get; init; }
        /// <summary>How wide the bar between two parts is that can be dragged, where there is no such room.</summary>
        public double Splitter { get; init; } = 4;
        /// <summary>The shadow of such a sheet.</summary>
        public double PanelCast { get; init; }
        /// <summary>The sign that opens a row of a tree.</summary>
        public FoldForm Fold { get; init; }
        /// <summary>The three buttons of the window.</summary>
        public WindowForm Window { get; init; }
        /// <summary>The three lights of a window are soft drops with a reflection in them.</summary>
        public bool HasGel { get; init; }
        /// <summary>The arrow of a box to choose from fills the whole end of the box.</summary>
        public bool FillsOpener { get; init; }
        /// <summary>How wide that arrow is with its ground.</summary>
        public double OpenerSize { get; init; } = 18;
        /// <summary>What one drags along a line to set a number.</summary>
        public (double Wide, double High) Knob { get; init; } = (12, 18);
        /// <summary>The room beside the rows of a menu, where it is not the same as above and below them.</summary>
        public double? MenuSide { get; init; }
        /// <summary>A line goes around all tabs of pages, which are one long button.</summary>
        public bool HasTrackEdge { get; init; }
        /// <summary>The tabs of the views hang free in the bar at the top, and do not stand on what is below.</summary>
        public bool FreesTabs { get; init; }
        /// <summary>The tabs of pages are the parts of one long button: they reach to its edge, and thin lines part them.</summary>
        public bool JoinsTabs { get; init; }
        /// <summary>The tabs of WPF's own pages stand in the middle, half over the edge of the page.</summary>
        public bool CentresTabs { get; init; }
        /// <summary>Such a page, and a box around things that belong together, lie deeper than what is around them.</summary>
        public bool SinksBoxes { get; init; }
        /// <summary>The arrows of scroll bars and of boxes to choose from are bent lines, and not filled.</summary>
        public bool BendsArrows { get; init; }
        /// <summary>The title of a box around things that belong together has a colour of its own.</summary>
        public bool InksTitles { get; init; }
        /// <summary>The arrows of a box to choose from, as markup writes them, and of one that one can also type in.</summary>
        public string? Arrows { get; init; }
        public string? EntryArrow { get; init; }
        /// <summary>A box that one can also type in is a field, and only its end with the arrow is a button.</summary>
        public bool PartsEntry { get; init; }
        /// <summary>The room around the lens in a box for a search.</summary>
        public Thickness? LensRoom { get; init; }
        /// <summary>The two arrows beside a number are one round button.</summary>
        public bool HasStepper { get; init; }
        /// <summary>The sign in a box that is ticked, how thick it is, and its room in the box. With less room than none it goes out of the box.</summary>
        public (string Shape, double Thick, Thickness Room)? Mark { get; init; }
        /// <summary>The box that is ticked is raised like a button, and does not lie deep like a field.</summary>
        public bool RaisesTicks { get; init; }
        /// <summary>How large the round ones are of which only one can be on. As the others where nothing is said.</summary>
        public double? RadioSize { get; init; }
        /// <summary>A bar has stripes while nobody knows how far something is.</summary>
        public bool HasStripes { get; init; }
    }

    private static Color Of(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>The colours to choose from. The first is that of the program.</summary>
    internal static readonly (string Name, Color Color)[] Accents =
    [
        ("Orange", Orange), ("Red", Of(0xB3261E)), ("Rose", Of(0xB4246B)), ("Violet", Of(0x6F42B5)), ("Blue", Of(0x1F66B5)), ("Teal", Of(0x0B7478)), ("Green", Of(0x2B7A3B)), ("Olive", Of(0x66753F)), ("Yellow", Of(0xE0B020)),
        ("Silver", Of(0x5F6080)), ("Graphite", Of(0x50565E))
    ];
    internal static Color Orange => Of(0xC94D08);

    /// <summary>The same with the own colour of this theme before all others.</summary>
    internal IEnumerable<(string Name, Color Color)> Choices =>
        [.. Accents.Where(a => a.Color == OwnAccent).DefaultIfEmpty((Name, OwnAccent)), .. Accents.Where(a => a.Color != OwnAccent)];

    private static readonly Portable.Look Usual = new();
    private const string Ours = "PresentationFramework.Workbench";

    /// <summary>How deep its edges are, on each side.</summary>
    internal double Bevel => Form.Bevel;

    internal static Skin By(string id) => Array.Find(All, s => s.Id == id) ?? All[0];

    // ------------------------------------------------------------ colours

    internal static Color Mix(Color a, Color b, double part)
    {
        byte One(byte x, byte y) => (byte)Math.Round(x + (y - x) * part);
        return Color.FromRgb(One(a.R, b.R), One(a.G, b.G), One(a.B, b.B));
    }

    private static uint Rgb(Color c) => (uint)(c.R << 16 | c.G << 8 | c.B);

    /// <summary>How bright a colour is, from 0 to 1, as the guidelines for the web count it.</summary>
    internal static double Bright(Color c)
    {
        static double One(byte v) => v / 255.0 is var x && x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        return 0.2126 * One(c.R) + 0.7152 * One(c.G) + 0.0722 * One(c.B);
    }

    /// <summary>How well one colour is seen on another, from 1 to 21, as the guidelines for the web count it.</summary>
    internal static double Contrast(Color a, Color b)
    {
        var (x, y) = (Bright(a) + 0.05, Bright(b) + 0.05);
        return x > y ? x / y : y / x;
    }

    /// <summary>Black or white, whichever is easier to read on this colour.</summary>
    internal static Color On(Color ground) => Contrast(Colors.White, ground) >= Contrast(Colors.Black, ground) ? Colors.White : Colors.Black;

    /// <summary>The least contrast of text.</summary>
    internal const double Readable = 4.5;

    /// <summary>The least contrast of an icon.</summary>
    internal const double Visible = 3;

    /// <summary>The same colour, but as much darker or brighter as is needed to read it on all of these.</summary>
    private static Color Clear(Color ink, IEnumerable<Color> on, double least = Readable)
    {
        var all = on.ToArray();
        var to = all.Min(g => Contrast(Colors.White, g)) >= all.Min(g => Contrast(Colors.Black, g)) ? Colors.White : Colors.Black;
        for (var part = 0.0; part < 1; part += 0.04)
            if (Mix(ink, to, part) is var c && all.All(g => Contrast(c, g) >= least + 0.05)) return c;
        return to;
    }

    /// <summary>A ground that somebody chose, as much nearer to the page as is needed to read all that stands on it.</summary>
    internal static Color Under(Color ground, Dictionary<string, Color> colours)
    {
        if (!colours.TryGetValue("Page", out var page)) return ground;
        Color[] inks = [colours["Text"], colours["Error"], colours["Own"]];
        // The least of the page itself, for an ink that is no better there.
        for (var part = 0.0; part < 1; part += 0.05)
            if (Mix(ground, page, part) is var c && inks.All(i => Contrast(i, c) >= Math.Min(Readable, Contrast(i, page)))) return c;
        return page;
    }

    /// <summary>What text of each kind is read on. The test for the contrast goes by the same list.</summary>
    internal static readonly (string[] Inks, string[] Grounds)[] Reads =
    [
        (["Text", "TextSoft", "Dim", "Faint", "AccentText", "AccentDeep"],
            ["Page", "Row", "Panel", "Soft", "Field", "Popup", "Head", "Tab", "Strip", "Hover", "Chosen", "ChosenIdle", "Back", "Tools", "Strap", "Status", "Side", "RowOdd", "MarkIdle", "Form", "FormPage", "Sheet", "Start", "Card"]),
        (["Text"], ["Track", "Line", "Button", "ButtonOver", "ButtonDown", "ScrollGround", "Here", "MenuBar", "Tool", "ToolOver", "ToolDown", "HeadOver", "HeadDown", "Choice"]), (["TextSoft"], ["Track", "Line"]), (["Text", "TextSoft"], ["Bar"]), (["AccentText"], ["Tool", "ToolOver"]),
        (["OnMenuOver"], ["MenuOver"]), (["OnAccent"], ["Accent", "AccentDown"]), (["OnTop", "OnTopSoft"], ["Top", "TopNew", "TopDown", "TopOver", "TopTab", "TopTabOver"]), (["Text", "TextSoft"], ["TabOn", "TabOver"]), (["OnMark"], ["Mark"]), (["OnChip"], ["Chip"]), (["OnSoft"], ["Soft"]), (["OnGoodBack"], ["GoodBack"]),
        (["OnPanelHead"], ["PanelHead"]), (["OnRail"], ["Rail", "RailOver"]), (["OnButtonMain"], ["ButtonMain", "ButtonMainOver", "ButtonMainDown"]), (["OnPageTab"], ["PageStrip", "TabTrack", "PageTab", "PageTabOver"]), (["OnPageTabOn"], ["PageTabOn"]),
        (["OnGroup"], ["Page", "Panel", "Form", "FormPage"]),
        (["Error"], ["Page", "Row", "Panel", "Soft", "Field", "ErrorBack", "Hover", "Chosen", "ChosenIdle", "Form", "FormPage"]), (["Good"], ["Page", "Row", "Panel", "Soft", "Field", "GoodBack", "Hover", "Chosen", "ChosenIdle"]),
        (["Warning", "Own", "Added", "Changed", "Removed", "Linked"], ["Page", "Row", "Panel", "Soft", "Hover", "Chosen", "ChosenIdle", "Form", "FormPage"]), (["NoteText"], ["Note"]), (["Text"], ["Note"]),
        (["Code", "Number", "Keyword", "String", "Comment", "Digits", "Ours", "Call"], ["Page", "Panel", "CodeRow", "Here", "Selection"]),
    ];

    /// <summary>
    /// What icons and the thin lines of the accent are seen on, and how well at least. They need less than letters do, and a button that is
    /// pressed tells more by its ground than by its icon.
    /// </summary>
    internal static readonly (string[] Inks, string[] Grounds, double Least)[] Sees =
    [
        (["IconInk", "IconAccent", "IconBlue", "IconSoft", "AccentLine"], ["Page", "Row", "Panel", "Head", "Strip", "Tools", "Strap", "Status", "Bar", "MenuBar", "Side", "RowOdd", "Form", "FormPage", "Sheet", "Start", "Card", "PanelHead"], Visible),
        (["IconInk", "IconAccent", "IconBlue", "IconSoft"], ["Popup", "Hover", "Chosen", "ChosenIdle", "MarkIdle", "Tool", "ToolOver"], Visible),
        (["IconInk", "IconBlue", "IconSoft"], ["PageStrip", "PageTab", "PageTabOver", "PageTabOn"], Visible),
        (["IconInk", "IconAccent", "IconBlue", "IconSoft"], ["ToolDown"], 2),
    ];

    /// <summary>All text on a chosen row has the colour for that, whatever its own is: some of it could not be read there otherwise.</summary>
    internal static bool IsStrong(Dictionary<string, Color> colours) => Reads[0].Inks.Any(ink => Contrast(colours[ink], colours["Mark"]) < Readable);

    /// <summary>So has all that stands on the tab of the page that is seen, where that tab is dark.</summary>
    internal bool IsTabStrong(Dictionary<string, Color> colours, bool isDark) => IsStrongTab(colours, SeenIn(colours, isDark));
    private static bool IsStrongTab(Dictionary<string, Color> colours, Func<string, Color[]> seen) => seen("PageTabOn").Any(g => Contrast(colours["Text"], g) < Readable);

    /// <summary>All colours of this theme.</summary>
    internal Dictionary<string, Color> Colours(bool isDark, Color? chosen = null)
    {
        var all = Palette.Base(isDark);
        var own = isDark ? Dark : Light;
        var accent = chosen ?? OwnAccent;
        // Some things are blue whatever the accent is, and so are their icons.
        foreach (var (name, color) in own) all[name] = name == "IconBlue" ? Of(color) : Suit(Of(color), accent);
        // The tints of the usual orange are drawn by hand. All others come from the accent by the same distances.
        if (Id.Length > 0 || accent != Orange) Tint(all, accent, isDark);
        // The icons have the accent in them too. A theme may have a quieter colour for that.
        foreach (var (name, color) in own) if (name == "IconAccent") all[name] = Grounds.Suited(Of(color), OwnAccent, accent);
        // The names of the elements that go with others, where the theme does not say more.
        void Follow(string name, string from) { if (!own.Any(o => o.Name == name)) all[name] = all[from]; }
        if (!isDark && !HasOwnButtons) { Follow("Popup", "Page"); Follow("ButtonEdgeOver", "AccentLine"); Follow("MenuOver", "Hover"); }
        Follow("Focus", "Text");
        Follow("BevelFloor", "BevelLight");
        Follow("OnMenuOver", "Text");
        Follow("Drop", "IconBlue");
        // A list at the side of a window has a frame like all others in such a theme, and only a line at its end otherwise.
        if (Form.HasWells) Follow("SideLine", "EdgeStrong");
        if (HasStrongMark)
        {
            Follow("Mark", "Accent");
            // A chosen row has to be seen on the page, however near its colour is to that of the page.
            for (var i = 0; i < 20 && Contrast(all["Mark"], all["Page"]) < 1.6; i++) all["Mark"] = Mix(all["Mark"], On(all["Page"]), 0.05);
            if (!own.Any(o => o.Name == "OnMark")) all["OnMark"] = On(all["Mark"]);
            if (HasOwnButtons) { Follow("MenuOver", "Mark"); Follow("OnMenuOver", "OnMark"); }
        }
        if (FillsTicks || isDark) { Follow("TickGround", "Accent"); Follow("TickEdge", "AccentLine"); Follow("TickInk", "OnAccent"); }
        if (FillsButtons)
        {
            foreach (var (name, from) in new[] { ("ButtonMain", "Accent"), ("ButtonMainOver", "Accent"), ("ButtonMainDown", "AccentDown"), ("ButtonMainRest", "AccentLine"), ("OnButtonMain", "OnAccent"), ("Opener", "Accent"), ("OpenerInk", "OnAccent") }) Follow(name, from);
        }
        // A box to choose from that lies deep like a field does not light up like a button.
        if (Form.SinksChoice) { Follow("Choice", "Field"); all["ChoiceOver"] = all["ChoiceDown"] = all["Choice"]; }
        Palette.Follow(all);
        var seen = SeenIn(all, isDark);
        foreach (var (inks, grounds) in Reads)
            foreach (var ink in inks)
                if (grounds.SelectMany(seen).Any(g => Contrast(all[ink], g) < Readable)) all[ink] = Clear(all[ink], Reads.Where(r => r.Inks.Contains(ink)).SelectMany(r => r.Grounds).SelectMany(seen));
        // Where the tab that is chosen is dark, all that stands on it has the one colour for that.
        var isTabStrong = IsStrongTab(all, seen);
        foreach (var (inks, grounds, least) in Sees)
            foreach (var ink in inks)
                if (grounds.Where(g => g != "PageTabOn" || !isTabStrong).SelectMany(seen).ToArray() is var on && on.Any(g => Contrast(all[ink], g) < least)) all[ink] = Clear(all[ink], on, least);
        return all;
    }

    /// <summary>What lies under a ground that lets the light through.</summary>
    private static string Below(string ground) => ground switch
    {
        "PageTab" or "PageTabOver" or "PageTabOn" => "TabTrack", "TabTrack" => "PageStrip", "Tool" or "ToolOver" or "ToolDown" => "Tools", "TopNew" or "TopDown" or "TopOver" or "TopTab" or "TopTabOver" or "TabOn" or "TabOver" => "Top", "RailOver" => "Rail",
        "Tools" or "Strap" or "PanelHead" or "PageStrip" or "Rail" or "Side" or "FormPage" => "Sheet", "Top" or "MenuBar" or "Bar" or "Status" or "Sheet" => "Back", "Card" => "Start", _ => "Page"
    };

    /// <summary>The colours behind text for the names of grounds: those of a gradient where text stands, which is never at its ends, with what shines through.</summary>
    internal Func<string, Color[]> SeenIn(Dictionary<string, Color> all, bool isDark)
    {
        var painted = GroundsOf(all, isDark).All;
        var known = new Dictionary<string, Color[]>();
        Color[] Seen(string ground)
        {
            if (known.TryGetValue(ground, out var ready)) return ready;
            var own = painted.TryGetValue(ground, out var brush) ? Middle(brush) : [all[ground]];
            if (own.Any(c => c.A < 255) && Below(ground) != ground) own = [.. Seen(Below(ground)).SelectMany(b => own.Select(c => Mix(b, Color.FromRgb(c.R, c.G, c.B), c.A / 255.0)))];
            return known[ground] = own;
        }
        return Seen;
    }

    /// <summary>The colours of a brush in its middle part.</summary>
    internal static Color[] Middle(Brush? brush)
    {
        switch (brush)
        {
            case SolidColorBrush one: return [one.Color];
            case DrawingBrush { Drawing: DrawingGroup lines }: return [.. lines.Children.OfType<GeometryDrawing>().SelectMany(d => Middle(d.Brush))];
            case GradientBrush way:
                var stops = way.GradientStops.OrderBy(s => s.Offset).ToArray();
                Color At(double at)
                {
                    var after = Array.FindIndex(stops, s => s.Offset >= at);
                    if (after < 0) return stops[^1].Color;
                    if (after == 0) return stops[0].Color;
                    var (a, b) = (stops[after - 1], stops[after]);
                    var part = b.Offset > a.Offset ? (at - a.Offset) / (b.Offset - a.Offset) : 1;
                    return Mix(a.Color, b.Color, part) with { A = (byte)Math.Round(a.Color.A + (b.Color.A - a.Color.A) * part) };
                }
                return [At(0.3), At(0.5), At(0.7)];
            default: return [];
        }
    }

    /// <summary>What this theme has in place of some of its plain colours.</summary>
    internal Grounds GroundsOf(Dictionary<string, Color> colours, bool isDark)
    {
        var made = new Grounds(colours, isDark, c => Suit(c, colours["Accent"]));
        Paint?.Invoke(made);
        made.Follow();
        return made;
    }

    /// <summary>A colour of this theme beside the accent of now. Beside its own one all are as they were mixed.</summary>
    private Color Suit(Color c, Color accent) => IsDyed ? Grounds.Suited(c, OwnAccent, accent, Cools) : c;

    private void Tint(Dictionary<string, Color> all, Color accent, bool isDark)
    {
        var (page, text) = (all["Page"], all["Text"]);
        Color To(Color b, double part) => Mix(accent, b, part);
        all["Accent"] = accent;
        all["OnAccent"] = On(accent);
        all["AccentDown"] = To(On(accent) == Colors.White ? Colors.Black : Colors.White, 0.2);
        // A line of the accent has to be seen on the page, whatever the accent is.
        var line = accent;
        for (var i = 0; i < 25 && Contrast(line, page) < 3.2; i++) line = Mix(line, On(page), 0.06);
        all["AccentLine"] = all["IconAccent"] = line;
        all["AccentOver"] = Mix(line, isDark ? Colors.White : page, 0.14);
        (all["AccentText"], all["Ours"]) = (Mix(line, On(page), 0.2), Mix(line, On(page), 0.1));
        all["AccentDeep"] = Mix(line, On(page), 0.42);
        all["AccentEdge"] = To(page, isDark ? 0.5 : 0.62);
        (all["Strip"], all["Hover"], all["Chosen"], all["CodeRow"]) = isDark ? (To(page, 0.9), Mix(all["Soft"], accent, 0.08), To(page, 0.7), To(page, 0.95)) : (To(page, 0.945), To(page, 0.9), To(page, 0.79), To(page, 0.96));
        all["ChosenIdle"] = Mix(Mix(page, text, 0.07), accent, 0.07);
        // Code is read on what is marked, in many colours.
        for (var part = isDark ? 0.62 : 0.72; part <= 1; part += 0.04)
            if (Contrast(On(page), all["Selection"] = To(page, part)) >= Readable + 0.1) break;
        (all["ButtonEdgeOver"], all["Focus"]) = (HasOwnButtons ? all["ButtonEdgeOver"] : line, text);
        if (!isDark && !HasOwnButtons) (all["ButtonOver"], all["ButtonDown"]) = (all["Hover"], all["Chosen"]);
        if (HasBrightTop && !isDark)
            (all["Top"], all["TopNew"], all["TopDown"]) = On(accent) == Colors.White ? (accent, To(Colors.Black, 0.11), To(Colors.Black, 0.25)) : (accent, To(Colors.White, 0.14), To(Colors.White, 0.34));
        all["OnTop"] = On(all["Top"]);
        all["OnTopSoft"] = Mix(all["OnTop"], all["Top"], 0.2);
        all["TopTab"] = On(all["Top"]) == Colors.White ? Color.FromArgb(0x24, 0, 0, 0) : Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF);
    }

    // ------------------------------------------------------------ all of it

    /// <summary>Puts what is no colour into a dictionary: how round and how deep things are.</summary>
    internal void PutShapes(ResourceDictionary to, double scale)
    {
        var f = Form;
        void Put(string name, object value) => to[Palette.Prefix + name] = value;
        void Round(string name, double by) => Put(name, new CornerRadius(by));
        Letters.PutPlain(to);
        Round("Radius", f.Radius);
        Round("RadiusSmall", f.Small);
        Round("RadiusChoice", f.Choice ?? f.Radius);
        Put("RadiusTab", f.FreesTabs ? new CornerRadius(f.Tab) : new CornerRadius(f.Tab, f.Tab, 0, 0));
        if (f.FreesTabs)
        {
            // There is room below them, and so the bar is higher.
            to[Letters.Top] = Math.Round(44 * scale);
            Put("TopTabRoom", new Thickness(4, 5, 0, 5));
            Put("TopTabEdges", new Thickness(1));
            Put("IsTopTabOpen", false);
        }
        if (f.FreesTabs || f.Window == WindowForm.Lights)
        {
            // The buttons in that bar are as round as the others, and do not fill it from top to bottom.
            Put("TopRoom", new Thickness(1, 6, 1, 6));
            Round("RadiusTop", f.Tool ?? f.Small);
        }
        Round("RadiusPopup", f.Popup);
        Round("RadiusField", f.Field);
        Round("RadiusGroup", Math.Min(f.Radius, 8));
        Round("RadiusBadge", f.Badge);
        Round("RadiusCard", f.Card);
        Round("RadiusSearch", f.Search ?? f.Field);
        Round("RadiusRow", f.Row);
        Round("RadiusItem", f.Row > 0 ? f.Row : f.Small);
        // The rows of a list have to stay away from its corners, or they would lie over them.
        Round("RadiusList", f.Row > 0 && f.RowRoom.Left > 0 ? f.Field : 0);
        // A marked row that goes from one side of a menu to the other has no corners.
        Round("RadiusMenu", f.MenuSide is 0 ? 0 : f.Small);
        Put("RadiusOpener", f.FillsOpener ? new CornerRadius(0, f.Opener ?? f.Small, f.Opener ?? f.Small, 0) : new CornerRadius(f.Opener ?? f.Small));
        Put("OpenerSize", f.OpenerSize);
        // The field that one can type in ends where the button with the arrow begins.
        Put("OpenerWidth", new GridLength(f.OpenerSize + f.OpenerRoom.Left + f.OpenerRoom.Right + (f.OpenerRoom.Left > 0 || f.FillsOpener ? 1 : 0)));
        Put("KnobWide", f.Knob.Wide);
        Put("KnobHigh", f.Knob.High);
        Round("RadiusPanel", f.Panel);
        // Two buttons that belong together are round on the outside only.
        var tool = f.Tool ?? f.Small;
        Round("RadiusTool", tool);
        Put("RadiusToolLeft", new CornerRadius(tool, 0, 0, tool));
        Put("RadiusToolRight", new CornerRadius(0, tool, tool, 0));
        Put("Bevel", f.Bevel);
        Put("BevelThin", f.Thin);
        Put("CastSize", f.Cast);
        Put("CastThin", f.ThinCast ?? f.Cast);
        // The parts of one long button have one shadow, and that is around all of it.
        Put("CastTab", f.HasTrackEdge ? 0.0 : f.Cast);
        Put("SheetCastSize", f.SheetCast);
        // What opens over the window needs room for its shadow, on the sides where it is seen.
        Put("SheetRoom", new Thickness(0, 0, Math.Ceiling(f.SheetCast), Math.Ceiling(f.SheetCast * 1.4)));
        // A bevel takes some of the room of a heading.
        to[Letters.Head] = Math.Round(26 * scale) + 2 * f.Thin;
        Put("IsFlat", !f.RaisesTools);
        Put("IsChoiceSunken", f.SinksChoice);
        Put("RowRoom", f.RowRoom);
        if (f.LensRoom is { } around) Put("LensRoom", around);
        Put("OpenerRoom", f.OpenerRoom);
        Put("OpenerEdges", new Thickness(f.SinksChoice || f.Bevel > 0 ? 1 : 0));
        const string bent = "M 0,1.2 L 1.2,0 L 4,2.8 L 6.8,0 L 8,1.2 L 4,5.2 Z";
        if (f.BendsArrows)
        {
            Put("ArrowUp", Letters.Drawn("M 0,4 L 4,0 L 8,4 L 6.8,5.2 L 4,2.4 L 1.2,5.2 Z"));
            Put("ArrowDown", Letters.Drawn(bent));
            Put("ArrowLeft", Letters.Drawn("M 4,0 L 0,4 L 4,8 L 5.2,6.8 L 2.4,4 L 5.2,1.2 Z"));
            Put("ArrowRight", Letters.Drawn("M 1.2,0 L 0,1.2 L 2.8,4 L 0,6.8 L 1.2,8 L 5.2,4 Z"));
        }
        if (f.InksTitles) Put("GroupHead", new Style(typeof(ContentPresenter)) { Setters = { new Setter(TextElement.ForegroundProperty, new DynamicResourceExtension(Palette.Prefix + "OnGroup")) } });
        var arrows = f.Arrows ?? (f.OpensOver ? "M 0,3.5 L 3,0 L 6,3.5 Z M 0,6.5 L 3,10 L 6,6.5 Z" : f.BendsArrows ? bent : null);
        if (arrows != null) Put("OpenerShape", Letters.Drawn(arrows));
        // A box that one can also type in has the same end as the others, unless only that end is a button.
        object Same(string name) => to[Palette.Prefix + name];
        var choice = f.Choice ?? f.Radius;
        Put("EntryShape", f.EntryArrow is { } arrow ? Letters.Drawn(arrow) : Same("OpenerShape"));
        Put("RadiusEntry", f.PartsEntry ? new CornerRadius(f.Field, choice, choice, f.Field) : Same("RadiusChoice"));
        Put("RadiusEntryOpener", f.PartsEntry ? new CornerRadius(0, choice, choice, 0) : Same("RadiusOpener"));
        Put("EntryOpenerEdges", f.PartsEntry ? new Thickness(1, 0, 0, 0) : Same("OpenerEdges"));
        Put("IsEntrySunken", f.PartsEntry || f.SinksChoice);
        Put("IsBoxSunken", f.SinksBoxes);
        Put("HasStepper", f.HasStepper);
        // The short piece that goes along a bar has no width where there are stripes.
        Put("MovingWide", f.HasStripes ? 0.0 : 60.0);
        Put("Groove", f.Thin > 0 ? 1.0 : 0.0);
        Put("WellEdges", new Thickness(f.HasWells ? 1 : 0));
        Put("SideEdges", f.HasWells ? new Thickness(1) : new Thickness(0, 0, 1, 0));
        Put("FoldForm", f.Fold);
        Put("ThumbEdges", new Thickness(f.HasThumbEdge || f.Bevel > 0 ? 1 : 0));
        var splitter = f.Gap > 0 ? f.Gap : f.Splitter;
        Put("SplitterSize", splitter);
        // A mouse needs a few points to catch it.
        var reach = Math.Min(0, Math.Floor((splitter - 5) / 2));
        Put("SplitterReach", new Thickness(reach, 0, reach, 0));
        Put("SplitterReachAcross", new Thickness(0, reach, 0, reach));
        // Where the panels are sheets there is room around them too, also in a window that has only one.
        Put("PanelRoom", new Thickness(f.Gap, 0, f.Gap, 0));
        Put("FloatRoom", new Thickness(f.Gap));
        Put("RailRoom", new Thickness(f.Gap, 0, 0, 0));
        Put("RailEdges", new Thickness(f.Gap > 0 ? 0 : 1, 0, 0, 0));
        Put("PanelCast", f.PanelCast);
        Put("TrackEdges", new Thickness(f.HasTrackEdge ? 1 : 0));
        Put("WinForm", f.Window);
        Put("HasGel", f.HasGel);
        Put("ScrollSize", f.Scroll);
        Put("ScrollArrow", f.Arrow);
        Round("ScrollRadius", f.ScrollRadius);
        Put("ScrollGap", new Thickness(f.ScrollGap));
        Round("SliderRadius", f.Slider);
        Put("MenuRoom", new Thickness(f.MenuSide ?? f.Menu, f.Menu, f.MenuSide ?? f.Menu, f.Menu));
        var tick = Math.Round(f.Tick * scale);
        Put("TickSize", tick);
        var (shape, thick, room) = f.Mark is { } mark ? (mark.Shape, mark.Thick * scale, new Thickness(mark.Room.Left * scale, mark.Room.Top * scale, mark.Room.Right * scale, mark.Room.Bottom * scale)) : ("M 0.6,4.2 L 3.4,7 L 8.6,0.9", 1.7, new Thickness(1.4));
        Put("TickShape", Letters.Drawn(shape));
        Put("TickThick", thick);
        Put("TickRoom", room);
        Put("IsTickSunken", !f.RaisesTicks);
        var radio = Math.Round((f.RadioSize ?? f.Tick) * scale);
        Put("RadioSize", radio);
        Put("RadioDot", new Thickness(Math.Round(radio * 0.31)));
        Put("RadioForm", f.Radio);
        Put("TabCapSize", f.Cap);
        Put("TabsPlace", f.CentresTabs ? HorizontalAlignment.Center : HorizontalAlignment.Left);
        Put("TabPageRoom", default(Thickness));
        Put("TabPageRoomBelow", default(Thickness));
        if (f.Tabs == TabForm.Sheet)
        {
            // The tab that is seen is higher than the others, and has no line between it and its page.
            Put("IsTabOpen", true);
            Put("TabEdges", new Thickness(1));
            Put("RadiusPage", new CornerRadius(f.Tab, f.Tab, 0, 0));
            Put("StripRoom", new Thickness(4, 2, 4, 0));
            Put("TabRoom", new Thickness(0, 2, 0, 1));
            Put("TabOnRoom", new Thickness(-2, 0, -2, 0));
            Put("TabPadding", new Thickness(10, 4, 10, 4));
        }
        else if (f.Tabs == TabForm.Segment)
        {
            Put("TabEdges", new Thickness(1));
            Round("RadiusPage", Math.Max(0, tool - 1));
            Round("RadiusTrack", tool + 1);
            Put("StripRoom", new Thickness(8, 4, 8, 5));
            Put("TrackRoom", new Thickness(f.HasTrackEdge ? 0 : 1));
            Put("TabRoom", default(Thickness));
            Put("TabOnRoom", default(Thickness));
            Put("TabPadding", new Thickness(11, 3, 11, 3));
            Put("TabsRoom", new Thickness(0, 0, 0, 6));
            Put("TabsRoomBelow", new Thickness(0, 6, 0, 0));
            Put("TabsRoomLeft", new Thickness(0, 0, 6, 0));
            Put("TabsRoomRight", new Thickness(6, 0, 0, 0));
            if (f.JoinsTabs)
            {
                // Each of them ends with the line that is around all, and lies over that where it touches it.
                Put("TabEdges", new Thickness(0, 0, 1, 0));
                Round("RadiusPage", 0);
                Put("TrackRoom", new Thickness(-1));
                Put("IsTrackCut", true);
            }
            if (f.CentresTabs)
            {
                var half = Math.Round((Math.Round(16 * scale) + 7) / 2);
                Put("TabsRoom", new Thickness(0, 0, 0, -half));
                Put("TabsRoomBelow", new Thickness(0, -half, 0, 0));
                Put("TabPageRoom", new Thickness(0, half - 1, 0, 0));
                Put("TabPageRoomBelow", new Thickness(0, 0, 0, half - 1));
            }
        }
        // Beside or below its page a tab does not stand on it. The parts of one long button have thin lines between them there too.
        Put("RadiusTabAside", f.JoinsTabs ? default(CornerRadius) : Same("RadiusItem"));
        Put("TabRoomAside", new Thickness(f.JoinsTabs ? 0 : 1));
        Put("TabEdgesBeside", f.JoinsTabs ? new Thickness(0, 0, 0, 1) : Same("TabEdges"));
        // A sheet and its page are of one piece. All other tabs are buttons that show pages.
        var (page, edge) = f.SinksBoxes ? ("Group", "GroupEdge") : f.Tabs switch { TabForm.Sheet => ("PageTabOn", "PageStripLine"), TabForm.Segment => ("Page", "Edge"), _ => ("Page", "PageStripLine") };
        Put("TabPage", to[Palette.Prefix + page]);
        Put("TabPageEdge", to[Palette.Prefix + edge]);
        if (f.Tabs != TabForm.Sheet) Put("RadiusTabPage", f.Tabs == TabForm.Segment ? new CornerRadius(Math.Min(f.Radius, 8)) : new CornerRadius(0, 0, Math.Min(f.Radius, 8), Math.Min(f.Radius, 8)));
        if (f.RaisesTools)
        {
            // The text stays away from round corners, and two buttons side by side are seen as two.
            Put("ToolPadding", new Thickness(Math.Round(2 + tool * 0.4), 2, Math.Round(2 + tool * 0.4), 2));
            Put("ToolGap", new Thickness(1, 0, 1, 0));
        }
    }

    /// <summary>The colours of the elements in a terminal. Its usual ones are in the theme for terminals.</summary>
    internal static void PutCells(ResourceDictionary to, Dictionary<string, Color> c, bool isUsual)
    {
        if (isUsual) return;
        foreach (var (name, from) in new[]
        {
            ("Bar", "Panel"), ("Popup", "Popup"), ("Field", "Field"), ("FieldFocused", "ChosenIdle"), ("Button", "Soft"), ("Hot", "Hover"), ("Accent", "Chosen"), ("Pressed", "ChosenIdle"), ("SelectedIdle", "ChosenIdle"),
            ("Line", "EdgeOver"), ("Faint", "Faint"), ("Text", "Text"), ("Mark", "AccentText"), ("Groove", "ScrollGround"), ("Thumb", "Thumb")
        })
        {
            var brush = new SolidColorBrush(c[from]);
            brush.Freeze();
            to[new ComponentResourceKey(typeof(Control), "T." + name)] = brush;
        }
    }

    /// <summary>What WPF is told about the system.</summary>
    internal Portable.Look Look(Dictionary<string, Color> c, bool isDark, Taste taste)
    {
        // Our own theme for the elements of WPF takes all of its colours and shapes from here, so nothing of it looks as if it came from elsewhere.
        var look = Usual with { Font = Letters.With(taste.Font, Letters.Usual), FontSize = Math.Round(12 * taste.Scale * 2) / 2, IsLight = !isDark, Own = (Ours, "themes/workbench.normalcolor") };
        var all = new Dictionary<int, int>();
        void Set(int what, Color color) => all[what] = color.R | color.G << 8 | color.B << 16;
        foreach (var (what, name) in new[]
        {
            (0, "ScrollGround"), (4, "Popup"), (5, "Page"), (6, "EdgeStrong"), (7, "Text"), (8, "Text"), (10, "Edge"), (11, "Line"), (12, "Desk"), (13, "Accent"), (14, "OnAccent"), (15, "Panel"), (16, "EdgeStrong"), (17, "Off"), (18, "Text"),
            (20, "BevelLight"), (21, "BevelShade"), (22, "Soft"), (23, "Text"), (24, "Popup"), (26, "AccentText"), (29, "Accent"), (30, "Panel")
        }) Set(what, c[name]);
        foreach (var (what, name) in System) Set(what, c[name]);
        return look with { Colours = all };
    }
}
