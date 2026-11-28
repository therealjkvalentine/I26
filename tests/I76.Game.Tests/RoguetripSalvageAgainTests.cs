using I76.Formats.Tests;
using I76.Formats.Vfs;
using I76.Game.Shell;
using I76.Sim.Trip;
using Xunit;

namespace I76.Game.Tests;

/// <summary>
/// A roguetrip's FIELD SALVAGE again (the owner: "when you go back to salvage in roguetrip it bugs out and goes back to some mission
/// salvage"): the garage's SALVAGE button and DONE's NO opened the trip's own salvage (a new screen with no inventory reads the story
/// trip's). Now they go back to the run's inventory, the same object (the job's field, the picks taken), with the run's way out, and
/// the inventory is kept in the run at each hand-over, so a game closed between them comes back to the same list.
/// </summary>
public class RoguetripSalvageAgainTests
{
    private static readonly Lazy<PartsDatabase> Db = new(() => PartsDatabase.Build(TestInstall.Vfs));

    /// <summary>The run's car with two of its parts out in the field (the job's wrecks' stand-ins) and one taken back.</summary>
    private static TripInventory WithAField()
    {
        var vfs = TestInstall.Vfs;
        var car = TripCar.FromVcf(vfs.Read("vppirna1.vcf"), n => I76.Sim.Vehicles.VehicleFactory.EngineCompId(vfs, n));
        var inv = TripInventory.FromCar(car, Db.Value, vfs);
        foreach (var n in inv.Nodes.Where(n => n.State == PartState.Car).Take(3).ToList()) inv.ToField(n);
        return inv;
    }

    private static string Field(TripInventory inv) => string.Join(",", inv.Nodes.Where(n => n.State == PartState.Field).Select(n => $"{n.Part.Id}:{n.Health}"));

    [InstallFact]
    public void TheGaragesSalvageGoesBackToTheRunsOwnField()
    {
        var inv = WithAField();
        Action<TripInventory, int> finished = (_, _) => { };
        TripInventory? kept = null;
        var again = GarageBase.SalvageAgain(inv, finished, i => kept = i);
        Assert.Same(inv, again.Own);
        Assert.Same(finished, again.Finished);
        Assert.Same(inv, kept);
        // twice over: still the same list, nothing rolled again
        string field = Field(inv);
        var twice = GarageBase.SalvageAgain(again.Own, again.Finished, again.Kept);
        Assert.Same(inv, twice.Own);
        Assert.Equal(field, Field(twice.Own!));
        Assert.NotEmpty(field);
        // the trip's own (no run): the trip's screen as before
        Assert.Null(GarageBase.SalvageAgain(null, null, null).Own);
    }

    /// <summary>What the run keeps (its inventory's JSON) reads back to the identical field and picks: a game closed mid-salvage finds them.</summary>
    [InstallFact]
    public void TheKeptInventoryReadsBackToTheSameFieldAndPicks()
    {
        var inv = WithAField();
        string json = inv.Save();
        var back = TripInventory.Load(json, Db.Value, TestInstall.Vfs)!;
        Assert.Equal(Field(inv), Field(back));
        Assert.Equal(json, back.Save());
    }
}
