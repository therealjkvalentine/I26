using I76.Game.Boot;
using Xunit;

namespace I76.Game.Tests;

/// <summary>The first-run page's notice says what README.md and the release README say (ProjectNoticeTests' sentences).</summary>
public class InstallerScreenNoticeTests
{
    [Fact]
    public void TheFirstRunPageCarriesTheProjectNotice()
    {
        Assert.Contains("I26 is an unofficial, fan-made engine for Interstate '76.", InstallerScreen.Notice);
        Assert.Contains("It is not affiliated with, endorsed by or sponsored by Activision or Microsoft.", InstallerScreen.Notice);
        Assert.Contains("Interstate '76 and related names are trademarks of their respective owners.", InstallerScreen.Notice);
        Assert.Contains("I26 contains none of the game's data: to play, you need your own purchased copy of the game", InstallerScreen.Notice);
        Assert.Equal("https://www.gog.com/en/game/interstate76", InstallerScreen.StoreUrl);
    }
}
