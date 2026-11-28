using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// The modern look's brush impacts (World/BrushImpacts.cs, docs/modern-vegetation.md): nothing is thrown off a plant. A round,
/// a car or a blast threw a burst of small pale leaf, straw and twig cards that were none of the plant's own parts; the owner
/// asked for them gone. The plants still go down, shake, knock and burn: a burning plant's smoke, flames and embers are the
/// node's only particles. Without the engine: the source read as text.
/// </summary>
public class BrushImpactsTests
{
    private static string Src(params string[] p)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine([dir, "game", "Scripts", .. p]))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!, "game", "Scripts", .. p]));
    }

    [Fact]
    public void NothingIsThrownOffAPlant()
    {
        string s = Src("World", "BrushImpacts.cs");
        // no one-shot bursts and no leaf, straw or twig look
        Assert.DoesNotContain("OneShot = true", s);
        foreach (var gone in new[] { "Leaves(", "Burst(", "_leafProc", "_strawProc", "_twigProc", "_leafMesh", "_twigMesh", "MaxBursts" })
            Assert.DoesNotContain(gone, s);
        // the node's particles are the fire's three emitters, each made in one place
        Assert.Equal(1, Count(s, "new GpuParticles3D"));
        foreach (var kept in new[] { "SmokeEmitter(", "FlameEmitter(", "EmberEmitter(", "Knock(", "_field.Stamp(" })
            Assert.Contains(kept, s);
    }

    private static int Count(string s, string what)
    {
        int n = 0;
        for (int i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
