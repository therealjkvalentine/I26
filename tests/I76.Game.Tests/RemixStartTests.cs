using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Tests;
using I76.Formats.Vfs;
using I76.Game.Ui;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// A roguetrip job's first seconds (the owner: "dont need to open the notepad at the start of the mission anymore now that we have it
/// in the selection and loading screens"): it no longer opens on its notepad; RANDOM JOB's still does; the loading card carries the
/// notepad's words (the objectives shown at the start and the notes).
/// </summary>
[Collection("remix user dir")]
public class RemixStartTests
{
    [Fact]
    public void ARoguetripJobDoesNotOpenOnItsNotepad()
    {
        Assert.False(RemixStart.OpensNotepad(roguetrip: true, voiceShots: false));
        Assert.True(RemixStart.OpensNotepad(roguetrip: false, voiceShots: false));    // RANDOM JOB, as before
        Assert.False(RemixStart.OpensNotepad(roguetrip: false, voiceShots: true));
        // the game asks with the launch's roguetrip flag (and only a remix's opening asks at all: stock missions never opened it)
        var main = File.ReadAllText(Path.Combine(Repo(), "game", "Scripts", "Boot", "Main.cs"));
        Assert.Contains("RemixStart.OpensNotepad(_launch is { Roguetrip: true }", main);    }

    /// <summary>The loading card's column for a run's first job: every objective shown at the start, then each note, as the notepad has them.</summary>
    [InstallFact]
    public void TheLoadingCardCarriesTheNotepadsWords()
    {
        var dir = Path.Combine(Path.GetTempPath(), "i26-remixstart-" + Environment.ProcessId);
        var was = GameInstall.UserMissionDir;
        try
        {
            GameInstall.UserMissionDir = dir;
            var run = RemixRun.Start(4242, "vppirna1.vcf", "", "", 0);
            var tables = RemixNodes.Builtin();
            var spec = run.Spec(run.Offers(tables)[0], tables);
            RemixBuilder.Build(TestInstall.Install, spec).WriteTo(dir);
            var text = ObjectiveText.Parse(File.ReadAllText(Path.Combine(dir, spec.Id + ".npt")));
            var lines = RemixStart.CardLines(text, spec.Text.Notes);
            var shown = text.Objectives.Where(o => !o.Hidden).ToList();
            Assert.NotEmpty(shown);
            Assert.Equal(shown.Count + 1 + spec.Text.Notes.Count, lines.Count);
            Assert.Equal("", lines[shown.Count]);
            Assert.Equal(spec.Text.Notes, lines.Skip(shown.Count + 1));
            Assert.All(lines.Take(shown.Count), l => Assert.True(l.Length > 0 && char.IsUpper(l[0]), l));
        }
        finally
        {
            GameInstall.UserMissionDir = was;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "I76.sln"))) d = d.Parent;
        return d!.FullName;
    }
}
