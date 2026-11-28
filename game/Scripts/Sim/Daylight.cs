namespace I76.Game.Sim;

/// <summary>
/// The mission's daylight for the modern look's own lights: the preset's sun intensity under the sun (1 by day, 0.625 at
/// dusk), 0 under the moon. Set with the mission's light (Main); what scales a light from its night strength to its day one.
/// </summary>
public static class Daylight
{
    /// <summary>The daylight a preset gives: its intensity under the sun, 0 under the moon.</summary>
    public static float Of(bool isDay, float intensity) => isDay ? Math.Clamp(intensity, 0f, 1f) : 0f;

    /// <summary>A light's share of its night strength at <paramref name="daylight"/>: 1 at night, <paramref name="dayFloor"/> in full sun.</summary>
    public static float Scale(float daylight, float dayFloor) => 1f - (1f - dayFloor) * Math.Clamp(daylight, 0f, 1f);

    /// <summary>
    /// A preset's light on flat ground: its sun's (or moon's) intensity times the light's height over the horizon (the direction's up
    /// component, 0 under it), the light the original's ramp gives the flat ground before its fade. Noon 0.985, 18:00 0.342, the 21:00
    /// dusk 0.259, the 06:00 dawn 0.162, the night presets 0.081 and 0.011.
    /// </summary>
    public static float GroundOf(float intensity, float height) => Math.Clamp(intensity, 0f, 1f) * Math.Clamp(height, 0f, 1f);

    /// <summary>The current mission's daylight, as last set.</summary>
    public static float Current { get; set; }

    /// <summary>The current mission's light on flat ground (<see cref="GroundOf"/>), as last set: how dark the scene is for the lamps' thrown light (ThrownLight.Lamp).</summary>
    public static float Ground { get; set; }
}
