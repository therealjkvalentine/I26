using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Vfs;
using Xunit;

namespace I76.Sim.Tests;

/// <summary>
/// Who speaks to Groove in a generated job (a roguetrip's or RANDOM JOB's): Jade is dead by the time he drives, so no line of hers is
/// said, none of the text names her, and no clip of hers is kept in a built job (the stock library routines' included). The stock
/// clip stems say their speaker: sgc Groove, sta and tau Taurus, jad Jade.
/// </summary>
[Collection("remix")]
public class RemixSpeakersTests
{
    private static bool Jade(string sound)
    {
        var stem = Path.GetFileNameWithoutExtension(sound);
        if (RemixVoice.Of(stem) is { } line) return line.Voice == "jade";
        return stem.Length >= 5 && stem.Substring(2, 3).Equals("jad", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NoLineOfJadesIsSaid()
    {
        Assert.Contains(RemixVoice.Lines, l => l.Voice == "jade");   // the approved set keeps them, never said
        Assert.All(RemixVoice.Lines.Where(l => l.Voice == "jade"), l => Assert.NotNull(l.Unused));
        foreach (var m in RemixVoice.Moments)
            Assert.DoesNotContain(RemixVoice.Lines.Where(l => l.Unused is null && l.Moments.Contains(m)), l => l.Voice == "jade");
        // no line said names her either
        Assert.DoesNotContain(RemixVoice.Lines.Where(l => l.Unused is null), l => l.Text.Contains("Jade", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(RemixDirector.Words.Keys, Jade);
    }

    /// <summary>Three hundred rolled jobs and four roguetrips' offers: no radio sound of Jade's, no word of her in the objectives, notes or failures.</summary>
    [Fact]
    public void NoRolledJobOrRoguetripGivesJadeAWord()
    {
        var tables = RemixNodes.Builtin();
        var specs = new List<RemixSpec>();
        for (int seed = 1; seed <= 300; seed++) specs.Add(RemixDirector.Roll(seed, new RemixDirector.JobAsk { Tables = tables, Map = tables[(seed - 1) % tables.Count].Base }));
        foreach (int n in new[] { 1, 4242, 166299, 277165 })
        {
            var run = RemixRun.Start(n, "vppirna1.vcf", "", "", 0);
            specs.AddRange(run.Offers(tables).Select(o => run.Spec(o, tables)));
        }
        foreach (var spec in specs)
        {
            var sounds = spec.Radio.All.Concat(spec.Objective.Reinforce.Select(r => r.Say).OfType<string>()).ToList();
            Assert.DoesNotContain(sounds, Jade);
            var words = spec.Text.Objectives.Concat(spec.Text.Notes).Concat(spec.Text.Failures).Append(spec.Title);
            Assert.DoesNotContain(words, w => w.Contains("Jade", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>A job built on each base map keeps the stock library's routines (leaving the map, taunts, hit chatter): none says a clip of Jade's.</summary>
    [Fact]
    public void NoBuiltJobKeepsAClipOfJades()
    {
        if (SnapshotRig.Install is not { } inst) return;
        var dir = Path.Combine(Path.GetTempPath(), "i26-remix-speakers-" + Environment.ProcessId);
        var was = GameInstall.UserMissionDir;
        GameInstall.UserMissionDir = dir;
        try
        {
            var install = new GameInstall(inst);
            var problems = new List<string>();
            int built = 0;
            foreach (var t in RemixNodes.Builtin().Where(t => !t.Nitro))
                foreach (var k in RemixDirector.Templates.Where(k => RemixDirector.Allows(t, k)).Take(2))
                {
                    var spec = RemixDirector.Roll(7, new RemixDirector.JobAsk { Map = t.Base, Template = k, Id = "xspk" });
                    RemixBuilder.Build(install, spec).WriteTo(dir);
                    var p = new MissionFile(Path.Combine(dir, "xspk.msn")).ReadFsmProgram();
                    built++;
                    problems.AddRange((p?.Sounds ?? []).Where(Jade).Select(s => $"{t.Base} {k}: {s}"));
                }
            Assert.True(built >= 16, $"{built} jobs built");
            Assert.Empty(problems);
        }
        finally
        {
            GameInstall.UserMissionDir = was;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
