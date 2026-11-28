using Godot;
using I76.Formats.Remix;

namespace I76.Game.Shell;

/// <summary>
/// ROGUETRIP's area on the co-op host form (docs/remix-missions.md "Roguetrip in co-op"): its jobs are generated, so where the other
/// rows show their arena's sketch its row shows the region the run crosses, drawn as the choice screen draws it (the state line, the
/// highways, the towns, the trip's maps ringed) in the sketch's inks on the form's scrap of paper.
/// </summary>
public static class RoguetripRegionSketch
{
    public const string Legend = "the trip's country";

    /// <summary>An empty sketch of the box's size (the scrap takes its paper and shape from it; the ink is <see cref="Ink"/>).</summary>
    public static I76.Formats.Mission.ArenaSketch? Box(int w, int h) => I76.Formats.Mission.ArenaSketch.Build((_, _) => null, [], [System.Numerics.Vector2.Zero], [], w, h);

    private static RoguetripLayout.RegionView View(int w, int h) => new(RemixRegion.Builtin(), new RoguetripLayout.Box(0, 0, w, h), w);

    /// <summary>The drawing's extent in the box (its trip maps and towns, a margin round them).</summary>
    public static (int X0, int Y0, int X1, int Y1) Bounds(int w, int h)
    {
        var v = View(w, h);
        var pts = RemixRegion.Builtin().Maps.Values.Concat(RemixRegion.Builtin().Towns.Select(t => t.At)).Select(v.Project).Where(p => p.X >= 0 && p.X < w).ToList();
        return (Math.Max(0, (int)pts.Min(p => p.X) - 4), Math.Max(0, (int)pts.Min(p => p.Y) - 4), Math.Min(w - 1, (int)pts.Max(p => p.X) + 4), Math.Min(h - 1, (int)pts.Max(p => p.Y) + 4));
    }

    /// <summary>The ink layer at k texels a pixel: the state line dashed in pencil, the highways in the roads' sepia, the towns' dots, the trip's maps ringed in red.</summary>
    public static byte[] Ink(int w, int h, int k, bool aliased)
    {
        var reg = RemixRegion.Builtin();
        var v = View(w, h);
        var plan = RoguetripLayout.Region(reg, v, [], -1, [], "", _ => 0, 0);
        int W = w * k, H = h * k;
        var px = new byte[W * H * 4];
        void Put(int x, int y, Color c, float a)
        {
            if (x < 0 || y < 0 || x >= W || y >= H || a <= 0) return;
            int o = (y * W + x) * 4;
            if (px[o + 3] >= (byte)(a * 255)) return;
            (px[o], px[o + 1], px[o + 2], px[o + 3]) = ((byte)c.R8, (byte)c.G8, (byte)c.B8, (byte)Math.Clamp(a * 255, 0, 255));
        }
        void Line(float x0, float y0, float x1, float y1, Color c, float width, float on, float off)
        {
            float len = MathF.Max(0.01f, MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)));
            for (float t = 0; t <= len; t += 0.25f / k)
            {
                if (on > 0 && t % (on + off) > on) continue;
                float cx = (x0 + (x1 - x0) * t / len) * k, cy = (y0 + (y1 - y0) * t / len) * k, r = width * k / 2;
                for (int yy = (int)(cy - r - 1); yy <= cy + r + 1; yy++)
                    for (int xx = (int)(cx - r - 1); xx <= cx + r + 1; xx++)
                    {
                        float d = MathF.Sqrt((xx + 0.5f - cx) * (xx + 0.5f - cx) + (yy + 0.5f - cy) * (yy + 0.5f - cy));
                        Put(xx, yy, c, aliased ? (d <= MathF.Max(0.5f, r) ? 1 : 0) : Math.Clamp(r - d + 0.5f, 0, 1));
                    }
            }
        }
        foreach (var sg in plan.Segments)
            if (sg.Kind == RoguetripLayout.Ink.State) Line(sg.X0, sg.Y0, sg.X1, sg.Y1, RoguetripMapLayer.Pencil, 0.6f, 3, 2);
            else Line(sg.X0, sg.Y0, sg.X1, sg.Y1, RoguetripMapLayer.Road, 0.7f, 0, 0);
        foreach (var d in plan.Dots)
            if (d.Kind == "town") Line(d.X, d.Y, d.X + 0.01f, d.Y, RoguetripMapLayer.Ink, 1.6f, 0, 0);
            else
                for (int i = 0; i < 24; i++)
                {
                    float a0 = i * MathF.Tau / 24, a1 = (i + 1) * MathF.Tau / 24;
                    Line(d.X + 2.2f * MathF.Cos(a0), d.Y + 2.2f * MathF.Sin(a0), d.X + 2.2f * MathF.Cos(a1), d.Y + 2.2f * MathF.Sin(a1), RoguetripMapLayer.Marker, 0.7f, 0, 0);
                }
        return px;
    }
}
