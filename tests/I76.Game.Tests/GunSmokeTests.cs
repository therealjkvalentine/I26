using I76.Game.Shell;
using I76.Game.Sim;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// [port] gun_smoke (GunSmoke, Graphic Detail's Gun Smoke): the modern look's smoke from firing guns. Heavy (the most) by default; one puff
/// for every round fired, from the shot event that plays its sound; whiter and thinner than damage smoke, living as long as Smoke Linger
/// says (fading out with its life within 24 s, hanging on as a slowly spreading haze past it); nothing for weapons that are not guns.
/// Without the engine; the sources are checked to use the rules.
/// </summary>
[Collection("OriginalBehavior")]   // SmokeLinger.Seconds is a static the settings tests set too
public class GunSmokeTests
{
    private static string Src(params string[] p)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine([dir, "game", "Scripts", .. p]))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!, "game", "Scripts", .. p]));
    }

    [Fact]
    public void HeavyIsTheDefaultTheRowShowsItAndTheKeyRoundTrips()
    {
        Assert.Equal(GunSmoke.Level.Heavy, GunSmoke.Default);
        var s = new ShellSettings();
        Assert.Equal(GunSmoke.Level.Heavy, s.GunSmoke);
        Assert.False(s.Write(null).HasSectionKey("port", "gun_smoke"));
        foreach (var lv in new[] { GunSmoke.Level.Off, GunSmoke.Level.Light })
        {
            var f = new ShellSettings { GunSmoke = lv }.Write(null);
            Assert.Equal(GunSmoke.Words[(int)lv], f.GetValue("port", "gun_smoke").ToString());
            Assert.Equal(lv, ShellSettings.Read(f).GunSmoke);
        }
        Assert.Null(GunSmoke.Parse("thick", null));
        // a row on the Effects page in both looks, not the Developer panel
        Assert.Equal(GraphicsPages.Effects, GraphicsPages.PageOf(GraphicsRow.GunSmoke));
        Assert.DoesNotContain(I76.Game.Ui.DevSettings.All, e => e.Key == "gun_smoke");
        Assert.Equal("Heavy" + ShellSettings.PortMark, GunSmokeRow.Names[GunSmokeRow.Index(s)]);
        GunSmokeRow.Step(s);
        Assert.Equal(GunSmoke.Level.Off, s.GunSmoke);
        var t = new ShellSettings();
        GraphicsPages.Copy(GraphicsRow.GunSmoke, s, t);
        Assert.Equal(GunSmoke.Level.Off, t.GunSmoke);
        GraphicsPages.Reset(t, GraphicsRow.GunSmoke);
        Assert.Equal(GunSmoke.Level.Heavy, t.GunSmoke);
        foreach (bool look1997 in new[] { false, true }) Assert.NotEmpty(GraphicsHelp.Text(GraphicsRow.GunSmoke, look1997));
    }

    [Fact]
    public void EachGunHasItsAmountAndNothingElseSmokes()
    {
        foreach (var lv in new[] { GunSmoke.Level.Light, GunSmoke.Level.Heavy })
        {
            var mg = GunSmoke.For(1, lv)!.Value; var cannon = GunSmoke.For(6, lv)!.Value; var hand = GunSmoke.For(0x12, lv)!.Value;
            // a cannon's puff larger and denser than a machine gun's wisp, the handgun's least
            Assert.True(cannon.Final > mg.Final && cannon.Dens > mg.Dens && hand.Final <= mg.Final);
            // thinner than a damage puff (white band 0.3 x 1.4 at its thinnest); its life at 100 % short, Smoke Linger stretching it
            foreach (var p in new[] { mg, cannon, hand })
            {
                Assert.InRange(p.Life, 1f, 2.5f);
                Assert.True(p.Dens < 0.5f && p.Start < p.Final);
            }
            // rockets, mortars, missiles, droppers, flame: none (their trails are their smoke)
            foreach (uint k in new uint[] { 2, 3, 4, 5, 7, 8, 0x14, 0x16, 9, 10, 0 })
                Assert.Null(GunSmoke.For(k, lv));
        }
        Assert.Null(GunSmoke.For(1, GunSmoke.Level.Off));
        // heavy is more of it
        Assert.True(GunSmoke.For(1, GunSmoke.Level.Heavy)!.Value.Dens > GunSmoke.For(1, GunSmoke.Level.Light)!.Value.Dens);
    }

    /// <summary>One puff for every round: the shot event's rounds (a tick's batched machine-gun rounds are one event), none skipped by a rate limit.</summary>
    [Fact]
    public void OnePuffForEveryRoundFromTheShotEvent()
    {
        string cv = Src("Sim", "CombatView.cs");
        // from the ShotFired that plays the gun's sound, a puff for each of its rounds, spaced by the gun's interval
        int shot = cv.IndexOf("case ShotFired s:", StringComparison.Ordinal);
        Assert.True(shot > 0 && cv.IndexOf("GunSound(s);", shot, StringComparison.Ordinal) > shot);
        Assert.True(cv.IndexOf("GunPuff(s, gq, nr);", shot, StringComparison.Ordinal) > shot);
        Assert.Contains("int nr = gp is not null || SmokeStats ? RoundsOf(s) : 1;", cv);
        Assert.Contains("for (int k = 0; k < rounds; k++)", cv);
        Assert.Contains("return Math.Max(1, pick.Count);", cv);
        // no rate limit on the puffs any more, and no shot's puff dropped for want of a slot
        Assert.DoesNotContain("_lastGunPuff", cv);
        string dmg = Src("Sim", "DamageSmoke.cs");
        Assert.Contains("ref var p = ref s._mp[s.Slot(SmokeHaze.On ? CapM : SmokeLinger.Pool(CapBase))];", dmg);
    }

    [Fact]
    public void APuffGrowsLivesAsLongAsSmokeLingerAndIsLeftBehind()
    {
        var mg = GunSmoke.For(1, GunSmoke.Level.Light)!.Value;
        float end = mg.Final / SmokeFade.Grow, prev = 0f;
        for (int i = 0; i <= 100; i++)
        {
            float lf = i / 100f, size = SmokeFade.Size(mg.Start, end, lf);
            Assert.True(size >= prev - 1e-5f);
            prev = size;
        }
        Assert.Equal(mg.Final, prev, 3);
        Assert.Equal(0f, mg.Dens * SmokeFade.Out(1f));
        // half the car's speed and a push down the barrel; the air takes the push off (most of it within half a second)
        var v = GunSmoke.Start(new System.Numerics.Vector3(0, 0, 30), new System.Numerics.Vector3(0, 0, 2));
        Assert.Equal(15f + GunSmoke.Push, v.Z, 3);
        Assert.True(MathF.Exp(-GunSmoke.Drag * 0.5f) < 0.3f);
        // its life is Smoke Linger's (the same factor as every smoke), and past 24 s the haze takes it on as every puff
        string dmg = Src("Sim", "DamageSmoke.cs");
        Assert.Contains("p.Span = g.Life * (0.85f + 0.3f * r1) * SmokeLinger.Factor;", dmg);
        Assert.Contains("p.Life = SmokeHaze.On ? p.Span * SmokeHaze.HandAt : p.Span;", dmg);
        Assert.Contains("return SmokeHaze.On ? (lf, size, p.Dens) : (lf, size, p.Dens * SmokeFade.Out(lf));", dmg);
        Assert.Contains("if (!hazeOn) { p.Live = false; continue; }", dmg);
        Assert.DoesNotContain("p.Brief) { p.Live = false", dmg);
    }

    /// <summary>
    /// In the haze a machine gun's wisp spreads slowly from its own size (its area at the rate that thins it away over the haze's time):
    /// still there, a few metres across, minutes on at the longest linger, and gone by its end.
    /// </summary>
    [Fact]
    public void AWispHangsOnForMinutesAtTheLongestLinger()
    {
        int was = SmokeLinger.Seconds;
        try
        {
            SmokeLinger.Seconds = 300;
            var mg = GunSmoke.For(1, GunSmoke.Level.Heavy)!.Value;
            float span = mg.Life * SmokeLinger.Factor, life = span * SmokeHaze.HandAt;
            float size = SmokeFade.Size(mg.Start, mg.Final / SmokeFade.Grow, life / span), mass = mg.Dens * size * size;
            float k = SmokeHaze.Growth(size, mg.Dens);
            float at120 = SmokeHaze.Grow(size, k, 120f);
            Assert.InRange(at120, 1.5f, 4f);
            Assert.False(SmokeHaze.Retired(SmokeHaze.Density(mass, at120)));
            Assert.True(SmokeHaze.Retired(SmokeHaze.Density(mass, SmokeHaze.Grow(size, k, SmokeHaze.HazeSeconds + 1f))));
            Assert.InRange(life + SmokeHaze.HazeSeconds, 290f, 305f);
            Assert.Contains("p.K = SmokeHaze.Growth(p.S, p.Dens); p.Mass = p.Mass0 = p.Dens * p.S * p.S;", Src("Sim", "DamageSmoke.cs"));
        }
        finally { SmokeLinger.Seconds = was; }
    }
}
