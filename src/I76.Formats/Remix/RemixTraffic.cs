using System.Globalization;
using I76.Formats.Mission;

namespace I76.Formats.Remix;

/// <summary>
/// A civilian car of a generated job (docs/remix-missions.md "Civilian traffic"): a car of the description's (nobody's side) that, after
/// its delay (hidden at the map's lot) and no human is within <see cref="RemixTraffic.Unseen"/> of the route's start, is put there and
/// drives its route (a place: the route's points, in the way it drives) at its speed and, at the route's end, waits until no
/// human is within <see cref="RemixTraffic.Unseen"/> of it or of the route's start, then is put back at the start and drives it again: the
/// stock trip's own traffic loop (T02's "normal" cars: sit, a timer, goto a path at 30, teleport back out of the player's sight).
/// </summary>
public sealed class TrafficSpec
{
    public string Car { get; set; } = "";
    public string Route { get; set; } = "";
    public int Speed { get; set; } = 30;
    public int Delay { get; set; }
}

/// <summary>
/// Civilian traffic for generated jobs (docs/remix-missions.md "Civilian traffic"). The stock trip runs civilians on T02, T03 and T06
/// (the scripts' "normal" actors: the base game's nor*.vcf cars, no guns, nobody's side), each held a few seconds, then driven along a
/// road path at 30 (a bus at 20) with setAvoid 0, setSkill 1 and setAgg 1, and teleported back to its start when the player is not near;
/// the trip neither fails nor scolds a player who kills one (S04's scenario has Groove remark on it: gdsgc78, then gdsgc77). A job
/// draws traffic on its own SplitMix64 stream from its seed, so the rest of the roll is unchanged.
/// </summary>
public static class RemixTraffic
{
    /// <summary>The base game's civilian cars (the stock trip's normal actors' files, and norpony; norlepr and norroyl name bodies the base game lacks), and the slow ones (a bus, a truck).</summary>
    public static readonly string[] Cars = ["norclyd", "norpony", "norstag", "norvan1", "norvan2", "norvike"];
    public static readonly string[] Slow = ["norbus", "normarx"];

    /// <summary>At most this many civilians a job, and hostile and civilian cars together at most this many.</summary>
    public const int MaxCars = 4, MaxTotal = RemixDirector.MaxCars + 2;

    /// <summary>
    /// Metres a route's start is from the player's start and every place of the job; and how far every human must be from a car and its route's
    /// start before it is put there or back: beyond the radar's 600 m, so a civilian never appears on the radar out of nowhere.
    /// </summary>
    public const double Clear = 400, Unseen = 650;

    /// <summary>The lot's row the civilians wait hidden on (the job's own cars take the rows before it: 14 cars, six a row).</summary>
    public const int LotRow = 4;

    /// <summary>
    /// The node tables' routes that are paved road for traffic (each point of the route every 10 m within 22 m of a road, 85 % of
    /// them on paved road, the route 1200 m or longer): written by i76 remix traffic --table from a stock install, held to it by a test.
    /// </summary>
    public static readonly Dictionary<string, string[]> Paved = new(StringComparer.OrdinalIgnoreCase)
    {
        ["t01"] = ["highway_north"],
        ["t02"] = ["crossroad_west"],
        ["t03"] = ["highway_down"],
        ["t05"] = ["road_380"],
        ["t07"] = ["west_380"],
        ["t08"] = ["into_plains", "down_214"],
        ["t10"] = ["east_380", "north_road_down"],
        ["t11"] = ["west_on_380", "east_on_380"],
        ["t13"] = ["south_on_285", "to_the_east_road"],
        ["t14"] = ["west_to_north"],
    };

    /// <summary>The chance a job has traffic, by its template: higher where telling a civilian from the target matters.</summary>
    public static double Chance(string template) => template switch
    {
        "intercept" or "ambush" or "escort" or "tail" => 0.6,
        "deliver" or "raid" => 0.45,
        _ => 0.35,
    };

    /// <summary>
    /// A job's traffic, or none: on a map with paved routes whose ends are <see cref="Clear"/> from the player's start and every place,
    /// with the template's <see cref="Chance"/> (less with one such route than with three); two to four cars, each on one of those routes
    /// (either way along it), spaced 35 s apart at 20-28 (a bus or truck at 16; the stock trip's goto at 30, its bus at 20), never more than <see cref="MaxCars"/> nor the job's cars
    /// past <see cref="MaxTotal"/>. Adds the cars (nobody's side), their routes as places and a note. Deterministic from the seed.
    /// </summary>
    public static void Plan(RemixSpec spec, RemixNodes map, int seed)
    {
        var cands = Candidates(map);
        if (cands.Count == 0) return;
        var r = new Mix(unchecked(seed * 0x2545F4914F6CDD1DL + 0x5DEECE66DL));
        var avoid = Avoid(spec).Select(a => a.At).ToList();
        var routes = new List<List<double[]>>();
        var roads = new List<string>();
        double axis = (unchecked((uint)seed * 2246822519u) >> 8) % 360 * Math.PI / 180;
        foreach (var rt in cands)
        {
            // both ends clear: a car comes on and leaves (and waits to be put back) out of the player's way
            if (Usable(rt, avoid, map.Routes.Contains(rt)) is not { } pts) continue;
            // every car of a job drives its road the same way along one axis of the job's (a seed's angle): on a road two routes share (T11's
            // bridge on 380) two civilians never meet head on and jam (the stock cars have no avoidance, setAvoid 0)
            double ax = DetMath.Sin(axis), az = DetMath.Cos(axis);
            routes.Add((pts[^1][0] - pts[0][0]) * ax + (pts[^1][1] - pts[0][1]) * az >= 0 ? pts : [.. Enumerable.Reverse(pts)]);
            // the road's number when the route's name has one (east_380, south_on_285), for the note
            if (System.Text.RegularExpressions.Regex.Match(rt.Name, @"\d{3}") is { Success: true } num && !roads.Contains(num.Value)) roads.Add(num.Value);
        }
        double chance = Chance(spec.Objective.Template) * Math.Min(1, 0.6 + 0.4 * routes.Count);
        int draw = r.Next(1000);
        if (routes.Count == 0 || draw >= chance * 1000) return;
        int hostiles = RemixRoles.Hostiles(spec).Count;
        int n = Math.Min(Math.Min(2 + r.Next(3), MaxCars), MaxTotal - hostiles);
        if (n <= 0) return;
        routes = [.. routes.OrderBy(_ => r.Next(1 << 30))];
        spec.Traffic = [];
        for (int k = 0; k < n; k++)
        {
            var pts = routes[k % routes.Count];
            string place = $"civ_route{k % routes.Count + 1}";
            spec.Places[place] = pts;
            bool slow = r.Next(5) == 0;
            string car = $"civ{k + 1}";
            spec.Cars[car] = new CarSpec
            {
                // hidden at the map's lot (a row past the job's own cars) until its delay, as a reinforcement waits
                Vcf = slow ? Slow[r.Next(Slow.Length)] : Cars[r.Next(Cars.Length)], At = [map.Lot[0] + 12 * k, map.Lot[1] + 12 * LotRow], Team = 0,
            };
            spec.Traffic.Add(new TrafficSpec { Car = car, Route = place, Speed = slow ? 16 : 20 + r.Next(9), Delay = 8 + 35 * (k / Math.Max(1, routes.Count)) + 12 * (k % Math.Max(1, routes.Count)) + r.Next(10) });
        }
        RemixDirector.Prose(spec, "Traffic", $"Civilians on {(roads.Count == 1 ? roads[0] : "the roads")}: pick your shots.");
    }

    /// <summary>
    /// Paved routes civilians do not drive, with the reason: T11's 380 crosses the Pecos bridge, whose truss (bebridg1, a box 10 m wide over
    /// the deck) turns the stock traffic loop's car (no avoidance) off the deck's edge at 23-26 m/s: one civilian in three stalled there
    /// (seeds 20, 22). T11's civilians drive 380 east of the bridge (its traffic road).
    /// </summary>
    public static readonly Dictionary<string, string[]> NoCivilians = new(StringComparer.OrdinalIgnoreCase)
    {
        ["t11"] = ["west_on_380", "east_on_380"],
    };

    /// <summary>A map's routes civilians may drive: the node table's paved routes (whole), then its traffic roads (a stretch of each), in name order.</summary>
    public static List<RouteNode> Candidates(RemixNodes map) =>
        [
            .. map.Routes.Where(x => Paved.TryGetValue(map.Base, out var names) && names.Contains(x.Name) && x.Points.Count >= 2
                && !(NoCivilians.TryGetValue(map.Base, out var no) && no.Contains(x.Name))).OrderBy(x => x.Name, StringComparer.Ordinal),
            .. map.Traffic.Where(x => x.Points.Count >= 2).OrderBy(x => x.Name, StringComparer.Ordinal),
        ];

    /// <summary>The shortest and longest stretch of a traffic road a job's civilians drive.</summary>
    public const double MinRun = 1200, MaxRun = 3000;

    /// <summary>
    /// A route's points for a job, or null. A node table's paved route (a convoy's road) is taken whole when both its ends are <see cref="Clear"/>
    /// of every point to avoid. A traffic road (<see cref="RemixNodes.Traffic"/>, the map's own paved road) gives the stretch of it, from one of
    /// its points to another, <see cref="MinRun"/> to <see cref="MaxRun"/> long, whose ends are clear and which passes nearest the job (so the
    /// player meets its cars), the longer on a tie.
    /// </summary>
    public static List<double[]>? Usable(RouteNode rt, IReadOnlyList<double[]> avoid, bool whole)
    {
        bool Clear(double[] p) => avoid.All(a => Dist(a, p) >= RemixTraffic.Clear);
        var pts = rt.Points;
        if (whole) return Clear(pts[0]) && Clear(pts[^1]) ? [.. pts] : null;
        var at = new double[pts.Count];
        for (int i = 1; i < pts.Count; i++) at[i] = at[i - 1] + Dist(pts[i - 1], pts[i]);
        var near = pts.Select(p => avoid.Count == 0 ? 0 : avoid.Min(a => Dist(a, p))).ToArray();
        (int I, int J, double Near, double Len) best = (-1, -1, double.MaxValue, 0);
        for (int i = 0; i < pts.Count; i++)
        {
            if (!Clear(pts[i])) continue;
            double nearest = near[i];
            for (int j = i + 1; j < pts.Count && at[j] - at[i] <= MaxRun; j++)
            {
                nearest = Math.Min(nearest, near[j]);
                double len = at[j] - at[i];
                if (len < MinRun || !Clear(pts[j])) continue;
                if (nearest < best.Near - 1e-6 || (Math.Abs(nearest - best.Near) <= 1e-6 && len > best.Len)) best = (i, j, nearest, len);
            }
        }
        return best.I < 0 ? null : [.. pts.Skip(best.I).Take(best.J - best.I + 1)];
    }

    /// <summary>
    /// A built job's traffic held to the map (i76 remix check; RemixTrafficTests): each route paved (as <see cref="PavedShare"/> measures it),
    /// its ends <see cref="Clear"/> from the player's start and every place, the counts within the caps, every car a civilian file.
    /// </summary>
    public static List<string> Check(RemixSpec spec, MissionFile msn)
    {
        var bad = new List<string>();
        if (spec.Traffic is not { Count: > 0 } traffic) return bad;
        if (traffic.Count > MaxCars) bad.Add($"traffic: {traffic.Count} cars, at most {MaxCars}");
        if (traffic.Count + RemixRoles.Hostiles(spec).Count > MaxTotal) bad.Add($"traffic: {traffic.Count} civilians and {RemixRoles.Hostiles(spec).Count} hostile cars, at most {MaxTotal}");
        var avoid = Avoid(spec);
        var roads = Roads(msn);
        foreach (var t in traffic)
        {
            if (!spec.Cars.TryGetValue(t.Car, out var c)) { bad.Add($"traffic {t.Car}: no such car"); continue; }
            if (!Cars.Contains(c.Vcf) && !Slow.Contains(c.Vcf)) bad.Add($"traffic {t.Car}: {c.Vcf} is not a civilian car");
            if (c.Team is not 0) bad.Add($"traffic {t.Car}: on side {c.Team}, not nobody's");
            if (!spec.Places.TryGetValue(t.Route, out var pts) || pts.Count < 2) { bad.Add($"traffic {t.Car}: no route {t.Route}"); continue; }
            foreach (var (key, at) in avoid)
                foreach (var end in (double[][])[pts[0], pts[^1]])
                    if (Dist(at, end) < Clear) bad.Add($"traffic {t.Car}: its route's end is {Dist(at, end):0} m from {key}");
            double paved = PavedShare(roads, pts);
            if (paved < 0.85) bad.Add($"traffic {t.Car}: {100 * paved:0} % of its route on paved road");
            if (t.Speed is < 15 or > 40) bad.Add($"traffic {t.Car}: speed {t.Speed}");
        }
        return bad;
    }

    /// <summary>
    /// What a civilian's route must keep its ends <see cref="Clear"/> of: the job's marks (the start, every place the player must reach, a
    /// convoy's lead: RemixSpacing.Marks) and every entry its cars come in at (a pursuit's, the reinforcements', a defence's waves'), where the cars of a job
    /// meet the player or come on.
    /// </summary>
    public static List<(string Key, double[] At)> Avoid(RemixSpec spec)
    {
        var o = RemixSpacing.Marks(spec).Select(m => (m.Label, m.At)).ToList();
        var entries = spec.Objective.Reinforce.Select(r => r.Entry).Append(spec.Objective.Pursuit?.Entry ?? "").Concat(spec.Objective.Entries);
        foreach (var e in entries.Where(e => e.Length > 0).Distinct())
            if (spec.Places.TryGetValue(e, out var p) && p.Count > 0) o.Add((e, p[0]));
        return o;
    }

    /// <summary>The roads' centre lines every 10 m, with each sample's kind (the segment's kind mod 3: 0 paved, 1 dirt, 2 a wash or planks).</summary>
    public static List<(double X, double Z, int Kind)> Roads(MissionFile msn)
    {
        var o = new List<(double, double, int)>();
        foreach (var r in msn.RoadSegments())
        {
            // (a road point holds its two edges: the centre line is between them, as RemixNodeCheck reads it)
            var c = r.Points.Select(q => q.Raw.Length >= 24 ? (X: (double)(Bin.F32(q.Raw, 0) + Bin.F32(q.Raw, 12)) / 2, Z: (double)(Bin.F32(q.Raw, 8) + Bin.F32(q.Raw, 20)) / 2) : (X: (double)q.X, Z: (double)q.Z)).ToList();
            for (int i = 0; i + 1 < c.Count; i++)
            {
                double len = Math.Sqrt((c[i + 1].X - c[i].X) * (c[i + 1].X - c[i].X) + (c[i + 1].Z - c[i].Z) * (c[i + 1].Z - c[i].Z));
                int n = Math.Max(1, (int)(len / 10));
                for (int k = 0; k < n; k++) o.Add((c[i].X + (c[i + 1].X - c[i].X) * k / n, c[i].Z + (c[i + 1].Z - c[i].Z) * k / n, (int)(r.Kind % 3)));
            }
        }
        return o;
    }

    /// <summary>The share of a route's points every 10 m whose nearest road within 22 m is paved (0 for a point off the roads).</summary>
    public static double PavedShare(List<(double X, double Z, int Kind)> roads, List<double[]> pts)
    {
        int all = 0, paved = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            double len = Dist(pts[i], pts[i + 1]);
            int n = Math.Max(1, (int)(len / 10));
            for (int k = 0; k < n; k++)
            {
                double x = pts[i][0] + (pts[i + 1][0] - pts[i][0]) * k / n, z = pts[i][1] + (pts[i + 1][1] - pts[i][1]) * k / n;
                all++;
                double best = 22 * 22;
                int kind = -1;
                foreach (var s in roads)
                {
                    double d = (s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z);
                    if (d <= best) { best = d; kind = s.Kind; }
                }
                if (kind == 0) paved++;
            }
        }
        return all == 0 ? 0 : (double)paved / all;
    }

    /// <summary>A route's length in metres.</summary>
    public static double Length(List<double[]> pts) => Enumerable.Range(0, Math.Max(0, pts.Count - 1)).Sum(i => Dist(pts[i], pts[i + 1]));

    private static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));

    private sealed class Mix(long seed)
    {
        private ulong _s = unchecked((ulong)seed * 0x9E3779B97F4A7C15UL + 0x2545F4914F6CDD1DUL);

        public int Next(int n)
        {
            ulong z = _s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (int)(z % (ulong)Math.Max(1, n));
        }
    }

    /// <summary>The civilian kills' radio (S04's own: Groove on the first, then on any after), the clips by stem.</summary>
    public static readonly string[] KillClips = ["gdsgc78", "gdsgc77"];

    internal static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
}
