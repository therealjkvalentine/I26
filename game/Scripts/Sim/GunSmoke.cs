namespace I76.Game.Sim;

/// <summary>
/// The modern look's smoke from firing guns ([port] gun_smoke, Graphic Detail's Gun Smoke): off (the look before the key: a faint particle
/// whiff at the muzzle, outside the cockpit only), light or heavy (the fork's default): puffs of light grey-white smoke at the muzzle of each
/// firing gun on a car, the player's, the computer's and the other players' alike, drawn through the smoke layer with the damage smoke
/// (DamageSmoke.GunPuff), so the sun and sky light them (Smoke Lighting), the mirrors show them, and they show from the cockpit too. One puff
/// for every round fired, from the same shot event as the shot's sound and flash (CombatView: a tick's batched machine-gun rounds, one
/// ShotFired, give a puff each, spaced by the gun's interval), so sustained fire draws a ribbon and a cannon a distinct puff a shot. Each
/// puff is whiter and thinner than damage smoke: it grows gently on SmokeFade's curve and lives as long as Smoke Linger says (SmokeLinger):
/// within 24 s it fades out with its life, past that it hangs on as haze, spreading slowly from its own size and merging with its
/// neighbours into fewer, larger ones. It leaves the muzzle with part of the car's velocity and a push along the barrel, then the air holds
/// it, so at speed it streams back past the car. The original draws no gun smoke (its guns
/// show the xmuzz flash sprite; only missiles leave smoke trails): a deliberate modern-look addition. Droppers, mines, flamers and the
/// launchers (their trails are their smoke) have none. The 1997 look never draws it. Rendering only: nothing here reaches the simulation.
/// </summary>
public static class GunSmoke
{
    public enum Level { Off, Light, Heavy }

    public static readonly string[] Words = ["off", "light", "heavy"];

    /// <summary>The fork's default: heavy, the most (the owner tunes down from the top; light was the first default).</summary>
    public const Level Default = Level.Heavy;

    public static Level Setting = Default;

    /// <summary>I76_GUN_SMOKE=off|light|heavy overrides the file for a run.</summary>
    public static readonly Level? Hook = Parse(System.Environment.GetEnvironmentVariable("I76_GUN_SMOKE"), null);

    public static Level Now => Hook ?? Setting;

    /// <summary>The file's word, <paramref name="fallback"/> when absent or unknown.</summary>
    public static Level? Parse(string? word, Level? fallback) => word?.Trim().ToLowerInvariant() switch
    {
        "off" => Level.Off, "light" => Level.Light, "heavy" => Level.Heavy, _ => fallback,
    };

    /// <summary>
    /// One round's puff: its size from <paramref name="Start"/> to <paramref name="Final"/> metres (on SmokeFade's easing curve), its density,
    /// its life in seconds at a smoke linger of 100 % (SmokeLinger.Factor stretches it).
    /// </summary>
    public readonly record struct Puff(float Start, float Final, float Dens, float Life);

    /// <summary>The puff for a weapon of ordnance <paramref name="kind"/> at <paramref name="level"/>, or null: none (off, or not a gun).</summary>
    public static Puff? For(uint kind, Level level)
    {
        if (level == Level.Off) return null;
        bool heavy = level == Level.Heavy;
        return kind switch
        {
            1 => heavy ? new Puff(0.25f, 2.0f, 0.20f, 2.0f) : new Puff(0.2f, 1.4f, 0.12f, 1.4f),      // machine guns: wisps
            6 => heavy ? new Puff(0.5f, 3.6f, 0.45f, 2.4f) : new Puff(0.4f, 2.6f, 0.30f, 1.8f),       // cannons
            0x12 => heavy ? new Puff(0.15f, 1.2f, 0.15f, 1.5f) : new Puff(0.15f, 0.9f, 0.10f, 1.2f),   // the driver's .45s
            _ => null,
        };
    }

    /// <summary>The share of the car's velocity a puff leaves the muzzle with, and its push along the barrel (m/s).</summary>
    public const float Carried = 0.5f, Push = 1.5f;

    /// <summary>How fast the air takes a puff's own speed off it (per second): it is left behind within about half a second.</summary>
    public const float Drag = 2.5f;

    /// <summary>A puff's starting velocity (game axes, m/s): part of the car's, a push along the barrel.</summary>
    public static System.Numerics.Vector3 Start(System.Numerics.Vector3 carVel, System.Numerics.Vector3 forward) =>
        carVel * Carried + (forward.LengthSquared() > 1e-6f ? System.Numerics.Vector3.Normalize(forward) : System.Numerics.Vector3.Zero) * Push;
}
