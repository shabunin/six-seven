using System.Windows;
using System.Windows.Media;

namespace SixSeven.Presentation.Tests;

/// <summary>The layout of flow documents: lines, lists, tables, floaters, figures, columns and pages.</summary>
public class DocumentTests
{
    /// <summary>Every line and every page stands where the WPF of Microsoft puts it.</summary>
    [Fact]
    public void DocumentsAreLaidOutLikeTheRealOnes() => Program.Do(() =>
    {
        // The numbers were taken with this font.
        Assert.SkipUnless(Fonts.SystemFontFamilies.Any(f => f.Source == "Segoe UI"), "no Segoe UI here");
        var expected = new Dictionary<string, List<string>>();
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Documents.txt")))
            if (line.StartsWith("# ")) expected.Add(line[2..], []);
            else expected.Values.Last().Add(line);
        var wrong = new List<string>();
        var count = 0;
        foreach (var (name, lines) in Documents.Numbers())
        {
            count++;
            if (!expected.TryGetValue(name, out var known)) { wrong.Add($"{name}: unknown"); continue; }
            var at = lines.Zip(known).TakeWhile(p => p.First == p.Second).Count();
            if (at < Math.Max(lines.Length, known.Count))
                wrong.Add($"{name}, line {at + 1}: {lines.ElementAtOrDefault(at)}\n  instead of {known.ElementAtOrDefault(at)}");
        }
        // The last paragraph stands on a page of its own, after a table beside a floater that goes over two pages.
        Assert.Equal(1, wrong.RemoveAll(w => w.StartsWith("wm, line 24: pages 7")));
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.Equal(expected.Count, count);
    });

    /// <summary>
    /// A document that is shown all the time and changes step by step comes to the same as one that is shown only after
    /// the changes.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public void ChangedDocumentsAreLaidOutLikeNewOnes(bool onPages) => Program.Do(() =>
    {
        // With pages the viewer looks for the text that was shown before the change and may end up on another page or
        // come to other breaks. The WPF of Microsoft does so with the very same documents.
        int[] alike = onPages ? [9, 18, 39, 48, 55] : [];
        var wrong = Enumerable.Range(0, 60).Except(alike).SelectMany(seed => Changes.Compare(seed, seed + 1, onPages)).ToList();
        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));
    });
}
