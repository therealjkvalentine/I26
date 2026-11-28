using System.Text.RegularExpressions;
using I76.Formats.Imaging;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// The mirrors' glass shows their render as the view shows the same scene (HudTone.Undo, cockpit_mirror.gdshader). The render is drawn
/// through a copy of the view's environment, so it is already through the display; the glass is drawn in the view and went through it a
/// second time. Measured before (M01 by day, 1720x720, the lighting Sunlit, the rear glass against the same ground seen ahead): sky
/// (173, 192, 198) shown as (126, 135, 139), ground (108, 69, 37) as (83, 57, 34); after, (176, 194, 201) and (108, 70, 37).
/// </summary>
public class MirrorToneTests
{
    private static readonly HudTone.Display[] Displays = [HudTone.Display.ModernCard, HudTone.Display.ModernFilmic, HudTone.Display.Card1997, HudTone.Display.Software1997];

    [Theory]
    [InlineData(3)]
    [InlineData(1)]
    [InlineData(7)]
    public void TheGlassShowsTheRenderAsItIs(int level)
    {
        foreach (var d in Displays)
        {
            double b = 1 + (level - 3) * 0.07;
            var undo = HudTone.Undo(d, level, b);
            double top = HudTone.Shown(HudTone.MaxWritten(d), d, level, b);
            for (int i = 0; i < undo.Length; i++)
            {
                double want = i / (double)(undo.Length - 1);
                double shown = HudTone.Shown(undo[i], d, level, b);
                // what the display can show at all comes back within a level of 8 bits; past its top, its top
                Assert.True(Math.Abs(shown - Math.Min(want, top)) < 1 / 255.0, $"{d} level {level}: {want:F4} shown {shown:F4}");
                if (i > 0) Assert.True(undo[i] >= undo[i - 1]);
            }
        }
    }

    [Fact]
    public void TheCurveIsTheViewsOwn()
    {
        // the colour written is shown as the cockpit's painted art (the HUD's table) is: the modern looks at the prelit gain, the 1997 card's curve
        foreach (var d in new[] { HudTone.Display.ModernCard, HudTone.Display.ModernFilmic })
            for (int i = 0; i < 256; i++)
                Assert.Equal(HudTone.Prelit(i / 255.0, d, 3), HudTone.Shown(LightingCalibration.ToLinear(i / 255.0), d, 3), 9);
        var card = MonitorBrightness.CardCurve(5);
        for (int i = 0; i < 256; i++) Assert.Equal(card[i] / 255.0, HudTone.Shown(LightingCalibration.ToLinear(i / 255.0), HudTone.Display.Card1997, 5), 6);
        // the software renderer's 3D view has no curve (its palette and Monitor Brightness are the grade's pass over the whole screen, the
        // glass included): the glass writes the render's colour unchanged
        var sw = HudTone.Undo(HudTone.Display.Software1997, 3);
        for (int i = 0; i < sw.Length; i++) Assert.Equal(LightingCalibration.ToLinear(i / (double)(sw.Length - 1)), sw[i], 4);
        // through the card's curve the scene's light above the dash's white (the sky, past the shoulder's knee) is held to the headroom
        Assert.InRange(HudTone.Undo(HudTone.Display.ModernCard, 3)[^1], 1.2f, (float)LightingCalibration.Headroom);
    }

    [Fact]
    public void EveryGlassPictureGoesThroughTheUndo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "game", "Shaders", "cockpit_mirror.gdshader"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!, "game", "Shaders", "cockpit_mirror.gdshader")).ReplaceLineEndings("\n");
        var body = src[src.IndexOf("void fragment()", StringComparison.Ordinal)..];
        // each read of the picture (view_at, the 1997 look's nearest view) is inside shown(...)
        var reads = Regex.Matches(body, @"view_at\(vuv\)|texture\(view_nearest, vuv\)");
        Assert.NotEmpty(reads);
        foreach (Match m in reads)
        {
            int open = body.LastIndexOf("shown(", m.Index, StringComparison.Ordinal);
            Assert.True(open >= 0 && !body[open..m.Index].Contains(';'), $"a glass picture not through shown(): {body.Substring(Math.Max(0, m.Index - 60), 100)}");
        }
        // the modern look writes it at the prelit gain, as the cockpit's art (the 1997 look's environment has no exposure)
        Assert.Contains("faithful ? 1.0 : i76_prelit_gain", src);
        // and the environment the render goes through is the view's: its tonemap, exposure and colour correction copied
        var cockpit = File.ReadAllText(Path.Combine(dir!, "game", "Scripts", "Sim", "Cockpit.cs"));
        foreach (var p in new[] { "TonemapMode", "TonemapExposure", "AdjustmentEnabled", "AdjustmentBrightness", "AdjustmentColorCorrection" })
            Assert.Contains($"me.{p} = we.{p};", cockpit);
    }
}
