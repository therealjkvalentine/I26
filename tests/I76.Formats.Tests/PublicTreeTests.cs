using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace I76.Formats.Tests;

/// <summary>
/// The published tree stays free of what does not belong in it: labels and addresses from inside the original game's
/// executables (the port describes what the original does, not where), references to private tooling, and personal
/// details. Every tracked text file is read; the patterns are assembled from pieces so this file does not match itself.
/// </summary>
public class PublicTreeTests
{
    private static readonly string[] Binary = [".png", ".jpg", ".jpeg", ".ico", ".bin", ".zip", ".pck", ".ttf", ".otf", ".wav", ".ogg", ".mp3", ".svgz", ".exr", ".dll", ".exe"];

    private static readonly Regex Anywhere = new(string.Join("|",
        "FUN" + "_[0-9A-Fa-f]{8}",
        "DAT" + "_[0-9A-Fa-f]{8}",
        "Orig" + "Offset",
        "i76" + "-decomp",
        "(?i:ghi" + "dra)",
        "docs/" + "re-[a-z]",
        "docs/" + "formats/",
        "re/" + "subsystems/",
        "(?i:chp" + "atrick)",
        "/home/[a-z]",
        "/mnt/" + "bulk",
        "192\\.168\\.0\\." + "100"));

    // an address inside the original executables' image, in a comment (code constants may legitimately hold such numbers)
    private static readonly Regex CommentAddress = new(@"^\s*(//|\*|#).*\b0x00[4-6][0-9A-Fa-f]{5}\b");

    // a global of the original executable (g_ and a camelCase name), in a comment line or a document
    private static readonly Regex CommentGlobal = new(@"^\s*(//|\*|#).*\b" + "g" + "_[a-z][A-Za-z]+");
    private static readonly Regex DocGlobal = new(@"\b" + "g" + "_[a-z][A-Za-z]+");

    // an address in the original executable's image (0x400000 up), six hex digits or eight with leading zeros, in a document's
    // text (prose and Markdown tables alike) or a code line's comment; round flag values (low 16 bits clear) and greys (three
    // equal bytes) are not addresses
    private static readonly Regex ImageAddress = new(@"\b0x(00)?([45][0-9A-Fa-f]{5})\b");

    // decompiler-style labels, and the original's internal routine names (a subsystem prefix and a CamelCase verb phrase)
    private static readonly Regex Label = new(string.Join("|",
        @"\b" + "sub" + @"_[0-9A-Fa-f]{5,8}\b",
        @"\b" + "LAB" + @"_[0-9A-Fa-f]{6,8}\b",
        @"\b(" + "physics|ai|veh|snd|gfx" + ")_[A-Z][a-z]+[A-Z][A-Za-z]*"));

    private const string Octet = "(25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])";

    // personal details: e-mail addresses; session links of the coding assistant; Windows and macOS user folders (a one-letter
    // placeholder user of one or two letters, C:\Users\p, is fine); private-network and CGNAT addresses (examples use the documentation
    // ranges 192.0.2.0/24, 198.51.100.0/24, 203.0.113.0/24); the given names and machine names of the people who test the fork
    private static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z][A-Za-z0-9-]*(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}\b");
    private static readonly Regex Personal = new(string.Join("|",
        "claude\\.ai/code/" + "session_",
        @"\b[A-Za-z]:[\\/]+Users[\\/]+[A-Za-z][A-Za-z0-9._-]{2,}",
        @"(?<![A-Za-z]:)/Users/[a-z][A-Za-z0-9._-]{2,}",
        @"\b(10\." + Octet + @"|192\.168|172\.(1[6-9]|2[0-9]|3[01])|100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7]))\." + Octet + @"\." + Octet + @"\b",
        @"\b(" + "Ja" + "mes|Mich" + "ael|And" + "rew" + @")\b",
        @"(?i)\bps" + @"5090\b"));

    // the few that are not what the patterns look for: no-reply and placeholder addresses, a licence's copyright line, a
    // driver of the original's melee roster, an algorithm named after its author
    private static readonly string[] Allowed =
    [
        "noreply@anthropic.com", "@users.noreply.github.com", "@example.com", "@example.org",
        "daniel@constexpr.org",          // innoextract's copyright notice, kept as its zlib licence asks (THIRD-PARTY-NOTICES.txt)
        "James Nicely",                  // a driver of the original's melee roster (MeleeDrivers)
        "Andrew's monotone chain",       // the convex hull algorithm (named after its author, 1979)
    ];

    private static readonly string[] Docs = [".md", ".txt", ".html", ".tsv", ".csv", ".yaml", ".yml", ".json"];
    private static readonly string[] HashComments = [".py", ".sh", ".ps1", ".toml", ".cfg", ".nix", ".gd"];

    [Fact]
    public void TheTrackedTreeHoldsNoOriginalAddressesPrivateToolingOrPersonalDetails()
    {
        if (Root() is not { } root || Tracked(root) is not { } files) return;   // not a git checkout (a source zip): nothing to check
        var hits = new List<string>();
        foreach (var rel in files)
        {
            string ext = Path.GetExtension(rel).ToLowerInvariant();
            if (Binary.Contains(ext)) continue;
            var path = Path.Combine(root, rel);
            if (!File.Exists(path)) continue;
            int n = 0;
            bool doc = Docs.Contains(ext), md = ext == ".md";
            foreach (var line in File.ReadLines(path))
            {
                n++;
                if (Anywhere.IsMatch(line) || CommentAddress.IsMatch(line) || (md ? DocGlobal : CommentGlobal).IsMatch(line)
                    || Hit(line, doc, HashComments.Contains(ext), email: !LicenceText(rel)))
                    hits.Add($"{rel}:{n}: {line.Trim()}");
            }
        }
        Assert.True(hits.Count == 0, "found:\n" + string.Join("\n", hits.Take(50)));
    }

    [Theory]
    [InlineData("| a rule | the step (`physics_" + "ApplyFriction` 0x43" + "c850) |", true, true)]
    [InlineData("    // the original (0x41" + "8920..0x418" + "c3b) tests the point", false, true)]
    [InlineData("    int Dim = 0x454545; // a grey", false, false)]
    [InlineData("    int Dim = 0x4" + "6d6d6;", false, false)]
    [InlineData("    /// a node's flag 0x400000 or 0x800000", false, false)]
    [InlineData("    hdr = 0x1000 | 0x400000 | 0x8  # caps", false, false)]
    [InlineData("see " + "sub" + "_43c850", true, true)]
    [InlineData("the original's " + "ai_" + "FireWeapons", true, true)]
    [InlineData("mail me at someone@" + "gmail.com", true, true)]
    [InlineData("SoundFiles.Cut(\"06sgc15@1625-2895.wav\")", false, false)]
    [InlineData("Co-Authored-By: Claude <noreply@" + "anthropic.com>", true, false)]
    [InlineData(@"DownloadsScan.SystemFolders(Os.Windows, @""C:\Users\p"")", false, false)]
    [InlineData(@"C:\Us" + @"ers\somebody\Downloads", true, true)]
    [InlineData("C:/" + "Users/some" + "body/Downloads", true, true)]
    [InlineData("192.0.2.81 and VisualStudioVersion = 10.0.40219.1", true, false)]
    [InlineData("192.168" + ".1.81", true, true)]
    [InlineData("100.113" + ".196.47", true, true)]
    [InlineData("the town of Andrews, Texas", true, false)]
    [InlineData("And" + "rew's Mac", true, true)]
    public void ThePatternsCatchWhatTheyAreFor(string line, bool doc, bool hit) => Assert.Equal(hit, Hit(line, doc, hashComments: true));

    // a font's own licence file, whose copyright line names its author's address (the OFL asks for it to be kept)
    private static bool LicenceText(string rel) => Path.GetFileName(rel) is "OFL.txt" or "LICENSE.txt";

    private static bool Hit(string line, bool doc, bool hashComments, bool email = true)
    {
        string text = Allowed.Aggregate(line, (l, a) => l.Replace(a, "", StringComparison.Ordinal));
        string comment = doc ? text : CommentOf(text, hashComments);
        return ImageAddress.Matches(comment).Any(m => IsAddress(m.Groups[2].Value)) || Label.IsMatch(comment)
            || (email && Email.IsMatch(text)) || Personal.IsMatch(text);
    }

    // the comment part of a code line: from // (or # in a script), or the whole of a /* */ continuation line
    private static string CommentOf(string line, bool hashComments)
    {
        string t = line.TrimStart();
        if (t.StartsWith('*') || t.StartsWith("<!--")) return line;
        int i = line.IndexOf("//", StringComparison.Ordinal);
        if (hashComments) { int h = line.IndexOf('#'); if (h >= 0 && (i < 0 || h < i)) i = h; }
        return i < 0 ? "" : line[i..];
    }

    // six hex digits of an image address: not a round flag value (low 16 bits clear), not a grey (three equal bytes)
    private static bool IsAddress(string hex6)
    {
        int v = Convert.ToInt32(hex6, 16);
        if ((v & 0xffff) == 0) return false;
        return !(hex6[0..2] == hex6[2..4] && hex6[2..4] == hex6[4..6]);
    }

    private static string? Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "I76.sln")) && (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git")))) return d.FullName;
        return null;
    }

    private static List<string>? Tracked(string root)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("git", "ls-files -z") { WorkingDirectory = root, RedirectStandardOutput = true, UseShellExecute = false });
            if (p is null) return null;
            var all = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 ? [.. all.Split('\0', StringSplitOptions.RemoveEmptyEntries)] : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }   // no git on the machine
    }
}
