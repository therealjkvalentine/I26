using System.Text.RegularExpressions;
using Xunit;

namespace I76.Formats.Tests;

/// <summary>
/// The project's notice (unofficial, unaffiliated, the trademarks' owners, no game data, the player's own purchased copy) reads
/// the same in every place a player or visitor meets it first: the GitHub README, the docs' front page and the release README.
/// The first-run page's copy is checked in I76.Game.Tests (InstallerScreenNoticeTests).
/// </summary>
public class ProjectNoticeTests
{
    public static readonly string[] Sentences =
    [
        "I26 is an unofficial, fan-made engine for Interstate '76.",
        "It is not affiliated with, endorsed by or sponsored by Activision or Microsoft.",
        "Interstate '76 and related names are trademarks of their respective owners.",
        "I26 contains none of the game's data: to play, you need your own purchased copy of the game",
        "https://www.gog.com/en/game/interstate76",
        "It is made with affection for the original team's work.",
    ];

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/README.md")]
    [InlineData("tools/release/README.txt")]
    public void TheNoticeReadsTheSameEverywhere(string rel)
    {
        if (RepoRoot() is not { } root) return;   // a build outside the source tree: nothing to check
        string text = Flat(File.ReadAllText(Path.Combine(root, rel)));
        foreach (var s in Sentences) Assert.Contains(s, text);
    }

    // Markdown emphasis and line breaks taken out, runs of white space made one space
    private static string Flat(string s) => Regex.Replace(s.Replace("**", ""), @"\s+", " ");

    internal static string? RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "I76.sln")) && File.Exists(Path.Combine(d.FullName, "CHARTER.md"))) return d.FullName;
        return null;
    }
}
