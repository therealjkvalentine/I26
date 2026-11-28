using I76.Sim.Fsm;

namespace I76.Game.Ui;

/// <summary>
/// The stock leave-map warnings in a generated job, lettered (docs/remix-missions.md "Spoken lines"): the library routine every
/// mission keeps says a clip as the player nears an exit (275 m), another nearer (175 m), and fails the job at 50 m. Their words are
/// the remix's own, saying what each warning means (no transcript of the clips); the speaker is the clip's voice by its stem's
/// convention (sgc Groove, sta and tau Taurus, jad Jade), none when unknown. Lettering only: the routine and the radio are untouched.
/// </summary>
public static class RemixLeaveLines
{
    public const string First = "You're leaving the area. Turn back.", Last = "Last warning: turn back.", Failed = "You can't just leave.";
    public const string FirstOwn = "I'm leaving the area.", LastOwn = "Last chance to turn back.";

    /// <summary>The speaker a clip stem's voice code names ("gdsgc28": Groove), or "".</summary>
    public static string Speaker(string stem) => stem.Length >= 5 ? stem.Substring(2, 3).ToLowerInvariant() switch
    {
        "sgc" => "Groove", "sta" or "tau" => "Taurus", "jad" => "Jade", _ => "",
    } : "";

    /// <summary>The leave-map routines' clips (by stem) and what to letter for each: the speaker and our words.</summary>
    public static Dictionary<string, (string Speaker, string Text)> Of(I76.Formats.Mission.FsmProgram program)
    {
        var o = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (sound, kind) in CoopRoutines.LeaveLines(program))
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(sound), who = Speaker(stem);
            bool own = who == "Groove";   // the player's own voice
            o[stem] = (who, kind switch
            {
                CoopRoutines.LeaveLine.FirstWarning => own ? FirstOwn : First,
                CoopRoutines.LeaveLine.LastWarning => own ? LastOwn : Last,
                _ => Failed,
            });
        }
        return o;
    }
}
