using Godot;
using I76.Formats.Remix;
using I76.Formats.Vfs;

namespace I76.Game.Shell;

/// <summary>
/// The selected offer loaded while the player reads it (the owner: "maybe the selected trip item can start to preload or no?";
/// docs/remix-missions.md "Preloading the selected job"). Once the selection has rested half a second: the job is rolled and built
/// (RemixBuilder, to bytes) on a worker thread; back on the main thread, once no earlier world preload is still reading the folder,
/// its files are written as xrun's and the world's build starts beside the screen (MissionPreload, the trip screens' preload: its
/// own thread, low priority, the renderer's calls queued, never a synchronous one). TAKE THE JOB on that offer then skips the build
/// and the start takes the world (its key carries the job's build stamp, so another offer's is never taken). Another selection
/// starts over (the world held is dropped: one job's worth at a time); leaving the screen drops it. The files are the bytes a cold
/// TAKE THE JOB writes (RemixBuilder is a pure function of the offer). Single player in the modern look; I76_ROGUE_PRELOAD=0 turns it off.
/// </summary>
public sealed partial class RoguetripScreen
{
    public static readonly bool PreloadOn = System.Environment.GetEnvironmentVariable("I76_ROGUE_PRELOAD") != "0";
    /// <summary>How long the selection rests before its job is preloaded, seconds.</summary>
    public const double PreloadRest = 0.5;

    /// <summary>The offer whose job files are in the folder now (written by a preload or a launch), by <see cref="OfferKey"/>.</summary>
    private static string? _written;
    private static string? _buildingKey, _failedKey;
    private static System.Threading.Tasks.Task<(RemixOutput Built, string Yaml, long Ms)>? _building;
    private int _restSel = -1;
    private ulong _restSince;
    private bool _launching;

    /// <summary>What a job's files are a function of: the run's number, the job's place in it, the offer, the builder's version.</summary>
    public static string OfferKey(RemixRun run, RunOffer o) => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"{run.Number}:{run.Legs.Count}:{o.Map}:{o.Template}:{o.Seed}:{o.Challenge:0.###}:{o.Gear}:v{RemixBuilder.Version}");

    /// <summary>
    /// The job's build off the main thread: the offer rolled on a copy of the run (the screen's own run is not touched there) and built
    /// to bytes. The same call a cold TAKE THE JOB makes, so the same files.
    /// </summary>
    public static (RemixOutput Built, string Yaml) BuildJob(RemixRun run, RunOffer offer, string install) => run.BuildJob(offer, new GameInstall(install));

    private bool Preloading => PreloadOn && !_launching && CoopView is null && !Shell.Faithful && Mood == "choose" && _offers.Count > 0 && Shell.OnPreload is not null;

    /// <summary>Each frame of the choice: the rest timer, the build's hand-over, the files and the world's start.</summary>
    private void PreloadTick()
    {
        if (!Preloading) return;
        int sel = Math.Clamp(_sel, 0, _offers.Count - 1);
        ulong now = Time.GetTicksMsec();
        if (sel != _restSel) { _restSel = sel; _restSince = now; return; }
        if (now - _restSince < PreloadRest * 1000) return;
        var offer = _offers[sel];
        string key = OfferKey(Run, offer);
        if (key == _written || key == _failedKey) return;
        if (_buildingKey != key)
        {
            // (a build of another offer still running finishes on its own; its bytes are let go)
            var snap = RemixRun.Parse(Run.ToYaml());
            string install = Shell.Install.Root!, dir = Dir;
            _buildingKey = key;
            _building = System.Threading.Tasks.Task.Run(() =>
            {
                GameInstall.UserMissionDir = dir;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var (built, yaml) = BuildJob(snap, offer, install);
                return (built, yaml, clock.ElapsedMilliseconds);
            });
            return;
        }
        if (_building is not { IsCompleted: true } b) return;
        // (a job that cannot be built is left to TAKE THE JOB, which says so)
        if (b.IsFaulted) { GD.PrintErr($"roguetrip preload: {b.Exception?.GetBaseException().Message}"); _failedKey = key; _buildingKey = null; _building = null; return; }
        // the folder's xrun may still be read by an earlier offer's world build: that one is dropped, and the files wait for its thread
        if (I76.Game.Boot.MissionPreload.Pending) Shell.OnPreload?.Invoke(null);
        if (!I76.Game.Boot.MissionPreload.Quiet) return;
        var clockW = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var (built, yaml, ms) = b.Result;
            built.WriteTo(Dir);
            File.WriteAllText(Path.Combine(Dir, RemixRun.Stem + ".job.yaml"), yaml);
            _written = key;
            GD.Print($"roguetrip preload: offer {sel + 1} ({offer.Map} {offer.Template} #{offer.Seed}) built in {ms} ms off the screen, written in {clockW.ElapsedMilliseconds} ms; its world next");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { GD.PrintErr($"roguetrip preload: not written: {ex.Message}"); _written = null; }
        _building = null;
        _buildingKey = null;
        if (_written == key) Shell.OnPreload?.Invoke(RemixRun.Stem);
    }

    /// <summary>TAKE THE JOB: whether the offer's files are already the ones in the folder (its build skipped), else the preload dropped.</summary>
    private bool TakePreloaded(RunOffer offer)
    {
        _launching = true;
        string key = OfferKey(Run, offer);
        if (key == _written && File.Exists(Path.Combine(Dir, RemixRun.Stem + ".remix"))) return true;
        // another offer's world must not read the files written now (it stops at its next stage; its result is never taken: the stamp differs)
        if (I76.Game.Boot.MissionPreload.Pending) Shell.OnPreload?.Invoke(null);
        _building = null;
        _buildingKey = null;
        return false;
    }

    /// <summary>The files written for this launch are the offer's (whatever the preload had written).</summary>
    private void Written(RunOffer offer) => _written = OfferKey(Run, offer);

    /// <summary>Off the choice some other way than TAKE THE JOB: the world held for it let go.</summary>
    private void LeavePreload()
    {
        if (!_launching && CoopView is null && I76.Game.Boot.MissionPreload.Pending) Shell.OnPreload?.Invoke(null);
    }
}
