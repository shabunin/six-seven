using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace SixSeven.Presentation.Tests;

/// <summary>The sources of WPF are not in the repository. Our changes are made for one commit of them, so it is this one that everybody has to get.</summary>
public class Sources
{
    private static string Read(string file, [CallerFilePath] string here = "") => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", file));

    [Fact]
    public void EverybodyGetsTheCommitThatTheNoticesName()
    {
        var commit = Regex.Match(Read("THIRD-PARTY-NOTICES.txt"), @"https://github\.com/dotnet/wpf\s+Branch .*, commit ([0-9a-f]{40})\s").Groups[1].Value;
        Assert.Equal(40, commit.Length);
        Assert.Contains($"fetch --depth 1 https://github.com/dotnet/wpf {commit}", Read("README.md"));
        // The workflows read it there. A name of their own, or a branch that goes on, would be another place to forget.
        foreach (var workflow in new[] { "tests", "packages" })
        {
            var text = Read($".github/workflows/{workflow}.yml");
            Assert.Contains("THIRD-PARTY-NOTICES.txt)", text);
            Assert.DoesNotMatch("git clone|--branch|[0-9a-f]{40}", text);
        }
    }
}
