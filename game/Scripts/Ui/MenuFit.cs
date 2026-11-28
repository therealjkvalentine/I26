namespace I76.Game.Ui;

/// <summary>
/// A row's words on the Esc menu's ruled pads (the Options Menu, Play Options, Graphic Detail, Audio Control): they end short of the
/// value column's printed rule, never across it (the port's own rows ran over it: a roguetrip's run line, Keyboard Steering Assist).
/// One line at the pad's size when they fit; else two lines when the row under is free; else the hand made smaller (to 13 px of
/// 18), and only then cut with an ellipsis. No Godot here: the widths come from the caller.
/// </summary>
public static class MenuFit
{
    /// <summary>The value column's rule on the pads, in pad pixels (column B's box starts at 226; the rule is drawn at 223).</summary>
    public const int Rule = 223;
    public const int SmallestCell = 13;

    public sealed record Fit(int Cell, IReadOnlyList<string> Lines);

    public static Fit Label(string text, float room, bool rowBelowFree, int cell, Func<int, string, float> width)
    {
        if (width(cell, text) <= room) return new(cell, [text]);
        if (rowBelowFree && Two(text, room, cell, width) is { } two) return new(cell, two);
        for (int c = cell - 1; c >= SmallestCell; c--)
            if (width(c, text) <= room) return new(c, [text]);
        string t = text;
        while (t.Length > 1 && width(SmallestCell, t + "...") > room) t = t[..^1];
        return new(SmallestCell, [t.TrimEnd() + "..."]);
    }

    /// <summary>The cell a value is printed at so it fits its column (right of the rule, inside the pad): the pad's, or smaller.</summary>
    public static int Value(string value, float room, int cell, Func<int, string, float> width)
    {
        while (cell > SmallestCell && width(cell, value) > room) cell--;
        return cell;
    }

    /// <summary>The words broken at a space into two lines that each fit, or null.</summary>
    private static string[]? Two(string text, float room, int cell, Func<int, string, float> width)
    {
        for (int i = text.Length - 1; i > 0; i--)
            if (text[i] == ' ' && width(cell, text[..i]) <= room)
                return width(cell, text[(i + 1)..]) <= room ? [text[..i], text[(i + 1)..]] : null;
        return null;
    }

    /// <summary>
    /// A generated job's label line ("RUN 004242 JOB 1/4 #2776940", "(t15 the mesa, ambush) v8") as a row's words and its value: the
    /// last word goes to the value column, where the prices are.
    /// </summary>
    public static (string Words, string? Value) Split(string line)
    {
        int k = line.LastIndexOf(' ');
        return k <= 0 ? (line, null) : (line[..k], line[(k + 1)..]);
    }
}
