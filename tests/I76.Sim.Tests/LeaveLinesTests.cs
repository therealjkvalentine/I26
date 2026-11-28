using I76.Formats.Mission;
using I76.Formats.Vfs;
using I76.Sim.Fsm;
using Xunit;

namespace I76.Sim.Tests;

/// <summary>
/// The leave-map routine's radio lines, read from the code for lettering a generated job's warnings (docs/remix-missions.md "Spoken
/// lines"): in every scripted mission of the base game that has the routine, a first warning, a last one, each a sound of the program.
/// </summary>
public class LeaveLinesTests
{
    [Fact]
    public void EachLeaveMapRoutineSaysAFirstAndALastWarning()
    {
        if (SnapshotRig.Install is not { } dir) return;
        var install = new GameInstall(dir);
        int found = 0;
        foreach (var m in Enumerable.Range(1, 17).Select(i => $"t{i:00}"))
        {
            if (install.FindMission(m) is not { } path || new MissionFile(path).ReadFsmProgram() is not { Code.Length: > 0 } p) continue;
            var lines = CoopRoutines.LeaveLines(p);
            if (lines.Count == 0) continue;
            found++;
            Assert.Contains(CoopRoutines.LeaveLine.FirstWarning, lines.Values);
            Assert.Contains(CoopRoutines.LeaveLine.LastWarning, lines.Values);
            Assert.All(lines.Keys, s => Assert.Contains(s, p.Sounds));
        }
        Assert.True(found >= 12, $"{found} missions with the routine");
    }
}
