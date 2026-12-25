using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SixSeven.Host;

/// <summary>
/// The numbers by which an agent calls the things in an app. A thing keeps its number as long as it is there. A row keeps it also when it
/// is scrolled away: WPF uses its elements for another row then, so the number belongs to the item of the list.
/// </summary>
/// <remarks>
/// Many apps make a list or a page anew after each change, with nearly the same in it. A person sees no difference then. So what
/// looks like something that has just gone, and stands where that stood, gets its number.
/// </remarks>
internal sealed class PanelIds
{
    /// <summary>A place in a row: which list, which of its items, and the way from the row to the element.</summary>
    /// <param name="Index">Only for items that are plain values, for two of them may be the same.</param>
    private sealed record Spot(ItemsControl List, object Item, int Index, string Way)
    {
        public bool Equals(Spot? o) => o != null && o.List == List && o.Index == Index && o.Way == Way && (Index < 0 ? ReferenceEquals(o.Item, Item) : Equals(o.Item, Item));
        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(List), Index, Way, Index < 0 ? RuntimeHelpers.GetHashCode(Item) : Item.GetHashCode());
    }

    private readonly ConditionalWeakTable<DependencyObject, StrongBox<int>> _ofElements = [];
    private readonly Dictionary<int, WeakReference<DependencyObject>> _elements = [];
    private readonly Dictionary<Spot, int> _ofSpots = [];
    private readonly Dictionary<int, Spot> _spots = [];
    /// <summary>What a row has said when it was looked at last, and what stood at a place.</summary>
    private readonly Dictionary<int, string> _said = [];
    private readonly Dictionary<(DependencyObject Window, string Look, int X, int Y), int> _stood = [];
    private int _last, _lastText;

    /// <summary>Gives a thing its number. What can only be read has one as well, to know it again, but not one that is told.</summary>
    public int Of(PanelThing thing)
    {
        if (thing is { IsText: true, Row: not null }) return 0;
        if (SpotOf(thing) is { } spot)
        {
            var isRow = spot.Way.Length == 0;
            if (!_ofSpots.TryGetValue(spot, out var known) && !(isRow && TakesOver(spot, thing.Said) && _ofSpots.TryGetValue(spot, out known))) _spots[_ofSpots[spot] = known = ++_last] = spot;
            if (isRow) _said[known] = thing.Said;
            return known;
        }
        var place = PlaceOf(thing);
        // Of two that have had the same place, and so the same number, only one can be there.
        bool IsFree(int number) => !(_elements[number].TryGetTarget(out var its) && its != thing.Element && IsShown(its));
        int Next() => thing.IsText ? --_lastText : ++_last;
        if (!_ofElements.TryGetValue(thing.Element, out var id)) _ofElements.Add(thing.Element, id = new(_stood.TryGetValue(place, out var before) && IsFree(before) ? before : Next()));
        else if (!IsFree(id.Value)) id.Value = Next();
        if (!(_elements.TryGetValue(id.Value, out var its) && its.TryGetTarget(out var e) && e == thing.Element)) _elements[id.Value] = new(thing.Element);
        return _stood[place] = id.Value;
    }

    private static (DependencyObject, string, int, int) PlaceOf(PanelThing t) =>
        (PresentationSource.FromDependencyObject(t.Element)?.RootVisual ?? t.Element, t.IsText ? t.Same : $"{t.Kind} {t.Name}", t.Place.IsEmpty ? -1 : (int)t.Place.X, t.Place.IsEmpty ? -1 : (int)t.Place.Y);

    /// <summary>A list has another item now that says the same as one that is not in it any more. All that stands in the row keeps its number too.</summary>
    private bool TakesOver(Spot spot, string said)
    {
        if (spot.Index >= 0 || said.Length == 0) return false;
        var before = _ofSpots.Where(o => o.Key is { Way: "", Index: < 0 } && o.Key.List == spot.List && _said.GetValueOrDefault(o.Value) == said && IndexOf(o.Key) < 0).OrderBy(o => o.Value).FirstOrDefault().Key;
        if (before == null) return false;
        foreach (var (its, id) in _ofSpots.Where(o => o.Key.List == spot.List && ReferenceEquals(o.Key.Item, before.Item)).ToList())
        {
            _ofSpots.Remove(its);
            _spots[_ofSpots[its with { Item = spot.Item }] = id] = its with { Item = spot.Item };
        }
        return true;
    }

    private static Spot? SpotOf(PanelThing thing)
    {
        // The lines of a tree stay as they are.
        if ((thing.Row ?? thing) is not { Kind: "row", Element: { } row } || ItemsControl.ItemsControlFromItemContainer(row) is not { } list) return null;
        var item = list.ItemContainerGenerator.ItemFromContainer(row);
        if (item == DependencyProperty.UnsetValue || item == null) return null;
        return new(list, item, item is ValueType or string ? list.ItemContainerGenerator.IndexFromContainer(row) : -1, thing.Row == null ? "" : WayTo(thing.Element, row));
    }

    private static string WayTo(DependencyObject element, DependencyObject row)
    {
        var way = "";
        for (var e = element; e != row;)
        {
            if (e is not Visual)
            {
                var above = LogicalTreeHelper.GetParent(e);
                if (above == null) return way;
                way = $"/{LogicalTreeHelper.GetChildren(above).Cast<object>().TakeWhile(c => c != e).Count()}!{way}";
                e = above;
                continue;
            }
            if (VisualTreeHelper.GetParent(e) is not { } p) return way;
            var i = 0;
            while (VisualTreeHelper.GetChild(p, i) != e) i++;
            way = $"/{i}{way}";
            e = p;
        }
        return way;
    }

    private static DependencyObject? Follow(DependencyObject row, string way)
    {
        var e = row;
        foreach (var step in way.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (step.EndsWith('!')) e = LogicalTreeHelper.GetChildren(e).Cast<object>().ElementAtOrDefault(int.Parse(step[..^1])) as DependencyObject;
            else e = int.Parse(step) is var i && i < VisualTreeHelper.GetChildrenCount(e) ? VisualTreeHelper.GetChild(e, i) : null;
            if (e == null) return null;
        }
        return e;
    }

    /// <summary>Whether something has had this number at some time.</summary>
    public bool WasThere(int id) => id > 0 && id <= _last;

    /// <summary>For a row that is not to be seen just now: whether it is still in its list, and only scrolled away.</summary>
    public bool IsScrolledAway(int id) => _spots.TryGetValue(id, out var s) && ItsThread.On(s.List, () => IsShown(s.List) && IndexOf(s) >= 0);

    private static int IndexOf(Spot s) => s.Index < 0 ? s.List.Items.IndexOf(s.Item) : s.Index < s.List.Items.Count && Equals(s.List.Items[s.Index], s.Item) ? s.Index : -1;
    private static bool IsShown(DependencyObject e) => PresentationSource.FromDependencyObject(e) != null && (e as UIElement)?.IsVisible != false;

    /// <summary>The element that has a number. A row that is scrolled away comes back into view. Null when it is gone.</summary>
    public DependencyObject? Find(int id)
    {
        if (_spots.TryGetValue(id, out var s))
            return ItsThread.On(s.List, () => IsShown(s.List) && IndexOf(s) is >= 0 and var i && PanelReader.Bring(s.List, i) is { } row ? Follow(row, s.Way) : null);
        return _elements.TryGetValue(id, out var its) && its.TryGetTarget(out var e) && ItsThread.On(e, () => IsShown(e)) ? e : null;
    }
}
