using I76.Formats.Mission;

namespace I76.Formats.Remix;

/// <summary>
/// Buildings set down at a dead end the job sends the player to (docs/remix-missions.md "Destinations"; the owner: "add buildings to the
/// 'dead ends' ... to make them seem more like destinations"): where a place the player must reach (a pickup, Skeeter's or Taurus' place, a
/// way out, an escort's goal) lies within <see cref="Near"/> of a road's end that no other road meets, two or three of the map's own small
/// buildings (its houses, barns, sheds, water tanks; an oil field's pumps), or the base game's farm set where the map has none of them,
/// stand round the end of the road: never on a road (each clear of every road's centre line by its radius and more), never on the place
/// itself, the start or a car, nor on another building. Done by the builder, which reads the roads; the props it adds are written into the
/// description (marked <see cref="PropSpec.Decor"/>), so the check holds them as any prop and a rebuild adds none twice.
/// </summary>
public static class RemixDecor
{
    /// <summary>A place this near a dead end is dressed.</summary>
    public const double Near = 80;

    /// <summary>The objects a dead end may be dressed with and each one's bounding radius in metres (i76 remix survey --radii; RemixJobs12Tests).</summary>
    public static readonly Dictionary<string, double> Radius = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bhhouse1"] = 9, ["bhhouse2"] = 9, ["bhihous1"] = 11, ["bhjhous1"] = 17, ["bhbarn1"] = 16, ["bhmfarm1"] = 14,
        ["ashack1"] = 3, ["ahut1"] = 4, ["awatert1"] = 8, ["ayhay1"] = 6, ["amoilpm2"] = 7,
    };

    /// <summary>The base game's farm set, for a map that places none of the above.</summary>
    public static readonly string[] Fallback = ["bhhouse1", "ashack1", "awatert1", "ayhay1"];

    /// <summary>The ends of a map's roads that no other road meets (within 40 m), each with the way the road comes into it (a unit vector).</summary>
    public static List<(double[] At, double[] In)> DeadEnds(MissionFile msn)
    {
        var segs = msn.RoadSegments().Select(s => s.Points.Select(q => q.Raw.Length >= 24
            ? new[] { (double)(Bin.F32(q.Raw, 0) + Bin.F32(q.Raw, 12)) / 2, (double)(Bin.F32(q.Raw, 8) + Bin.F32(q.Raw, 20)) / 2 }
            : new[] { (double)q.X, (double)q.Z }).ToList()).Where(s => s.Count > 1).ToList();
        var o = new List<(double[], double[])>();
        foreach (var s in segs)
            foreach (bool last in new[] { false, true })
            {
                var e = last ? s[^1] : s[0];
                if (segs.Any(x => !ReferenceEquals(x, s) && x.Any(q => Dist(q, e) < 40))) continue;
                // the way in: from the road 30 m (or the nearest point) back from the end
                var back = (last ? Enumerable.Reverse(s) : s).Skip(1).FirstOrDefault(q => Dist(q, e) >= 30) ?? (last ? s[^2] : s[1]);
                double d = Math.Max(1e-6, Dist(back, e));
                o.Add((e, [(e[0] - back[0]) / d, (e[1] - back[1]) / d]));
            }
        return o;
    }

    /// <summary>The places of a job the player must reach that a dead end can dress: (place name, point).</summary>
    public static IEnumerable<(string Place, double[] At)> Places(RemixSpec spec)
    {
        var o = spec.Objective;
        foreach (var z in new[] { o.Pickup, o.Home, o.Hideout, o.Finish, o.Escape, o.Escort?.Goal })
            if (z is not null && spec.Places.TryGetValue(z.Place, out var p) && p.Count > 0) yield return (z.Place, p[0]);
    }

    /// <summary>
    /// The props for the job's dead-end places (none when the description already has them). <paramref name="buildings"/> are the map's
    /// structures (name and point), <paramref name="ground"/> the terrain's height at a point.
    /// </summary>
    public static List<PropSpec> Plan(RemixSpec spec, MissionFile msn, IReadOnlyList<(string Name, double X, double Z)> buildings, Func<double, double, double> ground)
    {
        var o = new List<PropSpec>();
        if (spec.Props.Any(p => p.Decor)) return o;
        var ends = DeadEnds(msn);
        if (ends.Count == 0) return o;
        var roads = RemixTraffic.Roads(msn);
        var own = buildings.Select(b => b.Name).Where(Radius.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var set = own.Count > 0 ? own : [.. Fallback];
        var taken = buildings.Select(b => (b.X, b.Z, R: Radius.GetValueOrDefault(b.Name, 12.0))).ToList();
        var done = new List<double[]>();
        uint h = unchecked((uint)spec.Seed * 2654435761u + 0x9E37u);
        int Next(int n) { h ^= h << 13; h ^= h >> 17; h ^= h << 5; return (int)(h % (uint)n); }
        foreach (var (place, at) in Places(spec).OrderBy(p => p.Place, StringComparer.Ordinal))
        {
            var end = ends.Where(e => Dist(e.At, at) < Near).OrderBy(e => Dist(e.At, at)).Select(e => ((double[], double[])?)e).FirstOrDefault();
            if (end is not { } de || done.Any(d => Dist(d, de.Item1) < 1)) continue;
            done.Add(de.Item1);
            var (e, u) = de;
            double[] side = [u[1], -u[0]];
            int want = 2 + Next(2), put = 0;
            for (int k = 0; k < 12 && put < want; k++)
            {
                string obj = set[Next(set.Count)];
                double r = Radius[obj];
                // round the end of the road: beyond it, beside it, a little back along it on either side
                (double A, double S)[] spots = [(r + 14, 0), (r + 10, r + 12), (r + 10, -(r + 12)), (0, r + 16), (0, -(r + 16)), (-(r + 22), r + 14), (-(r + 22), -(r + 14)), (r + 28, r + 6), (r + 28, -(r + 6))];
                // then rings round the end, any way but back down the road
                var rings = new List<(double, double)>();
                foreach (double rr in new[] { r + 18, r + 32, r + 48 })
                    for (int b = 0; b < 12; b++)
                    {
                        double ang = b * Math.PI / 6;
                        double a = rr * DetMath.Cos(ang), sd = rr * DetMath.Sin(ang);
                        if (a < -0.5 * rr && Math.Abs(sd) < 0.6 * rr) continue;
                        rings.Add((a, sd));
                    }
                foreach (var (a, s) in spots.Skip(Next(spots.Length)).Concat(spots).Concat(rings))
                {
                    double x = e[0] + u[0] * a + side[0] * s, z = e[1] + u[1] * a + side[1] * s;
                    double[] p = [Math.Round(x), Math.Round(z)];
                    if (roads.Any(q => (q.X - x) * (q.X - x) + (q.Z - z) * (q.Z - z) < (r + 8) * (r + 8))) continue;
                    if (Dist(p, at) < r + 15 || (spec.Start?.At is { Length: 2 } st && Dist(p, st) < r + 15)) continue;
                    if (spec.Cars.Values.Any(c => c.At.Length == 2 && Dist(c.At, p) < r + 10)) continue;
                    if (taken.Any(t => Math.Sqrt((t.X - x) * (t.X - x) + (t.Z - z) * (t.Z - z)) < t.R + r + 4)) continue;
                    if (spec.Props.Concat(o).Any(q => q.At.Length == 2 && Dist(q.At, p) < r + 12)) continue;
                    double y0 = ground(x, z);
                    if (new[] { (r, 0.0), (-r, 0.0), (0.0, r), (0.0, -r) }.Any(d => Math.Abs(ground(x + d.Item1, z + d.Item2) - y0) > 3)) continue;
                    double hd = Math.Round((DetMath.Atan2(e[0] - x, e[1] - z) * 180 / Math.PI + 360) % 360);
                    o.Add(new PropSpec { Object = obj, Type = 2, At = p, Heading = hd, Decor = true });
                    taken.Add((x, z, r));
                    put++;
                    break;
                }
            }
        }
        return o;
    }

    private static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
}
