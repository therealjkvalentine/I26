using I76.Formats;
using I76.Formats.Assembly;
using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Vfs;
using I76.Sim.Session;

namespace I76.Sim.Missions;

/// <summary>
/// Where a crew is put down so that it stays put (docs/remix-missions.md "Starts"): a car left alone on the maps' grades (0.6 degrees is
/// enough) rolls 15-400 m in 20 s, nobody at the controls, as it does in the original's physics. For each place a job may start the
/// player at (a table's start, a node a start may use, an escort route's start), the nearest pose (a point on the roads or the ground
/// near it and a heading: the place's own, then the two across the slope) at which a crew of <see cref="Crew"/> built as the co-op
/// server builds it, left alone for <see cref="Seconds"/>, moves no seat more than <see cref="Still"/> metres, keeping the boundaries'
/// margins. The node tables' `rest:` values (i76 remix rest prints them; RemixJobs13Tests holds every one to the install).
/// </summary>
public static class RemixRest
{
    public const int Crew = 8;
    public const float Seconds = 20, Still = 2;
    /// <summary>How far from the place a rest may be.</summary>
    public const double Reach = 90;

    /// <summary>The places of a table a job may start at, with the heading a start there would have: (name, point, heading, fixed heading).</summary>
    public static IEnumerable<(string Name, double[] At, double Heading, bool Fixed)> Places(RemixNodes t)
    {
        foreach (var s in t.Starts) yield return (s.Name, s.At, s.Heading, false);
        foreach (var n in t.Nodes.Where(n => n.Kinds.Any(k => k is "start" or "pickup" or "home" or "hideout") && (!n.IsInside || n.Kinds.Contains("start"))))
            yield return (n.Name, n.At, n.Heading ?? 0, n.Heading is not null && n.IsInside);
        foreach (var r in t.Routes.Where(r => r.Escort && r.Points.Count >= 2))
        {
            double[] p0 = r.Points[0], p1 = r.Points[1];
            double hd = DetMath.Atan2(p1[0] - p0[0], p1[1] - p0[1]), d = 35;
            yield return ("route:" + r.Name, [p0[0] - d * DetMath.Sin(hd), p0[1] - d * DetMath.Cos(hd)], (hd * 180 / System.Math.PI + 360) % 360, true);
        }
    }

    /// <summary>The largest distance any seat of a crew put down at a pose moves on its own (null: the build failed).</summary>
    public static double? Drift(GameInstall install, string mapBase, double[] at, double heading, int crew = Crew, float seconds = Seconds)
    {
        var spec = new RemixSpec { Id = "xrest", Title = "REST", Base = mapBase, Start = new PoseSpec { At = at, Heading = heading } };
        spec.Places["home"] = [[at[0] + 3000, at[1]]];
        spec.Objective.Template = "deliver";
        spec.Objective.Home = new ZoneSpec { Place = "home", Radius = 10 };
        spec.Text.Objectives.Add("x");
        spec.Text.Failures.AddRange(["a", "b"]);
        string dir = Path.Combine(Path.GetTempPath(), "i26-remix-rest-" + Environment.ProcessId);
        var keep = GameInstall.UserMissionDir;
        GameInstall.UserMissionDir = dir;
        try
        {
            RemixBuilder.Build(install, spec).WriteTo(dir);
            var vfs = new AssetVfs(install);
            var asm = new ModelAssembler(vfs);
            var coop = crew > 1 ? new CoopSetup(Enumerable.Repeat<string?>(null, crew).ToList()) { RespawnDelay = 1e6f } : null;
            var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission(spec.Id)!), asm, "vppirna1.vcf", rand: new Rng.CrtRand(1), coop: coop);
            var s = new SimSession(setup);
            var humans = coop is null ? [setup.World.Player!] : setup.Humans.ToList();
            foreach (var h in humans) s.AddDriver(h);
            var p0 = humans.Select(h => h.Pos).ToList();
            var inputs = humans.Select(_ => new CarInput()).ToArray();
            for (int k = 0; k < s.Rate.TicksFor(seconds); k++) s.Tick(inputs);
            return humans.Select((h, i) => System.Math.Sqrt((h.Pos.X - p0[i].X) * (h.Pos.X - p0[i].X) + (h.Pos.Z - p0[i].Z) * (h.Pos.Z - p0[i].Z))).Max();
        }
        catch (RemixError) { return null; }
        finally { GameInstall.UserMissionDir = keep; }
    }

    /// <summary>
    /// The nearest pose to a place at which a crew stays put: the place with its own heading first, then the across-slope headings there,
    /// then points of the roads and of the ground round it out to <see cref="Reach"/> (<paramref name="reach"/>), nearest first; each kept 350 m from the exits and
    /// 100 m from the map's edge. Null when none within reach holds.
    /// </summary>
    public static (double[] At, double Heading, double Drift, int Tried)? Find(GameInstall install, RemixNodes t, double[] at, double heading, bool fixedHeading, double reach = Reach, double flat = 1.5)
    {
        var path = install.FindMission(t.Base)!;
        var msn = new MissionFile(path);
        var ter = TerrainTiles.Load(msn, MissionWorld.FindTerrain(install, msn)!);
        var exits = RemixBounds.Exits(path);
        var roads = RemixTraffic.Roads(msn);
        bool Ok(double[] p)
        {
            var v = new System.Numerics.Vector2((float)p[0], (float)p[1]);
            return RemixBounds.ExitDistance(exits, v) >= RemixBoundsTable.PlaceMargin && RemixBounds.EdgeDistance(ter, v, RemixBoundsTable.EdgeMargin + 10) >= RemixBoundsTable.EdgeMargin;
        }
        double D(double[] a, double[] b) => System.Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
        // the points: the place, the roads' samples near it, a ring grid of the ground; nearest first (a road point before a ground one at the same distance)
        var pts = new List<(double[] P, double Key)> { (at, 0) };
        foreach (var r in roads)
        {
            double d = D([r.X, r.Z], at);
            if (d > 4 && d <= reach) pts.Add(([System.Math.Round(r.X), System.Math.Round(r.Z)], d));
        }
        for (double rad = 10; rad <= reach; rad += 10)
            for (int k = 0; k < 12; k++)
            {
                double a = k * System.Math.PI / 6;
                pts.Add(([System.Math.Round(at[0] + rad * DetMath.Sin(a)), System.Math.Round(at[1] + rad * DetMath.Cos(a))], rad * 1.5));
            }
        int tried = 0;
        foreach (var (p, _) in pts.OrderBy(x => x.Key).ThenBy(x => x.P[0]).ThenBy(x => x.P[1]).Where(x => Ok(x.P)).Take(reach > Reach ? 160 : 60))
        {
            var (gx, gz) = RemixBuilder.Gradient(ter, p[0], p[1]);
            double down = DetMath.Atan2(-gx, -gz) * 180 / System.Math.PI;
            var heads = new List<double> { heading };
            if (!fixedHeading)
            {
                heads.Add((heading + 180) % 360);
                double h1 = (down + 90 + 360) % 360, h2 = (down - 90 + 360) % 360;
                heads.AddRange(Diff(h1, heading) <= Diff(h2, heading) ? [h1, h2] : [h2, h1]);
            }
            foreach (var h in heads)
            {
                // only a pose whose ground (the car, and where a crew of eight forms behind and beside it) is nearly level is worth driving
                double hr = h * System.Math.PI / 180, fx = DetMath.Sin(hr), fz = DetMath.Cos(hr);
                bool level = p == at || RemixBuilder.Slope(ter, p[0], p[1]) <= flat
                    && new[] { (0.0, -15.0), (0.0, -30.0), (10.0, -10.0), (-10.0, -10.0), (10.0, -25.0), (-10.0, -25.0) }
                        .All(o => RemixBuilder.Slope(ter, p[0] + o.Item2 * fx + o.Item1 * fz, p[1] + o.Item2 * fz - o.Item1 * fx) <= 2 * flat);
                if (!level) continue;
                tried++;
                if (Drift(install, t.Base, p, System.Math.Round(h)) is { } d && d <= Still) return (p, System.Math.Round(h), d, tried);
            }
        }
        return null;
    }

    /// <summary>
    /// The gun emplacements a generated job on a map keeps (the stock map's turrets on the enemy's side: T11's Ocean 5 field, T12's helipad, T15's
    /// mesa), as a built job has them: the node tables' `guns:` (i76 remix guns; RemixJobs13Tests). A start keeps its clearance from them as
    /// from any hostile (the owner: "don't start anyone in the midst of a bunch of enemies"): T12's three shot a crew dead where its start had moved.
    /// </summary>
    public static List<double[]> Guns(GameInstall install, RemixNodes t)
    {
        var sp = new RemixSpec { Id = "xguns", Title = "GUNS", Base = t.Base, Start = new PoseSpec { At = t.Starts[0].At, Heading = t.Starts[0].Heading } };
        sp.Places["home"] = [[t.Starts[0].At[0] + 3000, t.Starts[0].At[1]]];
        sp.Objective.Template = "deliver";
        sp.Objective.Home = new ZoneSpec { Place = "home", Radius = 10 };
        sp.Text.Objectives.Add("x");
        sp.Text.Failures.AddRange(["a", "b"]);
        string dir = Path.Combine(Path.GetTempPath(), "i26-remix-guns-" + Environment.ProcessId);
        var keep = GameInstall.UserMissionDir;
        GameInstall.UserMissionDir = dir;
        try
        {
            RemixBuilder.Build(install, sp).WriteTo(dir);
            var vfs = new AssetVfs(install);
            var asm = new ModelAssembler(vfs);
            var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission(sp.Id)!), asm, "vppirna1.vcf", rand: new Rng.CrtRand(1), seed: 1);
            return [.. setup.World.Vehicles.Where(v => v.IsEmplacement && setup.Entities.FirstOrDefault(e => e.Vehicle == v)?.Team == RemixRoles.EnemyTeam)
                .Select(v => new[] { System.Math.Round(v.Pos.X), System.Math.Round(v.Pos.Z) })];
        }
        finally { GameInstall.UserMissionDir = keep; }
    }

    private static double Diff(double a, double b) => System.Math.Abs(((a - b) % 360 + 540) % 360 - 180);
}
