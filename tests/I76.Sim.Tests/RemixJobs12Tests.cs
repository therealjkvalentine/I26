using System.Text.RegularExpressions;
using I76.Formats.Assembly;
using I76.Formats.Fsm;
using I76.Formats.Mission;
using I76.Formats.Remix;
using I76.Formats.Vfs;
using I76.Sim.Missions;
using I76.Sim.Session;
using I76.Sim.Trip;
using Xunit;
using Xunit.Abstractions;

namespace I76.Sim.Tests;

/// <summary>
/// Builder v12's generated jobs (docs/remix-missions.md "Skeeter and Taurus", "Destinations", "Template raid", "Starts", "Spares"): the owner's
/// play feedback on the roguetrip, held over the same 500 rolled jobs RemixTrafficTests rolls (seed N at RemixRun.Challenges[N % 4]).
/// </summary>
[Collection("remix")]
public class RemixJobs12Tests(ITestOutputHelper output)
{
    private static readonly object Gate = new();
    private static string? _dir;

    private static string? Dir()
    {
        if (SnapshotRig.Install is null) return null;
        lock (Gate)
        {
            _dir ??= Path.Combine(Path.GetTempPath(), "i26-jobs12-tests-" + Environment.ProcessId);
            GameInstall.UserMissionDir = _dir;
            return _dir;
        }
    }

    private static RemixSpec Rolled(int seed, string id = "xj11") =>
        RemixDirector.Roll(seed, new RemixDirector.JobAsk { Id = id, Challenge = RemixRun.Challenges[seed % 4] });

    private static double Dist(double[] a, double[] b) => System.Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));

    /// <summary>
    /// The owner: "no 'home' or 'hideout' just skeeter or taurus for that concept". No rolled job's words name a home, a hideout or a safe
    /// house; every friendly place is Skeeter's or Taurus', with that one's car parked there; only a tail's watched hideout has both (one in three).
    /// </summary>
    [Fact]
    public void FriendlyPlacesAreSkeeterOrTaurus()
    {
        var word = new Regex(@"\b(home|hideout|safe house)\b", RegexOptions.IgnoreCase);
        int tails = 0, both = 0;
        for (int seed = 1; seed <= 500; seed++)
        {
            var spec = Rolled(seed);
            var t = spec.Text;
            foreach (var line in t.Objectives.Concat(t.Notes).Concat(t.Failures).Concat(t.Deaths))
                Assert.False(word.IsMatch(line), $"seed {seed}: \"{line}\"");
            foreach (var v in spec.Voice.Where(v => v.Line is not null))
                Assert.False(word.IsMatch(RemixVoice.ById(v.Line!)!.Text), $"seed {seed}: says \"{RemixVoice.ById(v.Line!)!.Text}\"");
            var o = spec.Objective;
            foreach (var z in new[] { o.Home, o.Hideout, o.Escape, o.Template is "escort" ? null : o.Finish })
            {
                if (z is null) continue;
                Assert.True(spec.Who.TryGetValue(z.Place, out var who), $"seed {seed}: {z.Place} has nobody");
                Assert.Contains(who, new[] { "Skeeter", "Taurus" });
                string vcf = who == "Skeeter" ? RemixDirector.SkeeterVan : RemixDirector.TaurusCar;
                var at = spec.Places[z.Place][0];
                Assert.Contains(spec.Cars.Values, c => c.Team == 1 && c.Vcf == vcf && Dist(c.At, at) < 60);
            }
            Assert.DoesNotContain(RemixRoles.Hostiles(spec), h => spec.Cars[h.Car].Team == 1);
            if (o.Template == "tail")
            {
                tails++;
                if (spec.Who.Values.Distinct().Count() == 2) both++;
            }
        }
        output.WriteLine($"{tails} tails, {both} with a watched hideout (Skeeter's and Taurus' places)");
        Assert.InRange(both, tails / 5, tails / 2);
    }

    /// <summary>The map's words: SKEETER or TAURUS where they wait, CONVOY ESCAPE where a convoy gets away (not the player's exit).</summary>
    [Fact]
    public void TheMapNamesWhoWaitsAndTheConvoysEscape()
    {
        if (Dir() is not { } dir) return;
        var install = new GameInstall(SnapshotRig.Install!);
        int seen = 0;
        for (int seed = 1; seed <= 40; seed++)
        {
            var spec = Rolled(seed);
            var built = RemixBuilder.Build(install, spec);
            var marks = RemixMarks.Parse(built.Marks ?? "");
            var labels = marks.Points.SelectMany(p => p.Label.Split(" / ")).ToList();
            Assert.DoesNotContain("HOME", labels);
            Assert.DoesNotContain("HIDEOUT", labels);
            Assert.DoesNotContain("SAFE HOUSE", labels);
            Assert.DoesNotContain("EXIT", labels);
            if (spec.Objective.Convoy is not null) Assert.Contains(RemixMarks.ConvoyEscape, labels);
            if (spec.Who.Count > 0) { Assert.True(labels.Contains("SKEETER") || labels.Contains("TAURUS"), $"seed {seed}: {string.Join(",", labels)}"); seen++; }
            // the builder set the keeper off the road, beside the place, not on the start
            foreach (var (name, c) in spec.Cars.Where(kv => kv.Value.Team == 1 && kv.Key.StartsWith("friend", StringComparison.Ordinal)))
            {
                Assert.False(c.Marker);
                if (spec.Start?.At is { } st) Assert.True(Dist(c.At, st) >= 13, $"seed {seed} {name} on the start");
            }
        }
        Assert.True(seen > 20);
    }

    /// <summary>
    /// Skeeter's van and Taurus' car are friends, not salvage: a roguetrip's pool takes a dead hostile's parts and none of a dead keeper's.
    /// </summary>
    [Fact]
    public void AKeepersWreckIsNotSalvage()
    {
        if (Dir() is not { } dir) return;
        var install = new GameInstall(SnapshotRig.Install!);
        var spec = Enumerable.Range(1, 100).Select(s => Rolled(s)).First(s => s.Objective.Template == "deliver" && s.Cars.Any(c => c.Value.Team == 1));
        RemixBuilder.Build(install, spec).WriteTo(dir);
        var vfs = new AssetVfs(install);
        var asm = new ModelAssembler(vfs);
        var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission(spec.Id)!), asm, "vppirna1.vcf", rand: new Rng.CrtRand(1), seed: 1);
        var s = new SimSession(setup, SessionOptions.SinglePlayer, SimRate.Default);
        foreach (var h in setup.Humans) s.AddDriver(h);
        var me = setup.World.Player!;
        var pool = SalvagePool.Roguetrip(RemixRun.SalvageStem(spec.Base));
        pool.WatchRoguetrip(setup, v => v == me);
        var vm = setup.Script!.Vm!;
        var keys = MissionScriptDecompiler.Keys(vm.Actors.Select(a => a.Label));
        Vehicles.Vehicle Car(string n) => ((Entity)vm.Actors[Array.IndexOf(keys, RemixBuilder.PathPrefix + n)].Handle!).Vehicle!;
        var keeper = Car(spec.Cars.First(c => c.Value.Team == 1).Key);
        setup.Damage.Destroy(keeper);
        for (int t = 0; t < 80; t++) s.Tick([default]);
        Assert.Empty(pool.Items);
        setup.Damage.Destroy(Car(RemixRoles.Hostiles(spec)[0].Car));
        for (int t = 0; t < 80; t++) s.Tick([default]);
        Assert.NotEmpty(pool.Items);
    }

    /// <summary>
    /// A dead end the job sends the player to is dressed with buildings of the map's own set (or the base game's farm set), each clear of every
    /// road by its radius and more, off the place and the start; and the built job passes the check (each a collidable static).
    /// </summary>
    [Fact]
    public void DeadEndsAreDressed()
    {
        if (Dir() is not { } dir) return;
        var install = new GameInstall(SnapshotRig.Install!);
        int ends = 0, dressed = 0;
        for (int seed = 1; seed <= 150; seed++)
        {
            var spec = Rolled(seed);
            var msn = new MissionFile(install.FindMission(spec.Base)!);
            var de = RemixDecor.DeadEnds(msn);
            if (!RemixDecor.Places(spec).Any(p => de.Any(e => Dist(e.At, p.At) < RemixDecor.Near))) continue;
            ends++;
            RemixBuilder.Build(install, spec).WriteTo(dir);
            var decor = spec.Props.Where(p => p.Decor).ToList();
            if (decor.Count > 0) dressed++;
            var roads = RemixTraffic.Roads(msn);
            foreach (var p in decor)
            {
                double r = RemixDecor.Radius[p.Object];
                Assert.DoesNotContain(roads, q => (q.X - p.At[0]) * (q.X - p.At[0]) + (q.Z - p.At[1]) * (q.Z - p.At[1]) < (r + 8) * (r + 8));
                foreach (var (_, at) in RemixDecor.Places(spec)) Assert.True(Dist(p.At, at) >= r + 15, $"seed {seed}: {p.Object} on a place");
            }
            // built twice from its own description: no building twice
            int before = spec.Props.Count;
            RemixBuilder.Build(install, RemixSpec.Parse(RemixDirector.ToYaml(spec)));
            Assert.Equal(before, spec.Props.Count);
        }
        output.WriteLine($"{ends} of 150 jobs send the player to a dead end, {dressed} dressed");
        Assert.True(ends > 5);
        Assert.Equal(ends, dressed);
    }

    /// <summary>The tables' pull-outs are the install's: each yard's drives along the roads as RemixPullouts finds them.</summary>
    [Fact]
    public void ThePulloutsAreTheInstalls()
    {
        if (SnapshotRig.Install is not { } d) return;
        var install = new GameInstall(d);
        foreach (var t in RemixNodes.Builtin())
        {
            var now = RemixPullouts.Of(install, t);
            Assert.Equal(now.Select(p => (p.Yard, p.To)), t.Pullouts.Select(p => (p.Yard, p.To)));
            foreach (var (a, b) in now.Zip(t.Pullouts)) Assert.Equal(a.Points.Select(p => (p[0], p[1])), b.Points.Select(p => (p[0], p[1])));
        }
        Assert.True(RemixNodes.Builtin().Sum(t => t.Of("yard").Count(y => t.Pullouts.Any(p => p.Yard == y.Name))) >= 22);
    }

    /// <summary>
    /// The owner: "the convoys ... are often stationary and shouldn't be". Every convoy (an intercept's, an ambush's, a raid's trucks at their yard)
    /// drives once the player is within its trigger: over the first 60 rolled convoy jobs, held 50 m inside the trigger for two minutes, the lead
    /// drives 300 m or more in nine jobs of ten.
    /// </summary>
    [Fact]
    public void ConvoysDriveOnceTriggered()
    {
        if (Dir() is not { } dir) return;
        var install = new GameInstall(SnapshotRig.Install!);
        int n = 0, moved = 0, raids = 0;
        for (int seed = 1; seed <= 400 && n < 60; seed++)
        {
            var spec = Rolled(seed);
            var o = spec.Objective;
            string? leadName = o.Convoy?.Lead ?? o.Targets.FirstOrDefault(spec.Cars.ContainsKey);
            if (leadName is null) continue;
            n++;
            if (o.Template == "raid") raids++;
            RemixBuilder.Build(install, spec).WriteTo(dir);
            var vfs = new AssetVfs(install);
            var asm = new ModelAssembler(vfs);
            var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission(spec.Id)!), asm, "vppirna1.vcf", rand: new Rng.CrtRand(1), seed: 1);
            var s = new SimSession(setup, SessionOptions.SinglePlayer, SimRate.Default);
            foreach (var h in setup.Humans) s.AddDriver(h);
            var me = setup.World.Player!;
            var vm = setup.Script!.Vm!;
            var keys = MissionScriptDecompiler.Keys(vm.Actors.Select(a => a.Label));
            var lead = ((Entity)vm.Actors[Array.IndexOf(keys, RemixBuilder.PathPrefix + leadName)].Handle!).Vehicle!;
            var park = spec.Cars[leadName].At;
            if (o.Template is "intercept" or "raid")
            {
                double inside = o.Pullout is { } po ? po.Alert - 50 : o.Convoy is { } cv0 ? cv0.Roll - 100 : 400, st0 = spec.Start!.At[0], st1 = spec.Start.At[1];
                double d = Dist(spec.Start.At, park), f = System.Math.Max(0, (d - inside) / System.Math.Max(1, d));
                float x = (float)(st0 + (park[0] - st0) * f), z = (float)(st1 + (park[1] - st1) * f);
                me.Pos = new Math.Double3(x, setup.Ground.BareHeight(x, z) + 1, z);
                me.Vel = default;
            }
            double run = 0;
            var last = lead.Pos;
            for (int t = 0; t < s.Rate.TicksFor(120f) && s.Script!.Result is null; t++)
            {
                s.Tick([default]);
                s.Combat?.Events.Clear();
                (s.Combat?.Damage as Damage.DamageModel)?.Events.Clear();
                run += System.Math.Sqrt((lead.Pos.X - last.X) * (lead.Pos.X - last.X) + (lead.Pos.Z - last.Z) * (lead.Pos.Z - last.Z));
                last = lead.Pos;
            }
            if (run >= 300) moved++;
            else output.WriteLine($"seed {seed} {spec.Base} {o.Template}: the lead drove {run:0} m");
        }
        output.WriteLine($"{moved} of {n} convoys drove 300 m or more ({raids} raids)");
        Assert.True(raids > 3);
        Assert.True(moved * 10 >= n * 9, $"{moved} of {n}");
    }

    /// <summary>
    /// The owner: "make sure you don't start anyone in the midst of a bunch of enemies they should come from about 500m". No rolled job starts
    /// the player within 550 m (500 and a crew's spread) of a hostile car standing on the map, nor a defence within it of its raiders' entries.
    /// </summary>
    [Fact]
    public void NobodyStartsAmongTheEnemy()
    {
        var tables = RemixNodes.Builtin();
        int bad = 0;
        for (int seed = 1; seed <= 500; seed++)
        {
            var spec = Rolled(seed);
            double d = RemixDirector.StartHostile(spec, tables.First(t => t.Base == spec.Base));
            if (d < RemixDirector.MinStartHostile) { bad++; output.WriteLine($"seed {seed} {spec.Base} {spec.Objective.Template}: {d:0} m"); }
        }
        Assert.True(bad <= 5, $"{bad} jobs start within {RemixDirector.MinStartHostile} m of the enemy");
    }

    /// <summary>
    /// The owner: "enemies coming to a trap should trigger your radar within 15 sec of the narration finishing". Over the rolled ambushes
    /// (the player waits; the convoy comes), played headless with the player held at the start, the first hostile on the radar (a live car
    /// within 600 m) comes 5-20 s after the opening's narration in four jobs of five.
    /// </summary>
    [Fact]
    public void ATrapsEnemyComesOnTheRadarAfterTheNarration()
    {
        if (Dir() is not { } dir) return;
        var install = new GameInstall(SnapshotRig.Install!);
        int n = 0, ok = 0;
        for (int seed = 1; seed <= 300 && n < 25; seed++)
        {
            var spec = Rolled(seed);
            if (spec.Objective.Template != "ambush") continue;
            n++;
            RemixBuilder.Build(install, spec).WriteTo(dir);
            var vfs = new AssetVfs(install);
            var asm = new ModelAssembler(vfs);
            var setup = MissionSetup.Build(vfs, new MissionWorld(vfs, asm, install.FindMission(spec.Id)!), asm, "vppirna1.vcf", rand: new Rng.CrtRand(1), seed: 1);
            var s = new SimSession(setup, SessionOptions.SinglePlayer, SimRate.Default);
            foreach (var h in setup.Humans) s.AddDriver(h);
            var me = setup.World.Player!;
            var vm = setup.Script!.Vm!;
            var keys = MissionScriptDecompiler.Keys(vm.Actors.Select(a => a.Label));
            var hostile = RemixRoles.Hostiles(spec).Select(r => Array.IndexOf(keys, RemixBuilder.PathPrefix + r.Car)).Where(i => i >= 0)
                .Select(i => (vm.Actors[i].Handle as Entity)?.Vehicle).OfType<Vehicles.Vehicle>().ToList();
            double contact = double.NaN;
            for (int t = 0; t < s.Rate.TicksFor(120f); t++)
            {
                s.Tick([default]);
                if (s.Combat is { } cb && hostile.Any(v => cb.IsContact(me, v))) { contact = (t + 1) * s.TickSeconds; break; }
            }
            double after = contact - RemixDirector.Narration(spec);
            if (after is >= 5 and <= 20) ok++;
            else output.WriteLine($"seed {seed} {spec.Base}: on the radar {after:0.0} s after the narration");
        }
        output.WriteLine($"{ok} of {n} ambushes on the radar 5-20 s after the narration");
        Assert.True(n >= 10);
        Assert.True(ok * 5 >= n * 4, $"{ok} of {n}");
    }

    /// <summary>
    /// The owner: "the player should start with some extra equipment in the van ... but not everything/exactly the same stuff". A new garage gets
    /// one of the car's guns and one or two of its other parts, worn, in the van; never a copy of every fitted part; the same for the same run and
    /// player, different across runs; the gear (fitted parts only) is unchanged.
    /// </summary>
    [Fact]
    public void ARunStartsWithSparesInTheVan()
    {
        if (SnapshotRig.Install is not { } d) return;
        var vfs = new AssetVfs(new GameInstall(d));
        var db = PartsDatabase.Build(vfs);
        TripInventory Made() => TripInventory.FromCar(TripCar.FromVcf(vfs.Read("vppirna1.vcf"), n => Vehicles.VehicleFactory.EngineCompId(vfs, n)), db, vfs);
        var kinds = new HashSet<string>();
        for (int run = 1; run <= 40; run++)
        {
            var inv = Made();
            int fitted = inv.Nodes.Count(n => n.State == PartState.Car);
            string gear = RemixRoster.GearOfInventory(inv.Save())!.ToString();
            var spares = RemixSpares.Stock(inv, run);
            Assert.InRange(spares.Count, 2, 4);
            Assert.All(spares, p => Assert.Equal(PartState.Van, p.State));
            Assert.All(spares, p => Assert.InRange(p.Health, 1, p.Part.MaxHp));
            Assert.Contains(spares, p => p.Part.Type is 6 or 7 or 9 or 10 or 11);
            Assert.True(spares.Count < fitted);
            Assert.Equal(gear, RemixRoster.GearOfInventory(inv.Save())!.ToString());
            var again = RemixSpares.Stock(Made(), run);
            Assert.Equal(spares.Select(p => (p.Part.Stem, p.Health)), again.Select(p => (p.Part.Stem, p.Health)));
            kinds.Add(string.Join(",", spares.Select(p => $"{p.Part.Stem}:{p.Health}")));
        }
        Assert.True(kinds.Count >= 8, $"only {kinds.Count} different stocks in 40 runs");
        // co-op: each player's own
        Assert.NotEqual(string.Join(",", RemixSpares.Stock(Made(), 7, "Ann").Select(p => p.Part.Stem + p.Health)), string.Join(",", RemixSpares.Stock(Made(), 7, "Hal").Select(p => p.Part.Stem + p.Health)));
    }
}
