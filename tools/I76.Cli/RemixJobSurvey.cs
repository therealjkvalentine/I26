using System.Globalization;
using System.Numerics;
using I76.Formats.Assembly;
using I76.Formats.Fsm;
using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Vfs;
using I76.Sim.Missions;
using I76.Sim.Session;

namespace I76.Cli;

/// <summary>
/// i76 remix survey [--seeds A-B] [--sim] [--convoy] [--tsv FILE]: rolled jobs (seed N at challenge RemixRun.Challenges[N % 4], every map,
/// as RemixTrafficTests rolls them) measured for what a player meets (docs/remix-missions.md "Measured"): civilian traffic and why a job has
/// none; whether its words name a hideout, a safe house or both; whether its destination sits at a road's dead end and what stands there;
/// whether a friendly car marks the way out; the start's distance from the nearest hostile parked at tick 0 and from the entries cars come
/// in at. --sim builds each job with a crew of eight and runs it idle for two minutes: each seat's distance from the nearest hostile at
/// tick 0 and from the first hostile put into the map. --convoy runs every convoy job with the player 500 m from the convoy's lead (inside
/// its roll trigger) and measures how far the lead drives in the next two minutes.
/// </summary>
public static class RemixJobSurvey
{
    public static int Run(GameInstall install, List<string> argv)
    {
        var inv = CultureInfo.InvariantCulture;
        string? Opt(string n) => argv.IndexOf(n) is var i and >= 0 && i + 1 < argv.Count ? argv[i + 1] : null;
        var ab = (Opt("--seeds") ?? "1-500").Split('-');
        int a = int.Parse(ab[0], inv), b = ab.Length > 1 ? int.Parse(ab[1], inv) : a;
        if (argv.Contains("--stock")) return Stock(install);
        if (argv.Contains("--radii"))
        {
            // each object set down alone on T07's open ground, its structure's bounding radius in the built mission
            string dir = Path.Combine(Path.GetTempPath(), "i26-remix-radii-" + Environment.ProcessId);
            GameInstall.UserMissionDir = dir;
            foreach (var ob in argv.SkipWhile(x => x != "--radii").Skip(1))
            {
                var sp = new RemixSpec { Id = "xrad", Title = "RADII", Base = "t07", Start = new PoseSpec { At = [2120, 47900] } };
                sp.Places["home"] = [[2120, 47960]];
                sp.Objective.Template = "deliver";
                sp.Objective.Home = new ZoneSpec { Place = "home", Radius = 80 };
                sp.Text.Objectives.Add("x"); sp.Text.Failures.AddRange(["a", "b"]);
                sp.Props.Add(new PropSpec { Object = ob, Type = 2, At = [1500, 48300] });
                RemixBuilder.Build(install, sp).WriteTo(dir);
                var vfs = new AssetVfs(install);
                var asm = new ModelAssembler(vfs);
                var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission("xrad")!), asm, "vppirna1.vcf", rand: new I76.Sim.Rng.CrtRand(1));
                var st = setup.Statics.Objects.Where(o => o.Name.Equals(ob, StringComparison.OrdinalIgnoreCase)).OrderBy(o => Math.Abs(o.Origin.X - 1500) + Math.Abs(o.Origin.Z - 48300)).FirstOrDefault();
                Console.WriteLine(st is null ? $"{ob}: none" : string.Create(CultureInfo.InvariantCulture, $"{ob}: radius {st.Radius:0.0} bound {st.BoundRadius:0.0} sphere {st.SphereRadius:0.0} nodes {st.Nodes.Count}"));
            }
            return 0;
        }
        if (argv.Contains("--still") && argv.SkipWhile(x => x != "--missions").Skip(1).FirstOrDefault() is { } ms)
        {
            foreach (var m in ms.Split(',')) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{m}: the player's car moved {StillDrift(install, m, 1, 20f):0.0} m in 20 s, nobody touching anything"));
            return 0;
        }
        if (argv.Contains("--still"))
        {
            // each rolled job built with a crew of eight, nobody touching anything for 20 s: how far each seat's car moves on its own
            var ic = CultureInfo.InvariantCulture;
            var ab2 = (argv.SkipWhile(x => x != "--seeds").Skip(1).FirstOrDefault() ?? "1-500").Split('-');
            int a2 = int.Parse(ab2[0], ic), b2 = ab2.Length > 1 ? int.Parse(ab2[1], ic) : a2;
            string dir = Path.Combine(Path.GetTempPath(), "i26-remix-still-" + Environment.ProcessId);
            GameInstall.UserMissionDir = dir;
            int cnt = 0, bad = 0;
            var lines = new List<string> { "seed	map	template	start	max_drift" };
            for (int seed = a2; seed <= b2; seed++)
            {
                var spec = RemixDirector.Roll(seed, new RemixDirector.JobAsk { Id = "xstill", Challenge = RemixRun.Challenges[seed % 4] });
                if (argv.Contains("--across"))
                {
                    var msnA = new MissionFile(install.FindMission(spec.Base)!);
                    var terA = TerrainTiles.Load(msnA, MissionWorld.FindTerrain(install, msnA)!);
                    var (gx, gz) = RemixBuilder.Gradient(terA, spec.Start!.At[0], spec.Start.At[1]);
                    double down = Math.Atan2(-gx, -gz) * 180 / Math.PI;
                    double h1 = (down + 90 + 360) % 360, h2 = (down - 90 + 360) % 360;
                    double Diff(double a, double b) => Math.Abs(((a - b) % 360 + 540) % 360 - 180);
                    spec.Start.Heading = Diff(h1, spec.Start.Heading) < Diff(h2, spec.Start.Heading) ? h1 : h2;
                }
                RemixBuilder.Build(install, spec).WriteTo(dir);
                double d = StillDrift(install, spec.Id, argv.SkipWhile(x => x != "--crew").Skip(1).FirstOrDefault() is { } cr ? int.Parse(cr, ic) : 8, 20f);
                cnt++;
                if (d > 2) bad++;
                lines.Add(string.Create(ic, $"{seed}	{spec.Base}	{spec.Objective.Template}	{spec.Start!.At[0]:0},{spec.Start.At[1]:0}	{d:0.0}"));
                var msn0 = new MissionFile(install.FindMission(spec.Base)!);
                var ter0 = TerrainTiles.Load(msn0, MissionWorld.FindTerrain(install, msn0)!);
                double sl = RemixBuilder.Slope(ter0, spec.Start.At[0], spec.Start.At[1]);
                if (d > 2 || argv.Contains("--all")) Console.WriteLine(string.Create(ic, $"seed {seed} {spec.Base} {spec.Objective.Template} start {spec.Start.At[0]:0},{spec.Start.At[1]:0} slope {sl:0.0} deg: a seat moved {d:0.0} m in 20 s"));
            }
            if (argv.SkipWhile(x => x != "--tsv").Skip(1).FirstOrDefault() is { } tp) File.WriteAllLines(tp, lines);
            Console.WriteLine($"{cnt} jobs; a seat of eight moved more than 2 m in 20 s, nobody touching anything, in {bad}");
            return 0;
        }
        if (argv.Contains("--drift"))
        {
            // every place a job may start the player at, the car left alone there 20 s: how far it rolls
            string dir = Path.Combine(Path.GetTempPath(), "i26-remix-drift-" + Environment.ProcessId);
            GameInstall.UserMissionDir = dir;
            foreach (var t in RemixNodes.Builtin())
            {
                var spots = t.Starts.Select(x => (x.Name, x.At, x.Heading)).Concat(t.Nodes.Where(n => n.Kinds.Any(k => k is "start" or "pickup" or "home" or "hideout") && (!n.IsInside || n.Kinds.Contains("start"))).Select(n => (n.Name, n.At, n.Heading ?? 0.0)));
                foreach (var (name, at, hd) in spots)
                {
                    var sp = new RemixSpec { Id = "xdrift", Title = "DRIFT", Base = t.Base, Start = new PoseSpec { At = at, Heading = hd } };
                    sp.Places["home"] = [[at[0] + 2000, at[1]]];
                    sp.Objective.Template = "deliver";
                    sp.Objective.Home = new ZoneSpec { Place = "home", Radius = 10 };
                    sp.Text.Objectives.Add("x"); sp.Text.Failures.AddRange(["a", "b"]);
                    RemixBuilder.Build(install, sp).WriteTo(dir);
                    var vfs = new AssetVfs(install);
                    var asm = new ModelAssembler(vfs);
                    var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission("xdrift")!), asm, "vppirna1.vcf", rand: new I76.Sim.Rng.CrtRand(1), seed: 1);
                    var s = new SimSession(setup, SessionOptions.SinglePlayer, SimRate.Default);
                    foreach (var hm in setup.Humans) s.AddDriver(hm);
                    var me = setup.World.Player!;
                    var p0 = me.Pos;
                    for (int k = 0; k < s.Rate.TicksFor(20f); k++) s.Tick([default]);
                    double d = Math.Sqrt((me.Pos.X - p0.X) * (me.Pos.X - p0.X) + (me.Pos.Z - p0.Z) * (me.Pos.Z - p0.Z));
                    if (d > 15) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{t.Base} {name}: rolled {d:0} m in 20 s"));
                }
            }
            return 0;
        }
        if (argv.SkipWhile(x => x != "--roadbox").Skip(1).Take(2).ToList() is [var rb, var box])
        {
            // the road centre samples (every 10 m, with their kind) inside a box x0,z0,x1,z1 of a map
            var b4 = box.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            var msnR = new MissionFile(install.FindMission(rb)!);
            var terR = TerrainTiles.Load(msnR, MissionWorld.FindTerrain(install, msnR)!);
            foreach (var r in RemixTraffic.Roads(msnR).Where(r => r.X >= b4[0] && r.X <= b4[2] && r.Z >= b4[1] && r.Z <= b4[3]))
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{r.X:0} {r.Z:0} kind {r.Kind} h {RemixBuilder.GroundAt(terR, (float)r.X, (float)r.Z):0.0}"));
            return 0;
        }
        if (argv.Contains("--turrets"))
        {
            // each map's gun emplacements in a generated job (a crew put at its first start): where, which side, its guns
            string dir = Path.Combine(Path.GetTempPath(), "i26-remix-turrets-" + Environment.ProcessId);
            GameInstall.UserMissionDir = dir;
            foreach (var t in RemixNodes.Builtin())
            {
                var sp = new RemixSpec { Id = "xturr", Title = "TURRETS", Base = t.Base, Start = new PoseSpec { At = t.Starts[0].At, Heading = t.Starts[0].Heading } };
                sp.Places["home"] = [[t.Starts[0].At[0] + 3000, t.Starts[0].At[1]]];
                sp.Objective.Template = "deliver";
                sp.Objective.Home = new ZoneSpec { Place = "home", Radius = 10 };
                sp.Text.Objectives.Add("x"); sp.Text.Failures.AddRange(["a", "b"]);
                RemixBuilder.Build(install, sp).WriteTo(dir);
                var vfs = new AssetVfs(install);
                var asm = new ModelAssembler(vfs);
                var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission("xturr")!), asm, "vppirna1.vcf", rand: new I76.Sim.Rng.CrtRand(1), seed: 1);
                foreach (var v in setup.World.Vehicles.Where(v => v.IsEmplacement))
                {
                    var e = setup.Entities.FirstOrDefault(x => x.Vehicle == v);
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{t.Base} {v.Definition} at {v.Pos.X:0},{v.Pos.Z:0} team {e?.Team}"));
                }
            }
            return 0;
        }
        if (argv.SkipWhile(x => x != "--walk").Skip(1).Take(3).ToList() is [var ws, var wt, var wn])
        {
            // a co-op crew's walk of a rolled job (RemixCheck.Walk, as RemixCoopTests walks it): seed, template, seats
            string dir = Path.Combine(Path.GetTempPath(), "i26-remix-walk-" + Environment.ProcessId);
            GameInstall.UserMissionDir = dir;
            int sd = int.Parse(ws, CultureInfo.InvariantCulture), seatsN = int.Parse(wn, CultureInfo.InvariantCulture);
            var sp0 = RemixDirector.Roll(sd, new RemixDirector.JobAsk { Template = wt, Challenge = 1.0 });
            var job = new CoopJob(4242, RemixBuilder.Version, 1, sp0.Base, wt, sd, 1.0, seatsN);
            var built = job.Build(install);
            built.WriteTo(dir);
            var spec = job.Spec();
            var vfs = new AssetVfs(install);
            var r = RemixCheck.Walk(vfs, new ModelAssembler(vfs), CoopJob.Stem, spec, seats: seatsN);
            Console.WriteLine($"{sp0.Base} {wt} x{seatsN}: {r.Trace}");
            return 0;
        }
        if (argv.Contains("--yards"))
        {
            foreach (var t in RemixNodes.Builtin())
                foreach (var y in t.Of("yard"))
                {
                    var best = t.Routes.Concat(t.Traffic).Select(r => (r.Name, D: r.Points.Min(p => Dist(p, y.At)))).OrderBy(x => x.D).FirstOrDefault();
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{t.Base} {y.Name}: nearest road {best.Name} {best.D:0} m"));
                }
            return 0;
        }
        Track = argv.Contains("--track");
        bool sim = argv.Contains("--sim"), convoy = argv.Contains("--convoy"), build = argv.Contains("--build");
        var tables = RemixNodes.Builtin();
        var ends = new Dictionary<string, List<double[]>>(StringComparer.OrdinalIgnoreCase);
        var tsv = new List<string> { "seed\tmap\ttemplate\tciv\tciv_why\thideout\tsafe\tdest\tdest_dead_end\tdest_props\tmarker\tstart_hostile0\tstart_entry\tseat_hostile0\tseat_spawn\tspawn_at\tconvoy_moved" };
        int n = 0, civ = 0, civCars = 0, hide = 0, safe = 0, both = 0, deadEnd = 0, dressed = 0, marked = 0, ends0 = 0, convoys = 0, moved = 0;
        var why = new Dictionary<string, int>();
        int spokenHide = 0;
        var convoyBy = new SortedDictionary<string, (int N, int Moved)>(StringComparer.Ordinal);
        var spokenBy = new Dictionary<string, int>();
        var under500 = new Dictionary<string, int>();
        var perMap = new SortedDictionary<string, (int Jobs, int Civ)>(StringComparer.Ordinal);
        string outDir = Path.Combine(Path.GetTempPath(), "i26-remix-survey-" + Environment.ProcessId);
        GameInstall.UserMissionDir = outDir;
        for (int seed = a; seed <= b; seed++)
        {
            var spec = RemixDirector.Roll(seed, new RemixDirector.JobAsk { Tables = tables, Id = "xsurv", Challenge = RemixRun.Challenges[seed % 4] });
            var map = tables.First(t => t.Base == spec.Base);
            n++;
            var pm = perMap.GetValueOrDefault(spec.Base);
            // 1. traffic, and why none
            int tc = spec.Traffic?.Count ?? 0;
            string cw = tc > 0 ? "yes" : CivWhy(spec, map);
            if (tc > 0) { civ++; civCars += tc; }
            why[cw] = why.GetValueOrDefault(cw) + 1;
            perMap[spec.Base] = (pm.Jobs + 1, pm.Civ + (tc > 0 ? 1 : 0));
            // 2. the words
            string words = string.Join(" ", spec.Text.Objectives.Concat(spec.Text.Notes)).ToLowerInvariant();
            string said = string.Join(" ", spec.Voice.Where(v => v.Line is not null).Select(v => RemixVoice.ById(v.Line!)!.Text)).ToLowerInvariant();
            if (said.Contains("hideout")) { spokenHide++; spokenBy[spec.Objective.Template] = spokenBy.GetValueOrDefault(spec.Objective.Template) + 1; }
            bool h = words.Contains("hideout") || said.Contains("hideout"), sf = words.Contains("safe house") || said.Contains("safe house");
            if (h) hide++;
            if (sf) safe++;
            if (h && sf) both++;
            // 3. the places the player must reach at a road's dead end, and what stands there; a friendly car at the destination
            if (build || sim || convoy) RemixBuilder.Build(install, spec).WriteTo(outDir);
            if (argv.Contains("--print"))
            {
                foreach (var (cn, c) in spec.Cars.Where(kv => kv.Value.Team == 1)) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"seed {seed} {spec.Base} {spec.Objective.Template}: {cn} {c.Vcf} at {c.At[0]:0},{c.At[1]:0} heading {c.Heading:0}"));
                foreach (var pr in spec.Props.Where(p => p.Decor)) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"seed {seed}: decor {pr.Object} at {pr.At[0]:0},{pr.At[1]:0}"));
                foreach (var (who, pl) in spec.Who) Console.WriteLine($"seed {seed}: {pl} at {pl}: {string.Join(",", spec.Places[who][0])} ({who})");
            }
            if (!ends.TryGetValue(spec.Base, out var de)) ends[spec.Base] = de = DeadEnds(install, spec.Base);
            var (dl, dest) = Destination(spec);
            var atEnds = RemixDecor.Places(spec).Where(pl => de.Any(e => Dist(e, pl.At) < RemixDecor.Near)).ToList();
            bool atEnd = atEnds.Count > 0;
            int props = atEnds.Sum(pl => spec.Props.Count(p => p.Decor && Dist(p.At, pl.At) < 140));
            bool mark = dest is not null && spec.Cars.Any(kv => kv.Value.Team == 1 && !RemixRoles.Friendlies(spec).Any(r => r.Car == kv.Key) && Dist(kv.Value.At, dest) < 120);
            if (atEnd) { deadEnd++; if (props > 0) dressed++; }
            if (mark) marked++;
            // 6. the start against the hostiles parked at tick 0 and the entries cars come in at
            var st = spec.Start?.At ?? [0, 0];
            double h0 = Parked(spec, map).Concat(map.Guns).Select(p => Dist(p, st)).DefaultIfEmpty(double.PositiveInfinity).Min();
            double en = Entries(spec).Select(p => Dist(p, st)).DefaultIfEmpty(double.PositiveInfinity).Min();
            if (h0 < 500) under500[spec.Objective.Template] = under500.GetValueOrDefault(spec.Objective.Template) + 1;
            string seat0 = "", seatSpawn = "", spawnAt = "", conv = "";
            if (sim || convoy) { }
            if (sim)
            {
                var (s0, sp, at) = Seats(install, spec, map);
                seat0 = F(s0); seatSpawn = F(sp); spawnAt = at < 0 ? "" : F(at);
                if (s0 < 500) ends0++;
            }
            if (convoy && (spec.Objective.Convoy is not null || spec.Objective.Targets.Any(spec.Cars.ContainsKey)))
            {
                convoys++;
                double m = ConvoyMoved(install, spec);
                conv = F(m);
                if (m >= 300) moved++;
                var cb = convoyBy.GetValueOrDefault(spec.Objective.Template);
                convoyBy[spec.Objective.Template] = (cb.N + 1, cb.Moved + (m >= 300 ? 1 : 0));
            }
            tsv.Add(string.Join('\t', seed, spec.Base, spec.Objective.Template, tc, cw, h ? 1 : 0, sf ? 1 : 0, dl, atEnd ? 1 : 0, props, mark ? 1 : 0, F(h0), F(en), seat0, seatSpawn, spawnAt, conv));
        }
        if (Opt("--tsv") is { } path) File.WriteAllLines(path, tsv);
        Console.WriteLine($"{n} jobs (seeds {a}-{b})");
        Console.WriteLine(string.Create(inv, $"civilians: {civ} jobs ({100.0 * civ / n:0.0} %), {civCars} cars ({(civ > 0 ? (double)civCars / civ : 0):0.0} a job); without: {string.Join(", ", why.Where(k => k.Key != "yes").OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}"));
        Console.WriteLine("  by map: " + string.Join(", ", perMap.Select(k => $"{k.Key} {k.Value.Civ}/{k.Value.Jobs}")));
        Console.WriteLine($"words (text or spoken): hideout {hide}, safe house {safe}, both {both}; a spoken line says hideout in {spokenHide} ({string.Join(", ", spokenBy.Select(k => $"{k.Key} {k.Value}"))})");
        Console.WriteLine($"a place to reach at a dead end: {deadEnd} jobs, {dressed} with buildings set there{(build || sim || convoy ? "" : " (not built: --build)")}; a friendly car at the destination: {marked}");
        Console.WriteLine($"start within 500 m of a hostile parked at tick 0: {under500.Values.Sum()} ({string.Join(", ", under500.Select(k => $"{k.Key} {k.Value}"))})");
        if (sim) Console.WriteLine($"a seat of eight within 500 m of a hostile at tick 0: {ends0}");
        if (convoy) Console.WriteLine($"convoy jobs: {convoys}; the lead drove 300 m or more in the two minutes after the player came within its trigger: {moved} ({string.Join(", ", convoyBy.Select(k => $"{k.Key} {k.Value.Moved}/{k.Value.N}"))})");
        return 0;
    }

    /// <summary>
    /// --stock: each stock trip mission's action (its table's stock_action: the cars and script paths, a point every 300 m) against its
    /// map's paved roads: the share of those points within 60 m of a paved road's centre line, and its paved road length, beside whether
    /// the stock mission drives civilians (its team-0 nor*.vcf and bus actors, read with i76 remix map).
    /// </summary>
    private static int Stock(GameInstall install)
    {
        foreach (var t in RemixNodes.Builtin())
        {
            var roads = RemixTraffic.Roads(new MissionFile(install.FindMission(t.Base)!));
            var paved = roads.Where(r => r.Kind == 0).ToList();
            int near = t.StockAction.Count(p => paved.Any(r => (r.X - p[0]) * (r.X - p[0]) + (r.Z - p[1]) * (r.Z - p[1]) < 60 * 60));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{t.Base}: paved road {paved.Count * 10 / 1000.0:0.0} km; stock action on paved road {near}/{t.StockAction.Count} ({100.0 * near / Math.Max(1, t.StockAction.Count):0} %)"));
        }
        return 0;
    }

    /// <summary>The largest distance any of <paramref name="seats"/> cars moves on its own over <paramref name="seconds"/>, nobody at the controls (hostiles left as the job has them).</summary>
    internal static double StillDrift(GameInstall install, string mission, int seats, float seconds)
    {
        var vfs = new AssetVfs(install);
        var asm = new ModelAssembler(vfs);
        var coop = seats > 1 ? new CoopSetup(Enumerable.Repeat<string?>(null, seats).ToList()) { RespawnDelay = 1e6f } : null;
        var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission(mission)!), asm, "vppirna1.vcf", rand: new I76.Sim.Rng.CrtRand(1), coop: coop);
        var s = new SimSession(setup);
        var humans = coop is null ? [setup.World.Player!] : setup.Humans.ToList();
        foreach (var h in humans) s.AddDriver(h);
        var p0 = humans.Select(h => h.Pos).ToList();
        var inputs = humans.Select(_ => new CarInput()).ToArray();
        for (int k = 0; k < s.Rate.TicksFor(seconds); k++) { s.Tick(inputs); s.Combat?.Events.Clear(); (s.Combat?.Damage as I76.Sim.Damage.DamageModel)?.Events.Clear(); }
        return humans.Select((h, i) => Math.Sqrt((h.Pos.X - p0[i].X) * (h.Pos.X - p0[i].X) + (h.Pos.Z - p0[i].Z) * (h.Pos.Z - p0[i].Z))).Max();
    }

    private static string F(double d) => double.IsInfinity(d) ? "" : d.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>Why a job has no traffic: the map has no paved route, every route's ends are near the job, or the draw.</summary>
    private static string CivWhy(RemixSpec spec, RemixNodes map)
    {
        var routes = RemixTraffic.Candidates(map);
        if (routes.Count == 0) return "no-paved-route";
        var avoid = RemixTraffic.Avoid(spec).Select(x => x.At).ToList();
        bool any = routes.Any(r => RemixTraffic.Usable(r, avoid, map.Routes.Contains(r)) is not null);
        return any ? "draw" : "ends-near-job";
    }

    /// <summary>The last place a job sends the player to: its finish, its way out, its home, its hideout, its goal.</summary>
    internal static (string Label, double[]? At) Destination(RemixSpec spec)
    {
        var o = spec.Objective;
        foreach (var (l, z) in new[] { ("FINISH", o.Finish), ("ESCAPE", o.Escape), ("HOME", o.Home), ("HIDEOUT", o.Hideout), ("GOAL", o.Escort?.Goal) })
            if (z is not null && spec.Places.TryGetValue(z.Place, out var p) && p.Count > 0) return (l, p[0]);
        return ("", null);
    }

    /// <summary>The hostiles standing on the map at tick 0 (not waiting at the lot to be put in).</summary>
    private static IEnumerable<double[]> Parked(RemixSpec spec, RemixNodes map) =>
        RemixRoles.Hostiles(spec).Where(r => spec.Cars.TryGetValue(r.Car, out var c) && Dist(c.At, map.Lot) > 250).Select(r => spec.Cars[r.Car].At);

    private static IEnumerable<double[]> Entries(RemixSpec spec)
    {
        var o = spec.Objective;
        foreach (var e in o.Reinforce.Select(r => r.Entry).Append(o.Pursuit?.Entry ?? "").Concat(o.Entries))
            if (e.Length > 0 && spec.Places.TryGetValue(e, out var p) && p.Count > 0) yield return p[0];
    }

    /// <summary>The ends of the map's roads no other road meets (RemixRoadSurvey's dead ends).</summary>
    internal static List<double[]> DeadEnds(GameInstall install, string map)
    {
        var msn = new MissionFile(install.FindMission(map)!);
        var segs = msn.RoadSegments().Select(s => s.Points.Select(q => q.Raw.Length >= 24 ? new[] { (double)(I76.Formats.Bin.F32(q.Raw, 0) + I76.Formats.Bin.F32(q.Raw, 12)) / 2, (double)(I76.Formats.Bin.F32(q.Raw, 8) + I76.Formats.Bin.F32(q.Raw, 20)) / 2 } : new[] { (double)q.X, (double)q.Z }).ToList()).Where(s => s.Count > 1).ToList();
        var o = new List<double[]>();
        foreach (var s in segs)
            foreach (var e in new[] { s[0], s[^1] })
                if (!segs.Any(x => !ReferenceEquals(x, s) && x.Any(q => Dist(q, e) < 40))) o.Add(e);
        return o;
    }

    /// <summary>
    /// The job built with a crew of eight and run idle for two minutes: the least distance from any seat to a hostile standing at tick 0,
    /// and from any seat to the first hostile put into the map (its place when it comes in), and when that was (s; −1 none).
    /// </summary>
    private static (double Tick0, double Spawn, double At) Seats(GameInstall install, RemixSpec spec, RemixNodes map)
    {
        var vfs = new AssetVfs(install);
        var asm = new ModelAssembler(vfs);
        var path = install.FindMission(spec.Id)!;
        var coop = new CoopSetup(Enumerable.Repeat<string?>(null, 8).ToList()) { RespawnDelay = 1e6f };
        var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, path), asm, "vppirna1.vcf", rand: new I76.Sim.Rng.CrtRand(1), coop: coop);
        var s = new SimSession(setup);
        var humans = setup.Humans.ToList();
        foreach (var hm in humans) s.AddDriver(hm);
        var seats = humans.Select(x => new Vector2((float)x.Pos.X, (float)x.Pos.Z)).ToList();
        var vm = setup.Script!.Vm!;
        var keys = MissionScriptDecompiler.Keys(vm.Actors.Select(x => x.Label));
        var hostile = RemixRoles.Hostiles(spec).Select(r => Array.IndexOf(keys, RemixBuilder.PathPrefix + r.Car)).Where(i => i >= 0)
            .Select(i => vm.Actors[i].Handle as Entity).OfType<Entity>().Where(e => e.Vehicle is not null).ToList();
        var lot = new Vector2((float)map.Lot[0], (float)map.Lot[1]);
        Vector2 P(Entity e) => new((float)e.Vehicle!.Pos.X, (float)e.Vehicle.Pos.Z);
        double Near(Vector2 p) => seats.Min(q => Vector2.Distance(p, q));
        var out0 = hostile.Where(e => Vector2.Distance(P(e), lot) > 250).ToList();
        // and the map's own gun emplacements on the enemy's side
        var guns = setup.World.Vehicles.Where(v => v.IsEmplacement && setup.Entities.FirstOrDefault(e => e.Vehicle == v)?.Team == RemixRoles.EnemyTeam).Select(v => new Vector2((float)v.Pos.X, (float)v.Pos.Z));
        double t0 = out0.Select(e => Near(P(e))).Concat(guns.Select(Near)).DefaultIfEmpty(double.PositiveInfinity).Min();
        var waiting = hostile.Except(out0).ToHashSet();
        var inputs = humans.Select(_ => new CarInput()).ToArray();
        int ticks = s.Rate.TicksFor(120f);
        for (int t = 0; t < ticks && s.Script!.Result is null; t++)
        {
            s.Tick(inputs);
            s.Combat?.Events.Clear();
            (s.Combat?.Damage as I76.Sim.Damage.DamageModel)?.Events.Clear();
            foreach (var e in waiting)
                if (Vector2.Distance(P(e), lot) > 250) return (t0, Near(P(e)), t * s.TickSeconds);
        }
        return (t0, double.PositiveInfinity, -1);
    }

    /// <summary>
    /// A convoy job with the player put 500 m from the lead's parking (inside an intercept's 600 m roll; an ambush rolls by itself) on the
    /// line from the start, held there; the lead's path driven over the next two minutes, in metres.
    /// </summary>
    internal static bool Track;

    internal static double ConvoyMoved(GameInstall install, RemixSpec spec)
    {
        var vfs = new AssetVfs(install);
        var asm = new ModelAssembler(vfs);
        var path = install.FindMission(spec.Id)!;
        var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, path), asm, "vppirna1.vcf", rand: new I76.Sim.Rng.CrtRand(1), seed: 1);
        var s = new SimSession(setup, SessionOptions.SinglePlayer, SimRate.Default);
        foreach (var hm in setup.Humans) s.AddDriver(hm);
        var me = setup.World.Player!;
        var vm = setup.Script!.Vm!;
        var keys = MissionScriptDecompiler.Keys(vm.Actors.Select(x => x.Label));
        // the convoy's lead, or a raid's first truck parked at its yard
        string leadName = spec.Objective.Convoy?.Lead ?? spec.Objective.Targets.First(spec.Cars.ContainsKey);
        int li = Array.IndexOf(keys, RemixBuilder.PathPrefix + leadName);
        if (li < 0 || vm.Actors[li].Handle is not Entity { Vehicle: { } lead }) return double.NaN;
        var park = spec.Cars[leadName].At;
        var st = spec.Start!.At;
        if (spec.Objective.Template is "intercept" or "raid")
        {
            double inside = spec.Objective.Pullout is { } po ? po.Alert - 50 : 500, d = Dist(st, park), f = Math.Max(0, (d - inside) / Math.Max(1, d));
            float x = (float)(st[0] + (park[0] - st[0]) * f), z = (float)(st[1] + (park[1] - st[1]) * f);
            me.Pos = new I76.Sim.Math.Double3(x, setup.Ground.BareHeight(x, z) + 1, z);
            me.Vel = default;
        }
        double run = 0;
        var last = lead.Pos;
        int ticks = s.Rate.TicksFor(120f);
        for (int t = 0; t < ticks && s.Script!.Result is null; t++)
        {
            s.Tick([default]);
            s.Combat?.Events.Clear();
            (s.Combat?.Damage as I76.Sim.Damage.DamageModel)?.Events.Clear();
            if (I76.Sim.Weapons.Combat.IsDead(me)) { me.Pos = me.Pos; }
            if (Track && t % (5 * s.Rate.Label) == 0) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  [{t / s.Rate.Label,3} s] lead at ({lead.Pos.X:0},{lead.Pos.Z:0}) {lead.Speed:0.0} m/s"));
            double dx = lead.Pos.X - last.X, dz = lead.Pos.Z - last.Z;
            run += Math.Sqrt(dx * dx + dz * dz);
            last = lead.Pos;
        }
        if (Track) Console.WriteLine($"  end: result {s.Script!.Result?.ToString() ?? "running"} at {setup.Script.Host.Now:0} s, fail line {setup.Script.Host.End?.FailMessage}; player dead {I76.Sim.Weapons.Combat.IsDead(me)}");
        return run;
    }

    private static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
}

/// <summary>
/// i76 remix trap [--seeds A-B]: every rolled ambush job (the player waits, the convoy comes to him) built and run with the player held at
/// the start: the seconds from the end of the opening's narration (the first objective lettered for 8 s, or the start's spoken lines and
/// their 2 s of words, whichever is longer) to the first hostile car on his radar (a live car within 600 m: Combat.IsContact).
/// </summary>
public static class RemixTrapSurvey
{
    public static int Run(GameInstall install, List<string> argv)
    {
        var inv = CultureInfo.InvariantCulture;
        string? Opt(string n) => argv.IndexOf(n) is var i and >= 0 && i + 1 < argv.Count ? argv[i + 1] : null;
        var ab = (Opt("--seeds") ?? "1-500").Split('-');
        int a = int.Parse(ab[0], inv), b = ab.Length > 1 ? int.Parse(ab[1], inv) : a;
        string outDir = Path.Combine(Path.GetTempPath(), "i26-remix-trap-" + Environment.ProcessId);
        GameInstall.UserMissionDir = outDir;
        var after = new List<double>();
        for (int seed = a; seed <= b; seed++)
        {
            var spec = RemixDirector.Roll(seed, new RemixDirector.JobAsk { Id = "xtrap", Challenge = RemixRun.Challenges[seed % 4] });
            if (spec.Objective.Template != "ambush") continue;
            RemixBuilder.Build(install, spec).WriteTo(outDir);
            double said = 0;
            foreach (var clip in spec.Radio.Start.Concat(spec.Radio.Steps.Count > 0 ? spec.Radio.Steps[0] : []))
                said += RemixVoice.Lines.FirstOrDefault(l => l.Sound.Equals(clip, StringComparison.OrdinalIgnoreCase)) is { } l ? RemixVoice.Seconds(l) : 3;
            double narr = Math.Max(8, said + 2);
            var vfs = new AssetVfs(install);
            var asm = new ModelAssembler(vfs);
            var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission(spec.Id)!), asm, "vppirna1.vcf", rand: new I76.Sim.Rng.CrtRand(1), seed: 1);
            var s = new SimSession(setup, SessionOptions.SinglePlayer, SimRate.Default);
            foreach (var hm in setup.Humans) s.AddDriver(hm);
            var me = setup.World.Player!;
            var vm = setup.Script!.Vm!;
            var keys = MissionScriptDecompiler.Keys(vm.Actors.Select(x => x.Label));
            var hostile = RemixRoles.Hostiles(spec).Select(r => Array.IndexOf(keys, RemixBuilder.PathPrefix + r.Car)).Where(i => i >= 0)
                .Select(i => (vm.Actors[i].Handle as Entity)?.Vehicle).OfType<I76.Sim.Vehicles.Vehicle>().ToList();
            double contact = double.NaN;
            int ticks = s.Rate.TicksFor(180f);
            for (int t = 0; t < ticks && s.Script!.Result is null; t++)
            {
                s.Tick([default]);
                if (s.Combat is { } cb && hostile.Any(v => cb.IsContact(me, v))) { contact = (t + 1) * s.TickSeconds; break; }
            }
            after.Add(contact - narr);
            Console.WriteLine(string.Create(inv, $"seed {seed} {spec.Base}: narration {narr:0.0} s, first radar contact {contact:0.0} s: {contact - narr:0.0} s after"));
        }
        var ok = after.Where(x => !double.IsNaN(x)).Order().ToList();
        Console.WriteLine(string.Create(inv, $"{after.Count} ambush jobs: contact after the narration median {(ok.Count > 0 ? ok[ok.Count / 2] : double.NaN):0.0} s, {ok.Count(x => x is >= 5 and <= 20)} within 5-20 s, {ok.Count(x => x < 5)} sooner, {ok.Count(x => x > 20)} later, {after.Count - ok.Count} none in 180 s"));
        return 0;
    }
}
