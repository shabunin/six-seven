using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls;
using System.Windows.Documents.MsSpellCheckLib;

namespace System.Windows.Documents;

/// <summary>
/// Spell checking for <see cref="Speller"/> without WinRT: words are found here, and the dictionary of the system says which are wrong
/// and what they may have been. On Windows that is its spell checker (ISpellChecker, the one that WPF asks through WinRT), elsewhere
/// Hunspell (<see cref="Portable.Spelling"/>). As the speller of WPF on Windows 8 and later, it takes the whole text as one sentence. Custom dictionaries are the same files: a word on each line, perhaps <c>#LID 1033</c> first.
/// </summary>
internal sealed class PortableSpellerInterop : SpellerInteropBase
{
    private readonly Dictionary<string, Checker> _checkers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<object, (string Culture, HashSet<string> Words)> _lexicons = new();
    private Checker _checker;
    private string _culture = "";
    private SpellerMode _mode = SpellerMode.All;
    private bool _disposed;

    /// <summary>A speller, or null when the system has no spell checking at all.</summary>
    internal static SpellerInteropBase Create() => Checker.Has(CultureInfo.CurrentUICulture) || Checker.Has(new CultureInfo("en-US")) ? new PortableSpellerInterop() : null;

    public override void Dispose() { Dispose(true); GC.SuppressFinalize(this); }

    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var c in _checkers.Values) c?.Dispose();
        _checkers.Clear();
        _checker = null;
    }

    internal override void SetLocale(CultureInfo culture)
    {
        _culture = culture.Name;
        if (!_checkers.TryGetValue(culture.Name, out _checker)) _checkers[culture.Name] = _checker = Checker.For(culture);
    }

    internal override bool CanSpellCheck(CultureInfo culture) => !_disposed && Checker.Has(culture);

    internal override SpellerMode Mode { set => _mode = value; }

    internal override bool MultiWordMode { set { } }

    /// <summary>German and French reforms are in the dictionaries of Hunspell as they are.</summary>
    internal override void SetReformMode(CultureInfo culture, SpellingReform spellingReform) { }

    internal override int EnumTextSegments(char[] text, int count, EnumSentencesCallback sentenceCallback, EnumTextSegmentsCallback segmentCallback, object data)
    {
        if (_disposed || (_checker == null && (_mode & SpellerMode.SpellingErrorsWithSuggestions) != 0)) return 0;
        var source = new string(text, 0, count);
        var sentence = new Sentence(Words(source).Select(w => (ISpellerSegment)new Segment(this, source, w.Start, w.Length)).ToList());
        var go = true;
        for (var i = 0; go && segmentCallback != null && i < sentence.Segments.Count; i++) go = segmentCallback(sentence.Segments[i], data);
        if (go && sentenceCallback != null) sentenceCallback(sentence, data);
        return sentence.Segments.Count;
    }

    internal override object LoadDictionary(string lexiconFilePath) => _disposed ? null : Load(lexiconFilePath);

    internal override object LoadDictionary(Uri item, string trustedFolder) => _disposed ? null : Load(item.LocalPath);

    internal override void UnloadDictionary(object dictionary)
    {
        if (dictionary != null) _lexicons.Remove(dictionary);
    }

    internal override void ReleaseAllLexicons() => _lexicons.Clear();

    private object Load(string path)
    {
        var culture = "";
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (words.Count == 0 && culture.Length == 0 && line.StartsWith("#LID", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(line[4..].Trim(), out var lcid))
                    try { culture = new CultureInfo(lcid).Name; } catch (CultureNotFoundException) { }
                continue;
            }
            if (line.Length > 0) words.Add(line);
        }
        var token = new object();
        _lexicons[token] = (culture, words);
        return token;
    }

    private bool Known(string word)
    {
        foreach (var (culture, words) in _lexicons.Values)
            if ((culture.Length == 0 || culture.Equals(_culture, StringComparison.OrdinalIgnoreCase)) && (words.Contains(word) || words.Contains(word.ToLowerInvariant())))
                return true;
        return false;
    }

    /// <summary>
    /// Words: letters and digits, with an apostrophe or a dot between letters (don't, z.B.). What has a digit in it is a number or a
    /// name, and is not checked.
    /// </summary>
    internal static IEnumerable<(int Start, int Length)> Words(string text)
    {
        for (var i = 0; i < text.Length;)
        {
            if (!IsPart(text, i)) { i++; continue; }
            var start = i;
            while (i < text.Length && (IsPart(text, i) || (text[i] is '\'' or '’' or '.' && i + 1 < text.Length && char.IsLetter(text[i + 1]) && i > start && char.IsLetter(text[i - 1]))))
                i++;
            yield return (start, i - start);
        }
    }

    private static bool IsPart(string text, int i) => char.IsLetterOrDigit(text[i]) || char.GetUnicodeCategory(text[i]) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    private sealed record Range(int Start, int Length) : ITextRange;

    private sealed class Segment(PortableSpellerInterop owner, string source, int start, int length) : ISpellerSegment
    {
        private readonly Checker _checker = owner._checker;
        private readonly bool _wanted = (owner._mode & SpellerMode.SpellingErrorsWithSuggestions) != 0;
        private bool? _clean;
        private IReadOnlyList<string> _suggestions;

        public string SourceString => source;
        public IReadOnlyList<ISpellerSegment> SubSegments => [];
        public ITextRange TextRange { get; } = new Range(start, length);
        public string Text => source.Substring(start, length);

        public bool IsClean => _clean ??= !_wanted || _checker == null || Text.Any(char.IsDigit) || owner.Known(Text) || _checker.Check(Text);

        public IReadOnlyList<string> Suggestions => _suggestions ??= IsClean || (owner._mode & SpellerMode.Suggestions) == 0 ? [] : _checker.Suggest(Text);

        public void EnumSubSegments(EnumTextSegmentsCallback segmentCallback, object data) { }
    }

    /// <summary>A dictionary of the system for one language.</summary>
    private abstract class Checker : IDisposable
    {
        private static readonly Lazy<RCW.ISpellCheckerFactory> Factory = new(() =>
        {
            try { return OperatingSystem.IsWindows() ? (RCW.ISpellCheckerFactory)new RCW.SpellCheckerFactoryCoClass() : null; }
            catch (Exception e) when (e is COMException or InvalidCastException or PlatformNotSupportedException) { return null; }
        });

        public abstract bool Check(string word);
        public abstract IReadOnlyList<string> Suggest(string word);
        public abstract void Dispose();

        public static bool Has(CultureInfo culture) => Windows(culture) || Portable.Spelling.Has(culture);

        public static Checker For(CultureInfo culture) =>
            Windows(culture) ? new Of(Factory.Value!.CreateSpellChecker(culture.Name)) : Portable.Spelling.For(culture) is { } s ? new Hunspell(s) : null;

        private static bool Windows(CultureInfo culture)
        {
            try { return culture.Name.Length > 0 && Factory.Value is { } f && f.IsSupported(culture.Name) != 0; }
            catch (COMException) { return false; }
        }

        private sealed class Hunspell(Portable.Spelling s) : Checker
        {
            public override bool Check(string word) => s.Check(word);
            public override IReadOnlyList<string> Suggest(string word) => s.Suggest(word);
            public override void Dispose() => s.Dispose();
        }

        /// <summary>The spell checker of Windows.</summary>
        private sealed class Of(RCW.ISpellChecker c) : Checker
        {
            public override bool Check(string word)
            {
                var errors = c.Check(word);
                try { return errors.Next() is not { } e || Release(e); }
                finally { Marshal.ReleaseComObject(errors); }
            }

            private static bool Release(object o) { Marshal.ReleaseComObject(o); return false; }

            public override IReadOnlyList<string> Suggest(string word)
            {
                var all = new List<string>();
                var list = c.Suggest(word);
                try
                {
                    while (true)
                    {
                        list.RemoteNext(1, out var s, out var n);
                        if (n == 0 || s == null) break;
                        // Windows puts the word itself first when it has nothing better.
                        if (s != word) all.Add(s);
                    }
                }
                finally { Marshal.ReleaseComObject(list); }
                return all;
            }

            public override void Dispose() => Marshal.ReleaseComObject(c);
        }
    }

    private sealed class Sentence(IReadOnlyList<ISpellerSegment> segments) : ISpellerSentence
    {
        public IReadOnlyList<ISpellerSegment> Segments => segments;
        public int EndOffset => segments.Count == 0 ? -1 : segments[^1].TextRange.Start + segments[^1].TextRange.Length;
    }
}
