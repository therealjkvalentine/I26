using Godot;
using I76.Formats.Imaging;
using I76.Formats.Tests;
using I76.Game.Ui;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// The HUD's colours (HudTone, HudToneMaterial) and the drawn gunsight ring's (ReticleArt.TintFrom). The original draws its overlays into
/// the frame the 3D view is in, so they reach the screen through the same display as the cockpit's art on the dash: measured in the port
/// (T01-style day, 1600x900), the damage panel's olive on the 3D dash is (90, 96, 51) in both looks and (66, 72, 32) as the 2D panel of the
/// chase view, its palette colour, which the Glide ramp takes to (90, 96, 51); the drawn ring's grey median 102 against the sprite's 125.
/// </summary>
public class HudToneTests
{
    [Fact]
    public void TheModernCardCurveShowsTheHudAsTheDashArt()
    {
        // through the card's curve at the shipped brightness the prelit art below the shoulder is the Glide ramp: the 1997 look's frame
        var t = HudTone.Table(HudTone.Display.ModernCard, MonitorBrightness.Default);
        var glide = MonitorBrightness.GlideRamp();
        for (int i = 0; i < 230; i++) Assert.InRange(t[i] - glide[i], -1, 1);
        // the panel's olive: (66, 72, 32) shown as the 3D dash showed it, (90, 96, 51), within the 3D view's lookup's rounding
        Assert.Equal((90, 96), ((int)t[66], (int)t[72]));
        Assert.InRange(t[32], 51, 52);
        // the shoulder rolls the top off as the 3D view's does: still rising, the dash's white a shade under full (Shoulder(1) = 0.95)
        for (int i = 1; i < 256; i++) Assert.True(t[i] >= t[i - 1]);
        Assert.Equal(251, t[255]);
    }

    [Fact]
    public void TheTableFollowsTheLookAndMonitorBrightness()
    {
        Assert.Equal(MonitorBrightness.CardCurve(3), HudTone.Table(HudTone.Display.Card1997, 3));
        Assert.Equal(MonitorBrightness.CardCurve(7), HudTone.Table(HudTone.Display.Card1997, 7));
        // the software renderer shows the palette through the level's curve, no card ramp: at the shipped level the colours as they are
        var sw = HudTone.Table(HudTone.Display.Software1997, 3);
        for (int i = 0; i < 256; i++) Assert.Equal(i, sw[i]);
        // brighter levels lift the modern card's table, as they lift the 3D view's colour correction
        var lo = HudTone.Table(HudTone.Display.ModernCard, 3);
        var hi = HudTone.Table(HudTone.Display.ModernCard, 6);
        Assert.True(hi[100] > lo[100] + 10, $"{hi[100]} over {lo[100]}");
        // Filmic: its curve, then the brightness adjustment
        var f = HudTone.Table(HudTone.Display.ModernFilmic, 3, 1);
        var f2 = HudTone.Table(HudTone.Display.ModernFilmic, 3, 1.21);
        Assert.Equal((int)Math.Round(LightingCalibration.ToSrgb(LightingCalibration.Filmic(LightingCalibration.ToLinear(128 / 255.0))) * 255), f[128]);
        Assert.True(f2[128] > f[128]);
    }

    /// <summary>A palette whose entry i is grey i, but for <paramref name="change"/>.</summary>
    private static Palette Greys(Func<int, (byte, byte, byte)>? change = null)
    {
        var d = new byte[Palette.Size];
        for (int i = 0; i < 256; i++) { var (r, g, b) = change?.Invoke(i) ?? ((byte)i, (byte)i, (byte)i); d[i * 3] = r; d[i * 3 + 1] = g; d[i * 3 + 2] = b; }
        return new Palette(d);
    }

    [Fact]
    public void TheRingTakesTheMissionsPaletteColours()
    {
        // a sprite of three greys and the key
        var sprite = new IndexedTexture(2, 2, [50, 100, 200, 255], null);
        var reference = Greys();
        // the same palette: grey as before
        var same = ReticleArt.TintFrom([sprite], reference, reference)!;
        for (int g = 0; g < 256; g += 17) Assert.Equal(g / 255f, same[g].R, 0.002f);
        // a night palette: the greys darker and bluer (T06's: 84 -> (76, 76, 92))
        var night = ReticleArt.TintFrom([sprite], reference, Greys(i => ((byte)(i * 0.9), (byte)(i * 0.9), (byte)Math.Min(255, i * 1.1))))!;
        Assert.Equal(90 / 255f, night[100].R, 0.003f);
        Assert.Equal(110 / 255f, night[100].B, 0.003f);
        Assert.Equal((45 + 90) / 2 / 255f, night[75].G, 0.004f);       // between two of the sprite's greys
        var c = ReticleArt.Tinted(night, 100 / 255f, 0.5f);
        Assert.True(c.B > c.R + 0.05f && c.A == 0.5f);
        // the drawn ring's vertices take it
        Vector2? Map(Vector2 u) => new Vector2(400, 300) + u * 100f;
        var grey = ReticleArt.Build(ReticleArt.Coarse, Map)!.Value.Colour.Where(k => k.A > 0).ToArray();
        Assert.All(grey, k => Assert.Equal(k.R, k.B));
        var blue = ReticleArt.Build(ReticleArt.Coarse, Map, night)!.Value.Colour.Where(k => k.A > 0 && k.R > 0.1f).ToArray();
        Assert.All(blue, k => Assert.True(k.B > k.R));
        // no grey in the sprite (an .m16 with its own palette): none
        Assert.Null(ReticleArt.TintFrom([new IndexedTexture(1, 1, [7], [0])], reference, reference));
    }

    [InstallFact]
    public void TheNightPaletteTintsTheRingAsItTintsTheSprite()
    {
        var res = new I76.Formats.Assembly.TextureResolver(TestInstall.Vfs);
        var sprites = new[] { "zretc_1.map", "zretc_6.map" }.Select(n => res.Load(n)!).ToArray();
        var p01 = new Palette(TestInstall.Vfs.TryRead("p01.act")!);
        var day = ReticleArt.TintFrom(sprites, p01, new Palette(TestInstall.Vfs.TryRead("t01.act")!))!;
        var night = ReticleArt.TintFrom(sprites, p01, new Palette(TestInstall.Vfs.TryRead("t06.act")!))!;
        // the sprite's most common grey, 84 under p01: the same under T01's palette, (76, 76, 92) under T06's
        Assert.Equal((84, 84, 84), ((int)Math.Round(day[84].R * 255), (int)Math.Round(day[84].G * 255), (int)Math.Round(day[84].B * 255)));
        Assert.Equal((76, 76, 92), ((int)Math.Round(night[84].R * 255), (int)Math.Round(night[84].G * 255), (int)Math.Round(night[84].B * 255)));
    }
}
