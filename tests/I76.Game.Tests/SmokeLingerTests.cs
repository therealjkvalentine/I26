using I76.Game.Shell;
using I76.Game.Sim;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// Smoke Linger ([port] smoke_hang, SmokeLinger): one setting in seconds that every modern smoke takes its life from, 4 s to 5 min, 5 min
/// by default; up to 24 s the puffs end with their lives (what smoke_linger's percent drew), past it they hang on as haze until about the
/// setting; a file without it carries smoke_linger, smoke_haze and smoke_fade forward; the pools grow with it; visual only.
/// </summary>
[Collection("OriginalBehavior")]   // OriginalBehavior.Apply sets the smoke statics too: one collection with the settings tests
public class SmokeLingerTests
{
    private static Dictionary<string, string> Cfg(ShellSettings s)
    {
        var keys = new Dictionary<string, string>();
        s.WriteSmokeLinger((k, v) => keys[k] = v.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return keys;
    }

    [Fact]
    public void TheDefaultIsFiveMinutesTheMostAndIsNotWritten()
    {
        Assert.Equal(300, SmokeLinger.Default);
        Assert.Equal(SmokeLinger.Max, SmokeLinger.Default);
        Assert.Equal(300, new ShellSettings().SmokeSeconds);
        Assert.Empty(Cfg(new ShellSettings()));
        foreach (int s in SmokeLinger.Steps.Where(s => s != SmokeLinger.Default))
        {
            var text = Cfg(new ShellSettings { SmokeSeconds = s });
            Assert.Equal(new Dictionary<string, string> { ["smoke_hang"] = s.ToString(System.Globalization.CultureInfo.InvariantCulture) }, text);
            var back = new ShellSettings();
            back.ReadSmokeLinger(k => text.GetValueOrDefault(k));
            Assert.Equal(s, back.SmokeSeconds);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("long", null)]
    [InlineData("60", 60)]
    [InlineData("1", 4)]
    [InlineData("999", 300)]
    public void TheFilesSecondsAreClamped(string? word, int? seconds) => Assert.Equal(seconds, SmokeLinger.Parse(word));

    /// <summary>A file from before the key keeps what it had: Long's haze time plus the hand-over, Normal's percent as the lives' seconds; absent keys follow the default.</summary>
    [Theory]
    [InlineData(null, null, null, 300)]          // nothing chosen: the default
    [InlineData(null, "true", null, 300)]        // Long at its default fade: the default (the owner's own file)
    [InlineData(null, "True", "150", 157)]       // Long with the fade written: 150 s of haze after a 7 s hand-over
    [InlineData(null, "true", "60", 67)]
    [InlineData("200", "true", "600", 300)]      // Long's longest fade: the most
    [InlineData("400", null, null, 16)]          // Normal at 400 %: a damage puff's 16 s
    [InlineData("100", "false", null, 4)]
    [InlineData("600", null, "300", 24)]         // Normal ignores the fade
    [InlineData("150", null, null, 6)]
    public void AnOlderFileCarriesItsSmokeForward(string? linger, string? haze, string? fade, int seconds)
    {
        Assert.Equal(seconds, SmokeLinger.FromOld(linger, haze, fade));
        var keys = new Dictionary<string, string?> { ["smoke_linger"] = linger, ["smoke_haze"] = haze, ["smoke_fade"] = fade };
        var s = new ShellSettings();
        s.ReadSmokeLinger(k => keys.GetValueOrDefault(k));
        Assert.Equal(seconds, s.SmokeSeconds);
        // smoke_hang, once written, wins over them
        keys["smoke_hang"] = "90";
        s.ReadSmokeLinger(k => keys.GetValueOrDefault(k));
        Assert.Equal(90, s.SmokeSeconds);
    }

    /// <summary>The old keys are read through a whole file, and a save drops them (they are carried in smoke_hang) without touching the rest.</summary>
    [Fact]
    public void ASaveCarriesTheOldKeysIntoTheNewOne()
    {
        var disk = new I76.Game.Shell.SettingsFile();
        disk.SetValue("port", "smoke_linger", 300L);
        disk.SetValue("port", "smoke_haze", true);
        disk.SetValue("port", "smoke_fade", 90L);
        disk.SetValue("port", "smoke_lighting", true);
        var s = ShellSettings.Read(disk);
        Assert.Equal(97, s.SmokeSeconds);
        var saved = s.SaveFile(disk);
        Assert.False(saved.HasSectionKey("port", "smoke_linger"));
        Assert.False(saved.HasSectionKey("port", "smoke_haze"));
        Assert.False(saved.HasSectionKey("port", "smoke_fade"));
        Assert.Equal(97L, (long)saved.GetValue("port", "smoke_hang"));
        Assert.True((bool)saved.GetValue("port", "smoke_lighting"));
        Assert.Equal(97, ShellSettings.Read(saved).SmokeSeconds);
    }

    [Fact]
    public void ShortLingersEndWithTheLivesAndLongOnesHang()
    {
        int was = SmokeLinger.Seconds;
        try
        {
            SmokeLinger.Seconds = 4;
            Assert.False(SmokeHaze.On);
            Assert.Equal(1f, SmokeLinger.Factor);
            Assert.Equal(3072, SmokeLinger.Pool(3072));
            SmokeLinger.Seconds = 16;
            Assert.False(SmokeHaze.On);
            Assert.Equal(4f, SmokeLinger.Factor);   // what 400 % drew
            SmokeLinger.Seconds = 24;
            Assert.False(SmokeHaze.On);
            Assert.Equal(SmokeLinger.PoolMax(2400), SmokeLinger.Pool(2400));
            SmokeLinger.Seconds = 60;
            Assert.True(SmokeHaze.On);
            Assert.Equal(SmokeLinger.HazeFactor, SmokeLinger.Factor);
            Assert.Equal(60f - SmokeLinger.HandOverTypical, SmokeHaze.HazeSeconds, 3);
            SmokeLinger.Seconds = 300;
            Assert.Equal(300f - SmokeLinger.HandOverTypical, SmokeHaze.HazeSeconds, 3);
            // the pools are made for the longest life: the share in use never passes what was made
            foreach (int s in SmokeLinger.Steps)
            {
                SmokeLinger.Seconds = s;
                Assert.True(SmokeLinger.Pool(3072) <= SmokeLinger.PoolMax(3072));
            }
        }
        finally { SmokeLinger.Seconds = was; }
    }

    /// <summary>Every kind's life scales from the one setting: a damage puff's, a gun's, a rocket trail's, an explosion's, a wreck's.</summary>
    [Fact]
    public void EveryKindsLifeScalesFromTheOneSetting()
    {
        int was = SmokeLinger.Seconds;
        try
        {
            foreach (int s in new[] { 8, 16, 24 })
            {
                SmokeLinger.Seconds = s;
                // a damage puff's longest life (4 s at 100 %) is the setting; a gun's and the others' by the same factor
                Assert.Equal(s, 4f * SmokeLinger.Factor, 3);
                var mg = GunSmoke.For(1, GunSmoke.Level.Heavy)!.Value;
                Assert.Equal(mg.Life * s / 4f, mg.Life * SmokeLinger.Factor, 3);
            }
            // past 24 s the haze carries each kind on to about the setting: a lone puff's haze time grows with it
            SmokeLinger.Seconds = 60; float h60 = SmokeHaze.HazeSeconds;
            SmokeLinger.Seconds = 300; float h300 = SmokeHaze.HazeSeconds;
            Assert.True(h300 > 4f * h60);
        }
        finally { SmokeLinger.Seconds = was; }
        static string Src(params string[] p) => File.ReadAllText(Path.Combine([Repo(), .. p]));
        string dmg = Src("game", "Scripts", "Sim", "DamageSmoke.cs");
        Assert.Contains("p.Span = Math.Min(p.Life, 4f) * SmokeLinger.Factor;", dmg);
        Assert.Contains("p.Span = g.Life * (0.85f + 0.3f * r1) * SmokeLinger.Factor;", dmg);
        Assert.Contains("Life = Life * (0.85f + 0.3f * r3) * linger", Src("game", "Scripts", "Sim", "RocketSmoke.cs"));
        Assert.Contains("(3.5 + GD.Randf()) * (SmokeHaze.On ? MathF.Min(SmokeLinger.Factor, 2f) : SmokeLinger.Factor)", Src("game", "Scripts", "Sim", "ModernFx.cs"));
        Assert.Contains("8.0 * linger", Src("game", "Scripts", "Sim", "WreckFire.cs"));
    }

    [Fact]
    public void TheRowAndTheSettingReachTheSmoke()
    {
        int was = SmokeLinger.Seconds;
        try
        {
            OriginalBehavior.Apply(new ShellSettings { SmokeSeconds = 60 });
            Assert.Equal(60, SmokeLinger.Seconds);
            OriginalBehavior.Apply(new ShellSettings());
            Assert.Equal(300, SmokeLinger.Seconds);
        }
        finally { SmokeLinger.Seconds = was; }
        Assert.Equal(GraphicsPages.Effects, GraphicsPages.PageOf(GraphicsRow.SmokeLinger));
        Assert.Equal(["4 s*", "8 s*", "16 s*", "24 s*", "1 min*", "1.5 min*", "2 min*", "3 min*", "4 min*", "5 min*"], SmokeLingerRow.Names);
        var st = new ShellSettings();
        Assert.Equal("5 min*", SmokeLingerRow.Names[SmokeLingerRow.Index(st)]);
        SmokeLingerRow.Step(st);
        Assert.Equal(4, st.SmokeSeconds);   // past the last, back to the first
        st.SmokeSeconds = 100;   // set by hand: shows as the nearest, kept until stepped
        Assert.Equal("1.5 min*", SmokeLingerRow.Names[SmokeLingerRow.Index(st)]);
        SmokeLingerRow.Put(st, SmokeLingerRow.Index(st));
        Assert.Equal(100, st.SmokeSeconds);
        var t = new ShellSettings { SmokeSeconds = 16 };
        GraphicsPages.Reset(t, GraphicsRow.SmokeLinger);
        Assert.Equal(300, t.SmokeSeconds);
        foreach (bool look1997 in new[] { false, true }) Assert.NotEmpty(GraphicsHelp.Text(GraphicsRow.SmokeLinger, look1997));
        // gone from the Developer panel: the row has it
        Assert.DoesNotContain(I76.Game.Ui.DevSettings.All, e => e.Key is "smoke_linger" or "smoke_fade");
    }

    /// <summary>The chemical cloud (it marks where the round still harms) and the 1997 look's puffs never take it; nothing of it is in the simulation.</summary>
    [Fact]
    public void The1997LookTheChemicalCloudAndTheSimulationDoNotTakeIt()
    {
        static string Src(params string[] p) => File.ReadAllText(Path.Combine([Repo(), .. p]));
        Assert.DoesNotContain("SmokeLinger", Src("game", "Scripts", "Sim", "ChemClouds.cs"));
        Assert.DoesNotContain("SmokeLinger", Src("game", "Scripts", "Sim", "Contrails.cs"));
        Assert.Contains("float life = modern ? (float)ModernLife : Life1997;", Src("game", "Scripts", "Sim", "DamageSmoke.cs"));
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Repo(), "src"), "*.cs", SearchOption.AllDirectories))
            Assert.DoesNotContain("SmokeLinger", File.ReadAllText(f));
    }

    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "I76.sln"))) d = d.Parent;
        return d!.FullName;
    }
}
