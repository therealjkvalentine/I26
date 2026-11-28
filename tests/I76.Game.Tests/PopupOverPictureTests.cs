using Godot;
using I76.Game.Shell;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// A pop-up over a picture the modern look's text layer draws (a roguetrip's job scrap, its notepad slip; the host form's sketch):
/// the text layer draws over the frame, so a picture must not be drawn where a pop-up was blitted or filled into the frame after it was
/// set down (the owner: "roguetrip popup window under mission paper instead of over it"). Words set over the picture later still leave it
/// whole under them.
/// </summary>
public class PopupOverPictureTests
{
    private static int Area(IEnumerable<Rect2I> parts) => parts.Sum(p => p.Size.X * p.Size.Y);

    [Fact]
    public void APopupFilledOverAScrapCutsItThere()
    {
        var f = new ShellFrame { HdFonts = _ => true };
        var scrap = new Rect2I(300, 80, 280, 330);
        f.Picture(scrap, null!, keep: true);
        // the notice's box (282x93 at 179, 194) and its shadow, over the scrap's left middle
        f.Fill(179, 194, 282, 93, 7);
        f.Fill(185, 287, 282, 6, 0x0f);
        var g = Assert.Single(f.Glyphs);
        Assert.NotNull(g.Parts);
        Rect2I[] popup = [new(179, 194, 282, 93), new(185, 287, 282, 6)];
        Assert.All(g.Parts!, p => Assert.DoesNotContain(popup, q => p.Intersects(q)));
        Assert.All(g.Parts!, p => Assert.True(scrap.Encloses(p)));
        // the rest of the scrap is all still drawn
        int covered = 0;
        for (int y = scrap.Position.Y; y < scrap.End.Y; y++)
            for (int x = scrap.Position.X; x < scrap.End.X; x++)
                if (popup.Any(q => q.HasPoint(new Vector2I(x, y)))) covered++;
        Assert.Equal(scrap.Size.X * scrap.Size.Y - covered, Area(g.Parts!));
    }

    [Fact]
    public void WordsOverAScrapLeaveItWholeAndARestoreDoesNotCut()
    {
        var f = new ShellFrame { HdFonts = _ => true };
        var scrap = new Rect2I(300, 80, 280, 330);
        f.Picture(scrap, null!, keep: true);
        f.Caption(new Rect2I(330, 120, 120, 16), "1. THE MESA", 15);
        f.Restore(500, 300, 20, 20);
        var pic = f.Glyphs.First(g => g.Keep);
        Assert.Null(pic.Parts);
        Assert.Equal(scrap, pic.Shown);
    }

    /// <summary>The pop-up closed (its box restored to the background): the picture shows there again, as before the fix.</summary>
    [Fact]
    public void APopupClosedShowsThePictureAgain()
    {
        var f = new ShellFrame { HdFonts = _ => true };
        f.Picture(new Rect2I(300, 80, 280, 330), null!, keep: true);
        f.Fill(179, 194, 282, 93, 7);
        Assert.NotNull(Assert.Single(f.Glyphs).Parts);
        f.Restore(179, 194, 300, 110);
        Assert.Null(Assert.Single(f.Glyphs).Parts);
    }

    [Fact]
    public void APictureSetDownAfterThePopupIsWhole()
    {
        var f = new ShellFrame { HdFonts = _ => true };
        f.Fill(179, 194, 282, 93, 7);
        f.Picture(new Rect2I(300, 80, 280, 330), null!, keep: true);
        Assert.Null(Assert.Single(f.Glyphs).Parts);
    }
}
