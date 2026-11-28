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

    /// <summary>
    /// What the 3D view's environment shows (sRGB, 0..1) for an unlit colour written linear <paramref name="lin"/> into it, in the modern
    /// look in units of the prelit gain (written lin times i76_prelit_gain), as the cockpit's art is: <see cref="Prelit"/> past 1 too (the
    /// card's tonemap holds Headroom before its table clips, Filmic clips at 1); the 1997 card look its colour correction (the card curve)
    /// over the frame's sRGB value; the software renderer nothing (its palette and curve are the grade's pass over the whole screen after).
    /// </summary>
    public static double Shown(double lin, Display display, int level, double filmicBrightness = 1) => Shown(lin, display, level, filmicBrightness, null);

    private static double Shown(double lin, Display display, int level, double filmicBrightness, byte[]? card)
    {
        lin = Math.Max(lin, 0);
        switch (display)
        {
            case Display.ModernFilmic:
                return Math.Clamp(LightingCalibration.ToSrgb(LightingCalibration.Filmic(lin)) * filmicBrightness, 0, 1);
            case Display.ModernCard:
                double k = 1 / MonitorBrightness.PaletteGamma(level);
                return LightingCalibration.Card(Math.Pow(Math.Clamp(LightingCalibration.ToSrgb(LightingCalibration.Shoulder(Math.Min(lin, LightingCalibration.Headroom))), 0, 1), k));
            case Display.Card1997:
                var c = card ?? MonitorBrightness.CardCurve(level);
                double u = Math.Clamp(LightingCalibration.ToSrgb(Math.Min(lin, 1)), 0, 1) * 255;
                int i = Math.Min((int)u, 254);
                return (c[i] + (c[i + 1] - c[i]) * (u - i)) / 255.0;
            default:
                return LightingCalibration.ToSrgb(Math.Min(lin, 1));
        }
    }

    /// <summary>The most a colour written into the view can be (in <see cref="Shown"/>'s units): past it the display shows no more.</summary>
    public static double MaxWritten(Display display) => display == Display.ModernCard ? LightingCalibration.Headroom : 1;

    /// <summary>
    /// The rear and door mirrors' glass (cockpit_mirror.gdshader): their picture is a render of the scene through a copy of the view's
    /// environment, so it is already through the display; the glass is drawn in the view, which would take it through the display a
    /// second time (the picture darker and duller in the modern look, brighter in the 1997 look's card). This undoes that: for the
    /// render's sRGB value m = i / (n - 1), the colour to write (as <see cref="Shown"/> takes it) that the view shows as m: the least one
    /// shown at m or more, so a flat stretch of the curve takes its foot. The original drew the mirror into the same frame, through one ramp.
    /// </summary>
    public static float[] Undo(Display display, int level, double filmicBrightness = 1, int n = 1024)
    {
        var t = new float[n];
        double max = MaxWritten(display);
        var card = display == Display.Card1997 ? MonitorBrightness.CardCurve(level) : null;
        for (int i = 0; i < n; i++)
        {
            double want = i / (double)(n - 1), lo = 0, hi = max;
            if (Shown(hi, display, level, filmicBrightness, card) < want) { t[i] = (float)hi; continue; }
            for (int it = 0; it < 48; it++)
            {
                double mid = 0.5 * (lo + hi);
                if (Shown(mid, display, level, filmicBrightness, card) >= want) hi = mid; else lo = mid;
            }
            t[i] = (float)hi;
        }
        return t;
    }
}
