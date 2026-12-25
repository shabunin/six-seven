using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace MS.Internal.Text.TextInterface;

/// <summary>The same word in the languages of the font. It cannot be changed.</summary>
internal sealed class LocalizedStrings : IDictionary<CultureInfo, string>
{
    private readonly KeyValuePair<CultureInfo, string>[] _strings;

    internal LocalizedStrings() : this([]) { }
    internal LocalizedStrings(Dictionary<CultureInfo, string> strings) => _strings = [.. strings.OrderBy(s => s.Key.Name, StringComparer.OrdinalIgnoreCase)];

    internal uint StringsCount => (uint)_strings.Length;
    internal bool FindLocaleName(string localeName, out uint index)
    {
        var i = Array.FindIndex(_strings, s => s.Key.Name.Equals(localeName, StringComparison.OrdinalIgnoreCase));
        index = i < 0 ? uint.MaxValue : (uint)i;
        return i >= 0;
    }
    internal string GetLocaleName(uint index) => _strings[index].Key.Name;
    internal string GetString(uint index) => _strings[index].Value;

    public ICollection<CultureInfo> Keys => Array.ConvertAll(_strings, s => s.Key);
    public ICollection<string> Values => Array.ConvertAll(_strings, s => s.Value);
    public int Count => _strings.Length;
    public bool IsReadOnly => true;
    public string this[CultureInfo key] { get => TryGetValue(key, out var v) ? v : null!; set => throw new NotSupportedException(); }
    public bool ContainsKey(CultureInfo key) => FindLocaleName(key.Name, out _);
    public bool TryGetValue(CultureInfo key, [MaybeNullWhen(false)] out string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        value = FindLocaleName(key.Name, out var i) ? _strings[i].Value : null;
        return value != null;
    }
    public bool Contains(KeyValuePair<CultureInfo, string> item) => throw new NotSupportedException();
    public void CopyTo(KeyValuePair<CultureInfo, string>[] array, int arrayIndex) => _strings.CopyTo(array, arrayIndex);
    public IEnumerator<KeyValuePair<CultureInfo, string>> GetEnumerator() => ((IEnumerable<KeyValuePair<CultureInfo, string>>)_strings).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _strings.GetEnumerator();

    public void Add(CultureInfo key, string value) => throw new NotSupportedException();
    public void Add(KeyValuePair<CultureInfo, string> item) => throw new NotSupportedException();
    public bool Remove(CultureInfo key) => throw new NotSupportedException();
    public bool Remove(KeyValuePair<CultureInfo, string> item) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
}
