using Godot;
using I76.Formats.Mission;
using V = System.Numerics.Vector2;

namespace I76.Game.Shell;

/// <summary>
/// An experiment (I76_ROGUE_MARKER=1, docs/dev-hooks.md; the modern look): the offer's job map drawn as the original's trip missions draw
/// their briefing maps (zmap6t01... : a sketch in marker on a scrap of brown paper, not a survey): the few roads the job uses as confident
/// strokes (paved ones outlined, dirt ones dashed), the convoy's road dashed in red with its arrow, a star at the start, a cross at each
/// place to make, a house at home, an arrow off the paper at an exit, a building or two for bearings, a north arrow, and short labels in
/// the notepad's hand (Lee, the install's). The job's corner is drawn large in the part of the paper the notepad slip leaves free (the
/// slip is placed as for the drawn map), its words laid out at that size by the drawn map's routine (RoguetripLayout.JobMarks). Deterministic from the job's seed (the run's number gives the job). Nothing of the
/// original's maps is copied: the paper is made here, the lettering is the install's own font at run time.
/// </summary>
public static class RoguetripMarkerMap
{
    /// <summary>I76_ROGUE_MARKER=1: the job maps on the offer page drawn in marker (the experiment), for comparing with the drawn map.</summary>
    public static bool On => System.Environment.GetEnvironmentVariable("I76_ROGUE_MARKER") == "1";

    public sealed record Stroke(List<V> Points, string Kind);
    public sealed record Sign(string Kind, float X, float Y, float DX = 0, float DY = 0);
    public sealed record Word(string Text, RoguetripLayout.Box Rect, bool Red);
    public sealed record Plan(List<Stroke> Strokes, List<Sign> Signs, List<Word> Words, int Seed, int W, int H)
    {
        /// <summary>The part of the paper drawn on (clear of the slip), the enlargement, and the marks' rings (merged as their words are).</summary>
        public RoguetripLayout.Box Free { get; init; }
        public float Zoom { get; init; } = 1;
        public List<(float X, float Y, string Label)> Rings { get; init; } = [];
    }

    /// <summary>The most roads drawn, how near the job's places a road must come to be drawn (fractions of the drawing's diagonal; paved,
    /// others), and the most the job's corner is enlarged to fill the paper.</summary>
    public const int MaxRoads = 9;
    public const float NearPaved = 0.35f, NearOther = 0.18f, MaxZoom = 3.5f;

    /// <summary>
    /// The job's marker map on its paper: the job's corner (its marks, routes and the nearest landmarks, with a margin) enlarged to fill
    /// the part of <paramref name="area"/> the notepad slip leaves free, as a briefing sketch is drawn round what matters, not the whole
    /// map; the roads near its places (ArenaSketch.RoadsInBox, w x h the sketch's box) simplified to a few strokes and cut at the drawing's
    /// edge; its routes; a sign at each mark; the marks' words laid out afresh at that size (RoguetripLayout.JobMarks: none on another or a
    /// ring); up to two landmarks with a word where it fits; a north arrow in a free corner. All in the sketch box's pixels.
    /// </summary>
    public static Plan Make(ArenaSketch sk, IReadOnlyList<(string Label, float X, float Y)> marks, IReadOnlyList<(float X, float Y)[]> routes,
        IReadOnlyList<(string Label, float X, float Y)> landmarks, int w, int h, int seed, RoguetripLayout.Box area, RoguetripLayout.Box? slip,
        Func<string, float> measure, float textH)
    {
        // the free part of the paper: all of it, or the largest side the slip leaves
        var free = area.Grow(-6);
        if (slip is { } sl && sl.Intersects(area))
        {
            var sides = new[]
            {
                new RoguetripLayout.Box(area.X, area.Y, area.W, sl.Y - 4 - area.Y), new RoguetripLayout.Box(area.X, sl.Bottom + 4, area.W, area.Bottom - sl.Bottom - 4),
                new RoguetripLayout.Box(area.X, area.Y, sl.X - 4 - area.X, area.H), new RoguetripLayout.Box(sl.Right + 4, area.Y, area.Right - sl.Right - 4, area.H),
            };
            free = sides.OrderByDescending(b => Math.Max(0, b.W) * Math.Max(0, b.H)).First().Grow(-6);
        }
        // the job's corner: its places and the two landmarks nearest them, a margin round them
        var core = marks.Select(m => new V(m.X, m.Y)).Concat(routes.SelectMany(r => r).Select(p => new V(p.X, p.Y))).ToList();
        if (core.Count == 0) core.Add(new V(w / 2f, h / 2f));
        var near = landmarks.OrderBy(l => core.Min(p => V.Distance(p, new V(l.X, l.Y)))).Take(2).ToList();
        var all = core.Concat(near.Select(l => new V(l.X, l.Y))).ToList();
        float x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y);
        float bw = MathF.Max(30, x1 - x0), bh = MathF.Max(30, y1 - y0);
        x0 -= bw * 0.18f + 10; x1 += bw * 0.18f + 10; y0 -= bh * 0.18f + 10; y1 += bh * 0.18f + 10;
        float k = MathF.Min(MaxZoom, MathF.Min(free.W / (x1 - x0), free.H / (y1 - y0)));
        var mid = new V((x0 + x1) / 2, (y0 + y1) / 2);
        var to = new V(free.X + free.W / 2, free.Y + free.H / 2);
        V ZF(float x, float y) => to + (new V(x, y) - mid) * k;
        float diag = MathF.Sqrt(free.W * free.W + free.H * free.H);
        var zm = marks.Select(m => { var z = ZF(m.X, m.Y); return (m.Label, z.X, z.Y); }).ToList();
        var zr = routes.Select(r => r.Select(p => { var z = ZF(p.X, p.Y); return (z.X, z.Y); }).ToArray()).ToList();
        var places = zm.Select(m => new V(m.X, m.Y)).Concat(zr.SelectMany(rt => rt.Where((_, i) => i % 3 == 0)).Select(p => new V(p.X, p.Y))).ToList();
        var strokes = new List<Stroke>();
        var cand = new List<(float D, List<V> Pts, int Kind)>();
        for (int i = 0; i < sk.RoadsInBox.Count; i++)
        {
            int kind = sk.RoadKind(i);
            if (kind < 0) continue;
            var pts = sk.RoadsInBox[i].Select(p => ZF(p.X * w, p.Y * h)).ToList();
            if (pts.Count < 2 || places.Count == 0) continue;
            float d = pts.Min(p => places.Min(q => V.Distance(p, q)));
            if (d < (kind == 0 ? NearPaved : NearOther) * diag) cand.Add((d * (kind == 0 ? 0.6f : 1f), pts, kind));
        }
        float eps = MathF.Max(2.5f, 0.012f * diag);
        foreach (var (_, pts, kind) in cand.OrderBy(c => c.D).Take(MaxRoads))
            foreach (var piece in Clip(Simplify(pts, eps), free))
                if (piece.Count >= 2 && Length(piece) > 10) strokes.Add(new Stroke(piece, kind == 0 ? "paved" : "dirt"));
        foreach (var rt in zr)
            if (rt.Length >= 2 && Simplify([.. rt.Select(p => new V(p.X, p.Y))], 2f) is { Count: >= 2 } s) strokes.Add(new Stroke(s, "route"));
        // the marks' words at this size, clear of each other and the rings, inside the free part
        // (the words keep off the strokes where they can: the roads drawn, a pixel at a time)
        int fx = (int)MathF.Floor(free.X), fy = (int)MathF.Floor(free.Y), fw = (int)free.W + 2, fh = (int)free.H + 2;
        var ink = new bool[fw * fh];
        foreach (var st in strokes)
            for (int i = 0; i + 1 < st.Points.Count; i++)
            {
                float len = V.Distance(st.Points[i], st.Points[i + 1]), r = st.Kind == "paved" ? 2.5f : 1.2f;
                for (float t = 0; t <= len; t += 0.7f)
                {
                    var q = V.Lerp(st.Points[i], st.Points[i + 1], len < 1e-3f ? 0 : t / len);
                    for (int yy = (int)(q.Y - r); yy <= (int)(q.Y + r); yy++)
                        for (int xx = (int)(q.X - r); xx <= (int)(q.X + r); xx++)
                            if (xx - fx >= 0 && yy - fy >= 0 && xx - fx < fw && yy - fy < fh) ink[(yy - fy) * fw + xx - fx] = true;
                }
            }
        bool Inked(int x, int y) => x - fx >= 0 && y - fy >= 0 && x - fx < fw && y - fy < fh && ink[(y - fy) * fw + x - fx];
        var plan = RoguetripLayout.JobMarks(zm, free, measure, textH, 6, Inked, zr);
        var signs = new List<Sign>();
        foreach (var (x, y, label) in plan.Rings)
        {
            var words = label.Split(" / ");
            if (words.Any(t => t.Contains("START"))) signs.Add(new Sign("star", x, y));
            else if (words.Any(t => t.Contains("EXIT")))
            {
                // the way out: an arrow toward the nearest edge of the paper
                var (dx, dy) = new[] { (-1f, 0f, x - free.X), (1f, 0f, free.Right - x), (0f, -1f, y - free.Y), (0f, 1f, free.Bottom - y) }.OrderBy(e => e.Item3).Select(e => (e.Item1, e.Item2)).First();
                signs.Add(new Sign("exit", x, y, dx, dy));
            }
            else if (words.Any(t => t is "HOME" or "SAFE HOUSE" or "HIDEOUT")) signs.Add(new Sign("house", x, y));
            else signs.Add(new Sign("cross", x, y));
        }
        var wordsOut = plan.Labels.Where(l => l.Kind != "landmark").Select(l => new Word(l.Text, l.Rect, true)).ToList();
        foreach (var l in plan.Labels)
            if (l.Kind != "landmark" && RoguetripLayout.Leader(l, plan.Ring) is var (lx0, ly0, lx1, ly1)) strokes.Add(new Stroke([new V(lx0, ly0), new V(lx1, ly1)], "leader"));
        // what a landmark's word or the north arrow may not cover
        var taken = wordsOut.Select(t => t.Rect.Grow(2)).Concat(plan.Rings.Select(r => new RoguetripLayout.Box(r.X - 8, r.Y - 8, 16, 16))).ToList();
        if (slip is { } sl2) taken.Add(sl2.Grow(3));
        foreach (var (label, lx, ly) in near.Select(l => { var z = ZF(l.X, l.Y); return (l.Label, z.X, z.Y); }))
        {
            var icon = new RoguetripLayout.Box(lx - 5, ly - 5, 10, 10);
            if (!icon.Within(free) || taken.Any(t => t.Intersects(icon))) continue;
            string text = label.ToUpperInvariant();
            float tw = measure(text) * 0.8f + 4, th = textH * 0.8f;
            var spot = new[] { new RoguetripLayout.Box(lx + 7, ly - th / 2, tw, th), new RoguetripLayout.Box(lx - 7 - tw, ly - th / 2, tw, th),
                new RoguetripLayout.Box(lx - tw / 2, ly + 7, tw, th), new RoguetripLayout.Box(lx - tw / 2, ly - 7 - th, tw, th) }
                .FirstOrDefault(b => b.Within(free) && !taken.Any(t => t.Intersects(b)));
            signs.Add(new Sign("building", lx, ly));
            taken.Add(icon);
            if (spot.W > 0) { wordsOut.Add(new Word(text, spot, false)); taken.Add(spot.Grow(2)); }
        }
        // the north arrow: the first free corner (the original's maps put it in one), clear of roads where it can be
        var corners = new[] { (free.Right - 18f, free.Y + 2), (free.Right - 18f, free.Bottom - 30), (free.X + 2, free.Y + 2), (free.X + 2, free.Bottom - 30) };
        var allPts = strokes.SelectMany(s2 => s2.Points).ToList();
        foreach (var (cx, cy) in corners.OrderBy(c => allPts.Count(p => MathF.Abs(p.X - c.Item1 - 8) < 18 && MathF.Abs(p.Y - c.Item2 - 14) < 20)))
        {
            var b = new RoguetripLayout.Box(cx, cy, 16, 28);
            if (taken.Any(t => t.Intersects(b))) continue;
            signs.Add(new Sign("north", cx + 8, cy + 14));
            break;
        }
        return new Plan(strokes, signs, wordsOut, seed, w, h) { Free = free, Zoom = k, Rings = plan.Rings };
    }

    /// <summary>A polyline cut to a box: the runs inside it, each ended where it crosses the edge (Liang-Barsky per segment).</summary>
    public static List<List<V>> Clip(List<V> p, RoguetripLayout.Box b)
    {
        var o = new List<List<V>>();
        List<V>? cur = null;
        for (int i = 0; i + 1 < p.Count; i++)
        {
            V a = p[i], d = p[i + 1] - p[i];
            float t0 = 0, t1 = 1;
            bool keep = true;
            foreach (var (pp, q) in new[] { (-d.X, a.X - b.X), (d.X, b.Right - a.X), (-d.Y, a.Y - b.Y), (d.Y, b.Bottom - a.Y) })
            {
                if (MathF.Abs(pp) < 1e-6f) { if (q < 0) keep = false; continue; }
                float r = q / pp;
                if (pp < 0) t0 = MathF.Max(t0, r); else t1 = MathF.Min(t1, r);
            }
            if (!keep || t0 > t1) { cur = null; continue; }
            if (cur is null || t0 > 0) { cur = [a + d * t0]; o.Add(cur); }
            cur.Add(a + d * t1);
            if (t1 < 1) cur = null;
        }
        return o;
    }

    private static float Length(List<V> p)
    {
        float l = 0;
        for (int i = 0; i + 1 < p.Count; i++) l += V.Distance(p[i], p[i + 1]);
        return l;
    }

    /// <summary>Douglas-Peucker: the polyline with the points within eps of the line through their neighbours left out.</summary>
    public static List<V> Simplify(List<V> p, float eps)
    {
        if (p.Count < 3) return [.. p];
        var keep = new bool[p.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, p.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            float best = 0;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                float d = DistToSeg(p[i], p[a], p[b]);
                if (d > best) { best = d; at = i; }
            }
            if (at >= 0 && best > eps) { keep[at] = true; stack.Push((a, at)); stack.Push((at, b)); }
        }
        return [.. p.Where((_, i) => keep[i])];
    }

    private static float DistToSeg(V p, V a, V b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(V.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return V.Distance(p, a + ab * t);
    }

    /// <summary>A smooth hash noise in [0, 1) over the plane (deterministic from the seed).</summary>
    public static float Noise2(int seed, int k, float x, float y)
    {
        int j = (int)MathF.Floor(y);
        float f = y - j;
        f = f * f * (3 - 2 * f);
        float a = Noise(seed, k * 7919 + j, x), b = Noise(seed, k * 7919 + j + 1, x);
        return a + (b - a) * f;
    }

    /// <summary>A smooth hash noise in [0, 1) along t (deterministic from the seed).</summary>
    public static float Noise(int seed, int k, float t)
    {
        static float H(int s, int k, int i) { uint u = (uint)(s * 73856093 ^ k * 19349663 ^ i * 83492791); u = (u ^ (u >> 13)) * 1274126177; return ((u ^ (u >> 16)) & 0xffff) / 65536f; }
        int i = (int)MathF.Floor(t);
        float f = t - i;
        f = f * f * (3 - 2 * f);
        return H(seed, k, i) + (H(seed, k, i + 1) - H(seed, k, i)) * f;
    }
}

/// <summary>The marker map's layer (the experiment): its brown paper, torn, over the offer's scrap, and its marks, at the window's resolution.</summary>
public partial class RoguetripMarkerLayer : Control
{
    /// <summary>The plan, the scrap's box and the job map's box on the sheet (shell pixels); null: nothing drawn.</summary>
    public required Func<(RoguetripMarkerMap.Plan Plan, RoguetripLayout.Box Scrap, RoguetripLayout.Box Map)?> Data { get; init; }
    public required Func<bool> Covered { get; init; }
    public Font? Lee { get; init; }

    // a marker's black, a red-brown marker, the kraft paper's tones
    public static readonly Color Black = Color.Color8(30, 24, 20), Red = Color.Color8(128, 30, 22), Kraft = Color.Color8(178, 124, 80), KraftLight = Color.Color8(204, 158, 112);

    private float _s;
    private Vector2 _off;
    private Vector2 T(float x, float y) => _off + new Vector2(x, y) * _s;
    private static readonly Dictionary<(int, int, int), ImageTexture> Papers = [];

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Covered() || Data() is not { } d) return;
        var size = GetViewportRect().Size;
        _s = Mathf.Min(size.X / ShellFrame.W, size.Y / ShellFrame.H);
        _off = (size - new Vector2(ShellFrame.W, ShellFrame.H) * _s) / 2;
        var plan = d.Plan;
        DrawPaper(d.Scrap, plan.Seed);
        var o = new Vector2(d.Map.X, d.Map.Y);
        int k = 0;
        // the roads: the paved ones' black first (all of them), then their paper inside, so crossings join as a drawn road does
        var paved = plan.Strokes.Where(s => s.Kind == "paved").Select(s => Wobble(s.Points, o, plan.Seed, k++, 0.7f)).ToList();
        foreach (var p in paved) DrawPolyline(p, Black, 4.4f * _s, true);
        foreach (var s in plan.Strokes.Where(s => s.Kind == "dirt")) Dashed(Wobble(s.Points, o, plan.Seed, k++, 0.6f), Black, 1.5f, 5f, 3.2f);
        foreach (var p in paved) DrawPolyline(p, KraftLight, 2.0f * _s, true);
        foreach (var s in plan.Strokes.Where(s => s.Kind == "route"))
        {
            var p = Wobble(s.Points, o, plan.Seed, k++, 0.5f);
            Dashed(p, Red, 1.8f, 4.5f, 3f);
            if (p.Length >= 2) Arrow(p[^2], p[^1], Red, 1.8f, 6f);
        }
        foreach (var s in plan.Strokes.Where(s => s.Kind == "leader")) DrawPolyline(Wobble(s.Points, o, plan.Seed, k++, 0.2f), new Color(Red, 0.8f), 0.9f * _s, true);
        foreach (var g in plan.Signs) DrawSign(g, o, plan.Seed);
        if (Lee is null) return;
        foreach (var w in plan.Words) Letter(w, o);
    }

    /// <summary>The stroke at the window's scale, with a marker's slight wobble (a slow sideways drift, deterministic), resampled every 3 px.</summary>
    private Vector2[] Wobble(List<V> pts, Vector2 o, int seed, int k, float amp)
    {
        var outp = new List<Vector2>();
        float walked = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            var a = new Vector2(pts[i].X, pts[i].Y) + o;
            var b = new Vector2(pts[i + 1].X, pts[i + 1].Y) + o;
            float len = a.DistanceTo(b);
            var dir = (b - a) / Mathf.Max(len, 0.001f);
            var n = new Vector2(-dir.Y, dir.X);
            int steps = Math.Max(1, (int)(len / 3));
            for (int j = (i == 0 ? 0 : 1); j <= steps; j++)
            {
                float t = len * j / steps, at = walked + t;
                float off = (RoguetripMarkerMap.Noise(seed, k, at / 22f) - 0.5f) * 2 * amp + (RoguetripMarkerMap.Noise(seed, k + 977, at / 6f) - 0.5f) * 0.5f * amp;
                var p = a + dir * t + n * off;
                outp.Add(T(p.X, p.Y));
            }
            walked += len;
        }
        return [.. outp];
    }

    private void Dashed(Vector2[] p, Color c, float w, float on, float off)
    {
        float phase = 0;
        for (int i = 0; i + 1 < p.Length; i++)
        {
            float len = p[i].DistanceTo(p[i + 1]) / _s;
            for (float t = 0; t < len;)
            {
                float per = on + off, ph = phase % per, left = ph < on ? on - ph : per - ph, step = MathF.Min(left, len - t);
                if (ph < on && step > 0) DrawLine(p[i].Lerp(p[i + 1], t / len), p[i].Lerp(p[i + 1], (t + step) / len), c, w * _s, true);
                t += MathF.Max(step, 0.01f);
                phase += MathF.Max(step, 0.01f);
            }
        }
    }

    private void Arrow(Vector2 from, Vector2 to, Color c, float w, float len)
    {
        var dir = (to - from).Normalized();
        var n = new Vector2(-dir.Y, dir.X);
        DrawLine(to, to - dir * len * _s + n * len * 0.55f * _s, c, w * _s, true);
        DrawLine(to, to - dir * len * _s - n * len * 0.55f * _s, c, w * _s, true);
    }

    private void DrawSign(RoguetripMarkerMap.Sign g, Vector2 o, int seed)
    {
        var p = new Vector2(g.X, g.Y) + o;
        Vector2 Q(float x, float y) => T(p.X + x, p.Y + y);
        switch (g.Kind)
        {
            case "star":
            {
                var pts = new Vector2[11];
                for (int i = 0; i <= 10; i++)
                {
                    float a = -Mathf.Pi / 2 + i * Mathf.Pi / 5, r = i % 2 == 0 ? 6.2f : 2.6f;
                    pts[i] = Q(r * Mathf.Cos(a), r * Mathf.Sin(a));
                }
                DrawPolyline(pts, Red, 1.6f * _s, true);
                break;
            }
            case "cross":
                DrawLine(Q(-4.5f, -4.5f), Q(4.5f, 4.5f), Red, 2.2f * _s, true);
                DrawLine(Q(-4.5f, 4.5f), Q(4.5f, -4.5f), Red, 2.2f * _s, true);
                break;
            case "house":
                DrawPolyline([Q(-4.5f, 0), Q(-4.5f, 5), Q(4.5f, 5), Q(4.5f, 0), Q(0, -4.5f), Q(-4.5f, 0), Q(4.5f, 0)], Red, 1.6f * _s, true);
                break;
            case "exit":
            {
                var dir = new Vector2(g.DX, g.DY);
                var a = p + dir * 5;
                var b = p + dir * 17;
                DrawLine(T(a.X, a.Y), T(b.X, b.Y), Black, 2f * _s, true);
                Arrow(T(a.X, a.Y), T(b.X, b.Y), Black, 2f, 6f);
                break;
            }
            case "building":
                foreach (var (dx, dy) in new[] { (-4f, -2f), (1f, -3f), (-1.5f, 2f) })
                    DrawRect(new Rect2(Q(dx, dy), new Vector2(3.2f, 3.2f) * _s), Black, false, 1.1f * _s, true);
                break;
            case "north":
                DrawLine(Q(5, 12), Q(5, -12), Black, 1.6f * _s, true);
                Arrow(Q(5, 12), Q(5, -12), Black, 1.6f, 5f);
                if (Lee is not null) DrawString(Lee, Q(-9, 9), "N", HorizontalAlignment.Left, -1, Mathf.Max(1, Mathf.RoundToInt(17 * _s)), Black);
                break;
        }
    }

    /// <summary>A word in the notepad's hand, as large as its box takes (its height, no wider than it), on its baseline.</summary>
    private void Letter(RoguetripMarkerMap.Word w, Vector2 o)
    {
        var r = w.Rect;
        int size = Mathf.Max(1, Mathf.RoundToInt(r.H * 1.15f * _s));
        float tw = Lee!.GetStringSize(w.Text, HorizontalAlignment.Left, -1, size).X;
        if (tw > r.W * 1.1f * _s) { size = Mathf.Max(1, (int)(size * r.W * 1.1f * _s / tw)); tw = Lee.GetStringSize(w.Text, HorizontalAlignment.Left, -1, size).X; }
        var at = T(o.X + r.X + r.W / 2, o.Y + r.Y + r.H / 2) + new Vector2(-tw / 2, (Lee.GetAscent(size) - Lee.GetDescent(size)) / 2);
        DrawString(Lee, at, w.Text, HorizontalAlignment.Left, -1, size, w.Red ? Red : Black);
    }

    /// <summary>The scrap of kraft paper: torn edges (a slow wander and a fine fray), creased, darker toward its edges.</summary>
    private void DrawPaper(RoguetripLayout.Box b, int seed)
    {
        var pts = new List<Vector2>();
        var uvs = new List<Vector2>();
        float per = 2 * (b.W + b.H), step = 2.5f, c = 6;
        // each edge torn inward (a slow wander and a fine fray), the corners a point each, so the outline never crosses itself
        void Put(Vector2 p) { pts.Add(T(p.X, p.Y)); uvs.Add(new Vector2((p.X - b.X) / b.W, (p.Y - b.Y) / b.H)); }
        var corners = new[] { new Vector2(b.X, b.Y), new Vector2(b.Right, b.Y), new Vector2(b.Right, b.Bottom), new Vector2(b.X, b.Bottom) };
        float along = 0;
        for (int e = 0; e < 4; e++)
        {
            var a = corners[e];
            var z = corners[(e + 1) % 4];
            float len = a.DistanceTo(z);
            var dir = (z - a) / len;
            var n = new Vector2(-dir.Y, dir.X);
            Put(a + (dir + n) * (1.5f + 2.5f * RoguetripMarkerMap.Noise(seed, 3, e)));
            for (float t = c; t < len - c; t += step)
            {
                float inset = 0.5f + 3.2f * RoguetripMarkerMap.Noise(seed, 1, (along + t) / 14f) + 1.2f * RoguetripMarkerMap.Noise(seed, 2, (along + t) / 2.2f);
                Put(a + dir * t + n * inset);
            }
            along += len;
        }
        DrawPolygon([.. pts], [Colors.White], [.. uvs], Paper((int)b.W, (int)b.H, seed & 7));
    }

    /// <summary>The notepad's hand (Lee, the install's font), or null.</summary>
    public static Font? LoadLee(I76.Formats.Vfs.GameInstall install)
    {
        if (install.Root is null || (install.FindFile("Lee_____.ttf") ?? Path.Combine(install.Root, "Lee_____.ttf")) is not { } path || !File.Exists(path)) return null;
        var f = new FontFile { Antialiasing = TextServer.FontAntialiasing.Gray };
        return f.LoadDynamicFont(path) == Error.Ok ? f : null;
    }

    /// <summary>The paper's picture: kraft brown, mottled, a few soft creases, darker toward the edges (two texels a shell pixel).</summary>
    private static ImageTexture Paper(int w, int h, int seed)
    {
        if (Papers.TryGetValue((w, h, seed), out var have)) return have;
        int W = w * 2, H = h * 2;
        var px = new byte[W * H * 4];
        // a few creases: lines across the sheet, each darkening a soft band on one side and lightening the other
        var creases = Enumerable.Range(0, 5).Select(i => (A: RoguetripMarkerMap.Noise(seed, 40 + i, 0.5f) * MathF.PI, C: RoguetripMarkerMap.Noise(seed, 60 + i, 0.5f))).ToList();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = (float)x / W, v = (float)y / H;
                float n = 0.5f * RoguetripMarkerMap.Noise2(seed, 3, x / 23f, y / 23f) + 0.3f * RoguetripMarkerMap.Noise2(seed, 5, x / 7f, y / 7f) + 0.2f * RoguetripMarkerMap.Noise2(seed, 9, x / 3f, y / 3f);
                float shade = 0.9f + 0.18f * n;
                foreach (var (a, c) in creases)
                {
                    float d = (u - 0.5f) * MathF.Cos(a) + (v - 0.5f) * MathF.Sin(a) - (c - 0.5f) * 0.8f;
                    shade *= 1 + 0.035f * MathF.Exp(-d * d * 900) * MathF.Sign(d) - 0.03f * MathF.Exp(-d * d * 20000);
                }
                float edge = MathF.Min(MathF.Min(u, 1 - u) * w, MathF.Min(v, 1 - v) * h);
                shade *= 0.82f + 0.18f * Math.Clamp(edge / 14f, 0, 1);
                int i = (y * W + x) * 4;
                px[i] = (byte)Math.Clamp(RoguetripMarkerLayer.Kraft.R8 * shade, 0, 255);
                px[i + 1] = (byte)Math.Clamp(RoguetripMarkerLayer.Kraft.G8 * shade, 0, 255);
                px[i + 2] = (byte)Math.Clamp(RoguetripMarkerLayer.Kraft.B8 * shade, 0, 255);
                px[i + 3] = 255;
            }
        var img = Image.CreateFromData(W, H, false, Image.Format.Rgba8, px);
        img.GenerateMipmaps();
        return Papers[(w, h, seed)] = ImageTexture.CreateFromImage(img);
    }
}
