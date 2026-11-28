namespace I76.Game.Shell;

/// <summary>
/// Smoke Linger ([port] smoke_hang, Graphic Detail > Effects, the modern look's): how long the smoke hangs in the air, from 4 s to 5 min
/// (the default and the most), every kind of smoke's life taken from it (SmokeLinger: damaged cars, burning wrecks, trails, explosions,
/// guns). Up to 24 s each puff ends with its life; past it the smoke spreads on as a thinning haze that drifts with the wind (SmokeHaze).
/// A value set by hand in the file shows as the nearest step and is kept until the row is stepped. The original's puff lives 20 frames;
/// the 1997 look is unchanged.
/// </summary>
public static class SmokeLingerRow
{
    public static readonly string[] Names = [.. I76.Game.Sim.SmokeLinger.Steps.Select(s => I76.Game.Sim.SmokeLinger.Word(s) + ShellSettings.PortMark)];
    public const string Label = "Smoke Linger";
    public static int Index(ShellSettings s) => I76.Game.Sim.SmokeLinger.Nearest(s.SmokeSeconds);
    public static void Put(ShellSettings s, int v) { if (Index(s) != v) s.SmokeSeconds = I76.Game.Sim.SmokeLinger.Steps[Math.Clamp(v, 0, Names.Length - 1)]; }
    /// <summary>A click: the next step, past the last back to the first.</summary>
    public static void Step(ShellSettings s) => Put(s, (Index(s) + 1) % Names.Length);
}

