using System.Windows;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>How deep, bright and shaded all frames are now. A theme has one of these for every <see cref="Relief"/>.</summary>
public sealed class Edges
{
    /// <summary>How wide the bevel is. 0 for a theme that has flat things.</summary>
    public double Bevel { get; set; }
    /// <summary>The sides of a bevel that are in the light, and those in the shade.</summary>
    public Brush? Light { get; set; }
    public Brush? Shade { get; set; }
    /// <summary>The lower sides of what is sunken, which have to be seen beside its ground. The light of the bevel where there is none.</summary>
    public Brush? Floor { get; set; }
    /// <summary>The outer line of the shaded sides, for a bevel of two lines. Null where the whole bevel has one colour.</summary>
    public Brush? Dark { get; set; }
    /// <summary>The line around the bevel of the button that Enter presses.</summary>
    public Brush? Rim { get; set; }

    // What a theme without bevels has to show that something is raised or sunken.
    /// <summary>The light on what is raised: a line inside its edge, and on a bar a line at its top.</summary>
    public Brush? Glow { get; set; }
    /// <summary>The shadow in what is sunken.</summary>
    public Brush? Dip { get; set; }
    /// <summary>The shadow around what is raised, and how far it goes.</summary>
    public Brush? Cast { get; set; }
    public double CastSize { get; set; }
    /// <summary>The same for what lies over a window, such as a menu.</summary>
    public Brush? FloatCast { get; set; }
    public double FloatCastSize { get; set; }
    /// <summary>The shine around what has the keyboard.</summary>
    public Brush? Ring { get; set; }

    /// <summary>Takes them from the names of a theme.</summary>
    internal static Edges From(ResourceDictionary names)
    {
        Brush? Of(string name) { return names[Palette.Prefix + name] as Brush; }
        double Size(string name) { return names[Palette.Prefix + name] is double size ? size : 0; }
        return new Edges
        {
            Bevel = Size("Bevel"), Light = Of("BevelLight"), Shade = Of("BevelShade"), Floor = Of("BevelFloor"), Dark = Of("BevelDark"), Rim = Of("Rim"),
            Glow = Of("Glow"), Dip = Of("Dip"), Cast = Of("Cast"), CastSize = Size("CastSize"), FloatCast = Of("FloatCast"), FloatCastSize = Size("SheetCastSize"), Ring = Of("Ring")
        };
    }
}
