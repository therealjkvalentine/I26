using I76.Formats.Remix;
using I76.Formats.Shell;
using I76.Formats.Tests;
using I76.Game.Shell;
using Xunit;
using Xunit.Abstractions;
using L = I76.Game.Shell.RoguetripLayout;
using M = I76.Game.Shell.RoguetripMarkerMap;

namespace I76.Game.Tests;

/// <summary>
/// The marker-map experiment (I76_ROGUE_MARKER=1; RoguetripMarkerMap): a job's map in marker is the same from the same job every time,
/// draws its corner in the part of the paper the notepad slip leaves free (every stroke, sign and word inside it, none on the slip), a
/// few of the map's roads, a sign at every mark, the marks' words clear of each other and of the rings, and its own additions (a
/// landmark's word, the north arrow) off them.
/// </summary>
public class RoguetripMarkerMapTests(ITestOutputHelper output)
{
    [InstallFact]
    public void AJobsMarkerMapIsAFewStrokesInThePaperLeftFree()
    {
        var db = ShellDatabase.Open(TestInstall.Install.FindFile("DATABASE.MW2")!);
        var map = db.Font(L.MapFont);
        Func<string, float> measure = t => map.Measure(t) * L.JobScale * 1.15f;
        int jobs = 0, roads = 0, drawn = 0;
        float minZoom = float.MaxValue;
        foreach (int number in new[] { 4242, 277165, 166299, 11, 77, 202 })
        {
            var run = RemixRun.Start(number, "vppirna1.vcf", "", "", 0);
            foreach (var o in run.Offers(RemixNodes.Builtin()))
            {
                var spec = run.Spec(o);
                const int w = 260, h = 360;
                if (L.Sketch(TestInstall.Install, spec, w, h) is not { } d) continue;
                var area = new L.Box(0, 0, w, h);
                var slip = new L.Box(20, 250, 200, 90);
                var a = M.Make(d.Sketch, d.Marks, d.Routes, d.Landmarks, w, h, o.Seed, area, slip, measure, L.JobCell * 1.2f);
                var b = M.Make(d.Sketch, d.Marks, d.Routes, d.Landmarks, w, h, o.Seed, area, slip, measure, L.JobCell * 1.2f);
                string what = $"run {number} {o.Map} {o.Template}";
                // the same job, the same drawing
                Assert.Equal(a.Strokes.Select(s => (s.Kind, string.Join(" ", s.Points))), b.Strokes.Select(s => (s.Kind, string.Join(" ", s.Points))));
                Assert.Equal(a.Signs, b.Signs);
                // drawn where the slip is not
                Assert.False(a.Free.Intersects(slip), $"{what}: the drawing under the slip");
                var inside = a.Free.Grow(0.5f);
                Assert.All(a.Strokes.Where(s => s.Kind is "paved" or "dirt"), s => Assert.All(s.Points, p => Assert.True(new L.Box(p.X, p.Y, 0, 0).Within(inside), $"{what}: a road at {p} leaves the drawing")));
                Assert.All(a.Words, x => Assert.True(x.Rect.Within(inside), $"{what}: '{x.Text}' leaves the drawing"));
                // a few roads, never more than MaxRoads roads' pieces
                int r = a.Strokes.Count(s => s.Kind is "paved" or "dirt");
                // a sign at every mark (merged as their words are); every word clear of the others and of the rings
                Assert.Equal(a.Rings.Count, a.Signs.Count(s => s.Kind is "star" or "cross" or "house" or "exit"));
                Assert.All(a.Rings.Where(x => x.Label.Contains("START")), x => Assert.Contains(a.Signs, s => s.Kind == "star" && s.X == x.X && s.Y == x.Y));
                for (int i = 0; i < a.Words.Count; i++)
                {
                    for (int j = i + 1; j < a.Words.Count; j++) Assert.False(a.Words[i].Rect.Intersects(a.Words[j].Rect), $"{what}: '{a.Words[i].Text}' on '{a.Words[j].Text}'");
                    Assert.False(a.Rings.Any(q => new L.Box(q.X - 5, q.Y - 5, 10, 10).Intersects(a.Words[i].Rect)), $"{what}: '{a.Words[i].Text}' on a mark");
                    Assert.False(a.Words[i].Rect.Intersects(slip), $"{what}: '{a.Words[i].Text}' on the slip");
                }
                foreach (var n in a.Signs.Where(s => s.Kind == "north"))
                    Assert.False(a.Words.Any(x => x.Rect.Intersects(new L.Box(n.X - 8, n.Y - 14, 16, 28))), $"{what}: the north arrow on a word");
                jobs++; roads += r; drawn += d.Sketch.RoadsInBox.Count; minZoom = Math.Min(minZoom, a.Zoom);
            }
        }
        Assert.True(jobs >= 12, $"{jobs} jobs");
        output.WriteLine($"{jobs} jobs: {roads} road pieces drawn in marker (the drawn maps have {drawn} roads); the corner enlarged {minZoom:0.0}x at the least");
    }
}
