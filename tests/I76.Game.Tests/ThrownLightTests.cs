using I76.Formats.Mission;
using I76.Game.Shell;
using I76.Game.Sim;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// The thrown light ([port] thrown_light, ThrownLight): the default throws the flashes', explosions' and fires' light as the original does
/// (by day a trace on objects, alike under every Lighting choice; at night on objects, not the ground), and every lamp's (headlamps, brake,
/// tail) by the scene's darkness: none in daylight, faint at dawn and dusk, at night a share of Bright's. Bright is the light as before
/// the key. Without the engine.
/// </summary>
public class ThrownLightTests
{
    // the presets' daylight (Daylight.Of): full sun (M01, T10's 21:00), dawn (T16's 06:00, intensity 0.625), night
    private const float Day = 1f, Dawn = 0.625f, Night = 0f;
    // exposures as the game logged them by day: Sunlit at M01, T10 and T16; Lighting 1997 at M01; Off
    private static readonly float[] DayExposures = [0.297f, 0.102f, 0.324f, 0.601f, 1f];

    [Fact]
    public void OriginalIsTheDefaultAndBrightIsWrittenOnlyWhenChosen()
    {
        var s = new ShellSettings();
        Assert.False(s.ThrownLightBright);
        Assert.False(s.Write(null).HasSectionKey("port", "thrown_light"));
        var file = new ShellSettings { ThrownLightBright = true }.Write(null);
        Assert.Equal("bright", file.GetValue("port", "thrown_light").ToString());
        Assert.True(ShellSettings.Read(file).ThrownLightBright);
        // a file from the build before (thrown_light="bright" kept as it is; "original" or none: the default, written as none)
        Assert.True(ShellSettings.Read(ShellSettings.Read(file).Write(null)).ThrownLightBright);
        var old = new SettingsFile();
        old.SetValue("port", "thrown_light", "original");
        Assert.False(ShellSettings.Read(old).ThrownLightBright);
        Assert.False(ShellSettings.Read(old).Write(null).HasSectionKey("port", "thrown_light"));
        Assert.Equal("thrown_light", Assert.Single(I76.Game.Ui.DevSettings.All, e => e.Key == "thrown_light").Key);
        Assert.False(string.IsNullOrEmpty(I76.Game.Ui.DevTips.Of("thrown_light")));
    }

    // every preset's light on flat ground (Daylight.GroundOf: intensity times the light's height), by hour bin
    private static float GroundOf(LightPreset p) => Daylight.GroundOf(p.Intensity, p.Direction.Y);

    [Fact]
    public void ThePresetsGroundLight()
    {
        var p = I76.Formats.Mission.Lighting.Presets;
        Assert.Equal(0.081f, GroundOf(p[0]), 3);   // 22:00-00:59, moon
        Assert.Equal(0.011f, GroundOf(p[1]), 3);   // 01:00-03:59, moon
        Assert.Equal(0.162f, GroundOf(p[2]), 3);   // dawn (T16's 06:00)
        Assert.Equal(0.342f, GroundOf(p[6]), 3);   // late afternoon, the lowest full-day sun
        Assert.Equal(0.259f, GroundOf(p[7]), 3);   // dusk (T10's 21:00)
        Assert.Equal(0.985f, GroundOf(p[4]), 3);   // noon (M01)
    }

    [Fact]
    public void TheLampsThrowByTheScenesDarkness()
    {
        var p = I76.Formats.Mission.Lighting.Presets;
        foreach (float floor in new[] { LampStrength.HeadDayFloor, RearLampLight.DayFloor })
        {
            // daylight: nothing, at every full-day preset (06:00 dawn and the 21:00 dusk excepted)
            foreach (int i in new[] { 3, 4, 5, 6 }) Assert.Equal(0f, ThrownLight.Lamp(Day, floor, bright: false, GroundOf(p[i])));
            // night: the stated share of Bright's night energy, 0.3 (on the screen a third of Bright's added light: measured at T06)
            foreach (int i in new[] { 0, 1 }) Assert.Equal(0.3f, ThrownLight.Lamp(Night, floor, bright: false, GroundOf(p[i])));
            Assert.Equal(0.3f, ThrownLight.NightShare / ThrownLight.Lamp(Night, floor, bright: true, 0f));
            // dawn and dusk: faint, the dusk fainter than the dawn
            float dawn = ThrownLight.Lamp(Dawn, floor, bright: false, GroundOf(p[2])), dusk = ThrownLight.Lamp(Day, floor, bright: false, GroundOf(p[7]));
            Assert.Equal(0.22f, dawn, 2);
            Assert.Equal(0.10f, dusk, 2);
            Assert.True(dusk < dawn && dawn < ThrownLight.NightShare);
        }
        // one rule: darker never throws less
        for (float g = 0f; g < 1f; g += 0.01f) Assert.True(ThrownLight.Darkness(g) >= ThrownLight.Darkness(g + 0.01f));
        // Bright: as before the change (a fifth in full sun for the headlamps, the rear lamps' none, between by the daylight), whatever the darkness
        foreach (float d in new[] { Day, Dawn, Night })
        {
            Assert.Equal(Daylight.Scale(d, LampStrength.HeadDayFloor), ThrownLight.Lamp(d, LampStrength.HeadDayFloor, bright: true, 0.5f));
            Assert.Equal(Daylight.Scale(d, RearLampLight.DayFloor), ThrownLight.Lamp(d, RearLampLight.DayFloor, bright: true, 0.5f));
        }
    }

    [Fact]
    public void ByDayAFlashIsATraceAlikeUnderEveryLightingChoice()
    {
        // on the screen a light is its energy times the exposure: by day the same trace under every choice
        float want = ThrownLight.DayTrace * LampStrength.ReferenceExposure;
        foreach (float e in DayExposures)
            Assert.Equal(want, ThrownLight.Effect(Day, e, bright: false) * e, 4);
        Assert.True(want < 0.1f);   // barely visible: a tenth of its night strength on the screen, on objects only
        // at night every choice's exposure is 1: full strength
        Assert.Equal(1f, ThrownLight.Effect(Night, 1f, bright: false));
        // Bright: as before, the energy as designed
        foreach (float e in DayExposures) Assert.Equal(1f, ThrownLight.Effect(Day, e, bright: true));
        // the muzzle flash: Bright keeps its day floor through the daylight; Original as the other flashes
        Assert.Equal(Daylight.Scale(Dawn, MuzzleReach.DayFloor), ThrownLight.Muzzle(Dawn, MuzzleReach.DayFloor, 0.3f, bright: true));
        Assert.Equal(ThrownLight.Effect(Dawn, 0.3f, false), ThrownLight.Muzzle(Dawn, MuzzleReach.DayFloor, 0.3f, bright: false));
    }

    [Fact]
    public void OriginalsFlashesLightNoGround()
    {
        uint ground = I76.Game.World.TerrainNode.TerrainLayer, all = 0xFFFFFu;
        Assert.Equal(0u, ThrownLight.Mask(all, bright: false) & ground);
        Assert.Equal(all & ~ground, ThrownLight.Mask(all, bright: false));
        Assert.Equal(all, ThrownLight.Mask(all, bright: true));
    }

    [Fact]
    public void EveryEffectLightGoesThroughTheRule()
    {
        static string Src(params string[] p)
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !File.Exists(Path.Combine([dir, "game", "Scripts", .. p]))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine([dir!, "game", "Scripts", .. p]));
        }
        foreach (var f in new[] { "WreckFire.cs", "StaticFire.cs", "FireDrops.cs", "NapalmModern.cs", "ModernFx.cs", "CombatView.cs" })
            Assert.Contains("ThrownLight.", Src("Sim", f));
        Assert.Contains("ThrownLight.", Src("World", "BrushImpacts.cs"));
        string car = Src("Sim", "CarNode.cs");
        // the headlamps and the rear lamps alike, by the scene's darkness
        Assert.Contains("ThrownLight.Lamp(_lampDaylight, LampStrength.HeadDayFloor, bright, _lampGround)", car);
        Assert.Contains("ThrownLight.Lamp(_lampDaylight, RearLampLight.DayFloor, bright, _lampGround)", car);
        Assert.Contains("Daylight.GroundOf(light.Intensity, light.Direction.Y)", Src("Boot", "Main.cs"));
    }
}
