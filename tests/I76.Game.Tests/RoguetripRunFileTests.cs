using I76.Formats.Remix;
using I76.Game.Shell;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// The run kept between launches (run.yaml) and the player's RUN MENU (RoguetripScreen.Run.cs): a run comes back from its file as it
/// was, a run of another builder version is noticed and never played on as if nothing changed, RESTART gives the same number from job
/// one in the car picked for it, and the menu offers each choice.
/// </summary>
public class RoguetripRunFileTests
{
    private static readonly IReadOnlyList<RemixNodes> Tables = RemixNodes.Builtin();

    /// <summary>A run two jobs in (a win with its salvage, a bust), its car worn: saved and read back, everything the screens use is the same.</summary>
    private static RemixRun TwoJobsIn()
    {
        var run = RemixRun.Start(4242, "vppirna1.vcf", "Groove", "Leprechaun", 3);
        var o = run.Offers(Tables);
        run.Take(o[1]);
        run.Log.Add("remix: RUN 004242 JOB 1/4 ...");
        run.Finish(RemixRun.Outcome.Won, 3, new RunCar { ArmourLeft = 61, ChassisLeft = 80, AmmoLeft = 40, Armour = [10, 20, 30, 40], ArmourMax = [50, 50, 50, 50] }, "");
        run.Debriefed();
        run.Salvaged("{\"parts\":[]}", run.State);
        run.Take(run.Offers(Tables)[0]);
        run.Finish(RemixRun.Outcome.Bust, 1, run.State, "The convoy got through.");
        run.Debriefed();
        return run;
    }

    [Fact]
    public void ARunComesBackFromItsFileAsItWas()
    {
        var dir = Path.Combine(Path.GetTempPath(), "i26-runfile-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            var run = TwoJobsIn();
            run.Save(dir);
            var back = RemixRun.Load(dir)!;
            Assert.Equal(run.ToYaml(), back.ToYaml());
            Assert.Equal((4242, "choose", 2, 1, 1, 4), (back.Number, back.Phase, back.Legs.Count, back.Won, back.Busts, back.Kills));
            Assert.Equal(61, back.State!.ArmourLeft);
            Assert.Equal(RemixBuilder.Version, back.Builder);
            Assert.False(back.Stale);
            Assert.True(back.Begun);
            // the next offers are the same from the file as in memory
            Assert.Equal(run.Offers(Tables).Select(x => x.Seed), back.Offers(Tables).Select(x => x.Seed));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>A run saved by an older builder is stale (its number rolls other jobs now) until it is restarted; a finished one never is.</summary>
    [Fact]
    public void AnOlderBuildersRunIsStaleAndSaysWhichVersion()
    {
        var yaml = TwoJobsIn().ToYaml().Replace($"builder: {RemixBuilder.Version}", $"builder: {RemixBuilder.Version - 1}");
        var old = RemixRun.Parse(yaml);
        Assert.Equal(RemixBuilder.Version - 1, old.Builder);
        Assert.True(old.Stale);
        var lines = RoguetripScreen.StaleLines(old);
        Assert.Contains($"v{RemixBuilder.Version - 1}", lines[0]);
        Assert.Contains($"v{RemixBuilder.Version}", lines[1]);
        Assert.Contains("004242", lines[0]);
        Assert.All(lines, l => Assert.True(l.Length <= RoguetripScreen.ReceiptChars, l));   // the receipt's width in its hand
        foreach (var w in new[] { "restart", "new", "abandon" }) Assert.All(RoguetripScreen.AskLines(w, old), l => Assert.True(l.Length <= RoguetripScreen.ReceiptChars, l));
        // restarted: the current builder, nothing stale
        Assert.False(old.Restarted().Stale);
        // a file written before the field existed reads as version 0, and is stale too
        var none = RemixRun.Parse(System.Text.RegularExpressions.Regex.Replace(yaml, @"(?m)^builder: \d+\r?\n", ""));
        Assert.Equal(0, none.Builder);
        Assert.True(none.Stale);
        Assert.Contains("v0", RoguetripScreen.StaleLines(none)[0]);
        old.Phase = "done";
        Assert.False(old.Stale);
    }

    /// <summary>RESTART: the same number from job one, in the car picked for it as built, the offers of job one again.</summary>
    [Fact]
    public void RestartGivesTheSameNumberFromJobOneInThePickedCar()
    {
        var run = TwoJobsIn();
        var first = RemixRun.Start(4242, "vppirna1.vcf", "Groove", "Leprechaun", 3).Offers(Tables);
        var r = run.Restarted();
        Assert.Equal((4242, "vppirna1.vcf", "Groove", "Leprechaun", 3), (r.Number, r.Car, r.Driver, r.Model, r.ModelIndex));
        Assert.Equal(("choose", 0, 0, 0, 0), (r.Phase, r.Legs.Count, r.Won, r.Busts, r.Kills));
        Assert.Null(r.State);
        Assert.Null(r.Inventory);
        Assert.Empty(r.Log);
        Assert.Equal("", r.Map);
        Assert.False(r.Begun);
        Assert.Equal(first.Select(o => (o.Map, o.Template, o.Seed)), r.Offers(Tables).Select(o => (o.Map, o.Template, o.Seed)));
    }

    /// <summary>The menu's rows: a run under way can be continued, restarted, replaced or abandoned; a finished one played again or replaced; co-op has no abandon.</summary>
    [Fact]
    public void TheRunMenuOffersEachChoice()
    {
        var run = TwoJobsIn();
        Assert.Equal(["Continue", "Restart run", "New run...", "Abandon run"], RoguetripScreen.RunMenuRows(run));
        Assert.Equal(["Continue", "Restart run", "New run..."], RoguetripScreen.RunMenuRows(run, coop: true));
        Assert.Equal("RUN 004242", RoguetripScreen.RunMenuHeader(run));
        run.Phase = "over";
        Assert.Equal(["Run it again", "New run..."], RoguetripScreen.RunMenuRows(run));
    }
}
