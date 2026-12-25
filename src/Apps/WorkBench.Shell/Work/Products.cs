using System.Runtime.CompilerServices;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Products with the words that each of them is found by. The search reads them on a thread of its own, so none of this is ever changed.</summary>
internal sealed record Products(IReadOnlyList<CatalogEntry> All, IReadOnlyList<Words> Words)
{
    public static readonly Products None = new([], []);
    private static readonly ConditionalWeakTable<IReadOnlyList<CatalogEntry>, Task<Products>> Known = [];

    /// <summary>
    /// The products of all product databases. There may be a hundred thousand of them, so their words are made beside the window, and
    /// once for all windows. As soon as the library has read something new it has another list.
    /// </summary>
    public static Task<Products> Of(IReadOnlyList<CatalogEntry> library) => Known.GetValue(library, all => Task.Run(() => new Products(all, [.. all.Select(WordsOf)])));

    /// <summary>Who looks for a product mostly knows its order number or a part of its name.</summary>
    public static Words WordsOf(CatalogEntry e) => new(e.Name, (e.OrderNumber, 1), (e.Manufacturer, 0.7), (e.Product == e.Name ? null : e.Product, 0.7), (e.Program, 0.5), (string.Join(" / ", e.Sections), 0.4), (e.Description, 0.4));

    /// <summary>These without some of them.</summary>
    public Products Without(IReadOnlySet<string> ids) => Where(e => !ids.Contains(e.Id));

    /// <summary>Some of them, in the order that they are asked for.</summary>
    public Products Only(IReadOnlyList<string> ids)
    {
        var numbers = new Dictionary<string, int>();
        var wanted = ids.ToHashSet();
        for (var i = 0; i < All.Count; i++) if (wanted.Contains(All[i].Id)) numbers.TryAdd(All[i].Id, i);
        return Some([.. ids.Where(numbers.ContainsKey).Select(id => numbers[id])]);
    }

    public Products Where(Func<CatalogEntry, bool> fits)
    {
        int[] left = [.. Enumerable.Range(0, All.Count).Where(i => fits(All[i]))];
        return left.Length == All.Count ? this : Some(left);
    }

    private Products Some(int[] numbers) => numbers.Length == 0 ? None : new([.. numbers.Select(i => All[i])], [.. numbers.Select(i => Words[i])]);

    public static Products operator +(Products a, Products b) => a.All.Count == 0 ? b : b.All.Count == 0 ? a : new([.. a.All, .. b.All], [.. a.Words, .. b.Words]);
}
