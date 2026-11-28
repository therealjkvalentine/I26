using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Vfs;
using I76.Sim.Missions;
using Xunit;
using Xunit.Abstractions;

namespace I76.Sim.Tests;

/// <summary>
/// Builder v13 (docs/remix-missions.md "Builder v13"): what a generated job triggers at the radar's range, starts where a crew left alone
/// stays put, T11's civilians off the Pecos bridge, every yard with a way out.
/// </summary>
[Collection("remix")]
public class RemixJobs13Tests(ITestOutputHelper output)
{
    private static RemixSpec Rolled(int seed, string id = "xj13") =>
        RemixDirector.Roll(seed, new RemixDirector.JobAsk { Id = id, Challenge = RemixRun.Challenges[seed % 4] });

    /// <summary>
    /// The owner: "since the radar is 600m that (or a tiny bit more) should be the range at which things trigger". What the player is meant to
    /// see begin (an intercept's convoy rolling, a raid's trucks pulling out) starts at 600-650 m; a civilian is put on the road only beyond the
    /// radar; the ambushers keep the original's wake distances (100-300 m); a trap's convoy keeps its timing (no distance roll).
    /// </summary>
    [Fact]
    public void WhatIsMeantToBeSeenStartsAtTheRadarsRange()
    {
        Assert.InRange(RemixDirector.SeenRange, RemixDirector.RadarRange, 650);
        Assert.True(RemixTraffic.Unseen > RemixDirector.RadarRange);
        int convoys = 0, pullouts = 0;
        for (int seed = 1; seed <= 500; seed++)
        {
            var o = Rolled(seed).Objective;
            if (o.Template == "intercept") { convoys++; Assert.InRange(o.Convoy!.Roll, RemixDirector.RadarRange, 650); }
            if (o.Template == "ambush") Assert.Equal(0, o.Convoy!.Roll);
            if (o.Pullout is { } p) { pullouts++; Assert.InRange(p.Alert, RemixDirector.RadarRange, 650); }
            foreach (var s in o.Sleepers) Assert.InRange(s.Wake, 100, 300);
        }
        output.WriteLine($"{convoys} intercepts, {pullouts} raids with trucks that pull out");
        Assert.True(convoys > 30 && pullouts > 30);
    }

    /// <summary>Every yard has a way out along the roads (T11's riverbed and T09's east track, which had none that drove, are no yards).</summary>
    [Fact]
    public void EveryYardHasAWayOut()
    {
        foreach (var t in RemixNodes.Builtin())
            foreach (var y in t.Of("yard"))
                Assert.True(t.Pullouts.Any(p => p.Yard == y.Name), $"{t.Base} {y.Name}");
    }

    /// <summary>T11's civilians keep off the Pecos bridge (its truss turned them off the deck): none of their routes crosses it.</summary>
    [Fact]
    public void TheCiviliansKeepOffThePecosBridge()
    {
        var t11 = RemixNodes.Builtin().First(t => t.Base == "t11");
        foreach (var r in RemixTraffic.Candidates(t11))
            Assert.DoesNotContain(r.Points, p => p[0] is > 3400 and < 3800 && p[1] is > 48800 and < 49000);
        Assert.NotEmpty(RemixTraffic.Candidates(t11));
    }

    /// <summary>
    /// Every place a job may start at has a rest (RemixRest): the director starts the player there, and a crew of eight put down at it and
    /// left alone 20 s moves no seat more than 2 m (the maps' grades roll a car nobody touches 15-400 m), as the install's physics measures it.
    /// A place with none within reach (an empty rest) is no start, and those are few.
    /// </summary>
    [Fact]
    public void EveryStartHasARestWhereACrewStaysPut()
    {
        if (SnapshotRig.Install is not { } d) return;
        var install = new GameInstall(d);
        var bad = new List<string>();
        int n = 0, none = 0;
        foreach (var t in RemixNodes.Builtin())
        {
            var places = t.Starts.Select(s => ($"start {s.Name}", s.Rest))
                .Concat(t.Nodes.Where(x => x.Kinds.Any(k => k is "start" or "pickup" or "home" or "hideout") && (!x.IsInside || x.Kinds.Contains("start"))).Select(x => ($"node {x.Name}", x.Rest)))
                .Concat(t.Routes.Where(r => r.Escort && r.Points.Count >= 2).Select(r => ($"escort route {r.Name}", r.Rest)));
            foreach (var (name, rest) in places)
            {
                n++;
                if (rest is []) { none++; continue; }   // none within reach: the director never starts there
                if (rest is not [var x, var z, var h]) { bad.Add($"{t.Base} {name}: no rest"); continue; }
                double drift = RemixRest.Drift(install, t.Base, [x, z], h) ?? double.NaN;
                if (!(drift <= RemixRest.Still)) bad.Add($"{t.Base} {name}: a seat moved {drift:0.0} m");
            }
        }
        output.WriteLine($"{n} places, {none} with no still pose within reach (no starts), {bad.Count} without a rest that holds");
        Assert.True(none * 5 < n, $"{none} of {n} places are no starts");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>
    /// The map's own gun emplacements a job keeps (T11's riverbed field, T12's helipad, T15's mesa: on the enemy's side) are the tables' `guns`, and
    /// a start keeps its clearance from them: under builder v12, 39 of 500 rolled jobs started 77-480 m from one, and T12's helipad turrets
    /// shot an idle crew dead in 15 s (the "stalled" Roswell ambushes).
    /// </summary>
    [Fact]
    public void TheMapsGunsAreTheInstallsAndStartsKeepClearOfThem()
    {
        if (SnapshotRig.Install is not { } d) return;
        var install = new GameInstall(d);
        var tables = RemixNodes.Builtin();
        foreach (var t in tables)
            Assert.Equal(RemixRest.Guns(install, t).Select(p => (p[0], p[1])), t.Guns.Select(p => (p[0], p[1])));
        int near = 0;
        for (int seed = 1; seed <= 500; seed++)
        {
            var spec = Rolled(seed);
            var map = tables.First(t => t.Base == spec.Base);
            if (map.Guns.Any(g => System.Math.Sqrt((g[0] - spec.Start!.At[0]) * (g[0] - spec.Start.At[0]) + (g[1] - spec.Start.At[1]) * (g[1] - spec.Start.At[1])) < 450)) near++;
        }
        Assert.Equal(0, near);
    }
}
