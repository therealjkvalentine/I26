namespace I76.Game.Ui;

/// <summary>How a generated job's first seconds go (docs/remix-missions.md "Briefing"). No Godot here.</summary>
public static class RemixStart
{
    /// <summary>
    /// Whether a generated job opens on its notepad once its first half second has run. A roguetrip's does not (the owner: "dont need
    /// to open the notepad at the start of the mission anymore now that we have it in the selection and loading screens"): its notes
    /// are on the offer's notepad and on the loading card (RemixLoadingCard), and the notepad key still opens it. RANDOM JOB's still
    /// does (it has no offer screen). A capture of the spoken lines (I76_REMIX_VOICE_SHOTS) never does.
    /// </summary>
    public static bool OpensNotepad(bool roguetrip, bool voiceShots) => !roguetrip && !voiceShots;

    /// <summary>
    /// The loading card's notepad column: the objectives a player can see at the start (the hidden ones left out), a blank (the rule),
    /// then the job's notes (where its places are, its number).
    /// </summary>
    public static List<string> CardLines(I76.Formats.Mission.ObjectiveText? text, IReadOnlyList<string> notes)
    {
        var o = new List<string>();
        if (text is not null)
            foreach (var (line, hidden) in text.Objectives)
                if (!hidden) o.Add(I76.Formats.Remix.RemixBuilder.Plain(line) is var p && p.Length > 0 ? char.ToUpperInvariant(p[0]) + p[1..] : p);
        o.Add("");
        o.AddRange(notes);
        return o;
    }
}
