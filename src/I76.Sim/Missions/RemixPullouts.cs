using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Vfs;

namespace I76.Sim.Missions;

/// <summary>
/// Where a raid's trucks drive when they pull out of their yard (docs/remix-missions.md "Template raid"): for each yard node of a table, the
/// drive along the map's roads (RemixPacing.Roads) to each other place of the table (a node or a start) 700-1600 m away by road (400-2500
/// when none is), every point
/// of it kept clear of the leave-map exits by the boundaries' road margin; up to three, the farthest apart, each a point every 60 m and at the
/// bends. The node tables' `pullouts:` rows (i76 remix pullouts prints them; RemixPulloutTests holds the tables to the install).
/// </summary>
public static class RemixPullouts
{
    public const double MinRoad = 700, MaxRoad = 1600, Step = 60;

    public static List<PulloutNode> Of(GameInstall install, RemixNodes t)
    {
        var path = install.FindMission(t.Base)!;
        var msn = new MissionFile(path);
        var roads = RemixPacing.Roads.From(msn);
        var exits = RemixBounds.Exits(path);
        var o = new List<PulloutNode>();
        var to = t.Nodes.Select(n => (n.Name, n.At)).Concat(t.Starts.Select(s => (s.Name, s.At))).GroupBy(x => x.Name).Select(g => g.First()).ToList();
        foreach (var y in t.Of("yard"))
        {
            var cands = new List<PulloutNode>();
            // a yard with no place 700-1600 m on takes one 400-2500 m on
            for (int pass = 0; pass < 2 && cands.Count == 0; pass++)
            foreach (var (name, at) in to)
            {
                if (name == y.Name || D(at, y.At) < 300) continue;
                var line = roads.Line(y.At, at);
                if (line.Count < 4) continue;   // straight across country: no road
                double len = 0;
                for (int i = 1; i < line.Count; i++) len += D(line[i - 1], line[i]);
                if (pass == 0 ? len is < MinRoad or > MaxRoad : len is < 400 or > 2500) continue;
                if (line.Any(p => RemixBounds.ExitDistance(exits, new System.Numerics.Vector2((float)p[0], (float)p[1])) < RemixBoundsTable.RouteMargin)) continue;
                cands.Add(new PulloutNode { Yard = y.Name, To = name, Points = Thin(line) });
            }
            // the farthest apart: the first is the longest, then each next the one whose end is farthest from those taken
            var taken = new List<PulloutNode>();
            foreach (var c in cands.OrderByDescending(c => RemixTraffic.Length(c.Points)).ThenBy(c => c.To, StringComparer.Ordinal))
            {
                if (taken.Count >= 3) break;
                if (taken.Any(x => D(x.Points[^1], c.Points[^1]) < 400)) continue;
                taken.Add(c);
            }
            o.AddRange(taken);
        }
        return o;
    }

    private static List<double[]> Thin(List<double[]> line)
    {
        var kept = new List<double[]> { R(line[0]) };
        double run = 0;
        for (int k = 1; k + 1 < line.Count; k++)
        {
            run += D(line[k - 1], line[k]);
            double h0 = I76.Formats.DetMath.Atan2(line[k][0] - kept[^1][0], line[k][1] - kept[^1][1]), h1 = I76.Formats.DetMath.Atan2(line[k + 1][0] - line[k][0], line[k + 1][1] - line[k][1]);
            double turn = System.Math.Abs(((h1 - h0) * 180 / System.Math.PI + 540) % 360 - 180);
            if (run >= Step || (turn > 15 && run >= 25)) { kept.Add(R(line[k])); run = 0; }
        }
        kept.Add(R(line[^1]));
        return kept;
        static double[] R(double[] p) => [System.Math.Round(p[0]), System.Math.Round(p[1])];
    }

    private static double D(double[] a, double[] b) => System.Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
}
