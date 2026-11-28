using I76.Formats.Assembly;
using I76.Formats.Remix;
using I76.Formats.Vfs;
using I76.Game.Shell;
using I76.Formats.Tests;
using I76.Sim.Rng;
using I76.Sim.Session;
using I76.Sim.Missions;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// Play Options' Spliced Voices ([port] spliced_voice, off by default): Roguetrip's spoken lines and briefings, assembled from the
/// original recordings in the player's own copy, are built and played only when on; off they are lettered only. The simulation's
/// timing is the table's either way, so machines with the setting on and off stay in step.
/// </summary>
[Collection("remix user dir")]   // GameInstall.UserMissionDir and RemixBrief.All are one for the process: RemixStartTests takes turns
public class SplicedVoiceTests
{
    [Fact]
    public void OffByDefaultAndWrittenOnlyWhenOn()
    {
        var s = new ShellSettings();
        Assert.False(s.SplicedVoice);
        Assert.False(s.Write(null).HasSectionKey("port", "spliced_voice"));
        var file = new ShellSettings { SplicedVoice = true }.Write(null);
        Assert.Equal("on", file.GetValue("port", "spliced_voice").ToString());
        Assert.True(ShellSettings.Read(file).SplicedVoice);
        var off = new SettingsFile();
        off.SetValue("port", "spliced_voice", "off");
        Assert.False(ShellSettings.Read(off).SplicedVoice);
        // a row on Play Options (the front end's and the mission menu's, both looks), with its one-line tip
        Assert.Contains(PlayOptionsScreen.SplicedVoiceRow, PlayOptionsScreen.PortRows);
        Assert.Contains("original recordings in your own copy of the game", MenuTips.Of(PlayOptionsScreen.SplicedVoiceRow));
    }

    [Fact]
    public void OffNothingSplicedIsBuiltOrPlayed()
    {
        bool was = I76.Game.Assets.RemixVoiceBank.Enabled;
        try
        {
            I76.Game.Assets.RemixVoiceBank.Enabled = false;
            var line = RemixVoice.ById("taurus-108")!;
            // the job's lines are not built (the install is never read) and the radio gets no stream: its words are lettered
            I76.Game.Assets.RemixVoiceBank.Prepare(null!, [line.Sound, "rxbt@1_2"]);
            Assert.Null(I76.Game.Assets.RemixVoiceBank.Stream(line.Sound));
            Assert.Null(I76.Game.Assets.RemixVoiceBank.Stream("rxbt@1_2"));
        }
        finally { I76.Game.Assets.RemixVoiceBank.Enabled = was; }
    }

    /// <summary>A roguetrip job with a briefing on the radio, played 60 s with the setting on and off: the same state hash every tick.</summary>
    [InstallFact]
    public void TheSimulationIsTheSameOnAndOff()
    {
        var dir = Path.Combine(Path.GetTempPath(), "i26-spliced-" + Environment.ProcessId);
        var was = GameInstall.UserMissionDir;
        bool all = RemixBrief.All, enabled = I76.Game.Assets.RemixVoiceBank.Enabled;
        try
        {
            GameInstall.UserMissionDir = dir;
            RemixBrief.All = true;
            var spec = RemixDirector.Roll(3, new RemixDirector.JobAsk { Map = "t01", Template = "intercept" });
            var brief = spec.Radio.Start.FirstOrDefault(n => n.StartsWith("rxb", StringComparison.Ordinal));
            Assert.NotNull(brief);
            RemixBuilder.Build(TestInstall.Install, spec).WriteTo(dir);
            var lists = new List<List<ulong>>();
            float heard = 0;
            foreach (bool on in new[] { true, false })
            {
                I76.Game.Assets.RemixVoiceBank.Enabled = on;
                var vfs = new AssetVfs(TestInstall.Install);
                var asm = new ModelAssembler(vfs);
                var world = new MissionWorld(vfs, asm, TestInstall.Install.FindMission(spec.Id)!);
                var c = world.Centre();
                var setup = MissionSetup.Build(vfs, world, asm, "", new System.Numerics.Vector3(c.X, c.Y + 60, c.Z), rand: new CrtRand(5), seed: 5);
                var s = new SimSession(setup, SessionOptions.SinglePlayer);
                s.AddDriver(setup.World.Player!);
                var hashes = new List<ulong>();
                for (int t = 0; t < 1200; t++)
                {
                    s.Tick([new CarInput { Buttons = CarButtons.ThrottleUp }]);
                    setup.Combat.Events.Clear(); setup.Damage.Events.Clear();
                    if (s.Script?.Host.Cb.Current is { } l && l.Name.StartsWith("rxb", StringComparison.OrdinalIgnoreCase)) heard = l.Length;
                    hashes.Add(s.StateHash());
                }
                lists.Add(hashes);
            }
            Assert.Equal(lists[0], lists[1]);
            // the briefing went on the air at its table length, whatever this machine built
            Assert.Equal(RemixVoice.Seconds(RemixVoice.Of(brief)!), heard, 3);
        }
        finally
        {
            GameInstall.UserMissionDir = was; RemixBrief.All = all; I76.Game.Assets.RemixVoiceBank.Enabled = enabled;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
