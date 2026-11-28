namespace I76.Game.Sim;

/// <summary>
/// How long the modern look's smoke hangs in the air: one setting, in seconds ([port] smoke_hang, Graphic Detail's Smoke Linger), that
/// every kind of smoke takes its life from: the cars' damage smoke and the burning wrecks' (DamageSmoke, WreckFire), the rockets' and the
/// Ball O'Flame's trails (RocketSmoke), the explosions' smoke (ModernFx) and the guns' (GunSmoke). Up to <see cref="EndsWithLifeUpTo"/>
/// seconds each puff ends with its own life, stretched to the setting (a damage puff lives up to the setting; <see cref="Factor"/>: what
/// [port] smoke_linger's 100 to 600 % drew); past it every puff is drawn on the approved slow curve (400 %, <see cref="HazeFactor"/>)
/// and then hangs on as a spreading, thinning haze (SmokeHaze) until a lone puff is gone about the setting's seconds after it was made
/// (<see cref="HazeSeconds"/>). The default and the most, 300 s, is five minutes. The pools that hold the puffs are made for the longest
/// and thin their oldest, faintest puffs first when full. The 1997 look always draws the original's (20 ticks a puff, the contrails'
/// 23 sections). Not the Nitro chemical mortar's cloud, whose puffs mark where the round still harms. Purely visual: nothing goes back
/// into the simulation or onto the wire. It replaces [port] smoke_linger (percent), smoke_haze (Normal/Long) and smoke_fade (the haze's
/// seconds), read once to carry them over (<see cref="FromOld"/>). I76_SMOKE_HANG=N sets it for a run (a before | after).
/// </summary>
public static class SmokeLinger
{
    public const int Default = 300, Min = 4, Max = 300;
    /// <summary>The steps Graphic Detail offers (a value set by hand in the file shows as the nearest and is kept until the row is stepped).</summary>
    public static readonly int[] Steps = [4, 8, 16, 24, 60, 90, 120, 180, 240, 300];
    public static int Seconds = Default;
    public static readonly int? Hook = int.TryParse(System.Environment.GetEnvironmentVariable("I76_SMOKE_HANG"), out int h) ? h : null;

    /// <summary>The file's seconds, clamped; null when absent or not a number.</summary>
    public static int? Parse(string? s) => int.TryParse(s, out int v) ? Math.Clamp(v, Min, Max) : null;

    /// <summary>The setting now: the hook, else the file's.</summary>
    public static int Setting => Math.Clamp(Hook ?? Seconds, Min, Max);

    /// <summary>Up to this many seconds the puffs end with their own lives (as [port] smoke_linger's 100 to 600 % of Normal drew them); past it they hang on as haze.</summary>
    public const int EndsWithLifeUpTo = 24;

    /// <summary>Whether the puffs hang on as haze after their lives (Smoke Linger Long, as it was).</summary>
    public static bool Haze => Setting > EndsWithLifeUpTo;

    /// <summary>The lives' factor the haze takes the puffs on from: Normal's default 400 %, the curve the owner approved (section KN).</summary>
    public const float HazeFactor = 4f;

    /// <summary>The factor on each smoke's own life: the setting over 4 s (a damage puff's longest life at 100 %) up to <see cref="EndsWithLifeUpTo"/>, then <see cref="HazeFactor"/>.</summary>
    public static float Factor => Haze ? HazeFactor : Setting / 4f;

    /// <summary>The largest factor: the pools are made this big and used up to <see cref="Factor"/> of their base size.</summary>
    public const float MaxFactor = EndsWithLifeUpTo / 4f;

    /// <summary>A damage puff's mean hand-over to the haze, seconds after it was made (0.6 of a 3 s puff's life at 400 %).</summary>
    public const float HandOverTypical = 7.2f;

    /// <summary>The seconds a lone haze puff takes to thin away after its hand-over: the rest of the setting (at least 10).</summary>
    public static float HazeSeconds => MathF.Max(Setting - HandOverTypical, 10f);

    /// <summary>A pool's size in use for the factor now, of a base size (the size at 100 %).</summary>
    public static int Pool(int baseSize) => Math.Max(1, (int)(baseSize * Factor + 0.5f));

    /// <summary>A pool's size as made: room for the largest factor.</summary>
    public static int PoolMax(int baseSize) => (int)(baseSize * MaxFactor + 0.5f);

    /// <summary>
    /// The seconds for a file without [port] smoke_hang, from the keys it replaces: Long (smoke_haze) hangs its haze smoke_fade seconds
    /// after a puff's hand-over, so the setting is that plus the hand-over (fade absent: the default, as every absent key follows the
    /// default); Normal at smoke_linger P % ended a damage puff at 4 P / 100 s; none of them: the default.
    /// </summary>
    public static int FromOld(string? linger, string? haze, string? fade)
    {
        if (bool.TryParse(haze?.Trim(), out bool on) && on)
            return int.TryParse(fade, out int f) ? Math.Clamp((int)MathF.Round(Math.Clamp(f, 60, 600) + HandOverTypical), Min, Max) : Default;
        if (int.TryParse(linger, out int p)) return Math.Clamp((int)MathF.Round(4f * Math.Clamp(p, 100, 600) / 100f), Min, Max);
        return Default;
    }

    /// <summary>A setting's words on the row: seconds under a minute, else minutes.</summary>
    public static string Word(int s) => s < 60 ? $"{s} s" : s % 60 == 0 ? $"{s / 60} min" : $"{s / 60f:0.#} min";

    /// <summary>The step nearest a setting (the row shows a hand-set value as the nearest step).</summary>
    public static int Nearest(int s)
    {
        int best = 0;
        for (int i = 1; i < Steps.Length; i++) if (Math.Abs(Steps[i] - s) < Math.Abs(Steps[best] - s)) best = i;
        return best;
    }
}
