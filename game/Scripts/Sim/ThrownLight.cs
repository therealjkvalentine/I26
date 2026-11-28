namespace I76.Game.Sim;

/// <summary>
/// The thrown light ([port] thrown_light, the Developer panel), the modern look's: the light a car's lamps, a shot, a strike,
/// an explosion or a fire throws on the world round it. Not the lamps' own lit faces, glows and glares (LampStrength, LampHalo).
/// <para>
/// The original makes dynamic lights only in a night period (its time-of-day table's daylight flag: 22:00 to 03:59; dawn at 06:00 and
/// the 21:00 dusk are daylight periods): by day nothing from a car's lamps, its guns or an explosion lights anything. At night a car's
/// headlamps lay a flat 20 m pool on the road ahead and light objects (a spot of range 20); muzzle flashes, rounds and explosions light
/// objects (omni, 20 to 25 m), never the terrain or the roads, which do not read the light list; nothing red falls behind a braking car
/// (docs/deviations.md, the Headlights, Rear lamp light and Muzzle light rows).
/// </para>
/// <para>
/// Original (the default) follows that for the flashes, strikes, explosions and fires: by day (any daylight preset) a trace
/// (<see cref="DayTrace"/> of their night strength, set on the screen as the lamps' light is, LampStrength.GainFor, so every
/// Lighting choice shows it alike), and only on objects; at night they light the cars and the scenery at their full strength but not the
/// ground. The lamps (headlamps, brake and tail lamps) differ from the original, which throws nothing red: every one throws a share of
/// Bright's light by the scene's darkness (<see cref="Lamp"/>): none in daylight, faint at dawn and dusk, at night 0.4 of Bright. Bright is the modern
/// look's light as it was before the key: the headlamps a fifth by day, the rear lamps' red pool and wash, the muzzle flash's day trace
/// and every explosion's and fire's light at full strength by day and night on the ground too. The 1997 look draws none of it either way.
/// </para>
/// </summary>
public static class ThrownLight
{
    /// <summary>The setting: Bright (the look before the key) or Original (false, the default).</summary>
    public static bool Bright { get; set; }

    /// <summary>I76_THROWN_LIGHT=original|bright overrides the file for a run (a before | after).</summary>
    public static readonly bool? Hook = System.Environment.GetEnvironmentVariable("I76_THROWN_LIGHT") switch { "bright" => true, "original" => false, _ => null };

    /// <summary>The setting now: the hook, else the file's.</summary>
    public static bool BrightNow => Hook ?? Bright;

    /// <summary>What is left of a flash's, an explosion's or a fire's night strength by day under Original: a trace, on objects only.</summary>
    public const float DayTrace = 0.12f;

    /// <summary>Whether <paramref name="daylight"/> (Daylight: the preset's sun intensity under the sun, 0 under the moon) is a night period's.</summary>
    public static bool Night(float daylight) => daylight <= 0f;

    /// <summary>The default's lamps at night: this share of Bright's night strength (headlamp beams, the rear lamps' pool and wash alike).</summary>
    public const float NightShare = 0.4f;

    /// <summary>
    /// The scene's light on flat ground (Daylight.Ground: the preset's sun or moon intensity times its height) at and under which the
    /// default's lamps throw <see cref="NightShare"/> (both night presets: 0.081 and 0.011), and at and over which they throw nothing
    /// (every full-day preset: 0.342 at 18:00 to 0.985 at noon). Between, the share falls evenly: dawn (06:00, 0.162) 0.30, dusk (21:00, 0.259) 0.14.
    /// </summary>
    public const float NightGround = 0.1f, DayGround = 0.34f;

    /// <summary>How dark the scene is for the lamps, from its light on flat ground (<paramref name="ground"/>): 1 at night, 0 in daylight, linear between.</summary>
    public static float Darkness(float ground) => Math.Clamp((DayGround - ground) / (DayGround - NightGround), 0f, 1f);

    /// <summary>
    /// A lamp's thrown light (the headlamps' beams, the rear lamps' red pool and wash) as a share of Bright's night strength. The default:
    /// <see cref="NightShare"/> times the scene's darkness (<paramref name="ground"/>, Daylight.Ground), one rule for every lamp, so none in
    /// daylight, a little at dawn and dusk, at night less than Bright. Bright: turned down by the daylight to <paramref name="dayFloor"/>
    /// in full sun (Daylight.Scale; the rear lamps' floor is 0), as before.
    /// </summary>
    public static float Lamp(float daylight, float dayFloor, bool bright, float ground) =>
        bright ? Daylight.Scale(daylight, dayFloor) : NightShare * Darkness(ground);

    /// <summary>
    /// A flash's, a strike's, an explosion's or a fire's light as a share of its strength: Bright's 1 (as before); Original's 1 at night and by
    /// day <see cref="DayTrace"/>, set on the screen (<paramref name="exposure"/>: the calibration's, divided out as the lamps' is).
    /// </summary>
    public static float Effect(float daylight, float exposure, bool bright) =>
        bright || Night(daylight) ? 1f : DayTrace * LampStrength.GainFor(exposure, daylight);

    /// <summary>The muzzle flash's share by day (MuzzleReach): Bright's the trace it had (<paramref name="dayFloor"/> through the daylight), Original's <see cref="Effect"/>.</summary>
    public static float Muzzle(float daylight, float dayFloor, float exposure, bool bright) =>
        bright ? Daylight.Scale(daylight, dayFloor) : Effect(daylight, exposure, false);

    /// <summary>What an effect's light lights, from the layers it would light (<paramref name="mask"/>): Original's leaves out the ground (the terrain's layer: the ground, the roads on it and its plants).</summary>
    public static uint Mask(uint mask, bool bright) => bright ? mask : mask & ~I76.Game.World.TerrainNode.TerrainLayer;

    /// <summary>The share now (the mission's daylight and the calibration's exposure, the setting in force).</summary>
    public static float EffectNow => Effect(Daylight.Current, LampStrength.Exposure, BrightNow);

    /// <summary>The cull mask now for an effect's light that would light <paramref name="mask"/>.</summary>
    public static uint MaskNow(uint mask = 0xFFFFFu) => Mask(mask, BrightNow);

    /// <summary>An effect's light set to <paramref name="energy"/> (its strength as designed) under the rule now: its energy and what it lights.</summary>
    public static void Set(Godot.Light3D light, float energy, uint mask = 0xFFFFFu)
    {
        light.LightEnergy = energy * EffectNow;
        light.LightCullMask = MaskNow(mask);
    }
}
