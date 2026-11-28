using I76.Formats.Remix;
using I76.Game.Ui;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// The Esc menu's ruled pads (MenuFit): a row's words end short of the value column's rule, its value starts right of it, and a label
/// taking a second line takes only a free row. Widths from the pad's hand as measured on a capture (9.3 pad pixels a character at
/// its 18 px cell: "RUN 004242 JOB 1/4 #2776940" ran 251 px, over the rule at 223).
/// </summary>
public class MenuFitTests
{
    private static float Lee(int cell, string s) => s.Length * 9.3f * cell / 18f;
    private const float LabelX = 24, Room = MenuFit.Rule - 2 - LabelX;

    private readonly record struct Box(float X0, float Y0, float X1, float Y1)
    {
        public bool Hits(Box o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;
    }

    /// <summary>The rows a pad draws (row 1..14, 23 px apart from 84): each label's lines and each value as boxes.</summary>
    private static List<(string What, Box B)> Lay(IEnumerable<(int Row, string Label, string? Value)> rows)
    {
        var list = rows.ToList();
        var o = new List<(string, Box)>();
        foreach (var (row, label, value) in list)
        {
            float y = 84 + 23 * (row - 1);
            var fit = MenuFit.Label(label, Room, !list.Any(r => r.Row == row + 1) && row < 14, 18, Lee);
            foreach (var line in fit.Lines) { o.Add((line, new Box(LabelX, y + 3, LabelX + Lee(fit.Cell, line), y + 3 + fit.Cell))); y += 23; }
            if (value is null) continue;
            // the value: from the column's box at 226, moved left to end inside the pad (294) and made smaller to stay right of the rule
            int vc = MenuFit.Value(value, 294 - (MenuFit.Rule + 2), 18, Lee);
            float vw = Lee(vc, value), vx = Math.Min(226, 294 - vw);
            o.Add((value, new Box(vx, 84 + 23 * (row - 1) + 3, vx + vw, 84 + 23 * (row - 1) + 3 + vc)));
            Assert.True(vx + vw <= 294, $"\"{value}\" off the pad");
        }
        return o;
    }

    private static void NoOverlaps(List<(string What, Box B)> boxes)
    {
        var rule = new Box(MenuFit.Rule - 1, 0, MenuFit.Rule + 1, 480);
        for (int i = 0; i < boxes.Count; i++)
        {
            Assert.False(boxes[i].B.Hits(rule), $"\"{boxes[i].What}\" runs over the value column's rule");
            for (int j = i + 1; j < boxes.Count; j++) Assert.False(boxes[i].B.Hits(boxes[j].B), $"\"{boxes[i].What}\" over \"{boxes[j].What}\"");
        }
    }

    /// <summary>The Options Menu of a roguetrip's job: its two label rows (rows 9 and 10) for every offer of forty runs, between the stock rows.</summary>
    [Fact]
    public void ARoguetripsRowsStayInTheirColumns()
    {
        var tables = RemixNodes.Builtin();
        int n = 0;
        foreach (int number in Enumerable.Range(1, 40).Select(i => i * 7919))
        {
            var run = RemixRun.Start(number, "vppirna1.vcf", "", "", 0);
            foreach (var offer in run.Offers(tables))
            {
                var (top, bottom) = RemixRun.Label(run, offer, null!);
                var (t, tv) = MenuFit.Split(top);
                var (b, bv) = MenuFit.Split(bottom);
                NoOverlaps(Lay([(1, "Abort Mission", "$6.78"), (3, "Play Options", "$5.34"), (4, "Graphic Detail", "$8.98"), (5, "Audio Control", "$9.01"),
                    (6, "Controls", "$7.65"), (9, t, tv), (10, b, bv), (13, "Report a Bug", "$0.00"), (14, "Developer Tools", null)]));
                n++;
            }
        }
        Assert.True(n > 60, $"{n} offers");
    }

    /// <summary>Before: the run line was one row's words, 27 characters across the rule (the owner's capture); now its number is the value.</summary>
    [Fact]
    public void TheRunLineSplitsAtItsJobNumber()
    {
        Assert.Equal(("RUN 004242 JOB 1/4", "#2776940"), MenuFit.Split("RUN 004242 JOB 1/4 #2776940"));
        Assert.True(Lee(18, "RUN 004242 JOB 1/4 #2776940") > Room);   // the collision as it was
        Assert.Equal(["RUN 004242 JOB 1/4"], MenuFit.Label("RUN 004242 JOB 1/4", Room, false, 18, Lee).Lines);
    }

    /// <summary>A long check row (Play Options' Keyboard Steering Assist, from 39 px) is made smaller rather than run over the rule; a free row below takes a second line instead.</summary>
    [Fact]
    public void ALongLabelShrinksOrTakesTheFreeRow()
    {
        float room = MenuFit.Rule - 2 - 39;
        var tight = MenuFit.Label("Keyboard Steering Assist", room, false, 18, Lee);
        Assert.Single(tight.Lines);
        Assert.True(tight.Cell < 18 && Lee(tight.Cell, tight.Lines[0]) <= room);
        var two = MenuFit.Label("Keyboard Steering Assist", room, true, 18, Lee);
        Assert.Equal(18, two.Cell);
        Assert.Equal(2, two.Lines.Count);
        var cut = MenuFit.Label(new string('W', 60), room, false, 18, Lee);
        Assert.EndsWith("...", cut.Lines[0]);
        Assert.True(Lee(MenuFit.SmallestCell, cut.Lines[0]) <= room);
    }
}
