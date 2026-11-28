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

/// <summary>
/// Gun Smoke ([port] gun_smoke, Graphic Detail > Effects, the modern look's): Off (a faint whiff at the muzzle, outside the cockpit only),
/// Light or Heavy (the default): a puff of whitish smoke for every round a car's machine guns, cannons and the driver's .45s fire
/// (GunSmoke), hanging as long as Smoke Linger says. The original draws none; the 1997 look never does.
/// </summary>
public static class GunSmokeRow
{
    public static readonly string[] Names = ["Off", "Light" + ShellSettings.PortMark, "Heavy" + ShellSettings.PortMark];
    public const string Label = "Gun Smoke";
    public static int Index(ShellSettings s) => Math.Clamp((int)s.GunSmoke, 0, Names.Length - 1);
    public static void Put(ShellSettings s, int v) => s.GunSmoke = (I76.Game.Sim.GunSmoke.Level)Math.Clamp(v, 0, Names.Length - 1);
    public static void Step(ShellSettings s) => Put(s, (Index(s) + 1) % Names.Length);
}

/// <summary>
/// Own Smoke ([port] own_smoke, Graphic Detail > Car &amp; Cockpit, the modern look's cockpit view): where the player's own damage smoke
/// starts. Hood (the default): from the engine bay, so it rises in front of the windscreen whatever is damaged; Engine Hit: from there
/// only while the engine is damaged, otherwise from the original's point behind the car, where the mirrors show it (OwnSmoke).
/// </summary>
public static class OwnSmokeRow
{
    public static readonly string[] Names = ["Hood" + ShellSettings.PortMark, "Engine Hit" + ShellSettings.PortMark];
    public const string Label = "Own Smoke";
    public static int Index(ShellSettings s) => s.OwnSmokeEngine ? 1 : 0;
    public static void Put(ShellSettings s, int v) => s.OwnSmokeEngine = v != 0;
    public static void Step(ShellSettings s) => s.OwnSmokeEngine = !s.OwnSmokeEngine;
}
