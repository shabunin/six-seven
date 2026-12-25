using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace WorkBench.Extended
{
    /// <summary>How the sign looks that opens and closes a row of a tree.</summary>
    internal enum FoldForm { Chevron, Triangle, Box }

    /// <summary>
    /// The names of the fonts, the styles of text and the sizes that grow with it. Markup asks for them as
    /// {DynamicResource Theme.Name}, like for the colours.
    /// </summary>
    internal static class Letters
    {
        /// <summary>The styles of text: Style="{DynamicResource Theme.Heading}".</summary>
        public const string Caption = Palette.Prefix + "Caption", Body = Palette.Prefix + "Body", Strong = Palette.Prefix + "Strong", Heading = Palette.Prefix + "Heading", Title = Palette.Prefix + "Title", CodeText = Palette.Prefix + "CodeText";
        /// <summary>The sizes alone, for what is no plain text.</summary>
        public const string CaptionSize = Caption + ".Size", BodySize = Body + ".Size", HeadingSize = Heading + ".Size", TitleSize = Title + ".Size", CodeSize = CodeText + ".Size";
        /// <summary>The fonts.</summary>
        public const string Font = Palette.Prefix + "Font", CodeFont = Palette.Prefix + "CodeFont";
        /// <summary>How high things are that hold one line of text, and how large the icons beside it are.</summary>
        public const string Row = Palette.Prefix + "RowHeight", Head = Palette.Prefix + "HeadHeight", Bar = Palette.Prefix + "BarHeight", Top = Palette.Prefix + "TopHeight", LineHeight = Palette.Prefix + "LineHeight", Scale = Palette.Prefix + "Scale";

        /// <summary>The corners: of small buttons, fields, cards, tabs, and of the ground behind a number.</summary>
        public const string Small = Palette.Prefix + "RadiusSmall", Rounded = Palette.Prefix + "RadiusField", Card = Palette.Prefix + "RadiusCard", Tab = Palette.Prefix + "RadiusTab", Badge = Palette.Prefix + "RadiusBadge";

        /// <summary>The fonts for the interface, from Windows, macOS and Linux. The first that is there is taken, and the next ones for letters that it lacks.</summary>
        public const string Usual = "Segoe UI, Helvetica Neue, Open Sans, Noto Sans, Inter, Ubuntu, Cantarell, DejaVu Sans, Liberation Sans, Arial";
        /// <summary>The fonts of one width, for code, telegrams and hex.</summary>
        public const string UsualCode = "Cascadia Code, Cascadia Mono, JetBrains Mono, Source Code Pro, Adwaita Mono, Consolas, SF Mono, Menlo, Noto Sans Mono, DejaVu Sans Mono, Liberation Mono, Courier New";

        /// <summary>A font that the user has chosen comes before the usual ones: they help out where it has no letter.</summary>
        public static string With(string chosen, string usual) { return string.IsNullOrWhiteSpace(chosen) ? usual : chosen + ", " + usual; }

        /// <summary>The names for depth, for the corners and for the room of things, as flat as in a program without themes.</summary>
        public static void PutPlain(ResourceDictionary to)
        {
            void Put(string name, object value) { to[Palette.Prefix + name] = value; }
            foreach (var name in new[] { "Bevel", "BevelThin", "Groove", "CastSize", "CastThin", "CastTab", "SheetCastSize", "PanelCast", "TabCapSize" }) Put(name, 0.0);
            foreach (var name in new[] { "Radius", "RadiusChoice", "RadiusPopup", "RadiusGroup", "RadiusPanel", "RadiusTrack", "RadiusPage", "RadiusRow", "RadiusMenu", "RadiusTop", "RadiusList", "RadiusTabPage", "ScrollRadius" }) Put(name, new CornerRadius(0));
            foreach (var name in new[] { "RadiusTool", "RadiusToolLeft", "RadiusToolRight", "RadiusOpener" }) Put(name, new CornerRadius(2));
            Put("RadiusSearch", new CornerRadius(3));
            Put("LensRoom", new Thickness(8, 0, 2, 0));
            Put("RadiusItem", new CornerRadius(2));
            foreach (var name in new[] { "WellEdges", "RowRoom", "TrackRoom", "StripRoom", "OpenerRoom", "OpenerEdges", "ThumbEdges", "SheetRoom", "PanelRoom", "FloatRoom", "RailRoom", "TrackEdges", "TopRoom", "SplitterReach", "SplitterReachAcross" }) Put(name, new Thickness(0));
            Put("SideEdges", new Thickness(0, 0, 1, 0));
            Put("RailEdges", new Thickness(1, 0, 0, 0));
            // The tab of a view stands on what is below it.
            Put("TopTabRoom", new Thickness(3, 5, 0, 0));
            Put("TopTabEdges", new Thickness(1, 1, 1, 0));
            Put("IsTopTabOpen", true);
            Put("SplitterSize", 4.0);
            Put("FoldForm", FoldForm.Chevron);
            Put("ButtonRoom", new Thickness(9, 2, 9, 3));
            Put("OpenerSize", 18.0);
            Put("OpenerWidth", new GridLength(18));
            Put("KnobWide", 12.0);
            Put("KnobHigh", 18.0);
            Put("OpenerShape", Drawn("M 0,0 L 3.5,4 L 7,0 Z"));
            // The title of a box around things that belong together has the ink of the box.
            Put("GroupHead", new Style(typeof(ContentPresenter)));
            // The arrows at the ends of a scroll bar.
            foreach (var (name, arrow) in new[] { ("ArrowUp", "M 0,4 L 3.5,0 L 7,4 Z"), ("ArrowDown", "M 0,0 L 3.5,4 L 7,0 Z"), ("ArrowLeft", "M 4,0 L 0,3.5 L 4,7 Z"), ("ArrowRight", "M 0,0 L 4,3.5 L 0,7 Z") }) Put(name, Drawn(arrow));
            // The buttons of a toolbar show their edges only under the mouse, and a tab has a line below it.
            Put("IsFlat", true);
            Put("IsChoiceSunken", false);
            Put("IsTabOpen", false);
            // The tab of the page that is seen is a part of the track and has the corners of that, and it is so dark that it needs an ink of its own.
            Put("IsTrackCut", false);
            Put("IsTabStrong", false);
            // The two arrows beside a number are one round button, a little away from the field.
            Put("HasStepper", false);
            Put("TabEdges", new Thickness(0, 0, 0, 2));
            Put("TabRoom", new Thickness(0, 0, 2, 1));
            Put("TabOnRoom", new Thickness(0, 0, 2, 1));
            Put("TabPadding", new Thickness(11, 6, 11, 6));
            // The tabs of WPF's own elements stand over the frame of their page, on whatever side they are.
            Put("TabsRoom", new Thickness(2, 2, 2, -1));
            Put("TabsRoomBelow", new Thickness(2, 0, 2, 2));
            Put("TabsRoomLeft", new Thickness(2, 2, 0, 2));
            Put("TabsRoomRight", new Thickness(0, 2, 2, 2));
            Put("ToolPadding", new Thickness(2));
            Put("ToolGap", new Thickness(0));
        }

        /// <summary>A shape as markup writes it.</summary>
        public static Geometry Drawn(string shape)
        {
            var g = Geometry.Parse(shape);
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        /// <summary>Puts all of it into a dictionary. A scale of 1 is the normal size of the text. The styles ask for their sizes by the names, or by the keys that are made of them.</summary>
        public static void Put(ResourceDictionary to, double scale = 1, string font = "", string code = "", Func<string, object>? by = null)
        {
            to[Font] = new FontFamily(With(font, Usual));
            to[CodeFont] = new FontFamily(With(code, UsualCode));
            to[Scale] = scale;
            // How round things are, as long as no theme says more.
            to[Small] = new CornerRadius(2);
            to[Rounded] = new CornerRadius(3);
            to[Card] = new CornerRadius(4);
            to[Tab] = new CornerRadius(4, 4, 0, 0);
            to[Badge] = new CornerRadius(8);
            PutPlain(to);
            foreach (var (name, size) in new[] { (CaptionSize, 11.0), (BodySize, 12.0), (HeadingSize, 14.0), (TitleSize, 17.0), (CodeSize, 12.5) })
                to[name] = Math.Round(size * scale * 2) / 2;
            foreach (var (name, size) in new[] { (Row, 24.0), (Head, 26.0), (Bar, 32.0), (Top, 38.0), (LineHeight, 16.0) })
                to[name] = Math.Round(size * scale);
            Style Text(string name, string size, FontWeight? weight = null, string family = "")
            {
                var s = new Style(typeof(TextBlock));
                s.Setters.Add(new Setter(TextElement.FontSizeProperty, new DynamicResourceExtension(by == null ? size : by(size))));
                if (weight != null) s.Setters.Add(new Setter(TextElement.FontWeightProperty, weight.Value));
                if (family.Length > 0) s.Setters.Add(new Setter(TextElement.FontFamilyProperty, new DynamicResourceExtension(by == null ? family : by(family))));
                to[name] = s;
                return s;
            }
            Text(Caption, CaptionSize);
            Text(Body, BodySize);
            Text(Strong, BodySize, FontWeights.SemiBold);
            Text(Heading, HeadingSize, FontWeights.SemiBold);
            Text(Title, TitleSize, FontWeights.SemiBold);
            Text(CodeText, CodeSize, null, CodeFont);
        }
    }
}
