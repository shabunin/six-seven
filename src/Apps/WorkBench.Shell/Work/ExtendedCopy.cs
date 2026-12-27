using System.Globalization;
using System.Text.RegularExpressions;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>What has settings of its own in an extended copy: a page of the window each.</summary>
public enum CopyLevel { Areas, Lines, Segments, Devices, Associations, MainGroups, MiddleGroups, SubGroups, BuildingParts, Trades }

/// <summary>What the copies have: nothing, the same as the originals, or something of their own.</summary>
public enum CopyMode { Lose, Keep, Create }

/// <summary>Which address a copy wants.</summary>
public enum CopyAddress { FillUp, Append, StartWith, Fixed, Offset }

public enum CopyRenaming { None, ReplaceText, RegularExpression }
public enum CopyExtension { None, Prefix, Suffix }

/// <summary>What is counted in an automatic extension: A, B, C or 1, 2, 3 or 1., 2., 3.</summary>
public enum CopySeries { Letters, Numbers, NumbersWithPoint }

/// <summary>The settings of one page.</summary>
internal sealed partial class CopyRule
{
    public CopyMode Mode { get; set; } = CopyMode.Create;
    public CopyAddress Address { get; set; } = CopyAddress.Offset;
    /// <summary>The number that Start With and Fixed want, or how far Offset goes.</summary>
    public int Number { get; set; }
    /// <summary>A group that is there already is filled further, and not avoided.</summary>
    public bool Reuses { get; set; }
    public CopyRenaming Renaming { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public CopyExtension Extension { get; set; }
    public bool IsAutomatic { get; set; }
    public string Text { get; set; } = "";
    public CopySeries Series { get; set; } = CopySeries.Numbers;
    /// <summary>Where the series begins; empty for its own first one.</summary>
    public string Start { get; set; } = "";
    /// <summary>The series begins anew in everything that the parts are in.</summary>
    public bool StartsOver { get; set; } = true;

    /// <summary>The name of a copy.</summary>
    /// <param name="copy">The number of the copy. {n} stands for it in what is written, and {n+10} and {n:00} are made from it.</param>
    /// <param name="index">Which one of its kind it is, from 0 on.</param>
    public string Named(string name, int copy, int index) => Extension == CopyExtension.None ? Renamed(name, copy) : (IsAutomatic ? Member(index) : Filled(Text, copy)) is var more && Extension == CopyExtension.Prefix ? more + Renamed(name, copy) : Renamed(name, copy) + more;

    public string Renamed(string name, int copy)
    {
        if (Renaming == CopyRenaming.None || From.Length == 0) return name;
        if (Renaming == CopyRenaming.ReplaceText) return name.Replace(Filled(From, copy), Filled(To, copy), StringComparison.Ordinal);
        try { return Regex.Replace(name, From, Filled(To, copy), RegexOptions.None, TimeSpan.FromSeconds(1)); }
        catch (RegexParseException e) { throw new ValueException($"“{From}” is not a valid regular expression: {e.Message}"); }
        catch (RegexMatchTimeoutException) { throw new ValueException($"Timeout of the regular expression “{From}”."); }
    }

    private static string Filled(string text, int copy) => Number_().Replace(text, m =>
        (copy + (m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0)).ToString(m.Groups[2].Success ? m.Groups[2].Value : "0", CultureInfo.InvariantCulture));

    [GeneratedRegex(@"\{n([+-]\d{1,6})?(?::(0+))?\}")] private static partial Regex Number_();

    /// <summary>One of the series.</summary>
    public string Member(int index)
    {
        var start = Start.Trim();
        if (Series != CopySeries.Letters)
        {
            var first = 1;
            if (start.Length > 0 && !int.TryParse(start.TrimEnd('.'), NumberStyles.None, CultureInfo.InvariantCulture, out first)) throw new ValueException($"“{start}” is not a valid start number.");
            // 01 goes on with 02.
            return (first + index).ToString(new string('0', Math.Max(1, start.TrimEnd('.').Length)), CultureInfo.InvariantCulture) + (Series == CopySeries.NumbersWithPoint ? "." : "");
        }
        if (start.Any(c => !char.IsAsciiLetter(c)) || start.Length > 4) throw new ValueException($"“{start}” is not a valid start letter.");
        // Z is followed by AA.
        var n = start.Length == 0 ? 1 : start.ToUpperInvariant().Aggregate(0, (sum, c) => sum * 26 + c - 'A' + 1);
        var text = "";
        for (n += index; n > 0; n = (n - 1) / 26) text = (char)('A' + (n - 1) % 26) + text;
        return start.Length > 0 && char.IsAsciiLetterLower(start[0]) ? text.ToLowerInvariant() : text;
    }
}

/// <summary>
/// Many copies at once of areas, lines, segments, devices, groups, parts of buildings or trades. There are settings
/// for each level of what is copied: which addresses it gets, and which names. All of it is worked out as a plan
/// first, which can be looked at, and then made in one step.
/// </summary>
internal sealed class ExtendedCopy
{
    private readonly Dictionary<CopyLevel, CopyRule> _rules = [];

    /// <param name="target">Where the copies go; null for a place beside the originals.</param>
    public ExtendedCopy(IReadOnlyList<DomObject> sources, object? target = null)
    {
        // What lies in something else that is copied comes with it.
        Sources = [.. sources.Where(s => !sources.Any(o => o != s && s.Element().Ancestors().Contains(o.Element())))];
        Target = target;
        if (Sources.Count == 0 || !Sources.All(CanCopy)) throw new ValueException("Nothing to copy.");
        foreach (var level in Enum.GetValues<CopyLevel>()) _rules[level] = new() { Mode = level is CopyLevel.Associations or CopyLevel.Segments or CopyLevel.MainGroups or CopyLevel.MiddleGroups or CopyLevel.BuildingParts or CopyLevel.Trades ? CopyMode.Keep : CopyMode.Create };
    }

    public static bool CanCopy(DomObject o) => !(o is Segment s && s.Element().Name.LocalName != "Segment") && o is Area or Line or Segment or Device or GroupRange or GroupAddress or BuildingPart or BuildingFunction or Trade;

    public IReadOnlyList<DomObject> Sources { get; }
    public object? Target { get; set; }
    public int Count { get; set; } = 1;
    /// <summary>Addresses that are marked as central stay the same even when others are made anew.</summary>
    public bool KeepsCentral { get; set; } = true;
    public CopyRule this[CopyLevel level] => _rules[level];

    internal ProjectWorkspace Model => Sources[0].Workspace();
    internal Installation Installation => Workbench.InstallationOf(Sources[0], Model);
    internal GroupAddressStyle Style => Model.Project.GroupAddressStyle;

    // ------------------------------------------------------------ pages

    private bool Has<T>() => Sources.Any(s => s is T);
    private bool HasSegments => Model.File.SchemaVersion >= 21;
    private bool IsTopology => Has<Area>() || Has<Line>() || Has<Segment>();
    private bool IsBuilding => Has<BuildingPart>() || Has<BuildingFunction>();
    private bool IsGroups => Has<GroupRange>() || Has<GroupAddress>();
    private bool IsMain => Sources.Any(s => s is GroupRange { ParentRange: null });
    internal BuildingPart? TargetRoom => Target is BuildingPart or BuildingFunction ? Workbench.Near<BuildingPart>(Target) : null;
    internal Trade? TargetTrade => Target as Trade;

    /// <summary>The pages that there are now, in their order.</summary>
    public IReadOnlyList<CopyLevel> Pages
    {
        get
        {
            var all = new List<CopyLevel>();
            void If(bool there, CopyLevel level) { if (there && !all.Contains(level)) all.Add(level); }
            void Groups(bool main, bool middle) { If(main, CopyLevel.MainGroups); If(middle && Style == GroupAddressStyle.ThreeLevel, CopyLevel.MiddleGroups); all.Add(CopyLevel.SubGroups); }
            If(IsBuilding, CopyLevel.BuildingParts);
            If(Has<Trade>(), CopyLevel.Trades);
            If(Has<Area>(), CopyLevel.Areas);
            If(Has<Area>() || Has<Line>(), CopyLevel.Lines);
            If(HasSegments && (IsTopology || Has<Device>() && Target is Line or Segment), CopyLevel.Segments);
            if (IsTopology || IsBuilding || Has<Device>() || Has<Trade>())
            {
                all.Add(CopyLevel.Devices);
                all.Add(CopyLevel.Associations);
                if (this[CopyLevel.Associations].Mode == CopyMode.Create) Groups(true, true);
                If(TargetRoom == null || !Has<Device>(), CopyLevel.BuildingParts);
                If(TargetTrade == null || !Has<Device>(), CopyLevel.Trades);
            }
            else Groups(IsMain, Has<GroupRange>());
            return all;
        }
    }

    /// <summary>What can be chosen at the top of a page.</summary>
    public IReadOnlyList<CopyMode> ModesOf(CopyLevel level) => level switch
    {
        CopyLevel.Segments when !IsTopology => [CopyMode.Keep, CopyMode.Create],
        CopyLevel.Devices when IsBuilding || Has<Trade>() => [CopyMode.Lose, CopyMode.Create],
        CopyLevel.Associations => [CopyMode.Lose, CopyMode.Keep, CopyMode.Create],
        CopyLevel.MainGroups when !IsGroups => [CopyMode.Keep, CopyMode.Create],
        // A new main group has none of the old middle groups.
        CopyLevel.MiddleGroups when !IsGroups => ModeOf(CopyLevel.MainGroups) == CopyMode.Create ? [CopyMode.Create] : [CopyMode.Keep, CopyMode.Create],
        CopyLevel.BuildingParts when !IsBuilding => [CopyMode.Lose, CopyMode.Keep, CopyMode.Create],
        CopyLevel.Trades when !Has<Trade>() => [CopyMode.Lose, CopyMode.Keep],
        _ => [CopyMode.Create],
    };

    /// <summary>What holds now. Where there is nothing to choose, it is that.</summary>
    public CopyMode ModeOf(CopyLevel level) => ModesOf(level) is var all && all.Contains(this[level].Mode) ? this[level].Mode : all[^1];

    public string NameOf(CopyLevel level) => level switch
    {
        CopyLevel.MainGroups when Style == GroupAddressStyle.Free => "Group Ranges",
        CopyLevel.SubGroups when Style == GroupAddressStyle.Free => "Group Addresses",
        CopyLevel.MainGroups => "Main Groups",
        CopyLevel.MiddleGroups => "Middle Groups",
        CopyLevel.SubGroups => "Sub Groups",
        CopyLevel.BuildingParts => "Building Parts",
        _ => level.ToString(),
    };

    public static bool HasAddress(CopyLevel level) => level is CopyLevel.Areas or CopyLevel.Lines or CopyLevel.Devices or CopyLevel.MainGroups or CopyLevel.MiddleGroups or CopyLevel.SubGroups;
    public static bool HasNames(CopyLevel level) => level != CopyLevel.Associations;
    public static bool CanReuse(CopyLevel level) => level is CopyLevel.MainGroups or CopyLevel.MiddleGroups;

    /// <summary>The highest number that an address of a level can have.</summary>
    public int MostOf(CopyLevel level) => level switch
    {
        CopyLevel.Areas or CopyLevel.Lines => 15,
        CopyLevel.MainGroups => Style == GroupAddressStyle.Free ? 65535 : 31,
        CopyLevel.MiddleGroups => 7,
        CopyLevel.SubGroups when Style != GroupAddressStyle.ThreeLevel => Style == GroupAddressStyle.Free ? 65535 : 2047,
        _ => 255,
    };

    /// <summary>What a series can start over in; nothing for the level that the copies themselves are counted on.</summary>
    public string? StartsOverIn(CopyLevel level) => level switch
    {
        CopyLevel.Lines => Has<Area>() ? "area" : null,
        CopyLevel.Segments => Has<Area>() || Has<Line>() ? "line" : null,
        CopyLevel.Devices => Has<Device>() ? null : "line",
        CopyLevel.MiddleGroups => (IsGroups ? IsMain : ModeOf(CopyLevel.MainGroups) == CopyMode.Create) ? "main group" : null,
        CopyLevel.SubGroups => !(IsGroups ? Has<GroupRange>() : ModeOf(Style == GroupAddressStyle.ThreeLevel ? CopyLevel.MiddleGroups : CopyLevel.MainGroups) == CopyMode.Create) ? null
            : Style switch { GroupAddressStyle.ThreeLevel => "middle group", GroupAddressStyle.TwoLevel => "main group", _ => "group range" },
        CopyLevel.BuildingParts => "building part",
        CopyLevel.Trades when Has<Trade>() => "trade",
        _ => null,
    };

    // ------------------------------------------------------------ making

    /// <summary>What will be made, without making it.</summary>
    /// <exception cref="ValueException">It cannot be done like that.</exception>
    public CopyPlan Plan()
    {
        if (Count is < 1 or > 1000) throw new ValueException("The number of copies must be between 1 and 1000.");
        if (Target != null && !Workbench.CanPaste(Sources, Target)) throw new ValueException("The copies cannot be inserted here.");
        return new(this);
    }

    /// <returns>The copies of what was chosen, without what came along with it.</returns>
    public IReadOnlyList<DomObject> Make()
    {
        var plan = Plan();
        return Sources[0].Edit("Extended copy", plan.Make);
    }
}
