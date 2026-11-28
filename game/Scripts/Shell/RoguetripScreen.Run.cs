using Godot;
using I76.Formats.Remix;

namespace I76.Game.Shell;

/// <summary>
/// The run kept between launches (user://remix/run.yaml) and what the player can do with it (docs/remix-missions.md "The run's
/// file"): the owner's "need a way to restart or save/load roguetrips to finish one and test the next version". RUN MENU (the button
/// in the sheet's head, R, or the pad on it), and on its own when MELEE > ROGUETRIP takes a kept run up again: CONTINUE, RESTART RUN
/// (the same number from job one in the car picked for it), NEW RUN (a number typed, or one of the recent ones, blank for a new one;
/// the same car) and ABANDON RUN (kept as run-last.yaml; the car pick next). Restart and abandon of a run under way are asked first.
/// A run made by another builder version is never played on silently: restart it under this one, or drop it. The Esc menu's
/// Abort pad in a job has RESTART RUN on its free first row.
/// </summary>
public sealed partial class RoguetripScreen
{
    /// <summary>A kept run taken up from the main menu or the car pick: the run menu comes up first, CONTINUE under the cursor.</summary>
    public bool Resumed { get; init; }

    /// <summary>The Esc menu's RESTART RUN in a job: the run starts again from job one when the job hands back (Back).</summary>
    public static bool RestartPending { get; set; }

    /// <summary>The head's RUN MENU button (right of the title, on the choice and the run's end).</summary>
    private static readonly Rect2I RunButton = new(488, 9, 120, 20);

    /// <summary>The run menu is offered: single player, or the co-op host (who decides for everyone; the guests see the result).</summary>
    private bool HasRunMenu => (CoopView is null || CoopView is { Host: true, Restart: not null }) && Mood is "choose" or "end";

    /// <summary>The menu's rows, in order (the end of a run has nothing to continue; co-op has no abandon: the host leaves the lobby).</summary>
    public static string[] RunMenuRows(RemixRun run, bool coop = false) =>
        run.Over ? ["Run it again", "New run..."]
                 : coop ? ["Continue", "Restart run", "New run..."]
                 : ["Continue", "Restart run", "New run...", "Abandon run"];

    /// <summary>The menu's header (over the list art's VARIANT): the run's number.</summary>
    public static string RunMenuHeader(RemixRun run) => $"RUN {run.Number:000000}";

    private void OpenRunMenu()
    {
        Shell.Sound(82);
        var font = Shell.Db.Font(0x45);
        var rows = RunMenuRows(Run, CoopView is not null);
        Shell.Modal(new ListPopup
        {
            Sprite = 9, X = 235, Y = 122, TextX = 15, TextY = 50, Visible = 9, Items = [.. rows], Font = font,
            Up = new(18, 36, 12, 25), Down = new(18, 36, 204, 217), List = new(16, 158, 47, 198), Cancel = new(89, 158, 209, 225),
            PadPicks = true, KeysPick = true, CursorShown = true, Header = RunMenuHeader(Run),
            Picked = i => RunMenuPicked(Run.Over ? i switch { 0 => "restart", 1 => "new", _ => "" } : i switch { 0 => "", 1 => "restart", 2 => "new", 3 => "abandon", _ => "" }),
        });
    }

    private void RunMenuPicked(string what)
    {
        switch (what)
        {
            case "restart":
                // a finished run is not lost by playing it again: no question
                if (!Run.Begun || Run.Over) { Restart(); return; }
                Ask(AskLines("restart", Run), Restart);
                return;
            case "new":
                if (!Run.Begun || Run.Over) { NewRun(); return; }
                Ask(AskLines("new", Run), NewRun);
                return;
            case "abandon":
                if (!Run.Begun || Run.Over) { Abandon(); return; }
                Ask(AskLines("abandon", Run), Abandon);
                return;
            default:
                Repaint();
                return;
        }
    }

    /// <summary>The receipt's question for a run under way (each line short enough for the receipt: <see cref="ReceiptChars"/>).</summary>
    public static string[] AskLines(string what, RemixRun run) => what switch
    {
        "restart" => [$"Restart run {run.Number:000000}", "from job one, in its first car?", "Its jobs so far are lost."],
        "new" => [$"Drop run {run.Number:000000} for a new one?", "Its jobs so far are lost", "(kept as the last run)."],
        _ => [$"Abandon run {run.Number:000000}?", "Its jobs so far are lost", "(kept as the last run)."],
    };

    /// <summary>The most characters a receipt line takes in its hand (224 to the receipt's right edge, about 9 px a letter).</summary>
    public const int ReceiptChars = 32;

    /// <summary>The shell's confirm (the salvage receipt): YES does it, NO and Esc leave the run as it is.</summary>
    private void Ask(string[] lines, Action yes) => Shell.Modal(new ConfirmPopup { Lines = lines, Answer = ok => { Repaint(); if (ok) yes(); } });

    private void Restart()
    {
        // co-op: the host's server starts it again for everyone (the route map follows its state)
        if (CoopView?.Restart is { } again) { again(Run.Number); Repaint(); return; }
        var fresh = Run.Restarted();
        Save(fresh);
        GD.Print($"remix: ROGUETRIP {fresh.Number:000000}: restarted from job one (builder v{RemixBuilder.Version}, was v{Run.Builder}, {Run.Legs.Count} jobs played)");
        Shell.Go(new RoguetripScreen { Run = fresh });
    }

    /// <summary>A new run in the same car: its number asked (typed, or Up for the recent ones; blank for a new one).</summary>
    private void NewRun()
    {
        var was = Run;
        Shell.Modal(new JobNumberPopup
        {
            Font = Shell.Db.Font(0x45), Noun = "Run number", Recent = Numbers(), Cancelled = Repaint,
            Picked = number =>
            {
                int n = number is > 0 ? number.Value : System.Random.Shared.Next(1, 1_000_000);
                RememberNumber(n);
                if (CoopView?.Restart is { } fresh) { fresh(n); Repaint(); return; }
                if (was.Begun) Close(was); else Drop();
                var run = RemixRun.Start(n, was.Car, was.Driver, was.Model, was.ModelIndex);
                Save(run);
                RememberNumber(n);
                GD.Print($"remix: ROGUETRIP {n} with {was.Car} (a new run, from run {was.Number})");
                Shell.Go(new RoguetripScreen { Run = run });
            },
        });
    }

    private void Abandon()
    {
        if (Run.Begun) Close(Run); else Drop();
        GD.Print($"remix: ROGUETRIP {Run.Number:000000}: abandoned at job {Run.JobIndex}");
        Shell.Go(new MeleeScreen { Mode = 1, Roguetrip = true });
    }

    /// <summary>
    /// A run of another builder version (each bump rolls other jobs from a number): never played on as if nothing changed. YES restarts
    /// it from job one under this version (the same number), NO drops it (kept as the last run) for the car pick; Esc leaves it for now.
    /// </summary>
    private void AskStale()
    {
        var run = Run;
        Shell.Modal(new ConfirmPopup
        {
            Lines = StaleLines(run),
            Answer = ok => { if (ok) Restart(); else Abandon(); },
            Cancelled = () => Shell.Go(new MainMenuScreen { OpenMelee = true }),
        });
    }

    /// <summary>What the stale run's question says: which version made it, which this is, and what YES and NO do.</summary>
    public static string[] StaleLines(RemixRun run) =>
    [
        $"Run {run.Number:000000} is from builder v{run.Builder};",
        $"this game's v{RemixBuilder.Version} rolls other jobs.",
        $"YES: restart it in v{RemixBuilder.Version}.",
        "NO: drop it. Esc: not now.",
    ];

    /// <summary>Back from a job the Esc menu's RESTART RUN ended: the run from job one (the job's result not counted).</summary>
    private static ShellScreen? RestartFromJob(RemixRun run)
    {
        if (!RestartPending) return null;
        RestartPending = false;
        var fresh = run.Restarted();
        Save(fresh);
        GD.Print($"remix: ROGUETRIP {fresh.Number:000000}: restarted from job one from the Esc menu (was at job {run.JobIndex})");
        return new RoguetripScreen { Run = fresh };
    }
}
