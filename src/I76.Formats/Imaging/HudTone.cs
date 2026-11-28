namespace I76.Formats.Imaging;

/// <summary>
/// What the screen shows for a colour the HUD draws (the target box, the 2D panels, the drawn gunsight ring, the handset): the
/// same as for the cockpit's own art on the 3D dash, which is drawn as painted, unlit. The original draws its 2D overlays into the
/// same frame as the 3D view, so on the 3D card they reach the screen through the same Glide gamma ramp as the dash
/// (MonitorBrightness), and on the software renderer through the same palette. The port's HUD is Godot's 2D canvas over the
/// 3D view, which the environment's tonemap and colour correction do not reach; this table is that path for one sRGB channel
/// value, 0..255 in and out, for whichever display the view has.
/// </summary>
public static class HudTone
{
    /// <summary>The view's display: the modern look through the card's curve or Filmic, the 1997 look on the 3D card or the software renderer.</summary>
    public enum Display { ModernCard, ModernFilmic, Card1997, Software1997 }

    /// <summary>
    /// The table for <paramref name="display"/> at Monitor Brightness <paramref name="level"/>; <paramref name="filmicBrightness"/> is the
    /// modern look's brightness adjustment under Filmic (1 at the shipped level).
    /// </summary>
    public static byte[] Table(Display display, int level, double filmicBrightness = 1)
    {
        switch (display)
        {
            case Display.Card1997: return MonitorBrightness.CardCurve(level);
            case Display.Software1997: return MonitorBrightness.PaletteCurve(level);
        }
        var t = new byte[256];
        for (int i = 0; i < 256; i++) t[i] = (byte)Math.Clamp((int)Math.Round(Prelit(i / 255.0, display, level, filmicBrightness) * 255), 0, 255);
        return t;
    }

    /// <summary>
    /// The modern look's display of the cockpit's painted art (sRGB <paramref name="s"/>, 0..1): its linear colour times the prelit gain (the
    /// inverse of the exposure) is the scene light, which the tonemap takes back at the exposure. Through the card's curve that is
    /// LightingCalibration.CardToneTable's chain at that light (the shoulder, the level's palette curve, the Glide ramp); under Filmic, Filmic's
    /// curve, then the brightness adjustment.
    /// </summary>
    public static double Prelit(double s, Display display, int level, double filmicBrightness = 1)
    {
        double lin = LightingCalibration.ToLinear(Math.Clamp(s, 0, 1));
        if (display == Display.ModernFilmic)
            return Math.Clamp(LightingCalibration.ToSrgb(LightingCalibration.Filmic(lin)) * filmicBrightness, 0, 1);
        double k = 1 / MonitorBrightness.PaletteGamma(level);
        return LightingCalibration.Card(Math.Pow(Math.Clamp(LightingCalibration.ToSrgb(LightingCalibration.Shoulder(lin)), 0, 1), k));
    }
}
