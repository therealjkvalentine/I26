using I76.Formats;
using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Vfs;

namespace I76.Sim.Missions;

/// <summary>
/// The map's own paved roads as civilian routes (docs/remix-missions.md "Civilian traffic"): each paved
/// road segment's centre line, cut where it comes within the boundaries' road margin of a leave-map exit (RemixBoundsTable.RouteMargin, the
/// routine's square) or within the edge margin of the map's tiles, every piece 1200 m or longer kept with a point every 150 m and at each
/// bend, the node tables' `traffic:` rows (i76 remix traffic --roads prints them; RemixTrafficTests holds the tables to the install).
/// </summary>
public static class RemixTrafficRoads
{
    public const double MinLength = 1200, Step = 150;

    public static List<(string Name, List<double[]> Points)> Of(GameInstall install, string b)
    {
        var path = install.FindMission(b)!;
        var msn = new MissionFile(path);
        var ter = TerrainTiles.Load(msn, I76.Formats.Assembly.MissionWorld.FindTerrain(install, msn)!);
        var exits = RemixBounds.Exits(path);
        var o = new List<(string, List<double[]>)>();
        int k = 0;
        var segs = msn.RoadSegments().Where(r => r.Kind % 3 == 0)
            .Select(r => r.Points.Select(q => q.Raw.Length >= 24 ? new[] { (double)(I76.Formats.Bin.F32(q.Raw, 0) + I76.Formats.Bin.F32(q.Raw, 12)) / 2, (double)(I76.Formats.Bin.F32(q.Raw, 8) + I76.Formats.Bin.F32(q.Raw, 20)) / 2 } : new[] { (double)q.X, (double)q.Z }).ToList())
            .Where(c => c.Count > 1).ToList();
        foreach (var c in Chains(segs))
        {
            // densified every 10 m, then cut into the runs that keep their margins
            var dense = new List<double[]>();
            for (int i = 0; i + 1 < c.Count; i++)
            {
                double len = System.Math.Sqrt((c[i + 1][0] - c[i][0]) * (c[i + 1][0] - c[i][0]) + (c[i + 1][1] - c[i][1]) * (c[i + 1][1] - c[i][1]));
                int n = System.Math.Max(1, (int)(len / 10));
                for (int j = 0; j < n; j++) dense.Add([c[i][0] + (c[i + 1][0] - c[i][0]) * j / n, c[i][1] + (c[i + 1][1] - c[i][1]) * j / n]);
            }
            if (c.Count > 0) dense.Add(c[^1]);
            bool Ok(double[] p)
            {
                var v = new System.Numerics.Vector2((float)p[0], (float)p[1]);
                return RemixBounds.ExitDistance(exits, v) >= RemixBoundsTable.RouteMargin
                    && RemixBounds.EdgeDistance(ter, v, (float)RemixBoundsTable.EdgeMargin + 10) >= RemixBoundsTable.EdgeMargin;
            }
            var run = new List<double[]>();
            void Flush()
            {
                if (RemixTraffic.Length(run) >= MinLength) o.Add(($"road{++k}", Thin(run)));
                run = [];
            }
            for (int i = 0; i < dense.Count; i += 2)
            {
                if (Ok(dense[i])) run.Add(dense[i]);
                else Flush();
            }
            Flush();
        }
        return o;
    }

    /// <summary>
    /// The paved segments joined end to end where exactly two ends meet (within 20 m: one road carried on, not a junction), so a highway
    /// cut into pieces at its bridges is one road again.
    /// </summary>
    private static List<List<double[]>> Chains(List<List<double[]>> segs)
    {
        static double D(double[] a, double[] b) => System.Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
        var left = segs.Select(x => x.ToList()).ToList();
        int Meet(double[] e) => segs.Sum(x => (D(x[0], e) < 20 ? 1 : 0) + (D(x[^1], e) < 20 ? 1 : 0));
        var o = new List<List<double[]>>();
        while (left.Count > 0)
        {
            var c = left[0];
            left.RemoveAt(0);
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (bool atEnd in new[] { true, false })
                {
                    var e = atEnd ? c[^1] : c[0];
                    if (Meet(e) != 2) continue;
                    int i = left.FindIndex(x => D(x[0], e) < 20 || D(x[^1], e) < 20);
                    if (i < 0) continue;
                    var n = left[i];
                    left.RemoveAt(i);
                    bool fwd = D(n[0], e) < 20;
                    if (atEnd) c.AddRange(fwd ? n.Skip(1) : Enumerable.Reverse(n).Skip(1));
                    else c.InsertRange(0, fwd ? Enumerable.Reverse(n).SkipLast(1) : n.SkipLast(1));
                    grew = true;
                }
            }
            o.Add(c);
        }
        return o;
    }

    /// <summary>A point every <see cref="Step"/> metres and at every bend of more than 12 degrees (40 m on), rounded to the metre.</summary>
    private static List<double[]> Thin(List<double[]> dense)
    {
        var kept = new List<double[]> { R(dense[0]) };
        double run = 0;
        for (int k = 1; k + 1 < dense.Count; k++)
        {
            run += System.Math.Sqrt((dense[k][0] - dense[k - 1][0]) * (dense[k][0] - dense[k - 1][0]) + (dense[k][1] - dense[k - 1][1]) * (dense[k][1] - dense[k - 1][1]));
            double h0 = DetMath.Atan2(dense[k][0] - kept[^1][0], dense[k][1] - kept[^1][1]), h1 = DetMath.Atan2(dense[k + 1][0] - dense[k][0], dense[k + 1][1] - dense[k][1]);
            double turn = System.Math.Abs(((h1 - h0) * 180 / System.Math.PI + 540) % 360 - 180);
            if (run >= Step || (turn > 12 && run >= 40)) { kept.Add(R(dense[k])); run = 0; }
        }
        kept.Add(R(dense[^1]));
        return kept;
        static double[] R(double[] p) => [System.Math.Round(p[0]), System.Math.Round(p[1])];
    }
}
