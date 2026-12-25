using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

// The steps of the quick menu that bring something new into the project: a device from the catalog, and all else by its name.
public sealed partial class ProjectView
{
    /// <summary>Opens the quick menu right at a step, for what was begun with a menu, a key or a button.</summary>
    private void ShowStep(Func<QuickStep> step) => Begin(QuickIn(Keyboard.FocusedElement as DependencyObject), step);

    /// <summary>The groups of a step that has to do with some things. Somebody else may have deleted them meanwhile, and then it says so.</summary>
    private Func<IEnumerable<QuickGroup>> With(IReadOnlyList<DomObject> things, Func<IEnumerable<QuickGroup>> groups) => () =>
        things.All(IsThere) ? groups() : [new("", [new QuickLine(things.Count == 1 ? "It is not there any more." : "Not all of them are there any more.") { IsText = true }])];
    private Func<IEnumerable<QuickGroup>> With(object? target, Func<IEnumerable<QuickGroup>> groups) => With(target is DomObject o ? new[] { o } : [], groups);

    /// <summary>All things of some kinds that are in the project, to choose one of them.</summary>
    /// <param name="isLater">These come after the others.</param>
    private QuickGroup AllOf(string name, Thing kinds, Func<DomObject, QuickLine> line, Func<DomObject, bool>? fits = null, Func<DomObject, bool>? isLater = null)
    {
        var (things, words) = Shelved(kinds, fits);
        if (isLater == null) return new(name, words, i => line(things[i]));
        int[] order = [.. Enumerable.Range(0, things.Count).OrderBy(i => isLater(things[i]))];
        return new(name, [.. order.Select(i => words[i])], i => line(things[order[i]]));
    }

    /// <summary>The things of some kinds with their words, in the order of the tree.</summary>
    private (List<DomObject> Things, List<Words> Words) Shelved(Thing kinds, Func<DomObject, bool>? fits = null)
    {
        var (things, words) = (new List<DomObject>(), new List<Words>());
        foreach (var (kind, shelf) in Shelves)
        {
            if ((kinds & kind) == Thing.None || Words?[shelf] is not { } all) continue;
            for (var i = 0; i < all.Things.Count; i++)
                if ((Chosen.KindOf(all.Things[i]) & kinds) != Thing.None && IsThere(all.Things[i]) && fits?.Invoke(all.Things[i]) != false) { things.Add(all.Things[i]); words.Add(all.Words[i]); }
        }
        return (things, words);
    }

    private static readonly (Thing Kinds, ShelfOf Shelf)[] Shelves =
    [
        (Thing.Area | Thing.Line | Thing.Segment, ShelfOf.Lines), (Thing.Groups, ShelfOf.Ranges), (Thing.BuildingPart | Thing.Function | Thing.Trade, ShelfOf.Buildings),
        (Thing.Device, ShelfOf.Devices), (Thing.GroupAddress, ShelfOf.GroupAddresses), (Thing.GroupObject, ShelfOf.GroupObjects),
    ];

    /// <summary>A thing of the project that something is done with when it is chosen.</summary>
    private static QuickLine LineTo(DomObject o, Action act) => new(TitleOf(o), act) { Icon = IconOf(o), Details = DetailsOf(o) };
    /// <summary>A thing of the project that leads to the next question.</summary>
    private static QuickLine LineTo(DomObject o, Func<QuickStep> next) => new(TitleOf(o)) { Icon = IconOf(o), Details = DetailsOf(o), Next = next };

    [GeneratedRegex(@"^\s*(\d{1,4}) ?[xXхХ×](?:\s+|$)")]
    private static partial Regex Times();

    /// <summary>Takes "3x" off the text before it is searched. A space has to follow, for "8x16a" is the name of a product.</summary>
    internal static (int Count, string Text) Several(string text) =>
        Times().Match(text) is { Success: true } m && int.Parse(m.Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture) is > 0 and var n ? (n, text[m.Length..]) : (1, text);

    // ------------------------------------------------------------ the products

    /// <summary>The products of the project, the devices that the user keeps as templates, and all others of the product databases. None is there twice.</summary>
    private sealed record Offer(Products Own, IReadOnlyList<CatalogEntry> Templates, Products Library)
    {
        public Products Kept { get; } = new(Templates, [.. Templates.Select(Products.WordsOf)]);
        public Products Others { get; } = Library.Without(Own.All.Select(e => e.Id).ToHashSet());
        public Products All => field ??= Own + Kept + Others;
    }
    private Offer? _offer;
    private Task<Products>? _products;
    private bool _isLibraryRead;

    /// <summary>All that can be added. The product databases follow a little later when there are very many products in them.</summary>
    private Offer Offered
    {
        get
        {
            var library = Products.Of(_library.Entries);
            if (!library.IsCompleted && _products != library) library.ContinueWith(_ => Dispatcher.BeginInvoke(ShowWords), TaskScheduler.Default);
            _products = library;
            // While other files are read, those that were known stay.
            var (own, known) = (Words?.Products ?? Products.None, library.IsCompletedSuccessfully ? library.Result : _offer?.Library ?? Products.None);
            CatalogEntry[] templates = [.. _templates.All.Select(t => t.Entry)];
            return _offer is { } offer && offer.Own == own && offer.Library == known && offer.Templates.SequenceEqual(templates) ? offer : _offer = new(own, templates, known);
        }
    }

    /// <summary>There may be new files at the places of the product databases. That is looked at once, when somebody wants a product.</summary>
    private void ReadLibrary()
    {
        if (_isLibraryRead) return;
        _isLibraryRead = true;
        _library.Changed += _ => Dispatcher.BeginInvoke(ShowWords);
        if (_library.Places.Count > 0) _ = _library.Refresh();
    }

    /// <summary>Products, each with a line that adds it.</summary>
    private QuickGroup ProductsOf(string name, Products some, Func<CatalogEntry, QuickLine> line) => new(name, some.Words, i => line(some.All[i])) { Does = "add it" };

    /// <param name="count">How many are wanted. It is asked when they are added, for one may type it after the line was made.</param>
    /// <param name="from">The first address that is wanted, as its last part, or 0.</param>
    private QuickLine LineOf(CatalogEntry e, object? target, Func<int>? count = null, int from = 0)
    {
        var line = LineOf(e, () => AddProduct(e, count?.Invoke() ?? 1, target, from));
        line.Next = () => ProductStep(e, target, count?.Invoke() ?? 1, from);
        return line;
    }

    /// <summary>A product that something is done with when it is chosen.</summary>
    private QuickLine LineOf(CatalogEntry e, Action act) => new(e.Name, act)
    {
        Icon = Icons.Device,
        // The user has given a template its name, so the product is told too.
        Details = Join(e.Manufacturer, DeviceTemplate.Is(e) ? e.Product : null, e.OrderNumber, e.Program, e.Medium is "TP" ? null : e.Medium, e.IsSecure ? "Data Secure" : null, DeviceTemplate.Is(e) ? e.Description : null),
        Note = DeviceTemplate.Is(e) ? "template" : Words?.Counts.GetValueOrDefault(e.Id) switch { > 1 and var n => $"{n} devices", 1 => "1 device", _ => null },
    };

    private void AddProduct(CatalogEntry e, int count, object? target, int from = 0)
    {
        SetOverview(false);
        Try(() =>
        {
            if (count > 255) throw new ValueException("A line has room for 255 devices.");
            var made = AddDevices(e, count, target, from);
            if (!DeviceTemplate.Is(e)) _library.NoteUse(e.Id);
            ShowMade(made);
        });
    }

    /// <summary>Shows a product where all of them are.</summary>
    private void ShowProduct(CatalogEntry e)
    {
        ShowCatalog(this, new());
        (_model == null ? Catalog : ActivePanel?.Catalog)?.Show(e);
    }

    // ------------------------------------------------------------ add a device

    /// <summary>Asks for the product of a new device.</summary>
    /// <param name="target">Where it goes: a line, a room, or what is chosen now.</param>
    /// <param name="from">The first address that is wanted, as its last part, or 0.</param>
    /// <param name="text">What is looked for at once.</param>
    private QuickStep DeviceStep(object? target, int from = 0, string text = "")
    {
        if (LineAt(target) is not { } line)
            return new("Add device", [new("Lines", [new QuickLine("The project has no line for a device yet") { Icon = Icons.Add, Details = "Add one", Next = () => AddStep(Forms.Adding.Single(a => a?.Makes == Thing.Line)!, target) }])]);
        var (count, adding) = (1, new List<QuickGroup>());
        var place = target is BuildingPart or Trade ? $"{Chosen.NameOf((DomObject)target)} ({line.AddressString})" : Chosen.NameOf(line.Segments.Count > 1 && Workbench.Near<Segment>(target) is { } s ? s : line);
        // Somebody else may delete the line, or the room, while one still looks for the product.
        DomObject[] places = target is DomObject o && o != line ? [o, line] : [line];
        return new(from > 0 ? $"Add device {line.AddressString}.{from}" : $"Add device to {place}", With(places, () =>
        {
            ReadLibrary();
            var offer = Offered;
            QuickLine One(CatalogEntry e) => LineOf(e, target, () => count, from);
            adding = [ProductsOf("In this project", offer.Own, One), ProductsOf("Used before", offer.Others.Only(_library.Used), One), ProductsOf("Device templates", offer.Kept, One), ProductsOf("Catalog", offer.Others, One)];
            adding[1].When = QuickWhen.Empty;
            return
            [
                .. adding,
                DevicePlaces("Somewhere else", target, p => LineTo(p, () => DeviceStep(p)), QuickWhen.Typed),
                new("Products", MoreProducts) { When = offer.All.All.Count == 0 ? QuickWhen.Always : QuickWhen.Nothing },
            ];
        }))
        {
            Hint = "Which product: its name, order number or maker", Text = text, Help = "3x …  three of them",
            Reads = typed =>
            {
                (count, var rest) = Several(typed);
                // One sees which address it will be before it is there.
                var next = IsThere(line) ? Workbench.NextAddress(line, Math.Max(1, from)) : null;
                foreach (var g in adding) g.Does = next == null ? "add it" : count == 1 ? $"add as {next}" : $"add {count}, from {next}";
                return rest;
            },
        };
    }

    /// <summary>The line that a device would come to, or null when there is none yet.</summary>
    private Line? LineAt(object? target)
    {
        try { return _model != null && Workbench.LineFor(target, _model) is var line && IsThere(line) ? line : null; }
        catch (ValueException) { return null; }
    }

    /// <summary>All places that a device can go to, but for the one that it goes to anyway.</summary>
    private QuickGroup DevicePlaces(string name, object? but, Func<DomObject, QuickLine> line, QuickWhen when)
    {
        var group = AllOf(name, Thing.Line | Thing.Segment | Thing.BuildingPart | Thing.Trade, line, o => o != but);
        (group.When, group.Weight, group.Does) = (when, 0.6, "add it there");
        return group;
    }

    /// <summary>What else can be done with a product: it can be added somewhere else.</summary>
    private QuickStep ProductStep(CatalogEntry e, object? target, int count = 1, int from = 0) => new(e.Name, With(target, () =>
    {
        var line = LineAt(target);
        var one = count == 1 ? "" : $"{count} ";
        QuickLine[] here = line == null ? [] : [new($"Add {one}to {Chosen.NameOf(target as BuildingPart ?? target as Trade ?? (DomObject)line)}", () => AddProduct(e, count, target, from)) { Icon = Icons.Add, Details = Workbench.NextAddress(line, Math.Max(1, from)) is { } next ? $"as {next}{(count == 1 ? "" : " and so on")}" : null }];
        return
        [
            new("Product", [.. here, new("Show it in the catalog", () => ShowProduct(e)) { Icon = Icons.Catalog }]) { Does = "do it" },
            .. _model == null ? Array.Empty<QuickGroup>() : [DevicePlaces($"Add {one}somewhere else", target, o => LineTo(o, () => AddProduct(e, count, o)), QuickWhen.Always)],
        ];
    })) { Hint = "What to do with it" };

    /// <summary>The products of the makers are in files that they give away.</summary>
    private IEnumerable<QuickLine> MoreProducts(string text)
    {
        yield return new("Add product databases…", () =>
        {
            var ask = new OpenFileDialog { Filter = "Product databases and projects (*.knxprod, *.knxproj)|*.knxprod;*.knxproj", Multiselect = true };
            if (ask.ShowDialog(Frame) == true) _ = _library.Add(ask.FileNames);
        }) { Icon = Icons.Open, Details = "files .knxprod of the makers" };
        if (text.Trim().Length > 0 && _library.Entries.Count > 0) yield return LookInCatalog(text.Trim());
    }

    private QuickLine LookInCatalog(string text) => new($"Look for “{text}” in the catalog", () =>
    {
        ShowCatalog(this, new());
        (_model == null ? Catalog : ActivePanel?.Catalog)?.Search.Text = text;
    }) { Icon = Icons.Catalog };

    // ------------------------------------------------------------ add something by its name

    /// <summary>Asks for the name of something new. The rest of what the window asks keeps its usual answer, and where there are several kinds each has a line of its own.</summary>
    private QuickStep AddStep(Addition a, object? target) => new($"{a.Name.TrimEnd('…')} {To(a.Into, target)}".TrimEnd(), With(target, () =>
    [
        new("New", t => NewOf(a, target, t)) { Does = "make it", Most = 12 },
        // One sees that there is more to it than the name.
        new("More", t => [WithQuestions(a, target, t)]) { Does = "ask", Weight = 0 },
    ])) { Hint = "Its name", Help = a.Most > 1 ? "3x …  three of them" : "" };

    /// <summary>Something new with the typed name, one line for each kind that there is of it.</summary>
    private IEnumerable<QuickLine> NewOf(Addition a, object? target, string text)
    {
        if (_model is not { } m) yield break;
        Form? form = null;
        var why = a.Lacks?.Invoke(m, target) ?? Refusal(() => form = a.Make(m, target));
        if (form == null) { yield return new(a.Name.TrimEnd('…')) { Icon = Icons.Add, Off = why ?? "" }; yield break; }
        var isFree = m.Project.GroupAddressStyle == GroupAddressStyle.Free;
        if (ByAddress(text, target, a.Makes, true) is { } wanted)
        {
            yield return wanted;
            // Where an address is a plain number it may belong to the name as well.
            if (!isFree) yield break;
        }
        var (count, name) = Several(text);
        name = name.Trim();
        var kinds = form.Lines.OfType<ChoiceLine>().FirstOrDefault(l => l.Label is Kind or Medium);
        var (one, many) = Chosen.WordOf(isFree && (a.Makes & Thing.Groups) != Thing.None ? Thing.GroupRange : a.Makes);
        var address = (form.Lines.FirstOrDefault(l => l.Label == FirstAddress) as ValueLine)?.Value;
        // The usual one comes first.
        Choice?[] each = kinds == null ? [null] : [.. kinds.Choices.OrderBy(c => c.Value != kinds.Value)];
        foreach (var k in each)
        {
            // A part of a building is called by its kind.
            var isPart = a.Makes == Thing.BuildingPart;
            var word = isPart ? k!.Text.ToLowerInvariant() + (count == 1 ? "" : "s") : count == 1 ? one : many;
            var title = $"{(count == 1 ? "New" : $"{count} new")} {word}{(address == null || count > 1 ? "" : $" {address}")}{(name.Length > 0 ? $" “{name}”" : "")}";
            yield return new(title, () => Make(a, target, name, count, k?.Value))
            {
                Icon = Icons.Add, Details = Join(isPart ? null : k?.Text, address != null && count > 1 ? $"from {address}" : null), Off = count > a.Most ? a.Most == 1 ? "Only one at a time" : $"Not more than {a.Most} at once" : null,
                Next = () => NewStep(a, target, title, name, count, k?.Value),
            };
        }
    }
    private const string Kind = "Kind", Medium = "Medium", FirstAddress = "First address";

    /// <summary>What else can be told of something new: its data type, or that it goes somewhere else.</summary>
    private QuickStep NewStep(Addition a, object? target, string title, string name, int count, string? kind) => new(title, With(target, () =>
    {
        var m = _model!;
        var groups = new List<QuickGroup>();
        if (a.Makes == Thing.GroupAddress)
            groups.Add(new("With a data type", Workbench.Types(m).Skip(1).Select(t => new QuickLine(t.Text, () => Make(a, target, name, count, null, t.Value)) { Icon = Icons.Parameters })) { Does = "make it with this type" });
        // What it is added to is also what it can be added to somewhere else.
        var places = AllOf("Somewhere else", a.Of & Thing.Things, o => LineTo(o, () => Make(a, o, name, count, kind)), o => o != target && o != a.Into?.Invoke(m, target));
        places.Does = "make it there";
        groups.Add(places);
        groups.Add(new("More", [WithQuestions(a, target, count == 1 ? name : $"{count}x {name}")]) { Does = "ask" });
        return groups;
    })) { Hint = a.Makes == Thing.GroupAddress ? "Its data type, or another group" : "Where else" };

    private QuickLine WithQuestions(Addition a, object? target, string text)
    {
        var (count, name) = Several(text);
        return new("With all questions…", () =>
        {
            SetOverview(false);
            Ask(() => a.Make(_model!, target) is { } form ? Filled(form, name.Trim(), count) : null);
        }) { Icon = Icons.Properties, Details = "in a window" };
    }

    private void Make(Addition a, object? target, string name, int count, string? kind, string? type = null)
    {
        SetOverview(false);
        Try(() => ShowMade(Filled(a.Make(_model!, target)!, name, count, kind, type).Do()));
    }

    /// <summary>The questions of a window with some answers in them.</summary>
    private static Form Filled(Form form, string name, int count, string? kind = null, string? type = null)
    {
        void Set(string? value, params string[] labels) { if (value != null && form.Lines.OfType<ValueLine>().FirstOrDefault(l => labels.Contains(l.Label)) is { } line) line.Value = value; }
        Set(name, "Name");
        Set($"{count}", "Count");
        Set(kind, Kind, Medium);
        Set(type, "Type");
        return form;
    }

    /// <summary>Why something is refused, or null.</summary>
    private static string? Refusal(Action work)
    {
        try { work(); return null; }
        catch (ValueException e) { return e.Message; }
    }

    // ------------------------------------------------------------ what is typed with its address

    /// <summary>
    /// "1/2/3 Light in the hall", "1.1.7 dimmer", "1.2 Upstairs" and "1/2 Blinds", when nobody has this address yet. What is typed
    /// as an address is taken as one.
    /// </summary>
    /// <param name="wanted">The kinds of things that it may be.</param>
    /// <param name="tells">It is told when something else has the address.</param>
    private QuickLine? ByAddress(string text, object? near, Thing wanted, bool tells = false)
    {
        if (_model is not { } m) return null;
        var words = text.Trim().Split(' ', 2);
        var (name, i, style) = (words.Length > 1 ? words[1].Trim() : "", Workbench.InstallationOf(near, m), m.Project.GroupAddressStyle);
        var quoted = name.Length > 0 ? $" “{name}”" : "";
        var parts = words[0].Split('.');
        if (parts.Length > 1)
        {
            if (Numbers(parts, 15, 15, 255) is not { } n) return null;
            var line = i.Areas.Of<Area>().FirstOrDefault(a => a.Address == n[0])?.Lines.Of<Line>().FirstOrDefault(l => l.Address == n[1]);
            if (n.Length == 3)
                return (wanted & Thing.Device) == Thing.None || line == null || n[2] == 0 || Workbench.NextAddress(line, n[2]) != words[0] ? null
                    : new($"Add device {words[0]}") { Icon = Icons.Add, Details = $"to {TitleOf(line)}", Next = () => DeviceStep(line, n[2], name) };
            if ((wanted & Thing.Line) == Thing.None) return null;
            if (line != null) return InUse(line);
            var area = i.Areas.Of<Area>().FirstOrDefault(a => a.Address == n[0]);
            return New($"New line {words[0]}{quoted}", area == null ? "with a new area for it" : $"in {TitleOf(area)}", () => Workbench.AddLine(i, n[0], n[1], name));
        }
        parts = words[0].Split('/');
        if (parts.Length == 2 && style == GroupAddressStyle.ThreeLevel)
        {
            if ((wanted & Thing.MiddleGroup) == Thing.None || Numbers(parts, 31, 7) is not { } n) return null;
            var main = i.GroupRanges.Of<GroupRange>().FirstOrDefault(r => r.RangeStart >> 11 == n[0]);
            if (main?.GroupRanges.Of<GroupRange>().FirstOrDefault(r => (r.RangeStart >> 8 & 7) == n[1]) is { } present) return InUse(present);
            return New($"New middle group {words[0]}{quoted}", main == null ? "with a new main group for it" : $"in {TitleOf(main)}", () => Workbench.AddMiddleGroup(i, n[0], n[1], name));
        }
        if ((wanted & Thing.GroupAddress) == Thing.None || parts.Length != style switch { GroupAddressStyle.ThreeLevel => 3, GroupAddressStyle.TwoLevel => 2, _ => 1 }) return null;
        ushort address;
        try { address = Workbench.ReadGroupAddress(words[0]); }
        catch (ValueException) { return null; }
        if (i.GroupAddressesByNumber().TryGetValue(address, out var other)) return style == GroupAddressStyle.Free ? null : InUse(other);
        var group = i.AllGroupRanges.Of<GroupRange>().Where(r => r.RangeStart <= address && address <= r.RangeEnd).MinBy(r => r.RangeEnd - r.RangeStart);
        var isWhole = group != null && (group.ParentRange != null || style != GroupAddressStyle.ThreeLevel);
        return New($"New group address {Workbench.Style(style, address)}{quoted}", isWhole ? $"in {TitleOf(group!)}" : "with a new group for it", () => m.Edit("Add group addresses", () => Workbench.GroupAddressOf(i, address, name)));

        QuickLine? InUse(DomObject by) => tells ? new(words[0]) { Icon = Icons.Add, Off = $"It is in use: {TitleOf(by)}" } : null;
        QuickLine New(string title, string where, Func<DomObject> make) => new(title, () =>
        {
            SetOverview(false);
            Try(() => ShowMade([make()]));
        }) { Icon = Icons.Add, Details = where };
        static int[]? Numbers(string[] parts, params int[] most)
        {
            var all = parts.Select(p => int.TryParse(p, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : -1).ToArray();
            return all.Length <= most.Length && all.Select((n, at) => n >= 0 && n <= most[at]).All(isGood => isGood) ? all : null;
        }
    }
}
