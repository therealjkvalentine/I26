using I76.Formats.Remix;
using I76.Formats.Shell;
using I76.Formats.Tests;
using I76.Game.Shell;
using Xunit;
using Xunit.Abstractions;
using L = I76.Game.Shell.RoguetripLayout;

namespace I76.Game.Tests;

/// <summary>
/// ROGUETRIP's offer column, round fourteen (docs/remix-missions.md "The choice map"): the job's map on its own scrap with the notepad
/// under it, the notes in labelled sections. Over 500 rolled jobs: every word of the job kept and in order, in sections whose labels come
/// from the director (no prose taken apart in the shell), nothing off the notepad or out of its column; the notepad under the scrap and
/// apart from it, both inside the column (or the notepad out over the region's lower part, off its rings and routes); the job map's
/// drawing inside the scrap, centred there. The modern look's (the 1997 look keeps round thirteen's page).
/// </summary>
public class RoguetripColumnTests(ITestOutputHelper output)
{
    private static ShellDatabase Db() => ShellDatabase.Open(TestInstall.Install.FindFile("DATABASE.MW2")!);

    /// <summary>500 rolled jobs: runs 1..167, every offer of each (new runs: the run's start).</summary>
    private static IEnumerable<(RemixRun Run, RunOffer Offer, int Sel, int Count)> Jobs()
    {
        int n = 0;
        for (int r = 1; n < 500; r++)
        {
            var run = RemixRun.Start(r * 104729 % 999983, "vppirna1.vcf", "", "", 0);
            var offers = run.Offers(RemixNodes.Builtin());
            for (int i = 0; i < offers.Count && n < 500; i++, n++) yield return (run, offers[i], i, offers.Count);
        }
    }

    private static string RunLine(RemixRun run) => $"Run {run.Number}, job {run.Legs.Count + 1} of 4 (1 busted). ABX Leprechaun: armour 100%, chassis 100%, ammo 100%. Leaving Fort Stockton.";

    [InstallFact]
    public void TheNotesAreSectionsFromTheDirectorEveryWordKept()
    {
        var db = Db();
        var small = db.Font(L.TextFont);
        var big = db.Font(L.TitleFont);
        int jobs = 0, sections = 0, stacked = 0;
        float tallest = 0;
        string tallestWhat = "";
        var labels = new SortedDictionary<string, int>();
        foreach (var (run, o, sel, count) in Jobs())
        {
            var spec = run.Spec(o);
            var sec = RoguetripScreen.Sections(o, spec);
            // every note of the director's is a labelled line, and the notepad's own note is the same words
            Assert.Equal(spec.Text.Notes.Count, spec.Text.Brief.Count);
            for (int i = 0; i < spec.Text.Notes.Count; i++)
                Assert.True(spec.Text.Notes[i] == $"{spec.Text.Brief[i].Label}: {spec.Text.Brief[i].Text}" || spec.Text.Notes[i] == spec.Text.Brief[i].Text, spec.Text.Notes[i]);
            foreach (var (label, _) in sec) labels[label.ToUpperInvariant()] = labels.GetValueOrDefault(label.ToUpperInvariant()) + 1;
            foreach (var (style, pad) in new[] { (L.NotesStyle.Modern, L.PadLeft(true)) })
                foreach (float w in new[] { L.ScrapBox.W, L.ScrapBox.W + 160 })
                {
                    string title = RoguetripScreen.OfferTitle(o, sel), runLine = RunLine(run);
                    var (lines, h, cnt) = L.NotesText(w, title, $"{sel + 1} of {count}", sec, runLine, t => big.Measure(t), t => small.Measure(t), style, pad);
                    string what = $"run {run.Number} offer {sel + 1} ({o.Map} {o.Template}) width {w} scale {style.Body}";
                    Assert.True(h < float.MaxValue, $"{what}: a word wider than its column");
                    // every word, in order: the run's line, the title, each section's label and words
                    Assert.Equal(string.Join(" ", new[] { runLine, title }.Concat(sec.SelectMany(s => new[] { s.Label.ToUpperInvariant(), s.Text })).SelectMany(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries))),
                        string.Join(" ", lines.Select(l => l.Text)));
                    // nothing off the notepad's writing, no two lines on each other, a section's words right of its label
                    var slip = new L.Box(0, 0, w, h);
                    for (int i = 0; i < lines.Count; i++)
                    {
                        var l = lines[i];
                        float lh = (l.Big ? L.TitleLine : L.SlipLineH) * l.Scale;
                        var bx = new L.Box(l.X, l.Y, L.LineWidth(l, t => big.Measure(t), t => small.Measure(t)), lh - 0.5f);
                        Assert.True(bx.Within(new L.Box(pad, 0, w - pad - 9 + 0.01f, h)), $"{what}: '{l.Text}' leaves the writing ({bx})");
                        for (int j = i + 1; j < lines.Count; j++)
                        {
                            var m = lines[j];
                            var by = new L.Box(m.X, m.Y, L.LineWidth(m, t => big.Measure(t), t => small.Measure(t)), (m.Big ? L.TitleLine : L.SlipLineH) * m.Scale - 0.5f);
                            Assert.False(bx.Intersects(by), $"{what}: '{l.Text}' on '{m.Text}'");
                        }
                    }
                    Assert.True(new L.Box(cnt.X, cnt.Y, small.Measure(cnt.Text) * style.Run, small.Height * style.Run).Within(slip), $"{what}: the count leaves the notepad");
                    if (style == L.NotesStyle.Modern && w == L.ScrapBox.W)
                    {
                        if (lines.Where(l => l.Label).Any(lb => lines.Any(t => !t.Label && t.Y == lb.Y && t.X > lb.X)) == false && sec.Count > 0) stacked++;
                        if (h > tallest) { tallest = h; tallestWhat = what; }
                    }
                }
            jobs++; sections += sec.Count;
        }
        output.WriteLine($"{jobs} jobs, {sections} sections ({sections / (float)jobs:0.0} a job); labels: {string.Join(", ", labels.Select(kv => $"{kv.Key} {kv.Value}"))}");
        output.WriteLine($"the tallest notepad at the scrap's width, modern: {tallest:0} px ({tallestWhat}); {stacked} with the labels over their words");
    }

    /// <summary>The longest notes of the 500 (by their words) and a spread of the rest, laid out whole on the column.</summary>
    [InstallFact]
    public void TheColumnKeepsTheMapAndTheNotepadApartAndTheMapCentred()
    {
        var db = Db();
        var small = db.Font(L.TextFont);
        var big = db.Font(L.TitleFont);
        var map = db.Font(L.MapFont);
        var all = Jobs().Select(j => (j, Spec: j.Run.Spec(j.Offer))).ToList();
        // every job's notepad and scrap; the job map drawn (and its centring checked) for the longest notes and a spread of the rest
        var full = all.Select((x, i) => (x, i)).OrderByDescending(t => RoguetripScreen.Sections(t.x.j.Offer, t.x.Spec).Sum(s => s.Text.Length)).Take(12).Select(t => t.i)
            .Concat(all.Select((_, i) => i).Where(i => i % 25 == 0)).ToHashSet();
        int pages = 0, out_ = 0, mapped = 0;
        var levels = new int[L.NotesLevels];
        float minPaper = float.MaxValue, worstOff = 0;
        foreach (var (((run, o, sel, count), spec), index) in all.Select((x, i) => (x, i)))
        {
            var made = new Dictionary<(int, int), (I76.Formats.Mission.ArenaSketch Sketch, L.MarkPlan Marks)?>();
            (I76.Formats.Mission.ArenaSketch Sketch, L.MarkPlan Marks)? Map(int w, int h) => !full.Contains(index) ? null :
                made.TryGetValue((w, h), out var m) ? m : made[(w, h)] = L.JobMap(TestInstall.Install, spec, w, h, t => map.Measure(t) * L.JobScale, L.JobCell, L.JobRing);
            var offers = run.Offers(RemixNodes.Builtin());
            var pre = L.Region(RemixRegion.Builtin(), L.View, offers.Select(x => x.Map).ToList(), sel, run.Legs.Select(l => l.Map).ToList(), run.Map, _ => 0, L.MapCell, false, L.ScrapBox);
            var forbid = pre.Offers.Select(x => new L.Box(x.X - x.Radius - 2, x.Y - x.Radius - 2, 2 * x.Radius + 4, 2 * x.Radius + 4)).Concat(pre.Dots.Where(d => d.Kind != "town").Select(d => new L.Box(d.X - 5, d.Y - 5, 10, 10))).ToList();
            var forbidRoutes = pre.Segments.Where(sg => sg.Kind is L.Ink.Run or L.Ink.Approach or L.Ink.Leader).ToList();
            var sec = RoguetripScreen.Sections(o, spec);
            foreach (float pad in new[] { L.PadLeft(true) })
            {
                string title = RoguetripScreen.OfferTitle(o, sel);
                var page = L.Column(L.ScrapBox, Map, (w, lv) => L.NotesText(w, title, $"{sel + 1} of {count}", L.Kept(sec, lv), RunLine(run), t => big.Measure(t), t => small.Measure(t), L.NotesLevel(lv).Style, pad),
                    t => big.Measure(t), t => small.Measure(t), L.WidePage, forbid, forbidRoutes, L.NotesLevels);
                string what = $"run {run.Number} offer {sel + 1} ({o.Map} {o.Template}) level {page.Level}";
                Assert.True(page.Overflow.Count == 0, $"{what}: {string.Join(" | ", page.Overflow)}");
                levels[page.Level]++;
                // every word of the sections the level keeps, in order (a dropped section only at the last two levels)
                Assert.Equal(string.Join(" ", new[] { RunLine(run), title }.Concat(L.Kept(sec, page.Level).SelectMany(x => new[] { x.Label.ToUpperInvariant(), x.Text })).SelectMany(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries))),
                    string.Join(" ", page.Lines.Select(l => l.Text)));
                // the scrap above the notepad, apart; the scrap the column's width; both inside the column, or the notepad out over the region
                Assert.True(page.Paper.Bottom <= page.Slip.Y, $"{what}: the scrap reaches under the notepad");
                Assert.Equal(L.ScrapBox.W, page.Paper.W);
                Assert.True(page.Paper.Within(L.ScrapBox) && page.Paper.H >= L.MinPaperH - 0.01f, $"{what}: the scrap {page.Paper}");
                Assert.True(page.Slip.Within(L.ScrapBox) || page.Slip.Within(new L.Box(L.WidePage.X, L.WidePage.Y, L.ScrapBox.Right - L.WidePage.X, L.ScrapBox.Bottom - L.WidePage.Y)), $"{what}: the notepad leaves its place {page.Slip}");
                if (!page.Slip.Within(L.ScrapBox))
                {
                    out_++;
                    Assert.False(forbid.Any(f => f.Intersects(page.Slip)) || forbidRoutes.Any(r => L.Crosses(r, page.Slip)), $"{what}: the notepad on a ring or the run's road");
                }
                // every line inside the notepad
                foreach (var l in page.Lines)
                    Assert.True(new L.Box(l.X, l.Y, L.LineWidth(l, t => big.Measure(t), t => small.Measure(t)), (l.Big ? L.TitleLine : L.SlipLineH) * l.Scale - 0.5f).Within(page.Slip), $"{what}: '{l.Text}' leaves the notepad");
                // the job map's drawing inside the scrap's inside and centred there (within a pixel each way where it does not fill it)
                if (Map((int)page.SketchBox.W, (int)page.SketchBox.H) is { } m)
                {
                    var (x0, y0, x1, y1) = L.Content(m.Sketch, m.Marks);
                    var c = new L.Box(page.SketchBox.X + x0, page.SketchBox.Y + y0, x1 - x0, y1 - y0);
                    var inside = page.Paper.Grow(-L.MapMargin);
                    Assert.True(c.Within(inside.Grow(0.6f)), $"{what}: the map's drawing {c} leaves the scrap's inside {inside}");
                    float offX = MathF.Abs(c.X + c.W / 2 - (inside.X + inside.W / 2)), offY = MathF.Abs(c.Y + c.H / 2 - (inside.Y + inside.H / 2));
                    Assert.True(offX <= 1 && offY <= 1, $"{what}: the map's drawing off the middle by {offX:0.0}, {offY:0.0}");
                    worstOff = Math.Max(worstOff, Math.Max(offX, offY));
                    mapped++;
                }
                minPaper = Math.Min(minPaper, page.Paper.H);
                pages++;
            }
        }
        output.WriteLine($"{pages} columns: the scrap at least {minPaper:0} px high; {out_} notepads out over the region; the map's drawing (of {mapped}) off the middle by {worstOff:0.0} px at most");
        output.WriteLine($"remedies: {string.Join(", ", levels.Select((n, i) => $"level {i} ({(i == 0 ? "none" : i == 1 ? "tighter" : i == 2 ? "smaller" : i == 3 ? "no RATING" : "no RATING, no TRAFFIC")}) {n}"))}");
    }

    /// <summary>
    /// The remedies in order on a column too short for the longest notes of the 500 (run 290689 offer 1 under builder v13): each level
    /// is no taller than the one before, a section is left out only at the last two (RATING, then TRAFFIC), and the first level that fits
    /// is the one used, the scrap keeping its least height.
    /// </summary>
    [InstallFact]
    public void LongNotesTakeTheRemediesInOrder()
    {
        var db = Db();
        var small = db.Font(L.TextFont);
        var big = db.Font(L.TitleFont);
        var (run, o, sel, count) = Jobs().OrderByDescending(j => RoguetripScreen.Sections(j.Offer, j.Run.Spec(j.Offer)).Sum(x => x.Text.Length)).First();
        var sec = RoguetripScreen.Sections(o, run.Spec(o));
        (List<L.SlipLine> Lines, float H, (string, float, float) Count) Text(float w, int lv) => L.NotesText(w, RoguetripScreen.OfferTitle(o, sel), $"{sel + 1} of {count}",
            L.Kept(sec, lv), RunLine(run), t => big.Measure(t), t => small.Measure(t), L.NotesLevel(lv).Style, L.PadLeft(true));
        float prev = float.MaxValue;
        for (int lv = 0; lv < L.NotesLevels; lv++)
        {
            float h = Text(L.ScrapBox.W, lv).H;
            Assert.True(h <= prev + 0.01f, $"level {lv}: {h:0} px, taller than the level before ({prev:0})");
            prev = h;
            Assert.All(sec.Except(L.Kept(sec, lv)), x => Assert.Contains(x.Label, new[] { "Rating", "Traffic" }));
            if (lv < 3) Assert.Equal(sec.Count, L.Kept(sec, lv).Count);
        }
        // a column only as tall as the scrap's least height and the level-2 notes: the first fitting level is used, not more
        float need = Text(L.ScrapBox.W, 2).H;
        var column = new L.Box(L.ScrapBox.X, L.ScrapBox.Bottom - need - L.MinPaperH - L.PaperGap, L.ScrapBox.W, need + L.MinPaperH + L.PaperGap);
        var page = L.Column(column, (_, _) => null, Text, t => big.Measure(t), t => small.Measure(t), null, null, null, L.NotesLevels);
        output.WriteLine($"run {run.Number} offer {sel + 1}: level heights {string.Join(", ", Enumerable.Range(0, L.NotesLevels).Select(lv => Text(L.ScrapBox.W, lv).H.ToString("0")))} px; the short column takes level {page.Level}");
        Assert.True(page.Level <= 2 && page.Overflow.Count == 0, $"level {page.Level}: {string.Join(" | ", page.Overflow)}");
        Assert.True(page.Paper.H >= L.MinPaperH - 0.01f && page.Paper.Bottom <= page.Slip.Y);
    }
}
